using System;
using System.Collections;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using ZKube.Core;
using ZKube.Core.Generated;

namespace ZKube.Presentation.Tests
{
    public sealed class BoardPresentationTests
    {
        private GameObject root;
        private BoardController board;
        private BoardHarness evidence;

        [UnitySetUp] public IEnumerator SetUp()
        {
            root = new GameObject("Presentation test board"); board = root.AddComponent<BoardController>();
            evidence = root.AddComponent<BoardHarness>(); evidence.AutoStart = false;
            evidence.Load("realm-8-daily");
            yield return Wait(() => ZKube.Tests.Presentation.BoardTestState.Idle(board) && !board.Busy);
            board.SetMuted(true); board.SetReducedMotion(true);
        }
        [UnityTearDown] public IEnumerator TearDown()
        { UnityEngine.Object.Destroy(root); yield return null; }
        private IEnumerator Wait(Func<bool> condition)
        {
            float deadline = Time.realtimeSinceStartup + 20;
            while (!condition())
            {
                if (Time.realtimeSinceStartup > deadline) Assert.Fail("Timed out waiting for native board readiness: " + "Board is still busy or loading");
                yield return null;
            }
        }
        private IEnumerator Load(string name)
        {
            evidence.Load(name); yield return Wait(() => ZKube.Tests.Presentation.BoardTestState.Idle(board) && !board.Busy);
            CollectionAssert.AreEqual(NativeEngine.Summary(board.Session.Accepted).Grid, board.View.DisplayGrid);
        }
        [UnityTest] public IEnumerator ReadinessRequiresBoundStateAndAValidRenderedView()
        {
            var empty = new GameObject("Unbound board"); var unbound = empty.AddComponent<BoardController>();
            yield return null;
            Assert.IsFalse(ZKube.Tests.Presentation.BoardTestState.Idle(unbound), "An unbound board selects no implicit realm");
            Assert.IsFalse(unbound.PresentationInitialized); Assert.That(unbound.Session, Is.Null);
            UnityEngine.Object.Destroy(empty); yield return null;
            yield return Load("realm-8-daily");
            Assert.IsTrue(ZKube.Tests.Presentation.BoardTestState.Idle(board));
            board.RefreshLayout(); yield return null; yield return null;
            yield return Wait(() => ZKube.Tests.Presentation.BoardTestState.Idle(board));
            UnityEngine.Object.Destroy(board.View.gameObject); yield return null;
            Assert.IsFalse(ZKube.Tests.Presentation.BoardTestState.Idle(board), "A stale controller flag cannot outlive its view");
        }

        [UnityTest] public IEnumerator EmptyGuardianCannotBeSpentAndRerollHasAnAcceptanceBoundary()
        {
            yield return Load("realm-8-daily");
            Assert.AreEqual(0, board.State.BonusCharges); Assert.IsFalse(board.View.GuardianEnabled);
            Assert.AreEqual(1, board.State.RerollCharges);
            uint before = board.State.ActionCounter;
            evidence.Click("Reroll action"); board.ConfirmReroll();
            Assert.IsTrue(board.Busy);
            Assert.AreEqual(before, board.State.ActionCounter, "A clicked intent has not yet been accepted");
            Assert.AreEqual("", board.View.StatusText, "A pending action shows no protocol words");
            Assert.IsFalse(board.View.AwaitingShown, "An immediate result shows no waiting indicator");
            Assert.IsFalse(board.View.RerollEnabled);
            yield return Wait(() => !board.Busy);
            Assert.AreEqual(before + 1, board.State.ActionCounter);
            Assert.AreEqual(0, board.State.RerollCharges);
            Assert.AreEqual(0, board.State.Moves, "Reroll is accepted independently of a move");
            Assert.AreEqual((byte)CorePhase.Playing, board.State.Phase);
        }

