using UnityEngine;

namespace PosingStudio
{
    /// <summary>Move（IK）: 手首・足首・腰は移動と角度の両方を扱う。Rotate（FK）: 回転リングだけ</summary>
    public enum GizmoMode
    {
        Rotate,
        Move,
    }

    public enum GizmoHandle
    {
        None,
        RotateX,
        RotateY,
        RotateZ,
        RotateView,
        MoveX,
        MoveY,
        MoveZ,
        MovePlane,
        Swivel,
    }

    /// <summary>
    /// 回転リング（X/Y/Z と視線方向）・移動矢印・ひじ／ひざの向きのハンドルのギズモ。
    /// 描画とマウスでの操作量の計算を受け持つ
    /// </summary>
    public sealed class TransformGizmo : MonoBehaviour
    {
        const int Segments = 72;
        const float RadiusPixels = 85f;
        const float PickPixels = 9f;
        const float SwivelPickPixels = 12f;

        static readonly Color X = new Color(1f, 0.3f, 0.32f, 1f);
        static readonly Color Y = new Color(0.45f, 0.95f, 0.35f, 1f);
        static readonly Color Z = new Color(0.3f, 0.55f, 1f, 1f);
        static readonly Color View = new Color(0.9f, 0.9f, 0.95f, 0.8f);
        static readonly Color Highlight = new Color(1f, 0.92f, 0.3f, 1f);
        static readonly Color SwivelColor = new Color(1f, 0.55f, 0.75f, 1f);

        public bool Visible;
        /// <summary>回転リング（FK）を出す</summary>
        public bool ShowRings;
        /// <summary>移動矢印と中央の四角（IK・腰の移動）を出す</summary>
        public bool ShowArrows;
        /// <summary>矢印の先の形。移動は円錐（既定）、拡大縮小は四角</summary>
        public bool ScaleTips;
        /// <summary>ひじ・ひざの向きのハンドルを出す</summary>
        public bool ShowSwivel;
        public Vector3 Position;
        /// <summary>回転リングの向き（ボーンのローカル軸）</summary>
        public Quaternion RingRotation = Quaternion.identity;
        /// <summary>移動矢印の向き（モデルの軸）</summary>
        public Quaternion ArrowRotation = Quaternion.identity;
        /// <summary>ひじ・ひざの位置と、そこから外へ出したハンドルの位置</summary>
        public Vector3 SwivelJoint;
        public Vector3 SwivelHandle;
        public GizmoHandle Hovered;
        public GizmoHandle Active { get; private set; }

        Camera cam;
        LineRenderer[] rings;
        Material[] ringMaterials;
        LineRenderer[] arrows;
        Material[] arrowMaterials;
        Transform[] tips;
        MeshFilter[] tipMeshes;
        Transform center;
        Material centerMaterial;
        LineRenderer swivelLine;
        Transform swivelKnob;
        Material swivelMaterial;
        readonly Vector3[][] arcPoints = new Vector3[4][];

        // ドラッグ中の状態
        Vector2 dragStartMouse;
        Vector3 dragAxis;
        Vector2 dragTangent;
        float dragRadiusPixels;
        Vector3 dragStartPosition;
        float dragStartS;
        Vector3 dragStartHit;

