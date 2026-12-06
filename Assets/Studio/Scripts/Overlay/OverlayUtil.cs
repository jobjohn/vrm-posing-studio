using UnityEngine;

namespace PosingStudio
{
    /// <summary>ギズモ類の共通処理。撮影時に写らないよう、すべて専用レイヤーに置く</summary>
    public static class OverlayUtil
    {
        public const int Layer = 31;
        public const int LayerMask = 1 << Layer;

        static Shader shader;
        static Mesh sphere;
        static Mesh cube;

        public static Material CreateMaterial(Color color, bool shaded, bool vertexColor)
        {
            if (shader == null) shader = Resources.Load<Shader>("Shaders/StudioOverlay");
            var m = new Material(shader);
            m.SetColor("_Color", color);
            m.SetFloat("_Shade", shaded ? 1 : 0);
            m.SetFloat("_UseVertexColor", vertexColor ? 1 : 0);
            return m;
        }

        public static Mesh Sphere => sphere != null ? sphere : sphere = PrimitiveMesh(PrimitiveType.Sphere);
        public static Mesh Cube => cube != null ? cube : cube = PrimitiveMesh(PrimitiveType.Cube);

        static Mesh cone;

        /// <summary>底面が z = -0.5（直径 1）、先端が z = +0.5 の円錐（矢印の先）</summary>
        public static Mesh Cone => cone != null ? cone : cone = BuildCone(20);

        static Mesh BuildCone(int segments)
        {
            var verts = new System.Collections.Generic.List<Vector3>();
            var normals = new System.Collections.Generic.List<Vector3>();
            var tris = new System.Collections.Generic.List<int>();
            for (var i = 0; i < segments; i++)
            {
                var a0 = i * Mathf.PI * 2f / segments;
                var a1 = (i + 1) * Mathf.PI * 2f / segments;
                var p0 = new Vector3(Mathf.Cos(a0) * 0.5f, Mathf.Sin(a0) * 0.5f, -0.5f);
                var p1 = new Vector3(Mathf.Cos(a1) * 0.5f, Mathf.Sin(a1) * 0.5f, -0.5f);
                var apex = new Vector3(0f, 0f, 0.5f);
                // 側面
                var n = Vector3.Cross(p1 - p0, apex - p0).normalized;
                var b = verts.Count;
                verts.Add(p0); verts.Add(apex); verts.Add(p1);
                normals.Add(n); normals.Add(n); normals.Add(n);
                tris.Add(b); tris.Add(b + 1); tris.Add(b + 2);
                // 底面
                b = verts.Count;
                verts.Add(new Vector3(0f, 0f, -0.5f)); verts.Add(p0); verts.Add(p1);
                normals.Add(Vector3.back); normals.Add(Vector3.back); normals.Add(Vector3.back);
                tris.Add(b); tris.Add(b + 1); tris.Add(b + 2);
            }
            var mesh = new Mesh { name = "OverlayCone" };
            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        static Mesh ring;

        /// <summary>直径 1 の輪（◯）と、真ん中の小さな点。xy 平面にあり、カメラへ向けて使う</summary>
        public static Mesh Ring => ring != null ? ring : ring = BuildRing(32, 0.5f, 0.36f, 0.12f);

        static Mesh BuildRing(int segments, float outer, float inner, float dot)
        {
            var verts = new System.Collections.Generic.List<Vector3>();
            var tris = new System.Collections.Generic.List<int>();
            for (var i = 0; i < segments; i++)
            {
                var a = i * Mathf.PI * 2f / segments;
                var d = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                verts.Add(d * outer);
                verts.Add(d * inner);
            }
            for (var i = 0; i < segments; i++)
            {
                var o0 = i * 2;
                var o1 = (i + 1) % segments * 2;
                tris.Add(o0); tris.Add(o0 + 1); tris.Add(o1);
                tris.Add(o1); tris.Add(o0 + 1); tris.Add(o1 + 1);
            }
            var center = verts.Count;
            verts.Add(Vector3.zero);
            for (var i = 0; i < segments; i++)
            {
                var a = i * Mathf.PI * 2f / segments;
                verts.Add(new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * dot);
            }
            for (var i = 0; i < segments; i++)
            {
                tris.Add(center);
                tris.Add(center + 1 + i);
                tris.Add(center + 1 + (i + 1) % segments);
            }
            var normals = new Vector3[verts.Count];
            for (var i = 0; i < normals.Length; i++) normals[i] = Vector3.back;
            var mesh = new Mesh { name = "OverlayRing" };
            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        static Mesh PrimitiveMesh(PrimitiveType type)
        {
            var go = GameObject.CreatePrimitive(type);
            var mesh = go.GetComponent<MeshFilter>().sharedMesh;
            Object.Destroy(go);
            return mesh;
        }

        public static GameObject CreateMeshObject(string name, Transform parent, Mesh mesh, Material material)
        {
            var go = new GameObject(name) { layer = Layer };
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return go;
        }

        public static LineRenderer CreateLine(string name, Transform parent, Material material, bool loop)
        {
            var go = new GameObject(name) { layer = Layer };
            go.transform.SetParent(parent, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.sharedMaterial = material;
            lr.useWorldSpace = true;
            lr.loop = loop;
            lr.numCapVertices = 2;
            lr.numCornerVertices = 2;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.alignment = LineAlignment.View;
            return lr;
        }

        /// <summary>カメラからの距離 d での、1 ピクセルあたりのワールド長</summary>
        public static float WorldPerPixel(Camera cam, Vector3 position)
        {
            var d = Vector3.Dot(position - cam.transform.position, cam.transform.forward);
            d = Mathf.Max(d, cam.nearClipPlane);
            return 2f * d * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(1f, cam.pixelHeight);
        }

        /// <summary>ワールド座標をスクリーン座標（左下原点）へ。カメラの後ろなら false</summary>
        public static bool ToScreen(Camera cam, Vector3 world, out Vector2 screen)
        {
            var p = cam.WorldToScreenPoint(world);
            screen = new Vector2(p.x, p.y);
            return p.z > 0;
        }

        public static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var len = ab.sqrMagnitude;
            if (len < 1e-6f) return Vector2.Distance(p, a);
            var t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / len);
            return Vector2.Distance(p, a + ab * t);
        }
    }
}
