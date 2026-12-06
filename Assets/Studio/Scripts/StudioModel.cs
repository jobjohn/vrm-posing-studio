using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UniVRM10;

namespace PosingStudio
{
    public enum LookMode
    {
        Front = 0,
        Camera = 1,
        Manual = 2,
    }

    /// <summary>手の形。curl: 0=伸ばす 1=握る（指ごと、親指から小指）、spread: 指の開き</summary>
    [Serializable]
    public sealed class HandParams
    {
        public float[] curl = new float[5];
        public float spread;

        public HandParams Clone() => new HandParams { curl = (float[])curl.Clone(), spread = spread };

        public static HandParams Of(float thumb, float index, float middle, float ring, float little, float spread) =>
            new HandParams { curl = new[] { thumb, index, middle, ring, little }, spread = spread };
    }

    /// <summary>
    /// 読み込んだ VRM 1 体。UniVRM のコントロールリグ（正規化ボーン）を通して姿勢を操作する。
    /// 正規化ボーンは T ポーズで回転が単位回転、軸がモデル空間にそろっているので、
    /// ポーズを別モデルに使い回せるうえ、左右反転も回転の成分の符号を変えるだけで済む。
    /// </summary>
    public sealed class StudioModel : IDisposable
    {
        public Vrm10Instance Instance { get; }
        public string SourcePath { get; }
        public string DisplayName { get; }
        public string Author { get; }
        public Transform Root => Instance.transform;
        public Transform Hips => bones[HumanBodyBones.Hips];
        public Vector3 RestHipsLocal { get; }
        public float HipsHeight { get; }

        public HandParams LeftHand = new HandParams();
        public HandParams RightHand = new HandParams();

        public LookMode LookMode = LookMode.Camera;
        public float LookYaw;
        public float LookPitch;

        readonly Dictionary<HumanBodyBones, Transform> bones = new Dictionary<HumanBodyBones, Transform>();
        readonly Dictionary<Transform, HumanBodyBones> boneOf = new Dictionary<Transform, HumanBodyBones>();
        readonly Dictionary<HumanBodyBones, Vector3> restDirs = new Dictionary<HumanBodyBones, Vector3>();
        readonly Dictionary<HumanBodyBones, float> restHeights = new Dictionary<HumanBodyBones, float>();

        static readonly HumanBodyBones[] GroundBones =
            { HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.LeftToes, HumanBodyBones.RightToes };

        public IEnumerable<HumanBodyBones> AvailableBones => bones.Keys;
        public IReadOnlyList<ExpressionKey> ExpressionKeys => Instance.Runtime.Expression.ExpressionKeys;

        public static async Task<StudioModel> LoadAsync(string path)
        {
            var instance = await Vrm10.LoadPathAsync(
                path,
                canLoadVrm0X: true,
                controlRigGenerationOption: ControlRigGenerationOption.Generate,
                showMeshes: true);
            if (instance == null) throw new Exception("VRM を読み込めませんでした");
            return new StudioModel(instance, path);
        }

        StudioModel(Vrm10Instance instance, string path)
        {
            Instance = instance;
            SourcePath = path;
            var meta = instance.Vrm != null ? instance.Vrm.Meta : null;
            DisplayName = meta != null && !string.IsNullOrWhiteSpace(meta.Name) ? meta.Name : System.IO.Path.GetFileNameWithoutExtension(path);
            Author = meta != null && meta.Authors != null ? string.Join(", ", meta.Authors) : "";

            var rig = instance.Runtime.ControlRig;
            foreach (var b in BoneInfo.All)
            {
                var t = rig.GetBoneTransform(b);
                if (t == null) continue;
                bones[b] = t;
                boneOf[t] = b;
            }
            RestHipsLocal = Hips.localPosition;
            HipsHeight = Mathf.Max(0.1f, RestHipsLocal.y);
            foreach (var b in GroundBones)
            {
                if (bones.TryGetValue(b, out var t)) restHeights[b] = t.position.y - Root.position.y;
            }

            // 指の向き（モデル空間）。T ポーズの今のうちに覚えておく
            foreach (var b in bones.Keys)
            {
                if (!BoneInfo.IsFinger(b)) continue;
                var t = bones[b];
                var child = t.childCount > 0 ? t.GetChild(0) : null;
                Vector3 dir;
                if (child != null && (child.position - t.position).sqrMagnitude > 1e-8f) dir = child.position - t.position;
                else if (t.parent != null) dir = t.position - t.parent.position;
                else dir = BoneInfo.IsLeft(b) ? Vector3.right : Vector3.left;
                restDirs[b] = Root.InverseTransformDirection(dir).normalized;
            }

            foreach (var r in instance.GetComponentsInChildren<Renderer>())
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                r.receiveShadows = true;
                if (r is SkinnedMeshRenderer smr) smr.updateWhenOffscreen = true;
            }
        }