        [UnityTest] public IEnumerator NativeFixtureJourneyUsesRealDragAndOrderedTrace()
        {
            yield return Load("realm-8-daily");
            yield return evidence.PlayNextInput();
            ushort before = board.State.Moves;
            yield return evidence.PlayNextInput();
            Assert.AreEqual(before + 1, board.State.Moves);
            CollectionAssert.AreEqual(NativeEngine.Summary(board.Session.Accepted).Grid, board.View.DisplayGrid);
            Assert.IsFalse(board.Busy);
        }

        [UnityTest] public IEnumerator CampaignStarsComeFromNativeMomentAndCumulativeLatches()
        {
            foreach (var expected in new[] { ("score-latch", 1), ("shape-latch", 2), ("blow-latch", 4), ("all-star-completion", 7) })
            {
                yield return Load(expected.Item1);
                Assert.AreEqual(0, board.State.LatchedStarSources);
                yield return evidence.PlayNextInput();
                Assert.AreEqual(expected.Item2, board.State.LatchedStarSources);
                CollectionAssert.AreEqual(board.State.Grid, board.View.DisplayGrid);
            }
            Assert.AreEqual((byte)CorePhase.LevelComplete, board.State.Phase);
        }

        [UnityTest] public IEnumerator BonusFamiliesUseTheirNativeRemovalMasks()
        {
            foreach (string family in new[] { "Hammer", "Totem", "Wave" })
            {
                yield return Load(family + "-perfect-clear-continuation");
                Assert.IsTrue(board.View.GuardianEnabled);
                uint action = board.State.ActionCounter;
                yield return evidence.PlayNextInput();
                Assert.AreEqual(action + 1, board.State.ActionCounter);
                Assert.AreEqual(0, board.State.BonusCharges);
                CollectionAssert.AreEqual(board.State.Grid, board.View.DisplayGrid);
            }
        }

        [UnityTest] public IEnumerator EndingARunAsksWithItsCostAndSaysOnlyWhatIsTrue()
        {
            yield return Load("realm-8-campaign");
            TMP_Text Text(string name) => board.View.GetComponentsInChildren<TMP_Text>().SingleOrDefault(t => t.name == name);
            UnityEngine.UI.Image Image(string name) => board.View.GetComponentsInChildren<UnityEngine.UI.Image>().SingleOrDefault(i => i.name == name);
            Assert.AreEqual(0, board.State.ActionCounter);
            evidence.Click("Pause"); yield return null;
            Assert.AreEqual("Paused", Text("Screen title").text);
            StringAssert.StartsWith("Level ", Text("Screen subtitle").text);
            Assert.AreEqual(SkinSlots.ButtonPrimary, Image("Dialog Resume").sprite.name.Replace("(Clone)", ""));
            Assert.AreEqual(SkinSlots.ButtonSecondary, Image(PauseDialog.Home).sprite.name.Replace("(Clone)", ""));
            Assert.IsNotNull(Image("Dialog End run").transform.Find("Dialog End run rim"), "End run is the quiet outline");
            Assert.AreEqual(SkinSlots.IconFlag, Image("Dialog End run icon").sprite.name.Replace("(Clone)", ""));
            evidence.Click("Dialog End run"); yield return null;
            Assert.AreEqual("End this run?", Text("Screen title").text);
            Assert.AreEqual("An ended run keeps no stars.", Text("Dialog cost").text);
            Assert.IsNull(Text("Dialog details"), "The cost is the only line");
            Assert.AreEqual(SkinSlots.ButtonPrimary, Image("Dialog Keep playing").sprite.name.Replace("(Clone)", ""), "Keeping on is the lit choice");
            Assert.IsNull(Image("Dialog guardian"), "The HUD's guardian is the only one");
            evidence.Click("Dialog Keep playing"); yield return null;
            Assert.IsFalse(board.Paused);
            yield return evidence.PlayNextInput(); yield return Wait(() => ZKube.Tests.Presentation.BoardTestState.Idle(board));
            Assert.Greater(board.State.ActionCounter, 0);
            evidence.Click("Pause"); yield return null; evidence.Click("Dialog End run"); yield return null;
            Assert.AreEqual("An ended run keeps no stars.", Text("Dialog cost").text, "Actions change nothing a Campaign run keeps");
            Assert.IsNull(Text("Dialog details"));
            evidence.Click("Dialog Keep playing");
        }
        [UnityTest] public IEnumerator EndingADailySaysWhatItsScoreBecomes()
        {
            yield return Load("realm-8-daily");
            TMP_Text Text(string name) => board.View.GetComponentsInChildren<TMP_Text>().SingleOrDefault(t => t.name == name);
            Assert.AreEqual(0, board.State.ActionCounter);
            evidence.Click("Pause"); yield return null;
            StringAssert.StartsWith("Daily · ", Text("Screen subtitle").text);
            Assert.IsNotNull(Text("Multiplier value"));
            evidence.Click("Dialog End run"); yield return null;
            Assert.AreEqual("Today’s run ends with no score.", Text("Dialog cost").text);
            StringAssert.DoesNotContain("star", Text("Dialog cost").text);
            evidence.Click("Dialog Keep playing"); yield return null;
            yield return evidence.PlayNextInput(); yield return Wait(() => ZKube.Tests.Presentation.BoardTestState.Idle(board));
            Assert.Greater(board.State.ActionCounter, 0);
            evidence.Click("Pause"); yield return null; evidence.Click("Dialog End run"); yield return null;
            Assert.AreEqual("Your score so far counts for today.", Text("Dialog cost").text);
            Assert.IsNull(Text("Dialog details"));
            evidence.Click("Dialog Keep playing");
        }

