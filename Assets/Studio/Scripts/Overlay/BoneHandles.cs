using System.Collections.Generic;
using UnityEngine;

namespace PosingStudio
{
    /// <summary>関節の位置に球（動かせる関節＝制御点は ◯）を出し、クリックでボーンを選べるようにする。骨は線で結ぶ</summary>
    public sealed class BoneHandles : MonoBehaviour
    {
        static readonly Color Normal = new Color(0.9f, 0.92f, 1f, 0.75f);
        static readonly Color Movable = new Color(0.35f, 0.8f, 1f, 0.9f);
        static readonly Color Hover = new Color(1f, 0.95f, 0.4f, 1f);
        static readonly Color Selected = new Color(1f, 0.55f, 0.15f, 1f);

        public bool ShowBones = true;
        public bool ShowFingers = true;
        public HumanBodyBones? Hovered;
        public HumanBodyBones? SelectedBone;
        /// <summary>UI（インスペクタのボーンのボタン）でカーソルを乗せているボーン。ビューポートでも光らせる</summary>
        public HumanBodyBones? Highlight;

        Camera cam;
        StudioModel model;
        readonly Dictionary<HumanBodyBones, (Transform handle, Material material)> handles = new Dictionary<HumanBodyBones, (Transform, Material)>();
        readonly List<(HumanBodyBones child, HumanBodyBones parent)> links = new List<(HumanBodyBones, HumanBodyBones)>();
        Mesh lineMesh;
        GameObject lineObject;
        readonly List<Vector3> lineVertices = new List<Vector3>();
        readonly List<Color> lineColors = new List<Color>();
        readonly List<int> lineIndices = new List<int>();

        public void Initialize(Camera camera)
        {
            cam = camera;
            lineMesh = new Mesh { name = "Skeleton" };
            lineMesh.MarkDynamic();
            lineObject = OverlayUtil.CreateMeshObject("Skeleton", transform, lineMesh, OverlayUtil.CreateMaterial(Color.white, false, true));
        }

        public void SetModel(StudioModel m)
        {
            foreach (var h in handles.Values)
            {
                Destroy(h.handle.gameObject);
                Destroy(h.material);
            }
            handles.Clear();
            links.Clear();
            model = m;
            SelectedBone = null;
            Hovered = null;
            if (model == null) return;

            foreach (var b in model.AvailableBones)
            {
                if (b == HumanBodyBones.LeftEye || b == HumanBodyBones.RightEye || b == HumanBodyBones.Jaw) continue;
                var material = OverlayUtil.CreateMaterial(Normal, true, false);
                var go = OverlayUtil.CreateMeshObject(BoneInfo.DisplayName(b), transform, BoneInfo.IsMovable(b) ? OverlayUtil.Ring : OverlayUtil.Sphere, material);
                handles[b] = (go.transform, material);
                if (model.TryGetParent(b, out var parent)) links.Add((b, parent));
            }
        }

        bool IsShown(HumanBodyBones b) => ShowBones && (ShowFingers || !BoneInfo.IsFinger(b));

        public bool TryPick(Vector2 mouse, out HumanBodyBones bone)
        {
            bone = HumanBodyBones.LastBone;
            if (model == null || !ShowBones || !model.Visible) return false;
            var best = float.MaxValue;
            foreach (var kv in handles)
            {
                if (!IsShown(kv.Key)) continue;
                if (!model.TryGetBone(kv.Key, out var t)) continue;
                if (!OverlayUtil.ToScreen(cam, t.position, out var sp)) continue;
                var radius = BoneInfo.IsFinger(kv.Key) ? 8f : 13f;
                var d = Vector2.Distance(sp, mouse);
                if (d > radius) continue;
                // カーソルに一番近い球。ほぼ重なっているときは手前を優先する
                var score = d + Vector3.Distance(cam.transform.position, t.position) * 0.5f;
                if (score < best)
                {
                    best = score;
                    bone = kv.Key;
                }
            }
            return best < float.MaxValue;
        }

        void LateUpdate()
        {
            // モデルを隠しているときは、関節の球と骨の線も隠す（見えない所をクリックで選べないように）
            if (model == null || model.Instance == null || !model.Visible)
            {
                lineObject.SetActive(false);
                foreach (var h in handles.Values) h.handle.gameObject.SetActive(false);
                return;
            }

            foreach (var kv in handles)
            {
                var shown = IsShown(kv.Key) && model.TryGetBone(kv.Key, out _);
                var handle = kv.Value.handle;
                handle.gameObject.SetActive(shown);
                if (!shown) continue;
                var bone = model.GetBone(kv.Key);
                var finger = BoneInfo.IsFinger(kv.Key);
                var movable = BoneInfo.IsMovable(kv.Key);
                // 動かせる関節（制御点）は、カメラに向けた ◯ で出す
                var pixels = finger ? 7f : movable ? 18f : 11f;
                var size = OverlayUtil.WorldPerPixel(cam, bone.position) * pixels;
                handle.SetPositionAndRotation(bone.position, movable ? cam.transform.rotation : Quaternion.identity);
                handle.localScale = Vector3.one * size;

                Color c;
                if (SelectedBone == kv.Key) c = Selected;
                else if (Hovered == kv.Key || Highlight == kv.Key) c = Hover;
                else c = movable ? Movable : Normal;
                kv.Value.material.SetColor("_Color", c);
            }

            lineObject.SetActive(ShowBones);
            if (!ShowBones) return;
            lineVertices.Clear();
            lineColors.Clear();
            lineIndices.Clear();
            foreach (var (child, parent) in links)
            {
                if (!IsShown(child)) continue;
                var a = model.GetBone(parent);
                var b = model.GetBone(child);
                if (a == null || b == null) continue;
                var color = SelectedBone == child || SelectedBone == parent ? new Color(1f, 0.7f, 0.3f, 0.9f) : new Color(0.8f, 0.85f, 1f, 0.45f);
                lineIndices.Add(lineVertices.Count);
                lineVertices.Add(a.position);
                lineColors.Add(color);
                lineIndices.Add(lineVertices.Count);
                lineVertices.Add(b.position);
                lineColors.Add(color);
            }
            lineMesh.Clear();
            lineMesh.SetVertices(lineVertices);
            lineMesh.SetColors(lineColors);
            lineMesh.SetIndices(lineIndices, MeshTopology.Lines, 0);
            lineMesh.RecalculateBounds();
        }
    }
}
