using System;
using System.Threading;
using System.Threading.Tasks;
using ZKube.Core;
using ZKube.Core.Generated;

namespace ZKube.Presentation
{
    public enum BoardActionKind { Move, Guardian, Reroll, Abandon }
    public readonly struct BoardAction
    {
        public readonly BoardActionKind Kind;
        public readonly byte Row, Start, Destination;
        public BoardAction(BoardActionKind kind, byte row = 0, byte start = 0, byte destination = 0)
        { Kind = kind; Row = row; Start = start; Destination = destination; }
        public RunTransition Play(CoreRunToken accepted)
        {
            var state = NativeEngine.Summary(accepted);
            switch (Kind)
            {
                case BoardActionKind.Move: return NativeEngine.PlayMove(accepted, state.ActionCounter, state.Moves, Row, Start, Destination);
                case BoardActionKind.Guardian: return NativeEngine.ApplyBonus(accepted, state.ActionCounter, Row, Start);
                case BoardActionKind.Reroll: return NativeEngine.RequestReroll(accepted, state.ActionCounter);
                case BoardActionKind.Abandon: return NativeEngine.Finish(accepted, 3);
                default: throw new ArgumentOutOfRangeException(nameof(Kind));
            }
        }
    }

    public interface IBoardActionProvider
    {
        Task<CoreRunToken> Submit(CoreRunToken accepted, BoardAction action, CancellationToken cancellation);
        Task<CoreRunToken> ResolveVrf(CoreRunToken accepted, CancellationToken cancellation);
    }

    public interface IBoardRecoveryProvider
    {
        Task<CoreRunToken> Recover(CancellationToken cancellation);
    }

    public sealed class DailyContext
    {
        public Task<ulong?> Top;
        public ulong? Best;
        public long ClosesAt;
        public Func<long> Now;
    }

    public enum Crown { Hidden, Below, Beaten }
    public static class CrownBadge
    {
        public static ulong? Top(Task<ulong?> read) =>
            read != null && read.Status == TaskStatus.RanToCompletion && read.Result is ulong top && top > 0 ? top : (ulong?)null;
        public static Crown State(ulong? top, ulong score) => top == null ? Crown.Hidden : score > top.Value ? Crown.Beaten : Crown.Below;
    }

    public sealed class BoardSession
    {
        public CoreRunToken Accepted { get; internal set; }
        public readonly BuildConfigRequest Rules;
        public readonly IBoardActionProvider Actions;
        public readonly bool Daily;
        public readonly byte RealmId;
        public readonly DailyContext DailyFacts;
        public BoardSession(CoreRunToken accepted, BuildConfigRequest rules, IBoardActionProvider actions, byte realmId,
            DailyContext daily = null)
        {
            Accepted = accepted ?? throw new ArgumentNullException(nameof(accepted));
            Rules = rules ?? throw new ArgumentNullException(nameof(rules));
            Actions = actions ?? throw new ArgumentNullException(nameof(actions));
            Daily = rules.TierPolicy == 1;
            if (!System.Linq.Enumerable.Any(Protocol.Realms, realm => realm.MapId == realmId))
                throw new ArgumentOutOfRangeException(nameof(realmId), "No authored realm has this identity");
            RealmId = realmId; DailyFacts = Daily ? daily : null;
            byte[] encoded = NativeEngine.BuildConfig(rules);
            if (!System.Linq.Enumerable.SequenceEqual(encoded, accepted.Config))
                throw new ArgumentException("HUD configuration differs from the accepted run");
            NativeEngine.Summary(accepted);
        }
    }
}
