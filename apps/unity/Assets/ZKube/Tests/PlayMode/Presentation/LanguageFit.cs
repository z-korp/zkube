using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using ZKube.Core.Generated;
using ZKube.Presentation;

namespace ZKube.Tests.Presentation
{
    public static class LanguageFit
    {
        public const float FloorDp = 11;
        private static readonly Dictionary<string, bool> englishScrolls = new Dictionary<string, bool>();
        private static readonly Dictionary<string, float> englishSize = new Dictionary<string, float>();

        public static IEnumerable<string> Faults(Component page, Rect screen, float density, float scale, string at)
        {
            string place = at; at = Words.Code + " " + at;
            foreach (var label in page.GetComponentsInChildren<TMP_Text>())
            {
                if (!label.isActiveAndEnabled || string.IsNullOrWhiteSpace(label.text) || label.color.a < .01f) continue;
                if (label.GetComponentsInParent<CanvasGroup>().Any(group => group.alpha < .01f)) continue;
                label.ForceMeshUpdate();
                if (label.textInfo.characterCount == 0) continue;
                bool sign = !label.text.Any(char.IsLetterOrDigit);
                var box = label.rectTransform.rect; var drawn = sign ? Vector3.zero : label.textBounds.size;
                string words = "\"" + label.text.Replace("\n", " / ") + "\" (" + label.name + ")";
                float slack = 1.5f * density + .1f * label.fontSize;
                if (drawn.x > box.width + slack)
                    yield return at + ": " + words + " is " + (drawn.x - box.width).ToString("0", CultureInfo.InvariantCulture) + " px wider than its place";
                if (drawn.y > box.height + slack + .3f * label.fontSize)
                    yield return at + ": " + words + " is " + (drawn.y - box.height).ToString("0", CultureInfo.InvariantCulture) + " px taller than its place";
                if (label.textInfo.lineCount > 1 && label.GetComponentInParent<Button>() != null && label.GetComponentInParent<Button>().GetComponentsInChildren<TMP_Text>().Length == 1)
                    yield return at + ": " + words + " wraps on its button";
                for (int line = 0; line + 1 < label.textInfo.lineCount; line++)
                {
                    char last = label.textInfo.characterInfo[label.textInfo.lineInfo[line].lastCharacterIndex].character;
                    char next = label.textInfo.characterInfo[label.textInfo.lineInfo[line + 1].firstCharacterIndex].character;
                    if (char.IsLetter(last) && char.IsLetter(next) && last < 'ᄀ' && next < 'ᄀ')
                    { yield return at + ": " + words + " breaks a word in two"; break; }
                }
                var corners = new Vector3[4]; label.rectTransform.GetWorldCorners(corners);
                float centre = (corners[0].x + corners[2].x) / 2, left = centre - drawn.x / 2, right = centre + drawn.x / 2;
                if (label.alignment == TextAlignmentOptions.Left || label.alignment == TextAlignmentOptions.TopLeft || label.alignment == TextAlignmentOptions.MidlineLeft)
                { left = corners[0].x; right = left + drawn.x; }
                if (left < screen.xMin - slack || right > screen.xMax + slack)
                    yield return at + ": " + words + " leaves the screen";
                string sized = place + "|" + (label.text.Any(char.IsLetter) ? label.name : label.text); float size = label.fontSize / density / scale;
                if (Words.Language == 0) englishSize[sized] = englishSize.TryGetValue(sized, out float known) ? Mathf.Min(known, size) : size;
                else if (size < FloorDp - .05f && (!englishSize.TryGetValue(sized, out float english) || size < english - .05f))
                    yield return at + ": " + words + " is set at " + size.ToString("0.#", CultureInfo.InvariantCulture) + " dp, under the floor and under English";
            }
        }

        private static System.Text.RegularExpressions.Regex owned; private static int ownedLanguage = -1;
        private const string Signs = @"[\d\s\p{P}\p{S}]";
        public static IEnumerable<string> Unowned(Component page, string at, params string[] known)
        {
            if (ownedLanguage != Words.Language)
            {
                var rows = new List<string>();
                for (int row = 0; row < Words.Count; row++)
                {
                    string text = Words.At(row);
                    string letters = System.Text.RegularExpressions.Regex.Replace(text, @"\{\d+\}|" + Signs, "");
                    if (letters.Length < (letters.Any(c => c >= '\u2e80') ? 1 : 2)) continue;
                    rows.Add(System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Escape(text), @"\\\{\d+}", ".+?"));
                }
                rows.AddRange(Words.Names.Select(System.Text.RegularExpressions.Regex.Escape));
                rows.Add("[1-9A-HJ-NP-Za-km-z]{3,6}…[1-9A-HJ-NP-Za-km-z]{3,6}");
                owned = new System.Text.RegularExpressions.Regex("^(?:" + string.Join("|", rows.OrderByDescending(row => row.Length)) + "|" + Signs + ")+$",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant |
                    System.Text.RegularExpressions.RegexOptions.Singleline, System.TimeSpan.FromSeconds(2));
                ownedLanguage = Words.Language;
            }
            foreach (var label in page.GetComponentsInChildren<TMP_Text>())
            {
                if (!label.isActiveAndEnabled || string.IsNullOrWhiteSpace(label.text) || label.color.a < .01f) continue;
                string text = System.Text.RegularExpressions.Regex.Replace(label.text, "<[^>]+>", "");
                foreach (string word in known.Where(word => !string.IsNullOrEmpty(word))) text = text.Replace(word, " ");
                bool mine;
                try { mine = owned.IsMatch(text); } catch (System.Text.RegularExpressions.RegexMatchTimeoutException) { mine = false; }
                if (!mine && (label.name.EndsWith(" words") || label.name.EndsWith(" lead")))
                    mine = Enumerable.Range(0, Words.Count).Any(row => Words.At(row).IndexOf(text.Trim(), System.StringComparison.OrdinalIgnoreCase) >= 0);
                if (!mine) yield return Words.Code + " " + at + ": \"" + label.text.Replace("\n", " / ") + "\" (" + label.name + ") is not the catalogue's";
            }
        }

        public static IEnumerable<string> Faults(PageShell shell, float scale, string at)
        {
            Canvas.ForceUpdateCanvases();
            const float density = 1;
            foreach (string fault in Faults(shell, shell.ScreenArea, density, scale, at)) yield return fault;
            bool scrolls = shell.Scroll.content.rect.height > shell.Viewport.rect.height + .5f;
            if (Words.Language == 0) englishScrolls[at] = scrolls;
            else if (scrolls && englishScrolls.TryGetValue(at, out bool english) && !english)
                yield return Words.Code + " " + at + ": the page scrolls, and it does not in English";
        }
    }
}
