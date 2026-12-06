using UnityEngine;

namespace PosingStudio
{
    /// <summary>
    /// パース表示: 画角を広げながらカメラを寄せ（ドリーズーム）、中心に選んだ部位の見た目の大きさはそのままに、
    /// それより手前の部分を大きく・奥を小さく見せる（突き出した拳や足を強調するイラストの「パースをかける」）。
    /// 中心の部位（手・足・顔など）を選ぶと、カメラはその位置のまま、そこを向いて回る中心にする
    /// </summary>
    public sealed partial class StudioApp
    {
        /// <summary>パースの中心にできる部位（null は全身の中心、Selected は選んでいる関節・物体）</summary>
        public static readonly (string Label, HumanBodyBones? Bone)[] PerspectiveTargets =
        {
            ("全身", null),
            ("顔", HumanBodyBones.Head),
            ("胸", HumanBodyBones.Chest),
            ("腰", HumanBodyBones.Hips),
            ("右手", HumanBodyBones.RightHand),
            ("左手", HumanBodyBones.LeftHand),
            ("右足", HumanBodyBones.RightFoot),
            ("左足", HumanBodyBones.LeftFoot),
            ("選んでいるもの", HumanBodyBones.LastBone),
        };

        public const float PerspectiveMinFov = 20f;
        public const float PerspectiveMaxFov = 100f;

        public bool PerspectiveMode { get; private set; }
        /// <summary>パースの強さ（画角）</summary>
        public float PerspectiveFov { get; private set; } = 75f;
        /// <summary>PerspectiveTargets の番号</summary>
        public int PerspectiveTarget { get; private set; } = 4;
        float perspectiveRestoreFov;

        public void TogglePerspective()
        {
            if (PerspectiveMode)
            {
                // 元の画角に戻す（中心の部位の見た目の大きさはそのまま）
                DollyZoom(perspectiveRestoreFov);
                PerspectiveMode = false;
                SetStatus("パース表示をやめました");
            }
            else
            {
                perspectiveRestoreFov = CameraRig.FieldOfView;
                PerspectiveMode = true;
                AimAtPerspectiveTarget();
                DollyZoom(PerspectiveFov);
                SetStatus($"パース表示: 「{PerspectiveTargets[PerspectiveTarget].Label}」を中心に、手前ほど大きく見せます（強さと中心はビューポート左上で変えられます）");
            }
            SelectionChanged?.Invoke();
        }

        /// <summary>パースの強さ（画角）を変える。中心の部位の見た目の大きさは変えずに、カメラの距離を合わせる</summary>
        public void SetPerspectiveFov(float fov)
        {
            PerspectiveFov = Mathf.Clamp(fov, PerspectiveMinFov, PerspectiveMaxFov);
            if (PerspectiveMode) DollyZoom(PerspectiveFov);
            SelectionChanged?.Invoke();
        }

        public void SetPerspectiveTarget(int index)
        {
            PerspectiveTarget = Mathf.Clamp(index, 0, PerspectiveTargets.Length - 1);
            if (PerspectiveMode) AimAtPerspectiveTarget();
            SelectionChanged?.Invoke();
        }

        /// <summary>中心の部位の今の位置。分からなければ null</summary>
        public Vector3? PerspectiveTargetPosition()
        {
            var bone = PerspectiveTargets[PerspectiveTarget].Bone;
            if (bone == HumanBodyBones.LastBone)
            {
                if (SelectedObject != null) return SelectedObject.Transform.position;
                if (Selected.HasValue && Model != null && Model.TryGetBone(Selected.Value, out var st)) return st.position;
                bone = null;
            }
            if (Model == null) return null;
            if (!bone.HasValue) return Model.GetBounds().center;
            if (bone == HumanBodyBones.Chest && !Model.TryGetBone(HumanBodyBones.Chest, out _)) bone = HumanBodyBones.Spine;
            return Model.TryGetBone(bone.Value, out var t) ? t.position : Model.GetBounds().center;
        }

        /// <summary>カメラの位置はそのままで、中心の部位を向き、そこを回る中心にする</summary>
        public void AimAtPerspectiveTarget()
        {
            var target = PerspectiveTargetPosition();
            if (!target.HasValue) return;
            var cam = CameraRig.transform.position;
            var dir = target.Value - cam;
            var d = dir.magnitude;
            if (d < 0.05f) return;
            var yaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
            var pitch = Mathf.Asin(Mathf.Clamp(-dir.y / d, -1f, 1f)) * Mathf.Rad2Deg;
            CameraRig.Set(target.Value, yaw, Mathf.Clamp(pitch, -89f, 89f), d);
        }

        /// <summary>画角を fov にし、注視点（中心の部位）の見た目の大きさが変わらないよう距離を変える</summary>
        void DollyZoom(float fov)
        {
            var before = CameraRig.FieldOfView;
            var k = Mathf.Tan(before * 0.5f * Mathf.Deg2Rad) / Mathf.Tan(Mathf.Clamp(fov, 5f, 100f) * 0.5f * Mathf.Deg2Rad);
            CameraRig.FieldOfView = fov;
            CameraRig.Distance = Mathf.Clamp(CameraRig.Distance * k, 0.1f, 50f);
            CameraRig.Apply();
        }
    }
}
