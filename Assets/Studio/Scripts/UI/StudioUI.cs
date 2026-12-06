using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;
using UniVRM10;

namespace PosingStudio
{
    /// <summary>画面の UI。UI Toolkit の要素をすべてコードで組み立てる</summary>
    public sealed class StudioUI : MonoBehaviour
    {
        static readonly string[] TabNames = { "モデル", "ポーズ", "部位選択", "手", "表情", "ライト", "背景", "撮影", "ライブラリ" };
        static readonly string[] TabIcons = { Icons.Person, Icons.Walk, Icons.Parts, Icons.Hand, Icons.Smile, Icons.Bulb, Icons.Picture, Icons.Camera, Icons.Library };
        public const int TabModel = 0, TabPose = 1, TabParts = 2, TabHand = 3, TabExpression = 4, TabLight = 5, TabBackground = 6, TabCapture = 7, TabLibrary = 8;
        /// <summary>追加した物体の設定（タブには出さず、物体を選んだときに開く）</summary>
        public const int TabObject = 9;
        public int TabCount => TabNames.Length;

        /// <summary>カメラのボタン（表示名, FrameCamera の名前）。先頭 6 つは数字キー 1〜6 と同じ順</summary>
        static readonly (string label, string preset)[] CameraPresets =
        {
            ("1 正面", "正面"), ("2 右側面", "右"), ("3 左側面", "左"), ("4 背面", "背面"), ("5 顔", "顔"), ("6 全身", "全身"),
            ("上半身", "上半身"), ("俯瞰", "俯瞰"), ("あおり", "あおり"),
        };

        StudioApp app;
        UIDocument document;
        VisualElement root;
        VisualElement viewport;
        VisualElement body;
        VisualElement guide;
        Label guideLabel;
        readonly VisualElement[] guideShades = new VisualElement[4];
        VisualElement thirds;
        /// <summary>撮影範囲の枠に三分割線を出す</summary>
        /// （PlayerPrefs はフィールド初期化子では呼べない＝エディタで例外になり後ろのフィールドが null のままになるので、Initialize で読む）
        public bool ShowThirds { get; private set; }

        public void ToggleThirds()
        {
            ShowThirds = !ShowThirds;
            PlayerPrefs.SetInt("ui.thirds", ShowThirds ? 1 : 0);
            PlayerPrefs.Save();
            RefreshStage();
        }
        Label statusText;
        Label selectionLabel;
        VisualElement emptyHint;
        VisualElement loading;
        Label loadingLabel;
        VisualElement modal;
        Label modalTitle;
        Label modalText;
        VisualElement modalButtons;
        VisualElement flash;
        Label panelHeader;
        ScrollView panelScroll;
        Button undoButton;
        Button redoButton;
        Button modelOpenButton;
        int modalFrame = -1;
        bool hadModel;

        /// <summary>モデルがないときの案内と、そのとき押せなくする要素</summary>
        readonly List<(VisualElement notice, List<VisualElement> targets)> modelGates = new List<(VisualElement, List<VisualElement>)>();

        readonly List<Button> tabButtons = new List<Button>();
        readonly List<VisualElement> pages = new List<VisualElement>();
        int currentTab = -1;

        /// <summary>姿勢・表情が変わったときに UI の値を読み直す処理</summary>
        readonly List<Action> poseRefreshers = new List<Action>();
        /// <summary>表情スライダー用（モデルを読み直すたびに作り直す）</summary>
        readonly List<Action> expressionRefreshers = new List<Action>();
        /// <summary>ライト・背景・撮影設定の UI を読み直す処理</summary>
        readonly List<Action> stageRefreshers = new List<Action>();

        public OutlinerView Outliner { get; private set; }
        public Splitter OutlinerSplitter { get; private set; }
        public Splitter PanelSplitter { get; private set; }
        public VisualElement ParameterPanel { get; private set; }

        /// <summary>UI の座標（左上原点）をスクリーン座標（左下原点）へ</summary>
        public Vector2 PanelToScreen(Vector2 p)
        {
            var scale = Screen.width / root.worldBound.width;
            return new Vector2(p.x * scale, Screen.height - p.y * scale);
        }
        public VisualElement Root => root;
        public PanelSettings PanelSettings => document.panelSettings;
        public Button UndoButton => undoButton;
        public bool LastSessionButtonShown => lastSessionButton.style.display == DisplayStyle.Flex;
        Label titleLabel;
        string shownTitle;
        public string TitleText => titleLabel.text;
        public int CurrentTab => currentTab;
        public string OpenButtonText => modelOpenButton.text;
        public string StatusText => statusText.text;

        // ビューポートのツール
        Button modeRotate;
        Button modeMove;
        Button bonesButton;
        Button fingersButton;
        Button pinButton;
        Button pinHandsButton;
        Button snapButton;
        Button perspectiveButton;
        VisualElement perspectivePanel;
        Slider perspectiveSlider;
        DropdownField perspectiveTarget;
        Button lastSessionButton;
        VisualElement recentBox;
        Button guideButton;
        Button cameraButton;
        VisualElement cameraPopup;
        PopupLayer popupLayer;
        public bool ShowGuide = true;
        public MenuBar MenuBar { get; private set; }
        public ViewGizmo ViewGizmo { get; private set; }
        public bool PanelVisible { get; private set; } = true;
        public bool OutlinerVisible { get; private set; } = true;
        VisualElement rail;

        // モデル
        Label modelName;
        Label modelAuthor;
        Label modelFile;

        // ポーズ
        VisualElement boneSection;
        Label boneTitle;
        Label boneHint;
        Slider boneX, boneY, boneZ;
        Button boneMoveHint;
        readonly Dictionary<HumanBodyBones, Button> boneButtons = new Dictionary<HumanBodyBones, Button>();
        Foldout fingerFold;

        // 手
        HandTarget handTarget = HandTarget.Both;
        readonly List<Button> handTargetButtons = new List<Button>();
        readonly Slider[] curlSliders = new Slider[5];
        Slider spreadSlider;

        // 表情
        VisualElement expressionList;

        // 保存
        VisualElement libraryList;
        VisualElement librarySave;
        TextField poseNameField;
        Toggle includeExpressions;
        readonly List<Texture2D> thumbnails = new List<Texture2D>();

        public bool IsTyping
        {
            get
            {
                var focused = root?.focusController?.focusedElement as VisualElement;
                for (var e = focused; e != null; e = e.parent)
                {
                    if (e is TextField || e is IntegerField || e is FloatField) return true;
                }
                return false;
            }
        }

        public void Initialize(StudioApp studio)
        {
            app = studio;
            ShowThirds = PlayerPrefs.GetInt("ui.thirds", 0) == 1;

            var panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            panelSettings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("StudioTheme");
            panelSettings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panelSettings.referenceResolution = ReferenceFor(PlayerPrefs.GetFloat("ui.scale", 1f));
            panelSettings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            panelSettings.match = 0.5f;
            panelSettings.clearColor = false;

            gameObject.SetActive(false);
            document = gameObject.AddComponent<UIDocument>();
            document.panelSettings = panelSettings;
            gameObject.SetActive(true);

            root = document.rootVisualElement;
            root.styleSheets.Add(Resources.Load<StyleSheet>("StudioUI"));
            root.pickingMode = PickingMode.Ignore;
            ApplyJapaneseFont(root);

            Build();

            app.ModelChanged += OnModelChanged;
            app.SelectionChanged += OnSelectionChanged;
            app.PoseChanged += RefreshPose;
            app.Status += s => statusText.text = s;

            // モデルがないうちは、開くボタンのあるモデルのページから
            SelectTab(app.Model != null ? TabParts : TabModel);
            OnModelChanged();
        }

        // ================================================================ 文字・UI の大きさ（Ctrl++ / Ctrl+- / Ctrl+0）

        public static readonly float[] UiScales = { 0.9f, 1f, 1.15f, 1.3f };

        /// <summary>今の UI の大きさ（1 が標準）</summary>
        public float UiScale => PlayerPrefs.GetFloat("ui.scale", 1f);

        // 基準の解像度を小さくするほど、UI が大きく描かれる
        static Vector2Int ReferenceFor(float scale) =>
            new Vector2Int(Mathf.RoundToInt(1600 / Mathf.Max(0.5f, scale)), Mathf.RoundToInt(900 / Mathf.Max(0.5f, scale)));

        public void SetUiScale(float scale)
        {
            var nearest = UiScales[0];
            foreach (var s in UiScales)
            {
                if (Mathf.Abs(s - scale) < Mathf.Abs(nearest - scale)) nearest = s;
            }
            PlayerPrefs.SetFloat("ui.scale", nearest);
            PlayerPrefs.Save();
            document.panelSettings.referenceResolution = ReferenceFor(nearest);
            app.SetStatus($"UI の大きさ: {Mathf.RoundToInt(nearest * 100)}%");
        }

        /// <summary>1 段階大きく（+1）・小さく（-1）</summary>
        public void StepUiScale(int step)
        {
            var i = System.Array.IndexOf(UiScales, UiScale);
            if (i < 0) i = 1;
            SetUiScale(UiScales[Mathf.Clamp(i + step, 0, UiScales.Length - 1)]);
        }

        static void ApplyJapaneseFont(VisualElement element)
        {
            // Yu Gothic UI は線が細く、小さい文字で横線が消える（「上」が「ト」に見える）ので、線の太い Meiryo UI を先に使う
            foreach (var family in new[] { "Meiryo UI", "Yu Gothic UI", "Meiryo", "MS UI Gothic" })
            {
                try
                {
                    var font = FontAsset.CreateFontAsset(family, "Regular");
                    if (font == null) continue;
                    element.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromSDFFont(font));
                    return;
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[PosingStudio] Font {family}: {e.Message}");
                }
            }
        }

        // ================================================================ 骨組み

        void Build()
        {
            var app_ = Add(root, "app");
            app_.pickingMode = PickingMode.Ignore;

            // メニューやカメラの一覧を出す層（ダイアログよりは下）
            popupLayer = new PopupLayer();

            // 上部バー: メニュー・元に戻す／やり直し・開く・撮影
            var top = Add(app_, "topbar");
            var title = new Label("VRM Posing Studio");
            titleLabel = title;
            // タイトルは画面には出さない（ウィンドウのタイトルバーに出る）。文字列の保持用にだけ持つ
            title.AddToClassList("topbar__title");
            MenuBar = new MenuBar(popupLayer);
            top.Add(MenuBar);
            BuildMenus();
            Add(top, "spacer");
            undoButton = IconButton(top, Icons.Undo, null, app.Undo, "btn--icon");
            redoButton = IconButton(top, Icons.Redo, null, app.Redo, "btn--icon");
            undoButton.tooltip = "元に戻す (Ctrl+Z)";
            redoButton.tooltip = "やり直し (Ctrl+Y)";
            Add(top, "topbar__sep");
            IconButton(top, Icons.Camera, "撮影 (P)", () => app.TakeCapture(), "btn--accent", "btn--small");
            var folder = IconButton(top, Icons.Folder, null, app.OpenCaptureFolder, "btn--icon");
            folder.tooltip = "撮影した画像のフォルダを開く";

            // 本体: 既定は [インスペクタ | タブ | ビューポート | ワークスペース]（表示メニューで左右を入れ替え）。パネルの幅は境目のドラッグで変えられる
            body = Add(app_, "body");
            body.pickingMode = PickingMode.Ignore;

            Outliner = new OutlinerView(app, this);
            OutlinerSplitter = new Splitter(Outliner, true, 160, 520, "ui.outlinerWidth");

            viewport = Add(body, "viewport");
            viewport.pickingMode = PickingMode.Ignore;

            var panel = new VisualElement();
            panel.AddToClassList("panel");
            ParameterPanel = panel;
            PanelSplitter = new Splitter(panel, false, 280, 640, "ui.panelWidth");

            // タブはインスペクタの外側（画面の端）に縦に並べる
            rail = Add(body, "rail");
            ArrangeBody();
            for (var i = 0; i < TabNames.Length; i++)
            {
                var index = i;
                // 開いているタブをもう一度押すと、インスペクタをたたむ
                var tab = new Button(() =>
                {
                    if (index == currentTab && PanelVisible) SetPanelVisible(false);
                    else SelectTab(index);
                });
                tab.AddToClassList("rail__tab");
                tab.focusable = false;
                var icon = Icons.Create(TabIcons[i], "rail__icon");
                var label = new Label(TabNames[i]);
                label.pickingMode = PickingMode.Ignore;
                if (TabNames[i].Length >= 5) label.AddToClassList("rail__label--long");
                tab.Add(icon);
                tab.Add(label);
                rail.Add(tab);
                tabButtons.Add(tab);
            }

            // パネル
            panelHeader = new Label();
            panelHeader.AddToClassList("panel__header");
            panel.Add(panelHeader);
            panelScroll = new ScrollView(ScrollViewMode.Vertical);
            panelScroll.AddToClassList("panel__scroll");
            panelScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            panel.Add(panelScroll);

            pages.Add(BuildModelPage());
            pages.Add(BuildPosePage());
            pages.Add(BuildPartsPage());
            pages.Add(BuildHandPage());
            pages.Add(BuildExpressionPage());
            pages.Add(BuildLightPage());
            pages.Add(BuildBackgroundPage());
            pages.Add(BuildCapturePage());
            pages.Add(BuildLibraryPage());
            pages.Add(BuildObjectPage());
            foreach (var p in pages)
            {
                p.AddToClassList("panel__page");
                p.style.display = DisplayStyle.None;
                panelScroll.Add(p);
            }
            GateByModel(pages[TabPose]);
            GateByModel(pages[TabParts]);
            GateByModel(pages[TabHand]);
            GateByModel(pages[TabExpression]);
            GateByModel(pages[TabLibrary], librarySave);

            // ビューポート
            BuildViewport();

            // ステータスバー
            var status = Add(app_, "status");
            statusText = new Label("");
            statusText.AddToClassList("status__text");
            status.Add(statusText);
            Add(status, "spacer");
            var hint = new Label("G/R/S: 移動・回転・拡大　中ドラッグ: 平行移動　右ドラッグ: 視点　Tab: IK/FK　Shift+A: 追加");
            hint.AddToClassList("status__hint");
            status.Add(hint);

            root.Add(popupLayer);

            // ダイアログ
            modal = Add(root, "overlay");
            var box = Add(modal, "overlay__box");
            modalTitle = new Label();
            modalTitle.AddToClassList("overlay__title");
            box.Add(modalTitle);
            modalText = new Label();
            modalText.AddToClassList("overlay__text");
            box.Add(modalText);
            modalButtons = Add(box, "row");
            modal.style.display = DisplayStyle.None;
        }

        // ================================================================ ツールチップ

        // UI Toolkit は実行時に tooltip を出さないので、カーソルを 0.6 秒止めたら近くに出す
        Label tooltipLabel;
        VisualElement tooltipOwner;
        float tooltipSince;

