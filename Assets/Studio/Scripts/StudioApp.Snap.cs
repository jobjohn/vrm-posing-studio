using System;
using UnityEngine;

namespace PosingStudio
{
    /// <summary>
    /// 吸着: 手（指）・足・物体を選んで「吸着」（V）を押すと、吸着できる面に黄色い点が出る。点の出ている面をクリックすると、
    /// 手のひら・足の裏・物体の底をそこへ当てる（1 回付けたら終わり。Esc でやめる）。Ctrl+クリックなら、ボタンなしでもその場で吸着。
    /// 手は指を 1 本ずつ曲げて、指先が面に触れるところで止める（腰・肩・頭などの丸みに沿う）
    /// </summary>
    public sealed partial class StudioApp
    {
        /// <summary>吸着先を選んでいる最中（吸着ボタンか V で始まり、面をクリックするか Esc で終わる）</summary>
        public bool SnapPicking { get; private set; }
        /// <summary>最後に吸着した面の点（自動テスト用）</summary>
        public Vector3 LastSnapPoint { get; private set; }
        /// <summary>手を吸着するとき、手の向きを腕（前腕）の向きに合わせる。オフなら今の手の向きのまま面に沿わせる</summary>
        public bool SnapAlignHand { get; private set; } = true;

        // 吸着先を選んでいる間は、モデルの形（ポーズ）は変わらないので、1 回焼いたものを使い回す
        ModelSurface pickSurface;
        SceneObject pickObject;
        HumanBodyBones? pickLimb;
        float pickBuiltAt;

        /// <summary>吸着ボタン・V: 選んでいるものの吸着先を選び始める（選んでいる最中ならやめる）</summary>
        public void ToggleSnapMode()
        {
            if (SnapPicking)
            {
                EndSnapPick();
                SetStatus("吸着をやめました");
                return;
            }
            BeginSnapPick();
        }

        public void BeginSnapPick()
        {
            if (!CanSnap)
            {
                SetStatus("吸着するもの（手・指・足・つま先か、追加した物体）を選んでから「吸着」を押してください");
                return;
            }
            SnapPicking = true;
            pickObject = SnapObjectTarget;
            pickLimb = pickObject == null ? SnapLimb : null;
            pickSurface = Model != null ? ModelSurface.Build(Model) : null;
            ShowSnapDots();
            var what = pickObject != null ? pickObject.Name : LimbName(pickLimb.Value);
            SetStatus($"{what}の吸着先をクリックしてください（黄色い点の出ている面に付きます。Esc でやめる）");
            SelectionChanged?.Invoke();
        }

        public void EndSnapPick()
        {
            if (!SnapPicking) return;
            SnapPicking = false;
            pickSurface = null;
            pickObject = null;
            pickLimb = null;
            SnapDots.Hide();
            SelectionChanged?.Invoke();
        }

        public void ToggleSnapAlignHand()
        {
            SnapAlignHand = !SnapAlignHand;
            SaveViewPrefs();
            SetStatus(SnapAlignHand ? "手を吸着するとき、手の向きを腕の向きに合わせます" : "手を吸着するとき、今の手の向きのまま面に沿わせます");
            SelectionChanged?.Invoke();
        }

        /// <summary>手を吸着するときの向きの設定（設定ファイルから）</summary>
        public void SetSnapAlignHand(bool on) => SnapAlignHand = on;

        static string LimbName(HumanBodyBones l) => IsHand(l) ? (l == HumanBodyBones.LeftHand ? "左手" : "右手") : (l == HumanBodyBones.LeftFoot ? "左足" : "右足");

        /// <summary>吸着先を選んでいる間に、選んでいるものが変わったらやめる（毎フレーム）</summary>
        /// <summary>自動テスト用: マウスの代わりにこの画面位置で点と丸を出す</summary>
        public Vector2? SnapPreviewAt { get; set; }