        public void Initialize(Camera camera)
        {
            cam = camera;
            rings = new LineRenderer[4];
            ringMaterials = new Material[4];
            var ringColors = new[] { X, Y, Z, View };
            for (var i = 0; i < 4; i++)
            {
                ringMaterials[i] = OverlayUtil.CreateMaterial(ringColors[i], false, false);
                rings[i] = OverlayUtil.CreateLine("Ring" + i, transform, ringMaterials[i], i == 3);
                arcPoints[i] = new Vector3[i == 3 ? Segments : Segments / 2 + 1];
            }
            arrows = new LineRenderer[3];
            arrowMaterials = new Material[3];
            tips = new Transform[3];
            tipMeshes = new MeshFilter[3];
            var arrowColors = new[] { X, Y, Z };
            for (var i = 0; i < 3; i++)
            {
                arrowMaterials[i] = OverlayUtil.CreateMaterial(arrowColors[i], false, false);
                arrows[i] = OverlayUtil.CreateLine("Arrow" + i, transform, arrowMaterials[i], false);
                arrows[i].positionCount = 2;
                tips[i] = OverlayUtil.CreateMeshObject("Tip" + i, transform, OverlayUtil.Cone, arrowMaterials[i]).transform;
                tipMeshes[i] = tips[i].GetComponent<MeshFilter>();
            }
            centerMaterial = OverlayUtil.CreateMaterial(new Color(1f, 1f, 1f, 0.6f), false, false);
            center = OverlayUtil.CreateMeshObject("Center", transform, OverlayUtil.Cube, centerMaterial).transform;
            swivelMaterial = OverlayUtil.CreateMaterial(SwivelColor, false, false);
            swivelLine = OverlayUtil.CreateLine("SwivelLine", transform, swivelMaterial, false);
            swivelLine.positionCount = 2;
            swivelKnob = OverlayUtil.CreateMeshObject("SwivelKnob", transform, OverlayUtil.Sphere, swivelMaterial).transform;
        }

        float WorldRadius => OverlayUtil.WorldPerPixel(cam, Position) * RadiusPixels;

        /// <summary>リングと一緒に出すときは、矢印の先をリングの外に出す</summary>
        float ArrowLength => ShowRings ? 1.5f : 1f;

        Vector3 RingAxis(int i)
        {
            switch (i)
            {
                // 軸の色と向きは Blender と同じ（X 赤・Y 緑・Z 青、Z が上）
                case 0: return RingRotation * BlenderAxes.Dirs[0];
                case 1: return RingRotation * BlenderAxes.Dirs[1];
                case 2: return RingRotation * BlenderAxes.Dirs[2];
                default: return cam.transform.forward;
            }
        }

        Vector3 ArrowAxis(int i) => ArrowRotation * BlenderAxes.Dirs[i];

        bool Hot(GizmoHandle h) => Active == h || (Active == GizmoHandle.None && Hovered == h);

        /// <summary>リング i のうち、カメラから見て手前側の半円（視線リングは全周）の点列</summary>
        Vector3[] Arc(int i)
        {
            var pts = arcPoints[i];
            var axis = RingAxis(i);
            var radius = WorldRadius * (i == 3 ? 1.15f : 1f);
            var u = Vector3.Cross(axis, Mathf.Abs(Vector3.Dot(axis, Vector3.up)) > 0.9f ? Vector3.right : Vector3.up).normalized;
            var v = Vector3.Cross(axis, u);
            if (i == 3)
            {
                for (var k = 0; k < pts.Length; k++)
                {
                    var a = k * Mathf.PI * 2f / pts.Length;
                    pts[k] = Position + (u * Mathf.Cos(a) + v * Mathf.Sin(a)) * radius;
                }
                return pts;
            }
            var viewDir = (Position - cam.transform.position).normalized;
            var phi = Mathf.Atan2(Vector3.Dot(v, viewDir), Vector3.Dot(u, viewDir));
            for (var k = 0; k < pts.Length; k++)
            {
                var a = phi + Mathf.PI * 0.5f + Mathf.PI * k / (pts.Length - 1);
                pts[k] = Position + (u * Mathf.Cos(a) + v * Mathf.Sin(a)) * radius;
            }
            return pts;
        }