        void UpdateTooltip()
        {
            if (tooltipLabel == null)
            {
                tooltipLabel = new Label { pickingMode = PickingMode.Ignore };
                tooltipLabel.AddToClassList("tooltip");
                tooltipLabel.style.display = DisplayStyle.None;
                root.Add(tooltipLabel);
            }
            var mouse = Mouse.current;
            var panel = root.panel;
            if (mouse == null || panel == null)
            {
                tooltipLabel.style.display = DisplayStyle.None;
                return;
            }
            var screen = mouse.position.ReadValue();
            var p = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screen.x, Screen.height - screen.y));
            VisualElement owner = null;
            for (var e = panel.Pick(p); e != null; e = e.parent)
            {
                if (string.IsNullOrEmpty(e.tooltip)) continue;
                owner = e;
                break;
            }
            var pressed = mouse.leftButton.isPressed || mouse.rightButton.isPressed || mouse.middleButton.isPressed;
            if (owner != tooltipOwner || pressed)
            {
                tooltipOwner = owner;
                tooltipSince = Time.unscaledTime;
                tooltipLabel.style.display = DisplayStyle.None;
                return;
            }
            if (owner == null || Time.unscaledTime - tooltipSince < 0.6f) return;
            tooltipLabel.text = owner.tooltip;
            tooltipLabel.style.display = DisplayStyle.Flex;
            tooltipLabel.BringToFront();
            // 画面の右端・下端からはみ出さないように
            var w = float.IsNaN(tooltipLabel.resolvedStyle.width) ? 200f : tooltipLabel.resolvedStyle.width;
            var h = float.IsNaN(tooltipLabel.resolvedStyle.height) ? 24f : tooltipLabel.resolvedStyle.height;
            var size = root.worldBound.size;
            tooltipLabel.style.left = Mathf.Clamp(p.x + 12f, 2f, Mathf.Max(2f, size.x - w - 2f));
            tooltipLabel.style.top = p.y + 20f + h > size.y ? p.y - h - 6f : p.y + 20f;
        }

        /// <summary>自動テスト用: いま出ているツールチップ（出ていなければ null）</summary>
        public string ShownTooltip => tooltipLabel != null && tooltipLabel.style.display == DisplayStyle.Flex ? tooltipLabel.text : null;

        void BuildViewport()
        {
            // 撮影範囲の外を暗くする（Blender のカメラビューのパスパルトゥーと同じ）
            for (var i = 0; i < 4; i++)
            {
                guideShades[i] = Add(viewport, "guide-shade");
                guideShades[i].pickingMode = PickingMode.Ignore;
            }
            guide = Add(viewport, "guide");
            guide.pickingMode = PickingMode.Ignore;
            // 三分割線（構図の目安）。枠の中に縦横 2 本ずつ
            thirds = new VisualElement { pickingMode = PickingMode.Ignore };
            thirds.AddToClassList("guide__thirds");
            foreach (var (vertical, at) in new[] { (true, 33.333f), (true, 66.667f), (false, 33.333f), (false, 66.667f) })
            {
                var line = new VisualElement { pickingMode = PickingMode.Ignore };
                line.AddToClassList(vertical ? "guide__third--v" : "guide__third--h");
                if (vertical) line.style.left = Length.Percent(at);
                else line.style.top = Length.Percent(at);
                thirds.Add(line);
            }
            guide.Add(thirds);
            guideLabel = new Label();
            guideLabel.AddToClassList("guide__label");
            guideLabel.pickingMode = PickingMode.Ignore;
            guide.Add(guideLabel);

            // 左上: 操作モードと表示の切り替え
            var tools = Add(viewport, "vp-tools");
            modeMove = IconButton(tools, Icons.Move, "IK", () => app.SetMode(GizmoMode.Move), "tool");
            modeRotate = IconButton(tools, Icons.Rotate, "FK", () => app.SetMode(GizmoMode.Rotate), "tool");
            Add(tools, "vp-tools__sep");
            bonesButton = IconButton(tools, Icons.Walk, "ボーン", app.ToggleBones, "tool");
            fingersButton = IconButton(tools, Icons.Hand, "指", app.ToggleFingers, "tool");
            pinButton = IconButton(tools, Icons.Pin, "足を固定", app.TogglePinFeet, "tool");
            pinHandsButton = IconButton(tools, Icons.Pin, "手を固定", app.TogglePinHands, "tool");
            Add(tools, "vp-tools__sep");
            guideButton = IconButton(tools, Icons.Frame, "撮影範囲", ToggleGuide, "tool");
            perspectiveButton = IconButton(tools, Icons.Perspective, "パース", app.TogglePerspective, "tool");
            // 吸着は表示の切り替えではなく「選んだものを面に付ける」操作なので、少し離して別の枠に置く
            var actions = Add(tools, "vp-actions");
            snapButton = IconButton(actions, Icons.Snap, "吸着", app.ToggleSnapMode, "tool", "tool--action");
            BuildPerspectivePanel();
            modeMove.tooltip = "IK モード: 関節をドラッグして動かす (Tab)";
            modeRotate.tooltip = "FK モード: ボーンを回転だけで動かす (Tab)";
            bonesButton.tooltip = "関節の球と骨の線を表示 (H)";
            fingersButton.tooltip = "指の関節を表示";
            pinButton.tooltip = "腰や背骨を動かしても足首をその場に残す";
            pinHandsButton.tooltip = "腰や背骨を動かしても手首をその場に残す";
            snapButton.tooltip = "吸着 (V): 手・指・足・物体を選んでから押すと、吸着できる面に黄色い点が出ます。点の面をクリックすると、手のひら・足の裏・物体の底がそこに付きます（Esc でやめる。Ctrl+クリックならボタンなしでも）";
            guideButton.tooltip = "撮影される範囲の枠を表示 (B)";
            perspectiveButton.tooltip = "パース表示: 画角を広げてカメラを寄せ、中心に選んだ部位より手前を大きく見せる（強さと中心は下に出る欄で選ぶ）";

            // 右上: カメラ（押すと視点の一覧）と向きのギズモ
            var right = Add(viewport, "vp-right");
            right.pickingMode = PickingMode.Ignore;
            cameraButton = IconButton(right, Icons.Camera, null, ToggleCameraPopup, "tool", "tool--camera");
            cameraButton.tooltip = "カメラ: 視点のプリセットと画角";
            cameraButton.Add(Icons.Create(Icons.ChevronDown, "tool__chevron"));
            ViewGizmo = new ViewGizmo(app);
            ViewGizmo.tooltip = "クリック: その方向から見る　ドラッグ: 視点の回転";
            right.Add(ViewGizmo);
            cameraPopup = BuildCameraPopup();

            selectionLabel = new Label();
            selectionLabel.AddToClassList("vp-selection");
            selectionLabel.pickingMode = PickingMode.Ignore;
            viewport.Add(selectionLabel);

            emptyHint = Add(viewport, "vp-empty");
            emptyHint.pickingMode = PickingMode.Ignore;
            var emptyBox = Add(emptyHint, "vp-empty__box");
            var et = new Label("VRM モデルを読み込みましょう");
            et.AddToClassList("vp-empty__title");
            emptyBox.Add(et);
            var ex = new Label("VRoid Studio などで書き出した .vrm（VRM 0.x / 1.0）を開くか、このウィンドウにドラッグ＆ドロップしてください");
            ex.AddToClassList("vp-empty__text");
            emptyBox.Add(ex);
            AddButton(emptyBox, "VRM ファイルを開く", app.OpenModelDialog, "btn--accent", "btn--big");
            // 前回終了したときのモデル・ポーズ・ライト・カメラに戻す（残っていれば）
            lastSessionButton = AddButton(emptyBox, "前回の続きを開く", app.OpenLastSession, "btn--big");
            lastSessionButton.style.marginTop = 6;
            // 最近開いたファイル（起動直後にすぐ開けるように、3 件まで）
            recentBox = Add(emptyBox, "vp-empty__recent");

            loading = Add(viewport, "overlay");
            var lb = Add(loading, "overlay__box");
            loadingLabel = new Label("読み込み中…");
            loadingLabel.AddToClassList("overlay__title");
            lb.Add(loadingLabel);
            loading.style.display = DisplayStyle.None;

            flash = Add(viewport, "flash");
            flash.pickingMode = PickingMode.Ignore;
        }

        // ================================================================ ページ

        VisualElement BuildModelPage()
        {
            var page = new VisualElement();
            var info = Section(page, "モデル");
            modelName = Value(info, "-");
            modelName.AddToClassList("value--title");
            modelAuthor = Hint(info, "");
            modelFile = Hint(info, "");
            var row = Add(info, "row");
            row.style.marginTop = 8;
            modelOpenButton = AddButton(row, "VRM を開く", app.OpenModelDialog, "grow");
            Hint(info, "モデルは 1 体だけ置けます。別の VRM を開くと入れ替わります。");

            var place = Section(page, "配置");
            AddSlider(place, "左右", -3, 3, () => app.Model != null ? app.Model.Root.position.x : 0, v => SetRoot(x: v), poseRefreshers);
            AddSlider(place, "前後", -3, 3, () => app.Model != null ? app.Model.Root.position.z : 0, v => SetRoot(z: v), poseRefreshers);
            AddSlider(place, "向き", -180, 180, () => app.Model != null ? Mathf.DeltaAngle(0, app.Model.Root.eulerAngles.y) : 0, v => SetRoot(yaw: v), poseRefreshers);
            var r2 = Add(place, "row");
            AddButton(r2, "位置と向きを戻す", () => SetRootAll(0, 0, 0), "grow");
            Hint(page, "操作方法はメニューの「ヘルプ」にあります。");
            return page;
        }

        void SetRoot(float? x = null, float? z = null, float? yaw = null)
        {
            if (app.Model == null) return;
            var p = app.Model.Root.position;
            var y = Mathf.DeltaAngle(0, app.Model.Root.eulerAngles.y);
            app.SetRootTransform(x ?? p.x, z ?? p.z, yaw ?? y);
        }

        void SetRootAll(float x, float z, float yaw)
        {
            app.History.Break();
            app.SetRootTransform(x, z, yaw);
            RefreshPose();
        }

        /// <summary>ポーズのプリセットを分類ごとに並べる。押すとモデルに当てる（Ctrl+Z で戻せる）</summary>
        VisualElement BuildPosePage()
        {
            var page = new VisualElement();
            foreach (var category in PoseLibrary.Categories)
            {
                var section = Section(page, category);
                var grid = Add(section, "wrap");
                foreach (var preset in PoseLibrary.Presets)
                {
                    if (preset.Category != category) continue;
                    var p = preset;
                    var b = AddButton(grid, p.Name, () => app.ApplyPreset(p), "preset");
                    b.name = "pose-preset:" + p.Name;
                }
            }
            Hint(page, "押すとポーズを当てます（Ctrl+Z で戻せます）。細かい調整は「部位選択」タブ、手の形は「手」タブで。自分のポーズは「ライブラリ」に保存できます。");
            return page;
        }

        VisualElement BuildPartsPage()
        {
            var page = new VisualElement();

            BuildBonePicker(page);

            boneSection = Section(page, "選択中のボーン");
            boneTitle = Value(boneSection, "");
            boneTitle.AddToClassList("value--title");
            boneHint = Hint(boneSection, "");
            boneX = AddSlider(boneSection, "X（前後）", -180, 180, () => BoneEuler().x, v => SetBoneAxis(0, v), poseRefreshers);
            boneY = AddSlider(boneSection, "Y（左右）", -180, 180, () => BoneEuler().y, v => SetBoneAxis(1, v), poseRefreshers);
            boneZ = AddSlider(boneSection, "Z（ひねり）", -180, 180, () => BoneEuler().z, v => SetBoneAxis(2, v), poseRefreshers);
            var br = Add(boneSection, "row");
            AddButton(br, "このボーンをリセット (R)", app.ResetSelectedBone, "grow");
            AddButton(br, "寄る (F)", app.FocusSelection);
            Hint(page, "ポーズのプリセットは「ポーズ」タブ、左右反転・左右コピーなどは「編集」にあります。左右は、キャラクターから見た左右です。");
            return page;
        }

        static readonly (string label, (string name, HumanBodyBones bone)[] bones)[] BoneRows =
        {
            ("体幹", new[] { ("腰", HumanBodyBones.Hips), ("背骨", HumanBodyBones.Spine), ("胸", HumanBodyBones.Chest), ("上胸", HumanBodyBones.UpperChest), ("首", HumanBodyBones.Neck) }),
            ("頭", new[] { ("頭", HumanBodyBones.Head), ("あご", HumanBodyBones.Jaw), ("右目", HumanBodyBones.RightEye), ("左目", HumanBodyBones.LeftEye) }),
            ("右腕", new[] { ("肩", HumanBodyBones.RightShoulder), ("上腕", HumanBodyBones.RightUpperArm), ("ひじ", HumanBodyBones.RightLowerArm), ("手首", HumanBodyBones.RightHand) }),
            ("左腕", new[] { ("肩", HumanBodyBones.LeftShoulder), ("上腕", HumanBodyBones.LeftUpperArm), ("ひじ", HumanBodyBones.LeftLowerArm), ("手首", HumanBodyBones.LeftHand) }),
            ("右脚", new[] { ("太もも", HumanBodyBones.RightUpperLeg), ("ひざ", HumanBodyBones.RightLowerLeg), ("足首", HumanBodyBones.RightFoot), ("つま先", HumanBodyBones.RightToes) }),
            ("左脚", new[] { ("太もも", HumanBodyBones.LeftUpperLeg), ("ひざ", HumanBodyBones.LeftLowerLeg), ("足首", HumanBodyBones.LeftFoot), ("つま先", HumanBodyBones.LeftToes) }),
        };

        /// <summary>ボーンの一覧。体の部位ごとの行に並べ、押すとそのボーンを選ぶ。指は折りたたみの中</summary>
        void BuildBonePicker(VisualElement page)
        {
            var section = Section(page, "ボーン");
            foreach (var (label, bones) in BoneRows)
            {
                var row = Add(section, "bone-grid__row");
                var l = new Label(label);
                l.AddToClassList("bone-grid__label");
                row.Add(l);
                foreach (var (name, bone) in bones) BoneChip(row, name, bone);
            }

            var fingers = new Foldout { text = "指", value = false };
            fingerFold = fingers;
            fingers.AddToClassList("subfold");
            section.Add(fingers);
            var head = Add(fingers, "bone-grid__row");
            Add(head, "bone-grid__label");
            foreach (var side in new[] { "右手", "左手" })
            {
                var h = new Label(side);
                h.AddToClassList("bone-grid__side");
                head.Add(h);
            }
            string[] names = { "親指", "人差し指", "中指", "薬指", "小指" };
            for (var f = 0; f < 5; f++)
            {
                var row = Add(fingers, "bone-grid__row");
                var l = new Label(names[f]);
                l.AddToClassList("bone-grid__label");
                row.Add(l);
                foreach (var left in new[] { false, true })
                {
                    var group = Add(row, "bone-grid__group");
                    for (var s = 0; s < 3; s++) BoneChip(group, (s + 1).ToString(), BoneInfo.Finger(left, f, s));
                }
            }
        }

        void BoneChip(VisualElement parent, string text, HumanBodyBones bone)
        {
            var b = AddButton(parent, text, () => app.Select(bone), "bone-chip");
            b.focusable = false;
            b.tooltip = BoneInfo.DisplayName(bone);
            // カーソルを乗せると、ビューポートのその関節も光る（どこのボーンか分かるように）
            b.RegisterCallback<PointerEnterEvent>(_ => app.Handles.Highlight = bone);
            b.RegisterCallback<PointerLeaveEvent>(_ =>
            {
                if (app.Handles.Highlight == bone) app.Handles.Highlight = null;
            });
            boneButtons[bone] = b;
        }

        /// <summary>自動テスト用: インスペクタのボーンのボタン</summary>
        public Button BoneButton(HumanBodyBones bone) => boneButtons.TryGetValue(bone, out var b) ? b : null;

        Vector3 BoneEuler()
        {
            if (app.Model == null || !app.Selected.HasValue) return Vector3.zero;
            var t = app.Model.GetBone(app.Selected.Value);
            // 角度は Blender と同じ軸（Z が上）の XYZ オイラー角で見せる
            return t != null ? BlenderAxes.ToEuler(t.localRotation) : Vector3.zero;
        }

        void SetBoneAxis(int axis, float value)
        {
            if (!app.Selected.HasValue) return;
            var e = new Vector3(boneX.value, boneY.value, boneZ.value);
            e[axis] = value;
            app.SetBoneEuler(app.Selected.Value, e);
        }

        VisualElement BuildHandPage()
        {
            var page = new VisualElement();
            var target = Section(page, "対象の手");
            var tr = Add(target, "row");
            foreach (var (label, t) in new[] { ("左手", HandTarget.Left), ("両手", HandTarget.Both), ("右手", HandTarget.Right) })
            {
                var tt = t;
                var b = AddButton(tr, label, () =>
                {
                    handTarget = tt;
                    RefreshHandTarget();
                    RefreshPose();
                }, "grow");
                b.userData = t;
                handTargetButtons.Add(b);
            }

            var presets = Section(page, "手の形");
            var grid = Add(presets, "wrap");
            foreach (var (name, hand) in PoseLibrary.HandPresets)
            {
                var h = hand;
                AddButton(grid, name, () => app.ApplyHand(handTarget, h), "preset", "preset--hand");
            }

            var fingers = Section(page, "指の曲げ");
            string[] names = { "親指", "人差し指", "中指", "薬指", "小指" };
            for (var i = 0; i < 5; i++)
            {
                var f = i;
                curlSliders[i] = AddSlider(fingers, names[i], -0.3f, 1.2f, () => CurrentHand().curl[f],
                    v => app.EditHand(handTarget, p => p.curl[f] = v, "hand:" + f), poseRefreshers);
            }
            spreadSlider = AddSlider(fingers, "指の開き", -0.5f, 1.2f, () => CurrentHand().spread,
                v => app.EditHand(handTarget, p => p.spread = v, "hand:spread"), poseRefreshers);
            Hint(fingers, "0 で伸ばした状態、1 で握った状態です。両手のときは左手の値を表示し、動かした指だけを両手に反映します。個々の関節は指のボーンを選んで回転できます。");
            RefreshHandTarget();
            return page;
        }

        HandParams CurrentHand()
        {
            if (app.Model == null) return new HandParams();
            return app.Model.GetHand(handTarget != HandTarget.Right);
        }

        void RefreshHandTarget()
        {
            foreach (var b in handTargetButtons) b.EnableInClassList("btn--on", (HandTarget)b.userData == handTarget);
        }

        VisualElement BuildExpressionPage()
        {
            var page = new VisualElement();
            var quick = Section(page, "表情プリセット");
            var grid = Add(quick, "wrap");
            var quickSets = new (string name, (ExpressionPreset key, float w)[] weights)[]
            {
                ("ふつう", new (ExpressionPreset, float)[0]),
                ("笑顔", new[] { (ExpressionPreset.happy, 1f) }),
                ("にっこり", new[] { (ExpressionPreset.happy, 0.7f), (ExpressionPreset.aa, 0.35f) }),
                ("ウインク", new[] { (ExpressionPreset.happy, 0.45f), (ExpressionPreset.blinkRight, 1f) }),
                ("怒り", new[] { (ExpressionPreset.angry, 1f) }),
                ("悲しみ", new[] { (ExpressionPreset.sad, 1f) }),
                ("驚き", new[] { (ExpressionPreset.surprised, 1f), (ExpressionPreset.oh, 0.5f) }),
                ("リラックス", new[] { (ExpressionPreset.relaxed, 1f) }),
                ("目を閉じる", new[] { (ExpressionPreset.blink, 1f) }),
            };
            foreach (var (name, weights) in quickSets)
            {
                var w = weights;
                AddButton(grid, name, () => app.ApplyExpressionSet(w), "preset");
            }

            var look = Section(page, "視線");
            var lookChoices = new List<string> { "正面を見る", "カメラ目線", "角度を指定" };
            var lookDropdown = new DropdownField("向き", lookChoices, 1);
            lookDropdown.RegisterValueChangedCallback(e =>
            {
                if (app.Model == null) return;
                app.SetLook((LookMode)lookDropdown.index, app.Model.LookYaw, app.Model.LookPitch);
            });
            poseRefreshers.Add(() => lookDropdown.SetValueWithoutNotify(lookChoices[app.Model != null ? (int)app.Model.LookMode : 1]));
            look.Add(lookDropdown);
            AddSlider(look, "左右", -30, 30, () => app.Model?.LookYaw ?? 0, v =>
            {
                if (app.Model != null) app.SetLook(LookMode.Manual, v, app.Model.LookPitch);
                lookDropdown.SetValueWithoutNotify(lookChoices[2]);
            }, poseRefreshers);
            AddSlider(look, "上下", -30, 30, () => app.Model?.LookPitch ?? 0, v =>
            {
                if (app.Model != null) app.SetLook(LookMode.Manual, app.Model.LookYaw, v);
                lookDropdown.SetValueWithoutNotify(lookChoices[2]);
            }, poseRefreshers);

            var list = Section(page, "表情の強さ");
            expressionList = new VisualElement();
            list.Add(expressionList);
            var rr = Add(list, "row");
            rr.style.marginTop = 6;
            AddButton(rr, "表情をリセット", app.ResetExpressions, "grow");
            return page;
        }

        static readonly Dictionary<ExpressionPreset, string> ExpressionNames = new Dictionary<ExpressionPreset, string>
        {
            { ExpressionPreset.happy, "喜" },
            { ExpressionPreset.angry, "怒" },
            { ExpressionPreset.sad, "哀" },
            { ExpressionPreset.relaxed, "楽" },
            { ExpressionPreset.surprised, "驚" },
            { ExpressionPreset.aa, "あ" },
            { ExpressionPreset.ih, "い" },
            { ExpressionPreset.ou, "う" },
            { ExpressionPreset.ee, "え" },
            { ExpressionPreset.oh, "お" },
            { ExpressionPreset.blink, "まばたき" },
            { ExpressionPreset.blinkLeft, "左目を閉じる" },
            { ExpressionPreset.blinkRight, "右目を閉じる" },
            { ExpressionPreset.lookUp, "視線・上" },
            { ExpressionPreset.lookDown, "視線・下" },
            { ExpressionPreset.lookLeft, "視線・左" },
            { ExpressionPreset.lookRight, "視線・右" },
            { ExpressionPreset.neutral, "ニュートラル" },
        };

        void RebuildExpressions()
        {
            expressionList.Clear();
            expressionRefreshers.Clear();
            var m = app.Model;
            if (m == null)
            {
                Hint(expressionList, "モデルを読み込むと表示されます");
                return;
            }
            var groups = new (string title, Func<ExpressionKey, bool> match)[]
            {
                ("感情", k => k.Preset >= ExpressionPreset.happy && k.Preset <= ExpressionPreset.surprised),
                ("口", k => k.Preset >= ExpressionPreset.aa && k.Preset <= ExpressionPreset.oh),
                ("目", k => k.Preset >= ExpressionPreset.blink && k.Preset <= ExpressionPreset.blinkRight),
                ("その他", k => k.Preset > ExpressionPreset.blinkRight || k.Preset == ExpressionPreset.custom),
            };
            foreach (var (title, match) in groups)
            {
                var keys = new List<ExpressionKey>();
                foreach (var k in m.ExpressionKeys)
                {
                    if (match(k) && !keys.Contains(k)) keys.Add(k);
                }
                if (keys.Count == 0) continue;
                var label = new Label(title);
                label.AddToClassList("section__title");
                label.style.marginTop = 6;
                expressionList.Add(label);
                foreach (var k in keys)
                {
                    var key = k;
                    var name = key.Preset != ExpressionPreset.custom && ExpressionNames.TryGetValue(key.Preset, out var jp) ? jp : key.Name;
                    AddSlider(expressionList, name, 0, 1, () => m.GetExpression(key), v => app.SetExpression(key, v), expressionRefreshers);
                }
            }
        }

        VisualElement BuildLightPage()
        {
            var page = new VisualElement();
            var st = app.Stage;

            var presets = Section(page, "ライティング プリセット");
            var grid = Add(presets, "wrap");
            AddButton(grid, "スタジオ", () => LightPreset(150, 40, 1.0f, new Color(1f, 0.97f, 0.92f), -30, 20, 0.35f, new Color(0.75f, 0.85f, 1f), 0.5f, new Color(0.82f, 0.85f, 0.95f)), "preset");
            AddButton(grid, "やわらか", () => LightPreset(170, 30, 0.8f, new Color(1f, 0.98f, 0.95f), 10, 10, 0.4f, new Color(1f, 0.95f, 0.95f), 0.95f, new Color(0.95f, 0.93f, 0.95f)), "preset");
            AddButton(grid, "夕方", () => LightPreset(110, 12, 1.25f, new Color(1f, 0.68f, 0.4f), -60, 25, 0.35f, new Color(0.55f, 0.6f, 1f), 0.45f, new Color(0.75f, 0.6f, 0.7f)), "preset");
            AddButton(grid, "夜", () => LightPreset(200, 50, 0.45f, new Color(0.6f, 0.7f, 1f), -10, 15, 0.6f, new Color(1f, 0.5f, 0.85f), 0.35f, new Color(0.35f, 0.4f, 0.6f)), "preset");
            AddButton(grid, "逆光", () => LightPreset(-20, 25, 1.4f, new Color(1f, 0.95f, 0.85f), 170, 10, 0.45f, new Color(0.8f, 0.85f, 1f), 0.7f, new Color(0.8f, 0.82f, 0.9f)), "preset");
            AddButton(grid, "ドラマ", () => LightPreset(95, 35, 1.5f, new Color(1f, 0.92f, 0.85f), -90, 5, 0.15f, new Color(0.6f, 0.7f, 1f), 0.25f, new Color(0.6f, 0.62f, 0.7f)), "preset");

            var key = Section(page, "メインライト");
            AddSlider(key, "水平の角度", -180, 180, () => Mathf.DeltaAngle(0, st.KeyYaw), v => { st.KeyYaw = v; st.Apply(); }, stageRefreshers);
            AddSlider(key, "高さ", -10, 90, () => st.KeyPitch, v => { st.KeyPitch = v; st.Apply(); }, stageRefreshers);
            AddSlider(key, "明るさ", 0, 3, () => st.KeyIntensity, v => { st.KeyIntensity = v; st.Apply(); }, stageRefreshers);
            AddColor(key, "色", () => st.KeyColor, c => { st.KeyColor = c; st.Apply(); }, stageRefreshers);
            AddTemperaturePresets(key, c => { st.KeyColor = c; st.Apply(); RefreshStage(); });
            var shadow = new Toggle { text = "影を落とす", value = st.Shadows };
            shadow.RegisterValueChangedCallback(e => { st.Shadows = e.newValue; st.Apply(); });
            stageRefreshers.Add(() => shadow.SetValueWithoutNotify(st.Shadows));
            key.Add(shadow);
            AddSlider(key, "影の濃さ", 0, 1, () => st.ShadowStrength, v => { st.ShadowStrength = v; st.Apply(); }, stageRefreshers);

            var fill = Section(page, "補助ライト");
            AddSlider(fill, "水平の角度", -180, 180, () => Mathf.DeltaAngle(0, st.FillYaw), v => { st.FillYaw = v; st.Apply(); }, stageRefreshers);
            AddSlider(fill, "高さ", -10, 90, () => st.FillPitch, v => { st.FillPitch = v; st.Apply(); }, stageRefreshers);
            AddSlider(fill, "明るさ", 0, 2, () => st.FillIntensity, v => { st.FillIntensity = v; st.Apply(); }, stageRefreshers);
            AddColor(fill, "色", () => st.FillColor, c => { st.FillColor = c; st.Apply(); }, stageRefreshers);
            AddTemperaturePresets(fill, c => { st.FillColor = c; st.Apply(); RefreshStage(); });

            var amb = Section(page, "環境光");
            AddSlider(amb, "明るさ", 0, 2, () => st.AmbientIntensity, v => { st.AmbientIntensity = v; st.Apply(); }, stageRefreshers);
            AddColor(amb, "色", () => st.AmbientColor, c => { st.AmbientColor = c; st.Apply(); }, stageRefreshers);
            return page;
        }

        void LightPreset(float ky, float kp, float ki, Color kc, float fy, float fp, float fi, Color fc, float ai, Color ac)
        {
            var st = app.Stage;
            st.KeyYaw = ky;
            st.KeyPitch = kp;
            st.KeyIntensity = ki;
            st.KeyColor = kc;
            st.FillYaw = fy;
            st.FillPitch = fp;
            st.FillIntensity = fi;
            st.FillColor = fc;
            st.AmbientIntensity = ai;
            st.AmbientColor = ac;
            st.Apply();
            RefreshStage();
        }

        VisualElement BuildBackgroundPage()
        {
            var page = new VisualElement();
            var st = app.Stage;

            var bg = Section(page, "背景");
            var bgChoices = new List<string> { "単色", "グラデーション", "画像" };
            var bgMode = new DropdownField("種類", bgChoices, (int)st.Background);
            bgMode.RegisterValueChangedCallback(e =>
            {
                st.Background = (BackgroundMode)bgMode.index;
                if (st.Background == BackgroundMode.Image && st.BackgroundImage == null) app.OpenBackgroundImageDialog();
                st.Apply();
                RefreshStage();
            });
            stageRefreshers.Add(() => bgMode.SetValueWithoutNotify(bgChoices[(int)st.Background]));
            bg.Add(bgMode);
            AddColor(bg, "上の色", () => st.BackgroundTop, c => { st.BackgroundTop = c; st.Apply(); }, stageRefreshers);
            AddColor(bg, "下の色", () => st.BackgroundBottom, c => { st.BackgroundBottom = c; st.Apply(); }, stageRefreshers);
            Hint(bg, "単色のときは「下の色」を使います。");
            var ir = Add(bg, "row");
            AddButton(ir, "背景画像を開く…", app.OpenBackgroundImageDialog, "grow");
            var imageName = Hint(bg, "");
            stageRefreshers.Add(() => imageName.text = st.BackgroundImagePath != null ? Path.GetFileName(st.BackgroundImagePath) : "画像は未設定です");

            var swatches = Section(page, "背景色プリセット");
            var grid = Add(swatches, "wrap");
            var colorPresets = new (string, Color, Color)[]
            {
                ("ダーク", new Color(0.36f, 0.38f, 0.45f), new Color(0.13f, 0.13f, 0.16f)),
                ("白", new Color(1f, 1f, 1f), new Color(0.88f, 0.89f, 0.92f)),
                ("グレー", new Color(0.62f, 0.63f, 0.66f), new Color(0.4f, 0.41f, 0.44f)),
                ("空", new Color(0.45f, 0.7f, 1f), new Color(0.88f, 0.94f, 1f)),
                ("夕焼け", new Color(0.35f, 0.3f, 0.6f), new Color(1f, 0.6f, 0.45f)),
                ("さくら", new Color(1f, 0.85f, 0.9f), new Color(1f, 0.95f, 0.96f)),
                ("グリーンバック", new Color(0f, 0.75f, 0.2f), new Color(0f, 0.75f, 0.2f)),
                ("ブルーバック", new Color(0f, 0.25f, 0.9f), new Color(0f, 0.25f, 0.9f)),
            };
            foreach (var (name, topColor, bottomColor) in colorPresets)
            {
                var t = topColor;
                var b = bottomColor;
                var n = name;
                AddButton(grid, name, () =>
                {
                    st.BackgroundTop = t;
                    st.BackgroundBottom = b;
                    st.Background = n.EndsWith("バック") ? BackgroundMode.Solid : BackgroundMode.Gradient;
                    st.Apply();
                    RefreshStage();
                }, "preset");
            }

            var floor = Section(page, "床");
            var floorChoices = new List<string> { "なし", "影だけ", "グリッド", "単色" };
            var floorMode = new DropdownField("種類", floorChoices, (int)st.Floor);
            floorMode.RegisterValueChangedCallback(e => { st.Floor = (FloorMode)floorMode.index; st.Apply(); });
            stageRefreshers.Add(() => floorMode.SetValueWithoutNotify(floorChoices[(int)st.Floor]));
            floor.Add(floorMode);
            AddColor(floor, "床の色", () => st.FloorColor, c => { st.FloorColor = c; st.Apply(); }, stageRefreshers);
            AddSlider(floor, "影の濃さ", 0, 1, () => st.FloorShadowStrength, v => { st.FloorShadowStrength = v; st.Apply(); }, stageRefreshers);
            return page;
        }

        VisualElement BuildCapturePage()
        {
            var page = new VisualElement();
            var cap = app.Capture;

            var size = Section(page, "画像サイズ");
            var grid = Add(size, "wrap");
            var sizes = new (string, int, int)[]
            {
                ("1920×1080", 1920, 1080),
                ("1080×1920", 1080, 1920),
                ("2048×2048", 2048, 2048),
                ("3840×2160", 3840, 2160),
                ("1200×1600", 1200, 1600),
                ("1280×720", 1280, 720),
            };
            foreach (var (label, w, h) in sizes)
            {
                var ww = w;
                var hh = h;
                var b = AddButton(grid, label, () =>
                {
                    cap.UseViewportSize = false;
                    cap.Width = ww;
                    cap.Height = hh;
                    RefreshStage();
                }, "preset");
                stageRefreshers.Add(() => b.EnableInClassList("btn--on", !cap.UseViewportSize && cap.Width == ww && cap.Height == hh));
            }
            var viewSize = AddButton(grid, "画面と同じ", () =>
            {
                cap.UseViewportSize = true;
                RefreshStage();
            }, "preset");
            stageRefreshers.Add(() => viewSize.EnableInClassList("btn--on", cap.UseViewportSize));

            // 入力は確定（Enter・フォーカスが外れたとき）で反映し、範囲外なら丸めた値を欄に書き戻す
            IntegerField SizeField(string label, Func<int> get, Action<int> set)
            {
                var f = new IntegerField(label) { value = get(), isDelayed = true };
                f.RegisterValueChangedCallback(e =>
                {
                    set(Mathf.Clamp(e.newValue, 16, 8192));
                    cap.UseViewportSize = false;
                    RefreshStage();
                });
                stageRefreshers.Add(() => f.SetValueWithoutNotify(get()));
                size.Add(f);
                return f;
            }
            SizeField("幅", () => cap.Width, v => cap.Width = v);
            SizeField("高さ", () => cap.Height, v => cap.Height = v);
            var sr = Add(size, "row");
            AddButton(sr, "縦と横を入れ替える", () =>
            {
                (cap.Width, cap.Height) = (cap.Height, cap.Width);
                cap.UseViewportSize = false;
                RefreshStage();
            }, "grow");
            var sizeNow = Hint(size, "");
            stageRefreshers.Add(() => sizeNow.text = cap.UseViewportSize ? "画面と同じサイズで撮影します" : $"{cap.Width} × {cap.Height} px で撮影します");

            var opt = Section(page, "設定");
            AddSlider(opt, "画角", 8, 80, () => app.CameraRig.FieldOfView, v => app.CameraRig.FieldOfView = v, stageRefreshers);
            var transparent = new Toggle { text = "背景を透明にする（PNG）", value = cap.Transparent };
            transparent.RegisterValueChangedCallback(e => cap.Transparent = e.newValue);
            stageRefreshers.Add(() => transparent.SetValueWithoutNotify(cap.Transparent));
            opt.Add(transparent);
            var hq = new Toggle { text = "高画質（2 倍で描いて縮小）", value = cap.Supersample > 1 };
            hq.RegisterValueChangedCallback(e => cap.Supersample = e.newValue ? 2 : 1);
            stageRefreshers.Add(() => hq.SetValueWithoutNotify(cap.Supersample > 1));
            opt.Add(hq);
            var guideToggle = new Toggle { text = "撮影範囲の枠を表示 (B)", value = ShowGuide };
            guideToggle.RegisterValueChangedCallback(e =>
            {
                ShowGuide = e.newValue;
                RefreshTools();
            });
            poseRefreshers.Add(() => guideToggle.SetValueWithoutNotify(ShowGuide));
            opt.Add(guideToggle);
            var thirdsToggle = new Toggle { text = "三分割線を表示（構図の目安）", value = ShowThirds };
            thirdsToggle.RegisterValueChangedCallback(e =>
            {
                if (e.newValue != ShowThirds) ToggleThirds();
            });
            stageRefreshers.Add(() => thirdsToggle.SetValueWithoutNotify(ShowThirds));
            opt.Add(thirdsToggle);

            var output = Section(page, "保存先");
            var dir = Hint(output, cap.OutputDirectory);
            stageRefreshers.Add(() => dir.text = cap.OutputDirectory);
            var orow = Add(output, "row");
            AddButton(orow, "フォルダを開く", app.OpenCaptureFolder, "grow");

            var go = Add(page, "row");
            AddButton(go, "撮影する (P)", () => app.TakeCapture(), "btn--accent", "btn--big", "grow");
            var cr = Add(page, "row");
            AddButton(cr, "クリップボードにコピー (Ctrl+Shift+C)", app.CopyCaptureToClipboard, "grow");
            return page;
        }

        // ================================================================ 追加した物体の設定

        VisualElement objectPage;
        SceneObject objectPageTarget;
        SceneObjectKind objectPageKind;
        int tabBeforeObject = TabLight;
        readonly List<Action> objectRefreshers = new List<Action>();

        VisualElement BuildObjectPage()
        {
            objectPage = new VisualElement();
            return objectPage;
        }

        /// <summary>選んでいる物体の設定を作り直す（物体や種類が変わったとき）</summary>
        void RebuildObjectPage()
        {
            var o = app.SelectedObject;
            objectPage.Clear();
            objectRefreshers.Clear();
            objectPageTarget = o;
            if (o == null) return;
            objectPageKind = o.Data.kind;
            var id = o.Id;

            var info = Section(objectPage, "オブジェクト");
            var name = new TextField("名前") { value = o.Data.name, isDelayed = true };
            objectNameField = name;
            // Enter で確定、Esc で取り消して、ビューポートのキー操作に戻す
            name.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == KeyCode.Escape) name.SetValueWithoutNotify(o.Data.name);
                if (e.keyCode == KeyCode.Escape || e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) name.schedule.Execute(() => name.Blur());
            }, TrickleDown.TrickleDown);
            name.RegisterValueChangedCallback(e =>
            {
                var v = string.IsNullOrWhiteSpace(e.newValue) ? o.Data.name : e.newValue.Trim();
                app.EditObject(o, d => d.name = v, null);
                panelHeader.text = v;
            });
            objectRefreshers.Add(() => name.SetValueWithoutNotify(o.Data.name));
            info.Add(name);
            var visible = new Toggle { text = "表示する（H で隠す）", value = o.Data.visible };
            visible.RegisterValueChangedCallback(e => app.SetObjectVisible(o, e.newValue));
            objectRefreshers.Add(() => visible.SetValueWithoutNotify(o.Data.visible));
            info.Add(visible);
            var row = Add(info, "row");
            AddButton(row, "複製 (Shift+D)", app.DuplicateSelected, "grow");
            if (o.IsShape) AddButton(row, "床に置く", () => app.DropToFloor(o), "grow");
            AddButton(row, "削除 (X)", () => app.DeleteSelected(true), "grow", "btn--danger");

            if (o.IsLight) BuildLightSettings(o);
            else if (o.IsEffect) BuildEffectSettings(o);
            else BuildShapeSettings(o);

            var tr = Section(objectPage, "位置・向き・大きさ");
            string[] axes = { "X", "Y", "Z" };
            for (var i = 0; i < 3; i++)
            {
                var a = i;
                AddSlider(tr, "位置 " + axes[a], -10, 10, () => BlenderAxes.ToBlender(o.Data.position)[a], v => app.EditObject(o, d =>
                {
                    // 位置・向き・大きさの X/Y/Z は Blender と同じ軸（Z が上）
                    var p = BlenderAxes.ToBlender(d.position);
                    p[a] = v;
                    d.position = BlenderAxes.FromBlender(p);
                }, $"obj{id}-pos{a}"), objectRefreshers);
            }
            // ポイントライトは全方向を照らすので、向きは出さない
            var hasDirection = o.Data.kind != SceneObjectKind.PointLight;
            var rot = new Slider[3];
            for (var i = 0; i < 3 && hasDirection; i++)
            {
                var a = i;
                rot[a] = AddSlider(tr, "向き " + axes[a], -180, 180, () => BlenderAxes.ToEuler(o.Data.rotation)[a], v => app.EditObject(o, d =>
                {
                    // 3 つのスライダーの値から作り直す（オイラー角の読み直しで他の軸が跳ねないように）
                    var e = new Vector3(rot[0].value, rot[1].value, rot[2].value);
                    e[a] = v;
                    d.rotation = BlenderAxes.FromEuler(e);
                }, $"obj{id}-rot{a}"), objectRefreshers);
            }
            if (!o.IsLight)
            {
                AddSlider(tr, o.IsEffect ? "大きさ" : "大きさ（全体）", 0.01f, o.IsEffect ? 5 : 10, () => o.Data.scale.x, v => app.EditObject(o, d =>
                {
                    var k = v / Mathf.Max(0.0001f, d.scale.x);
                    d.scale *= k;
                }, $"obj{id}-scale"), objectRefreshers);
                // エフェクトは縦横同じ割合でだけ大きくする（粒の形がゆがまないように）
                for (var i = 0; i < 3 && o.IsShape; i++)
                {
                    var a = i;
                    AddSlider(tr, "大きさ " + axes[a], 0.01f, 10, () => o.Data.scale[BlenderAxes.ScaleComponent[a]], v => app.EditObject(o, d =>
                    {
                        var s = d.scale;
                        s[BlenderAxes.ScaleComponent[a]] = v;
                        d.scale = s;
                    }, $"obj{id}-scale{a}"), objectRefreshers);
                }
            }
            var rr = Add(tr, "row");
            AddButton(rr, "位置を戻す", app.ClearLocation, "grow");
            // 常にモデルに向けている間は、向きは自動で決まるので触れない
            if (hasDirection)
            {
                objectRefreshers.Add(() =>
                {
                    foreach (var r in rot) r?.SetEnabled(!o.Data.aimAtModel);
                });
            }
            if (hasDirection) AddButton(rr, "向きを戻す", app.ClearRotation, "grow");
            if (!o.IsLight) AddButton(rr, "大きさを戻す", app.ClearScale, "grow");
            Hint(tr, "ビューポートでは G" + (hasDirection ? "・R" : "") + (o.IsLight ? "" : "・S") + " を押してマウスで動かせます（X/Y/Z で軸を固定、クリックで確定、右クリックで取り消し）。");
        }

        void BuildLightSettings(SceneObject o)
        {
            var id = o.Id;
            var s = Section(objectPage, "ライト");
            var kinds = new List<string> { SceneObjects.KindNames[0], SceneObjects.KindNames[1], SceneObjects.KindNames[2] };
            var kind = new DropdownField("種類", kinds, (int)o.Data.kind);
            kind.RegisterValueChangedCallback(e => app.EditObject(o, d => d.kind = (SceneObjectKind)kind.index, null));
            s.Add(kind);
            AddColor(s, "色", () => o.Data.color, c => app.EditObject(o, d => d.color = c, $"obj{id}-color"), objectRefreshers);
            AddTemperaturePresets(s, c => app.EditObject(o, d => d.color = c, null));
            AddSlider(s, "明るさ", 0, 20, () => o.Data.intensity, v => app.EditObject(o, d => d.intensity = v, $"obj{id}-intensity"), objectRefreshers);
            if (o.Data.kind != SceneObjectKind.DirectionalLight)
            {
                AddSlider(s, "届く距離", 0.1f, 50, () => o.Data.range, v => app.EditObject(o, d => d.range = v, $"obj{id}-range"), objectRefreshers);
            }
            if (o.Data.kind == SceneObjectKind.SpotLight)
            {
                AddSlider(s, "広がり", 1, 179, () => o.Data.spotAngle, v => app.EditObject(o, d => d.spotAngle = v, $"obj{id}-spot"), objectRefreshers);
                AddSlider(s, "芯の広さ %", 0, 100, () => o.Data.innerSpotPercent, v => app.EditObject(o, d => d.innerSpotPercent = v, $"obj{id}-inner"), objectRefreshers);
            }
            var ar = Add(s, "row");
            AddButton(ar, "モデルに向ける", () => app.AimAtModel(o), "grow");
            if (o.Data.kind != SceneObjectKind.PointLight)
            {
                var aim = new Toggle { text = "常にモデルに向ける（動かしても向きが追う）", value = o.Data.aimAtModel };
                aim.RegisterValueChangedCallback(e => app.EditObject(o, d => d.aimAtModel = e.newValue, null));
                objectRefreshers.Add(() => aim.SetValueWithoutNotify(o.Data.aimAtModel));
                s.Add(aim);
            }
            Hint(s, o.Data.kind == SceneObjectKind.DirectionalLight
                ? "ディレクショナルライトは太陽のような光で、位置に関係なく向きだけで照らします。"
                : o.Data.kind == SceneObjectKind.PointLight
                    ? "ポイントライトは電球のように全方向を照らし、届く距離まで弱まっていきます。"
                    : "スポットライトは向いている方向を円すい形に照らします。芯の広さを小さくすると縁がやわらかくなります。");

            var sh = Section(objectPage, "影");
            var shadowNames = new List<string>(SceneObjects.ShadowNames);
            var shadows = new DropdownField("影", shadowNames, (int)o.Data.shadows);
            shadows.RegisterValueChangedCallback(e => app.EditObject(o, d => d.shadows = (ShadowMode)shadows.index, null));
            objectRefreshers.Add(() => shadows.SetValueWithoutNotify(shadowNames[(int)o.Data.shadows]));
            sh.Add(shadows);
            AddSlider(sh, "影の濃さ", 0, 1, () => o.Data.shadowStrength, v => app.EditObject(o, d => d.shadowStrength = v, $"obj{id}-shadow"), objectRefreshers);
            // URP では、影を落とせるディレクショナルライトはメインライト（太陽）1 つだけ。追加したものは影の設定が効かないので、触れないようにして理由を出す
            if (o.Data.kind == SceneObjectKind.DirectionalLight)
            {
                foreach (var c in sh.Query<VisualElement>(className: "unity-base-field").ToList()) c.SetEnabled(false);
                Hint(sh, "追加したディレクショナルライトは影を落とせません（影を落とせるのは「ライト」タブのメインライトだけです）。影が欲しいときはスポットライトかポイントライトを使ってください。");
            }
        }

        void BuildShapeSettings(SceneObject o)
        {
            var id = o.Id;
            var s = Section(objectPage, "見た目");
            if (o.IsModel)
            {
                // モデルはファイルの色・テクスチャのまま。影の設定だけ
                var file = Hint(s, "ファイル: " + Path.GetFileName(o.Data.modelPath ?? ""));
                file.tooltip = o.Data.modelPath;
                AddShadowToggles(s, o);
                Hint(s, "FBX の形・色・テクスチャ（png / jpg）をそのまま使います。ボーンやアニメーションは読みません。");
                BuildAttachSettings(o);
                return;
            }
            var shapes = new List<string>();
            for (var k = (int)SceneObjectKind.Floor; k <= (int)SceneObjectKind.Sphere; k++) shapes.Add(SceneObjects.KindNames[k]);
            var shape = new DropdownField("形", shapes, (int)o.Data.kind - (int)SceneObjectKind.Floor);
            shape.RegisterValueChangedCallback(e => app.EditObject(o, d => d.kind = (SceneObjectKind)(shape.index + (int)SceneObjectKind.Floor), null));
            s.Add(shape);
            AddColor(s, "色", () => o.Data.color, c => app.EditObject(o, d => d.color = c, $"obj{id}-color"), objectRefreshers);
            AddSlider(s, "なめらかさ", 0, 1, () => o.Data.smoothness, v => app.EditObject(o, d => d.smoothness = v, $"obj{id}-smooth"), objectRefreshers);
            AddSlider(s, "金属っぽさ", 0, 1, () => o.Data.metallic, v => app.EditObject(o, d => d.metallic = v, $"obj{id}-metal"), objectRefreshers);
            AddShadowToggles(s, o);
            BuildAttachSettings(o);
        }

        void AddShadowToggles(VisualElement s, SceneObject o)
        {
            var cast = new Toggle { text = "影を落とす", value = o.Data.castShadows };
            cast.RegisterValueChangedCallback(e => app.EditObject(o, d => d.castShadows = e.newValue, null));
            objectRefreshers.Add(() => cast.SetValueWithoutNotify(o.Data.castShadows));
            s.Add(cast);
            var receive = new Toggle { text = "影を受ける", value = o.Data.receiveShadows };
            receive.RegisterValueChangedCallback(e => app.EditObject(o, d => d.receiveShadows = e.newValue, null));
            objectRefreshers.Add(() => receive.SetValueWithoutNotify(o.Data.receiveShadows));
            s.Add(receive);
        }

        void BuildEffectSettings(SceneObject o)
        {
            var id = o.Id;
            var s = Section(objectPage, "エフェクト");
            var kinds = new List<string>();
            for (var k = (int)SceneObjectKind.Fire; k <= (int)SceneObjectKind.Sparkles; k++) kinds.Add(SceneObjects.KindNames[k]);
            var kind = new DropdownField("種類", kinds, (int)o.Data.kind - (int)SceneObjectKind.Fire);
            kind.RegisterValueChangedCallback(e => app.EditObject(o, d =>
            {
                // 種類を変えたら、色と光もその種類のはじめの値に（オレンジの木の葉にならないように）
                d.kind = (SceneObjectKind)(kind.index + (int)SceneObjectKind.Fire);
                d.color = EffectFactory.DefaultColor(d.kind);
                d.glow = EffectFactory.DefaultGlow(d.kind);
            }, null));
            s.Add(kind);
            AddColor(s, "色", () => o.Data.color, c => app.EditObject(o, d => d.color = c, $"obj{id}-color"), objectRefreshers);
            AddSlider(s, "量", 0, 5, () => o.Data.intensity, v => app.EditObject(o, d => d.intensity = v, $"obj{id}-amount"), objectRefreshers);
            AddSlider(s, "速さ", 0.05f, 3, () => o.Data.speed, v => app.EditObject(o, d => d.speed = v, $"obj{id}-speed"), objectRefreshers);
            AddSlider(s, "周りを照らす", 0, 5, () => o.Data.glow, v => app.EditObject(o, d => d.glow = v, $"obj{id}-glow"), objectRefreshers);
            var pause = new Toggle { text = "動きを止める（今の形のまま撮る）", value = o.Data.paused };
            pause.RegisterValueChangedCallback(e => app.EditObject(o, d => d.paused = e.newValue, null));
            objectRefreshers.Add(() => pause.SetValueWithoutNotify(o.Data.paused));
            s.Add(pause);
            var row = Add(s, "row");
            AddButton(row, "形を変える", () => app.ReseedEffect(o), "grow");
            Hint(s, EffectFactory.HasFlowDirection(o.Data.kind)
                ? "向き（R で回転）の方向へ流れます。位置は降らせる範囲の中心です。"
                : "大きさ・量・速さで印象が変わります。止めると、撮るたびに同じ形で写ります。");
            BuildAttachSettings(o);
        }

        /// <summary>「ボーンに付ける」（エフェクト・形・モデル）</summary>
        void BuildAttachSettings(SceneObject o)
        {
            var a = Section(objectPage, "ボーンに付ける");
            var hands = Add(a, "row");
            AddButton(hands, "右手に持たせる", () => app.PutInHand(o, false), "grow");
            AddButton(hands, "左手に持たせる", () => app.PutInHand(o, true), "grow");
            var targets = new List<string>();
            foreach (var t in StudioApp.AttachTargets) targets.Add(t.Label);
            int TargetIndex()
            {
                if (!o.Data.IsAttached) return 0;
                return Array.FindIndex(StudioApp.AttachTargets, t => t.Bone.HasValue && t.Bone.Value == o.Data.AttachedBone);
            }
            // 吸着で一覧にないボーン（首・上腕など）に付いたときは、そのボーンの名前を出す
            string TargetLabel()
            {
                var i = TargetIndex();
                return i >= 0 ? targets[i] : BoneInfo.DisplayName(o.Data.AttachedBone);
            }
            var place = new DropdownField("付ける場所", targets, 0);
            place.SetValueWithoutNotify(TargetLabel());
            place.RegisterValueChangedCallback(e =>
            {
                if (place.index >= 0) app.AttachObject(o, StudioApp.AttachTargets[place.index].Bone);
            });
            objectRefreshers.Add(() => place.SetValueWithoutNotify(TargetLabel()));
            a.Add(place);
            Hint(a, "付けると、ポーズを変えたときにボーンと一緒に動きます（今の場所のまま付きます）。「手に持たせる」は手のひらの前に置いて付けます。" +
                "「吸着」（V）を押して体の面をクリックすると、その面に置いて、そこのボーンに付けます。");
        }

        IEnumerable<MenuEntry> AddMenuEntries() => new[]
        {
            new MenuEntry("ディレクショナルライト", null, () => app.AddObject(SceneObjectKind.DirectionalLight)),
            new MenuEntry("ポイントライト", null, () => app.AddObject(SceneObjectKind.PointLight)),
            new MenuEntry("スポットライト", null, () => app.AddObject(SceneObjectKind.SpotLight)),
            MenuEntry.Separator,
            new MenuEntry("床", null, () => app.AddObject(SceneObjectKind.Floor)),
            new MenuEntry("壁", null, () => app.AddObject(SceneObjectKind.Wall)),
            new MenuEntry("箱", null, () => app.AddObject(SceneObjectKind.Box)),
            new MenuEntry("円柱", null, () => app.AddObject(SceneObjectKind.Cylinder)),
            new MenuEntry("球", null, () => app.AddObject(SceneObjectKind.Sphere)),
            new MenuEntry("FBX モデル…", null, app.AddModelDialog),
            MenuEntry.Separator,
            new MenuEntry("右手に火球", null, () => app.AddFireballInHand(), () => app.Model != null),
            new MenuEntry("炎", null, () => app.AddObject(SceneObjectKind.Fire)),
            new MenuEntry("火球", null, () => app.AddObject(SceneObjectKind.Fireball)),
            new MenuEntry("水しぶき", null, () => app.AddObject(SceneObjectKind.WaterSplash)),
            new MenuEntry("泡", null, () => app.AddObject(SceneObjectKind.Bubbles)),
            new MenuEntry("風", null, () => app.AddObject(SceneObjectKind.Wind)),
            new MenuEntry("木の葉", null, () => app.AddObject(SceneObjectKind.Leaves)),
            new MenuEntry("花びら", null, () => app.AddObject(SceneObjectKind.Petals)),
            new MenuEntry("雪", null, () => app.AddObject(SceneObjectKind.Snow)),
            new MenuEntry("煙", null, () => app.AddObject(SceneObjectKind.Smoke)),
            new MenuEntry("キラキラ", null, () => app.AddObject(SceneObjectKind.Sparkles)),
        };

        /// <summary>自動テスト用: 起動直後の画面の「最近開いたファイル」を作り直し、出ている件数を返す</summary>
        public int RefreshRecentForTest()
        {
            RefreshRecentBox(app.Model == null);
            return recentBox.style.display == DisplayStyle.Flex ? recentBox.Query<Button>().ToList().Count : 0;
        }

        void RefreshRecentBox(bool show)
        {
            recentBox.Clear();
            var recent = show ? app.RecentFiles : new List<string>();
            recentBox.style.display = recent.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            if (recent.Count == 0) return;
            var title = new Label("最近開いたファイル");
            title.AddToClassList("section__title");
            recentBox.Add(title);
            for (var i = 0; i < Mathf.Min(3, recent.Count); i++)
            {
                var p = recent[i];
                var name = Path.GetFileName(p);
                if (name.Length > 40) name = name.Substring(0, 39) + "…";
                AddButton(recentBox, name, () => app.OpenRecent(p), "vp-empty__recent-item").tooltip = p;
            }
        }

        /// <summary>ワークスペースの + ボタンの下に追加メニューを出す</summary>
        public void ShowAddMenu(VisualElement anchor) => MenuBar.ShowAt(anchor, AddMenuEntries());

        /// <summary>ワークスペースの空いた所の右クリック: その位置に追加メニューを出す</summary>
        public void ShowAddMenuAt(Vector2 world) => MenuBar.ShowAtPoint(world, AddMenuEntries());

        /// <summary>Shift+A: メニューバーの「追加」を開く</summary>
        public void OpenAddMenu() => MenuBar.OpenByTitle("追加");

        VisualElement BuildLibraryPage()
        {
            var page = new VisualElement();
            var save = Section(page, "今のポーズをライブラリに追加");
            librarySave = save;
            poseNameField = new TextField("名前") { value = "マイポーズ" };
            // 名前の欄で Enter を押すと、ボタンと同じく追加する
            poseNameField.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode != KeyCode.Return && e.keyCode != KeyCode.KeypadEnter) return;
                if (IsModalOpen) return;
                AddPoseToLibrary();
            }, TrickleDown.TrickleDown);
            save.Add(poseNameField);
            includeExpressions = new Toggle { text = "表情と視線も保存する", value = true };
            save.Add(includeExpressions);
            var sr = Add(save, "row");
            AddButton(sr, "ライブラリに追加", AddPoseToLibrary, "btn--primary", "grow");
            Hint(save, "(Ctrl+S で名前の欄へ、Enter で追加)");
            var fr = Add(save, "row");
            fr.style.marginTop = 8;
            AddButton(fr, "ポーズをファイルに書き出す…", () => app.ExportPoseDialog(includeExpressions.value), "grow");
            var ir = Add(save, "row");
            AddButton(ir, "ポーズファイルを読み込む…", app.ImportPoseDialog, "grow");
            Hint(save, "ポーズは体格の違う別のモデルにもそのまま使えます。");

            var parts = Section(page, "当てはめる部分（ライブラリ・ファイル共通）");
            foreach (var (label, part) in new[] { ("体", StudioModel.ApplyParts.Body), ("手・指", StudioModel.ApplyParts.Hands), ("表情・視線", StudioModel.ApplyParts.Expressions) })
            {
                var p = part;
                var t = new Toggle { text = label, value = (app.PoseParts & p) != 0 };
                t.RegisterValueChangedCallback(e => app.PoseParts = e.newValue ? app.PoseParts | p : app.PoseParts & ~p);
                poseRefreshers.Add(() => t.SetValueWithoutNotify((app.PoseParts & p) != 0));
                parts.Add(t);
            }

            var lib = Section(page, "ライブラリのポーズ");
            Hint(lib, "クリックで今のモデルに当てはめます");
            libraryList = Add(lib, "wrap");
            var lr = Add(lib, "row");
            lr.style.marginTop = 6;
            AddButton(lr, "フォルダを開く", () =>
            {
                System.Diagnostics.Process.Start("explorer.exe", "\"" + PoseLibrary.UserDirectory + "\"");
            }, "grow");
            return page;
        }

        void AddPoseToLibrary()
        {
            if (app.Model == null)
            {
                app.SetStatus("先に VRM を読み込んでください");
                return;
            }
            var name = poseNameField.value;
            void Save()
            {
                app.SavePoseToLibrary(name, includeExpressions.value);
                RefreshLibrary();
            }
            if (PoseLibrary.UserPoseExists(name)) Confirm("ポーズを上書き", $"「{name}」はすでに保存されています。上書きしますか？", Save);
            else Save();
        }

        void RefreshLibrary()
        {
            foreach (var t in thumbnails) Destroy(t);
            thumbnails.Clear();
            libraryList.Clear();
            var entries = PoseLibrary.ListUserPoses();
            if (entries.Count == 0)
            {
                Hint(libraryList, "まだありません。上の「ライブラリに追加」で追加できます。");
                return;
            }
            foreach (var entry in entries)
            {
                var e = entry;
                var card = new Button(() => app.LoadPoseFromFile(e.JsonPath, app.PoseParts));
                card.AddToClassList("pose-card");
                card.style.paddingLeft = card.style.paddingRight = card.style.paddingTop = card.style.paddingBottom = 0;
                var thumb = new VisualElement();
                thumb.AddToClassList("pose-card__thumb");
                thumb.pickingMode = PickingMode.Ignore;
                if (e.ThumbnailPath != null)
                {
                    var tex = new Texture2D(2, 2);
                    if (tex.LoadImage(File.ReadAllBytes(e.ThumbnailPath)))
                    {
                        thumbnails.Add(tex);
                        thumb.style.backgroundImage = new StyleBackground(tex);
                    }
                }
                card.Add(thumb);
                var name = new Label(e.Name);
                name.AddToClassList("pose-card__name");
                name.pickingMode = PickingMode.Ignore;
                card.Add(name);
                var del = new Button(() => Confirm("ポーズを削除", $"「{e.Name}」を削除しますか？", () =>
                {
                    PoseLibrary.DeleteUserPose(e);
                    RefreshLibrary();
                })) { text = "×" };
                del.AddToClassList("btn");
                del.AddToClassList("pose-card__delete");
                del.AddToClassList("btn--danger");
                card.Add(del);
                libraryList.Add(card);
            }
        }

        // ================================================================ 状態の反映

        public void SelectTab(int index)
        {
            SetPanelVisible(true);
            if (index == currentTab) return;
            if (index == TabObject && app.SelectedObject == null) return;
            currentTab = index;
            app.Handles.Highlight = null;
            for (var i = 0; i < pages.Count; i++) pages[i].style.display = i == index ? DisplayStyle.Flex : DisplayStyle.None;
            for (var i = 0; i < tabButtons.Count; i++) tabButtons[i].EnableInClassList("rail__tab--active", i == index);
            panelHeader.text = index == TabObject ? app.SelectedObject.Name : TabNames[index];
            panelScroll.scrollOffset = Vector2.zero;
            if (index == TabLibrary) RefreshLibrary();
            RefreshPose();
            RefreshStage();
        }

        void OnModelChanged()
        {
            var m = app.Model;
            modelName.text = m != null ? m.DisplayName : "（モデルなし）";
            modelAuthor.text = m != null && !string.IsNullOrEmpty(m.Author) ? "作者: " + m.Author : "";
            modelFile.text = m != null ? Path.GetFileName(m.SourcePath) : "";
            emptyHint.style.display = m == null ? DisplayStyle.Flex : DisplayStyle.None;
            lastSessionButton.style.display = m == null && app.HasLastSession ? DisplayStyle.Flex : DisplayStyle.None;
            RefreshRecentBox(m == null);
            // 1 体しか置けないので、モデルがあるときは「入れ替え」と分かる名前にする
            modelOpenButton.text = m == null ? "VRM を開く" : "モデルを入れ替える…";
            foreach (var (notice, targets) in modelGates)
            {
                notice.style.display = m == null ? DisplayStyle.Flex : DisplayStyle.None;
                foreach (var t in targets) t.SetEnabled(m != null);
            }
            // 最初のモデルを読み込んだら、ポーズのページへ
            if (m != null && !hadModel && currentTab == TabModel) SelectTab(TabParts);
            hadModel = m != null;

            RebuildExpressions();

            foreach (var kv in boneButtons) kv.Value.SetEnabled(m != null && m.HasBone(kv.Key));
            OnSelectionChanged();
            RefreshPose();
        }

        void OnSelectionChanged()
        {
            var sel = app.Selected;
            var has = sel.HasValue && app.Model != null;
            boneTitle.text = has ? BoneInfo.DisplayName(sel.Value) : "ボーン未選択";
            var ik = app.Mode == GizmoMode.Move;
            boneHint.text = !has
                ? "画面の関節をクリックするか、上の「ボーン」から選んでください。"
                : !ik
                    ? "FK モードです。リング・R・下のスライダーで回転します。Tab で IK モードに戻ると移動もできます。"
                    : sel.Value == HumanBodyBones.Hips
                        ? "関節のドラッグ・G で体全体を移動、リング・R で回転します。"
                        : BoneInfo.IsMovable(sel.Value)
                            ? "関節のドラッグ・G で手足を動かし（IK）、リング・R で角度を調整します（FK）。ピンクの丸でひじ・ひざの向きを変えます。"
                            : IsElbowOrKnee(sel.Value)
                                ? "関節のドラッグ・G で、手首・足首を止めたままひじ・ひざの向きを変えます。リング・R で回転します。"
                                : "関節のドラッグ・G で親のボーンを回して動かします。リング・R でこのボーンを回転します。";
            boneX.SetEnabled(has);
            boneY.SetEnabled(has);
            boneZ.SetEnabled(has);
            foreach (var kv in boneButtons) kv.Value.EnableInClassList("btn--on", has && kv.Key == sel.Value);
            if (has && BoneInfo.IsFinger(sel.Value)) fingerFold.value = true;

            modeRotate.EnableInClassList("btn--on", app.Mode == GizmoMode.Rotate);
            modeMove.EnableInClassList("btn--on", app.Mode == GizmoMode.Move);
            bonesButton.EnableInClassList("btn--on", app.Handles.ShowBones);
            fingersButton.EnableInClassList("btn--on", app.Handles.ShowFingers);
            pinButton.EnableInClassList("btn--on", app.PinFeet);
            pinHandsButton.EnableInClassList("btn--on", app.PinHands);
            snapButton.EnableInClassList("btn--on", app.SnapPicking);
            perspectiveButton.EnableInClassList("btn--on", app.PerspectiveMode);
            perspectivePanel.style.display = app.PerspectiveMode ? DisplayStyle.Flex : DisplayStyle.None;
            perspectiveSlider.SetValueWithoutNotify(app.PerspectiveFov);
            perspectiveTarget.SetValueWithoutNotify(StudioApp.PerspectiveTargets[app.PerspectiveTarget].Label);
            guideButton.EnableInClassList("btn--on", ShowGuide);

            var obj = app.SelectedObject;
            if (obj != null) selectionLabel.text = $"{obj.Name}　—　G: 移動{(StudioApp.CanRotate(obj) ? "　R: 回転" : "")}{(obj.IsLight ? "" : "　S: 拡大縮小")}";
            else if (app.ModelSelected && app.Model != null) selectionLabel.text = $"{app.Model.DisplayName}（モデル全体）　—　G: 移動　R: 回転";
            else if (!has) selectionLabel.text = app.Model != null ? "関節をクリックしてボーンを選択" : "";
            else
            {
                var mode = !ik ? "FK（回転）" : "IK（移動）＋角度";
                selectionLabel.text = $"{BoneInfo.DisplayName(sel.Value)}　—　{mode}";
            }
            selectionLabel.style.display = string.IsNullOrEmpty(selectionLabel.text) ? DisplayStyle.None : DisplayStyle.Flex;

            // 物体を選んだら、その設定のページを開く。選択が外れたら元のページへ
            if (obj != null)
            {
                if (obj != objectPageTarget || obj.Data.kind != objectPageKind) RebuildObjectPage();
                if (currentTab != TabObject)
                {
                    tabBeforeObject = currentTab;
                    SelectTab(TabObject);
                }
                else panelHeader.text = obj.Name;
            }
            else if (objectPageTarget != null)
            {
                RebuildObjectPage();
                if (currentTab == TabObject) SelectTab(tabBeforeObject);
            }
            RefreshPose();
        }

        static bool IsElbowOrKnee(HumanBodyBones b) =>
            b == HumanBodyBones.LeftLowerArm || b == HumanBodyBones.RightLowerArm || b == HumanBodyBones.LeftLowerLeg || b == HumanBodyBones.RightLowerLeg;

        void RefreshPose()
        {
            foreach (var r in poseRefreshers) r();
            foreach (var r in expressionRefreshers) r();
            // 取り消しなどで種類が変わったときは、設定のページを作り直す
            var obj = app.SelectedObject;
            if (obj != null && obj.Data.kind != objectPageKind) RebuildObjectPage();
            foreach (var r in objectRefreshers) r();
        }

        public void RefreshStage()
        {
            foreach (var r in stageRefreshers) r();
            Outliner?.RefreshItems();
        }

        /// <summary>ビューポートのツールボタンと選択表示を今の状態に合わせる</summary>
        public void RefreshTools()
        {
            OnSelectionChanged();
            Outliner?.RefreshItems();
        }

        public void SetLoading(bool on, string fileName)
        {
            loading.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            loadingLabel.text = on ? $"読み込み中… {fileName}" : "";
        }

        public void ShowMessage(string title, string message)
        {
            ShowModal(title, message, ("閉じる", null));
        }

        public void Confirm(string title, string message, Action onYes)
        {
            ShowModal(title, message, ("キャンセル", null), ("OK", onYes));
        }

        /// <summary>ダイアログが出ている間は、ビューポートの操作とショートカットを止める</summary>
        public bool IsModalOpen => modal.style.display == DisplayStyle.Flex;
        public bool ModalOpenedThisFrame => IsModalOpen && modalFrame == Time.frameCount;

        /// <summary>Enter で押されるボタン（最後のボタン）の処理。Esc は何もせずに閉じる</summary>
        Action modalDefault;

        public void CloseModal(bool accept)
        {
            if (!IsModalOpen) return;
            modal.style.display = DisplayStyle.None;
            var a = modalDefault;
            modalDefault = null;
            if (accept) a?.Invoke();
        }

        /// <summary>ボタンは左から並び、最後のボタンが Enter の既定。action が null のボタンはキャンセル</summary>
        public void ShowModal(string title, string message, params (string label, Action action)[] buttons)
        {
            modalFrame = Time.frameCount;
            modalTitle.text = title;
            modalText.text = message;
            // 箇条書き（操作方法など）は左にそろえる
            modalText.EnableInClassList("overlay__text--left", message.Contains("\n"));
            popupLayer.Hide();
            modalButtons.Clear();
            modalDefault = buttons.Length > 0 ? buttons[buttons.Length - 1].action : null;
            foreach (var (label, action) in buttons)
            {
                var a = action;
                var b = AddButton(modalButtons, label, () =>
                {
                    modalDefault = null;
                    modal.style.display = DisplayStyle.None;
                    a?.Invoke();
                }, a != null ? "btn--accent" : null);
                // Enter は StudioApp 側で扱うので、ボタンにはフォーカスを持たせない（二重に押されないように）
                b.focusable = false;
            }
            // ダイアログを開いたボタン（削除の × など）にフォーカスが残ると、Enter でもう一度押されてしまう
            (root.focusController?.focusedElement as VisualElement)?.Blur();
            modal.style.display = DisplayStyle.Flex;
        }

        public void FlashCapture()
        {
            flash.AddToClassList("flash--on");
            flash.schedule.Execute(() => flash.RemoveFromClassList("flash--on")).StartingIn(60);
        }

        /// <summary>Ctrl+S: ライブラリの名前の欄へ移り、名前を全選択する（そのまま打ち直して Enter で追加）</summary>
        TextField objectNameField;
        public TextField ObjectNameField => objectNameField;
        /// <summary>自動テスト用: ビューポート左下の表示</summary>
        public string SelectionLabelText => selectionLabel.text;
        /// <summary>自動テスト用: 物体の設定ページの「影」を変えられるか</summary>
        public bool ObjectShadowEditable => objectPage.Query<DropdownField>().ToList().Find(d => d.label == "影")?.enabledInHierarchy ?? false;

        /// <summary>F2・ワークスペースのダブルクリック: 選んでいる物体の名前の欄へ移り、名前を全選択する</summary>
        public void RenameSelectedObject()
        {
            if (app.SelectedObject == null || objectNameField == null) return;
            SelectTab(TabObject);
            objectNameField.Focus();
            objectNameField.SelectAll();
            objectNameField.schedule.Execute(() => objectNameField.SelectAll());
        }

        public void FocusPoseSave()
        {
            SelectTab(TabLibrary);
            if (app.Model == null)
            {
                app.SetStatus("先に VRM を読み込んでください");
                return;
            }
            poseNameField.Focus();
            poseNameField.SelectAll();
            // フォーカスが移った後の処理で選択が消えることがあるので、次のフレームでもう一度
            poseNameField.schedule.Execute(() => poseNameField.SelectAll());
        }

        /// <summary>名前の欄にフォーカスがあり、文字が全部選ばれているか（自動テスト用）</summary>
        public bool PoseNameFocusedAndSelected
        {
            get
            {
                var focused = root.focusController?.focusedElement as VisualElement;
                var inField = false;
                for (var e = focused; e != null; e = e.parent) inField |= e == poseNameField;
                var sel = poseNameField.textSelection;
                return inField && Mathf.Abs(sel.cursorIndex - sel.selectIndex) == poseNameField.value.Length;
            }
        }

        public void BlurFocus() => (root.focusController?.focusedElement as VisualElement)?.Blur();

        /// <summary>モデルがないとき、ページの先頭に「VRM を読み込むと使えます」を出し、targets（省略時はページ全体）を押せなくする</summary>
        void GateByModel(VisualElement page, params VisualElement[] targets)
        {
            var list = new List<VisualElement>(targets.Length > 0 ? targets : page.Children());
            var notice = new VisualElement();
            notice.AddToClassList("notice");
            var text = new Label("VRM を読み込むと使えます");
            text.AddToClassList("notice__text");
            notice.Add(text);
            AddButton(notice, "VRM を開く", app.OpenModelDialog, "btn--accent");
            page.Insert(0, notice);
            modelGates.Add((notice, list));
        }

        /// <summary>スクリーン座標（左下原点）が UI の上にあるか</summary>
        public bool IsPointerOverUI(Vector2 screen)
        {
            var panel = root?.panel;
            if (panel == null) return false;
            var p = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screen.x, Screen.height - screen.y));
            return panel.Pick(p) != null;
        }

        /// <summary>カメラの描画範囲を、パネルに隠れないビューポートの領域に合わせる。撮影範囲の枠も更新</summary>
        public void UpdateViewport(Camera cam)
        {
            var rootRect = root.worldBound;
            var vp = viewport.worldBound;
            if (float.IsNaN(vp.width) || vp.width < 1 || rootRect.width < 1) return;
            var scale = Screen.width / rootRect.width;
            var rect = new Rect(vp.x * scale, Screen.height - vp.yMax * scale, vp.width * scale, vp.height * scale);
            if (cam.pixelRect != rect) cam.pixelRect = rect;

            undoButton.SetEnabled(app.History.CanUndo);
            redoButton.SetEnabled(app.History.CanRedo);
            ViewGizmo.Refresh();
            UpdateTooltip();
            // 開いているシーンの名前と、保存していない変更の印をタイトルに出す
            var titleText = app.WindowTitleText;
            if (titleText != shownTitle)
            {
                shownTitle = titleText;
                titleLabel.text = titleText;
                WindowTitle.Set(titleText);
            }
            // G/R/S の最中は、左下の選択表示に今の値を出す（終わると選択の表示に戻る）
            if (app.Modal != StudioApp.ModalOp.None)
            {
                selectionLabel.text = app.ModalInfo + "　（Enter で確定・Esc で取り消し）";
                selectionLabel.style.display = DisplayStyle.Flex;
            }
            cameraButton.EnableInClassList("btn--on", popupLayer.IsOpen && popupLayer.Content == cameraPopup);

            var cap = app.Capture;
            var show = ShowGuide && app.Model != null && !cap.UseViewportSize;
            guide.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            foreach (var s in guideShades) s.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (!show) return;
            var w = vp.width;
            var h = vp.height;
            var aspect = cap.TargetAspect;
            float gw, gh;
            if (aspect < w / h)
            {
                gh = h;
                gw = h * aspect;
            }
            else
            {
                gw = w;
                gh = w / aspect;
            }
            guide.style.left = (w - gw) * 0.5f;
            guide.style.top = (h - gh) * 0.5f;
            guide.style.width = gw;
            guide.style.height = gh;
            var gl = (w - gw) * 0.5f;
            var gt = (h - gh) * 0.5f;
            SetRect(guideShades[0], 0, 0, gl, h);
            SetRect(guideShades[1], gl + gw, 0, w - gl - gw, h);
            SetRect(guideShades[2], gl, 0, gw, gt);
            SetRect(guideShades[3], gl, gt + gh, gw, h - gt - gh);
            guideLabel.text = $"撮影範囲 {cap.Width}×{cap.Height}";
            thirds.style.display = ShowThirds ? DisplayStyle.Flex : DisplayStyle.None;
        }

        // ================================================================ メニュー・小窓

        bool HasModel() => app.Model != null;
        bool HasSelection() => app.Selected.HasValue || app.SelectedObject != null;

        void BuildMenus()
        {
            var sep = MenuEntry.Separator;
            MenuBar.AddMenu("ファイル", () =>
            {
                var items = new List<MenuEntry>
                {
                    new MenuEntry("VRM を開く…", "Ctrl+O", app.OpenModelDialog),
                    new MenuEntry("新しいシーン", "Ctrl+N", app.NewScene),
                    new MenuEntry("前回の続きを開く", null, app.OpenLastSession, () => app.HasLastSession),
                    sep,
                    new MenuEntry("シーンを開く…", "Ctrl+Shift+O", app.OpenSceneDialog),
                    new MenuEntry("シーンを保存…", "Ctrl+Shift+S", app.SaveSceneDialog),
                    sep,
                    new MenuEntry("新しいワークスペース", null, app.NewWorkspace),
                    new MenuEntry("ワークスペースを開く…", null, app.OpenWorkspaceDialog),
                    new MenuEntry(app.CurrentWorkspacePath != null ? $"ワークスペースを上書き保存（{Path.GetFileNameWithoutExtension(app.CurrentWorkspacePath)}）" : "ワークスペースを上書き保存", null, app.SaveWorkspace, () => app.CurrentWorkspacePath != null),
                    new MenuEntry("ワークスペースに名前を付けて保存…", null, app.SaveWorkspaceDialog),
                    sep,
                    new MenuEntry("ポーズファイルを読み込む…", null, app.ImportPoseDialog, HasModel),
                    new MenuEntry("ポーズファイルに書き出す…", null, () => app.ExportPoseDialog(includeExpressions.value), HasModel),
                    new MenuEntry("ライブラリに追加…", "Ctrl+S", FocusPoseSave, HasModel),
                    sep,
                    new MenuEntry("背景画像を開く…", null, app.OpenBackgroundImageDialog),
                    new MenuEntry("FBX モデルを置く…", null, app.AddModelDialog),
                    sep,
                    new MenuEntry("撮影", "P", () => app.TakeCapture()),
                    new MenuEntry("撮影フォルダを開く", null, app.OpenCaptureFolder),
                    sep,
                };
                // 最近開いた・保存した VRM とシーン（クリックで開く）
                var recent = app.RecentFiles;
                for (var i = 0; i < recent.Count; i++)
                {
                    var p = recent[i];
                    var name = Path.GetFileName(p);
                    if (name.Length > 36) name = name.Substring(0, 35) + "…";
                    items.Add(new MenuEntry($"{i + 1}  {name}", null, () => app.OpenRecent(p)));
                }
                if (recent.Count == 0) items.Add(new MenuEntry("（最近開いたファイルはありません）", null, null, () => false));
                items.Add(sep);
                items.Add(new MenuEntry("終了", "Alt+F4", Application.Quit));
                return items;
            });
            MenuBar.AddMenu("編集", () => new[]
            {
                new MenuEntry(app.History.UndoLabel != null ? $"元に戻す: {app.History.UndoLabel}" : "元に戻す", "Ctrl+Z", app.Undo, () => app.History.CanUndo),
                new MenuEntry(app.History.RedoLabel != null ? $"やり直し: {app.History.RedoLabel}" : "やり直し", "Ctrl+Y", app.Redo, () => app.History.CanRedo),
                sep,
                new MenuEntry("移動", "G", () => app.BeginModal(StudioApp.ModalOp.Grab), HasSelection),
                new MenuEntry("回転", "R", () => app.BeginModal(StudioApp.ModalOp.Rotate), HasSelection),
                new MenuEntry("拡大縮小", "S", () => app.BeginModal(StudioApp.ModalOp.Scale), () => app.SelectedObject != null && !app.SelectedObject.IsLight),
                new MenuEntry("複製", "Shift+D", app.DuplicateSelected, () => app.SelectedObject != null),
                new MenuEntry("削除", "X", () => app.DeleteSelected(true), () => app.SelectedObject != null),
                sep,
                new MenuEntry("選択中のボーンの角度を戻す", "Alt+R", app.ResetSelectedBone, () => app.Selected.HasValue),
                new MenuEntry("ボーンの角度をコピー", "Ctrl+C", app.CopyBoneRotation, () => app.Selected.HasValue),
                new MenuEntry("ボーンの角度を貼り付け", "Ctrl+V", () => app.PasteBoneRotation(false), () => app.Selected.HasValue),
                new MenuEntry("左右反転して貼り付け", "Ctrl+Shift+V", () => app.PasteBoneRotation(true), () => app.Selected.HasValue),
                new MenuEntry("選択を解除", "Alt+A", app.DeselectAll, HasSelection),
                sep,
                new MenuEntry("左右反転", "Ctrl+M", app.Mirror, HasModel),
                new MenuEntry("左半身を右へコピー", null, () => app.CopySide(true), HasModel),
                new MenuEntry("右半身を左へコピー", null, () => app.CopySide(false), HasModel),
                new MenuEntry("足を床に合わせる", null, app.GroundFeet, HasModel),
                sep,
                new MenuEntry("T ポーズに戻す", null, app.ResetPose, HasModel),
                new MenuEntry("表情をリセット", null, app.ResetExpressions, HasModel),
            });
            MenuBar.AddMenu("表示", () => new[]
            {
                new MenuEntry("IK モード（移動＋角度）", "Tab", () => app.SetMode(GizmoMode.Move), null, () => app.Mode == GizmoMode.Move),
                new MenuEntry("FK モード（回転だけ）", "Tab", () => app.SetMode(GizmoMode.Rotate), null, () => app.Mode == GizmoMode.Rotate),
                sep,
                new MenuEntry("ボーン", "H", app.ToggleBones, null, () => app.Handles.ShowBones),
                new MenuEntry("指のボーン", null, app.ToggleFingers, null, () => app.Handles.ShowFingers),
                new MenuEntry("床の格子（撮影には写らない）", null, app.ToggleGrid, null, () => app.Grid.Visible),
                new MenuEntry("撮影範囲の枠", "B", ToggleGuide, null, () => ShowGuide),
                sep,
                new MenuEntry("ワークスペース", null, () => SetOutlinerVisible(!OutlinerVisible), null, () => OutlinerVisible),
                new MenuEntry("インスペクタ", "N", () => SetPanelVisible(!PanelVisible), null, () => PanelVisible),
                new MenuEntry("ビューポートを最大化", "Ctrl+Space", ToggleMaximizeViewport, null, () => !PanelVisible && !OutlinerVisible),
                sep,
                new MenuEntry("ワークスペースを右・インスペクタを左に置く", null, () => SetWorkspaceOnRight(true), null, () => WorkspaceOnRight),
                new MenuEntry("ワークスペースを左・インスペクタを右に置く", null, () => SetWorkspaceOnRight(false), null, () => !WorkspaceOnRight),
                sep,
                new MenuEntry($"UI を大きく（いま {Mathf.RoundToInt(UiScale * 100)}%）", "Ctrl++", () => StepUiScale(1), () => UiScale < UiScales[UiScales.Length - 1]),
                new MenuEntry("UI を小さく", "Ctrl+-", () => StepUiScale(-1), () => UiScale > UiScales[0]),
                new MenuEntry("UI の大きさを戻す", "Ctrl+0", () => SetUiScale(1f), () => !Mathf.Approximately(UiScale, 1f)),
                sep,
                new MenuEntry("選択中のボーンへ寄る", "F", app.FocusSelection, HasModel),
            });
            MenuBar.AddMenu("追加", AddMenuEntries);
            MenuBar.AddMenu("ポーズ", () =>
            {
                var items = new List<MenuEntry>();
                foreach (var preset in PoseLibrary.Presets)
                {
                    if (!preset.InMenu) continue;
                    var p = preset;
                    items.Add(new MenuEntry(p.Name, null, () => app.ApplyPreset(p), HasModel));
                }
                items.Add(new MenuEntry($"ほかのポーズ（全 {PoseLibrary.Presets.Length} 種）…", null, () => SelectTab(TabPose)));
                items.Add(sep);
                items.Add(new MenuEntry("腰を動かすとき足を固定", null, app.TogglePinFeet, null, () => app.PinFeet));
                items.Add(new MenuEntry("腰・背骨を動かすとき手を固定", null, app.TogglePinHands, null, () => app.PinHands));
                items.Add(new MenuEntry("吸着（選んでいる手足・物体を、クリックした面に付ける）", "V", app.ToggleSnapMode, null, () => app.SnapPicking));
                items.Add(new MenuEntry("吸着のとき手の向きを腕に合わせる", null, app.ToggleSnapAlignHand, null, () => app.SnapAlignHand));
                items.Add(sep);
                items.Add(new MenuEntry("手の形…", null, () => SelectTab(TabHand)));
                items.Add(new MenuEntry("表情…", null, () => SelectTab(TabExpression)));
                items.Add(new MenuEntry("ポーズライブラリ…", null, () => SelectTab(TabLibrary)));
                return items;
            });
            MenuBar.AddMenu("カメラ", () =>
            {
                var items = new List<MenuEntry>();
                for (var i = 0; i < CameraPresets.Length; i++)
                {
                    var (label, preset) = CameraPresets[i];
                    var p = preset;
                    items.Add(new MenuEntry(i < 6 ? label.Substring(2) : label, i < 6 ? (i + 1).ToString() : null, () => app.FrameCamera(p)));
                }
                items.Add(sep);
                items.Add(new MenuEntry("すべてを表示", "Home", app.FrameAll));
                items.Add(new MenuEntry("画角・撮影の設定…", null, () => SelectTab(TabCapture)));
                return items;
            });
            MenuBar.AddMenu("撮影", () => new[]
            {
                new MenuEntry("撮影する", "P", () => app.TakeCapture()),
                new MenuEntry("画像をクリップボードにコピー", "Ctrl+Shift+C", app.CopyCaptureToClipboard),
                sep,
                new MenuEntry("背景を透明にする（PNG）", null, () => { app.Capture.Transparent = !app.Capture.Transparent; RefreshStage(); }, null, () => app.Capture.Transparent),
                new MenuEntry("高画質（2 倍で描いて縮小）", null, () => { app.Capture.Supersample = app.Capture.Supersample > 1 ? 1 : 2; RefreshStage(); }, null, () => app.Capture.Supersample > 1),
                new MenuEntry("撮影範囲の枠", "B", ToggleGuide, null, () => ShowGuide),
                new MenuEntry("三分割線", null, ToggleThirds, null, () => ShowThirds),
                sep,
                new MenuEntry("画像サイズ・その他の設定…", null, () => SelectTab(TabCapture)),
                new MenuEntry("撮影フォルダを開く", null, app.OpenCaptureFolder),
            });
            MenuBar.AddMenu("ヘルプ", () => new[]
            {
                new MenuEntry("操作方法…", "F1", ShowHelp),
                new MenuEntry("このアプリについて…", null, () => ShowMessage("VRM Posing Studio",
                    "VRM のモデルにポーズをつけて、静止画を撮るためのアプリです。\nUnity " + Application.unityVersion + " / UniVRM")),
            });
        }

        public void ShowHelp()
        {
            ShowMessage("操作方法（Blender に近いキー操作）",
                "・関節の球（手首・足首・腰は四角）、ライトの印、物体をクリックして選択（Esc / Alt+A で解除）\n" +
                "・IK モード: どの関節もそのままドラッグで動かせる（手首・足首は IK、ひじ・ひざは向き、ほかは親を回す）\n" +
                "　リングで角度を調整（FK）、ピンクの丸でひじ・ひざの向きを変える。Tab で IK / FK を切り替え\n" +
                "・G: 移動、R: 回転、S: 拡大縮小（物体）。マウスで動かし、クリック・Enter で確定、右クリック・Esc で取り消し\n" +
                "　X / Y / Z で軸を固定（もう一度でローカル軸）、Ctrl できざみ、数字で値を入力（例: G Z 0.5 Enter）\n" +
                "・Alt+G / Alt+R / Alt+S: 位置 / 角度 / 大きさを戻す\n" +
                "・Shift+A: ライト・ステージ・エフェクトを追加、Shift+D: 複製、X / Delete: 削除、H: 隠す（Alt+H で全部表示）、F2: 名前の変更\n" +
                "・ワークスペースのモデルの行を選ぶと、モデル全体を G で移動・R で回転できる\n" +
                "・軸は Blender と同じ（Z が上、Y が奥、キャラクターの左が +X）\n" +
                "・右ドラッグ / Shift+中ドラッグ / 何もない所の左ドラッグ: 視点の回転、中ドラッグ: 平行移動\n" +
                "　ホイール / Ctrl+中ドラッグ: ズーム\n" +
                "・テンキー 1 / 3 / 7: 正面（-Y 側）/ +X 側（キャラクターの左）/ 上から（Ctrl で反対側）、テンキー . / F: 選択へ寄る、Home: すべてを表示\n" +
                "・1〜6: カメラのプリセット、右上の X/Y/Z の丸: その方向から見る\n" +
                "・B: 撮影範囲の枠、P / F12: 撮影、N: インスペクタ、Ctrl+Space: ビューポートを最大化\n" +
                "・V: 吸着（手・指・足・物体を選んで押すと、吸着できる面に黄色い点が出る。点の面をクリックすると手のひら・足の裏・物体の底が付く。Esc でやめる。Ctrl+クリックならその場で吸着）\n" +
                "・Ctrl++ / Ctrl+- / Ctrl+0: UI の大きさ、F1: この操作方法\n" +
                "・Ctrl+Z / Ctrl+Y: 元に戻す / やり直し、Ctrl+M: 左右反転\n" +
                "・Ctrl+C / Ctrl+V / Ctrl+Shift+V: ボーンの角度をコピー / 貼り付け / 左右反転して貼り付け\n" +
                "・Ctrl+O: VRM を開く、Ctrl+S: ライブラリに追加、Ctrl+Shift+S / Ctrl+Shift+O: シーンを保存 / 開く、Ctrl+N: 新しいシーン\n" +
                "・Ctrl+Shift+C: 撮影と同じ画像をクリップボードへ\n" +
                "・.vrm / ポーズ (.json) / シーン (.vpscene) / 背景画像をウィンドウにドロップできます");
        }

        VisualElement BuildCameraPopup()
        {
            var box = new VisualElement();
            box.AddToClassList("camera-popup");
            var title = new Label("カメラ");
            title.AddToClassList("section__title");
            box.Add(title);
            var grid = Add(box, "wrap");
            foreach (var (label, preset) in CameraPresets)
            {
                var p = preset;
                var b = AddButton(grid, label, () => app.FrameCamera(p), "btn--small", "camera-popup__preset");
                b.focusable = false;
            }
            AddSlider(box, "画角", 8, 80, () => app.CameraRig.FieldOfView, v => app.CameraRig.FieldOfView = v, stageRefreshers);
            var row = Add(box, "row");
            AddButton(row, "選択中のボーンへ寄る (F)", app.FocusSelection, "btn--small", "grow").focusable = false;
            return box;
        }

        void ToggleCameraPopup()
        {
            if (popupLayer.IsOpen && popupLayer.Content == cameraPopup)
            {
                popupLayer.Hide();
                return;
            }
            RefreshStage();
            popupLayer.Show(cameraButton, cameraPopup, true);
        }

        /// <summary>自動テスト用</summary>
        public void OpenCameraPopup()
        {
            if (!(popupLayer.IsOpen && popupLayer.Content == cameraPopup)) ToggleCameraPopup();
        }

        public bool IsPopupOpen => popupLayer.IsOpen;
        /// <summary>自動テスト用: 開いている窓（メニュー）の画面上の範囲</summary>
        public Rect PopupContentBound => popupLayer.Content != null ? popupLayer.Content.worldBound : default;
        public bool IsCameraPopupOpen => popupLayer.IsOpen && popupLayer.Content == cameraPopup;
        public void ClosePopup() => popupLayer.Hide();

        public void ToggleGuide()
        {
            ShowGuide = !ShowGuide;
            RefreshTools();
            app.SaveViewPrefs();
        }

        /// <summary>Ctrl+Space: ワークスペースとインスペクタを隠してビューポートを広げる。もう一度で元に戻す</summary>
        public void ToggleMaximizeViewport()
        {
            var maximize = PanelVisible || OutlinerVisible;
            SetPanelVisible(!maximize);
            SetOutlinerVisible(!maximize);
        }

        /// <summary>ワークスペースを右・インスペクタを左に置く（既定）。false でワークスペースが左・インスペクタが右</summary>
        public bool WorkspaceOnRight { get; private set; } = true;

        public void SetWorkspaceOnRight(bool on)
        {
            if (WorkspaceOnRight == on) return;
            WorkspaceOnRight = on;
            ArrangeBody();
            app.SaveViewPrefs();
        }

        /// <summary>本体の並びを WorkspaceOnRight に合わせて組み直す</summary>
        void ArrangeBody()
        {
            if (body == null) return;
            body.Clear();
            var panel = ParameterPanel;
            if (WorkspaceOnRight)
            {
                // [タブ | インスペクタ | ビューポート | ワークスペース]（タブは画面の端）
                body.Add(rail);
                body.Add(panel);
                body.Add(PanelSplitter);
                body.Add(viewport);
                body.Add(OutlinerSplitter);
                body.Add(Outliner);
            }
            else
            {
                // [ワークスペース | ビューポート | タブ | インスペクタ]
                body.Add(Outliner);
                body.Add(OutlinerSplitter);
                body.Add(viewport);
                body.Add(PanelSplitter);
                body.Add(rail);
                body.Add(panel);
            }
            OutlinerSplitter.TargetIsLeft = !WorkspaceOnRight;
            PanelSplitter.TargetIsLeft = WorkspaceOnRight;
            body.EnableInClassList("body--swapped", WorkspaceOnRight);
        }

        public void SetOutlinerVisible(bool on)
        {
            OutlinerVisible = on;
            app.SaveViewPrefs();
            Outliner.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            OutlinerSplitter.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>インスペクタをたたむ（右端のタブは残し、押すとまた開く）</summary>
        public void SetPanelVisible(bool on)
        {
            if (PanelVisible == on || ParameterPanel == null) return;
            PanelVisible = on;
            ParameterPanel.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            PanelSplitter.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            for (var i = 0; i < tabButtons.Count; i++) tabButtons[i].EnableInClassList("rail__tab--active", on && i == currentTab);
            app.SaveViewPrefs();
        }

        /// <summary>スクリーン座標（左下原点）の UI に合ったカーソル。押せるものは指、境目は左右の矢印、文字の欄は I</summary>
        public CursorKind CursorAt(Vector2 screen)
        {
            if (OutlinerSplitter.IsDragging || PanelSplitter.IsDragging) return CursorKind.SizeWE;
            var panel = root?.panel;
            if (panel == null) return CursorKind.Default;
            var p = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screen.x, Screen.height - screen.y));
            for (var e = panel.Pick(p); e != null; e = e.parent)
            {
                if (!e.enabledInHierarchy) return CursorKind.Default;
                if (e is Splitter) return CursorKind.SizeWE;
                if (e.ClassListContains("unity-base-text-field__input")) return CursorKind.IBeam;
                if (e is Button || e is Toggle || e is DropdownField || e is Slider || e is Scroller || e is ViewGizmo
                    || e.ClassListContains("unity-collection-view__item")) return CursorKind.Hand;
                if (e == popupLayer || e == modal) return CursorKind.Default;
            }
            return CursorKind.Default;
        }

        // ================================================================ 部品

        static void SetRect(VisualElement e, float left, float top, float width, float height)
        {
            e.style.left = left;
            e.style.top = top;
            e.style.width = Mathf.Max(0f, width);
            e.style.height = Mathf.Max(0f, height);
        }

        /// <summary>アイコン（と文字）のボタン</summary>
        static Button IconButton(VisualElement parent, string glyph, string text, Action onClick, params string[] classes)
        {
            var b = new Button(onClick);
            b.AddToClassList("btn");
            b.AddToClassList("btn--with-icon");
            foreach (var c in classes)
            {
                if (!string.IsNullOrEmpty(c)) b.AddToClassList(c);
            }
            b.Add(Icons.Create(glyph, "btn__icon"));
            if (!string.IsNullOrEmpty(text))
            {
                var l = new Label(text);
                l.AddToClassList("btn__text");
                l.pickingMode = PickingMode.Ignore;
                b.Add(l);
            }
            b.focusable = false;
            parent.Add(b);
            return b;
        }

        static VisualElement Add(VisualElement parent, string className)
        {
            var e = new VisualElement();
            e.AddToClassList(className);
            parent.Add(e);
            return e;
        }

        static Button AddButton(VisualElement parent, string text, Action onClick, params string[] classes)
        {
            var b = new Button(onClick) { text = text };
            b.AddToClassList("btn");
            foreach (var c in classes)
            {
                if (!string.IsNullOrEmpty(c)) b.AddToClassList(c);
            }
            parent.Add(b);
            return b;
        }

        /// <summary>見出しを押すとたためるまとまり。中身は戻り値に Add する</summary>
        static VisualElement Section(VisualElement parent, string title)
        {
            var s = new Foldout { text = title, value = true };
            s.AddToClassList("section");
            s.Q<Toggle>().focusable = false;
            parent.Add(s);
            return s;
        }

        static Label Hint(VisualElement parent, string text)
        {
            var l = new Label(text);
            l.AddToClassList("hint");
            parent.Add(l);
            return l;
        }

        static Label Value(VisualElement parent, string text)
        {
            var l = new Label(text);
            l.AddToClassList("value");
            parent.Add(l);
            return l;
        }

        /// <summary>パース表示の欄（ビューポート左上、ボタンの下）: 強さ（画角）と中心の部位</summary>
        void BuildPerspectivePanel()
        {
            perspectivePanel = Add(viewport, "vp-perspective");
            var title = new Label("パース");
            title.AddToClassList("vp-perspective__title");
            perspectivePanel.Add(title);
            var labels = new List<string>();
            foreach (var t in StudioApp.PerspectiveTargets) labels.Add(t.Label);
            perspectiveTarget = new DropdownField("中心", labels, app.PerspectiveTarget);
            perspectiveTarget.tooltip = "ここに選んだ部位の大きさはそのままに、それより手前を大きく、奥を小さく見せます";
            perspectiveTarget.RegisterValueChangedCallback(_ => app.SetPerspectiveTarget(perspectiveTarget.index));
            perspectivePanel.Add(perspectiveTarget);
            perspectiveSlider = new Slider("強さ", StudioApp.PerspectiveMinFov, StudioApp.PerspectiveMaxFov) { showInputField = true };
            perspectiveSlider.tooltip = "画角（度）。大きいほどパースが強くなります";
            perspectiveSlider.SetValueWithoutNotify(app.PerspectiveFov);
            perspectiveSlider.RegisterValueChangedCallback(e => app.SetPerspectiveFov(Mathf.Round(e.newValue)));
            perspectivePanel.Add(perspectiveSlider);
            var row = Add(perspectivePanel, "row");
            AddButton(row, "中心に向け直す", app.AimAtPerspectiveTarget, "grow", "btn--small");
            AddButton(row, "やめる", app.TogglePerspective, "grow", "btn--small");
            perspectivePanel.style.display = DisplayStyle.None;
        }

        Slider AddSlider(VisualElement parent, string label, float min, float max, Func<float> get, Action<float> set, List<Action> refreshers)
        {
            var s = new Slider(label, min, max) { showInputField = true };
            // 入力欄が桁あふれしないよう、角度は小数 1 桁、0〜1 程度の値は 2 桁に丸めて表示する
            var step = max - min > 20 ? 10f : 100f;
            float Rounded() => Mathf.Round(get() * step) / step;
            s.SetValueWithoutNotify(Rounded());
            s.RegisterValueChangedCallback(e => set(e.newValue));
            refreshers?.Add(() => s.SetValueWithoutNotify(Rounded()));
            parent.Add(s);
            return s;
        }

        /// <summary>色温度のプリセット（1900K ろうそく 〜 7500K 曇り）のボタン。押すとその色にする</summary>
        void AddTemperaturePresets(VisualElement parent, Action<Color> set)
        {
            var head = Add(parent, "color__head");
            var l = new Label("色温度");
            l.AddToClassList("color__label");
            head.Add(l);
            var grid = Add(head, "wrap");
            grid.AddToClassList("grow");
            var names = new List<string>();
            foreach (var (kelvin, name) in ColorTemperature.Presets)
            {
                var k = kelvin;
                var b = AddButton(grid, k + "K", () => set(ColorTemperature.ToColor(k)), "btn--small", "kelvin");
                b.focusable = false;
                // ボタンの色で、どんな色になるかを見せる
                b.style.borderBottomColor = ColorTemperature.ToColor(k);
                b.style.borderBottomWidth = 3;
                names.Add($"{k}K {name}");
            }
            Hint(parent, string.Join("・", names));
        }

        /// <summary>色の見本と、色相・彩度・明るさのスライダー</summary>
        void AddColor(VisualElement parent, string label, Func<Color> get, Action<Color> set, List<Action> refreshers)
        {
            var box = Add(parent, "color");
            var head = Add(box, "color__head");
            var l = new Label(label);
            l.AddToClassList("color__label");
            head.Add(l);
            var swatch = Add(head, "color__swatch");

            Color.RGBToHSV(get(), out var h, out var s, out var v);
            Slider hs = null, ss = null, vs = null;

            void Push()
            {
                var c = Color.HSVToRGB(h, s, v);
                swatch.style.backgroundColor = c;
                set(c);
            }

            hs = new Slider("色相", 0, 1) { showInputField = false };
            hs.AddToClassList("color__slider");
            hs.RegisterValueChangedCallback(e => { h = e.newValue; Push(); });
            ss = new Slider("彩度", 0, 1) { showInputField = false };
            ss.AddToClassList("color__slider");
            ss.RegisterValueChangedCallback(e => { s = e.newValue; Push(); });
            vs = new Slider("明るさ", 0, 1) { showInputField = false };
            vs.AddToClassList("color__slider");
            vs.RegisterValueChangedCallback(e => { v = e.newValue; Push(); });
            box.Add(hs);
            box.Add(ss);
            box.Add(vs);

            void Refresh()
            {
                var c = get();
                Color.RGBToHSV(c, out h, out s, out v);
                hs.SetValueWithoutNotify(h);
                ss.SetValueWithoutNotify(s);
                vs.SetValueWithoutNotify(v);
                swatch.style.backgroundColor = c;
            }

            Refresh();
            refreshers.Add(Refresh);
        }
    }
}