        bool visible = true;

        /// <summary>モデルのメッシュの表示（ボーンの操作はできる）</summary>
        public bool Visible
        {
            get => visible;
            set
            {
                visible = value;
                foreach (var r in Instance.GetComponentsInChildren<Renderer>(true)) r.enabled = value;
            }
        }

        public bool TryGetBone(HumanBodyBones b, out Transform t) => bones.TryGetValue(b, out t);
        public Transform GetBone(HumanBodyBones b) => bones.TryGetValue(b, out var t) ? t : null;
        public bool HasBone(HumanBodyBones b) => bones.ContainsKey(b);
        public bool TryGetBoneType(Transform t, out HumanBodyBones b) => boneOf.TryGetValue(t, out b);

        /// <summary>親のヒューマノイドボーン（無ければ false）</summary>
        public bool TryGetParent(HumanBodyBones b, out HumanBodyBones parent)
        {
            parent = HumanBodyBones.LastBone;
            if (!bones.TryGetValue(b, out var t)) return false;
            var p = t.parent;
            while (p != null)
            {
                if (boneOf.TryGetValue(p, out parent)) return true;
                p = p.parent;
            }
            return false;
        }

        /// <summary>
        /// 体の範囲。メッシュの bounds は描画後にしか更新されずポーズ変更の直後は古いので、ボーンの位置から求める
        /// </summary>
        public Bounds GetBounds()
        {
            var bounds = new Bounds(Hips.position, Vector3.zero);
            foreach (var t in bones.Values) bounds.Encapsulate(t.position);
            var margin = HipsHeight * 0.1f;
            if (bones.TryGetValue(HumanBodyBones.Head, out var head))
            {
                // 頭のボーンは首の付け根にあるので、頭頂まで足す
                bounds.Encapsulate(head.position + head.rotation * Vector3.up * HipsHeight * 0.3f);
            }
            bounds.Expand(margin * 2f);
            return bounds;
        }

        // ---------------------------------------------------------------- 視線

        public void ApplyLook(Transform cameraTransform)
        {
            switch (LookMode)
            {
                case LookMode.Camera:
                    Instance.LookAtTargetType = VRM10ObjectLookAt.LookAtTargetTypes.SpecifiedTransform;
                    Instance.LookAtTarget = cameraTransform;
                    break;
                case LookMode.Front:
                    Instance.LookAtTargetType = VRM10ObjectLookAt.LookAtTargetTypes.YawPitchValue;
                    Instance.Runtime.LookAt.SetYawPitchManually(0, 0);
                    break;
                case LookMode.Manual:
                    Instance.LookAtTargetType = VRM10ObjectLookAt.LookAtTargetTypes.YawPitchValue;
                    Instance.Runtime.LookAt.SetYawPitchManually(LookYaw, LookPitch);
                    break;
            }
        }

        // ---------------------------------------------------------------- 表情

        public float GetExpression(ExpressionKey key) => Instance.Runtime.Expression.GetWeight(key);
        public void SetExpression(ExpressionKey key, float weight) => Instance.Runtime.Expression.SetWeight(key, Mathf.Clamp01(weight));

        public void ResetExpressions()
        {
            foreach (var k in ExpressionKeys) SetExpression(k, 0);
        }

        // ---------------------------------------------------------------- 姿勢

        public void ResetPose()
        {
            foreach (var t in bones.Values) t.localRotation = Quaternion.identity;
            Hips.localPosition = RestHipsLocal;
            LeftHand = new HandParams();
            RightHand = new HandParams();
        }

        public void ResetBone(HumanBodyBones b)
        {
            if (!bones.TryGetValue(b, out var t)) return;
            t.localRotation = Quaternion.identity;
            if (b == HumanBodyBones.Hips) t.localPosition = RestHipsLocal;
        }

        public void Mirror()
        {
            var rotations = new Dictionary<HumanBodyBones, Quaternion>();
            foreach (var kv in bones) rotations[kv.Key] = kv.Value.localRotation;
            foreach (var kv in rotations)
            {
                var target = BoneInfo.Mirror(kv.Key);
                if (bones.TryGetValue(target, out var t)) t.localRotation = BoneInfo.MirrorRotation(kv.Value);
            }
            var offset = Hips.localPosition - RestHipsLocal;
            offset.x = -offset.x;
            Hips.localPosition = RestHipsLocal + offset;
            (LeftHand, RightHand) = (RightHand, LeftHand);
        }