        void UpdateSnapPick(Vector2 mouse, bool overUI)
        {
            if (!SnapPicking) return;
            var limb = pickObject == null ? SnapLimb : null;
            if (SnapObjectTarget != pickObject || limb != pickLimb)
            {
                EndSnapPick();
                return;
            }
            // 髪や服の揺れ物は少しずつ動くので、点と面を 1 秒ごとに焼き直す
            if (Time.unscaledTime - pickBuiltAt > 1f && Model != null)
            {
                pickSurface = ModelSurface.Build(Model);
                ShowSnapDots();
            }
            if (SnapPreviewAt.HasValue) { mouse = SnapPreviewAt.Value; overUI = false; }
            // カーソルの近くの面にだけ細かい点を出し、カーソルの下の吸着先に大きめの丸を出す
            SnapDots.Refresh(Camera, overUI ? (Vector2?)null : mouse);
            if (!overUI && FindSnapTarget(Camera.ScreenPointToRay(mouse), pickSurface, out var h)) SnapDots.SetCursor(h.Point, h.Normal);
            else SnapDots.HideCursor();
        }

        /// <summary>吸着できる面（体と、選んでいるもの以外の物体）に点を並べる</summary>
        void ShowSnapDots()
        {
            var points = new System.Collections.Generic.List<Vector3>();
            var normals = new System.Collections.Generic.List<Vector3>();
            var s = Model != null ? Model.HipsHeight / IkTarget.ReferenceHipsHeight : 1f;
            if (pickSurface != null)
            {
                var limb = pickLimb;
                pickSurface.Sample(0.011f * s, limb.HasValue ? b => InLimb(limb.Value, b) : (Func<HumanBodyBones?, bool>)null, points, normals);
            }
            foreach (var o in Objects.Items)
            {
                if (o == pickObject || !o.Data.visible || o.Filter == null || o.Filter.sharedMesh == null || o.Collider == null || !o.Collider.enabled) continue;
                ModelSurface.SampleMesh(o.Filter.sharedMesh, o.Transform.localToWorldMatrix, 0.014f * s, 12000, points, normals);
            }
            SnapDots.Show(points, normals, 0.0026f * s);
            pickBuiltAt = Time.unscaledTime;
        }

        struct SnapTarget
        {
            public Vector3 Point;
            public Vector3 Normal;
            /// <summary>体の面ならそこに効いているボーン、物体の面ならその物体が付いているボーン</summary>
            public HumanBodyBones? Bone;
            public string What;
        }

