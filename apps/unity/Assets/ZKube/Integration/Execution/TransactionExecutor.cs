using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ZKube.Integration.Planning;
using ZKube.Integration.Transport;

namespace ZKube.Integration.Execution
{
    public sealed class TransactionExecutor
    {
        private readonly TransactionPlanner planner;
        private readonly SolanaRpcTransport rpc;
        private readonly WalletClient wallet;
        private readonly TransactionJournal journal;
        private readonly SemaphoreSlim executing = new SemaphoreSlim(1, 1);
        public TransactionExecutor(TransactionPlanner planner, SolanaRpcTransport rpc, WalletClient wallet, TransactionJournal journal)
        { this.planner = planner; this.rpc = rpc; this.wallet = wallet; this.journal = journal; }

        public const int PromptChecks = 5;
        public TimeSpan PromptEvery = TimeSpan.FromMilliseconds(400);

        public TimeSpan ResendEvery = TimeSpan.FromSeconds(2);
        private readonly Dictionary<string, DateTime> sentAt = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        private async Task SendAgain(PendingTransaction pending, CancellationToken cancellation)
        {
            lock (sentAt)
            {
                if (!sentAt.TryGetValue(pending.Signature, out var last) || DateTime.UtcNow - last < ResendEvery) return;
                sentAt[pending.Signature] = DateTime.UtcNow;
            }
            try { await rpc.Resend(pending.Endpoint, pending.IsBase, pending.Transaction, cancellation).ConfigureAwait(false); ClientLog.SentAgain(pending.Signature); }
            catch (OperationCanceledException) { throw; }
            catch (Exception error) { ClientLog.Failure(pending.Intent + " send again", error); }
        }

        public Action<string> Step;
        public Task<ExecutionResult> Execute(TransactionPlan plan, string intent, IReadOnlyList<DeviceSigner> deviceSigners,
            IExecutionReconciler reconciler, CancellationToken cancellation = default) =>
            Execute(plan == null ? null : new[] { plan }, intent, deviceSigners, reconciler, cancellation);