        /// <summary>片側の姿勢を反対側へ鏡写しでコピーする</summary>
        public void CopySide(bool leftToRight)
        {
            foreach (var b in bones.Keys)
            {
                if (leftToRight ? !BoneInfo.IsLeft(b) : !BoneInfo.IsRight(b)) continue;
                if (bones.TryGetValue(BoneInfo.Mirror(b), out var dst)) dst.localRotation = BoneInfo.MirrorRotation(bones[b].localRotation);
            }
            if (leftToRight) RightHand = LeftHand.Clone();
            else LeftHand = RightHand.Clone();
        }

        /// <summary>低い方の足が床に着くよう腰の高さを合わせる（T ポーズで立っていたときの足首・つま先の高さが基準）</summary>

        /// <summary>立っているときの足首の高さ（足の裏から足首まで）</summary>
        public float RestAnkleHeight(HumanBodyBones foot) => restHeights.TryGetValue(foot, out var h) ? Mathf.Max(0.02f, h) : 0.08f * HipsHeight / 0.85f;
        public void GroundFeet()
        {
            var lowest = float.MaxValue;
            foreach (var kv in restHeights)
            {
                lowest = Mathf.Min(lowest, bones[kv.Key].position.y - Root.position.y - kv.Value);
            }
            if (lowest == float.MaxValue) return;
            Hips.position += Vector3.down * lowest;
        }

        /// <summary>
        /// 床に座る・ひざをつくポーズ用: 足・つま先・ひざ・腰のうち一番低いところが床に着くよう、腰の高さを合わせる
        /// （体格で脚の長さが違っても、浮いたり沈んだりしない）
        /// </summary>
        public void GroundLowest()
        {
            var s = HipsHeight / 0.85f;
            var lowest = float.MaxValue;
            foreach (var kv in restHeights) lowest = Mathf.Min(lowest, bones[kv.Key].position.y - Root.position.y - kv.Value);
            // ひざの皿・お尻の厚み（ボーンから表面まで）
            foreach (var (b, margin) in new[] { (HumanBodyBones.LeftLowerLeg, 0.06f), (HumanBodyBones.RightLowerLeg, 0.06f), (HumanBodyBones.Hips, 0.13f) })
            {
                if (bones.TryGetValue(b, out var t)) lowest = Mathf.Min(lowest, t.position.y - Root.position.y - margin * s);
            }
            if (lowest == float.MaxValue) return;
            Hips.position += Vector3.down * lowest;
        }

        // ---------------------------------------------------------------- 手

        static readonly float[][] CurlAngles =
        {
            new[] { 35f, 45f, 55f }, // 親指
            new[] { 80f, 95f, 70f },
            new[] { 80f, 95f, 70f },
            new[] { 80f, 95f, 70f },
            new[] { 80f, 95f, 70f },
        };

        static readonly float[] SpreadWeights = { 0.3f, 1f, 0.25f, -0.6f, -1f };
        const float SpreadMax = 18f;


        /// <summary>指先の位置（先の関節から、骨の向きに少し伸ばした所）。finger: 0=親指 … 4=小指</summary>
        public bool TryGetFingerTip(bool left, int finger, out Vector3 tip)
        {
            tip = default;
            var distalB = BoneInfo.Finger(left, finger, 2);
            if (!bones.TryGetValue(distalB, out var distal) || !bones.TryGetValue(BoneInfo.Finger(left, finger, 1), out var mid)) return false;
            var dir = restDirs.TryGetValue(distalB, out var d) ? d : (left ? Vector3.right : Vector3.left);
            tip = distal.position + distal.rotation * dir * (Vector3.Distance(mid.position, distal.position) * 0.9f);
            return true;
        }
        public HandParams GetHand(bool left) => left ? LeftHand : RightHand;

        public void ApplyHand(bool left, HandParams p)
        {
            if (left) LeftHand = p.Clone();
            else RightHand = p.Clone();

            for (var f = 0; f < 5; f++)
            {
                for (var s = 0; s < 3; s++)
                {
                    var b = BoneInfo.Finger(left, f, s);
                    if (!bones.TryGetValue(b, out var t)) continue;
                    var dir = restDirs.TryGetValue(b, out var d) ? d : (left ? Vector3.right : Vector3.left);
                    var curlTarget = f == 0 ? new Vector3(0, -1, -0.7f).normalized : Vector3.down;
                    var curlAxis = Vector3.Cross(dir, curlTarget);
                    if (curlAxis.sqrMagnitude < 1e-6f) curlAxis = Vector3.forward;
                    var rot = Quaternion.AngleAxis(CurlAngles[f][s] * p.curl[f], curlAxis.normalized);

                    if (s == 0 && Mathf.Abs(SpreadWeights[f]) > 0)
                    {
                        var spreadTarget = SpreadWeights[f] > 0 ? Vector3.forward : Vector3.back;
                        var spreadAxis = Vector3.Cross(dir, spreadTarget);
                        if (spreadAxis.sqrMagnitude > 1e-6f)
                        {
                            rot = Quaternion.AngleAxis(SpreadMax * Mathf.Abs(SpreadWeights[f]) * p.spread, spreadAxis.normalized) * rot;
                        }
                    }
                    t.localRotation = rot;
                }
            }
        }

