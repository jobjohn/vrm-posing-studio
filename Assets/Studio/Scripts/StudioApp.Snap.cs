using System;
using UnityEngine;

namespace PosingStudio
{
    /// <summary>
    /// 吸着: 手（指）か足を選んでいるときに、体や物体の面をクリックすると、そこへ手のひら・足の裏を当てる。
    /// 手は指を 1 本ずつ曲げて、指先が面に触れるところで止める（腰・肩・頭などの丸みに沿う）
    /// </summary>
    public sealed partial class StudioApp
    {
        /// <summary>吸着モード（V）。オンの間は、面のクリックで選んでいる手足を吸着する。Ctrl+クリックならモードなしでも吸着</summary>
        public bool SnapMode { get; private set; }
        /// <summary>最後に吸着した面の点（自動テスト用）</summary>
        public Vector3 LastSnapPoint { get; private set; }

        public void ToggleSnapMode()
        {
            SnapMode = !SnapMode;
            SetStatus(SnapMode
                ? "吸着モード: 手か足を選んで体や物体の面をクリックすると手のひら・足の裏が、物体を選んでクリックするとその物体が、そこに付きます（V でやめる）"
                : "吸着モードをやめました");
            SelectionChanged?.Invoke();
        }

        /// <summary>吸着させる手足（指を選んでいればその手、つま先ならその足）。どちらでもなければ null</summary>
        public HumanBodyBones? SnapLimb
        {
            get
            {
                if (Model == null || !Selected.HasValue) return null;
                var b = Selected.Value;
                if (b == HumanBodyBones.LeftHand || b == HumanBodyBones.RightHand || b == HumanBodyBones.LeftFoot || b == HumanBodyBones.RightFoot) return b;
                if (BoneInfo.IsFinger(b)) return BoneInfo.IsLeft(b) ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;
                if (b == HumanBodyBones.LeftToes) return HumanBodyBones.LeftFoot;
                if (b == HumanBodyBones.RightToes) return HumanBodyBones.RightFoot;
                return null;
            }
        }

        static bool IsHand(HumanBodyBones b) => b == HumanBodyBones.LeftHand || b == HumanBodyBones.RightHand;

        /// <summary>吸着させる手足そのもの（付け根から先）。自分の腕・脚の面には付けない</summary>
        static bool InLimb(HumanBodyBones limb, HumanBodyBones? b)
        {
            if (!b.HasValue) return false;
            var v = b.Value;
            var left = BoneInfo.IsLeft(limb);
            if (IsHand(limb))
            {
                if (BoneInfo.IsFinger(v)) return BoneInfo.IsLeft(v) == left;
                return left
                    ? v == HumanBodyBones.LeftHand || v == HumanBodyBones.LeftLowerArm || v == HumanBodyBones.LeftUpperArm
                    : v == HumanBodyBones.RightHand || v == HumanBodyBones.RightLowerArm || v == HumanBodyBones.RightUpperArm;
            }
            return left
                ? v == HumanBodyBones.LeftFoot || v == HumanBodyBones.LeftToes || v == HumanBodyBones.LeftLowerLeg
                : v == HumanBodyBones.RightFoot || v == HumanBodyBones.RightToes || v == HumanBodyBones.RightLowerLeg;
        }

        /// <summary>画面の位置 screen の面に、選んでいる手足を吸着する。当たる面がなければ false</summary>
        public bool SnapSelectedAt(Vector2 screen) => SnapSelected(Camera.ScreenPointToRay(screen));

        /// <summary>吸着させる物体（ライト以外の物体を選んでいるとき）。なければ null</summary>
        public SceneObject SnapObjectTarget => SelectedObject != null && !SelectedObject.IsLight ? SelectedObject : null;

        /// <summary>吸着できるものを選んでいるか（手足か、ライト以外の物体）</summary>
        public bool CanSnap => SnapLimb.HasValue || SnapObjectTarget != null;

        public bool SnapSelected(Ray ray)
        {
            if (SnapObjectTarget != null) return SnapObject(SnapObjectTarget, ray);
            var limb = SnapLimb;
            if (!limb.HasValue) return false;
            var l = limb.Value;
            var surface = ModelSurface.Build(Model);
            Func<HumanBodyBones?, bool> skip = b => InLimb(l, b);

            // 体の面と物体の面の、手前の方
            var hasBody = surface.Raycast(ray, 1000f, skip, out var bodyHit);
            var obj = Objects.Raycast(ray, out var objHit);
            Vector3 point, normal;
            string what;
            if (obj != null && (!hasBody || objHit.distance < bodyHit.Distance))
            {
                point = objHit.point;
                normal = objHit.normal;
                what = obj.Name;
            }
            else if (hasBody)
            {
                point = bodyHit.Point;
                normal = bodyHit.Normal;
                what = bodyHit.Bone.HasValue ? BoneInfo.DisplayName(bodyHit.Bone.Value) : "体";
            }
            else return false;

            LastSnapPoint = point;
            History.Record(null, "吸着");
            PinFeetNow();
            var s = Model.HipsHeight / IkTarget.ReferenceHipsHeight;
            if (IsHand(l)) PlaceHand(l, point, normal, s, surface.Near(point, 0.35f * s), skip);
            else PlaceFoot(l, point, normal);
            SolvePins();
            NotifyPose();
            var limbName = IsHand(l) ? (l == HumanBodyBones.LeftHand ? "左手" : "右手") : (l == HumanBodyBones.LeftFoot ? "左足" : "右足");
            SetStatus($"{limbName}を「{what}」に吸着しました（Ctrl+Z で戻せます）");
            return true;
        }

