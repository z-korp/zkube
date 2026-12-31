using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ZKube.Core;
using ZKube.Integration;
using ZKube.Integration.Client.Runs;

namespace ZKube.Presentation
{
    public sealed class RunBoardActionProvider : IBoardActionProvider, IBoardRecoveryProvider
    {
        private readonly RunPresentationBinding binding;
        private readonly Func<CoreRunToken, RunClientAction, byte, byte, byte, CancellationToken, Task<RunClientState>> submit;
        private readonly Func<CancellationToken, Task<RunClientState>> resolve, recover, settle;
        public RunBoardActionProvider(RunPresentationBinding binding,
            Func<CoreRunToken, RunClientAction, byte, byte, byte, CancellationToken, Task<RunClientState>> submit,
            Func<CancellationToken, Task<RunClientState>> resolve,
            Func<CancellationToken, Task<RunClientState>> recover,
            Func<CancellationToken, Task<RunClientState>> settle)
        {
            this.binding = binding ?? throw new ArgumentNullException(nameof(binding));
            this.submit = submit ?? throw new ArgumentNullException(nameof(submit));
            this.resolve = resolve ?? throw new ArgumentNullException(nameof(resolve));
            this.recover = recover ?? throw new ArgumentNullException(nameof(recover));
            this.settle = settle ?? throw new ArgumentNullException(nameof(settle));
        }
        public BoardSession Bind(RunClientState state, DailyContext daily = null) =>
            new BoardSession(binding.Accept(state), binding.Rules, this, binding.RealmId, daily);
        public Task<RunClientState> FinishAndSettle(CancellationToken cancellation) =>
            settle(cancellation);
        public async Task<CoreRunToken> Recover(CancellationToken cancellation)
        {
            var observed = await recover(cancellation);
            return observed.Token == null ? null : binding.Accept(observed);
        }
        public async Task<CoreRunToken> Submit(CoreRunToken accepted, BoardAction action, CancellationToken cancellation) =>
            binding.Accept(await submit(accepted, Convert(action.Kind), action.Row, action.Start, action.Destination, cancellation));
        public async Task<CoreRunToken> ResolveVrf(CoreRunToken accepted, CancellationToken cancellation)
        {
            var token = binding.Accept(await resolve(cancellation));
            if (token.State.SequenceEqual(accepted.State)) throw new InvalidOperationException("The next row has not arrived yet");
            return token;
        }
        private static RunClientAction Convert(BoardActionKind kind)
        {
            switch (kind)
            {
                case BoardActionKind.Move: return RunClientAction.Move;
                case BoardActionKind.Guardian: return RunClientAction.Guardian;
                case BoardActionKind.Reroll: return RunClientAction.Reroll;
                case BoardActionKind.Abandon: return RunClientAction.Abandon;
                default: throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }
    }
}
