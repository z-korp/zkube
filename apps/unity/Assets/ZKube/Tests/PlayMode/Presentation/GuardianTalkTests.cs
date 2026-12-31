using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using ZKube.Core.Generated;

namespace ZKube.Presentation.Tests
{
    public sealed class GuardianTalkTests
    {
        private BoardArt art;
        private GameObject root;
        private SkinUi ui;
        private PageCatalog.RealmPage realm;
        private bool reduced;
        [UnitySetUp] public IEnumerator SetUp()
        {
            reduced = AppPreferences.ReducedMotion; AppPreferences.SetReducedMotion(false);
            art = new BoardArt(); yield return art.Load(1);
            realm = PageCatalog.Load().Realm(1);
            root = new GameObject("Talk test canvas", typeof(RectTransform), typeof(Canvas));
            root.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            ui = new SkinUi(art, 1, 1);
        }
        [TearDown] public void TearDown()
        {
            AppPreferences.SetReducedMotion(reduced);
            ui.Dispose(); Object.Destroy(root); art.Dispose();
        }
        private GuardianTalk Talk(System.Action finished, params TalkPage[] pages) =>
            ui.Talk("Talk", 16, 600, 368, 1, realm, pages, finished, root.transform);
        private static IEnumerator Seconds(float seconds)
        {
            for (float end = Time.realtimeSinceStartup + seconds; Time.realtimeSinceStartup < end;) yield return null;
        }

        [UnityTest] public IEnumerator ALineTypesWhileTheMouthFlapsThenRestsOnItsMood()
        {
            bool finished = false;
            var talk = Talk(() => finished = true, new TalkPage("The tide keeps its own time.", "satisfied"), new TalkPage("Again.", "idle"));
            Assert.IsTrue(talk.Typing); Assert.AreEqual("", talk.Shown);
            var faces = new HashSet<string>();
            for (float end = Time.realtimeSinceStartup + .35f; Time.realtimeSinceStartup < end;) { faces.Add(talk.Face); yield return null; }
            Assert.That(talk.Shown.Length, Is.InRange(3, 27), "Letters arrive one by one");
            StringAssert.StartsWith(talk.Shown, "The tide keeps its own time.");
            CollectionAssert.IsSubsetOf(new[] { "talk-open", "talk-mid" }, faces, "The mouth flaps while it types");
            talk.Tap();
            Assert.IsFalse(talk.Typing); Assert.AreEqual("The tide keeps its own time.", talk.Shown, "A tap completes the line");
            Assert.AreEqual("satisfied", talk.Face, "The guardian rests on the page's mood");
            talk.Tap();
            Assert.AreEqual(1, talk.Page); Assert.IsTrue(talk.Typing, "The next tap turns the page");
            talk.Tap(); talk.Tap();
            Assert.IsTrue(finished && talk.Done, "The last tap finishes");
        }

        [UnityTest] public IEnumerator PunctuationHoldsTheLineAndAnEllipsisHoldsOnce()
        {
            Assert.AreEqual(GuardianTalk.CommaHold, GuardianTalk.Hold(','));
            Assert.AreEqual(GuardianTalk.StopHold, GuardianTalk.Hold('.'));
            Assert.AreEqual(0, GuardianTalk.Hold('a'));
            var talk = Talk(null, new TalkPage("Wait... now.", "idle"));
            float start = Time.realtimeSinceStartup;
            while (talk.Typing) yield return null;
            float took = Time.realtimeSinceStartup - start, letters = "Wait... now.".Length * GuardianTalk.LetterSeconds;
            Assert.Greater(took, letters + GuardianTalk.StopHold * .8f, "The ellipsis holds");
            Assert.Less(took, letters + 2 * GuardianTalk.StopHold + .25f, "It holds once, not three times");
        }