        public async Task<ExecutionResult> Execute(IReadOnlyList<TransactionPlan> sizes, string intent, IReadOnlyList<DeviceSigner> deviceSigners,
            IExecutionReconciler reconciler, CancellationToken cancellation = default)
        {
            if (sizes == null || sizes.Count == 0 || sizes.Any(size => size == null) || reconciler == null) throw new ArgumentNullException();
            var plan = sizes[sizes.Count - 1];
            if (sizes.Any(size => size.Owner != plan.Owner || size.FeePayer != plan.FeePayer || size.Route != plan.Route || size.RunId != plan.RunId ||
                    size.OwnerSignatureRequired != plan.OwnerSignatureRequired || !size.DeviceSigners.SequenceEqual(plan.DeviceSigners)))
                throw new ArgumentException("Sizes of one intent share its owner, payer, route and signers");
            if (string.IsNullOrWhiteSpace(intent) || intent.Length > 64) throw new ArgumentException("Invalid execution intent");
            if (!executing.Wait(0)) return Rejected(intent, "execution-busy");
            PendingTransaction pending = null; DeviceSigner install = null;
            try
            {
                cancellation.ThrowIfCancellationRequested();
                var prior = await journal.Load(plan.Owner).ConfigureAwait(false);
                if (prior != null) return Rejected(intent, "pending-transaction-exists");
                var signers = deviceSigners?.ToArray() ?? Array.Empty<DeviceSigner>();
                if (signers.Length == 0 && plan.OwnerSignatureRequired && plan.DeviceSigners.Count == 0)
                {
                    install = await wallet.LoadDeviceSigner(plan.Owner, create: true).ConfigureAwait(false)
                        ?? throw new InvalidOperationException("Install key was not saved");
                    sizes = sizes.Select(size => planner.Presigned(size, install.Address)).ToArray();
                    plan = sizes[sizes.Count - 1]; signers = new[] { install };
                }
                if (signers.Any(s => s == null) || signers.Select(s => s.Address).Distinct(StringComparer.Ordinal).Count() != signers.Length ||
                    !signers.Select(s => s.Address).OrderBy(s => s, StringComparer.Ordinal).SequenceEqual(plan.DeviceSigners.OrderBy(s => s, StringComparer.Ordinal)))
                    return Rejected(intent, "required-device-signer-unavailable");
                if (plan.Route == PlanRoute.ResolvedEr && !plan.RunId.HasValue) return Rejected(intent, "missing-run-route");
                var endpoint = plan.Route == PlanRoute.Base ? rpc.Base :
                    await rpc.ResolveEr(planner.ActiveRun(plan.Owner, plan.RunId.Value)).ConfigureAwait(false);
                var lease = await rpc.LatestBlockhash(endpoint, cancellation).ConfigureAwait(false);
                bool fastEr = plan.Route == PlanRoute.ResolvedEr && !plan.OwnerSignatureRequired;
                byte[] transaction = null; int size = 0;
                for (int index = 0; ; index++)
                {
                    plan = sizes[index]; bool last = index == sizes.Count - 1; size = index + 1;
                    byte[] message;
                    try { message = plan.CompileMessage(lease.Blockhash); transaction = SolanaWire.UnsignedTransaction(message); }
                    catch (Exception error) when (!last && (error is ArgumentException || error is FormatException)) { continue; }
                    var feeTask = rpc.FeeForMessage(endpoint, message, cancellation);
                    var balanceTask = rpc.Balance(endpoint, plan.FeePayer, cancellation);
                    ulong rent = plan.FeePayer == plan.Owner ? 0UL : ZKube.Core.Generated.Protocol.SystemAccountRentLamports;
                    await Task.WhenAll(feeTask, balanceTask).ConfigureAwait(false);
                    ulong fee = feeTask.Result;
                    if (plan.FeePayer == plan.Owner && balanceTask.Result < fee)
                    {
                        if (!last) continue;
                        return new ExecutionResult(ExecutionOutcome.FeeShortage, intent, code: "owner-fee-shortage");
                    }
                    try { plan.RequireDeviceFunding(balanceTask.Result, rent, fee); }
                    catch (InvalidOperationException)
                    {
                        if (!last) continue;
                        return new ExecutionResult(ExecutionOutcome.FeeShortage, intent, code: "device-deposit-low");
                    }
                    foreach (var signer in signers) transaction = signer.PartialSign(transaction);
                    if (fastEr) break;
                    var simulation = await rpc.Simulate(endpoint, transaction, lease, cancellation).ConfigureAwait(false);
                    if (simulation.Succeeded) break;
                    if (!last) continue;
                    return new ExecutionResult(ExecutionOutcome.Rejected, intent, code: "simulation-rejected", chainError: simulation.ErrorJson);
                }
                cancellation.ThrowIfCancellationRequested();
                if (plan.OwnerSignatureRequired) { Step?.Invoke("wallet"); transaction = await wallet.Sign(plan.Owner, transaction).ConfigureAwait(false); }
                TransactionSignatures.ValidateFullySigned(transaction);
                cancellation.ThrowIfCancellationRequested();
                pending = new PendingTransaction(plan.Owner, intent, endpoint.Address.AbsoluteUri, endpoint.IsBase, transaction,
                    lease.Blockhash, lease.LastValidBlockHeight);
                try { await journal.Begin(pending).ConfigureAwait(false); }
                catch
                {
                    pending = await journal.Load(plan.Owner).ConfigureAwait(false);
                    if (pending != null) return Rejected(intent, "pending-transaction-exists");
                    return Rejected(intent, "journal-write-failed");
                }
                ClientLog.Sending(pending.Signature, intent, " bytes=" + transaction.Length + " size=" + size + "/" + sizes.Count); Step?.Invoke("sending");
                lock (sentAt) { if (sentAt.Count >= 8) sentAt.Clear(); sentAt[pending.Signature] = DateTime.UtcNow; }
                try { await rpc.Send(endpoint, transaction, fastEr ? RpcSubmissionPolicy.ErSession : RpcSubmissionPolicy.Wallet,
                    lease, cancellation).ConfigureAwait(false); }
                catch (Exception error)
                {
                    ClientLog.Failure(intent + " send", error);
                    lock (sentAt)
                        if (SolanaRpcTransport.NotTaken(error)) sentAt[pending.Signature] = DateTime.MinValue;
                        else if (RequestFailure.Of(error).Kind != FailureKind.Busy) sentAt.Remove(pending.Signature);
                }
                ClientLog.SentIn(pending.Signature); Step?.Invoke("confirming");
                var outcome = await Reconcile(pending, reconciler, cancellation).ConfigureAwait(false);
                for (int check = 0; check < PromptChecks && outcome.Outcome == ExecutionOutcome.Pending; check++)
                {
                    await Task.Delay(PromptEvery, cancellation).ConfigureAwait(false);
                    outcome = await Reconcile(pending, reconciler, cancellation).ConfigureAwait(false);
                }
                return outcome;
            }
            catch (WalletRequestException error) { return Rejected(intent, error.Code); }
            catch (WalletChangedMessageException error) when (pending == null)
            { return new ExecutionResult(ExecutionOutcome.Rejected, intent, code: "wallet-changed-message", walletChange: error.Summary); }
            catch (OperationCanceledException)
            { return pending == null ? Rejected(intent, "cancelled") : Pending(pending, "observation-cancelled"); }
            catch (Exception error)
            {
                if (pending == null) return new ExecutionResult(ExecutionOutcome.Rejected, intent, code: "preparation-failed", failure: RequestFailure.Of(error));
                ClientLog.Failure(intent + " after its journal", error);
                return Pending(pending, "outcome-unknown");
            }
            finally { install?.Dispose(); executing.Release(); }
        }

