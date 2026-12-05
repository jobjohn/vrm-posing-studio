using UnityEngine;

namespace PosingStudio
{
    /// <summary>色温度（ケルビン）からライトの色を作る。写真の照明でよく使う値をプリセットにする</summary>
    public static class ColorTemperature
    {
        public static readonly (int kelvin, string name)[] Presets =
        {
            (1900, "ろうそく"),
            (2700, "電球"),
            (3200, "ハロゲン"),
            (5000, "昼白"),
            (6500, "昼光"),
            (7500, "曇り"),
        };

        /// <summary>黒体の色の近似（Tanner Helland の式）。1000〜40000 K</summary>
        public static Color ToColor(float kelvin)
        {
            var t = Mathf.Clamp(kelvin, 1000f, 40000f) / 100f;
            float r, g, b;
            if (t <= 66f)
            {
                r = 255f;
                g = 99.4708025861f * Mathf.Log(t) - 161.1195681661f;
                b = t <= 19f ? 0f : 138.5177312231f * Mathf.Log(t - 10f) - 305.0447927307f;
            }
            else
            {
                r = 329.698727446f * Mathf.Pow(t - 60f, -0.1332047592f);
                g = 288.1221695283f * Mathf.Pow(t - 60f, -0.0755148492f);
                b = 255f;
            }
            return new Color(Mathf.Clamp01(r / 255f), Mathf.Clamp01(g / 255f), Mathf.Clamp01(b / 255f), 1f);
        }
    }
}
