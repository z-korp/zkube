using System;
using System.Collections;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using ZKube.Core;
using ZKube.Core.Generated;

namespace ZKube.Presentation.Tests
{
    public sealed class BoardCueTests
    {
        private GameObject root;
        private BoardController board;
        private BoardHarness evidence;

        [UnitySetUp] public IEnumerator SetUp()
        {
            root = new GameObject("Native accepted cue tests");
            board = root.AddComponent<BoardController>();
            evidence = root.AddComponent<BoardHarness>(); evidence.AutoStart = false;
            evidence.Load("realm-8-daily");
            yield return Wait(() => ZKube.Tests.Presentation.BoardTestState.Idle(board) && !board.Busy);
            board.SetMuted(true);
        }
        [UnityTearDown] public IEnumerator TearDown()
        { UnityEngine.Object.Destroy(root); yield return null; }
        private IEnumerator Wait(Func<bool> predicate)
        {
            float deadline = Time.realtimeSinceStartup + 20;
            while (!predicate())
            {
                if (Time.realtimeSinceStartup > deadline) Assert.Fail("Accepted cue timed out: " + "Board is still busy or loading");
                yield return null;
            }
        }
        private IEnumerator Load(string name, bool reduced)
        {
            board.SetReducedMotion(reduced); evidence.Load(name);
            yield return Wait(() => ZKube.Tests.Presentation.BoardTestState.Idle(board) && !board.Busy);
        }
        private TMP_Text Label(string name) => board.View.GetComponentsInChildren<TMP_Text>().SingleOrDefault(t => t.name == name);
        private static RectTransform Holder(TMP_Text label) => (RectTransform)label.transform.parent;
        private static Rect Bounds(TMP_Text label)
        {
            var corners = new Vector3[4]; label.rectTransform.GetWorldCorners(corners);
            return Rect.MinMaxRect(corners[0].x, corners[0].y, corners[2].x, corners[2].y);
        }
        private static void AbovePlate(BoardView view, TMP_Text label, Rect plate, string at)
        {
            var rect = Bounds(label); var frame = view.Layout.Frame;
            Assert.IsTrue(rect.xMin >= frame.xMin - .5f && rect.xMax <= frame.xMax + .5f && rect.yMin >= frame.yMin - .5f && rect.yMax <= frame.yMax + .5f,
                at + ": " + label.name + " " + rect + " stays in the safe area " + frame);
            Assert.IsFalse(rect.Overlaps(view.Layout.Board), at + ": " + label.name + " is not inside the board");
            Assert.Less(Mathf.Abs(rect.center.x - plate.center.x), plate.width, at + ": " + label.name + " rises by its plate");
            AssertOutlined(label, at);
        }
        private static void AssertOutlined(TMP_Text label, string at)
        {
            var copies = Holder(label).GetComponentsInChildren<TMP_Text>().Where(t => t.name == label.name + " outline").ToArray();
            Assert.AreEqual(8, copies.Length, at + ": " + label.name + " has its outline");
            foreach (var copy in copies)
            {
                Assert.AreEqual(label.text, copy.text); Assert.AreEqual(label.fontSize, copy.fontSize, .01f);
                Assert.Less(((Color)copy.color).grayscale, .15f, at + ": the outline is dark"); Assert.Greater(((Color)label.color).grayscale, .5f, at + ": the fill is bright");
                Assert.GreaterOrEqual(copy.rectTransform.anchoredPosition.magnitude, 1.4f, at + ": the outline has weight");
                Assert.Less(copy.transform.GetSiblingIndex(), label.transform.GetSiblingIndex(), at + ": under the fill");
            }
        }
        private IEnumerator InputWhileCueAppears()
        {
            var input = evidence.PlayNextInput();
            while (input.MoveNext())
            {
                yield return input.Current;
                if (Label("Accepted perfect clear") != null) yield break;
            }
            Assert.Fail("Native perfect-clear action did not expose its cue");
        }
        private IEnumerator Gone(params string[] names)
        {
            yield return Wait(() => names.All(name => Label(name) == null));
        }

