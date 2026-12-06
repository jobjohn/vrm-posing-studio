using System.Collections.Generic;
using UnityEngine;

namespace PosingStudio
{
    /// <summary>
    /// 追加したライトの位置に印を出し、向き（ディレクショナル・スポット）を線で示す。クリックで選べる。
    /// スポットライトは照らす範囲（円すい）の縁も描く
    /// </summary>
    public sealed class SceneObjectMarkers : MonoBehaviour
    {
        const float MarkerPixels = 12f;
        const float PickPixels = 13f;
        const int RimSegments = 32;
        static readonly Color Hover = new Color(1f, 0.95f, 0.4f, 1f);
        static readonly Color Selected = new Color(1f, 0.55f, 0.15f, 1f);

        public int HoveredId;
        public int SelectedId;
        /// <summary>ワークスペースの行にカーソルを乗せている物体。ビューポートでも光らせる</summary>
        public int HighlightId;

        sealed class Marker
        {
            public Transform Ball;
            public Material BallMaterial;
            public LineRenderer Direction;
            public LineRenderer Rim;
            public LineRenderer Edges;
            public Material LineMaterial;
        }

        Camera cam;
        SceneObjects objects;
        // 選んでいる・カーソルの下の物体（ライト以外）を囲む枠
        Mesh boxMesh;
        GameObject boxObject;
        readonly List<Vector3> boxVertices = new List<Vector3>();
        readonly List<Color> boxColors = new List<Color>();
        readonly List<int> boxIndices = new List<int>();
        readonly Dictionary<int, Marker> markers = new Dictionary<int, Marker>();
        readonly List<int> stale = new List<int>();

        public void Initialize(Camera camera, SceneObjects sceneObjects)
        {
            cam = camera;
            objects = sceneObjects;
            boxMesh = new Mesh { name = "Object Outline" };
            boxMesh.MarkDynamic();
            boxObject = OverlayUtil.CreateMeshObject("Object Outline", transform, boxMesh, OverlayUtil.CreateMaterial(Color.white, false, true));
        }

        /// <summary>カーソルの下のライト・エフェクト</summary>
        public SceneObject Pick(Vector2 mouse)
        {
            SceneObject best = null;
            var bestD = PickPixels;
            foreach (var o in objects.Items)
            {
                if (!o.HasMarker || !OverlayUtil.ToScreen(cam, o.Transform.position, out var sp)) continue;
                var d = Vector2.Distance(sp, mouse);
                if (d >= bestD) continue;
                bestD = d;
                best = o;
            }
            return best;
        }

        /// <summary>自動テスト用: 枠を描いている物体の数</summary>
        public int OutlinedCount { get; private set; }

        /// <summary>選んでいる物体（オレンジ）とカーソルの下の物体（黄色）を、向きに沿った箱の線で囲む</summary>
        void UpdateOutline()
        {
            boxVertices.Clear();
            boxColors.Clear();
            boxIndices.Clear();
            OutlinedCount = 0;
            foreach (var o in objects.Items)
            {
                if (!o.IsShape || o.Filter == null || !o.Data.visible) continue;
                var selected = o.Id == SelectedId;
                if (!selected && o.Id != HoveredId && o.Id != HighlightId) continue;
                AddBox(o.Transform, o.Filter.sharedMesh.bounds, selected ? Selected : Hover);
                OutlinedCount++;
            }
            boxObject.SetActive(OutlinedCount > 0);
            if (OutlinedCount == 0) return;
            boxMesh.Clear();
            boxMesh.SetVertices(boxVertices);
            boxMesh.SetColors(boxColors);
            boxMesh.SetIndices(boxIndices, MeshTopology.Lines, 0);
            boxMesh.RecalculateBounds();
        }

        void AddBox(Transform t, Bounds local, Color color)
        {
            // 少し大きくして、面と重ならないようにする
            var e = local.extents * 1.02f;
            var first = boxVertices.Count;
            for (var i = 0; i < 8; i++)
            {
                var c = local.center + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
                boxVertices.Add(t.TransformPoint(c));
                boxColors.Add(color);
            }
            int[] edges = { 0, 1, 2, 3, 4, 5, 6, 7, 0, 2, 1, 3, 4, 6, 5, 7, 0, 4, 1, 5, 2, 6, 3, 7 };
            foreach (var k in edges) boxIndices.Add(first + k);
        }

        /// <summary>自動テスト用: スポットライトの縁を描いているか</summary>
        public bool ShowsCone(int id) => markers.TryGetValue(id, out var m) && m.Rim.gameObject.activeSelf;

