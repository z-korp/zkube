using System;
using ZKube.Core;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ZKube.Integration.Client;
using ZKube.Integration.Planning;
using ZKube.Integration.Transport;

namespace ZKube.Integration.Execution
{
    public sealed partial class ExecutionReconciler
    {
        private static bool SupportsRun(string name) => name == "enter_arena" ||
            name == "delegate_active_run" || name == "request_vrf" || name == "play_move" || name == "apply_bonus" ||
            name == "request_reroll" || name == "finish_run" || name == "commit_run" ||
            name == "consume_arena_run";

        private async Task<bool> ReconcileRun(ExecutionReconciliation evidence, DecodedProtocolInstruction[] instructions, CancellationToken cancellation)
        {
            int claims = instructions.TakeWhile(i => i.Name == "claim_daily_prize").Count();
            if (claims > 0)
            {
                if (claims > PlanningConstants.MaxAutoClaims || claims == instructions.Length ||
                    instructions[claims].Name != "enter_arena" || !evidence.Pending.IsBase ||
                    instructions.Take(claims).Any(i => i.Accounts["owner_authority"] != evidence.Pending.Owner ||
                        i.Accounts["player_state"] != planner.Player(evidence.Pending.Owner))) return false;
                instructions = instructions.Skip(claims).ToArray();
            }
            if (instructions.Length == 0 || instructions.Any(i => !SupportsRun(i.Name))) return false;
            bool succeeded = !evidence.Expired && evidence.Status.ErrorJson == null;
            string owner = evidence.Pending.Owner;
            string address = null;
            foreach (var instruction in instructions)
            {
                string candidate = instruction.Accounts.TryGetValue("active_run", out var active) ? active : instruction.Accounts["pda"];
                if (address != null && address != candidate) throw new FormatException("Transaction spans multiple run addresses");
                address = candidate;
                foreach (string role in new[] { "owner", "owner_authority" })
                    if (instruction.Accounts.TryGetValue(role, out var authority) && authority != owner)
                        throw new FormatException("Run transaction owner does not match the journal");
            }
            var observation = Observed(evidence, address);
            var consume = instructions.LastOrDefault(i => i.Name == "consume_arena_run");
            if (consume != null)
            {
                if (!evidence.Pending.IsBase) throw new FormatException("Consumption must reconcile on Base");
                if (consume.Remaining.Count != 0)
                {
                    var install = TransactionPlanner.InstallSigner(evidence.Transaction, owner, consume.Remaining);
                    if (install == null || evidence.Transaction.FeePayer != owner ||
                        (install.Writable && consume.Accounts["rent_recipient"] != install.Address)) return false;
                }
                var playerInfo = Observed(evidence, consume.Accounts["player_state"]);
                if (playerInfo.Envelope == null) return false;
                var player = accounts.PlayerState(playerInfo.Envelope, owner);
                ulong current = (ulong)player["active_run_id"];
                if (observation.Envelope == null)
                {
                    if ((current != 0 && planner.ActiveRun(owner, current) == address) || (await rpc.Placement(address)).IsDelegated) return false;
                    await acceptRun(new RunRecordChange(owner, address, null, RunRecordState.Consumed, playerInfo.Envelope));
                    return true;
                }
                if (succeeded) return false;
                return await AcceptRun(observation, owner, address, instructions, false);
            }
            var prepare = instructions.FirstOrDefault(i => i.Name == "enter_arena");
            ulong? expectedRun = prepare == null ? (ulong?)null : (ulong)prepare.Arguments["run_id"];
            if (prepare != null)
            {
                if (!evidence.Pending.IsBase || planner.ActiveRun(owner, expectedRun.Value) != address)
                    throw new FormatException("Preparation does not match its Base run PDA");
                var playerInfo = Observed(evidence, prepare.Accounts["player_state"]);
                if (playerInfo.Envelope == null) return false;
                var player = accounts.PlayerState(playerInfo.Envelope, owner);
                ulong slot = (ulong)player["active_run_id"];
                if (succeeded && (ulong)player["next_run_id"] <= expectedRun.Value) return false;
                if (succeeded && slot != expectedRun)
                    return await ConsumedAfterProgress(evidence, address, expectedRun, cancellation);
                if (!succeeded && observation.Envelope == null)
                {
                    if (slot == expectedRun || (await rpc.Placement(address)).IsDelegated) return false;
                    await acceptRun(new RunRecordChange(owner, address, expectedRun, RunRecordState.Absent));
                    return true;
                }
            }
            bool commit = instructions.Any(i => i.Name == "commit_run");
            bool delegated = instructions.Any(i => i.Name == "delegate_active_run");
            if ((commit && evidence.Pending.IsBase) || (delegated && !evidence.Pending.IsBase))
                throw new FormatException("Run delegation or commit uses the wrong ledger");
            string endpoint = evidence.Pending.Endpoint;
            if (commit || delegated || !evidence.Pending.IsBase)
            {
                var placement = await rpc.Placement(address);
                cancellation.ThrowIfCancellationRequested();
                if (!placement.IsDelegated && !evidence.Pending.IsBase)
                {
                    observation = await rpc.ReadAccount(rpc.Base, address, cancellation: cancellation);
                    endpoint = rpc.BaseEndpoint;
                    if ((await rpc.Placement(address)).IsDelegated) return false;
                    if (observation.Envelope == null)
                        return succeeded && await ConsumedAfterProgress(evidence, address, expectedRun, cancellation);
                    if (observation.Envelope.Owner != protocol.ProgramId ||
                        !RunObservation.IsTerminal(NativeEngine.Summary(native.Reconcile(observation.Envelope, owner)))) return false;
                }
                else if (placement.IsDelegated)
                {
                    if (commit && succeeded) return false;
                    if (placement.Endpoint == null) return false;
                    if (evidence.Pending.IsBase || placement.Endpoint != endpoint)
                    {
                        var batch = await rpc.HistoricalAccounts(placement.Endpoint, false, new[] { address }, cancellation: cancellation);
                        var after = await rpc.Placement(address);
                        if (!after.IsDelegated || after.Endpoint != placement.Endpoint) return false;
                        var current = batch.Accounts[0];
                        if (current.Envelope == null || current.Envelope.Owner != protocol.ProgramId) return false;
                        if (!evidence.Pending.IsBase && !Progresses(observation.Envelope, current.Envelope, owner)) return false;
                        observation = current; endpoint = placement.Endpoint;
                    }
                }
            }
            if (observation.Envelope == null)
                return succeeded && await ConsumedAfterProgress(evidence, address, expectedRun, cancellation);
            if (observation.Envelope.Owner != protocol.ProgramId) return false;
            return await AcceptRun(observation, owner, address, instructions, succeeded, expectedRun);
        }

