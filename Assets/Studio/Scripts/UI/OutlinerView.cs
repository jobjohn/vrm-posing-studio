using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace PosingStudio
{
    /// <summary>
    /// ワークスペースにあるオブジェクト（カメラ・ライト・背景・床・モデル）の一覧。
    /// 選ぶとインスペクタが切り替わり、目のボタンで表示・非表示を切り替える。ボーンはインスペクタのポーズで選ぶ
    /// </summary>
    public sealed class OutlinerView : VisualElement
    {
        public enum Kind
        {
            Camera,
            KeyLight,
            FillLight,
            Ambient,
            Background,
            Floor,
            Model,
            /// <summary>追加したライト・ステージの物体</summary>
            Object,
        }

        sealed class Item
        {
            public Kind Kind;
            public string Icon;
            public string Label;
            public string Type;
            public SceneObject Obj;
        }

        readonly StudioApp app;
        readonly StudioUI ui;
        readonly ListView list;
        readonly Label count;
        readonly Label title;
        readonly List<Item> items = new List<Item>();
        bool syncing;

        public OutlinerView(StudioApp app, StudioUI ui)
        {
            this.app = app;
            this.ui = ui;
            AddToClassList("outliner");

            var header = new VisualElement();
            header.AddToClassList("outliner__header");
            title = new Label("ワークスペース");
            title.AddToClassList("outliner__title");
            header.Add(title);
            var spacer = new VisualElement();
            spacer.AddToClassList("spacer");
            header.Add(spacer);
            count = new Label();
            count.AddToClassList("outliner__count");
            header.Add(count);
            // ライト・ステージの物体を追加（Shift+A と同じメニュー）
            var add = new Button { text = Icons.Add, focusable = false, tooltip = "追加 (Shift+A)" };
            add.AddToClassList("outliner__tool");
            Icons.Apply(add);
            add.clicked += () => ui.ShowAddMenu(add);
            header.Add(add);
            AddButton = add;
            Add(header);

            // 列の見出し
            var columns = new VisualElement();
            columns.AddToClassList("outliner__columns");
            var c1 = new Label("名前");
            c1.AddToClassList("outliner__column");
            c1.AddToClassList("grow");
            columns.Add(c1);
            var c2 = new Label("種類");
            c2.AddToClassList("outliner__column");
            c2.AddToClassList("outliner__column--type");
            columns.Add(c2);
            var c3 = new Label("");
            c3.AddToClassList("outliner__column--eye");
            columns.Add(c3);
            Add(columns);

            list = new ListView
            {
                fixedItemHeight = 26,
                selectionType = SelectionType.Single,
                makeItem = MakeRow,
                bindItem = BindRow,
                itemsSource = items,
            };
            list.AddToClassList("outliner__list");
            list.selectedIndicesChanged += OnSelected;
            list.itemsChosen += OnChosen;
            Add(list);

            // 行のない所（下の空いた所・見出し）の右クリックで、その場に追加メニュー。行の右クリックは行のメニュー（行の側で止める）
            RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 1) return;
                ui.ShowAddMenuAt(e.position);
                e.StopPropagation();
            });

            app.ModelChanged += Rebuild;
            app.Objects.ListChanged += Rebuild;
            app.SelectionChanged += SyncSelection;
            Rebuild();
        }

        /// <summary>見出しに開いているワークスペースファイルの名前を出す（null なら「ワークスペース」）</summary>
        public void SetFileName(string path)
        {
            title.text = string.IsNullOrEmpty(path) ? "ワークスペース" : System.IO.Path.GetFileNameWithoutExtension(path);
            title.tooltip = string.IsNullOrEmpty(path) ? null : path;
        }

        public string TitleText => title.text;

        // ================================================================ 一覧

        void Rebuild()
        {
            items.Clear();
            if (app.Model != null) items.Add(new Item { Kind = Kind.Model, Icon = Icons.Person, Label = app.Model.DisplayName, Type = "VRM" });
            items.Add(new Item { Kind = Kind.Camera, Icon = Icons.Camera, Label = "カメラ", Type = "カメラ" });
            items.Add(new Item { Kind = Kind.KeyLight, Icon = Icons.Sun, Label = "メインライト", Type = "ライト" });
            items.Add(new Item { Kind = Kind.FillLight, Icon = Icons.HalfSun, Label = "補助ライト", Type = "ライト" });
            items.Add(new Item { Kind = Kind.Ambient, Icon = Icons.SmallSun, Label = "環境光", Type = "ライト" });
            items.Add(new Item { Kind = Kind.Background, Icon = Icons.Picture, Label = "背景", Type = "背景" });
            items.Add(new Item { Kind = Kind.Floor, Icon = Icons.Grid, Label = "床", Type = "床" });
            foreach (var o in app.Objects.Items)
            {
                items.Add(new Item { Kind = Kind.Object, Obj = o, Icon = o.IsLight ? (o.Data.kind == SceneObjectKind.DirectionalLight ? Icons.Sun : Icons.Bulb) : o.IsEffect ? Icons.Effect : Icons.Layers, Label = o.Name, Type = o.IsLight ? "ライト" : o.IsEffect ? "エフェクト" : o.IsModel ? "モデル" : "ステージ" });
            }
            count.text = $"{items.Count} 個";
            list.Rebuild();
            SyncSelection();
        }

        VisualElement MakeRow()
        {
            var row = new VisualElement();
            row.AddToClassList("outliner__row");
            // カーソルを乗せた物体を、ビューポートでも光らせる
            row.RegisterCallback<PointerEnterEvent>(_ =>
            {
                if (row.userData is Item it && it.Obj != null) app.Markers.HighlightId = it.Obj.Id;
            });
            row.RegisterCallback<PointerLeaveEvent>(_ => app.Markers.HighlightId = 0);
            // 右クリックでその行のメニュー（名前の変更・複製・隠す・削除など）
            row.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 1 || !(row.userData is Item it)) return;
                ShowContextMenu(row, it);
                e.StopPropagation();
            });
            var icon = new Label { name = "icon", pickingMode = PickingMode.Ignore };
            icon.AddToClassList("outliner__icon");
            Icons.Apply(icon);
            row.Add(icon);
            var label = new Label { name = "label", pickingMode = PickingMode.Ignore };
            label.AddToClassList("outliner__label");
            row.Add(label);
            var type = new Label { name = "type", pickingMode = PickingMode.Ignore };
            type.AddToClassList("outliner__type");
            row.Add(type);
            var eye = new Button { name = "eye", focusable = false };
            eye.AddToClassList("outliner__eye");
            eye.tooltip = "表示・非表示 (H)";
            Icons.Apply(eye);
            // 目のボタンを押しても行は選ばない
            eye.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
            eye.clicked += () =>
            {
                if (eye.userData is Item n) ToggleVisible(n);
            };
            row.Add(eye);
            return row;
        }

        void BindRow(VisualElement row, int index)
        {
            var item = items[index];
            row.userData = item;
            row.Q<Label>("icon").text = item.Icon;
            row.Q<Label>("label").text = item.Label;
            // 長い名前は「…」で切れるので、カーソルを乗せると全部出す
            row.tooltip = item.Label;
            row.Q<Label>("type").text = item.Type;
            var eye = row.Q<Button>("eye");
            eye.userData = item;
            var visible = IsVisible(item);
            eye.style.visibility = visible.HasValue ? Visibility.Visible : Visibility.Hidden;
            eye.text = visible == true ? Icons.Eye : Icons.EyeOff;
            row.EnableInClassList("outliner__row--hidden", visible == false);
        }

        /// <summary>表示・非表示を切り替えられないものは null</summary>
        bool? IsVisible(Item n)
        {
            var st = app.Stage;
            switch (n.Kind)
            {
                case Kind.KeyLight: return st.KeyEnabled;
                case Kind.FillLight: return st.FillEnabled;
                case Kind.Background: return st.BackgroundVisible;
                case Kind.Floor: return st.FloorVisible;
                case Kind.Model: return app.Model != null && app.Model.Visible;
                case Kind.Object: return n.Obj.Data.visible;
                default: return null;
            }
        }

        void ToggleVisible(Item n)
        {
            var st = app.Stage;
            switch (n.Kind)
            {
                case Kind.KeyLight: st.KeyEnabled = !st.KeyEnabled; break;
                case Kind.FillLight: st.FillEnabled = !st.FillEnabled; break;
                case Kind.Background: st.BackgroundVisible = !st.BackgroundVisible; break;
                case Kind.Floor: st.FloorVisible = !st.FloorVisible; break;
                case Kind.Model:
                    if (app.Model != null) app.Model.Visible = !app.Model.Visible;
                    break;
                case Kind.Object:
                    app.SetObjectVisible(n.Obj, !n.Obj.Data.visible);
                    break;
            }
            st.Apply();
            list.RefreshItems();
        }

        public void RefreshItems() => list.RefreshItems();

        void ShowContextMenu(VisualElement row, Item it)
        {
            var index = items.IndexOf(it);
            if (index >= 0 && list.selectedIndex != index) list.SetSelection(index);
            var entries = new List<MenuEntry>();
            switch (it.Kind)
            {
                case Kind.Object:
                    var o = it.Obj;
                    entries.Add(new MenuEntry("名前の変更", "F2", ui.RenameSelectedObject));
                    entries.Add(new MenuEntry("複製", "Shift+D", app.DuplicateSelected));
                    entries.Add(new MenuEntry(o.Data.visible ? "隠す" : "表示する", "H", () => app.SetObjectVisible(o, !o.Data.visible)));
                    entries.Add(new MenuEntry("寄る", "F", app.FocusSelection));
                    if (o.IsShape) entries.Add(new MenuEntry("床に置く", null, () => app.DropToFloor(o)));
                    if (o.IsLight && o.Data.kind != SceneObjectKind.PointLight) entries.Add(new MenuEntry("モデルに向ける", null, () => app.AimAtModel(o)));
                    entries.Add(MenuEntry.Separator);
                    entries.Add(new MenuEntry("削除", "X", () => app.DeleteObject(o)));
                    break;
                case Kind.Model:
                    entries.Add(new MenuEntry("全身を映す", null, () => app.FrameCamera("全身")));
                    entries.Add(new MenuEntry(app.Model != null && app.Model.Visible ? "隠す" : "表示する", "H", () => ToggleVisible(it)));
                    entries.Add(new MenuEntry("位置と向きを戻す", "Alt+G / Alt+R", () => { app.ClearLocation(); app.ClearRotation(); }));
                    break;
                default:
                    var visible = IsVisible(it);
                    if (visible.HasValue) entries.Add(new MenuEntry(visible.Value ? "隠す" : "表示する", null, () => ToggleVisible(it)));
                    entries.Add(new MenuEntry("設定を開く", null, () => Open(it)));
                    break;
            }
            entries.Add(MenuEntry.Separator);
            entries.Add(new MenuEntry("ライト・ステージ・エフェクトを追加…", "Shift+A", () => ui.ShowAddMenu(AddButton)));
            ui.MenuBar.ShowAt(row, entries);
        }

        /// <summary>自動テスト用: 行の右クリックメニューを開く</summary>
        public void OpenContextMenuForTest(SceneObject o)
        {
            var it = items.Find(x => x.Obj == o);
            var row = list.Q<VisualElement>(className: "outliner__row");
            if (it != null && row != null) ShowContextMenu(row, it);
        }

        // ================================================================ 選択

        void OnSelected(IEnumerable<int> indices)
        {
            if (syncing) return;
            foreach (var i in indices)
            {
                Open(items[i]);
                return;
            }
        }

        /// <summary>オブジェクトに合ったインスペクタのページを開く。モデルはボーンの選択を残す</summary>
        void Open(Item item)
        {
            switch (item.Kind)
            {
                case Kind.Object:
                    app.SelectObject(item.Obj);
                    break;
                case Kind.Model:
                    app.SelectModel();
                    if (ui.CurrentTab != StudioUI.TabPose && ui.CurrentTab != StudioUI.TabParts && ui.CurrentTab != StudioUI.TabHand && ui.CurrentTab != StudioUI.TabExpression) ui.SelectTab(StudioUI.TabModel);
                    else ui.SelectTab(ui.CurrentTab);
                    break;
                case Kind.Camera:
                    app.Select(null);
                    ui.SelectTab(StudioUI.TabCapture);
                    break;
                case Kind.KeyLight:
                case Kind.FillLight:
                case Kind.Ambient:
                    app.Select(null);
                    ui.SelectTab(StudioUI.TabLight);
                    break;
                case Kind.Background:
                case Kind.Floor:
                    app.Select(null);
                    ui.SelectTab(StudioUI.TabBackground);
                    break;
            }
        }

        void OnChosen(IEnumerable<object> chosen)
        {
            foreach (var o in chosen)
            {
                if (o is Item n && n.Kind == Kind.Model) app.FrameCamera("全身");
                // 物体の行のダブルクリックは、Blender と同じく名前の変更
                else if (o is Item m && m.Kind == Kind.Object) ui.RenameSelectedObject();
                return;
            }
        }

        /// <summary>ボーンを選んでいる間は、そのモデルの行を選んだ状態にする</summary>
        void SyncSelection()
        {
            syncing = true;
            try
            {
                var obj = app.SelectedObject;
                if (obj != null)
                {
                    var i = items.FindIndex(x => x.Obj == obj);
                    if (i >= 0) list.SetSelectionWithoutNotify(new[] { i });
                }
                else if ((app.Selected.HasValue || app.ModelSelected) && app.Model != null) list.SetSelectionWithoutNotify(new[] { 0 });
                else if (list.selectedIndex >= 0 && (items[list.selectedIndex].Kind == Kind.Model || items[list.selectedIndex].Kind == Kind.Object)) list.SetSelectionWithoutNotify(Array.Empty<int>());
                list.RefreshItems();
            }
            finally
            {
                syncing = false;
            }
        }

        /// <summary>自動テスト用: 行を選んだのと同じ操作をする</summary>
        public void SelectForTest(Kind kind)
        {
            var i = items.FindIndex(x => x.Kind == kind);
            if (i >= 0) list.SetSelection(i);
        }

        /// <summary>自動テスト用: 一覧で選ばれているオブジェクト</summary>
        public Kind? SelectedKind => list.selectedIndex >= 0 ? items[list.selectedIndex].Kind : (Kind?)null;

        public int ItemCount => items.Count;
        /// <summary>自動テスト用: 物体の行（見えていなければ null）</summary>
        public VisualElement RowFor(SceneObject o) =>
            list.Query<VisualElement>(className: "outliner__row").ToList().Find(r => r.userData is Item it && it.Obj == o);
        public bool HasItemLabel(string label) => items.Exists(i => i.Label == label);

        public Button AddButton { get; private set; }
    }
}