        [UnityTest] public IEnumerator PerfectClearsShoutAfterTheBoardSettlesAndTheRerollRisesOrTheTabletSaysFull()
        {
            foreach (bool reduced in new[] { false, true })
            foreach (var scenario in new[] {
                ("move-perfect-clear-grant", true), ("move-perfect-clear-cap", false),
                ("Hammer-perfect-clear-continuation", true), ("Hammer-perfect-clear-cap", false)
            })
            {
                string at = scenario.Item1 + (reduced ? " (reduced motion)" : "");
                yield return Load(scenario.Item1, reduced);
                Assert.IsNull(Label("Accepted perfect clear"));
                yield return InputWhileCueAppears();
                Assert.IsTrue(ZKube.Tests.Presentation.BoardTestState.Settled(board.View, board.State.Grid), at + ": the callout follows the blocks");
                Assert.AreEqual("PERFECT", Label("Accepted perfect clear").text); AssertOutlined(Label("Accepted perfect clear"), at);
                Assert.IsFalse(Label("Accepted perfect clear").raycastTarget);
                Assert.AreEqual(scenario.Item2 ? 2 : 3, board.State.RerollCharges);
                var chip = Label("Accepted reroll chip"); var full = Label("Accepted reroll cap");
                Assert.AreEqual(scenario.Item2, chip != null, at); Assert.AreEqual(!scenario.Item2, full != null, at);
                var note = chip ?? full;
                Assert.AreEqual(scenario.Item2 ? "+1" : BoardView.FullNote, note.text);
                Assert.IsFalse(note.raycastTarget);
                var tablet = board.View.Layout.RerollButton;
                Assert.GreaterOrEqual(Bounds(note).yMin, tablet.yMax - 1, at + ": the note stands over the reroll tablet");
                Assert.Less(Mathf.Abs(Bounds(note).center.x - tablet.center.x), tablet.width / 2, at);
                var start = Holder(note).anchoredPosition;
                yield return new WaitForSecondsRealtime(.35f);
                Assert.AreEqual(reduced, Vector2.Distance(start, Holder(note).anchoredPosition) < .01f, at + ": only normal motion rises");
                Assert.IsFalse(root.GetComponentsInChildren<AudioSource>().Any(s => s.isPlaying), "Mute applies to accepted effects");
                yield return Wait(() => !board.Busy);
                yield return Gone("Accepted perfect clear", "Accepted reroll chip", "Accepted reroll cap");
            }
        }

        [UnityTest] public IEnumerator GainsRiseByTheirPlatesNotInsideTheBoard()
        {
            foreach (bool reduced in new[] { false, true })
            {
                string at = reduced ? "reduced motion" : "motion";
                yield return Load("Hammer-perfect-clear-continuation", reduced);
                var input = evidence.PlayNextInput();
                while (input.MoveNext())
                {
                    yield return input.Current;
                    if (Label("Accepted score chip") != null) break;
                }
                var gold = Label("Accepted score chip"); var cyan = Label("Accepted theme chip");
                Assert.IsNotNull(gold); Assert.IsNotNull(cyan);
                Assert.IsTrue(ZKube.Tests.Presentation.BoardTestState.Settled(board.View, board.State.Grid), at + ": the gains follow the blocks");
                Assert.AreEqual("+1", gold.text); Assert.AreEqual("+1", cyan.text);
                Assert.IsFalse(gold.raycastTarget); Assert.IsFalse(cyan.raycastTarget);
                var hud = board.View.Hud; var scorePlate = hud.Campaign ? hud.Plates[0] : hud.Crown;
                AbovePlate(board.View, gold, scorePlate, at); AbovePlate(board.View, cyan, hud.Plates[1], at);
                var number = Label("Score"); number.ForceMeshUpdate();
                var ink = number.textBounds; var top = (Vector2)number.rectTransform.TransformPoint(new Vector3(ink.center.x, ink.max.y));
                float d = board.View.Layout.Density;
                Assert.AreEqual(top.x, Bounds(gold).center.x, 2 * d, at + ": centred on the score's numerals, not its pictogram");
                bool room = board.View.Layout.Frame.yMax - top.y >= Bounds(gold).height;
                if (room) Assert.AreEqual(top.y, Bounds(gold).yMin, 2 * d, at + ": it starts at the numerals' top");
                else Assert.LessOrEqual(Bounds(gold).yMax, board.View.Layout.Frame.yMax + .5f, at);
                var left = Holder(gold).anchoredPosition; var right = Holder(cyan).anchoredPosition;
                yield return new WaitForSecondsRealtime(.4f);
                Assert.AreEqual(reduced || !room, Vector2.Distance(left, Holder(gold).anchoredPosition) < .01f);
                Assert.AreEqual(reduced, Vector2.Distance(right, Holder(cyan).anchoredPosition) < .01f);
                while (gold != null || cyan != null)
                {
                    if (gold != null) AbovePlate(board.View, gold, scorePlate, at);
                    if (cyan != null) AbovePlate(board.View, cyan, hud.Plates[1], at);
                    yield return null;
                }
                yield return Wait(() => !board.Busy);
                yield return Gone("Accepted perfect clear", "Accepted reroll chip", "Accepted reroll cap");
            }
        }

