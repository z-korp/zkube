using System;
using System.Threading;
using System.Threading.Tasks;
using ZKube.Integration.Planning;
using ZKube.Integration.Transport;

namespace ZKube.Integration.Client
{
    public sealed class DailyEntryReadiness
    {
        public string Status { get; }
        public uint DayId { get; }
        public ulong Kredits { get; }
        public SessionAssessment Session { get; }
        public ulong EntryBalance { get; }
        public bool Ready => Status == "ready";
        internal DailyEntryReadiness(string status, uint day,
            ulong kredits = 0, SessionAssessment session = null, ulong entryBalance = 0)
        { Status = status; DayId = day; Kredits = kredits; Session = session; EntryBalance = entryBalance; }
    }

    internal sealed class DailyEntryObservation
    {
        internal uint Day;
        internal long ObservedAt;
        internal ulong Slot;
        internal PlayerPlanSnapshot Player;
        internal AccountEnvelope Occupied;
        internal bool DailyPlayerExists;
        internal CadenceObservation Cadence = new CadenceObservation();
        private AccountEnvelope protocol, current, vault;
        internal DailyEntryAssessment Assess(AccountBindings accounts, long now) =>
            DailyEntrySnapshot.Inspect(accounts, protocol, current, vault, Day, now);

        internal static async Task<DailyEntryObservation> Read(AccountBindings accounts, TransactionPlanner planner,
            SolanaRpcTransport rpc, string owner, long timestamp, CancellationToken token)
        {
            var value = new DailyEntryObservation { Day = PublicDailyQuery.CurrentDay(timestamp), ObservedAt = timestamp };
            if (value.Day == uint.MaxValue) throw new ArgumentOutOfRangeException(nameof(timestamp));
            var first = await rpc.ReadAccounts(rpc.Base, new[] { planner.Player(owner), planner.ProtocolAddress,
                planner.Daily(value.Day), planner.CreditVaultAddress }, cancellation: token).ConfigureAwait(false);
            value.Slot = first.Slot;
            value.protocol = first.Accounts[1].Envelope; value.current = first.Accounts[2].Envelope; value.vault = first.Accounts[3].Envelope;
            if (first.Accounts[0].Envelope == null) return value;
            value.Player = PlayerPlanSnapshot.Decode(accounts, first.Accounts[0].Envelope, owner);
            if (!value.Player.SlotFree(timestamp)) return value;
            var second = await rpc.ReadAccounts(rpc.Base, new[] {
                planner.ActiveRun(owner, value.Player.NextRunId), planner.ArenaPlayer(planner.Daily(value.Day), owner) },
                minContextSlot: first.Slot, cancellation: token).ConfigureAwait(false);
            value.Occupied = second.Accounts[0].Envelope;
            value.DailyPlayerExists = second.Accounts[1].Envelope != null; value.Slot = second.Slot;
            if (value.protocol != null && value.Assess(accounts, timestamp).Snapshot != null)
            {
                value.Cadence = await CadenceObservation.Read(accounts, planner, rpc, accounts.ProtocolConfig(value.protocol),
                    value.Day, value.Slot, token).ConfigureAwait(false);
                value.Slot = Math.Max(value.Slot, value.Cadence.Slot);
            }
            return value;
        }
    }

    public sealed class DailyEntryReadinessQuery
    {
        private readonly ClientIdentity identity;
        private readonly SessionLifecycle sessions;
        private readonly AccountBindings accounts;
        private readonly TransactionPlanner planner;
        private readonly SolanaRpcTransport rpc;
        private readonly TransactionJournal journal;
        private readonly Func<long> now;
        public DailyEntryReadinessQuery(ClientIdentity identity, SessionLifecycle sessions, AccountBindings accounts,
            TransactionPlanner planner, SolanaRpcTransport rpc, TransactionJournal journal, Func<long> now)
        { this.identity = identity; this.sessions = sessions; this.accounts = accounts; this.planner = planner; this.rpc = rpc; this.journal = journal; this.now = now; }

        public async Task<MoneyRead<DailyEntryReadiness>> Read(CancellationToken cancellation = default)
        {
            var lease = identity.Lease();
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(lease.Cancellation, cancellation);
            var token = linked.Token;
            long timestamp = now();
            uint day = PublicDailyQuery.CurrentDay(timestamp);
            if (day == uint.MaxValue) throw new ArgumentOutOfRangeException("now");
            async Task<DailyEntryReadiness> Observe()
            {
                token.ThrowIfCancellationRequested();
                if (await journal.Load(lease.Owner).ConfigureAwait(false) != null) return new DailyEntryReadiness("pending-transaction", day);
                var observation = await DailyEntryObservation.Read(accounts, planner, rpc, lease.Owner, timestamp, token).ConfigureAwait(false);
                var player = observation.Player;
                if (player == null) return new DailyEntryReadiness("missing-player", day);
                if (!player.SlotFree(timestamp)) return new DailyEntryReadiness("resume", day, player.Kredits);
                var entry = observation.Assess(accounts, timestamp);
                if (entry.Snapshot == null) return new DailyEntryReadiness(entry.Status, day, kredits: player.Kredits);
                if (observation.Occupied != null) return new DailyEntryReadiness("run-address-occupied", day, kredits: player.Kredits);
                if (player.Kredits == 0) return new DailyEntryReadiness("needs-kredits", day);
                var session = await sessions.Inspect().ConfigureAwait(false);
                var last = await rpc.ReadAccount(rpc.Base, planner.Player(lease.Owner), minContextSlot: observation.Slot, cancellation: token).ConfigureAwait(false);
                if (last.Envelope == null) return new DailyEntryReadiness("changed", day);
                var after = PlayerPlanSnapshot.Decode(accounts, last.Envelope, lease.Owner);
                if (!after.SlotFree(timestamp)) return new DailyEntryReadiness("resume", day, after.Kredits);
                long completedAt = now();
                if (after.NextRunId != player.NextRunId || after.Kredits != player.Kredits || PublicDailyQuery.CurrentDay(completedAt) != day ||
                    await journal.Load(lease.Owner).ConfigureAwait(false) != null)
                    return new DailyEntryReadiness("changed", day, kredits: after.Kredits);
                var finalWindow = observation.Assess(accounts, completedAt);
                if (finalWindow.Snapshot == null) return new DailyEntryReadiness(finalWindow.Status, day, kredits: after.Kredits);
                ulong needed = DeviceFunding.EntryBalanceLamports(observation.DailyPlayerExists);
                bool funded = session.Funding == "ready" && session.Balance >= needed;
                return new DailyEntryReadiness(!session.Current ? "needs-session" : !funded ? "needs-refill" : "ready",
                    day, kredits: after.Kredits, session: session, entryBalance: needed);
            }
            var value = await Observe().ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (!identity.IsCurrent(lease)) throw new OperationCanceledException("Daily readiness identity changed");
            return new MoneyRead<DailyEntryReadiness>(identity, lease, value);
        }
    }
}