        [UnityTest] public IEnumerator HomeLeavesTheBoardWithItsRunAndWaitsForAnActionBeingConfirmed()
        {
            yield return Load("realm-8-daily");
            byte[] before = (byte[])board.Session.Accepted.State.Clone();
            int homes = 0, exits = 0; board.Host = new BoardHostHooks { Home = () => homes++, Exit = () => exits++ };
            evidence.Click("Pause"); yield return null;
            evidence.Click(PauseDialog.Home);
            Assert.AreEqual(1, homes); Assert.AreEqual(0, exits);
            CollectionAssert.AreEqual(before, board.Session.Accepted.State, "Leaving ends nothing");
            Assert.AreEqual((byte)CorePhase.Playing, board.State.Phase);
            Assert.IsFalse(board.View.GetComponentsInChildren<UnityEngine.UI.Button>().Any(button => button.name == PauseDialog.Home), "The pause closed");

            var held = new HeldAction(board.Session.Actions);
            board.Bind(new BoardSession(board.Session.Accepted, board.Session.Rules, held, board.Session.RealmId));
            yield return Wait(() => ZKube.Tests.Presentation.BoardTestState.Idle(board));
            board.Host = new BoardHostHooks { Exit = () => exits++ };
            evidence.Click("Reroll action"); board.ConfirmReroll(); Assert.IsTrue(board.Busy);
            board.Pause(); yield return null;
            evidence.Click(PauseDialog.Home);
            Assert.AreEqual(0, exits, "The reroll is still being confirmed");
            held.Release.SetResult(true);
            yield return Wait(() => exits == 1);
            Assert.AreEqual(1u, board.State.ActionCounter, "The action it waited for was accepted");
            Assert.AreEqual(1, homes, "A host without a Home leaves by its Exit");
        }
        [UnityTest] public IEnumerator ADailysPauseSaysWhenItClosesOnlyInItsLastHour()
        {
            long now = 1_000_000;
            TMP_Text Text(string name) => board.View.GetComponentsInChildren<TMP_Text>().SingleOrDefault(t => t.name == name);
            foreach (var (left, words) in new[] { (PauseDialog.ClosesSoonSeconds + 1, null), (PauseDialog.ClosesSoonSeconds, "Closes in 60 min"), (41 * 60 + 1, "Closes in 42 min"), (1L, "Closes in 1 min") })
            {
                evidence.Daily = new DailyContext { ClosesAt = now + left, Now = () => now };
                yield return Load("realm-8-daily");
                evidence.Click("Pause"); yield return null;
                StringAssert.StartsWith("Daily · ", Text("Screen subtitle").text);
                Assert.AreEqual(words, Text(PauseDialog.ClosesName)?.text, left + " s before the day closes");
                evidence.Click("Dialog Resume"); yield return null;
            }
            evidence.Daily = null;
            yield return Load("realm-8-campaign");
            evidence.Click("Pause"); yield return null;
            StringAssert.StartsWith("Level ", Text("Screen subtitle").text); Assert.IsNull(Text(PauseDialog.ClosesName));
        }

