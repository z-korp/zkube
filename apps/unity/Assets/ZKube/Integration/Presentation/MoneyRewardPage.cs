using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ZKube.Core;
using ZKube.Core.Generated;
using ZKube.Integration.App;
using ZKube.Integration.Client;
using ZKube.Integration.Execution;
using ZKube.Presentation;

namespace ZKube.Integration.Presentation
{
    public sealed partial class MoneyAppAdapter
    {
        private MoneyRead<MoneyRewardState> rewardRead;
        private bool browsingRewards;
        private uint rewardDay;
        private string boardKind = "score";
        private const int BoardRowsStep = 50;
        private int boardRows = BoardRowsStep, boardRowsFrom;
        private uint firstBoardDay;
        private RewardPayment rewardPayment;
        public bool BrowsingRewards => browsingRewards;
        public uint RewardDay => rewardDay;
        public string BoardKind => boardKind;
        private sealed class RewardPayment
        {
            internal IdentityLease Owner;
            internal uint Day, Points;
            internal string Kind, Signature;
            internal ulong Amount, PreviousPoints;
        }

        public Task OpenRewards(uint? day = null, string kind = null) => Run(async (epoch, token) => {
            if (identity.Owner == null) return;
            uint today = Today;
            uint selected = day ?? today;
            if (selected > today) throw new ArgumentOutOfRangeException(nameof(day));
            CloseProductViews(); browsingRewards = true; rewardDay = selected; boardKind = kind ?? "score"; boardRows = BoardRowsStep; boardRowsFrom = 0;
            await RefreshRewardPage(epoch, token);
        }, true);
        private void CloseRewardView() { ClearRewardObservation(); browsingRewards = false; boardKind = "score"; }
        private void ClearRewardObservation() { rewardRead = null; pageNotice = null; Present(); }
        private async Task RefreshRewardPage(long epoch, CancellationToken token)
        {
            ClearRewardObservation();
            if (identity.Owner == null) { CloseRewardView(); return; }
            Notice(Words.ArenaRewardsChecking); Status = "Checking results…";
            var read = await Flow.RefreshRewards(rewardDay, token);
            if (!Current(epoch) || !browsingRewards) return;
            rewardRead = read; economyReadbackNeeded = false; pageNotice = null;
            if (read.Value.Boards.LaunchDay != 0) firstBoardDay = read.Value.Boards.LaunchDay;
            ReadClaims();
            if (read.Value.PreviousOperation != null) ShowReceipt(read.Value.PreviousOperation, identity.Owner);
            Present(); Status = "Results updated";
        }
        private void RefreshRewardIdentity()
        {
            if (rewardPayment != null && !identity.IsCurrent(rewardPayment.Owner)) rewardPayment = null;
            if (economyReadbackNeeded && browsingRewards && !Busy && !paused)
            { economyReadbackNeeded = false; _ = RefreshOverview(); return; }
            if (!browsingRewards || rewardRead == null) return;
            if (!rewardRead.IsCurrent) { ClearRewardObservation(); return; }
            if (!Busy && new[] { rewardRead.Value.Boards.Score, rewardRead.Value.Boards.Theme }
                .Any(board => board.ClaimStatus == "claimable" && board.ExpiresAt.HasValue && now() > board.ExpiresAt.Value))
                _ = RefreshOverview();
        }
        private PrizeBoard RewardBoard(string kind) => rewardRead == null ? null : kind == "score" ? rewardRead.Value.Boards.Score :
            kind == "theme" ? rewardRead.Value.Boards.Theme : null;
        private bool CanClaimReward(string kind)
        {
            var board = RewardBoard(kind);
            return browsingRewards && !Busy && !sessionActionPending && !economyActionPending && !paused && !detached && isActiveAndEnabled &&
                rewardRead != null && rewardRead.IsCurrent && rewardRead.Value.Pending == null && rewardRead.Value.Session.Current &&
                rewardRead.Value.Session.Funding == "ready" && board?.ClaimStatus == "claimable" && board.Yours != null &&
                board.ExpiresAt.HasValue && now() <= board.ExpiresAt.Value;
        }
        private bool CanSealResults() => browsingRewards && !Busy && !sessionActionPending && !economyActionPending && !paused && !detached &&
            isActiveAndEnabled && rewardRead != null && rewardRead.IsCurrent && rewardRead.Value.Pending == null && rewardRead.Value.Boards.Finalizable &&
            rewardRead.Value.Session.Current && rewardRead.Value.Session.Funding == "ready";
        public Task SealResults()
        {
            if (!CanSealResults()) return Task.CompletedTask;
            return Act("seal results", false, async token => (await Flow.SettleDailies(token)).Value, RefreshRewardPage, () => _ = SealResults());
        }
        private static string BoardDay(uint day) => Words.DateWithWeekday(DateTimeOffset.FromUnixTimeSeconds((long)day * 86400).UtcDateTime);
        private PageAction StepDay(string name, int step) => PageAction(name, () => _ = OpenRewards((uint)(rewardDay + step), boardKind), PageAvailable);
        private StepperView Stepper(string state, string token, string mark = null) => new StepperView { Label = BoardDay(rewardDay), State = state, StateToken = token,
            Mark = mark, Previous = rewardDay > Math.Max(firstBoardDay, 1U) ? StepDay("Previous day", -1) : null, Next = rewardDay < Today ? StepDay("Next day", 1) : null };
        private void ShowBoard(string kind)
        {
            if (kind == boardKind) return;
            boardKind = kind; boardRows = BoardRowsStep; boardRowsFrom = 0; Present();
        }
        private PanelBlock BoardPair() => NativeEngine.Daily(rewardDay).Kind == 0 ? null :
            PanelBlock.Pair(PageAction(Words.ArenaBoardScore, () => ShowBoard("score"), PageAvailable, "Score board"),
                PageAction(MoneyText.Board("theme", catalog), () => ShowBoard("theme"), PageAvailable, "Objective board"), boardKind == "score" ? 0 : 1);