        private async Task<bool> AcceptRun(RpcAccount observation, string owner, string address,
            DecodedProtocolInstruction[] instructions, bool succeeded, ulong? expectedRun = null)
        {
            var account = accounts.ActiveRun(observation.Envelope, owner);
            var token = native.Reconcile(observation.Envelope, owner);
            var summary = NativeEngine.Summary(token);
            ulong runId = (ulong)account["run_id"];
            if (address != planner.ActiveRun(owner, runId) || (expectedRun.HasValue && runId != expectedRun.Value)) throw new FormatException("Observed run does not match signed intent");
            if (succeeded)
            {
                foreach (var instruction in instructions)
                {
                    if (instruction.Arguments.TryGetValue("expected_action", out var expected))
                    {
                        if (!RunObservation.HasAcceptedAction(summary, checked((uint)expected + 1))) return false;
                    }
                    if (instruction.Name == "request_vrf" && (uint)account["vrf_request_counter"] == 0) return false;
                    if ((instruction.Name == "finish_run" || instruction.Name == "commit_run") && !RunObservation.IsTerminal(summary)) return false;
                }
            }
            await acceptRun(new RunRecordChange(owner, address, runId, RunRecordState.Present));
            return true;
        }

        private bool Progresses(AccountEnvelope before, AccountEnvelope after, string owner)
        {
            if (before == null) return false;
            var previousAccount = accounts.ActiveRun(before, owner); var currentAccount = accounts.ActiveRun(after, owner);
            var previous = NativeEngine.Summary(native.Reconcile(before, owner));
            var current = NativeEngine.Summary(native.Reconcile(after, owner));
            return (ulong)previousAccount["run_id"] == (ulong)currentAccount["run_id"] &&
                current.ActionCounter >= previous.ActionCounter && current.LastVrfCounter >= previous.LastVrfCounter &&
                (uint)currentAccount["vrf_request_counter"] >= (uint)previousAccount["vrf_request_counter"] &&
                (!RunObservation.IsTerminal(previous) || RunObservation.IsTerminal(current));
        }
        private async Task<bool> ConsumedAfterProgress(ExecutionReconciliation evidence, string address,
            ulong? runId, CancellationToken cancellation)
        {
            if ((await rpc.Placement(address)).IsDelegated) return false;
            var batch = await rpc.ReadAccounts(rpc.Base, new[] { address, planner.Player(evidence.Pending.Owner) },
                minContextSlot: evidence.Pending.IsBase ? evidence.MinimumSlot : (ulong?)null, cancellation: cancellation);
            if ((await rpc.Placement(address)).IsDelegated || batch.Accounts[0].Envelope != null || batch.Accounts[1].Envelope == null) return false;
            var player = accounts.PlayerState(batch.Accounts[1].Envelope, evidence.Pending.Owner);
            foreach (string field in new[] { "active_run_id" })
            {
                ulong current = (ulong)player[field];
                if (current != 0 && planner.ActiveRun(evidence.Pending.Owner, current) == address) return false;
            }
            if (runId.HasValue && (ulong)player["next_run_id"] <= runId.Value) return false;
            await acceptRun(new RunRecordChange(evidence.Pending.Owner, address, runId, RunRecordState.Consumed, batch.Accounts[1].Envelope));
            return true;
        }
    }
}
