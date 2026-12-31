using ZKube.Core.Generated;
using System.Globalization;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;

namespace ZKube.Presentation
{
    public static class NumberFit
    {
        public static float Minimum(float sizeDp) => sizeDp >= 40 ? 28 : sizeDp > 20 ? 17 : Mathf.Min(sizeDp, 14);

        public static (string Text, float Size) Fit(SkinUi ui, string value, float width, float sizeDp, bool abbreviate = true)
        {
            float min = Minimum(sizeDp);
            float measured = ui.TextWidth(value, sizeDp, SkinUi.Type.Number);
            if (measured <= width) return (value, sizeDp);
            float scaled = Shrunk(sizeDp, width, measured);
            if (scaled >= min || !abbreviate) return (value, Mathf.Max(min, scaled));
            string shortened = Abbreviate(value);
            measured = ui.TextWidth(shortened, sizeDp, SkinUi.Type.Number);
            return (shortened, measured <= width ? sizeDp : Mathf.Max(min, Shrunk(sizeDp, width, measured)));
        }
        private static float Shrunk(float sizeDp, float width, float measured) => Mathf.Floor(sizeDp * width / measured * 10) / 10;

        public static string Within(SkinUi ui, string value, float width, float sizeDp) =>
            ui.TextWidth(value, sizeDp, SkinUi.Type.Number) <= width ? value : Abbreviate(value);

        public static TMP_Text Apply(SkinUi ui, TMP_Text text, float width, float sizeDp, bool abbreviate = true)
        {
            var (shown, size) = Fit(ui, text.text, width, sizeDp, abbreviate);
            text.text = shown; text.fontSize = size * ui.Density * ui.Scale;
            text.textWrappingMode = TextWrappingModes.NoWrap; text.overflowMode = TextOverflowModes.Overflow;
            return text;
        }

        public static string Figure(ulong value) =>
            value < 10_000_000 ? Words.Number(value) : Compact(value);

        public static string Abbreviate(string value)
        {
            string group = Regex.Escape(Words.FormatThousands), mark = Regex.Escape(Words.FormatDecimal);
            return Regex.Replace(value, @"\d{1,3}(?:" + group + @"\d{3})+(?:" + mark + @"\d+)?|\d{4,}(?:" + mark + @"\d+)?", match =>
                Compact(decimal.Parse(match.Value.Replace(Words.FormatThousands, "").Replace(Words.FormatDecimal, "."), CultureInfo.InvariantCulture)));
        }
        public static string Compact(decimal value) => Words.Compact(value);
    }
}
