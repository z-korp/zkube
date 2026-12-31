using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using ZKube.Core.Generated;
using Piece = ZKube.Presentation.ScreenKit.Piece;

namespace ZKube.Presentation
{
    public sealed partial class PageViews
    {
        public GuardianGreetings Greetings { get; set; } = GuardianGreetings.Device();

        private void Campaign(CampaignPageView value)
        {
            var realm = catalog.Realm(value.Realm);
            if (value.Locked != null) { Waiting(value); return; }
            var kit = Kit;
            var trial = value.Trials[Focus(value.Trials, 0)];
            var play = new PageAction { Name = "Play level", Label = trial.Playing ? Words.LevelResume(Number(value.Realm, trial.Level)) : Words.LevelPlay(Number(value.Realm, trial.Level)),
                Enabled = trial.Available, CanInvoke = trial.CanOpen, Invoke = trial.Open, Icon = SkinSlots.IconPlay };
            var header = MapHeader(value, kit, true);
            Rect headerRect = default, room = default;
            Place(kit, new ScreenKit.Slots { Title = new Piece(header.Height, rect => headerRect = rect), Body = new[] { new Piece(-1, rect => room = rect) },
                Stepper = kit.StepperRow(Arrow(value.Previous, "Previous realm"), Arrow(value.Next, "Next realm"), kit.Foot(Control(play), null, null, null)) });
            room = Rect.MinMaxRect(room.x, room.yMin - 10 * kit.U, room.xMax, headerRect.yMin);
            Map(value, room);
            header.Draw(headerRect);
            if (!Greetings.Greeted(value.Realm)) Greeting(value.Realm, realm);
        }
        private Piece RealmStepper(CampaignPageView value, ScreenKit kit) =>
            kit.Stepper("Realm stepper", "Map place", Words.RealmOf(value.Realm, Protocol.Realms.Length), null, null,
                Arrow(value.Previous, "Previous realm"), Arrow(value.Next, "Next realm"));

        private Piece MapHeader(CampaignPageView value, ScreenKit kit, bool placed)
        {
            float u = kit.U; var inside = kit.Inside();
            string name = catalog.Realm(value.Realm).realmName, place = Words.RealmOf(value.Realm, Protocol.Realms.Length);
            string total = "/" + Protocol.CampaignTargets.Length * 3;
            var stars = inside.Beside(10, inside.Icon("Map stars icon", SkinSlots.StarLit, 28),
                inside.Value("Map stars", value.Stars + "<color=#" + ColorUtility.ToHtmlStringRGB(ui.Art.Token(SkinTokens.TextMuted)) + ">" + total + "</color>"));
            float text = inside.Width - stars.Width - 10 * u;
            float titleDp = inside.TitleFit(name, text - 1);
            float titleHeight = inside.Block(name, text, titleDp, SkinUi.Type.Display, ScreenKit.TitleLeading);
            float placeHeight = placed ? inside.Block(place, text, inside.SubtitleDp, SkinUi.Type.Caption, ScreenKit.NoteLeading) : 0;
            float block = titleHeight + (placed ? 2 * u + placeHeight : 0);
            return kit.Card(null, new[] { new Piece(block, rect => {
                stars.Draw(new Rect(rect.xMax - stars.Width, rect.center.y - stars.Height / 2, stars.Width, stars.Height));
                inside.Text("Map title", name, new Rect(rect.x, rect.yMax - titleHeight, text, titleHeight), titleDp, SkinTokens.Text, SkinUi.Type.Display,
                    ScreenKit.TitleLeading, TextAlignmentOptions.Left);
                if (placed) inside.Text("Map place", place, new Rect(rect.x, rect.y, text, placeHeight), inside.SubtitleDp, SkinTokens.TextMuted, SkinUi.Type.Caption,
                    ScreenKit.NoteLeading, TextAlignmentOptions.Left);
            }) }, "Map header");
        }

        public const float CurrentScale = 1.1f, GuardianScale = 1.9f, StarShare = .31f, GuardianStarShare = .42f, StarGapShare = .06f;
        public const float MinimumNodeDp = 34, ClearanceDp = 4;