        Marker Create(int id)
        {
            var m = new Marker
            {
                BallMaterial = OverlayUtil.CreateMaterial(Color.white, true, false),
                LineMaterial = OverlayUtil.CreateMaterial(Color.white, false, false),
            };
            m.Ball = OverlayUtil.CreateMeshObject("Light " + id, transform, OverlayUtil.Sphere, m.BallMaterial).transform;
            m.Direction = OverlayUtil.CreateLine("Light Dir " + id, transform, m.LineMaterial, false);
            m.Direction.positionCount = 2;
            m.Rim = OverlayUtil.CreateLine("Light Rim " + id, transform, m.LineMaterial, true);
            m.Rim.positionCount = RimSegments;
            m.Edges = OverlayUtil.CreateLine("Light Edges " + id, transform, m.LineMaterial, false);
            m.Edges.positionCount = 5;
            return m;
        }

        static void Destroy(Marker m)
        {
            Object.Destroy(m.Ball.gameObject);
            Object.Destroy(m.Direction.gameObject);
            Object.Destroy(m.Rim.gameObject);
            Object.Destroy(m.Edges.gameObject);
            Object.Destroy(m.BallMaterial);
            Object.Destroy(m.LineMaterial);
        }

        void LateUpdate()
        {
            UpdateOutline();
            // 消えたライトの印を片付ける
            stale.Clear();
            foreach (var id in markers.Keys)
            {
                var o = objects.Find(id);
                if (o == null || !o.HasMarker) stale.Add(id);
            }
            foreach (var id in stale)
            {
                Destroy(markers[id]);
                markers.Remove(id);
            }

            foreach (var o in objects.Items)
            {
                if (!o.HasMarker) continue;
                if (!markers.TryGetValue(o.Id, out var m))
                {
                    m = Create(o.Id);
                    markers[o.Id] = m;
                }
                var p = o.Transform.position;
                var forward = o.Transform.forward;
                var wpp = OverlayUtil.WorldPerPixel(cam, p);
                m.Ball.position = p;
                m.Ball.localScale = Vector3.one * wpp * MarkerPixels;

                var c = o.Data.color;
                c.a = 1f;
                if (!o.Data.visible) c = new Color(0.45f, 0.45f, 0.45f, 0.8f);
                if (o.Id == SelectedId) c = Selected;
                else if (o.Id == HoveredId || o.Id == HighlightId) c = Hover;
                m.BallMaterial.SetColor("_Color", c);
                var lc = c;
                lc.a = 0.8f;
                m.LineMaterial.SetColor("_Color", lc);

                // ポイントライトは向きがないので線なし
                var kind = o.Data.kind;
                var hasDirection = o.IsEffect ? EffectFactory.HasFlowDirection(kind) : kind != SceneObjectKind.PointLight;
                m.Direction.gameObject.SetActive(hasDirection);
                var length = kind == SceneObjectKind.SpotLight ? Mathf.Min(o.Data.range, 0.6f) : o.IsEffect ? 0.35f * o.Transform.lossyScale.x : wpp * 60f;
                m.Direction.SetPosition(0, p);
                m.Direction.SetPosition(1, p + forward * length);
                m.Direction.widthMultiplier = wpp * 2f;

                // スポットライトは、線の先に照らす範囲の円と、そこへの縁の線を描く
                var spot = kind == SceneObjectKind.SpotLight;
                m.Rim.gameObject.SetActive(spot);
                m.Edges.gameObject.SetActive(spot);
                if (!spot) continue;
                var radius = length * Mathf.Tan(Mathf.Clamp(o.Data.spotAngle, 1f, 179f) * 0.5f * Mathf.Deg2Rad);
                var center = p + forward * length;
                var right = o.Transform.right * radius;
                var up = o.Transform.up * radius;
                for (var i = 0; i < RimSegments; i++)
                {
                    var a = i * Mathf.PI * 2f / RimSegments;
                    m.Rim.SetPosition(i, center + right * Mathf.Cos(a) + up * Mathf.Sin(a));
                }
                m.Rim.widthMultiplier = wpp * 1.5f;
                m.Edges.SetPosition(0, center + right);
                m.Edges.SetPosition(1, p);
                m.Edges.SetPosition(2, center - right);
                m.Edges.SetPosition(3, p);
                m.Edges.SetPosition(4, center + up);
                m.Edges.widthMultiplier = wpp * 1.5f;
            }
        }
    }
}