        // ---------------------------------------------------------------- スナップショット（元に戻す用）

        public sealed class Snapshot
        {
            public readonly Dictionary<HumanBodyBones, Quaternion> Rotations = new Dictionary<HumanBodyBones, Quaternion>();
            public Vector3 Hips;
            public Vector3 RootPosition;
            public Quaternion RootRotation;
            public readonly List<KeyValuePair<ExpressionKey, float>> Expressions = new List<KeyValuePair<ExpressionKey, float>>();
            public HandParams Left, Right;
            public LookMode Look;
            public float Yaw, Pitch;
        }

        public Snapshot Capture()
        {
            var s = new Snapshot
            {
                Hips = Hips.localPosition,
                RootPosition = Root.position,
                RootRotation = Root.rotation,
                Left = LeftHand.Clone(),
                Right = RightHand.Clone(),
                Look = LookMode,
                Yaw = LookYaw,
                Pitch = LookPitch,
            };
            foreach (var kv in bones) s.Rotations[kv.Key] = kv.Value.localRotation;
            foreach (var k in ExpressionKeys) s.Expressions.Add(new KeyValuePair<ExpressionKey, float>(k, GetExpression(k)));
            return s;
        }

        public void Restore(Snapshot s)
        {
            foreach (var kv in s.Rotations)
            {
                if (bones.TryGetValue(kv.Key, out var t)) t.localRotation = kv.Value;
            }
            Hips.localPosition = s.Hips;
            Root.SetPositionAndRotation(s.RootPosition, s.RootRotation);
            foreach (var kv in s.Expressions) SetExpression(kv.Key, kv.Value);
            LeftHand = s.Left.Clone();
            RightHand = s.Right.Clone();
            LookMode = s.Look;
            LookYaw = s.Yaw;
            LookPitch = s.Pitch;
        }

        // ---------------------------------------------------------------- ポーズファイル

        public PoseData ToPoseData(string name, bool includeExpressions)
        {
            var data = new PoseData
            {
                name = name,
                hipsOffset = (Hips.localPosition - RestHipsLocal) / HipsHeight,
                hasExpressions = includeExpressions,
                lookMode = (int)LookMode,
                lookYaw = LookYaw,
                lookPitch = LookPitch,
            };
            foreach (var b in BoneInfo.All)
            {
                if (bones.TryGetValue(b, out var t)) data.Set(b, t.localRotation);
            }
            if (includeExpressions)
            {
                foreach (var k in ExpressionKeys)
                {
                    var w = GetExpression(k);
                    if (w > 0.001f) data.expressions.Add(new PoseData.ExpressionWeight { name = k.Name, weight = w });
                }
            }
            return data;
        }

        [Flags]
        public enum ApplyParts
        {
            Body = 1,
            Hands = 2,
            Expressions = 4,
            All = Body | Hands | Expressions,
        }

        public void ApplyPose(PoseData data, ApplyParts parts = ApplyParts.All)
        {
            foreach (var kv in bones)
            {
                var finger = BoneInfo.IsFinger(kv.Key);
                if (finger && (parts & ApplyParts.Hands) == 0) continue;
                if (!finger && (parts & ApplyParts.Body) == 0) continue;
                kv.Value.localRotation = data.TryGet(kv.Key, out var q) ? Normalize(q) : Quaternion.identity;
            }
            if ((parts & ApplyParts.Body) != 0)
            {
                Hips.localPosition = RestHipsLocal + data.hipsOffset * HipsHeight;
            }
            if ((parts & ApplyParts.Hands) != 0)
            {
                // ファイルには手のスライダー値を持たないので、初期値に戻しておく
                LeftHand = new HandParams();
                RightHand = new HandParams();
            }
            if ((parts & ApplyParts.Expressions) != 0 && data.hasExpressions)
            {
                ResetExpressions();
                foreach (var e in data.expressions)
                {
                    foreach (var k in ExpressionKeys)
                    {
                        if (k.Name == e.name) SetExpression(k, e.weight);
                    }
                }
                LookMode = (LookMode)Mathf.Clamp(data.lookMode, 0, 2);
                LookYaw = data.lookYaw;
                LookPitch = data.lookPitch;
            }
        }

        static Quaternion Normalize(Quaternion q)
        {
            var m = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            return m < 1e-6f ? Quaternion.identity : new Quaternion(q.x / m, q.y / m, q.z / m, q.w / m);
        }

        public void Dispose()
        {
            if (Instance != null) UnityEngine.Object.Destroy(Instance.gameObject);
        }
    }
}