        /// <summary>
        /// 物体を面に置く: 物体の上（ローカル +Y）を面の外向きにそろえ、形の底の真ん中が当たった点に来るようにする。
        /// 体の面ならそこに一番効いているボーンに付け（ポーズを変えても一緒に動く）、ほかの物体の面ならその物体と同じボーンに付ける
        /// </summary>
        bool SnapObject(SceneObject o, Ray ray)
        {
            var hasBody = false;
            var bodyHit = default(ModelSurface.Hit);
            if (Model != null) hasBody = ModelSurface.Build(Model).Raycast(ray, 1000f, _ => false, out bodyHit);
            var other = Objects.Raycast(ray, o, out var objHit);
            Vector3 point, normal;
            HumanBodyBones? bone;
            string what;
            if (other != null && (!hasBody || objHit.distance < bodyHit.Distance))
            {
                point = objHit.point;
                normal = objHit.normal;
                bone = other.Data.IsAttached ? other.Data.AttachedBone : (HumanBodyBones?)null;
                what = other.Name;
            }
            else if (hasBody)
            {
                point = bodyHit.Point;
                normal = bodyHit.Normal;
                bone = bodyHit.Bone ?? HumanBodyBones.Hips;
                what = bodyHit.Bone.HasValue ? BoneInfo.DisplayName(bodyHit.Bone.Value) : "体";
            }
            else return false;

            Transform boneT = null;
            if (bone.HasValue && (Model == null || !Model.TryGetBone(bone.Value, out boneT))) bone = null;

            History.Record(null, $"{o.Name} の吸着");
            var d = o.Data;
            var up = d.rotation * Vector3.up;
            d.rotation = Quaternion.FromToRotation(up, normal) * d.rotation;
            // 形の底の真ん中（メッシュの範囲の下の面の中心）を当たった点へ。エフェクトは置き場所そのものを点へ
            var offset = Vector3.zero;
            var mesh = o.Filter != null ? o.Filter.sharedMesh : null;
            if (mesh != null)
            {
                var b = mesh.bounds;
                offset = Vector3.Scale(new Vector3(-b.center.x, -b.min.y, -b.center.z), d.scale);
            }
            d.position = point + d.rotation * offset;
            if (bone.HasValue)
            {
                d.attachBone = (int)bone.Value + 1;
                SceneObjects.StoreAttachOffset(d, boneT);
            }
            else d.attachBone = 0;
            o.Synced = false;
            Objects.Apply(o);
            NotifyPose();
            SetStatus(bone.HasValue
                ? $"{o.Name} を「{what}」に吸着しました（{BoneInfo.DisplayName(bone.Value)}と一緒に動きます。Ctrl+Z で戻せます）"
                : $"{o.Name} を「{what}」に吸着しました（Ctrl+Z で戻せます）");
            return true;
        }