        private void Map(CampaignPageView value, Rect room)
        {
            var realm = catalog.Realm(value.Realm);
            float d = ui.Density;
            int count = value.Trials.Length, focus = Focus(value.Trials, 0);
            shell.Backdrop(ui.Art.SkinRealm(SkinSlots.Map), focus: .8f);
            bool Lit(int index) => index == focus && value.Trials[index].Available;
            float normal = Step(48, 40) * d; Rect path; Vector2[] at;
            while (true)
            {
                path = PathRect(realm.campaignPath, room, normal);
                var placed = path;
                at = realm.campaignPath.Select(point => new Vector2(placed.x + point.x * placed.width, placed.yMax - point.y * placed.height)).ToArray();
                var feet = at.Select((center, index) => Footprint(value.Trials[index], center, normal, index == count - 1, Lit(index))).ToArray();
                if (Clearance(feet) >= ClearanceDp * d - .01f || normal <= MinimumNodeDp * d) break;
                normal = Mathf.Max(MinimumNodeDp * d, normal - .5f * d);
            }
            var states = value.Trials.Select((trial, index) => trial.Playing ? "playing" :
                trial.Stars > 0 ? "cleared" : trial.Available ? "current" : "locked").ToArray();
            var line = ui.Rect<CampaignPathGraphic>("Lit path", path, shell.Page);
            float unit = path.width / 60;
            string Units(float dp) => (dp * d / unit).ToString(CultureInfo.InvariantCulture);
            var gold = new Color(1, 233 / 255f, 168 / 255f, 1); var moon = new Color(221 / 255f, 239 / 255f, 247 / 255f, 1);
            line.Configure(realm, states, new PageCatalog.PathStyle { pathStyle = "solid", strokeWidth = 4.5f * d / unit, lockedStrokeWidth = 3 * d / unit,
                lockedDash = Units(3) + " " + Units(8),
                clearedRgba = new[] { gold.r, gold.g, gold.b, 1f }, activeRgba = new[] { gold.r, gold.g, gold.b, 1f }, lockedRgba = new[] { moon.r, moon.g, moon.b, 1.2f } });
            for (int index = 0; index < count; index++)
                Node(value, value.Trials[index], at[index], normal, index == count - 1, Lit(index));
        }
        private Rect PathRect(PageCatalog.Point[] points, Rect room, float normal)
        {
            float d = ui.Density, guardian = normal * GuardianScale;
            float side = guardian / 2 + 2 * d, above = guardian / 2 + 2 * d;
            float below = Mathf.Max(normal * CurrentScale / 2, normal / 2 + normal * StarGapShare + normal * StarShare * 1.18f) + 2 * d;
            float minX = points.Min(point => point.x), maxX = points.Max(point => point.x), minY = points.Min(point => point.y), maxY = points.Max(point => point.y);
            float width = (room.width - 2 * side) / Mathf.Max(.01f, maxX - minX), height = (room.height - above - below) / Mathf.Max(.01f, maxY - minY);
            float x = room.x + side - minX * width, yMax = room.yMax - above + minY * height;
            return new Rect(x, yMax - height, width, height);
        }
        private static (Rect node, Rect stars, bool starred) NodeRects(CampaignTrialView trial, Vector2 center, float normal, bool guardian, bool lit)
        {
            float size = normal * (guardian ? GuardianScale : lit ? CurrentScale : 1), star = normal * (guardian ? GuardianStarShare : StarShare);
            var node = new Rect(center.x - size / 2, center.y - size / 2, size, size);
            var stars = new Rect(center.x - 1.5f * star * 1.05f, node.y - StarGapShare * normal - star * 1.18f, 3 * star * 1.05f, star * 1.18f);
            return (node, stars, guardian || trial.Stars > 0);
        }
        private static Rect Footprint(CampaignTrialView trial, Vector2 center, float normal, bool guardian, bool lit)
        {
            var (node, stars, starred) = NodeRects(trial, center, normal, guardian, lit);
            return starred ? Rect.MinMaxRect(Mathf.Min(node.xMin, stars.xMin), stars.yMin, Mathf.Max(node.xMax, stars.xMax), node.yMax) : node;
        }
        public static float Clearance(IReadOnlyList<Rect> feet)
        {
            float least = float.PositiveInfinity;
            for (int a = 0; a < feet.Count; a++)
                for (int b = a + 1; b < feet.Count; b++)
                    least = Mathf.Min(least, Mathf.Max(Mathf.Max(feet[b].xMin - feet[a].xMax, feet[a].xMin - feet[b].xMax),
                        Mathf.Max(feet[b].yMin - feet[a].yMax, feet[a].yMin - feet[b].yMax)));
            return least;
        }
        private static int Focus(CampaignTrialView[] trials, byte previewLevel)
        {
            int focus = previewLevel > 0 ? previewLevel - 1 : Array.FindIndex(trials, trial => trial.Playing);
            if (focus < 0) focus = Array.FindIndex(trials, trial => trial.Available && trial.Stars == 0);
            if (focus < 0) focus = Math.Max(0, Array.FindLastIndex(trials, trial => trial.Available || trial.Stars > 0));
            return focus;
        }

