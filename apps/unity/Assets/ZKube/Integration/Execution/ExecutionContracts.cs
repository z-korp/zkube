using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ZKube.Integration.Transport;

namespace ZKube.Integration.Execution
{
    public enum ExecutionOutcome { Rejected, FeeShortage, Pending, ConfirmedFailure, ConfirmedSuccess, ExpiredReconciled, CompletedLocally }

    public sealed class ExecutionResult
    {
        public ExecutionOutcome Outcome { get; }
        public string Intent { get; }
        public string Signature { get; }
        public string Code { get; }
        public string ChainError { get; }
        public Transport.RequestFailure Failure { get; }
        public string WalletChange { get; }
        internal ExecutionResult(ExecutionOutcome outcome, string intent, string signature = null, string code = null,
            string chainError = null, Transport.RequestFailure failure = null, string walletChange = null)
        {
            Outcome = outcome; Intent = intent; Signature = signature; Code = code; ChainError = chainError; Failure = failure; WalletChange = walletChange;
            if (outcome != ExecutionOutcome.ConfirmedSuccess && outcome != ExecutionOutcome.Pending && outcome != ExecutionOutcome.CompletedLocally &&
                code != "no-pending-transaction") Transport.ClientLog.Result(intent, outcome.ToString(), code, failure, chainError, walletChange);
        }
        public static ExecutionResult CompletedLocally(string intent) => new ExecutionResult(ExecutionOutcome.CompletedLocally, intent);
        public static ExecutionResult Rejected(string intent, string code) => new ExecutionResult(ExecutionOutcome.Rejected, intent, code: code);
    }

    public sealed class AffectedAccountObservation
    {
        public string Address { get; }
        public RpcAccount Observation { get; }
        internal AffectedAccountObservation(string address, RpcAccount observation)
        { Address = address; Observation = observation; }
    }

    public sealed class ExecutionReconciliation
    {
        public PendingTransaction Pending { get; }
        public TransactionDescription Transaction { get; }
        public ulong MinimumSlot { get; }
        public RpcSignatureStatus Status { get; }
        public bool Expired { get; }
        public IReadOnlyList<AffectedAccountObservation> Accounts { get; }
        internal ExecutionReconciliation(PendingTransaction pending, TransactionDescription transaction, ulong minimumSlot,
            AffectedAccountObservation[] accounts, RpcSignatureStatus status, bool expired)
        { Pending = pending; Transaction = transaction; MinimumSlot = minimumSlot; Accounts = Array.AsReadOnly(accounts); Status = status; Expired = expired; }
    }

    public interface IExecutionReconciler
    {
        Task<bool> Reconcile(ExecutionReconciliation evidence, CancellationToken cancellation);
    }
}
