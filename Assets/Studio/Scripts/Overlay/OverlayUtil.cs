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