        private void Node(CampaignPageView value, CampaignTrialView trial, Vector2 center, float normal, bool guardian, bool lit)
        {
            float d = ui.Density;
            string name = "Trial " + trial.Level;
            bool done = trial.Stars > 0, open = trial.Available;
            var (rect, stars, starred) = NodeRects(trial, center, normal, guardian, lit);
            float size = rect.width, star = stars.height / 1.18f;
            var area = Footprint(trial, center, normal, guardian, lit);
            float touch = BoardLayout.MinimumTouchDp * d;
            var hitRect = Rect.MinMaxRect(Mathf.Min(area.xMin, area.center.x - touch / 2), Mathf.Min(area.yMin, area.center.y - touch / 2),
                Mathf.Max(area.xMax, area.center.x + touch / 2), Mathf.Max(area.yMax, area.center.y + touch / 2));
            var hit = ui.Rect<Image>(name, hitRect, shell.Page);
            hit.color = Color.clear; hit.raycastTarget = true;
            var button = hit.gameObject.AddComponent<Button>(); button.transition = Selectable.Transition.None; button.targetGraphic = hit;
            ScreenKit.As(button, ScreenKit.Role.Choice);
            hit.gameObject.AddComponent<PressSquash>();
            if (lit) ui.Glow(name + " glow", Scaled(rect, 1.7f), SkinUi.WithAlpha(ui.Art.Token(SkinTokens.Accent), .55f), hit.transform, reducedMotion ? 0 : HaloSeconds);
            if (guardian)
            {
                var boss = ui.Art.Token(SkinTokens.LightGlow);
                ui.Glow(name + " halo", Scaled(rect, 2.3f), SkinUi.WithAlpha(boss, .35f), hit.transform);
                ui.Glow(name + " light", Scaled(rect, 1.7f), SkinUi.WithAlpha(boss, open || done ? .7f : .4f), hit.transform, reducedMotion ? 0 : HaloSeconds);
                float face = size * 176f / 256f * 320f / 232f;
                var portrait = ui.Medallion(name + " guardian", new Rect(rect.center.x - face / 2, rect.center.y - face / 2, face, face),
                    ui.Art.Sprite("boss__portrait"), hit.transform);
                Destroy(hit.transform.Find(name + " guardian frame").gameObject);
                RealmPiece(name + " ring", SkinSlots.MapNodeGuardian, rect, hit.transform);
                if (!open && !done)
                {
                    portrait.color = new Color(.45f, .45f, .45f, 1);
                    Tinted(name + " lock", SkinSlots.IconLock, new Rect(rect.xMax - .36f * size, rect.y + .03f * size, .3f * size, .3f * size), SkinTokens.Text,
                        hit.transform);
                }
            }
            else
            {
                var face = RealmPiece(name + " node", lit ? SkinSlots.MapNodeCurrent : done ? DoneNode(trial.Stars) : open ? SkinSlots.MapNodeOpen : SkinSlots.MapNodeLocked,
                    rect, hit.transform);
                if (lit) face.gameObject.AddComponent<SkinPulse>();
                if (open || done)
                    ui.Label(name + " number", Number(value.Realm, trial.Level), rect, size * .37f / d, done && !lit ? SkinTokens.TextOnPrimary : SkinTokens.Text,
                        lit ? face.transform : hit.transform,
                        SkinUi.Type.Display).textWrappingMode = TextWrappingModes.NoWrap;
                else Tinted(name + " lock", SkinSlots.IconLock, Scaled(rect, .46f), SkinTokens.TextMuted, hit.transform);
            }
            if (starred)
                for (int i = 0; i < 3; i++)
                    ui.Star(name + " star " + (i + 1), new Rect(stars.x + i * star * 1.05f, stars.y + (i == 1 ? .18f * star : 0), star, star), i < trial.Stars,
                        hit.transform);
            actions.Wire(button, new PageAction { Name = name, Enabled = trial.Available, CanInvoke = trial.CanOpen, Invoke = trial.Open }, fade: false);
        }
        public static string DoneNode(int stars) => "map-node-done-" + Mathf.Clamp(stars, 1, 3);
        private Image RealmPiece(string name, string slot, Rect rect, Transform parent)
        {
            var image = ui.Rect<Image>(name, rect, parent);
            image.sprite = ui.Art.SkinRealm(slot); image.preserveAspect = true; image.raycastTarget = false;
            return image;
        }
        private Image Tinted(string name, string slot, Rect rect, string token, Transform parent)
        {
            var image = ui.Piece(name, slot, rect, parent); image.color = ui.Art.Token(token); return image;
        }
        private static Rect Scaled(Rect rect, float scale) =>
            new Rect(rect.center.x - rect.width * scale / 2, rect.center.y - rect.height * scale / 2, rect.width * scale, rect.height * scale);