        [UnityTest] public IEnumerator ReducedMotionShowsTheLineAtOnceOnItsMood()
        {
            AppPreferences.SetReducedMotion(true);
            var talk = Talk(null, new TalkPage("The current is with you.", "celebrate"));
            Assert.IsFalse(talk.Typing); Assert.AreEqual("The current is with you.", talk.Shown);
            Assert.AreEqual("celebrate", talk.Face);
            yield return Seconds(.3f);
            Assert.AreEqual("celebrate", talk.Face, "No flaps or blinks");
        }

        [UnityTest] public IEnumerator AnIdleGuardianBlinksWhileItWaits()
        {
            var talk = Talk(null, new TalkPage("Hm.", "idle"));
            talk.Tap();
            bool blinked = false;
            for (float end = Time.realtimeSinceStartup + 3; Time.realtimeSinceStartup < end && !blinked;) { blinked = talk.Face == "blink"; yield return null; }
            Assert.IsTrue(blinked);
            yield return Seconds(GuardianTalk.BlinkSeconds + .1f);
            Assert.AreEqual("idle", talk.Face, "The blink is brief");
        }

        [Test] public void TheGuardianLeansOnTheRailOverTheBox()
        {
            var rule = PageCatalog.Load().Rule(1);
            var talk = Talk(null, new TalkPage("One line.", "idle"), TalkPage.RulePage(rule));
            Image Part(string name) => root.GetComponentsInChildren<Image>(true).Single(i => i.name == name);
            var box = SkinUi.ScreenRect((RectTransform)talk.transform);
            var rail = SkinUi.ScreenRect(Part("Talk rail").rectTransform);
            var body = Part("Talk guardian"); var paws = Part("Talk paws");
            Assert.AreEqual(box.yMax, rail.yMax, .01f, "The ledge is the box's top");
            Assert.AreEqual(box.xMin, rail.xMin, .01f, "The rail starts with the box");
            Assert.AreEqual(box.width, rail.width, .01f, "The rail spans the box's width exactly");
            var frame = SkinUi.ScreenRect(body.rectTransform);
            Assert.AreEqual(box.yMax, frame.yMax - art.GuardianRailY * frame.height, .01f, "Its rail line sits on the ledge");
            Assert.AreEqual(box.xMax - 4, frame.xMax, .01f, "It stands at the right, 4u in");
            int Order(Component c) => c.transform.GetSiblingIndex();
            Assert.Less(Order(body), Order(talk), "The body is behind the box");
            Assert.Greater(Order(paws), Order(Part("Talk rail")), "The paws rest in front of the rail");
            Assert.AreEqual("boss__paws", paws.sprite.name.Replace("(Clone)", ""));
            Assert.AreEqual(Image.Type.Sliced, Part("Talk rail").type);
            var tag = SkinUi.ScreenRect(Part("Talk name tag").rectTransform);
            Assert.Greater(tag.yMax, box.yMax, "The tag breaks the box's top edge");
            Assert.LessOrEqual(tag.xMax, frame.center.x - frame.width / 4, "The tag stays clear of the guardian");
            var name = root.GetComponentsInChildren<TMP_Text>().Single(t => t.name == "Talk name");
            Assert.AreEqual(realm.guardianName, name.text); Assert.AreEqual(art.Font(SkinUi.Type.Display), name.font);
            var title = root.GetComponentsInChildren<TMP_Text>().Single(t => t.name == "Talk title");
            Assert.AreEqual(realm.guardianTitle, title.text);
            Assert.IsTrue((title.fontStyle & FontStyles.UpperCase) == 0, "The title reads as words");
            var titleRect = SkinUi.ScreenRect(title.rectTransform);
            Assert.IsTrue(titleRect.yMin >= tag.yMin - .01f && titleRect.yMax <= tag.yMax + .01f && titleRect.xMin >= tag.xMin, "The title sits inside the tag");
            talk.Complete(); talk.Tap();
            Assert.AreEqual(1, talk.Page);
            Assert.IsFalse(talk.Typing, "A rule page shows at once");
            Assert.AreEqual("Earn a Wave", name.text);
            Assert.IsFalse(title.gameObject.activeInHierarchy, "The title belongs to the guardian's pages");
            Assert.IsFalse(root.GetComponentsInChildren<TMP_Text>(true).Single(t => t.name == "Talk line").gameObject.activeInHierarchy);
            Assert.AreEqual(rule.pictogram, Part("Talk rule trigger pictogram").sprite.name.Replace("(Clone)", ""));
            Assert.AreEqual(HudLayout.BonusIcon(rule.bonus, true), Part("Talk rule bonus").sprite.name.Replace("(Clone)", ""));
            Assert.AreEqual(SkinUi.RuleIconU, SkinUi.ScreenRect(Part("Talk rule trigger pictogram").rectTransform).width, .01f);
            Assert.AreEqual(rule.description.TrimEnd('.') + ".", root.GetComponentsInChildren<TMP_Text>().Single(t => t.name == "Talk rule").text);
            Assert.AreEqual(rule.effect, root.GetComponentsInChildren<TMP_Text>().Single(t => t.name == "Talk rule effect").text);
            talk.Tap(); Assert.IsTrue(talk.Done);
        }