        [UnityTest] public IEnumerator PauseControlsPreserveAcceptedState()
        {
            yield return Load("realm-8-campaign");
            byte[] before = (byte[])board.Session.Accepted.State.Clone();
            evidence.Click("Pause"); Assert.IsTrue(board.Paused);
            var hit = new PointerEventData(EventSystem.current) { position = board.View.Layout.Board.center };
            var hits = new System.Collections.Generic.List<RaycastResult>(); EventSystem.current.RaycastAll(hit, hits);
            Assert.AreEqual("Modal input shield", hits[0].gameObject.name);
            yield return null;
            evidence.Click("Dialog Sound: off"); Assert.IsFalse(board.Muted);
            yield return null;
            evidence.Click("Dialog Sound: on"); Assert.IsTrue(board.Muted);
            yield return null;
            evidence.Click("Dialog Reduced motion: on"); Assert.IsFalse(board.ReducedMotion);
            yield return null;
            evidence.Click("Dialog Resume"); Assert.IsFalse(board.Paused);
            CollectionAssert.AreEqual(before, board.Session.Accepted.State);
        }

        [UnityTest] public IEnumerator AnObservedStateIsShownWithoutTraceAndNotifiesAcceptanceOnlyOnce()
        {
            yield return Load("realm-8-daily");
            var initial = board.Session.Accepted;
            var reroll = NativeEngine.RequestReroll(initial, board.State.ActionCounter);
            var arrived = NativeEngine.ApplyVrf(reroll.Token, board.State.LastVrfCounter + 1, Enumerable.Repeat((byte)9, 32).ToArray());
            int notifications = 0; board.Host.Accepted += _ => notifications++;
            board.Observe(arrived.Token);
            CollectionAssert.AreEqual(arrived.Token.State, board.Session.Accepted.State);
            CollectionAssert.AreEqual(NativeEngine.Summary(arrived.Token).Grid, board.View.DisplayGrid);
            Assert.AreEqual(1, notifications);
            board.Observe(arrived.Token);
            Assert.AreEqual(1, notifications, "An identical observed state is not a second accepted action");
        }