        private void Waiting(CampaignPageView value)
        {
            var kit = Kit; float u = kit.U; var inside = kit.Inside();
            float medal = Step(144, 112) * u, mark = 44 * u;
            float titleDp = 24 * kit.K, reasonDp = kit.CaptionDp;
            float titleHeight = inside.Block(Words.CampaignWaiting, inside.Width, titleDp, SkinUi.Type.Display, ScreenKit.TitleLeading);
            float reasonHeight = inside.Block(value.Locked, inside.Width, reasonDp, SkinUi.Type.Caption, ScreenKit.CaptionLeading);
            var body = new List<Piece> { Piece.Grow,
                new Piece(medal, rect => ui.Medallion("Waiting guardian", new Rect(rect.center.x - medal / 2, rect.y, medal, medal), ui.Art.Sprite("boss__portrait"), shell.Page)),
                kit.Card(null, new[] {
                    new Piece(mark, rect => Tinted("Waiting lock", SkinSlots.IconLock, new Rect(rect.center.x - mark / 2, rect.y, mark, mark), SkinTokens.TextMuted, shell.Page)),
                    new Piece(titleHeight, rect => inside.Text("Waiting title", Words.CampaignWaiting, rect, titleDp, SkinTokens.Text, SkinUi.Type.Display, ScreenKit.TitleLeading)),
                    new Piece(reasonHeight, rect => inside.Text("Waiting reason", value.Locked, rect, reasonDp, SkinTokens.Text, SkinUi.Type.Caption, ScreenKit.CaptionLeading,
                        TextAlignmentOptions.Left)) }, "Waiting card") };
            if (value.StoreProblem != null)
            {
                body.Add(kit.Note(value.StoreProblem, "Store problem", SkinTokens.Negative));
                body.Add(kit.Note(Words.StoreProblemHelp, "Store problem help", SkinTokens.TextMuted));
            }
            body.Add(Piece.Grow);
            Place(kit, new ScreenKit.Slots { Title = MapHeader(value, kit, false), Body = body, Primary = Control(value.Purchase), Tertiary = Control(value.Restore),
                Stepper = RealmStepper(value, kit) });
        }

        private void Greeting(byte realmId, PageCatalog.RealmPage realm) =>
            TalkScene("Guardian greeting", realm, TalkPage.MapGreeting(realm, catalog.Rule(realmId), realmId > 1), () => Greetings.Greet(realmId), false);

        public void Teach(TalkPage[] pages, Action done)
        {
            if (shell.Artwork == null) throw new InvalidOperationException("Draw the page before teaching over it");
            if (shell.Chrome.Find("Lesson") != null) return;
            TalkScene("Lesson", catalog.Realm(shell.Artwork.RealmId), pages, done, true);
        }

