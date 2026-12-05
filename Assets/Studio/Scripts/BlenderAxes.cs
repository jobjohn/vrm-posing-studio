using UnityEngine;

namespace PosingStudio
{
    /// <summary>
    /// 画面に出す軸は Blender と同じにする（右手系・Z が上・キャラクターは -Y を向き、キャラクターの左が +X）。
    /// 中身は Unity の座標（左手系・Y が上・VRM は +Z を向く）のままなので、表示と入力のところでここを通して変換する。
    /// Blender (x, y, z) = Unity (-x, -z, y)
    /// </summary>
    public static class BlenderAxes
    {
        /// <summary>Blender の +X・+Y・+Z が指す Unity の向き</summary>
        public static readonly Vector3[] Dirs = { Vector3.left, Vector3.back, Vector3.up };

        /// <summary>Blender の軸 i の大きさが入っている、Unity の localScale の成分（X→x、Y→z、Z→y）</summary>
        public static readonly int[] ScaleComponent = { 0, 2, 1 };

        public static Vector3 ToBlender(Vector3 u) => new Vector3(-u.x, -u.z, u.y);

        public static Vector3 FromBlender(Vector3 b) => new Vector3(-b.x, b.z, -b.y);

        static readonly Matrix4x4 M = new Matrix4x4(
            new Vector4(-1, 0, 0, 0),
            new Vector4(0, 0, 1, 0),
            new Vector4(0, -1, 0, 0),
            new Vector4(0, 0, 0, 1));

        /// <summary>Unity の回転を、Blender の XYZ オイラー角（度）にする</summary>
        public static Vector3 ToEuler(Quaternion q)
        {
            var r = M * Matrix4x4.Rotate(q) * M.transpose;
            // R = Rz(γ)·Ry(β)·Rx(α) の分解
            var beta = Mathf.Asin(Mathf.Clamp(-r.m20, -1f, 1f));
            float alpha, gamma;
            if (Mathf.Abs(r.m20) < 0.9999f)
            {
                alpha = Mathf.Atan2(r.m21, r.m22);
                gamma = Mathf.Atan2(r.m10, r.m00);
            }
            else
            {
                // 真上・真下を向いたとき（ジンバルロック）は X を 0 にする
                alpha = 0f;
                gamma = Mathf.Atan2(-r.m01, r.m11);
            }
            return new Vector3(alpha, beta, gamma) * Mathf.Rad2Deg;
        }

        /// <summary>Blender の XYZ オイラー角（度）を、Unity の回転にする</summary>
        public static Quaternion FromEuler(Vector3 e)
        {
            var r = RotZ(e.z * Mathf.Deg2Rad) * RotY(e.y * Mathf.Deg2Rad) * RotX(e.x * Mathf.Deg2Rad);
            return (M.transpose * r * M).rotation;
        }

        static Matrix4x4 RotX(float a)
        {
            float c = Mathf.Cos(a), s = Mathf.Sin(a);
            return new Matrix4x4(new Vector4(1, 0, 0, 0), new Vector4(0, c, s, 0), new Vector4(0, -s, c, 0), new Vector4(0, 0, 0, 1));
        }

        static Matrix4x4 RotY(float a)
        {
            float c = Mathf.Cos(a), s = Mathf.Sin(a);
            return new Matrix4x4(new Vector4(c, 0, -s, 0), new Vector4(0, 1, 0, 0), new Vector4(s, 0, c, 0), new Vector4(0, 0, 0, 1));
        }

        static Matrix4x4 RotZ(float a)
        {
            float c = Mathf.Cos(a), s = Mathf.Sin(a);
            return new Matrix4x4(new Vector4(c, s, 0, 0), new Vector4(-s, c, 0, 0), new Vector4(0, 0, 1, 0), new Vector4(0, 0, 0, 1));
        }
    }
}