        private sealed class UncertainProvider : IBoardActionProvider, IBoardRecoveryProvider
        {
            public readonly TaskCompletionSource<CoreRunToken> Result = new TaskCompletionSource<CoreRunToken>();
            public int Submits, Recoveries;
            public Task<CoreRunToken> Submit(CoreRunToken accepted, BoardAction action, CancellationToken cancellation)
            { Submits++; return Task.FromException<CoreRunToken>(new TimeoutException("Synthetic uncertain submission")); }
            public Task<CoreRunToken> ResolveVrf(CoreRunToken accepted, CancellationToken cancellation)
                => Task.FromException<CoreRunToken>(new InvalidOperationException("Unexpected randomness request"));
            public Task<CoreRunToken> Recover(CancellationToken cancellation) =>
                ++Recoveries == 1 ? Task.FromException<CoreRunToken>(new TimeoutException("Synthetic unread run")) : Result.Task;
        }
        [UnityTest] public IEnumerator RecoveryRemainsUsableAfterReflowAndOnlyOneCheckCanRun()
        {
            yield return Load("realm-8-daily"); var original = board.Session;
            var provider = new UncertainProvider();
            board.Bind(new BoardSession(original.Accepted, original.Rules, provider, original.RealmId));
            yield return Wait(() => ZKube.Tests.Presentation.BoardTestState.Idle(board)); evidence.Click("Reroll action"); board.ConfirmReroll();
            yield return Wait(() => !board.Busy); Assert.IsTrue(board.RecoveryRequired); Assert.AreEqual(1, provider.Recoveries);
            board.SetTextScale(1.3f); yield return null;
            Assert.IsTrue(board.View.GetComponentsInChildren<TMP_Text>().Any(text => text.text == "Recover run"));
            evidence.Click("Dialog Recover run"); board.Recover();
            Assert.AreEqual(2, provider.Recoveries); Assert.IsTrue(board.Busy); Assert.IsFalse(ZKube.Tests.Presentation.BoardTestState.Idle(board));
            board.Reroll(); Assert.AreEqual(1, provider.Submits);
            provider.Result.SetResult(original.Accepted);
            yield return Wait(() => ZKube.Tests.Presentation.BoardTestState.Idle(board));
            Assert.AreEqual(1, provider.Submits); Assert.IsFalse(board.RecoveryRequired);
            CollectionAssert.AreEqual(original.Accepted.State, board.Session.Accepted.State);
        }
        [UnityTest] public IEnumerator ReplacedRunRecoveryOffersExitWithoutReplacingAcceptedState()
        {
            yield return Load("realm-8-daily"); var original = board.Session;
            var provider = new UncertainProvider();
            board.Bind(new BoardSession(original.Accepted, original.Rules, provider, original.RealmId));
            yield return Wait(() => ZKube.Tests.Presentation.BoardTestState.Idle(board)); evidence.Click("Reroll action"); board.ConfirmReroll();
            yield return Wait(() => !board.Busy); yield return null;
            evidence.Click("Dialog Recover run"); provider.Result.SetResult(null);
            yield return Wait(() => !board.Busy); yield return null;
            Assert.IsTrue(board.RecoveryRequired); Assert.IsFalse(ZKube.Tests.Presentation.BoardTestState.Idle(board));
            int exits = 0; board.Host.Exit += () => exits++;
            evidence.Click("Dialog Back to my runs");
            Assert.AreEqual(1, exits); Assert.AreEqual(2, provider.Recoveries);
            CollectionAssert.AreEqual(original.Accepted.State, board.Session.Accepted.State);
        }

        private sealed class CrossedResponse : IBoardActionProvider
        {
            public Task<CoreRunToken> Submit(CoreRunToken accepted, BoardAction action, CancellationToken cancellation)
            {
                var foreign = BoardHarness.Fixtures.Single(f => f.name == "realm-8-campaign");
                var token = new CoreRunToken(BoardHarness.Hex(foreign.configHex), BoardHarness.Hex(foreign.initialStateHex));
                return Task.FromResult(NativeEngine.ApplyVrf(token, 1, Enumerable.Repeat((byte)8, 32).ToArray()).Token);
            }
            public Task<CoreRunToken> ResolveVrf(CoreRunToken accepted, CancellationToken cancellation)
                => throw new InvalidOperationException("Unexpected randomness request");
        }
        [UnityTest] public IEnumerator CrossedProviderResponseCannotReplaceTheAcceptedRun()
        {
            yield return Load("realm-8-daily");
            var accepted = board.Session.Accepted;
            board.Bind(new BoardSession(accepted, board.Session.Rules, new CrossedResponse(), board.Session.RealmId));
            yield return Wait(() => ZKube.Tests.Presentation.BoardTestState.Idle(board));
            evidence.Click("Reroll action"); board.ConfirmReroll(); yield return Wait(() => !board.Busy);
            CollectionAssert.AreEqual(accepted.Config, board.Session.Accepted.Config);
            CollectionAssert.AreEqual(accepted.State, board.Session.Accepted.State);
            Assert.IsFalse(board.View.RerollEnabled, "Unknown crossed acceptance must recover before retrying");
            StringAssert.Contains("recover", board.View.StatusText);
        }

