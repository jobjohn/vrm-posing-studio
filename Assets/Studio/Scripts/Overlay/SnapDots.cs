using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PosingStudio
{
    /// <summary>
    /// 吸着先を選んでいる間、吸着できる面のうちマウスカーソルの近くにだけ細かい黄色い点を出し、カーソルの下の吸着先に丸を出す。
    /// 点は面に貼り付けた小さな円で、体や物体の陰になった点と、面の裏側から見た点は隠れる
    /// </summary>
    public sealed class SnapDots : MonoBehaviour
    {
        const int Sides = 6;
        const int CursorSides = 24;
        static readonly Color DotColor = new Color(1f, 0.88f, 0.15f, 0.95f);
        static readonly Color CursorColor = new Color(1f, 0.6f, 0.1f, 0.95f);

        Mesh dots;
        Mesh cursor;
        GameObject dotsObject;
        GameObject cursorObject;
        float dotRadius = 0.0045f;

        /// <summary>自動テスト用: 今出している点の数（カーソル付近だけ）</summary>
        public int Count { get; private set; }
        /// <summary>自動テスト用: 点を出せる候補の数（吸着できる面全体）</summary>
        public int CandidateCount => candidates.Count;
        public bool CursorVisible => cursorObject != null && cursorObject.activeSelf;

        /// <summary>カーソルからこの距離（画面のピクセル）までの点だけを出す。外側ほど薄く</summary>
        public float ScreenRadius = 85f;

        readonly List<Vector3> candidates = new List<Vector3>();
        readonly List<Vector3> candidateNormals = new List<Vector3>();
        readonly List<Vector3> verts = new List<Vector3>();
        readonly List<Color> colors = new List<Color>();
        readonly List<int> tris = new List<int>();

        public void Initialize()
        {
            dots = new Mesh { name = "Snap Dots", indexFormat = IndexFormat.UInt32 };
            var dotMaterial = OverlayUtil.CreateMaterial(Color.white, false, false);
            // カーソルから遠い点ほど薄くするため、頂点の色（不透明度）を使う
            dotMaterial.SetFloat("_UseVertexColor", 1f);
            // 体に隠れる点は見せない（ZTest LEqual）
            dotMaterial.SetFloat("_ZTest", (float)CompareFunction.LessEqual);
            // 面の裏から見た点も描かない（片面だけの髪を後ろから見ると髪は見えないのに、点だけ浮いて見えるため）
            dotMaterial.SetFloat("_Cull", (float)CullMode.Back);
            dotsObject = OverlayUtil.CreateMeshObject("Snap Dots", transform, dots, dotMaterial);
            dotsObject.SetActive(false);

            cursor = BuildRing(CursorSides);
            cursorObject = OverlayUtil.CreateMeshObject("Snap Cursor", transform, cursor, OverlayUtil.CreateMaterial(CursorColor, false, false));
            cursorObject.SetActive(false);
        }

        /// <summary>点を出せる場所（位置と面の外向き）を覚える。実際に出すのは Refresh でカーソル付近だけ。radius は点の半径（メートル）</summary>
        public void Show(List<Vector3> points, List<Vector3> normals, float radius)
        {
            dotRadius = radius;
            candidates.Clear();
            candidates.AddRange(points);
            candidateNormals.Clear();
            candidateNormals.AddRange(normals);
        }

        /// <summary>画面上でカーソル（mouse。null ならどこにも出さない）の近くにある候補だけ点にする（毎フレーム）</summary>
        public void Refresh(Camera cam, Vector2? mouse)
        {
            verts.Clear();
            colors.Clear();
            tris.Clear();
            Count = 0;
            if (cam != null && mouse.HasValue && candidates.Count > 0)
            {
                var vp = cam.projectionMatrix * cam.worldToCameraMatrix;
                // カメラは画面の一部（パネルの間）に描くので、その左下のずれも足す
                var rect = cam.pixelRect;
                var w = rect.width;
                var h = rect.height;
                var m = mouse.Value - rect.min;
                var r2 = ScreenRadius * ScreenRadius;
                var camPos = cam.transform.position;
                for (var i = 0; i < candidates.Count; i++)
                {
                    var p = candidates[i];
                    var n = candidateNormals[i];
                    // 裏向きの点は描かれないので、先に飛ばす
                    if (Vector3.Dot(n, camPos - p) <= 0f) continue;
                    var c = vp * new Vector4(p.x, p.y, p.z, 1f);
                    if (c.w <= 0f) continue;
                    var sx = (c.x / c.w * 0.5f + 0.5f) * w - m.x;
                    var sy = (c.y / c.w * 0.5f + 0.5f) * h - m.y;
                    var d2 = sx * sx + sy * sy;
                    if (d2 > r2) continue;
                    // 真ん中ほど濃く、外側へ薄く
                    var t = 1f - d2 / r2;
                    var color = DotColor;
                    color.a *= t * t * 0.9f + 0.1f;
                    AddDot(p, n, dotRadius * (0.6f + 0.4f * t), color);
                    Count++;
                }
            }
            dots.Clear();
            if (Count > 0)
            {
                dots.SetVertices(verts);
                dots.SetColors(colors);
                dots.SetTriangles(tris, 0);
                dots.RecalculateBounds();
            }
            dotsObject.SetActive(Count > 0);
        }

        void AddDot(Vector3 p, Vector3 n, float radius, Color color)
        {
            // 面から少し浮かせて、面とちらつかないように
            var c = p + n * (radius * 0.4f);
            var u = Vector3.Cross(n, Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right).normalized * radius;
            var v = Vector3.Cross(n, u);
            var b = verts.Count;
            verts.Add(c);
            colors.Add(color);
            for (var k = 0; k < Sides; k++)
            {
                var a = k * Mathf.PI * 2f / Sides;
                verts.Add(c + u * Mathf.Cos(a) + v * Mathf.Sin(a));
                colors.Add(color);
                tris.Add(b);
                tris.Add(b + 1 + k);
                tris.Add(b + 1 + (k + 1) % Sides);
            }
        }

        public void Hide()
        {
            Count = 0;
            candidates.Clear();
            candidateNormals.Clear();
            if (dotsObject != null) dotsObject.SetActive(false);
            HideCursor();
        }

        /// <summary>カーソルの下の吸着先に丸を出す（隠れていても見える）</summary>
        public void SetCursor(Vector3 point, Vector3 normal)
        {
            var t = cursorObject.transform;
            t.SetPositionAndRotation(point + normal * dotRadius * 0.6f, Quaternion.LookRotation(normal));
            t.localScale = Vector3.one * dotRadius * 4f;
            cursorObject.SetActive(true);
        }

        public void HideCursor()
        {
            if (cursorObject != null) cursorObject.SetActive(false);
        }

        /// <summary>半径 1 の輪（太さ 0.35）と真ん中の点。z が面の外向き</summary>
        static Mesh BuildRing(int sides)
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();
            for (var k = 0; k < sides; k++)
            {
                var a = k * Mathf.PI * 2f / sides;
                var d = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                verts.Add(d);
                verts.Add(d * 0.65f);
            }
            for (var k = 0; k < sides; k++)
            {
                var o0 = k * 2;
                var o1 = (k + 1) % sides * 2;
                tris.Add(o0); tris.Add(o0 + 1); tris.Add(o1);
                tris.Add(o1); tris.Add(o0 + 1); tris.Add(o1 + 1);
            }
            var center = verts.Count;
            verts.Add(Vector3.zero);
            for (var k = 0; k < sides; k++)
            {
                var a = k * Mathf.PI * 2f / sides;
                verts.Add(new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * 0.25f);
            }
            for (var k = 0; k < sides; k++)
            {
                tris.Add(center);
                tris.Add(center + 1 + k);
                tris.Add(center + 1 + (k + 1) % sides);
            }
            var mesh = new Mesh { name = "Snap Cursor" };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