        [UnityTest] public IEnumerator TheTalkIsCreamWithInkWordsAndADarkNameTag()
        {
            var talk = Talk(null, new TalkPage("The tide keeps its own time.", "idle"), TalkPage.RulePage(PageCatalog.Load().Rule(1)));
            Assert.AreEqual(SkinSlots.TapBubble, talk.GetComponent<Image>().sprite.name.Replace("(Clone)", ""), "The box is the speech's cream piece");
            Assert.AreEqual(SkinSlots.TitlePlate, Part("Talk name tag").sprite.name.Replace("(Clone)", ""), "The name tag stays dark");
            var cream = new Color(247 / 255f, 241 / 255f, 225 / 255f);
            float Luminance(Color c) { float L(float v) => v <= .03928f ? v / 12.92f : Mathf.Pow((v + .055f) / 1.055f, 2.4f); return .2126f * L(c.r) + .7152f * L(c.g) + .0722f * L(c.b); }
            void Readable()
            {
                foreach (var text in root.GetComponentsInChildren<TMP_Text>().Where(text => text.name != "Talk name" && text.name != "Talk title" && !text.name.EndsWith(" chip label")))
                {
                    var ink = Color.Lerp(cream, text.color, text.color.a);
                    float a = Luminance(cream), b = Luminance(ink);
                    Assert.GreaterOrEqual((Mathf.Max(a, b) + .05f) / (Mathf.Min(a, b) + .05f), 4.5f, text.name + " reads at 4.5:1 on the cream");
                }
            }
            talk.Complete(); Readable();
            talk.Tap(); yield return null; Readable();
        }
        Image Part(string name) => root.GetComponentsInChildren<Image>(true).Single(i => i.name == name);

