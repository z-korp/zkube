using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ZKube.Core.Generated;
using ZKube.Integration.App;
using ZKube.Integration.Execution;
using ZKube.Integration.Transport;
using ZKube.Presentation;

namespace ZKube.Integration.Presentation
{
    public sealed partial class MoneyAppAdapter
    {
        private string refusal, refusalFamily;
        private Action refusalRetry;
        private static string StillChecking => Words.ArenaStillChecking;
        private volatile string actionStep;
        private TimeSpan followRest = TimeSpan.FromSeconds(3);
        private float followAgainAt;
        private bool slow;
        private void Slow() { slow = true; followAgainAt = UnityEngine.Time.unscaledTime + (float)followRest.TotalSeconds; }
        private PageAction Progressing()
        {
            string word = following || actionStep == "confirming" || PendingShown() ? Words.ArenaStepConfirming : actionStep == "wallet" ? Words.ArenaStepWallet : actionStep == "sending" ? Words.ArenaStepSending : Words.ArenaStepPreparing;
            return new PageAction { Label = word, Name = "Action progress", Progress = word, Short = word == Words.ArenaStepWallet ? Words.ArenaStepWalletShort : null };
        }
        private TimeSpan followEvery = TimeSpan.FromMilliseconds(500), followFor = TimeSpan.FromSeconds(120);
        private bool following, waitedOut, unread;
        private const int UnreadLooks = 3;
        private static string CouldNotConfirm(ExecutionResult result) => Words.ArenaNotConfirmed(MoneyReceiptText.Refusal(result.Failure));
        private TimeSpan FollowPause(TimeSpan elapsed) =>
            TimeSpan.FromTicks(followEvery.Ticks * (elapsed.Ticks < followEvery.Ticks * 12 ? 1 : elapsed.Ticks < followEvery.Ticks * 40 ? 2 : 4));
        private async Task<ExecutionResult> Follow(ExecutionResult result, long epoch, CancellationToken token)
        {
            if (result != null && result.Outcome != ExecutionOutcome.Pending) return result;
            bool own = result != null;
            following = true; waitedOut = false; unread = false; Present();
            try
            {
                var started = DateTime.UtcNow; int failed = 0;
                while (true)
                {
                    if (!Current(epoch)) return result;
                    if (result != null) await Task.Delay(TimeSpan.FromTicks(FollowPause(DateTime.UtcNow - started).Ticks << failed), token);
                    if (!Current(epoch)) return result;
                    var next = (await Flow.ResumePending(token, !own)).Value;
                    if (!Current(epoch) || next.Code == "no-pending-transaction") return result;
                    result = next;
                    if (result.Outcome != ExecutionOutcome.Pending) return result;
                    failed = result.Failure != null ? failed + 1 : 0;
                    if (failed >= UnreadLooks) { unread = true; return result; }
                    if (DateTime.UtcNow - started >= followFor) { waitedOut = true; return result; }
                }
            }
            finally { following = false; }
        }
        private bool PendingShown() => Family() switch {
            "Daily" => dailyRead != null && dailyRead.TryValue(out var daily) && daily.Entry.Status == "pending-transaction",
            "Kredits" => kreditRead != null && kreditRead.TryValue(out var kredits) && kredits.Pending != null,
            "Rewards" => rewardRead != null && rewardRead.TryValue(out var rewards) && rewards.Pending != null,
            "Device" => sessionRead != null && sessionRead.TryValue(out var device) && device.Pending != null,
            "Profile" => profileRead != null && profileRead.TryValue(out var profile) && profile.Pending != null,
            "Operation" => LastReceipt?.Outcome == ExecutionOutcome.Pending,
            _ => false };
        public Task FollowTransaction() => Run(async (epoch, token) => {
            string family = Family(); ClearRefusal();
            ExecutionResult result;
            try { result = await Follow(null, epoch, token); }
            catch (Exception error) when (!(error is OperationCanceledException))
            { ClientLog.Failure("follow transaction", error); if (Current(epoch)) Refuse(family, Reason(error), () => _ = FollowTransaction()); return; }
            if (!Current(epoch)) return;
            ShowReceipt(result ?? ExecutionResult.Rejected(null, "no-pending-transaction"), identity.Owner);
            if (result?.Outcome == ExecutionOutcome.Pending)
            { if (unread) Refuse(family, CouldNotConfirm(result), () => _ = FollowTransaction()); else if (waitedOut) Slow(); }
            else { slow = false; if (result != null && MoneyReceiptText.Refusal(result) is string reason) Inform(reason); }
            await RefreshVisiblePage(epoch, token);
        });
        private const long LaunchRecheckSeconds = 30;
        private long launchRecheckAt = long.MaxValue;
        private void AwaitLaunch(bool launched) => launchRecheckAt = launched ? long.MaxValue : now() + LaunchRecheckSeconds;

