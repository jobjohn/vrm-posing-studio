using System;
using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace PosingStudio
{
    /// <summary>Windows のアイコンフォント（Segoe Fluent Icons / Segoe MDL2 Assets）の字形でアイコンを出す</summary>
    public static class Icons
    {
        public const string Camera = "";
        public const string Sun = "";
        public const string HalfSun = "";
        public const string SmallSun = "";
        public const string Bulb = "";
        public const string Layers = "";
        public const string Picture = "";
        public const string Grid = "";
        public const string Person = "";
        public const string Walk = "";
        public const string Hand = "";
        public const string Smile = "";
        public const string Library = "";
        public const string Eye = "";
        public const string EyeOff = "";
        public const string Undo = "";
        public const string Redo = "";
        public const string Check = "";
        public const string ChevronDown = "";
        public const string ChevronUp = "";
        public const string Move = "";
        public const string Rotate = "";
        public const string Frame = "";
        public const string Pin = "";
        public const string Circle = "";
        public const string Folder = "";
        public const string Add = "";
        /// <summary>エフェクト（稲妻。Segoe MDL2 / Fluent Icons の LightningBolt）</summary>
        public const string Effect = "";
        /// <summary>パース表示（Segoe MDL2 / Fluent Icons の 3D の立方体）</summary>
        public const string Perspective = "\uF158";
        /// <summary>部位選択（タッチの指）</summary>
        public const string Parts = "\uE7C9";
        /// <summary>吸着（リンク）</summary>
        public const string Snap = "\uE71B";

        static FontDefinition? font;

        static FontDefinition? Font
        {
            get
            {
                if (font.HasValue) return font;
                foreach (var family in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
                {
                    try
                    {
                        var asset = FontAsset.CreateFontAsset(family, "Regular");
                        if (asset == null) continue;
                        font = FontDefinition.FromSDFFont(asset);
                        return font;
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning($"[PosingStudio] Icon font {family}: {e.Message}");
                    }
                }
                return null;
            }
        }

        /// <summary>要素の文字をアイコンフォントにする</summary>
        public static void Apply(VisualElement e)
        {
            var f = Font;
            if (f.HasValue) e.style.unityFontDefinition = new StyleFontDefinition(f.Value);
        }

        public static Label Create(string glyph, string className = "icon")
        {
            var l = new Label(glyph);
            l.AddToClassList(className);
            l.pickingMode = PickingMode.Ignore;
            Apply(l);
            return l;
        }
    }
}