        private PanelPageView RewardPage()
        {
            var back = Leading(null, () => _ = OpenDaily(), PageAvailable);
            var page = new PanelPageView { Key = "Boards", Title = Words.ArenaBoardsTitle, Back = back, Tab = AppPage.Home };
            PageAction Act(string label, Action invoke, Func<bool> available, string icon, string name = null)
            { var action = PageAction(label, invoke, available, name); action.Icon = icon; return action; }
            var blocks = new List<PanelBlock>();
            if (NativeEngine.Daily(rewardDay).Kind == 0) boardKind = "score";
            if (rewardRead == null || !rewardRead.TryValue(out var state))
            {
                if (BoardPair() is PanelBlock tabs) blocks.Add(tabs);
                bool failed = failure != null && !Busy;
                blocks.Add(PanelBlock.List("Board rows", new BoardRowView[0], empty: failed ? Words.ArenaBoardsNotLoaded : Words.ArenaChecking));
                if (failed) page.Primary = Act(Words.ActionTryAgain, () => _ = RefreshOverview(), () => PageAvailable() && !Busy, SkinSlots.IconRetry, "Try again");
                else if (sessionActionPending || economyActionPending) Requesting(page);
                page.Stepper = Stepper(null, null);
                page.Blocks = blocks.ToArray();
                return page;
            }
            var boards = state.Boards; var board = boardKind == "score" ? boards.Score : boards.Theme;
            bool missing = boards.DailyStatus == "missing", live = !missing && board.Live && !boards.Finalizable, pending = !missing && board.Live && boards.Finalizable;
            bool unread = !missing && board.Account == null;
            page.Stepper = missing ? Stepper(Words.ArenaBoardsNoDaily, SkinTokens.TextMuted)
                : unread ? Stepper(Words.ArenaBoardsUnavailable, SkinTokens.TextMuted)
                : live ? Stepper(Words.ArenaBoardsLive, SkinTokens.Positive, SkinSlots.IconLive)
                : pending ? Stepper(Words.ArenaBoardsPending, SkinTokens.Accent)
                : Stepper(board.ClaimStatus == "claimable" && board.ExpiresAt.HasValue ? Words.ArenaBoardsSealedClaimBy(ClaimBy(board.ExpiresAt.Value)) : Words.ArenaBoardsSealed, SkinTokens.Accent);
            if (BoardPair() is PanelBlock pair) blocks.Add(pair);
            string paid = ConfirmedRewardText(state);
            if (paid != null) blocks.Add(PanelBlock.Text("Reward received", paid, SkinTokens.Positive));
            var yours = YourRow(board, PlayedOn(state.Profile, rewardDay));
            if (yours != null) blocks.Add(PanelBlock.Card("Your row card", yours));
            var rows = BoardRows(board).Concat(board.Unpaid.Select(row => new BoardRowView { Rank = row.Rank.ToString(CultureInfo.InvariantCulture),
                Player = row.Player == identity.Owner ? Words.ArenaYou : Short(row.Player), Value = Words.Number(row.Metric),
                Yours = row.Player == identity.Owner, Unofficial = true })).ToArray();
            PageAction more = rows.Length > boardRows ? PageAction(Words.ArenaBoardsMore, MoreRows, () => PageAvailable() && !Busy, "More places") :
                board.PlacesBeyond > 0 ? PageAction(Words.ArenaBoardsMore, () => _ = MorePlaces(board), () => PageAvailable() && !Busy, "More places") : null;
            var list = PanelBlock.List("Board rows", rows.Take(boardRows).ToArray(), Words.ArenaBoardsBelowUnofficial, more,
                missing ? Words.ArenaBoardsNobody : unread ? Words.ArenaBoardsUnread : live ? Words.ArenaBoardsNoRuns : Words.ArenaBoardsNoQualifying);
            list.Primary = boardRowsFrom;
            blocks.Add(list);
            if (economyActionPending || sessionActionPending) Requesting(page);
            else if (state.Pending != null) Awaiting("Rewards", page, () => PageAvailable() && !Busy);
            else if (Refused("Rewards", page, () => PageAvailable() && !Busy)) { }
            else if (pending || board.ClaimStatus == "claimable")
            {
                if (!state.Session.Current) page.Primary = Leading(Words.ArenaDeviceSetUp, () => _ = OpenSession(), () => PageAvailable() && !Busy, "Set up device", SkinSlots.IconDevice);
                else if (state.Session.Funding != "ready") page.Primary = Act(Words.ArenaDeviceTopUp, () => _ = TopUpDeposit(), () => PageAvailable() && !Busy, SkinSlots.IconPlus, "Top up deposit");
                else if (pending) page.Primary = Act(Words.ArenaBoardsSeal, () => _ = SealResults(), CanSealResults, SkinSlots.IconLock, "Seal results");
                else page.Primary = Act(Words.ArenaRewardsClaim(Sol(board.Yours.PayoutLamports)), () => _ = CollectReward(board.Kind), () => CanClaimReward(board.Kind), SkinSlots.IconTrophy,
                    "Collect " + MoneyText.Board(board.Kind, catalog));
            }
            else if (NextReward(board).HasValue)
            {
                var next = NextReward(board).Value;
                page.Primary = Act(Words.ArenaRewardsNext(next.Day == rewardDay ? MoneyText.Board(next.Kind, catalog) : BoardDay(next.Day)),
                    () => { if (next.Day == rewardDay) ShowBoard(next.Kind); else _ = OpenRewards(next.Day, next.Kind); }, () => PageAvailable() && !Busy, SkinSlots.IconTrophy, "Next reward");
            }
            page.Blocks = blocks.ToArray();
            return page;
        }
        private static string ClaimBy(long seconds) => Words.Date(DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime);
        private PanelBlock YourRow(PrizeBoard board, bool played)
        {
            var (icon, chip) = BoardIcon(board.Kind);
            string Place(uint rank) => "#" + Words.Number(rank);
            string Figure(uint rank, ulong metric) => Place(rank) + " · " + Words.Number(metric);
            if (board.Live)
            {
                var row = board.Account.Rows.FirstOrDefault(value => value.Player == identity.Owner);
                if (row == null) return played ? PanelBlock.Row("Your row", Words.ArenaYou, null, detail: Words.ArenaBoardsNoScore, icon: icon, chip: chip) : null;
                return row.Position < PageViews.LandingRowsSeeker ? null : PanelBlock.Row("Your row", Words.ArenaYou, Figure(row.Position + 1, board.Metric(row)), icon: icon, chip: chip);
            }
            if (board.Yours != null)
            {
                string payout = Sol(board.Yours.PayoutLamports);
                string detail = board.ClaimStatus == "claimed" ? Words.ArenaRewardsClaimed(payout) : board.ClaimStatus == "expired" ? Words.ArenaRewardsWindowClosed :
                    board.ExpiresAt.HasValue ? Words.ArenaRewardsClaimBy(payout, ClaimBy(board.ExpiresAt.Value)) : payout;
                return PanelBlock.Row("Your row", Words.ArenaYou, Place(board.Yours.Rank), detail: detail, icon: icon, chip: chip);
            }
            return board.Standing == null ? null :
                PanelBlock.Row("Your row", Words.ArenaYou, Figure(board.Standing.Rank, board.Standing.Metric), detail: Words.ArenaBoardsBelow, icon: icon, chip: chip);
        }
        private void MoreRows()
        {
            if (Busy) return;
            boardRowsFrom = Math.Max(0, boardRows - 3); boardRows += BoardRowsStep; Present();
        }
        private async Task MorePlaces(PrizeBoard board)
        {
            if (Busy || rewardRead == null || !rewardRead.IsCurrent) return;
            int shown = board.Rows.Count + board.Unpaid.Count;
            try { await Flow.MoreStandings(board); }
            catch (Exception error) { ZKube.Integration.Transport.ClientLog.Failure("more places", error); }
            if (this == null || !browsingRewards) return;
            boardRowsFrom = Math.Max(0, shown - 3); boardRows = Math.Max(boardRows, board.Rows.Count + board.Unpaid.Count); Present();
        }
        private (string Icon, string Chip) BoardIcon(string kind) => BoardIcon(kind, rewardDay);
        private (string Icon, string Chip) BoardIcon(string kind, uint day)
        {
            var daily = NativeEngine.Daily(day);
            if (kind == "score" || daily.Kind == 0) return (SkinSlots.GoalScore, null);
            var goal = catalog.Goal(daily.Kind, daily.Value);
            return (goal.Pictogram((byte)Protocol.Realms.Single(realm => realm.MapId == daily.Realm).GuardianAndHeight[0]), goal.chip);
        }

