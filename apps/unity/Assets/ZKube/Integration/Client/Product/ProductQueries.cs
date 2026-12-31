using System;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using ZKube.Core;
using ZKube.Core.Generated;
using ZKube.Integration.Planning;
using ZKube.Integration.Transport;

namespace ZKube.Integration.Client
{
    public sealed class MoneyRead<T>
    {
        private readonly T value;
        private readonly Func<bool> current;
        public bool IsCurrent => current();
        public T Value => IsCurrent ? value : throw new OperationCanceledException("Money application observation changed");
        public bool TryValue(out T current) { current = value; return IsCurrent; }
        public MoneyRead(T value, Func<bool> current) { this.value = value; this.current = current; }
        internal MoneyRead(ClientIdentity identity, IdentityLease lease, T value)
            : this(value, () => identity.HasCurrentData(lease)) { }
    }
    public sealed partial class ProductQueries
    {
        public const uint MaximumVerifiedQualifiedPlayers = 100000;
        private readonly ClientIdentity identity;
        private readonly AccountBindings accounts;
        private readonly TransactionPlanner addresses;
        private readonly SolanaRpcTransport rpc;
        private readonly Func<long> now;
        private readonly StandingsTransport standings;
        public ProductQueries(ClientIdentity identity, AccountBindings accounts, TransactionPlanner addresses,
            SolanaRpcTransport rpc, Func<long> now, StandingsTransport standings = null)
        { this.identity = identity; this.accounts = accounts; this.addresses = addresses; this.rpc = rpc;
            this.now = now; this.standings = standings; }

        public Task<MoneyRead<PlayerProfile>> Profile(CancellationToken cancellation = default) => Read(cancellation, async (lease, token) => {
            var read = await rpc.ReadAccount(rpc.Base, addresses.Player(lease.Owner), cancellation: token).ConfigureAwait(false);
            return Profile(lease.Owner, read);
        });

        internal Task<MoneyRead<string>> PurchaseDestination(CancellationToken cancellation) => Read(cancellation, async (_, token) => {
            var read = await rpc.ReadAccount(rpc.Base, addresses.ProtocolAddress, cancellation: token).ConfigureAwait(false);
            if (read.Envelope == null) throw new InvalidOperationException("Protocol is unavailable");
            return (string)accounts.ProtocolConfig(read.Envelope)["team_destination"];
        });

        public Task<MoneyRead<CampaignProgress>> Campaign(CancellationToken cancellation = default) => Read(cancellation, async (lease, token) => {
            var read = await rpc.ReadAccount(rpc.Base, addresses.Player(lease.Owner), cancellation: token).ConfigureAwait(false);
            return CampaignProgress.Of(Profile(lease.Owner, read));
        });

        public Task<MoneyRead<DailyLobby>> CurrentDaily(CancellationToken cancellation = default) => Read(cancellation, async (lease, token) => {
            long timestamp = Clock(); uint day = CurrentDay(timestamp);
            var read = await rpc.ReadAccounts(rpc.Base, new[] { addresses.ProtocolAddress,
                addresses.Daily(day), addresses.Player(lease.Owner) }, cancellation: token).ConfigureAwait(false);
            var before = await PublicDailyQuery.Predecessor(accounts, addresses, rpc, day, read.Accounts[0].Envelope,
                read.Accounts[1].Envelope, read.Slot, token).ConfigureAwait(false);
            var projection = PublicDailyQuery.Decode(accounts, day, Clock(),
                read.Accounts[0].Envelope, read.Accounts[1].Envelope, before);
            var profile = Profile(lease.Owner, read.Accounts[2]);
            return new DailyLobby(day, projection.Status, projection.Suspended, projection.ProtocolPaused,
                projection.Realm, projection.ObjectiveKind, projection.ObjectiveValue, projection.PotLamports,
                profile, projection.Launched);
        });

        public Task<MoneyRead<CadenceObservation>> Cadence(CancellationToken cancellation = default) => Read(cancellation, async (lease, token) => {
            long timestamp = Clock(); uint day = CurrentDay(timestamp);
            var read = await rpc.ReadAccount(rpc.Base, addresses.ProtocolAddress, cancellation: token).ConfigureAwait(false);
            return await CadenceObservation.Read(accounts, addresses, rpc,
                read.Envelope == null ? null : accounts.ProtocolConfig(read.Envelope), day, read.Slot, token).ConfigureAwait(false);
        });

