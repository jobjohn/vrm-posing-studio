using UnityEngine;
using UnityEngine.UIElements;

namespace PosingStudio
{
    /// <summary>パネルの境目。ドラッグで隣のパネルの幅を変え、幅は次回の起動でも使う。ダブルクリックで初期幅に戻す</summary>
    public sealed class Splitter : VisualElement
    {
        readonly VisualElement target;
        bool targetIsLeft;
        /// <summary>パネルが境目の左にあるか（左右を入れ替えたときに変える）</summary>
        public bool TargetIsLeft { get => targetIsLeft; set => targetIsLeft = value; }
        readonly float min;
        readonly float max;
        readonly string prefsKey;
        bool dragging;
        public bool IsDragging => dragging;
        float startX;
        float startWidth;
        float lastDownTime = -1f;
        Vector2 lastDownPosition;

        /// <param name="target">幅を変えるパネル</param>
        /// <param name="targetIsLeft">パネルが境目の左にあるなら true</param>
        public Splitter(VisualElement target, bool targetIsLeft, float min, float max, string prefsKey)
        {
            this.target = target;
            this.targetIsLeft = targetIsLeft;
            this.min = min;
            this.max = max;
            this.prefsKey = prefsKey;
            AddToClassList("splitter");
            var line = new VisualElement();
            line.AddToClassList("splitter__line");
            line.pickingMode = PickingMode.Ignore;
            Add(line);

            if (PlayerPrefs.HasKey(prefsKey)) target.style.width = Mathf.Clamp(PlayerPrefs.GetFloat(prefsKey), min, max);

            RegisterCallback<PointerDownEvent>(OnDown);
            RegisterCallback<PointerMoveEvent>(OnMove);
            RegisterCallback<PointerUpEvent>(OnUp);
            RegisterCallback<PointerCaptureOutEvent>(_ => EndDrag());
        }

        void OnDown(PointerDownEvent e)
        {
            if (e.button != 0) return;
            // clickCount は別の境目のクリックも数えてしまうので、この境目での 2 回目かを自分で判定する
            var now = Time.unscaledTime;
            var isDouble = now - lastDownTime < 0.4f && Vector2.Distance(lastDownPosition, e.position) < 6f;
            lastDownTime = isDouble ? -1f : now;
            lastDownPosition = e.position;
            if (isDouble)
            {
                // ダブルクリックで既定の幅へ
                target.style.width = StyleKeyword.Null;
                PlayerPrefs.DeleteKey(prefsKey);
                e.StopPropagation();
                return;
            }
            dragging = true;
            startX = e.position.x;
            startWidth = target.resolvedStyle.width;
            this.CapturePointer(e.pointerId);
            AddToClassList("splitter--active");
            e.StopPropagation();
        }

        void OnMove(PointerMoveEvent e)
        {
            if (!dragging) return;
            var dx = e.position.x - startX;
            target.style.width = Mathf.Clamp(startWidth + (targetIsLeft ? dx : -dx), min, max);
            e.StopPropagation();
        }

        void OnUp(PointerUpEvent e)
        {
            if (!dragging) return;
            this.ReleasePointer(e.pointerId);
            EndDrag();
            e.StopPropagation();
        }

        void EndDrag()
        {
            if (!dragging) return;
            dragging = false;
            RemoveFromClassList("splitter--active");
            PlayerPrefs.SetFloat(prefsKey, target.resolvedStyle.width);
            PlayerPrefs.Save();
        }
    }
}