        /// <summary>手のひらを面に当て、指を面に沿わせる</summary>
        void PlaceHand(HumanBodyBones hand, Vector3 point, Vector3 normal, float s, ModelSurface near, Func<HumanBodyBones?, bool> skip)
        {
            var left = hand == HumanBodyBones.LeftHand;
            var t = Model.GetBone(hand);
            var middle = Model.GetBone(BoneInfo.Finger(left, 2, 0));
            var palmLength = middle != null ? Vector3.Distance(t.position, middle.position) : 0.08f * s;

            // 指を伸ばしてから向きを決める（手のひら = 手首の下側、指 = 手首から中指の付け根）
            var hp = Model.GetHand(left).Clone();
            for (var f = 0; f < 5; f++) hp.curl[f] = 0f;
            hp.spread = 0.15f;
            Model.ApplyHand(left, hp);

            var palm = t.rotation * Vector3.down;
            // VRM は +Z を向くので、左手の指は -X 側
            var fingers = t.rotation * (left ? Vector3.left : Vector3.right);
            // 手のひらを面へ向け、指の向きは今の向きを面に沿わせたもの
            var q1 = Quaternion.FromToRotation(palm, -normal);
            var f1 = q1 * fingers;
            var fd = Vector3.ProjectOnPlane(fingers, normal);
            if (fd.sqrMagnitude < 1e-4f) fd = Vector3.ProjectOnPlane(Vector3.down, normal);
            if (fd.sqrMagnitude < 1e-4f) fd = Vector3.ProjectOnPlane(Model.Root.forward, normal);
            var q2 = Quaternion.FromToRotation(Vector3.ProjectOnPlane(f1, normal), fd);
            var rotation = q2 * q1 * t.rotation;

            // 手のひらの中心（手首と中指の付け根の間）が面の少し上に来るよう、手首を置く
            var palmThickness = 0.02f * s;
            var wrist = point + normal * palmThickness - fd.normalized * (palmLength * 0.55f);
            t.rotation = rotation;
            MoveEffector(hand, wrist);
            t.rotation = rotation;

            // 手のひらの真下の面に合わせて、めり込み・浮きを直す（クリックした点と手のひらの中心は少しずれるため）
            if (middle != null)
            {
                var palmCenter = (t.position + middle.position) * 0.5f;
                var g = SurfaceGap(near, palmCenter, normal, s, skip);
                if (g.HasValue && Mathf.Abs(g.Value - palmThickness) > 0.002f)
                {
                    MoveEffector(hand, t.position + normal * (palmThickness - g.Value));
                    t.rotation = rotation;
                }
            }

            // 指: 曲げを少しずつ増やし、指先が面に触れたところで止める
            var radius = 0.009f * s;
            for (var f = 0; f < 5; f++)
            {
                var max = f == 0 ? 0.6f : 1.1f;
                var chosen = f == 0 ? 0.15f : 0.3f;
                float? touchCurl = null;
                float aboveG = float.MaxValue, aboveC = chosen;
                float penG = float.MinValue, penC = chosen;
                float? prevG = null;
                var prevC = 0f;
                for (var c = -0.2f; c <= max + 1e-4f; c += 0.05f)
                {
                    hp.curl[f] = c;
                    Model.ApplyHand(left, hp);
                    if (!Model.TryGetFingerTip(left, f, out var tip)) break;
                    var gap = SurfaceGap(near, tip, normal, s, skip);
                    if (!gap.HasValue) { prevG = null; continue; }
                    var g = gap.Value - radius;
                    // 指先が面に触れた（または 1 歩で面を通り過ぎた）ところで止める
                    if (Mathf.Abs(g) <= radius * 0.5f) { touchCurl = c; break; }
                    if (prevG.HasValue && prevG.Value > 0f && g < 0f) { touchCurl = prevG.Value < -g ? prevC : c; break; }
                    if (g > 0f && g < aboveG) { aboveG = g; aboveC = c; }
                    if (g < 0f && g > penG) { penG = g; penC = c; }
                    prevG = g;
                    prevC = c;
                }
                // 触れなければ: 面の近くを浮いているならその曲げ、どこでもめり込むなら一番浅いところ、面がなければ自然な曲げ
                hp.curl[f] = touchCurl ?? (aboveG < 0.05f * s ? aboveC : penG > float.MinValue && aboveG == float.MaxValue ? penC : chosen);
                Model.ApplyHand(left, hp);
            }
        }

        /// <summary>tip から面までの距離（面の外なら正、めり込んでいれば負）。真下に面がなければ null</summary>
        float? SurfaceGap(ModelSurface near, Vector3 tip, Vector3 normal, float s, Func<HumanBodyBones?, bool> skip)
        {
            var lift = 0.08f * s;
            var ray = new Ray(tip + normal * lift, -normal);
            float? d = null;
            if (near.Raycast(ray, lift * 3f, skip, out var h)) d = h.Distance;
            if (Physics.Raycast(ray, out var oh, lift * 3f, SceneObjects.LayerMask) && (!d.HasValue || oh.distance < d.Value)) d = oh.distance;
            return d.HasValue ? d.Value - lift : (float?)null;
        }

        /// <summary>足の裏を面に当てる（つま先の向きは今の向きを面に沿わせたもの）</summary>
        void PlaceFoot(HumanBodyBones foot, Vector3 point, Vector3 normal)
        {
            var t = Model.GetBone(foot);
            var sole = t.rotation * Vector3.down;
            var forward = t.rotation * Vector3.forward;
            var q1 = Quaternion.FromToRotation(sole, -normal);
            var f1 = q1 * forward;
            var fd = Vector3.ProjectOnPlane(forward, normal);
            if (fd.sqrMagnitude < 1e-4f) fd = Vector3.ProjectOnPlane(Model.Root.forward, normal);
            var q2 = Quaternion.FromToRotation(Vector3.ProjectOnPlane(f1, normal), fd);
            var rotation = q2 * q1 * t.rotation;
            // 足首は、立っているときの足首の高さだけ面から離す
            var ankle = point + normal * Model.RestAnkleHeight(foot);
            t.rotation = rotation;
            MoveEffector(foot, ankle);
            t.rotation = rotation;
            var toes = Model.GetBone(foot == HumanBodyBones.LeftFoot ? HumanBodyBones.LeftToes : HumanBodyBones.RightToes);
            if (toes != null) toes.localRotation = Quaternion.identity;
        }
    }
}
