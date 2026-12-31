using TMPro;
using UnityEngine;
using UnityEngine.TextCore;

namespace ZKube.Presentation
{
    public static class CurrencyMark
    {
        public const string Tag = "<sprite name=\"currency\">";
        public const float HeightEm = .72f, ClearHeights = .5f, GradientFromDp = 20;
        public enum Version { Gradient, White, Black }
        private static readonly string[] staged = { "ZKube/Marks/Currency", "ZKube/Marks/CurrencyWhite", "ZKube/Marks/CurrencyBlack" };
        private static readonly TMP_SpriteAsset[] marks = new TMP_SpriteAsset[staged.Length];
        private static bool looked;

        public static Version For(float sizeDp, bool lit) =>
            lit ? Version.Black : sizeDp * HeightEm >= GradientFromDp ? Version.Gradient : Version.White;

        public static void Wear(TMP_Text label, float sizeDp, bool lit)
        {
            if (!looked)
            {
                looked = true;
                for (int i = 0; i < staged.Length; i++)
                    if (Resources.Load<Sprite>(staged[i]) is Sprite mark) marks[i] = Inline(mark);
            }
            var worn = marks[(int)For(sizeDp, lit)];
            if (worn != null) label.spriteAsset = worn;
        }

        private static TMP_SpriteAsset Inline(Sprite mark)
        {
            var asset = ScriptableObject.CreateInstance<TMP_SpriteAsset>();
            asset.name = mark.name; asset.hideFlags = HideFlags.HideAndDontSave;
            JsonUtility.FromJsonOverwrite("{\"m_Version\":\"1.1.0\"}", asset);
            var rect = mark.textureRect; float clear = ClearHeights * rect.height;
            asset.spriteSheet = mark.texture;
            var glyph = new TMP_SpriteGlyph(0, new GlyphMetrics(rect.width, rect.height, clear, rect.height, clear + rect.width),
                new GlyphRect(Mathf.RoundToInt(rect.x), Mathf.RoundToInt(rect.y), Mathf.RoundToInt(rect.width), Mathf.RoundToInt(rect.height)), 1, 0);
            asset.spriteGlyphTable.Add(glyph);
            asset.spriteCharacterTable.Add(new TMP_SpriteCharacter(0xFFFE, asset, glyph) { name = "currency", scale = 1 });
            var face = asset.faceInfo;
            face.pointSize = rect.height / HeightEm; face.scale = 1; face.ascentLine = rect.height; face.descentLine = 0; face.baseline = 0;
            face.lineHeight = rect.height;
            asset.faceInfo = face;
            asset.UpdateLookupTables();
            var shader = Shader.Find("TextMeshPro/Sprite") ?? throw new System.InvalidOperationException("The inline sprite shader is not in this build");
            asset.material = new Material(shader) { name = mark.name + " inline", mainTexture = mark.texture, hideFlags = HideFlags.HideAndDontSave };
            return asset;
        }
    }
}