        [UnityTest] public IEnumerator ComboIsThisMovesLinesAndOneLineShowsNone()
        {
            Assert.IsNull(BoardView.ComboText(0)); Assert.IsNull(BoardView.ComboText(1));
            Assert.AreEqual("COMBO ×2", BoardView.ComboText(2)); Assert.AreEqual("COMBO ×7", BoardView.ComboText(7));
            int single = 0, several = 0;
            foreach (string fixture in new[] { "mayan-combo-2", "daily-pressure-crossing", "move-perfect-clear-grant", "Wave-perfect-clear-continuation",
                "blocked-eleventh-row", "move-budget-exhaustion", "mayan-earned-wave" })
            {
                yield return Load(fixture, true); yield return null;
                int index = 0;
                foreach (var step in evidence.Current.steps.Where(step => step.operation != NativeOperation.ApplyVrf))
                {
                    var state = board.State; var token = board.Session.Accepted;
                    if (state.Phase != (byte)CorePhase.Playing || step.operation == NativeOperation.Finish) break;
                    if (step.operation == NativeOperation.PlayMove && board.View.DisplayGrid[step.row * 8 + step.start] == 0) break;
                    int lines = step.operation == NativeOperation.RequestReroll ? 0 : PresentationTrace.LinesCleared((step.operation == NativeOperation.PlayMove
                        ? NativeEngine.PlayMove(token, state.ActionCounter, state.Moves, step.row, step.start, step.destination)
                        : NativeEngine.ApplyBonus(token, state.ActionCounter, step.row, step.column)).Events);
                    string at = fixture + " action " + index++ + " (" + lines + " lines)";
                    yield return evidence.PlayNextInput(); yield return Wait(() => !board.Busy);
                    if (board.State.ActionCounter == state.ActionCounter) break;
                    var combo = Label("Accepted combo");
                    if (lines < 2) { Assert.IsNull(combo, at + ": no combo is shouted"); if (lines == 1) single++; }
                    else { Assert.IsNotNull(combo, at); Assert.AreEqual("COMBO ×" + lines, combo.text, at); several++; }
                    yield return Gone("Accepted combo", "Accepted perfect clear", "Accepted score chip", "Accepted theme chip", "Accepted reroll chip", "Accepted reroll cap");
                }
            }
            Assert.Greater(single, 0, "A trajectory clears one line"); Assert.Greater(several, 0, "A trajectory clears several lines");
        }