        private void Refuse(string family, string reason, Action retry) { refusal = reason; refusalFamily = family; refusalRetry = retry; Present(); }
        private void ClearRefusal() { refusal = null; refusalFamily = null; refusalRetry = null; }
        private string Reason(Exception error) => error is MoneyConfigurationException ? Words.ArenaNetworkConfig :
            error is WalletRequestException wallet ? MoneyReceiptText.Refusal(wallet.Code) : MoneyReceiptText.Refusal(RequestFailure.Of(error));

        private string actingOn;
        private Task Act(string action, bool device, Func<CancellationToken, Task<ExecutionResult>> request,
            Func<long, CancellationToken, Task> readBack, Action retry, Action<ExecutionResult> sent = null)
        {
            string family = Family(); var lease = identity.Lease();
            return Run(async (epoch, token) => {
                if (device) sessionActionPending = true; else economyActionPending = true;
                actingOn = family;
                ClearRefusal(); actionStep = null; slow = false; Present();
                try
                {
                    ExecutionResult result = null; string reason;
                    try
                    {
                        result = await Follow(await request(CancellationToken.None), epoch, token);
                        reason = MoneyReceiptText.Refusal(result);
                        if (result.Outcome == ExecutionOutcome.Pending && waitedOut) Slow();
                        if (result.Outcome == ExecutionOutcome.Pending && unread) { reason = CouldNotConfirm(result); retry = () => _ = FollowTransaction(); }
                    }
                    catch (Exception error) when (!(error is OperationCanceledException)) { ClientLog.Failure(action, error); reason = Reason(error); }
                    if (result != null) sent?.Invoke(result);
                    if (!identity.IsCurrent(lease)) return;
                    if (result != null && (result.Code == "account-changed" || result.Code == "authorization-required"))
                    { await Disconnect(false); Refuse("Connect", reason, () => _ = Connect()); return; }
                    if (result != null) ShowReceipt(result, lease.Owner);
                    if (reason != null) Refuse(family, reason, retry);
                    if (Current(epoch)) await readBack(epoch, token);
                }
                finally
                {
                    if (device) sessionActionPending = false; else economyActionPending = false;
                    actionStep = null; actingOn = null;
                    if (Current(epoch)) Present();
                    else if (device) sessionReadbackNeeded = true; else economyReadbackNeeded = true;
                }
            });
        }

        private string RefusalOn(string family) => refusalFamily == family ? refusal : null;
        private string RefusalFor(string family) { string reason = RefusalOn(family); if (reason != null) refusalDrawn = true; return reason; }
        private bool refusalDrawn;
        private static PanelBlock RefusalLine(string reason) => PanelBlock.Text("Action refused", reason, SkinTokens.Negative, true);
        private bool Refused(string family, PanelPageView page, Func<bool> available)
        {
            if (RefusalFor(family) == null) return false;
            page.Reason = RefusalLine(refusal);
            page.Primary = PageAction(Words.ActionTryAgain, refusalRetry, available, "Try again", SkinSlots.IconRetry);
            return true;
        }
        private void Requesting(PanelPageView page)
        {
            if (slow) page.Reason = PanelBlock.Text("Action slow", StillChecking, SkinTokens.TextMuted, true);
            page.Primary = Progressing();
            page.Destructive = Disconnecting();
        }
        private void Awaiting(string family, PanelPageView page, Func<bool> available)
        {
            if (Refused(family, page, available)) return;
            if (slow) page.Reason = PanelBlock.Text("Action slow", StillChecking, SkinTokens.TextMuted, true);
            page.Primary = Progressing();
        }
        private void OpensSoon(PanelPageView page)
        {
            page.Blocks = new[] { PanelBlock.Title(Words.ArenaStatusOpensSoon, centered: true),
                PanelBlock.Card("Opens soon card", PanelBlock.Row("Campaign open", Words.ModeCampaign, Words.ArenaOpen, tagToken: SkinTokens.Positive)) };
            page.Primary = Leading(Words.ArenaPlayCampaign, () => _ = OpenCampaign(), () => PageAvailable(), "Play Campaign", SkinSlots.IconPlay);
        }
    }
}