        public Task<MoneyRead<DailyBoards>> SettledBoards(uint day, CancellationToken cancellation = default) => Read(cancellation, async (lease, token) => {
            long timestamp = Clock();
            var read = await rpc.ReadAccounts(rpc.Base, new[] { addresses.Daily(day), addresses.Board(day, "score"), addresses.Board(day, "theme"),
                addresses.ProtocolAddress }, cancellation: token).ConfigureAwait(false);
            var daily = read.Accounts[0].Envelope == null ? null : accounts.ArenaDaily(read.Accounts[0].Envelope, day);
            string dailyStatus = daily == null ? "missing" : DailyStatus(daily, timestamp);
            var protocol = read.Accounts[3].Envelope == null ? null : accounts.ProtocolConfig(read.Accounts[3].Envelope);
            return new DailyBoards(day, dailyStatus, daily != null && !DailyCadence.Finalized(daily) && DailyCadence.WindowDone(daily, timestamp),
                await WithPublicStandings(day, Board(day, "score", read.Accounts[1].Envelope, daily, lease.Owner, timestamp), lease.Owner, token).ConfigureAwait(false),
                await WithPublicStandings(day, Board(day, "theme", read.Accounts[2].Envelope, daily, lease.Owner, timestamp), lease.Owner, token).ConfigureAwait(false),
                protocol == null ? 0 : (uint)protocol["launch_day_id"]);
        });

        public async Task<int> MoreStandings(PrizeBoard board, CancellationToken cancellation = default)
        {
            var account = board?.Account;
            if (standings == null || account == null || !account.Sealed || board.PlacesBeyond == 0) return 0;
            uint shown = (uint)(board.Rows.Count + board.Unpaid.Count), total = account.QualifiedCount;
            ulong ceiling = board.Unpaid[board.Unpaid.Count - 1].Metric;
            var page = await standings.Rows(account.DayId, board.Kind, shown, cancellation).ConfigureAwait(false);
            if (page == null || page.Total != total || page.Rows.Count != Math.Min(total - shown, StandingsTransport.PageRows) ||
                page.Rows.Where((row, index) => row.Rank != shown + 1 + (uint)index || row.Metric == 0 ||
                    row.Metric > (index == 0 ? ceiling : page.Rows[index - 1].Metric)).Any() ||
                page.Rows.Select(row => row.Player).Concat(board.Unpaid.Select(row => row.Player)).Concat(board.Rows.Select(row => row.Record.Player))
                    .Distinct().Count() != shown + page.Rows.Count) return 0;
            board.WithPublic(board.Unpaid.Concat(page.Rows).ToArray(), board.Standing);
            return page.Rows.Count;
        }

        private async Task<PrizeBoard> WithPublicStandings(uint day, PrizeBoard board, string owner, CancellationToken token)
        {
            var account = board.Account;
            if (standings == null || account == null || !account.Sealed || account.QualifiedCount <= board.Rows.Count) return board;
            uint held = (uint)board.Rows.Count, total = account.QualifiedCount;
            ulong ceiling = held == 0 ? ulong.MaxValue : board.Rows[board.Rows.Count - 1].Metric;
            bool Agrees(PublicStandings answer) => answer != null && answer.Total == total && answer.Rows.All(row =>
                row.Rank > held && row.Rank <= total && row.Metric > 0 && row.Metric <= ceiling &&
                board.Rows.All(paid => paid.Record.Player != row.Player));
            var page = await standings.Rows(day, board.Kind, held, token).ConfigureAwait(false);
            if (!Agrees(page) || page.Rows.Count != Math.Min(total - held, StandingsTransport.PageRows) ||
                page.Rows.Where((row, index) => row.Rank != held + 1 + (uint)index ||
                    (index > 0 && row.Metric > page.Rows[index - 1].Metric)).Any() ||
                page.Rows.Select(row => row.Player).Distinct().Count() != page.Rows.Count) return board;
            var yours = board.Yours != null ? null : page.Rows.FirstOrDefault(row => row.Player == owner);
            if (board.Yours == null && yours == null && total > held + page.Rows.Count)
            {
                var rank = await standings.Rank(day, board.Kind, owner, token).ConfigureAwait(false);
                if (Agrees(rank) && rank.Rows[0].Player == owner && rank.Rows[0].Rank > held + page.Rows.Count &&
                    rank.Rows[0].Metric <= page.Rows[page.Rows.Count - 1].Metric) yours = rank.Rows[0];
            }
            return board.WithPublic(page.Rows.ToArray(), yours);
        }

        public Task<MoneyRead<ulong?>> ScoreTop(uint day, CancellationToken cancellation = default) => Read(cancellation, async (lease, token) => {
            var read = await rpc.ReadAccounts(rpc.Base, new[] { addresses.Daily(day), addresses.Board(day, "score") }, cancellation: token).ConfigureAwait(false);
            var daily = read.Accounts[0].Envelope == null ? null : accounts.ArenaDaily(read.Accounts[0].Envelope, day);
            var board = read.Accounts[1].Envelope == null || daily == null ? null : accounts.ArenaBoard(read.Accounts[1].Envelope, daily, day, "score");
            uint top = board == null || board.Rows.Count == 0 ? 0 : board.Rows[0].Score;
            return top == 0 ? (ulong?)null : top;
        });

        public Task<MoneyRead<PrizeBoard>> SettledBoard(uint day, string kind, CancellationToken cancellation = default) => Read(cancellation, async (lease, token) => {
            if (kind != "score" && kind != "theme") throw new ArgumentException("Invalid reward board", nameof(kind));
            var read = await rpc.ReadAccounts(rpc.Base, new[] { addresses.Daily(day), addresses.Board(day, kind) }, cancellation: token).ConfigureAwait(false);
            var daily = read.Accounts[0].Envelope == null ? null : accounts.ArenaDaily(read.Accounts[0].Envelope, day);
            return Board(day, kind, read.Accounts[1].Envelope, daily, lease.Owner, Clock());
        });

