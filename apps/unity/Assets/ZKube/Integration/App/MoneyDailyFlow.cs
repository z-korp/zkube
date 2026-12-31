using System;
using System.Threading;
using System.Threading.Tasks;
using ZKube.Integration.Client;
using ZKube.Integration.Client.Runs;

namespace ZKube.Integration.App
{
    public sealed class MoneyDailyState
    {
        public DailyLobby Lobby { get; }
        public DailyEntryReadiness Entry { get; }
        public RunClientState Run { get; }
        internal MoneyDailyState(DailyLobby lobby, DailyEntryReadiness entry, RunClientState run)
        { Lobby = lobby; Entry = entry; Run = run; }
    }

    public sealed partial class MoneyAppFlow
    {
        public Task<MoneyRead<MoneyDailyState>> RefreshDaily(CancellationToken cancellation = default) =>
            ReadOwnerProduct(cancellation, async (lease, token) => {
                var lobby = await services.Products.CurrentDaily(token).ConfigureAwait(false);
                var run = await services.Runs.Inspect(token).ConfigureAwait(false);
                var readiness = await services.EntryReadiness.Read(token).ConfigureAwait(false);
                if (lobby.Value.DayId != readiness.Value.DayId)
                    throw new OperationCanceledException("UTC Daily changed during refresh");
                return new MoneyDailyState(lobby.Value, readiness.Value, run);
            });

        public Task<MoneyRead<MoneyRunLaunch>> StartDailyRun(CancellationToken cancellation = default) =>
            LaunchNewRun(cancellation, async (lease, token) => {
                var readiness = await services.EntryReadiness.Read(token).ConfigureAwait(false);
                if (!readiness.Value.Ready)
                    throw new InvalidOperationException("Daily entry is unavailable: " + readiness.Value.Status);
                token.ThrowIfCancellationRequested();
                var first = await CaptureRun(lease, null, scope =>
                    services.Runs.StartDaily(token, scope)).ConfigureAwait(false);
                return await OpenAcceptedRun(lease, first, token).ConfigureAwait(false);
            });
    }
}
