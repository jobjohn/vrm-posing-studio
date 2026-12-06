using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PosingStudio
{
    /// <summary>
    /// 吸着先を選んでいる間、吸着できる面に黄色い点を並べ、カーソルの下の吸着先に丸を出す。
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

        /// <summary>自動テスト用: 今出している点の数</summary>
        public int Count { get; private set; }
        public bool CursorVisible => cursorObject != null && cursorObject.activeSelf;

        public void Initialize()
        {
            dots = new Mesh { name = "Snap Dots", indexFormat = IndexFormat.UInt32 };
            var dotMaterial = OverlayUtil.CreateMaterial(DotColor, false, false);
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

        /// <summary>点を並べる（位置と面の外向き）。radius は点の半径（メートル）</summary>
        public void Show(List<Vector3> points, List<Vector3> normals, float radius)
        {
            dotRadius = radius;
            var verts = new List<Vector3>(points.Count * (Sides + 1));
            var tris = new List<int>(points.Count * Sides * 3);
            for (var i = 0; i < points.Count; i++)
            {
                var n = normals[i];
                // 面から少し浮かせて、面とちらつかないように
                var c = points[i] + n * (radius * 0.4f);
                var u = Vector3.Cross(n, Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right).normalized * radius;
                var v = Vector3.Cross(n, u);
                var b = verts.Count;
                verts.Add(c);
                for (var k = 0; k < Sides; k++)
                {
                    var a = k * Mathf.PI * 2f / Sides;
                    verts.Add(c + u * Mathf.Cos(a) + v * Mathf.Sin(a));
                    tris.Add(b);
                    tris.Add(b + 1 + k);
                    tris.Add(b + 1 + (k + 1) % Sides);
                }
            }
            dots.Clear();
            dots.SetVertices(verts);
            dots.SetTriangles(tris, 0);
            dots.RecalculateBounds();
            Count = points.Count;
            dotsObject.SetActive(points.Count > 0);
        }

        public void Hide()
        {
            Count = 0;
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