        private (uint Day, string Kind)[] claims = Array.Empty<(uint, string)>();
        private IdentityLease claimsLease;
        private int claimsSerial;
        private (uint Day, string Kind)[] Claims => claimsLease != null && identity.IsCurrent(claimsLease) ? claims : Array.Empty<(uint, string)>();
        private void ReadClaims() => _ = ReadClaims(++claimsSerial, identity.Lease());
        private async Task ReadClaims(int serial, IdentityLease lease)
        {
            try
            {
                var read = await Flow.ClaimableRewards(Today, now());
                if (this == null || serial != claimsSerial || !identity.IsCurrent(lease)) return;
                claims = read; claimsLease = lease; Present();
            }
            catch (Exception error) { ZKube.Integration.Transport.ClientLog.Failure("claimable rewards", error); }
        }
        private (uint Day, string Kind)? NextReward(PrizeBoard shown)
        {
            foreach (var claim in Claims.OrderBy(value => value.Day == rewardDay ? 0 : 1))
                if (claim.Day != rewardDay || claim.Kind != shown.Kind) return claim;
            return null;
        }
        private string ConfirmedRewardText(MoneyRewardState state)
        {
            var payment = rewardPayment; var result = state.PreviousOperation;
            if (payment == null || !identity.IsCurrent(payment.Owner) || payment.Day != rewardDay || string.IsNullOrEmpty(payment.Signature) ||
                result?.Signature != payment.Signature || result.Outcome != ExecutionOutcome.ConfirmedSuccess) return null;
            var board = payment.Kind == "score" ? state.Boards.Score : state.Boards.Theme;
            if (board.ClaimStatus != "claimed" || state.Profile.LadderPoints < payment.PreviousPoints ||
                state.Profile.LadderPoints - payment.PreviousPoints < payment.Points) return null;
            return Words.ArenaRewardsReceived(MoneyText.Board(payment.Kind, catalog), Sol(payment.Amount), NumberFit.Figure(payment.Points));
        }
        public Task CollectReward(string kind)
        {
            if (!CanClaimReward(kind)) return Task.CompletedTask;
            var board = RewardBoard(kind);
            var payment = new RewardPayment { Owner = identity.Lease(), Day = rewardDay, Kind = kind, Amount = board.Yours.PayoutLamports,
                Points = NativeEngine.LadderPoints(board.Account.QualifiedCount, board.Yours.Rank), PreviousPoints = rewardRead.Value.Profile.LadderPoints };
            rewardPayment = payment;
            return Act("reward claim", false, async token => (await Flow.ClaimDaily(payment.Day, kind, token)).Value, RefreshRewardPage,
                () => _ = CollectReward(kind), result => payment.Signature = result.Signature);
        }
    }
}