        void LateUpdate()
        {
            var rotate = Visible && ShowRings;
            var move = Visible && ShowArrows;
            var swivel = Visible && ShowSwivel;
            var width = Visible ? OverlayUtil.WorldPerPixel(cam, Position) : 0f;

            for (var i = 0; i < 4; i++)
            {
                rings[i].gameObject.SetActive(rotate);
                if (!rotate) continue;
                var pts = Arc(i);
                rings[i].positionCount = pts.Length;
                rings[i].SetPositions(pts);
                var hot = Hot(GizmoHandle.RotateX + i);
                rings[i].widthMultiplier = width * (hot ? 4.5f : 2.6f);
                ringMaterials[i].SetColor("_Color", hot ? Highlight : new[] { X, Y, Z, View }[i]);
            }

            for (var i = 0; i < 3; i++)
            {
                arrows[i].gameObject.SetActive(move);
                tips[i].gameObject.SetActive(move);
                if (!move) continue;
                var end = Position + ArrowAxis(i) * WorldRadius * ArrowLength;
                arrows[i].SetPosition(0, Position + ArrowAxis(i) * WorldRadius * 0.15f);
                arrows[i].SetPosition(1, end);
                var hot = Hot(GizmoHandle.MoveX + i);
                arrows[i].widthMultiplier = width * (hot ? 5f : 3f);
                arrowMaterials[i].SetColor("_Color", hot ? Highlight : new[] { X, Y, Z }[i]);
                var size = width * (hot ? 14f : 11f);
                if (ScaleTips)
                {
                    // 拡大縮小: 先端に四角
                    tipMeshes[i].sharedMesh = OverlayUtil.Cube;
                    tips[i].SetPositionAndRotation(end, ArrowRotation);
                    tips[i].localScale = Vector3.one * size;
                }
                else
                {
                    // 移動: 線の先に円錐（底面を線の端に置き、外向きにとがらせる）
                    var axis = ArrowAxis(i);
                    var length = size * 2f;
                    tipMeshes[i].sharedMesh = OverlayUtil.Cone;
                    tips[i].SetPositionAndRotation(end + axis * length * 0.5f, Quaternion.LookRotation(axis));
                    tips[i].localScale = new Vector3(size * 0.95f, size * 0.95f, length);
                }
            }
            center.gameObject.SetActive(move);
            if (move)
            {
                var hot = Hot(GizmoHandle.MovePlane);
                center.SetPositionAndRotation(Position, cam.transform.rotation);
                center.localScale = Vector3.one * width * (hot ? 18f : 14f);
                centerMaterial.SetColor("_Color", hot ? Highlight : new Color(1f, 1f, 1f, 0.6f));
            }

            swivelLine.gameObject.SetActive(swivel);
            swivelKnob.gameObject.SetActive(swivel);
            if (swivel)
            {
                var hot = Hot(GizmoHandle.Swivel);
                var w = OverlayUtil.WorldPerPixel(cam, SwivelHandle);
                swivelLine.SetPosition(0, SwivelJoint);
                swivelLine.SetPosition(1, SwivelHandle);
                swivelLine.widthMultiplier = w * 2f;
                swivelKnob.position = SwivelHandle;
                swivelKnob.localScale = Vector3.one * w * (hot ? 18f : 14f);
                swivelMaterial.SetColor("_Color", hot ? Highlight : SwivelColor);
            }
        }

        public GizmoHandle HitTest(Vector2 mouse)
        {
            if (!Visible) return GizmoHandle.None;
            if (ShowArrows && OverlayUtil.ToScreen(cam, Position, out var c) && Vector2.Distance(c, mouse) < 12f) return GizmoHandle.MovePlane;
            if (ShowSwivel && OverlayUtil.ToScreen(cam, SwivelHandle, out var s) && Vector2.Distance(s, mouse) < SwivelPickPixels) return GizmoHandle.Swivel;
            var best = PickPixels;
            var result = GizmoHandle.None;
            if (ShowArrows)
            {
                for (var i = 0; i < 3; i++)
                {
                    if (!OverlayUtil.ToScreen(cam, Position + ArrowAxis(i) * WorldRadius * 0.15f, out var a)) continue;
                    if (!OverlayUtil.ToScreen(cam, Position + ArrowAxis(i) * WorldRadius * (ArrowLength + 0.08f), out var b)) continue;
                    var d = OverlayUtil.DistanceToSegment(mouse, a, b);
                    if (d < best)
                    {
                        best = d;
                        result = GizmoHandle.MoveX + i;
                    }
                }
            }
            if (ShowRings)
            {
                for (var i = 0; i < 4; i++)
                {
                    var pts = Arc(i);
                    var count = i == 3 ? pts.Length + 1 : pts.Length;
                    for (var k = 1; k < count; k++)
                    {
                        if (!OverlayUtil.ToScreen(cam, pts[k - 1], out var a)) continue;
                        if (!OverlayUtil.ToScreen(cam, pts[k % pts.Length], out var b)) continue;
                        var d = OverlayUtil.DistanceToSegment(mouse, a, b);
                        if (d < best)
                        {
                            best = d;
                            result = GizmoHandle.RotateX + i;
                        }
                    }
                }
            }
            return result;
        }