        /// <summary>光線の先の吸着先（体の面と物体の面の手前の方）。手足は自分の腕・脚に、物体は自分自身には付けない</summary>
        bool FindSnapTarget(Ray ray, ModelSurface surface, out SnapTarget target)
        {
            target = default;
            var obj = SnapObjectTarget;
            var limb = obj == null ? SnapLimb : null;
            if (obj == null && !limb.HasValue) return false;
            Func<HumanBodyBones?, bool> skip = limb.HasValue ? b => InLimb(limb.Value, b) : (Func<HumanBodyBones?, bool>)null;
            var bodyHit = default(ModelSurface.Hit);
            var hasBody = surface != null && surface.Raycast(ray, 1000f, skip, out bodyHit);
            var other = Objects.Raycast(ray, obj, out var objHit);
            if (other != null && (!hasBody || objHit.distance < bodyHit.Distance))
            {
                target = new SnapTarget
                {
                    Point = objHit.point,
                    Normal = objHit.normal,
                    Bone = other.Data.IsAttached ? other.Data.AttachedBone : (HumanBodyBones?)null,
                    What = other.Name,
                };
                return true;
            }
            if (!hasBody) return false;
            target = new SnapTarget
            {
                Point = bodyHit.Point,
                Normal = bodyHit.Normal,
                Bone = bodyHit.Bone ?? HumanBodyBones.Hips,
                What = bodyHit.Bone.HasValue ? BoneInfo.DisplayName(bodyHit.Bone.Value) : "体",
            };
            return true;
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

        /// <summary>光線の先の面に、選んでいる手足か物体を吸着する。当たる面がなければ false。吸着先を選んでいる最中なら、付けたら終わる</summary>
        public bool SnapSelected(Ray ray)
        {
            var surface = SnapPicking ? pickSurface : Model != null ? ModelSurface.Build(Model) : null;
            if (!FindSnapTarget(ray, surface, out var t)) return false;
            LastSnapPoint = t.Point;
            var obj = SnapObjectTarget;
            if (obj != null) SnapObject(obj, t);
            else
            {
                var l = SnapLimb.Value;
                Func<HumanBodyBones?, bool> skip = b => InLimb(l, b);
                History.Record(null, "吸着");
                PinFeetNow();
                var s = Model.HipsHeight / IkTarget.ReferenceHipsHeight;
                if (IsHand(l)) PlaceHand(l, t.Point, t.Normal, s, surface.Near(t.Point, 0.35f * s), skip);
                else PlaceFoot(l, t.Point, t.Normal);
                SolvePins();
                NotifyPose();
                SetStatus($"{LimbName(l)}を「{t.What}」に吸着しました（Ctrl+Z で戻せます）");
            }
            EndSnapPick();
            return true;
        }

        /// <summary>
        /// 物体を面に置く: 物体の上（ローカル +Y）を面の外向きにそろえ、形の底の真ん中が当たった点に来るようにする。
        /// 体の面ならそこに一番効いているボーンに付け（ポーズを変えても一緒に動く）、ほかの物体の面ならその物体と同じボーンに付ける
        /// </summary>
        void SnapObject(SceneObject o, SnapTarget t)
        {
            var point = t.Point;
            var normal = t.Normal;
            var bone = t.Bone;
            var what = t.What;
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

            var start = t.rotation;
            // VRM は +Z を向くので、左手の指は -X 側
            var fingers = start * (left ? Vector3.left : Vector3.right);
            // 指の向き: まず今の向きを面に沿わせたもの
            var fd = Vector3.ProjectOnPlane(fingers, normal);
            if (fd.sqrMagnitude < 1e-4f) fd = Vector3.ProjectOnPlane(Vector3.down, normal);
            if (fd.sqrMagnitude < 1e-4f) fd = Vector3.ProjectOnPlane(Model.Root.forward, normal);

            // 手のひらの中心（手首と中指の付け根の間）が面の少し上に来るよう、手首を置く
            var palmThickness = 0.02f * s;
            var rotation = PalmOn(start, left, normal, fd);
            t.rotation = rotation;
            MoveEffector(hand, point + normal * palmThickness - fd.normalized * (palmLength * 0.55f));
            t.rotation = rotation;

            // 腕に合わせる: 指の向きを、前腕（ひじ → 手首）の向きを面に沿わせたものにする（手首が不自然に折れないように）。
            // 手首の位置で腕の向きが変わるので、2 回繰り返して落ち着かせる
            var elbow = Model.GetBone(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
            for (var iter = 0; iter < 2 && SnapAlignHand && elbow != null; iter++)
            {
                var forearm = t.position - elbow.position;
                var along = Vector3.ProjectOnPlane(forearm, normal);
                // 前腕が面にほぼ垂直（面を真上から押す）なら、肩から手首の向きで決める
                if (along.sqrMagnitude < forearm.sqrMagnitude * 0.04f)
                {
                    var shoulder = Model.GetBone(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
                    if (shoulder != null) along = Vector3.ProjectOnPlane(t.position - shoulder.position, normal);
                }
                if (along.sqrMagnitude < 1e-6f) break;
                fd = along.normalized;
                rotation = PalmOn(start, left, normal, fd);
                t.rotation = rotation;
                MoveEffector(hand, point + normal * palmThickness - fd * (palmLength * 0.55f));
                t.rotation = rotation;
            }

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

        /// <summary>手のひら（手首の下側）を面へ向け、指（手首から中指の付け根）を fd へ向けた手の回転</summary>
        static Quaternion PalmOn(Quaternion current, bool left, Vector3 normal, Vector3 fd)
        {
            var palm = current * Vector3.down;
            var fingers = current * (left ? Vector3.left : Vector3.right);
            var q1 = Quaternion.FromToRotation(palm, -normal);
            var f1 = Vector3.ProjectOnPlane(q1 * fingers, normal);
            var q2 = Quaternion.FromToRotation(f1, Vector3.ProjectOnPlane(fd, normal));
            return q2 * q1 * current;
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