        private sealed class HeldAction : IBoardActionProvider
        {
            private readonly IBoardActionProvider inner;
            public readonly TaskCompletionSource<bool> Release = new TaskCompletionSource<bool>();
            public HeldAction(IBoardActionProvider inner) { this.inner = inner; }
            public async Task<CoreRunToken> Submit(CoreRunToken accepted, BoardAction action, CancellationToken cancellation)
            { await Release.Task; return await inner.Submit(accepted, action, cancellation); }
            public Task<CoreRunToken> ResolveVrf(CoreRunToken accepted, CancellationToken cancellation)
                => inner.ResolveVrf(accepted, cancellation);
        }
        private sealed class RecordingAction : IBoardActionProvider
        {
            private readonly IBoardActionProvider inner;
            public readonly System.Collections.Generic.List<BoardAction> Submitted = new System.Collections.Generic.List<BoardAction>();
            public RecordingAction(IBoardActionProvider inner) { this.inner = inner; }
            public Task<CoreRunToken> Submit(CoreRunToken accepted, BoardAction action, CancellationToken cancellation)
            { Submitted.Add(action); return inner.Submit(accepted, action, cancellation); }
            public Task<CoreRunToken> ResolveVrf(CoreRunToken accepted, CancellationToken cancellation)
                => inner.ResolveVrf(accepted, cancellation);
        }
        [UnityTest] public IEnumerator ADraggedBlockStopsAgainstItsNeighbourInsteadOfPassingThrough()
        {
            yield return Load("realm-8-daily");
            var recording = new RecordingAction(board.Session.Actions);
            board.Bind(new BoardSession(board.Session.Accepted, board.Session.Rules, recording, board.Session.RealmId));
            yield return Wait(() => ZKube.Tests.Presentation.BoardTestState.Idle(board));
            var grid = board.State.Grid;
            int row = -1, start = -1, width = 0, stop = -1;
            for (int r = 0; r < 10 && row < 0; r++)
                for (int c = 0; c < 8;)
                {
                    int w = grid[r * 8 + c]; if (w == 0) { c++; continue; }
                    int end = c;
                    while (end + w < 8 && grid[r * 8 + end + w] == 0) end++;
                    if (end > c && end + w < 8) { row = r; start = c; width = w; stop = end; break; }
                    c += w;
                }
            Assume.That(row, Is.GreaterThanOrEqualTo(0), "The fixture needs a block with a gap before a neighbour");
            var from = board.View.Layout.CellCenter(row, start, width);
            var beyond = new Vector2(board.View.Layout.Board.xMax - 1, from.y);
            yield return evidence.Drag(from, beyond);
            yield return Wait(() => !board.Busy);
            Assert.AreEqual(1, recording.Submitted.Count);
            Assert.AreEqual(stop, recording.Submitted[0].Destination, "The drop lands in the last free cell before the neighbour");
        }
        [UnityTest] public IEnumerator ASlowResultShowsTheWordlessIndicatorOnlyAfterItsDelay()
        {
            yield return Load("realm-8-daily");
            var held = new HeldAction(board.Session.Actions);
            board.Bind(new BoardSession(board.Session.Accepted, board.Session.Rules, held, board.Session.RealmId));
            yield return Wait(() => ZKube.Tests.Presentation.BoardTestState.Idle(board));
            evidence.Click("Reroll action"); board.ConfirmReroll(); Assert.IsTrue(board.Busy);
            for (float end = Time.realtimeSinceStartup + BoardView.AwaitDelay * .5f; Time.realtimeSinceStartup < end;) yield return null;
            Assert.IsFalse(board.View.AwaitingShown, "A short wait shows nothing");
            for (float end = Time.realtimeSinceStartup + BoardView.AwaitDelay; Time.realtimeSinceStartup < end;) yield return null;
            Assert.IsTrue(board.View.AwaitingShown, "A long wait shows the quiet indicator");
            Assert.AreEqual("", board.View.StatusText, "The indicator has no words");
            held.Release.SetResult(true); yield return Wait(() => !board.Busy);
            Assert.IsFalse(board.View.AwaitingShown);
        }
        private sealed class HeldRefusal : IBoardActionProvider
        {
            public readonly TaskCompletionSource<bool> Release = new TaskCompletionSource<bool>();
            public async Task<CoreRunToken> Submit(CoreRunToken accepted, BoardAction action, CancellationToken cancellation)
            { await Release.Task; return accepted; }
            public Task<CoreRunToken> ResolveVrf(CoreRunToken accepted, CancellationToken cancellation)
                => Task.FromException<CoreRunToken>(new InvalidOperationException("Unexpected randomness request"));
        }
        [UnityTest] public IEnumerator ASwipeQueuedOnTheMovedBoardPlaysOnceAcceptedAndIsDroppedIfTheBoardSettlesElsewhere()
        {
            foreach (bool refused in new[] { false, true })
            {
                yield return Load("realm-8-daily"); yield return evidence.PlayNextInput();
                var held = new HeldAction(board.Session.Actions); var refusal = new HeldRefusal();
                board.Bind(new BoardSession(board.Session.Accepted, board.Session.Rules, refused ? (IBoardActionProvider)refusal : held, board.Session.RealmId));
                yield return Wait(() => ZKube.Tests.Presentation.BoardTestState.Idle(board));
                var accepted = (byte[])board.State.Grid.Clone();
                var move = evidence.Current.steps.First(s => s.operation == NativeOperation.PlayMove);
                int width = board.State.Grid[move.row * 8 + move.start];
                uint action = board.State.ActionCounter;
                yield return evidence.Drag(board.View.Layout.CellCenter(move.row, move.start, width), board.View.Layout.CellCenter(move.row, move.destination, width));
                Assert.IsTrue(board.Busy);
                var played = NativeEngine.Summary(new BoardAction(BoardActionKind.Move, move.row, move.start, move.destination).Play(board.Session.Accepted).Token).Grid;
                yield return Wait(() => ZKube.Tests.Presentation.BoardTestState.Settled(board.View, played));
                Assert.AreEqual(action, board.State.ActionCounter);
                int row = -1, start = -1, size = 0;
                for (int r = 0; r < 10 && row < 0; r++)
                    for (int c = 0; c < 8;)
                    {
                        int w = played[r * 8 + c]; if (w == 0) { c++; continue; }
                        if (c + w < 8 && played[r * 8 + c + w] == 0) { row = r; start = c; size = w; break; }
                        c += w;
                    }
                Assume.That(row, Is.GreaterThanOrEqualTo(0), "The fixture needs a block with a free cell beside it");
                yield return evidence.Drag(board.View.Layout.CellCenter(row, start, size), board.View.Layout.CellCenter(row, start + 1, size));
                StringAssert.Contains("queued", board.View.StatusText);
                Assert.AreEqual(action, board.State.ActionCounter);
                if (refused) refusal.Release.SetResult(true); else held.Release.SetResult(true);
                yield return Wait(() => !board.Busy);
                if (refused)
                {
                    Assert.AreEqual(action, board.State.ActionCounter, "Neither swipe counted");
                    CollectionAssert.AreEqual(accepted, board.View.DisplayGrid, "The board is back on the accepted run");
                    Assert.AreEqual(BoardNotices.Text(BoardNotice.Settled), board.View.StatusText);
                }
                else
                {
                    Assert.AreEqual(action + 2, board.State.ActionCounter, "The move, then the swipe queued on it");
                    Assert.IsEmpty(board.View.StatusText);
                    Assert.IsTrue(ZKube.Tests.Presentation.BoardTestState.Settled(board.View, board.State.Grid));
                }
            }
        }
        [UnityTest] public IEnumerator AnimationEnabledEndsWithEverySpriteAtItsNativeCell()
        {
            yield return Load("realm-8-daily"); board.SetReducedMotion(false);
            yield return evidence.PlayNextInput(); yield return evidence.PlayNextInput();
            Assert.Greater(board.State.Moves, 0);
            Assert.IsTrue(ZKube.Tests.Presentation.BoardTestState.Settled(board.View, NativeEngine.Summary(board.Session.Accepted).Grid));
        }
        [UnityTest] public IEnumerator VisibleGlyphsPauseGeometryAndSessionAudioAreAvailable()
        {
            yield return Load("realm-8-daily");
            Assert.AreEqual(1, UnityEngine.Object.FindObjectsByType<AudioListener>(FindObjectsSortMode.None).Count(l => l.enabled && l.gameObject.activeInHierarchy));
            foreach (var label in board.View.GetComponentsInChildren<TMP_Text>())
            {
                string printable = new string(label.text.Where(c => !char.IsControl(c)).ToArray());
                Assert.IsTrue(label.font.HasCharacters(printable, out uint[] missing, true, true), label.name + " missing " + string.Join(",", missing ?? Array.Empty<uint>()));
            }
            var icons = board.View.GetComponentsInChildren<UnityEngine.UI.Image>().Where(i => i.name.EndsWith(" icon", StringComparison.Ordinal) && i.name != "Moves icon").ToArray();
            CollectionAssert.AreEquivalent(new[] { "Guardian action icon", "Reroll action icon", "Pause icon" }, icons.Select(i => i.name));
            Assert.AreEqual(0, board.State.BonusCharges); Assert.AreEqual(1, board.State.RerollCharges);
            string tablet = new[] { SkinSlots.IconHammerEmpty, SkinSlots.IconTotemEmpty, SkinSlots.IconWaveEmpty }[board.State.BonusType - 1];
            Assert.AreEqual((byte)Protocol.Realms.Single(realm => realm.MapId == 8).GuardianAndHeight[0], board.State.BonusType);
            CollectionAssert.AreEquivalent(new[] { tablet, SkinSlots.IconReroll, SkinSlots.IconPause }, icons.Select(i => i.sprite.name.Replace("(Clone)", "")));
            foreach (var icon in icons)
            {
                Assert.IsFalse(icon.raycastTarget, icon.name + " must use its enclosing button hit target");
                Assert.IsNotNull(icon.GetComponentInParent<UnityEngine.UI.Button>());
                Assert.IsTrue(icon.isActiveAndEnabled, icon.name + " must be drawn");
            }
            Assert.IsNull(board.View.GetComponentInChildren<Camera>().GetComponent<AudioListener>(), "Camera/view recreation must not add a listener to the app's one");
        }
        [UnityTest] public IEnumerator ReflowPreservesInputAndOneAudioListenerAfterTheOldViewIsDestroyed()
        {
            yield return Load("realm-8-daily");
            var events = EventSystem.current;
            board.RefreshLayout(); yield return null;
            Assert.AreSame(events, EventSystem.current);
            Assert.AreEqual(1, UnityEngine.Object.FindObjectsByType<AudioListener>(FindObjectsSortMode.None).Count(l => l.enabled && l.gameObject.activeInHierarchy));
            evidence.Click("Reroll action"); board.ConfirmReroll(); yield return Wait(() => !board.Busy);
            Assert.AreEqual(0, board.State.RerollCharges);
        }

    }
}