        private PrizeBoard Board(uint day, string kind, AccountEnvelope envelope, JObject daily, string owner, long timestamp)
        {
            var board = envelope == null || daily == null ? null : accounts.ArenaBoard(envelope, daily, day, kind);
            if (board == null) return new PrizeBoard(kind, "missing", "unavailable", null, Array.Empty<PrizeRow>(), owner, null);
            if (!board.Sealed) return new PrizeBoard(kind, "unsealed", "unsealed", null, Array.Empty<PrizeRow>(), owner, board);
            if (board.QualifiedCount > MaximumVerifiedQualifiedPlayers)
                return new PrizeBoard(kind, "unsupported-verification", "unavailable", null, Array.Empty<PrizeRow>(), owner, null);
            var payouts = ValidateBoardEconomics(board, daily);
            long expiry = checked(board.SealedAt + (long)Protocol.ClaimWindowSeconds);
            bool expired = timestamp > expiry;
            var rows = board.Rows.Select(row => new PrizeRow(row, kind, payouts[row.Position])).ToArray();
            var yours = rows.SingleOrDefault(row => row.Record.Player == owner);
            string claim = daily == null ? "unavailable" : expired ? "expired"
                : yours == null ? "no-placement" : yours.Record.Claimed ? "claimed" : "claimable";
            return new PrizeBoard(kind, expired ? "expired" : rows.Length == 0 ? "empty" : "sealed", claim, expiry, rows, owner, board);
        }

        private static ulong[] ValidateBoardEconomics(ValidatedBoardAccount board, JObject daily)
        {
            if (daily != null)
            {
                if (!DailyCadence.Finalized(daily))
                    throw new FormatException("Prize board requires its finalized Daily");
                var ledger = daily["ledger"];
                var funded = new BigInteger((ulong)ledger["payout_lamports"]) + (ulong)ledger["rollover_out_lamports"];
                if (funded > ulong.MaxValue) throw new FormatException("Finalized Daily ledger overflows its pool");
                var pools = NativeEngine.BoardPools((ulong)funded, (uint)daily["theme_qualified_players"]);
                ulong pool = NativeWire.Read(pools, board.Kind == "score" ? 0 : 8, 8);
                if (board.PoolLamports != pool || board.QualifiedCount != (uint)daily[board.Kind + "_qualified_players"])
                    throw new FormatException("Prize board pool or qualification count differs from finalized Daily");
            }
            var width = NativeEngine.BoardWidth(board.PoolLamports, board.QualifiedCount);
            uint widthCount = checked((uint)NativeWire.Read(width, 0, 4));
            var denominator = NativeWire.Bytes(width, 4, 16);
            uint count = Math.Min(widthCount, Protocol.ArenaBoardCapacity);
            if (board.PayoutCount != count || board.WidthCount != widthCount ||
                board.CapacityLimited != (count < widthCount) ||
                board.Denominator != new BigInteger(denominator.Concat(new byte[] { 0 }).ToArray()))
                throw new FormatException("Prize board does not match the native payout plan");
            var payouts = new ulong[count]; ulong paid = 0, claimed = 0;
            for (uint i = 0; i < count; i++)
            {
                payouts[i] = NativeEngine.PayoutForRank(board.PoolLamports, denominator, i + 1);
                paid = checked(paid + payouts[i]);
                if (board.Sealed && board.Rows[(int)i].Claimed) claimed = checked(claimed + payouts[i]);
            }
            if (paid > board.PoolLamports || board.PaidLamports != paid || board.RolloverLamports != board.PoolLamports - paid ||
                board.ClaimedLamports != claimed)
                throw new FormatException("Prize board paid, rollover or claimed ledger differs from native payouts");
            return payouts;
        }
        private PlayerProfile Profile(string owner, RpcAccount read) => new PlayerProfile(owner,
            read.Envelope == null ? null : accounts.PlayerState(read.Envelope, owner));
        private long Clock() => PublicDailyQuery.ValidateClock(now());
        private static uint CurrentDay(long timestamp) => PublicDailyQuery.CurrentDay(timestamp);
        private static string DailyStatus(JObject daily, long timestamp) => PublicDailyQuery.DailyStatus(daily, timestamp);
        private async Task<MoneyRead<T>> Read<T>(CancellationToken cancellation, Func<IdentityLease, CancellationToken, Task<T>> query)
        {
            var lease = identity.Lease();
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(lease.Cancellation, cancellation);
            linked.Token.ThrowIfCancellationRequested();
            var value = await query(lease, linked.Token).ConfigureAwait(false);
            linked.Token.ThrowIfCancellationRequested();
            if (!identity.IsCurrent(lease)) throw new OperationCanceledException("Product read identity changed");
            return new MoneyRead<T>(identity, lease, value);
        }
    }
}