        [Test] public void TheBoxFitsItsLinesWithTwoAtLeastAndCanHideItsHint()
        {
            Rect Box(GuardianTalk talk) => SkinUi.ScreenRect((RectTransform)talk.transform);
            var shortLine = Talk(null, new TalkPage("Again.", "idle"));
            float twoLines = 26 + 2 * 16 * SkinUi.TalkLeading + 8 + 12 * 1.364f + 14;
            Assert.AreEqual(twoLines, Box(shortLine).height, .01f, "A short line gets a compact box two lines tall");
            Object.Destroy(shortLine.gameObject);
            var ruled = Talk(null, new TalkPage("One line.", "idle"), TalkPage.RulePage(PageCatalog.Load().Rule(1)));
            var first = Box(ruled);
            Assert.AreEqual(twoLines, first.height, .01f, "The line's page is as compact as a short line's");
            var hint = root.GetComponentsInChildren<TMP_Text>().Last(t => t.name == "Talk hint");
            var cue = root.GetComponentsInChildren<TMP_Text>(true).Last(t => t.name == "Talk continue");
            ruled.Complete(); ruled.Tap();
            Assert.Greater(Box(ruled).height, twoLines, "The rule page sizes the box");
            Assert.AreEqual(first.yMin, Box(ruled).yMin, .01f, "The box keeps its bottom");
            var rail = SkinUi.ScreenRect(root.GetComponentsInChildren<Image>(true).Last(i => i.name == "Talk rail").rectTransform);
            Assert.AreEqual(Box(ruled).yMax, rail.yMax, .01f, "The ledge rises with the box's top");
            var effect = root.GetComponentsInChildren<TMP_Text>(true).Last(t => t.name == "Talk rule effect");
            hint.ForceMeshUpdate(); effect.ForceMeshUpdate();
            var box = Box(ruled); var words = SkinUi.ScreenRect(hint.rectTransform);
            Assert.IsTrue(box.Contains(words.min) && box.Contains(words.max), "Inside the box");
            Assert.LessOrEqual(words.xMax, SkinUi.ScreenRect(cue.rectTransform).xMin, "Beside the ▼");
            float ruleInk = effect.transform.TransformPoint(effect.textBounds.min).y;
            Assert.LessOrEqual(words.yMax, ruleInk, "Under the rule's words");
            var quiet = ui.Talk("Quiet", 16, 300, 368, 1, realm, new[] { new TalkPage("Hm.", "idle") }, null, root.transform, hint: false);
            Assert.IsFalse(root.GetComponentsInChildren<TMP_Text>().Any(t => t.name == "Quiet hint"), "A dialog with its own buttons hides the hint");
        }

        [Test] public void EveryMomentSpeaksItsAuthoredLine()
        {
            var lines = realm.guardianLines;
            Assert.AreEqual((lines.greeting, "greeting"), Said(TalkPage.For(lines, TalkMoment.Greeting)));
            Assert.AreEqual((lines.respectLine, "satisfied"), Said(TalkPage.For(lines, TalkMoment.Passage)));
            Assert.AreEqual((lines.dailyGreeting, "greeting"), Said(TalkPage.For(lines, TalkMoment.Daily)));
            Assert.AreEqual((lines.trialIntro, "idle"), Said(TalkPage.For(lines, TalkMoment.TrialIntro)));
            Assert.AreEqual((lines.twoStar, "satisfied"), Said(TalkPage.For(lines, TalkMoment.Win, 2)));
            Assert.AreEqual((lines.threeStar, "celebrate"), Said(TalkPage.For(lines, TalkMoment.Win, 3)));
            Assert.AreEqual((lines.incomplete, "defeated"), Said(TalkPage.For(lines, TalkMoment.Ended)));
            Assert.AreEqual((lines.defeatLine, "defeated"), Said(TalkPage.For(lines, TalkMoment.GuardianDefeated)));
            Assert.AreEqual((lines.newBestLine, "surprised"), Said(TalkPage.For(lines, TalkMoment.NewBest)));
            var rule = PageCatalog.Load().guardianRules[0];
            var first = TalkPage.MapGreeting(realm, rule, false);
            Assert.AreEqual(2, first.Length); Assert.AreEqual(lines.greeting, first[0].Line);
            Assert.AreSame(rule, first[1].Rule, "The greeting is followed by the guardian's rule page");
            Assert.AreEqual("Earn a " + HudLayout.BonusName(rule.bonus), first[1].RuleHeading);
            var passage = TalkPage.MapGreeting(realm, rule, true);
            Assert.AreEqual(new[] { lines.respectLine, lines.greeting, null }, passage.Select(p => p.Line).ToArray(),
                "A realm opened by beating its predecessor's guardian first grants passage");
        }
        private static (string, string) Said(TalkPage page) => (page.Line, page.Mood);
    }
}