        [UnityTest] public IEnumerator CalloutsAreBigAnimatedAndCentredOnEveryPhone()
        {
            Assert.AreEqual(0, BoardView.CalloutPose(0).scale); Assert.AreEqual(0, BoardView.CalloutPose(0).alpha);
            Assert.AreEqual(1.4f, BoardView.CalloutPose(.1f).scale, .001f); Assert.AreEqual(1, BoardView.CalloutPose(.1f).alpha, .001f);
            foreach (float held in new[] { .2f, .4f, .6f, .72f })
            { Assert.AreEqual(1.1f, BoardView.CalloutPose(held).scale, .001f); Assert.AreEqual(0, BoardView.CalloutPose(held).rise, .001f); Assert.AreEqual(1, BoardView.CalloutPose(held).alpha, .001f); }
            Assert.AreEqual(1.2f, BoardView.CalloutPose(.86f).scale, .001f);
            Assert.AreEqual(1, BoardView.CalloutPose(1).rise, .001f); Assert.AreEqual(0, BoardView.CalloutPose(1).alpha, .001f);
            Assert.AreNotEqual(0, BoardView.CalloutPose(.05f).turn);
            yield return Load("realm-8-daily", false);
            var art = (BoardArt)typeof(BoardController).GetField("art", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(board);
            board.View.gameObject.SetActive(false);
            var phones = new[] { ("compact", ZKube.Tests.Presentation.Phones.CompactScreen, ZKube.Tests.Presentation.Phones.CompactTopInsetDp, 0f),
                ("emulator", ZKube.Tests.Presentation.Phones.EmulatorScreen, ZKube.Tests.Presentation.Phones.EmulatorTopInsetDp, ZKube.Tests.Presentation.Phones.EmulatorBottomInsetDp),
                ("seeker", ZKube.Tests.Presentation.Phones.SeekerScreen, ZKube.Tests.Presentation.Phones.SeekerTopInsetDp, 0f) };
            foreach (var (phone, screen, top, bottom) in phones)
                foreach (float text in new[] { 1f, 1.3f })
                    foreach (bool reduced in new[] { false, true })
                    {
                        string at = phone + " at " + text + (reduced ? " (reduced motion)" : "");
                        var ui = new SkinUi(art, 1, text);
                        var plan = HudLayout.Build(ui, board.State, board.Session, new Rect(0, bottom, screen.width, screen.height - top - bottom), 1, screen);
                        var child = new GameObject("Callout measurement"); child.transform.SetParent(root.transform);
                        var view = child.AddComponent<BoardView>(); view.Create(board, art, plan, ui);
                        view.SetBoard(board.State.Grid); view.Summary(board.State, board.Session, false);
                        view.ShowGains(12, 3, 4, reduced, true, true);
                        var perfect = view.GetComponentsInChildren<TMP_Text>().Single(t => t.name == "Accepted perfect clear");
                        var combo = view.GetComponentsInChildren<TMP_Text>().Single(t => t.name == "Accepted combo");
                        Assert.AreEqual("PERFECT", perfect.text); Assert.AreEqual("COMBO ×4", combo.text);
                        var boardRect = view.Layout.Board; float peak = 0, shown = 0;
                        var places = new[] { Holder(perfect).anchoredPosition, Holder(combo).anchoredPosition };
                        AssertOutlined(perfect, at); AssertOutlined(combo, at);
                        Assert.AreEqual(art.Token(ZKube.Core.Generated.SkinTokens.Accent), (Color)perfect.color, at + ": PERFECT is gold");
                        float lifted = 0, turned = 0;
                        bool captured = false;
                        for (float began = Time.realtimeSinceStartup; perfect != null || combo != null;)
                        {
                            Assert.Less(Time.realtimeSinceStartup - began, BoardView.PerfectSeconds + BoardView.PerfectDelay + 1, at + ": the callouts leave");
                            foreach (var cue in new[] { perfect, combo }.Where(t => t != null))
                            {
                                StringAssert.Contains("LilitaOne", cue.font.name, at + ": the display face");
                                Assert.GreaterOrEqual(cue.fontSize, 30 * text * Mathf.Min(1, boardRect.width / 320), at + ": " + cue.name + " is big");
                                Assert.AreEqual(boardRect.center.x, Holder(cue).position.x, 1, at + ": centred over the board");
                                Assert.IsTrue(Holder(cue).position.y > boardRect.yMin && Holder(cue).position.y < boardRect.yMax, at + ": over the board");
                                cue.ForceMeshUpdate();
                                Assert.LessOrEqual(cue.GetPreferredValues(cue.text, float.PositiveInfinity, float.PositiveInfinity).x * 1.4f, boardRect.width, at + ": " + cue.name + " fits the board at its largest");
                                Assert.IsFalse(cue.raycastTarget);
                                if (reduced)
                                {
                                    Assert.AreEqual(Vector3.one, Holder(cue).localScale, at + ": no scale");
                                    Assert.AreEqual(Quaternion.identity, Holder(cue).localRotation, at + ": no turn");
                                    Assert.AreEqual(places[cue == perfect ? 0 : 1], Holder(cue).anchoredPosition, at + ": no movement");
                                }
                            }
                            if (perfect != null && combo != null) Assert.Greater(Holder(perfect).position.y, Holder(combo).position.y, at + ": PERFECT stands over the combo");
                            if (combo != null)
                            {
                                peak = Mathf.Max(peak, Holder(combo).localScale.x); shown = Mathf.Max(shown, Holder(combo).GetComponent<CanvasGroup>().alpha);
                                lifted = Mathf.Max(lifted, Holder(combo).anchoredPosition.y - places[1].y); turned = Mathf.Max(turned, Mathf.Abs(Mathf.DeltaAngle(0, Holder(combo).localEulerAngles.z)));
                            }
                            if (!captured && text == 1 && Time.realtimeSinceStartup - began > .6f)
                            {
                                captured = true;
                                yield return ZKube.Tests.Presentation.Captures.Snap(screen, "callouts-" + phone + (reduced ? "-reduced" : ""));
                            }
                            yield return null;
                        }
                        Assert.AreEqual(1, shown, .05f, at + ": the callout shows fully");
                        if (!reduced)
                        {
                            Assert.Greater(peak, 1.15f, at + ": the callout swells past its size");
                            Assert.Greater(turned, 4, at + ": it turns as it lands"); Assert.Greater(lifted, 4, at + ": it rises as it leaves");
                        }
                        UnityEngine.Object.Destroy(child); yield return null;
                    }
            board.View.gameObject.SetActive(true);
        }

        [UnityTest] public IEnumerator LongGainsAt360WithLargerTextStayWholeInTheSafeArea()
        {
            yield return Load("realm-8-daily", false);
            var art = (BoardArt)typeof(BoardController).GetField("art", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(board);
            var ui = new SkinUi(art, 1, 1.3f); var plan = HudLayout.Build(ui, board.State, board.Session, new Rect(0, 0, 360, 572), 1, new Rect(0, 0, 360, 640));
            var child = new GameObject("Narrow cue measurement"); child.transform.SetParent(root.transform);
            var view = child.AddComponent<BoardView>(); view.Create(board, art, plan, ui);
            view.Summary(board.State, board.Session, false);
            foreach (bool reduced in new[] { false, true })
            {
                view.ShowGains(uint.MaxValue, ulong.MaxValue, 0, reduced);
                var cues = view.GetComponentsInChildren<TMP_Text>().Where(t => t.name == "Accepted score chip" || t.name == "Accepted theme chip").ToArray();
                Assert.AreEqual(2, cues.Length);
                while (cues.Any(t => t != null))
                {
                    foreach (var cue in cues.Where(t => t != null))
                    {
                        var rect = Bounds(cue); var frame = view.Layout.Frame;
                        Assert.IsTrue(rect.xMin >= frame.xMin - .5f && rect.xMax <= frame.xMax + .5f && rect.yMax <= frame.yMax + .5f, cue.name + " " + rect + " stays in the safe area");
                        Assert.IsFalse(rect.Overlaps(view.Layout.Board), cue.name + " is not inside the board");
                        Assert.IsFalse(cue.enableAutoSizing); Assert.IsFalse(cue.isTextTruncated);
                        Assert.LessOrEqual(cue.GetPreferredValues(cue.text, float.PositiveInfinity, float.PositiveInfinity).x, rect.width + .5f, cue.name + " is whole");
                    }
                    yield return null;
                }
            }
            UnityEngine.Object.Destroy(child);
        }

        private sealed class Pending : IBoardActionProvider
        {
            public readonly TaskCompletionSource<CoreRunToken> Completion = new TaskCompletionSource<CoreRunToken>(), Row = new TaskCompletionSource<CoreRunToken>();
            public Task<CoreRunToken> Submit(CoreRunToken accepted, BoardAction action, CancellationToken cancellation) => Completion.Task;
            public Task<CoreRunToken> ResolveVrf(CoreRunToken accepted, CancellationToken cancellation) => Row.Task;
        }
        [UnityTest] public IEnumerator AnAcceptedStateSeenAgainDoesNotCelebrateTheSameClearTwice()
        {
            yield return Load("Hammer-perfect-clear-continuation", true);
            var initial = board.Session.Accepted;
            var accepted = NativeEngine.ApplyBonus(initial, board.State.ActionCounter, 1, 0);
            var row = NativeEngine.ApplyVrf(accepted.Token, board.State.LastVrfCounter + 1, Enumerable.Repeat((byte)7, 32).ToArray());
            var pending = new Pending();
            board.Bind(new BoardSession(initial, board.Session.Rules, pending, board.Session.RealmId));
            yield return Wait(() => ZKube.Tests.Presentation.BoardTestState.Idle(board));
            int notifications = 0; board.Host.Accepted += _ => notifications++;
            evidence.Click("Guardian action"); evidence.Tap(board.View.Layout.CellCenter(1, 0));
            pending.Completion.SetResult(accepted.Token);
            yield return Wait(() => notifications == 1);
            Assert.IsNotNull(Label("Accepted perfect clear"));
            yield return new WaitForSecondsRealtime(BoardView.PerfectSeconds + BoardView.PerfectDelay + .3f);
            pending.Row.SetResult(row.Token);
            yield return Wait(() => !board.Busy);
            Assert.AreEqual(2, notifications, "The action, then the row it awaited");
            board.Observe(row.Token);
            Assert.AreEqual(2, notifications);
            Assert.IsNull(Label("Accepted perfect clear")); Assert.IsNull(Label("Accepted reroll chip"));
        }
        [UnityTest] public IEnumerator PendingRejectedAndRecoveredSnapshotsNeverInventPerfectClearFeedback()
        {
            yield return Load("Hammer-perfect-clear-continuation", true);
            var initial = board.Session.Accepted; var rules = board.Session.Rules;
            var pending = new Pending();
            board.Bind(new BoardSession(initial, rules, pending, board.Session.RealmId));
            yield return Wait(() => ZKube.Tests.Presentation.BoardTestState.Idle(board));
            evidence.Click("Guardian action"); evidence.Tap(board.View.Layout.CellCenter(1, 0));
            yield return null;
            Assert.IsTrue(board.Busy); Assert.IsNull(Label("Accepted perfect clear"));
            Assert.IsNull(Label("Accepted reroll chip")); Assert.AreEqual(1, board.State.RerollCharges);
            pending.Completion.SetException(new InvalidOperationException("Offline rejected input"));
            yield return Wait(() => !board.Busy);
            Assert.IsNull(Label("Accepted perfect clear")); Assert.IsNull(Label("Accepted score chip"));
            CollectionAssert.AreEqual(initial.State, board.Session.Accepted.State);
            CollectionAssert.AreEqual(NativeEngine.Summary(initial).Grid, board.View.DisplayGrid, "The board is back on the accepted run");

            var accepted = NativeEngine.ApplyBonus(initial, board.State.ActionCounter, 1, 0).Token;
            board.Observe(accepted);
            Assert.AreEqual(2, board.State.RerollCharges);
            Assert.IsNull(Label("Accepted perfect clear")); Assert.IsNull(Label("Accepted reroll chip"));
        }
    }
}