        public static bool IsRotate(GizmoHandle h) => h >= GizmoHandle.RotateX && h <= GizmoHandle.RotateView;

        public void BeginDrag(GizmoHandle handle, Vector2 mouse)
        {
            Active = handle;
            dragStartMouse = mouse;
            dragStartPosition = Position;
            if (IsRotate(handle))
            {
                var i = handle - GizmoHandle.RotateX;
                dragAxis = RingAxis(i);
                // つかんだ点の接線方向（画面上）に動かした量を回転角にする
                var pts = Arc(i);
                var grab = pts[0];
                var bestD = float.MaxValue;
                foreach (var p in pts)
                {
                    if (!OverlayUtil.ToScreen(cam, p, out var sp)) continue;
                    var d = Vector2.Distance(sp, mouse);
                    if (d < bestD)
                    {
                        bestD = d;
                        grab = p;
                    }
                }
                var tangent = Vector3.Cross(dragAxis, grab - Position).normalized;
                OverlayUtil.ToScreen(cam, grab, out var g0);
                OverlayUtil.ToScreen(cam, grab + tangent * WorldRadius * 0.1f, out var g1);
                dragTangent = (g1 - g0).sqrMagnitude > 1e-4f ? (g1 - g0).normalized : Vector2.right;
                dragRadiusPixels = RadiusPixels;
            }
            else if (handle >= GizmoHandle.MoveX && handle <= GizmoHandle.MoveZ)
            {
                dragAxis = ArrowAxis(handle - GizmoHandle.MoveX);
                dragStartS = AxisParameter(mouse);
            }
            else if (handle == GizmoHandle.MovePlane)
            {
                dragStartHit = PlaneHit(mouse);
            }
        }

        public void EndDrag() => Active = GizmoHandle.None;

        /// <summary>ドラッグ開始からのワールド回転（リング）</summary>
        public Quaternion DragRotation(Vector2 mouse, bool snap)
        {
            var angle = Vector2.Dot(mouse - dragStartMouse, dragTangent) / dragRadiusPixels * Mathf.Rad2Deg;
            if (snap) angle = Mathf.Round(angle / 15f) * 15f;
            return Quaternion.AngleAxis(angle, dragAxis);
        }

        /// <summary>ドラッグ開始からの移動量（矢印・中央の四角）</summary>
        public Vector3 DragOffset(Vector2 mouse)
        {
            if (Active == GizmoHandle.MovePlane) return PlaneHit(mouse) - dragStartHit;
            return dragAxis * (AxisParameter(mouse) - dragStartS);
        }

        float AxisParameter(Vector2 mouse)
        {
            var ray = cam.ScreenPointToRay(mouse);
            var w0 = dragStartPosition - ray.origin;
            var b = Vector3.Dot(dragAxis, ray.direction);
            var denom = 1f - b * b;
            if (Mathf.Abs(denom) < 1e-4f) return dragStartS;
            return (b * Vector3.Dot(ray.direction, w0) - Vector3.Dot(dragAxis, w0)) / denom;
        }

        Vector3 PlaneHit(Vector2 mouse)
        {
            var plane = new Plane(-cam.transform.forward, dragStartPosition);
            var ray = cam.ScreenPointToRay(mouse);
            return plane.Raycast(ray, out var t) ? ray.GetPoint(t) : dragStartPosition;
        }
    }
}
