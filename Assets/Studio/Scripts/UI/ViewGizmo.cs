using UnityEngine;
using UnityEngine.UIElements;

namespace PosingStudio
{
    /// <summary>
    /// ビューポート右上の向きのギズモ。カメラから見たワールドの X/Y/Z 軸を描き、
    /// 軸の丸をクリックするとその方向から見る視点に切り替え、ドラッグで視点を回す
    /// </summary>
    public sealed class ViewGizmo : VisualElement
    {
        // Blender と同じ軸（Z が上、Y が奥）。後ろの 3 つは反対側
        static readonly Vector3[] Dirs = { BlenderAxes.Dirs[0], BlenderAxes.Dirs[1], BlenderAxes.Dirs[2], -BlenderAxes.Dirs[0], -BlenderAxes.Dirs[1], -BlenderAxes.Dirs[2] };
        static readonly Color[] Colors =
        {
            new Color(1f, 0.33f, 0.36f),
            new Color(0.48f, 0.9f, 0.36f),
            new Color(0.32f, 0.58f, 1f),
        };
        const float Dot = 9f;

        readonly StudioApp app;
        readonly Label[] labels = new Label[3];
        readonly Vector2[] points = new Vector2[6];
        readonly float[] depths = new float[6];
        readonly int[] order = { 0, 1, 2, 3, 4, 5 };
        int hovered = -1;
        int pressed = -1;
        bool dragging;
        bool hoverArea;
        Vector2 pressPosition;
        Vector2 lastPosition;

        public ViewGizmo(StudioApp app)
        {
            this.app = app;
            AddToClassList("view-gizmo");
            for (var i = 0; i < 3; i++)
            {
                labels[i] = new Label("XYZ"[i].ToString());
                labels[i].AddToClassList("view-gizmo__label");
                labels[i].pickingMode = PickingMode.Ignore;
                Add(labels[i]);
            }
            generateVisualContent += Draw;
            RegisterCallback<PointerDownEvent>(OnDown);
            RegisterCallback<PointerMoveEvent>(OnMove);
            RegisterCallback<PointerUpEvent>(OnUp);
            RegisterCallback<PointerEnterEvent>(_ => hoverArea = true);
            RegisterCallback<PointerLeaveEvent>(_ =>
            {
                hoverArea = false;
                hovered = -1;
            });
        }

        /// <summary>カメラの向きに合わせて描き直す（毎フレーム）</summary>
        public void Refresh()
        {
            var cam = app.Camera.transform;
            var rect = contentRect;
            if (float.IsNaN(rect.width) || rect.width < 1) return;
            var center = rect.center;
            var radius = rect.width * 0.5f - Dot - 2f;
            for (var i = 0; i < 6; i++)
            {
                var v = cam.InverseTransformDirection(Dirs[i]);
                points[i] = center + new Vector2(v.x, -v.y) * radius;
                depths[i] = v.z;
            }
            // 奥のものから描く
            System.Array.Sort(order, (a, b) => depths[b].CompareTo(depths[a]));
            for (var i = 0; i < 3; i++)
            {
                labels[i].style.left = points[i].x - Dot;
                labels[i].style.top = points[i].y - Dot;
            }
            MarkDirtyRepaint();
        }

        void Draw(MeshGenerationContext mgc)
        {
            var p = mgc.painter2D;
            var center = contentRect.center;
            if (hoverArea || dragging)
            {
                p.fillColor = new Color(1f, 1f, 1f, 0.08f);
                p.BeginPath();
                p.Arc(center, contentRect.width * 0.5f, 0f, 360f);
                p.Fill();
            }
            foreach (var i in order)
            {
                var axis = i % 3;
                var positive = i < 3;
                var color = Colors[axis];
                if (positive)
                {
                    p.strokeColor = color;
                    p.lineWidth = 2f;
                    p.BeginPath();
                    p.MoveTo(center);
                    p.LineTo(points[i]);
                    p.Stroke();
                }
                p.fillColor = positive ? color : new Color(color.r * 0.45f, color.g * 0.45f, color.b * 0.45f, 0.9f);
                p.BeginPath();
                p.Arc(points[i], positive ? Dot : Dot * 0.75f, 0f, 360f);
                p.Fill();
                if (!positive)
                {
                    p.strokeColor = color;
                    p.lineWidth = 1.5f;
                    p.Stroke();
                }
                if (i == hovered)
                {
                    p.strokeColor = Color.white;
                    p.lineWidth = 2f;
                    p.BeginPath();
                    p.Arc(points[i], Dot + 2f, 0f, 360f);
                    p.Stroke();
                }
            }
        }

        /// <summary>手前にある軸ほど優先して、位置 p（要素内の座標）にある軸の丸</summary>
        int AxisAt(Vector2 local)
        {
            for (var k = order.Length - 1; k >= 0; k--)
            {
                var i = order[k];
                if (Vector2.Distance(points[i], local) <= Dot + 2f) return i;
            }
            return -1;
        }

        void OnDown(PointerDownEvent e)
        {
            if (e.button != 0) return;
            pressed = AxisAt(e.localPosition);
            pressPosition = lastPosition = e.position;
            dragging = false;
            this.CapturePointer(e.pointerId);
            e.StopPropagation();
        }

        void OnMove(PointerMoveEvent e)
        {
            if (!this.HasPointerCapture(e.pointerId))
            {
                var h = AxisAt(e.localPosition);
                if (h != hovered)
                {
                    hovered = h;
                    MarkDirtyRepaint();
                }
                return;
            }
            if (!dragging && Vector2.Distance(e.position, pressPosition) > 3f) dragging = true;
            if (dragging)
            {
                var d = (Vector2)e.position - lastPosition;
                app.CameraRig.Orbit(d.x * 0.5f, -d.y * 0.5f);
            }
            lastPosition = e.position;
            e.StopPropagation();
        }

        void OnUp(PointerUpEvent e)
        {
            if (!this.HasPointerCapture(e.pointerId)) return;
            this.ReleasePointer(e.pointerId);
            if (!dragging && pressed >= 0) app.ViewFromAxis(Dirs[pressed]);
            pressed = -1;
            dragging = false;
            e.StopPropagation();
        }

        /// <summary>自動テスト用: 軸の丸の位置（パネル座標）</summary>
        public Vector2 AxisWorldPosition(int i) => this.LocalToWorld(points[i]);
        public bool IsDragging => dragging;
    }
}