        private void TalkScene(string name, PageCatalog.RealmPage realm, TalkPage[] pages, Action finished, bool skip)
        {
            float d = ui.Density; var safe = shell.SafeArea;
            var root = Holder(name, shell.ScreenArea, shell.Chrome);
            var scrim = ui.Rect<Image>(name + " scrim", shell.ScreenArea, root);
            scrim.color = ui.Art.Token(SkinTokens.Scrim); scrim.raycastTarget = true;
            var kit = new ScreenKit(ui, null, shell.ScreenArea, safe);
            float width = kit.Width, left = safe.center.x - width / 2, u = kit.U;
            var tabs = shell.Chrome.GetComponentInChildren<SkinTabBar>();
            if (tabs != null) tabs.gameObject.SetActive(false);
            bool closed = false;
            void Close()
            {
                if (closed) return; closed = true;
                if (tabs != null) tabs.gameObject.SetActive(true);
                if (root != null) { root.gameObject.SetActive(false); Destroy(root.gameObject); }
                finished?.Invoke();
            }
            var box = Speak(name + " talk", root, left, safe.center.y, width, realm, pages, Close, true);
            var talk = root.GetComponentInChildren<GuardianTalk>();
            float lift = Mathf.Min(kit.Bottom + 40 * kit.U - box.y, kit.Edge - SkinUi.ScreenRect(Guardian(root).rectTransform).yMax);
            foreach (Transform piece in root) if (piece != scrim.transform) ((RectTransform)piece).anchoredPosition += new Vector2(0, lift);
            box.y += lift;
            float top = kit.Edge;
            if (skip)
            {
                float h = kit.Touch(40), w = ui.TextWidth(Words.ActionSkip, 15, SkinUi.Type.Number) + 32 * u;
                var rect = new Rect(safe.xMax - 12 * u - w, kit.Edge - h, w, h);
                ScreenKit.As(ui.TextButton("Skip lesson", rect, Words.ActionSkip, Close, false, root, out _, sizeDp: 15), ScreenKit.Role.Skip);
                top = rect.y - 8 * u;
            }
            if (pages.Any(page => page.Picture != null))
            {
                var guardian = SkinUi.ScreenRect(Guardian(root).rectTransform);
                var first = ui.Art.SkinUi(pages.First(page => page.Picture != null).Picture).rect;
                float aspect = first.width / first.height;
                float bottom = guardian.y + guardian.height * .82f + 8 * u, room = Mathf.Max(0, top - bottom);
                float cardHeight = Mathf.Min(room, 320 * d * kit.K, width * .86f / aspect), cardWidth = cardHeight * aspect;
                var card = ui.Rect<Image>(name + " card", new Rect(safe.center.x - cardWidth / 2, bottom + (room - cardHeight) / 2, cardWidth, cardHeight), root);
                card.preserveAspect = true; card.raycastTarget = false;
                void Show(TalkPage page) { card.enabled = page.Picture != null; if (page.Picture != null) card.sprite = ui.Art.SkinUi(page.Picture); }
                Show(talk.Current); talk.Opened += Show;
            }
            if (!reducedMotion)
            {
                var group = root.gameObject.AddComponent<CanvasGroup>();
                var sequence = root.gameObject.AddComponent<PageSequence>();
                sequence.Add(0, .15f, t => group.alpha = t);
                foreach (var image in root.GetComponentsInChildren<Image>().Where(image => image.name.EndsWith(" guardian") || image.name.EndsWith(" paws")))
                {
                    var rect = image.rectTransform; var at = rect.anchoredPosition;
                    sequence.Add(.1f, .3f, t => rect.anchoredPosition = at - new Vector2(0, 24 * d * (1 - PageSequence.EaseOut(t))));
                }
            }
            var tap = ScreenKit.As(scrim.gameObject.AddComponent<Button>(), ScreenKit.Role.Anywhere); tap.transition = Selectable.Transition.None;
            tap.onClick.AddListener(() => talk.Tap());
            scrim.name = "Continue";
        }

        private Rect Speak(string name, Transform parent, float x, float rail, float width, PageCatalog.RealmPage realm, TalkPage[] pages,
            Action finished, bool hint)
        {
            var talk = ui.Talk(name, x, rail, width, U, realm, pages, finished, parent, hint);
            return SkinUi.ScreenRect((RectTransform)talk.transform);
        }
        private bool Compact => shell.SafeArea.height < 720 * ui.Density;
        private bool Tight => shell.SafeArea.height < 600 * ui.Density;

        private static TalkPage LevelLine(PageCatalog.GuardianLines lines, byte level)
        {
            if (level == Protocol.CampaignTargets.Length) return TalkPage.For(lines, TalkMoment.TrialIntro);
            return ((level - 1) % 5) switch {
                0 => TalkPage.For(lines, TalkMoment.Greeting),
                1 => new TalkPage(lines.respectLine, "satisfied"),
                2 => new TalkPage(lines.twoStar, "satisfied"),
                3 => new TalkPage(lines.oneStar, "idle"),
                _ => new TalkPage(lines.threeStar, "celebrate"),
            };
        }
        private static Image Guardian(Transform parent) =>
            parent.GetComponentsInChildren<Image>().FirstOrDefault(image => image.name.EndsWith(" guardian"));
    }
}
