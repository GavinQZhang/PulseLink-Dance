using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.TextCore.Text;

namespace PulseLink.UnityEditor
{
    public static class PixelFontPreparation
    {
        const string Base = "Assets/PulseLink/Resources/Fonts/";

        public static void Ensure()
        {
            FontAsset fallback = EnsureFont("NotoSansSC.otf", "NotoFallback", 36, 5, GlyphRenderMode.SDFAA);
            EnsureFont("FusionPixel12SC.ttf", "FusionPixelUI", 24, 2, GlyphRenderMode.RASTER_HINTED, fallback: fallback);
            EnsureFont("PixelifySans-Bold.ttf", "PixelifyUI", 32, 2, GlyphRenderMode.RASTER_HINTED,
                seed: "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789.,:!? /%+-", fallback: fallback);
            AssetDatabase.SaveAssets();
        }

        static FontAsset EnsureFont(string file, string asset, int pointSize, int padding, GlyphRenderMode mode, string seed = null, FontAsset fallback = null)
        {
            string path = Base + asset + ".asset";
            FontAsset current = AssetDatabase.LoadAssetAtPath<FontAsset>(path);
            if (current != null) return current;
            Font source = AssetDatabase.LoadAssetAtPath<Font>(Base + file);
            if (source == null) throw new InvalidOperationException("Cannot import UI font " + file);
            FontAsset font = FontAsset.CreateFontAsset(source, pointSize, padding, mode, 1024, 1024, AtlasPopulationMode.Dynamic, true);
            if (font == null) throw new InvalidOperationException("Cannot create UI font asset from " + file);
            font.name = asset;
            if (fallback != null) font.fallbackFontAssetTable = new List<FontAsset> { fallback };
            if (!string.IsNullOrEmpty(seed))
            {
                if (!font.TryAddCharacters(seed, out string missing))
                    throw new InvalidOperationException(file + " is missing required characters: " + missing);
                font.atlasPopulationMode = AtlasPopulationMode.Static;
            }
            foreach (Texture2D texture in font.atlasTextures)
            {
                texture.name = asset + " Atlas";
                texture.filterMode = mode == GlyphRenderMode.RASTER_HINTED ? FilterMode.Point : FilterMode.Bilinear;
            }
            AssetDatabase.CreateAsset(font, path);
            if (font.material != null) AssetDatabase.AddObjectToAsset(font.material, font);
            foreach (Texture2D texture in font.atlasTextures) AssetDatabase.AddObjectToAsset(texture, font);
            EditorUtility.SetDirty(font);
            return font;
        }
    }
}
