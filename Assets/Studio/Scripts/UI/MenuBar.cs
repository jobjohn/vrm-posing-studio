using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace PosingStudio
{
    /// <summary>
    /// メニューやカメラの一覧など、ボタンの下に出す小さな窓。画面全体を覆う透明な層の上に出し、
    /// 窓の外をクリックすると閉じる（その下のビューポートは反応しない）
    /// </summary>
    public sealed class PopupLayer : VisualElement
    {
        readonly VisualElement box;

        /// <summary>窓の外を押したとき。true を返すと閉じずにその処理に任せる（別のメニューを開くなど）</summary>
        public Func<Vector2, bool> PointerDownOutside;
        /// <summary>窓の外でマウスが動いたとき（開いたままメニューを渡り歩く）</summary>
        public Action<Vector2> PointerMoveOutside;
        public event Action Closed;

        public bool IsOpen => style.display == DisplayStyle.Flex;
        public VisualElement Content { get; private set; }

        public PopupLayer()
        {
            AddToClassList("popup-layer");
            box = new VisualElement();
            box.AddToClassList("popup");
            Add(box);
            // 画面の下や右にはみ出す窓（下の方で右クリックしたメニューなど）は、画面の中に押し戻す
            box.RegisterCallback<GeometryChangedEvent>(_ => KeepInside());
            style.display = DisplayStyle.None;
            RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.target != this) return;
                e.StopPropagation();
                if (PointerDownOutside != null && PointerDownOutside(e.position)) return;
                Hide();
            });
            RegisterCallback<PointerMoveEvent>(e =>
            {
                if (e.target == this) PointerMoveOutside?.Invoke(e.position);
            });
        }

        /// <param name="alignRight">窓の右端を anchor の右端にそろえる</param>
        public void Show(VisualElement anchor, VisualElement content, bool alignRight)
        {
            var wasOpen = style.display == DisplayStyle.Flex;
            box.Clear();
            box.Add(content);
            Content = content;
            var a = anchor.worldBound;
            var origin = parent != null ? parent.worldBound.position : Vector2.zero;
            box.style.top = a.yMax - origin.y + 2;
            if (alignRight)
            {
                box.style.left = StyleKeyword.Auto;
                box.style.right = parent.worldBound.width - (a.xMax - origin.x);
            }
            else
            {
                box.style.right = StyleKeyword.Auto;
                box.style.left = a.xMin - origin.x;
            }
            style.display = DisplayStyle.Flex;
            if (!wasOpen) BringToFront();
        }

        /// <summary>画面の位置 world（クリックした所）に窓を出す。右クリックのメニュー用</summary>
        public void ShowAtPoint(Vector2 world, VisualElement content)
        {
            var wasOpen = style.display == DisplayStyle.Flex;
            box.Clear();
            box.Add(content);
            Content = content;
            var origin = parent != null ? parent.worldBound.position : Vector2.zero;
            box.style.top = world.y - origin.y;
            box.style.right = StyleKeyword.Auto;
            box.style.left = world.x - origin.x;
            style.display = DisplayStyle.Flex;
            if (!wasOpen) BringToFront();
        }

        void KeepInside()
        {
            var b = box.layout;
            var w = layout.width;
            var h = layout.height;
            if (float.IsNaN(b.height) || float.IsNaN(h) || h <= 0f) return;
            if (b.yMax > h + 0.5f) box.style.top = Mathf.Max(0f, h - b.height - 4f);
            if (box.style.left.keyword != StyleKeyword.Auto && b.xMax > w + 0.5f) box.style.left = Mathf.Max(0f, w - b.width - 4f);
        }

        public void Hide()
        {
            if (style.display == DisplayStyle.None) return;
            style.display = DisplayStyle.None;
            box.Clear();
            Content = null;
            Closed?.Invoke();
        }
    }

    public sealed class MenuEntry
    {
        public string Label;
        public string Shortcut;
        public Action Action;
        public Func<bool> Checked;
        public Func<bool> Enabled;
        public bool IsSeparator;

        public static readonly MenuEntry Separator = new MenuEntry { IsSeparator = true };

        public MenuEntry(string label = null, string shortcut = null, Action action = null, Func<bool> enabled = null, Func<bool> isChecked = null)
        {
            Label = label;
            Shortcut = shortcut;
            Action = action;
            Enabled = enabled;
            Checked = isChecked;
        }
    }

    /// <summary>ファイル・編集・表示…のメニューバー。中身は開くたびに作り直すので、チェックや有効・無効は常に今の状態</summary>
    public sealed class MenuBar : VisualElement
    {
        readonly PopupLayer layer;
        readonly List<(Button title, Func<IEnumerable<MenuEntry>> items)> menus = new List<(Button, Func<IEnumerable<MenuEntry>>)>();
        int open = -1;

        public MenuBar(PopupLayer layer)
        {
            this.layer = layer;
            AddToClassList("menubar");
            layer.PointerDownOutside = p =>
            {
                var i = TitleAt(p);
                if (i < 0) return false;
                if (i == open) layer.Hide();
                else Open(i);
                return true;
            };
            layer.PointerMoveOutside = p =>
            {
                if (open < 0) return;
                var i = TitleAt(p);
                if (i >= 0 && i != open) Open(i);
            };
            layer.Closed += () =>
            {
                if (open >= 0) menus[open].title.RemoveFromClassList("menubar__title--open");
                open = -1;
            };
        }

        public bool IsOpen => open >= 0;

        public void AddMenu(string title, Func<IEnumerable<MenuEntry>> items)
        {
            var index = menus.Count;
            var b = new Button(() =>
            {
                if (open == index) layer.Hide();
                else Open(index);
            }) { text = title };
            b.AddToClassList("menubar__title");
            b.focusable = false;
            Add(b);
            menus.Add((b, items));
        }

        int TitleAt(Vector2 p)
        {
            for (var i = 0; i < menus.Count; i++)
            {
                if (menus[i].title.worldBound.Contains(p)) return i;
            }
            return -1;
        }

        public void Open(int index)
        {
            if (open >= 0) menus[open].title.RemoveFromClassList("menubar__title--open");
            var list = BuildList(menus[index].items());
            open = index;
            menus[index].title.AddToClassList("menubar__title--open");
            layer.Show(menus[index].title, list, false);
        }

        /// <summary>メニューバー以外のボタン（ワークスペースの + など）の下にメニューを出す</summary>
        public void ShowAt(VisualElement anchor, IEnumerable<MenuEntry> entries, bool alignRight = false)
        {
            if (open >= 0) menus[open].title.RemoveFromClassList("menubar__title--open");
            open = -1;
            layer.Show(anchor, BuildList(entries), alignRight);
        }

        /// <summary>クリックした位置にメニューを出す（右クリックのメニュー）</summary>
        public void ShowAtPoint(Vector2 world, IEnumerable<MenuEntry> entries)
        {
            if (open >= 0) menus[open].title.RemoveFromClassList("menubar__title--open");
            open = -1;
            layer.ShowAtPoint(world, BuildList(entries));
        }

        VisualElement BuildList(IEnumerable<MenuEntry> entries)
        {
            var list = new VisualElement();
            list.AddToClassList("menu");
            foreach (var item in entries)
            {
                if (item.IsSeparator)
                {
                    var sep = new VisualElement();
                    sep.AddToClassList("menu__sep");
                    list.Add(sep);
                    continue;
                }
                var it = item;
                Action run = () =>
                {
                    layer.Hide();
                    it.Action?.Invoke();
                };
                var row = new Button(run) { userData = run };
                row.AddToClassList("menu__item");
                row.focusable = false;
                var check = Icons.Create(it.Checked != null && it.Checked() ? Icons.Check : "", "menu__check");
                row.Add(check);
                var label = new Label(it.Label);
                label.AddToClassList("menu__label");
                label.pickingMode = PickingMode.Ignore;
                row.Add(label);
                var shortcut = new Label(it.Shortcut ?? "");
                shortcut.AddToClassList("menu__shortcut");
                shortcut.pickingMode = PickingMode.Ignore;
                row.Add(shortcut);
                if (it.Enabled != null && !it.Enabled()) row.SetEnabled(false);
                list.Add(row);
            }
            return list;
        }

        /// <summary>自動テスト用: 名前でメニューを開く</summary>
        public bool OpenByTitle(string title)
        {
            for (var i = 0; i < menus.Count; i++)
            {
                if (menus[i].title.text != title) continue;
                Open(i);
                return true;
            }
            return false;
        }

        /// <summary>自動テスト用: 開いているメニューの項目を名前で押す</summary>
        public bool Invoke(string label)
        {
            if (layer.Content == null) return false;
            foreach (var b in layer.Content.Query<Button>(className: "menu__item").ToList())
            {
                if (b.Q<Label>(className: "menu__label")?.text != label || !b.enabledSelf) continue;
                ((Action)b.userData)();
                return true;
            }
            return false;
        }
    }
}
