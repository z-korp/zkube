using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ZKube.Core;
using ZKube.Core.Generated;
using ZKube.Local.Billing;

namespace ZKube.Local.App
{
    public enum StorePage { Home, Campaign, Level, Profile, Settings, Board, Result }

    public sealed class StoreAppFlow : IDisposable
    {
        public readonly LocalProductStore Product;
        public readonly StoreRunClient Runs;
        public readonly CampaignBilling Billing;
        private readonly ZKube.Presentation.IPlayerAccounts accounts;
        public ZKube.Presentation.PlayerAccount Account { get; private set; }
        private readonly Dictionary<string, LocalBoardActionProvider> providers = new Dictionary<string, LocalBoardActionProvider>();
        public readonly CampaignJourney Campaign;
        private CancellationTokenSource pageWait = new CancellationTokenSource();
        private long generation;
        private bool disposed;
        public StorePage Page { get; private set; }
        public LocalBoardActionProvider Provider { get; private set; }
        public string Error { get; private set; }
        public string BillingNotice { get; private set; }
        public bool StoreUnavailable { get; private set; }
        private bool unsaved;
        public bool Unsaved => unsaved || Campaign.Unsaved;
        public event Action Changed;
        public event Action<LocalBoardActionProvider> BoardOpened;
        public StoreAppFlow(LocalProductStore product, StoreRunClient runs, CampaignBilling billing, ZKube.Presentation.IPlayerAccounts accounts = null)
        {
            this.accounts = accounts ?? new ZKube.Presentation.NoPlayerAccounts();
            Product = product ?? throw new ArgumentNullException(nameof(product));
            Runs = runs ?? throw new ArgumentNullException(nameof(runs));
            Billing = billing;
            Page = StorePage.Home;
            Campaign = new CampaignJourney(product, runs, page => Go((StorePage)Enum.Parse(typeof(StorePage), page.ToString())),
                provider => { Go(StorePage.Board); BoardOpened?.Invoke(provider); });
        }
        public LocalDaily Today => Runs.Today();
        public LocalRunView TodayRun => Product.Read.DailyAttempt?.DayId == Today.DayId ? Runs.Active("daily") : null;
        public bool AttemptedToday => Product.Read.DailyAttempt?.DayId == Today.DayId;
        public string DailyAction => TodayRun != null ? Words.DailyResume : AttemptedToday ? Words.DailyViewResult : Words.DailyPlay;
        private CampaignProgressSummary Progress() => NativeEngine.CampaignProgress(Product.Read.Stars);
        public void Show(StorePage page)
        {
            Check();
            if (page == StorePage.Board || page == StorePage.Level || page == StorePage.Result) throw new ArgumentException("Use the bound page action");
            if (page == StorePage.Campaign) Campaign.Map(); else Navigate(page);
        }
        public async Task SignIn()
        {
            Check();
            ZKube.Presentation.PlayerAccount account = null;
            try { account = await accounts.SignIn(); }
            catch (Exception) { }
            if (disposed) return;
            Account = account; Changed?.Invoke();
        }
        public bool HasLeaderboard => Account != null && accounts.HasDailyLeaderboard;
        public bool LeaderboardOpening { get; private set; }
        public static string LeaderboardUnavailable => Words.LeaderboardUnavailable;
        public async Task ShowLeaderboard()
        {
            Check();
            if (!HasLeaderboard || LeaderboardOpening) return;
            long request = generation; bool opened = false;
            LeaderboardOpening = true; Error = null; Changed?.Invoke();
            try { opened = await accounts.ShowDailyLeaderboard(); }
            catch (Exception) { }
            if (disposed) return;
            LeaderboardOpening = false;
            if (!opened && Current(request)) Error = LeaderboardUnavailable;
            Changed?.Invoke();
        }
        public Task<ulong?> DailyTop() => HasLeaderboard ? accounts.DailyTop() : Task.FromResult<ulong?>(null);
        public void PlayDaily()
        {
            Check();
            if (TodayRun != null) { Open(TodayRun); return; }
            if (AttemptedToday) { Navigate(StorePage.Result); return; }
            try { Open(Runs.StartDaily()); }
            catch (Exception error)
            {
                if (TodayRun == null) throw;
                unsaved = true; Open(TodayRun, error);
            }
        }
        public bool EmblemUnlocked(byte emblem) => emblem >= 1 && emblem <= ZKube.Presentation.ProfileEmblems.Last && Progress().EmblemUnlocked[emblem] != 0;
        public void Wear(byte emblem)
        {
            Check();
            if (!EmblemUnlocked(emblem)) throw new InvalidOperationException("Earn this emblem first");
            Write(state => state.WornEmblem = emblem); Changed?.Invoke();
        }
        public void LeaveDaily()
        {
            Check(); ObservePersistence();
            var attempt = Product.Read.DailyAttempt;
            if (attempt != null && attempt.Finished && HasLeaderboard) accounts.SubmitDailyScore(attempt.DailyScore);
            Navigate(StorePage.Result);
        }
        public void LeaveHome() { Check(); ObservePersistence(); Navigate(StorePage.Home); }
        public void ObservePersistence()
        {
            if (Provider?.PersistenceFailure != null) unsaved = true;
        }
        public async Task RefreshBilling(bool purchase = false)
        {
            Check();
            if (Billing == null || Billing.Busy) return;
            long request = generation; var cancellation = pageWait.Token;
            Error = null; BillingNotice = null;
            try
            {
                var asked = purchase ? Billing.Purchase(cancellation) : Billing.Query(cancellation);
                Changed?.Invoke();
                var answer = await asked;
                if (!Current(request)) return;
                StoreUnavailable = false;
                BillingNotice = answer.Status == CampaignBillingStatus.PaymentPending ? Words.StorePaymentPending
                    : answer.Status == CampaignBillingStatus.ConfirmationPending ? Words.StoreConfirmationPending
                    : answer.Owned ? Words.StoreUnlocked : null;
            }
            catch (OperationCanceledException) { if (Current(request)) BillingNotice = Words.StoreCancelled; }
            catch (Exception error) { if (Current(request)) { UnityEngine.Debug.LogWarning("Store: " + error.Message); BillingNotice = Words.StoreUnavailable; StoreUnavailable = true; } }
            finally { if (Current(request)) Changed?.Invoke(); }
        }
        public void Report(Exception error)
        { if (!disposed) { UnityEngine.Debug.LogWarning("Page action: " + error); Error = Words.ErrorUnexpected; Changed?.Invoke(); } }
        private void Open(LocalRunUpdate update)
        { var provider = new LocalBoardActionProvider(Runs, update); providers[update.View.RunId] = provider; Open(provider); }
        private void Open(LocalRunView view, Exception unsaved = null)
        {
            if (!providers.TryGetValue(view.RunId, out var provider))
            { provider = new LocalBoardActionProvider(Runs, view, unsaved); providers[view.RunId] = provider; }
            Open(provider);
        }
        private void Open(LocalBoardActionProvider provider)
        { Provider = provider; Navigate(StorePage.Board); BoardOpened?.Invoke(provider); }
        private void Write(Action<LocalProductState> change)
        {
            var before = Product.Read;
            try { Product.Write(current => { var next = LocalProductCodec.Decode(LocalProductCodec.Encode(current)); change(next); return next; }); }
            catch { if (!ReferenceEquals(before, Product.Read)) unsaved = true; throw; }
        }
        private void Navigate(StorePage page) { Campaign.Forget(); Go(page); }
        private void Go(StorePage page)
        {
            Check();
            generation++; var old = pageWait; pageWait = new CancellationTokenSource();
            Page = page; Error = null; BillingNotice = null; old.Cancel(); old.Dispose(); Changed?.Invoke();
        }
        private bool Current(long value) => !disposed && value == generation;
        private void Check() { if (disposed) throw new ObjectDisposedException(nameof(StoreAppFlow)); }
        public void Dispose() { if (disposed) return; disposed = true; generation++; pageWait.Cancel(); pageWait.Dispose(); }
    }
}