        public async Task<ExecutionResult> Resume(string owner, IExecutionReconciler reconciler, CancellationToken cancellation = default, string expectedSignature = null)
        {
            if (reconciler == null) throw new ArgumentNullException(nameof(reconciler));
            if (!executing.Wait(0)) return Rejected(null, "execution-busy");
            try
            {
                var pending = await journal.Load(owner).ConfigureAwait(false);
                if (pending == null) return Rejected(null, "no-pending-transaction");
                if (expectedSignature != null && pending.Signature != expectedSignature)
                    return Rejected(null, "pending-transaction-changed");
                return await Reconcile(pending, reconciler, cancellation).ConfigureAwait(false);
            }
            finally { executing.Release(); }
        }

        public async Task WithIdle(Func<Task> operation)
        {
            if (operation == null) throw new ArgumentNullException(nameof(operation));
            await executing.WaitAsync().ConfigureAwait(false);
            try { await operation().ConfigureAwait(false); }
            finally { executing.Release(); }
        }

        private async Task<ExecutionResult> Reconcile(PendingTransaction pending, IExecutionReconciler reconciler, CancellationToken cancellation)
        {
            try
            {
                var status = await rpc.HistoricalSignatureStatus(pending.Endpoint, pending.IsBase, pending.Signature, cancellation).ConfigureAwait(false);
                ClientLog.Status(pending.Signature, status.Confirmation.ToString());
                bool confirmed = IsConfirmed(status), expired = false;
                ulong height = 0;
                if (!confirmed)
                {
                    if (status.Confirmation != RpcConfirmation.Missing) return Pending(pending, "confirmation-pending");
                    height = await rpc.HistoricalBlockHeight(pending.Endpoint, pending.IsBase, cancellation).ConfigureAwait(false);
                    if (height <= pending.LastValidBlockHeight) { await SendAgain(pending, cancellation).ConfigureAwait(false); return Pending(pending, "signature-not-yet-observed"); }
                    var afterExpiry = await rpc.HistoricalSignatureStatus(pending.Endpoint, pending.IsBase, pending.Signature, cancellation).ConfigureAwait(false);
                    if (afterExpiry.ContextSlot < status.ContextSlot) return Pending(pending, "status-context-regressed");
                    status = afterExpiry; confirmed = IsConfirmed(status);
                    expired = status.Confirmation == RpcConfirmation.Missing;
                    if (!confirmed && !expired) return Pending(pending, "confirmation-pending");
                }
                if (confirmed && !status.Slot.HasValue) return Pending(pending, "missing-confirmation-slot");
                ulong minimumSlot = Math.Max(status.ContextSlot, status.Slot ?? 0);
                var description = TransactionSignatures.Describe(pending.Transaction);
                var addresses = description.Accounts.Where(account => account.Writable && account.Address != PlanningConstants.MagicContext)
                    .Select(account => account.Address).ToArray();
                var observations = new List<AffectedAccountObservation>();
                for (int offset = 0; offset < addresses.Length; offset += SolanaRpcTransport.MaximumBatchAccounts)
                {
                    var batch = addresses.Skip(offset).Take(SolanaRpcTransport.MaximumBatchAccounts).ToArray();
                    var result = await rpc.HistoricalAccounts(pending.Endpoint, pending.IsBase, batch,
                        minContextSlot: minimumSlot, cancellation: cancellation).ConfigureAwait(false);
                    if (result.Slot < minimumSlot || result.Accounts.Count != batch.Length) return Pending(pending, "account-context-regressed");
                    for (int i = 0; i < batch.Length; i++)
                    {
                        var account = result.Accounts[i];
                        if (account == null || account.Slot != result.Slot ||
                            (account.Envelope != null && account.Envelope.Address != batch[i])) return Pending(pending, "account-observation-invalid");
                        observations.Add(new AffectedAccountObservation(batch[i], account));
                    }
                }
                if (!await reconciler.Reconcile(new ExecutionReconciliation(pending, description, minimumSlot, observations.ToArray(), status, expired), cancellation).ConfigureAwait(false))
                    return Pending(pending, "affected-state-unresolved");
                await journal.Complete(pending, pending.Signature, confirmed, expired, height, true).ConfigureAwait(false);
                lock (sentAt) sentAt.Remove(pending.Signature);
                var settled = new ExecutionResult(expired ? ExecutionOutcome.ExpiredReconciled :
                    status.ErrorJson == null ? ExecutionOutcome.ConfirmedSuccess : ExecutionOutcome.ConfirmedFailure,
                    pending.Intent, pending.Signature, chainError: status.ErrorJson);
                ClientLog.Settled(pending.Signature, settled.Outcome.ToString());
                return settled;
            }
            catch (OperationCanceledException) { return Pending(pending, "observation-cancelled"); }
            catch (RpcFailure error) when (error.Code == SolanaRpcTransport.SlotNotReached) { return Pending(pending, "node-behind"); }
            catch (Exception error) { ClientLog.Failure(pending.Intent + " confirmation", error); return Pending(pending, "outcome-unknown", RequestFailure.Of(error)); }
        }
        private static bool IsConfirmed(RpcSignatureStatus status) => status.Confirmation == RpcConfirmation.Confirmed || status.Confirmation == RpcConfirmation.Finalized;
        private static ExecutionResult Pending(PendingTransaction transaction, string code, RequestFailure failure = null) =>
            new ExecutionResult(ExecutionOutcome.Pending, transaction.Intent, transaction.Signature, code, failure: failure);
        private static ExecutionResult Rejected(string intent, string code) => new ExecutionResult(ExecutionOutcome.Rejected, intent, code: code);
    }
}
