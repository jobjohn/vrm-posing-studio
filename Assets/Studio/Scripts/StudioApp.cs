using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UniVRM10;

namespace PosingStudio
{
    public enum HandTarget
    {
        Left,
        Right,
        Both,
    }

    /// <summary>
    /// アプリ全体のまとめ役。シーンは空で、起動時にカメラ・ライト・UI をすべてここで組み立てる。
    /// ビューポートのマウス操作（カメラ・ボーン選択・ギズモ）と、UI から呼ばれる編集操作を受け持つ。
    /// </summary>
    public sealed partial class StudioApp : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (FindAnyObjectByType<StudioApp>() != null) return;
            MigrateLegacyData();
            new GameObject("Posing Studio").AddComponent<StudioApp>();
        }

        /// <summary>
        /// 旧名「VRoid Posing Studio」のときの保存データ（ポーズ・ワークスペース・前回のシーン）を新しい保存先へ写す。
        /// 保存先は製品名で決まるので、改名だけだと前のデータが見えなくなる。新しい保存先が空のときだけ一度行う
        /// </summary>
        static void MigrateLegacyData()
        {
            try
            {
                var dir = Application.persistentDataPath;
                var parent = System.IO.Path.GetDirectoryName(dir);
                if (parent == null) return;
                var legacy = System.IO.Path.Combine(parent, "VRoid Posing Studio");
                if (!System.IO.Directory.Exists(legacy)) return;
                if (File.Exists(Path.Combine(dir, "workspace.json")) || Directory.Exists(Path.Combine(dir, "Poses"))) return;
                CopyDirectory(legacy, dir);
                Debug.Log($"[PosingStudio] 旧保存先のデータを引き継ぎました: {legacy} -> {dir}");
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"[PosingStudio] 旧保存先のデータを引き継げませんでした: {e.Message}");
            }
        }

        static void CopyDirectory(string from, string to)
        {
            System.IO.Directory.CreateDirectory(to);
            foreach (var f in System.IO.Directory.GetFiles(from))
            {
                if (f.EndsWith(".log")) continue;
                var dest = System.IO.Path.Combine(to, System.IO.Path.GetFileName(f));
                if (!System.IO.File.Exists(dest)) System.IO.File.Copy(f, dest);
            }
            foreach (var d in System.IO.Directory.GetDirectories(from))
                CopyDirectory(d, System.IO.Path.Combine(to, System.IO.Path.GetFileName(d)));
        }

        public static StudioApp Instance { get; private set; }

        public OrbitCamera CameraRig { get; private set; }
        public Camera Camera { get; private set; }
        public StudioStage Stage { get; private set; }
        public BoneHandles Handles { get; private set; }
        public TransformGizmo Gizmo { get; private set; }
        /// <summary>ビューポートの床の格子（撮影には写らない）</summary>
        public GridGuide Grid { get; private set; }
        public CaptureService Capture { get; private set; }
        public StudioUI UI { get; private set; }
        public UndoStack History { get; private set; }
        /// <summary>追加したライト・ステージの物体</summary>
        public SceneObjects Objects { get; private set; }
        public SceneObjectMarkers Markers { get; private set; }
        public SnapDots SnapDots { get; private set; }
        /// <summary>ライトタブを開いている間の、メイン・補助ライトの向きの目印</summary>
        public StageLightGuides LightGuides { get; private set; }
        /// <summary>選んでいる物体（ボーンの選択とはどちらか一方）</summary>
        public SceneObject SelectedObject { get; private set; }
        /// <summary>モデル全体を選んでいる（ワークスペースのモデルの行）。G/R で丸ごと動かす</summary>
        public bool ModelSelected { get; private set; }

        public StudioModel Model { get; private set; }
        public HumanBodyBones? Selected { get; private set; }
        public GizmoMode Mode { get; private set; } = GizmoMode.Move;
        public bool PinFeet = true;
        /// <summary>腰や背骨を動かしても、手首の位置と向きをそのままにする（手を机や壁についたポーズ用）</summary>
        public bool PinHands;
        public bool Loading { get; private set; }
        /// <summary>ポーズを読み込むとき当てはめる部分（ライブラリ・ファイル・ドロップ共通）</summary>
        public StudioModel.ApplyParts PoseParts = StudioModel.ApplyParts.All;

        /// <summary>モデルの差し替え</summary>
        public event Action ModelChanged;
        /// <summary>選択ボーンの変更</summary>
        public event Action SelectionChanged;
        /// <summary>姿勢・表情が UI 以外（ギズモ・元に戻す・プリセットなど）で変わった</summary>
        public event Action PoseChanged;
        public event Action<string> Status;

        // ドラッグの状態
        enum Drag
        {
            None,
            Gizmo,
            Orbit,
            Pan,
            ClickEmpty,
            /// <summary>IK モードで関節を押したところ。少し動かすとその関節を画面に平行に動かす</summary>
            PressBone,
            /// <summary>Ctrl+中ドラッグのズーム</summary>
            Zoom,
            /// <summary>ライトタブの、メイン・補助ライトの玉をドラッグして向きを変える</summary>
            LightGuide,
            /// <summary>吸着した直後。ボタンを離すまで何もしない</summary>
            Snapped,
        }

        Drag drag;
        SceneObject hoveredObject;
        /// <summary>カーソルの下のライトの目印（0 メイン、1 補助、-1 なし）</summary>
        int hoveredGuide = -1;
        int draggingGuide = -1;
        /// <summary>選んでいない物体の上で押したところ。動かさずに離すとその物体を選ぶ</summary>
        SceneObject pressedObject;
        Vector3 swivelPrevious;
        /// <summary>UI の上で押したときのカーソル。離すまでそのまま（スライダーや境目のドラッグ中）</summary>
        CursorKind? uiPressCursor;
        Vector2 dragStartMouse;
        Quaternion dragStartRotation;
        Vector3 dragStartPosition;
        readonly Dictionary<HumanBodyBones, (Vector3 pos, Quaternion rot)> pinned = new Dictionary<HumanBodyBones, (Vector3, Quaternion)>();

        string pendingDropModel;
        string defaultStageJson;
        /// <summary>自動テスト中（ユーザーの「最近開いたファイル」などを書き換えない）</summary>
        bool isAutoTest;

        void Awake()
        {
            Instance = this;
            Application.targetFrameRate = 60;
            QualitySettings.vSyncCount = 1;

            var camGo = new GameObject("Studio Camera");
            Camera = camGo.AddComponent<Camera>();
            Camera.nearClipPlane = 0.02f;
            Camera.farClipPlane = 200f;
            Camera.fieldOfView = 28f;
            Camera.clearFlags = CameraClearFlags.SolidColor;
            Camera.backgroundColor = new Color(0.12f, 0.12f, 0.14f, 1f);
            camGo.tag = "MainCamera";
            CameraRig = camGo.AddComponent<OrbitCamera>();
            CameraRig.Set(new Vector3(0, 0.9f, 0), 180f, 4f, 4.2f);

            Stage = new GameObject("Stage").AddComponent<StudioStage>();
            Stage.Initialize(Camera);
            // 「新しいシーン」で戻す、ライト・背景の初期値
            defaultStageJson = JsonUtility.ToJson(Stage);
            Objects = new SceneObjects(new GameObject("Objects").transform);
            History = new UndoStack(CaptureState, RestoreState);

            var overlay = new GameObject("Overlay");
            Handles = overlay.AddComponent<BoneHandles>();
            Handles.Initialize(Camera);
            Gizmo = new GameObject("Gizmo").AddComponent<TransformGizmo>();
            Gizmo.Initialize(Camera);
            Grid = overlay.AddComponent<GridGuide>();
            Grid.Initialize(() => Stage.FloorHeight);
            Markers = overlay.AddComponent<SceneObjectMarkers>();
            Markers.Initialize(Camera, Objects);
            SnapDots = overlay.AddComponent<SnapDots>();
            SnapDots.Initialize();
            LightGuides = overlay.AddComponent<StageLightGuides>();
            LightGuides.Initialize(Camera, Stage,
                () => Model != null ? Model.GetBounds().center : new Vector3(0f, 0.9f, 0f),
                () => Model != null ? Mathf.Max(0.8f, Model.GetBounds().size.y * 0.75f) : 1.2f);

            Capture = new CaptureService(Camera, Stage);

            var es = new GameObject("EventSystem");
            es.AddComponent<EventSystem>();
            es.AddComponent<InputSystemUIInputModule>();

            UI = new GameObject("UI").AddComponent<StudioUI>();
            UI.Initialize(this);

            // 保存していないシーンの変更があれば、閉じる前にたずねる（自動テスト中はそのまま終わる）
            Application.wantsToQuit += () => isAutoTest || ConfirmQuit();
            FileDrop.Install();
            CursorControl.Install();
        }

        void Start()
        {
            var args = Environment.GetCommandLineArgs();
            for (var i = 0; i < args.Length; i++)
            {
                if (args[i] == "-autotest" && i + 2 < args.Length)
                {
                    isAutoTest = true;
                    StartCoroutine(AutoTest.Run(this, args[i + 1], args[i + 2]));
                    return;
                }
                if (args[i].EndsWith(".vrm", StringComparison.OrdinalIgnoreCase) && File.Exists(args[i]))
                {
                    _ = LoadModel(args[i]);
                }
            }
            LoadViewPrefs();
            SetStatus("VRM ファイルを開くか、ウィンドウにドラッグ＆ドロップしてください");
            // 前回追加したライト・物体を戻す（読み込んだら件数をステータスに出す）
            LoadWorkspace();
        }

        /// <summary>終了する前（モデルなどが消される前）に、追加した物体・ライトの設定と、前回の続きを残す</summary>
        void OnApplicationQuit()
        {
            SaveWorkspaceIfChanged(true);
            SaveLastSessionIfChanged(true);
        }

        void OnDestroy()
        {
            FileDrop.Uninstall();
            CursorControl.Uninstall();
        }

        public void SetStatus(string message)
        {
            Status?.Invoke(message);
        }

        void NotifyPose() => PoseChanged?.Invoke();

        /// <summary>モデルがなければ案内を出して false</summary>
        bool RequireModel()
        {
            if (Model != null) return true;
            SetStatus("先に VRM を読み込んでください");
            return false;
        }

        // ================================================================ モデル

        public void OpenModelDialog()
        {
            var path = FileDialog.OpenFile("VRM ファイルを開く", FileDialog.VrmFilter, LastDirectory("vrm"));
            if (string.IsNullOrEmpty(path)) return;
            RememberDirectory("vrm", path);
            RequestLoadModel(path);
        }

        /// <summary>モデルを開く。すでにモデルがあれば、入れ替えてよいかを先に確かめる</summary>
        public void RequestLoadModel(string path)
        {
            if (Loading) return;
            if (Model == null)
            {
                _ = LoadModel(path);
                return;
            }
            UI.ShowModal("モデルを入れ替え",
                $"「{Model.DisplayName}」を「{Path.GetFileName(path)}」に入れ替えます。読み込めるモデルは 1 体だけです。取り消し履歴は消えます。",
                ("キャンセル", null),
                ("入れ替える", () => _ = LoadModel(path)),
                ("ポーズを引き継いで入れ替える", () => _ = LoadModel(path, true)));
        }

        /// <summary>確認なしで読み込む（今のモデルとは入れ替わる）。carryPose なら今のポーズを新しいモデルに引き継ぐ</summary>
        public async Task<bool> LoadModel(string path, bool carryPose = false)
        {
            if (Loading) return false;
            Loading = true;
            UI.SetLoading(true, Path.GetFileName(path));
            SetStatus($"読み込み中: {Path.GetFileName(path)}");
            try
            {
                // ポーズは別のモデルにもそのまま当てられるので、読み込む前に控えておく
                var carry = carryPose && Model != null ? Model.ToPoseData("", true) : null;
                var replaced = Model != null;
                var model = await StudioModel.LoadAsync(path);
                Model?.Dispose();
                Model = model;
                History.Clear();
                Select(null);
                Handles.SetModel(model);

                if (carry != null)
                {
                    model.ApplyPose(carry, StudioModel.ApplyParts.All);
                }
                else
                {
                    var preset = Array.Find(PoseLibrary.Presets, p => p.Name == "自然に立つ");
                    if (preset != null) ApplyPresetInternal(preset);
                }
                FrameCamera("全身");

                ModelChanged?.Invoke();
                NotifyPose();
                RememberRecent(path);
                SetStatus(!replaced ? $"{model.DisplayName} を読み込みました"
                    : carry != null ? $"{model.DisplayName} に入れ替えました（ポーズを引き継ぎ）"
                    : $"{model.DisplayName} に入れ替えました");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                SetStatus($"読み込みに失敗しました: {e.Message}");
                UI.ShowMessage("読み込みに失敗しました", e.Message);
                return false;
            }
            finally
            {
                Loading = false;
                UI.SetLoading(false, null);
            }
        }

        public void SetRootTransform(float x, float z, float yaw)
        {
            if (Model == null) return;
            History.Record("root", "モデルの配置");
            Model.Root.SetPositionAndRotation(new Vector3(x, Model.Root.position.y, z), Quaternion.Euler(0, yaw, 0));
        }

        // ================================================================ 選択とギズモ

        public void Select(HumanBodyBones? bone)
        {
            if (bone.HasValue && (Model == null || !Model.HasBone(bone.Value))) bone = null;
            if (Selected == bone && SelectedObject == null && !ModelSelected) return;
            Selected = bone;
            SelectedObject = null;
            ModelSelected = false;
            Handles.SelectedBone = bone;
            Markers.SelectedId = 0;
            History.Break();
            SelectionChanged?.Invoke();
            if (bone.HasValue)
            {
                var hint = Mode == GizmoMode.Move ? "（ドラッグ・G で移動、R で回転）" : "（R・リングで回転、Tab で IK）";
                SetStatus($"{BoneInfo.DisplayName(bone.Value)} を選択 {hint}");
            }
        }

        /// <summary>追加した物体を選ぶ（ボーンの選択は外れる）</summary>
        public void SelectObject(SceneObject o)
        {
            // 消えた物体（取り消しで作り直される前のものなど）は選ばない
            if (o != null && Objects.Find(o.Id) != o) o = null;
            if (SelectedObject == o && !Selected.HasValue && !ModelSelected) return;
            SelectedObject = o;
            Selected = null;
            ModelSelected = false;
            Handles.SelectedBone = null;
            Markers.SelectedId = o?.Id ?? 0;
            History.Break();
            SelectionChanged?.Invoke();
            if (o != null) SetStatus($"{o.Name} を選択（G: 移動{(CanRotate(o) ? "、R: 回転" : "")}{(o.IsLight ? "" : "、S: 拡大縮小")}、X: 削除）");
        }

        /// <summary>何も選んでいない状態にする</summary>
        public void DeselectAll()
        {
            if (SelectedObject != null) SelectObject(null);
            else Select(null);
        }

        /// <summary>モデル全体を選ぶ（G で移動、R で回転、Alt+G/Alt+R で戻す）</summary>
        public void SelectModel()
        {
            if (Model == null || ModelSelected) return;
            ModelSelected = true;
            Selected = null;
            SelectedObject = null;
            Handles.SelectedBone = null;
            Markers.SelectedId = 0;
            History.Break();
            SelectionChanged?.Invoke();
            SetStatus($"{Model.DisplayName} を選択（G: モデル全体を移動、R: 回転、Alt+G / Alt+R: 戻す）");
        }

        public void SetMode(GizmoMode mode)
        {
            Mode = mode;
            SelectionChanged?.Invoke();
        }

        /// <summary>
        /// IK モード: 手首・足首・腰は移動の矢印（IK）と角度のリング（FK）、手首・足首はひじ・ひざの向きのハンドルも。
        /// それ以外のボーンと FK モードはリングだけ
        /// </summary>
        void UpdateGizmo()
        {
            if (ModelSelected && Model != null)
            {
                // モデル全体は足元（ルート）に矢印とリング
                Gizmo.Visible = modal == ModalOp.None;
                Gizmo.ShowRings = true;
                Gizmo.ShowArrows = true;
                Gizmo.ShowSwivel = false;
                Gizmo.Position = Model.Root.position;
                if (drag != Drag.Gizmo)
                {
                    Gizmo.RingRotation = Model.Root.rotation;
                    Gizmo.ArrowRotation = Quaternion.identity;
                }
                return;
            }
            if (SelectedObject != null)
            {
                // 物体は常に移動の矢印と回転のリング（G/R の最中は隠す）
                var t = SelectedObject.Transform;
                Gizmo.Visible = modal == ModalOp.None;
                Gizmo.ShowRings = SelectedObject.Data.kind != SceneObjectKind.PointLight && !IsAimed(SelectedObject);
                Gizmo.ShowArrows = true;
                Gizmo.ShowSwivel = false;
                Gizmo.Position = t.position;
                if (drag != Drag.Gizmo)
                {
                    Gizmo.RingRotation = t.rotation;
                    Gizmo.ArrowRotation = Quaternion.identity;
                }
                return;
            }
            var visible = Model != null && Model.Visible && Selected.HasValue && Model.TryGetBone(Selected.Value, out _) && modal == ModalOp.None;
            Gizmo.Visible = visible;
            if (!visible) return;
            var b = Selected.Value;
            // IK モードでは、どの関節も矢印・中央の四角で動かせる（手首・足首は IK、ひじ・ひざは向き、ほかは親を回して届かせる）
            var ik = Mode == GizmoMode.Move;
            Gizmo.ShowRings = true;
            Gizmo.ShowArrows = ik;
            Gizmo.ShowSwivel = ik && BoneInfo.IsMovable(b) && TryGetChain(b, out _, out _, out _);
            var bone = Model.GetBone(b);
            Gizmo.Position = bone.position;
            if (drag != Drag.Gizmo)
            {
                Gizmo.RingRotation = bone.rotation;
                Gizmo.ArrowRotation = Model.Root.rotation;
            }
            if (Gizmo.ShowSwivel && TryGetChain(b, out var upper, out var middle, out var end))
            {
                Gizmo.SwivelJoint = middle.position;
                Gizmo.SwivelHandle = middle.position + SwivelDirection(upper, middle, end) * OverlayUtil.WorldPerPixel(Camera, middle.position) * 42f;
            }
        }

        bool TryGetChain(HumanBodyBones b, out Transform upper, out Transform middle, out Transform end)
        {
            upper = middle = end = null;
            if (Model == null || !BoneInfo.TryGetIkChain(b, out var u, out var m)) return false;
            upper = Model.GetBone(u);
            middle = Model.GetBone(m);
            end = Model.GetBone(b);
            return upper != null && middle != null && end != null;
        }

        /// <summary>ひじ・ひざが付け根と先端を結ぶ線から突き出している向き</summary>
        Vector3 SwivelDirection(Transform upper, Transform middle, Transform end)
        {
            var axis = end.position - upper.position;
            var a = upper.position;
            var onAxis = a + Vector3.Project(middle.position - a, axis);
            var dir = middle.position - onAxis;
            if (dir.sqrMagnitude < 1e-8f) dir = Vector3.ProjectOnPlane(PoleFor(Selected ?? HumanBodyBones.LeftHand), axis);
            return dir.sqrMagnitude > 1e-8f ? dir.normalized : Vector3.up;
        }

        /// <summary>付け根から先端への軸に垂直な面上で、マウスの指す点の軸からの向き（ひじ・ひざの向きのドラッグ用）</summary>
        bool SwivelVector(Vector2 mouse, Transform upper, Transform middle, Transform end, out Vector3 v)
        {
            v = default;
            var axis = (end.position - upper.position).normalized;
            var plane = new Plane(axis, middle.position);
            var ray = Camera.ScreenPointToRay(mouse);
            if (!plane.Raycast(ray, out var t)) return false;
            var hit = ray.GetPoint(t);
            v = Vector3.ProjectOnPlane(hit - upper.position, axis);
            return v.sqrMagnitude > 1e-8f;
        }

        /// <summary>軸の方向から見る視点にする（向きのギズモの軸をクリック）。dir はカメラを置く側</summary>
        public void ViewFromAxis(Vector3 dir)
        {
            var f = -dir.normalized;
            var yaw = CameraRig.Yaw;
            float pitch;
            if (Mathf.Abs(f.y) > 0.9f) pitch = f.y < 0 ? 89f : -89f;
            else
            {
                yaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
                pitch = 0f;
            }
            CameraRig.Set(CameraRig.Pivot, yaw, pitch, CameraRig.Distance);
        }

        // ================================================================ 入力

        void Update()
        {
            while (FileDrop.TryDequeue(out var files)) HandleDrop(files);
            if (pendingDropModel != null && !Loading)
            {
                var p = pendingDropModel;
                pendingDropModel = null;
                RequestLoadModel(p);
            }

            UI.UpdateViewport(Camera);
            LightGuides.Show = UI.CurrentTab == StudioUI.TabLight && UI.PanelVisible;
            HandleKeyboard();
            HandleMouse();
            Objects.UpdateAttachments(b => Model != null && Model.TryGetBone(b, out var bt) ? bt : null);
            UpdateGizmo();
            SaveWorkspaceIfChanged();
            SaveLastSessionIfChanged();
            UpdateAimedLights();
            TrackStageChanges();

            if (Model != null)
            {
                Model.ApplyLook(Camera.transform);
                Stage.SetFloorHeight(Model.Root.position.y);
            }
        }

        /// <summary>
        /// キー操作は Blender に寄せる: G/R/S で移動・回転・拡大縮小（X/Y/Z で軸、クリック・Enter で確定、右クリック・Esc で取り消し）、
        /// Alt+G/R/S で戻す、Shift+A で追加、Shift+D で複製、X・Delete で削除、H で隠す、Tab で IK/FK、テンキーで視点
        /// </summary>
        void HandleKeyboard()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            if (UI.IsModalOpen)
            {
                // ダイアログを開いた Enter（名前の欄など）で、そのまま OK にならないように
                if (UI.ModalOpenedThisFrame) return;
                if (kb.escapeKey.wasPressedThisFrame) UI.CloseModal(false);
                else if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) UI.CloseModal(true);
                return;
            }
            if (modal != ModalOp.None)
            {
                HandleModalKeys(kb);
                return;
            }
            // メニューやカメラの一覧は Esc で閉じるだけ（選択は残す）
            if (UI.IsPopupOpen && kb.escapeKey.wasPressedThisFrame)
            {
                UI.ClosePopup();
                return;
            }
            if (UI.IsTyping) return;
            if (SnapPicking && kb.escapeKey.wasPressedThisFrame)
            {
                ToggleSnapMode();
                return;
            }
            var ctrl = kb.ctrlKey.isPressed;
            var shift = kb.shiftKey.isPressed;
            var alt = kb.altKey.isPressed;

            if (ctrl)
            {
                if (shift && kb.cKey.wasPressedThisFrame) CopyCaptureToClipboard();
                else if (shift && kb.sKey.wasPressedThisFrame) SaveSceneDialog();
                else if (shift && kb.oKey.wasPressedThisFrame) OpenSceneDialog();
                else if (kb.cKey.wasPressedThisFrame) CopyBoneRotation();
                else if (kb.vKey.wasPressedThisFrame) PasteBoneRotation(shift);
                else if (!shift && kb.nKey.wasPressedThisFrame) NewScene();
                // UI の大きさ（日本語キーボードの + は ; のキー）
                else if (kb.equalsKey.wasPressedThisFrame || kb.numpadPlusKey.wasPressedThisFrame || kb.semicolonKey.wasPressedThisFrame) UI.StepUiScale(1);
                else if (kb.minusKey.wasPressedThisFrame || kb.numpadMinusKey.wasPressedThisFrame) UI.StepUiScale(-1);
                else if (kb.digit0Key.wasPressedThisFrame || kb.numpad0Key.wasPressedThisFrame) UI.SetUiScale(1f);
                else if (kb.zKey.wasPressedThisFrame)
                {
                    if (shift) Redo();
                    else Undo();
                }
                else if (kb.yKey.wasPressedThisFrame) Redo();
                else if (kb.sKey.wasPressedThisFrame) UI.FocusPoseSave();
                else if (kb.oKey.wasPressedThisFrame) OpenModelDialog();
                else if (kb.mKey.wasPressedThisFrame) Mirror();
                else if (kb.spaceKey.wasPressedThisFrame) UI.ToggleMaximizeViewport();
                else if (kb.numpad1Key.wasPressedThisFrame) ViewFromAxis(BlenderAxes.Dirs[1]);
                else if (kb.numpad3Key.wasPressedThisFrame) ViewFromAxis(-BlenderAxes.Dirs[0]);
                else if (kb.numpad7Key.wasPressedThisFrame) ViewFromAxis(-BlenderAxes.Dirs[2]);
                return;
            }
            if (alt)
            {
                if (kb.gKey.wasPressedThisFrame) ClearLocation();
                else if (kb.rKey.wasPressedThisFrame) ClearRotation();
                else if (kb.sKey.wasPressedThisFrame) ClearScale();
                else if (kb.aKey.wasPressedThisFrame) DeselectAll();
                else if (kb.hKey.wasPressedThisFrame) ShowAllObjects();
                return;
            }
            if (shift)
            {
                if (kb.aKey.wasPressedThisFrame) UI.OpenAddMenu();
                else if (kb.dKey.wasPressedThisFrame) DuplicateSelected();
                return;
            }
            if (kb.gKey.wasPressedThisFrame) BeginModal(ModalOp.Grab);
            else if (kb.rKey.wasPressedThisFrame) BeginModal(ModalOp.Rotate);
            else if (kb.sKey.wasPressedThisFrame) BeginModal(ModalOp.Scale);
            else if (kb.tabKey.wasPressedThisFrame) ToggleMode();
            else if (kb.vKey.wasPressedThisFrame) ToggleSnapMode();
            else if (kb.xKey.wasPressedThisFrame) DeleteSelected(true);
            else if (kb.deleteKey.wasPressedThisFrame) DeleteSelected(false);
            else if (kb.fKey.wasPressedThisFrame || kb.numpadPeriodKey.wasPressedThisFrame) FocusSelection();
            else if (kb.homeKey.wasPressedThisFrame) FrameAll();
            else if (kb.f2Key.wasPressedThisFrame) UI.RenameSelectedObject();
            else if (kb.f1Key.wasPressedThisFrame) UI.ShowHelp();
            else if (kb.nKey.wasPressedThisFrame) UI.SetPanelVisible(!UI.PanelVisible);
            else if (kb.hKey.wasPressedThisFrame) HideSelectedOrToggleBones();
            else if (kb.bKey.wasPressedThisFrame) UI.ToggleGuide();
            else if (kb.escapeKey.wasPressedThisFrame) DeselectAll();
            else if (kb.f12Key.wasPressedThisFrame || kb.pKey.wasPressedThisFrame) TakeCapture();
            // テンキーは Blender と同じ: 1 は -Y 側（正面）、3 は +X 側、7 は +Z 側（上）から。Ctrl で反対側
            else if (kb.numpad1Key.wasPressedThisFrame) ViewFromAxis(-BlenderAxes.Dirs[1]);
            else if (kb.numpad3Key.wasPressedThisFrame) ViewFromAxis(BlenderAxes.Dirs[0]);
            else if (kb.digit1Key.wasPressedThisFrame) FrameCamera("正面");
            else if (kb.digit2Key.wasPressedThisFrame) FrameCamera("右");
            else if (kb.digit3Key.wasPressedThisFrame) FrameCamera("左");
            else if (kb.digit4Key.wasPressedThisFrame) FrameCamera("背面");
            else if (kb.digit5Key.wasPressedThisFrame) FrameCamera("顔");
            else if (kb.digit6Key.wasPressedThisFrame) FrameCamera("全身");
            else if (kb.numpad7Key.wasPressedThisFrame) ViewFromAxis(BlenderAxes.Dirs[2]);
        }

        public void ToggleMode()
        {
            SetMode(Mode == GizmoMode.Move ? GizmoMode.Rotate : GizmoMode.Move);
            SetStatus(Mode == GizmoMode.Move ? "IK モード: 関節をドラッグして動かせます" : "FK モード: ボーンを回転だけで動かします");
        }

        /// <summary>表示の設定（ボーン・指・足と手の固定・撮影範囲の枠・両側のパネル）を、次の起動でも同じにする</summary>
        bool viewPrefsLoaded;

        void LoadViewPrefs()
        {
            Handles.ShowBones = PlayerPrefs.GetInt("view.bones", 1) == 1;
            Handles.ShowFingers = PlayerPrefs.GetInt("view.fingers", 1) == 1;
            PinFeet = PlayerPrefs.GetInt("view.pinFeet", 1) == 1;
            PinHands = PlayerPrefs.GetInt("view.pinHands", 0) == 1;
            SetSnapAlignHand(PlayerPrefs.GetInt("view.snapAlignHand", 1) == 1);
            UI.ShowGuide = PlayerPrefs.GetInt("view.guide", 1) == 1;
            Grid.Visible = PlayerPrefs.GetInt("view.grid", 1) == 1;
            UI.SetOutlinerVisible(PlayerPrefs.GetInt("view.outliner", 1) == 1);
            UI.SetPanelVisible(PlayerPrefs.GetInt("view.panel", 1) == 1);
            UI.SetWorkspaceOnRight(PlayerPrefs.GetInt("view.workspaceRight", 1) == 1);
            SelectionChanged?.Invoke();
            viewPrefsLoaded = true;
        }

        public void SaveViewPrefs()
        {
            // 自動テストはユーザーの設定を書き換えない
            if (isAutoTest || UI == null || !viewPrefsLoaded) return;
            PlayerPrefs.SetInt("view.bones", Handles.ShowBones ? 1 : 0);
            PlayerPrefs.SetInt("view.fingers", Handles.ShowFingers ? 1 : 0);
            PlayerPrefs.SetInt("view.pinFeet", PinFeet ? 1 : 0);
            PlayerPrefs.SetInt("view.pinHands", PinHands ? 1 : 0);
            PlayerPrefs.SetInt("view.snapAlignHand", SnapAlignHand ? 1 : 0);
            PlayerPrefs.SetInt("view.guide", UI.ShowGuide ? 1 : 0);
            PlayerPrefs.SetInt("view.grid", Grid.Visible ? 1 : 0);
            PlayerPrefs.SetInt("view.outliner", UI.OutlinerVisible ? 1 : 0);
            PlayerPrefs.SetInt("view.panel", UI.PanelVisible ? 1 : 0);
            PlayerPrefs.SetInt("view.workspaceRight", UI.WorkspaceOnRight ? 1 : 0);
            PlayerPrefs.Save();
        }

        public void ToggleBones()
        {
            Handles.ShowBones = !Handles.ShowBones;
            SaveViewPrefs();
            SelectionChanged?.Invoke();
        }

        public void ToggleGrid()
        {
            Grid.Visible = !Grid.Visible;
            SaveViewPrefs();
            SetStatus(Grid.Visible ? "床の格子を表示しました（撮影には写りません）" : "床の格子を隠しました");
        }

        public void ToggleFingers()
        {
            Handles.ShowFingers = !Handles.ShowFingers;
            SaveViewPrefs();
            SelectionChanged?.Invoke();
        }

        public void TogglePinFeet()
        {
            PinFeet = !PinFeet;
            SaveViewPrefs();
            SelectionChanged?.Invoke();
        }

        bool snapArmed;

        void HandleMouse()
        {
            var mouse = Mouse.current;
            if (mouse == null) return;
            var pos = mouse.position.ReadValue();
            var delta = mouse.delta.ReadValue();
            var kb = Keyboard.current;
            var alt = kb != null && kb.altKey.isPressed;
            var shift = kb != null && kb.shiftKey.isPressed;
            var ctrl = kb != null && kb.ctrlKey.isPressed;

            // G/R/S の最中: マウスで動かし、左クリックで確定、右クリックで取り消し
            if (modal != ModalOp.None)
            {
                if (mouse.leftButton.wasPressedThisFrame) ConfirmModal();
                else if (mouse.rightButton.wasPressedThisFrame) CancelModal();
                else UpdateModal(pos, ctrl);
                CursorControl.Set(CursorKind.SizeAll);
                return;
            }

            var overUI = UI.IsModalOpen || UI.IsPointerOverUI(pos) || !Camera.pixelRect.Contains(pos);
            // 吸着: 手足かライト以外の物体を選んでいて、吸着モードか Ctrl を押しているとき。関節の球より面のクリックを優先する
            snapArmed = SnapPicking || (ctrl && CanSnap);
            UpdateSnapPick(pos, overUI);

            // ホバー表示（ギズモ → 関節 → ライトの印 → 物体の順）
            if (drag == Drag.None)
            {
                Gizmo.Hovered = overUI ? GizmoHandle.None : Gizmo.HitTest(pos);
                Handles.Hovered = null;
                hoveredObject = null;
                hoveredGuide = -1;
                if (!overUI && Gizmo.Hovered == GizmoHandle.None)
                {
                    hoveredGuide = PickGuide(pos);
                    if (hoveredGuide >= 0) { }
                    else if (!snapArmed && Handles.TryPick(pos, out var hb)) Handles.Hovered = hb;
                    else hoveredObject = Markers.Pick(pos) ?? Objects.Raycast(Camera.ScreenPointToRay(pos));
                }
                Markers.HoveredId = hoveredObject?.Id ?? 0;
            }

            // ボタンを押した瞬間
            if (drag == Drag.None && !overUI)
            {
                if (mouse.leftButton.wasPressedThisFrame)
                {
                    dragStartMouse = pos;
                    pressedObject = null;
                    if (alt) drag = Drag.Orbit;
                    else if (snapArmed && Gizmo.Hovered == GizmoHandle.None && (SnapSelectedAt(pos) || SnapPicking))
                    {
                        // 吸着先を選んでいる最中に面のない所を押したら、ほかの物を選ばずに、そのまま選び直してもらう
                        if (SnapPicking) SetStatus("黄色い点の出ている面をクリックしてください（Esc でやめる）");
                        drag = Drag.Snapped;
                    }
                    else if (Gizmo.Hovered != GizmoHandle.None) BeginGizmoDrag(Gizmo.Hovered, pos);
                    else if (hoveredGuide >= 0)
                    {
                        draggingGuide = hoveredGuide;
                        guideBackSide = Vector3.Dot(LightGuides.BallPosition(draggingGuide) - LightGuides.Center, Camera.transform.forward) > 0f;
                        drag = Drag.LightGuide;
                    }
                    else if (Handles.Hovered.HasValue)
                    {
                        Select(Handles.Hovered.Value);
                        // IK モードでは、どの関節もそのままつかんで動かせる
                        if (Mode == GizmoMode.Move) drag = Drag.PressBone;
                    }
                    else if (hoveredObject != null)
                    {
                        // ライト・エフェクトの印と、選んでいる物体はそのままつかんで動かせる。ほかの物体はクリックで選ぶ（ドラッグは視点の回転）
                        if (hoveredObject.HasMarker || hoveredObject == SelectedObject)
                        {
                            SelectObject(hoveredObject);
                            drag = Drag.PressBone;
                        }
                        else
                        {
                            pressedObject = hoveredObject;
                            drag = Drag.ClickEmpty;
                        }
                    }
                    else drag = Drag.ClickEmpty;
                }
                else if (mouse.rightButton.wasPressedThisFrame) drag = Drag.Orbit;
                // 中ドラッグで平行移動、Shift+中で回転、Ctrl+中でズーム（回転は右ドラッグでも可）
                else if (mouse.middleButton.wasPressedThisFrame) drag = shift ? Drag.Orbit : ctrl ? Drag.Zoom : Drag.Pan;

                var scroll = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scroll) > 0.01f)
                {
                    var steps = Mathf.Abs(scroll) >= 30f ? scroll / 120f : scroll;
                    CameraRig.Zoom(Mathf.Clamp(steps, -3f, 3f));
                }
            }

            switch (drag)
            {
                case Drag.Gizmo:
                    if (mouse.leftButton.isPressed) ContinueGizmoDrag(pos, shift);
                    else EndGizmoDrag();
                    break;
                case Drag.PressBone:
                    if (!mouse.leftButton.isPressed) drag = Drag.None;
                    else if ((pos - dragStartMouse).sqrMagnitude > 16f)
                    {
                        UpdateGizmo();
                        BeginGizmoDrag(GizmoHandle.MovePlane, dragStartMouse);
                        ContinueGizmoDrag(pos, shift);
                    }
                    break;
                case Drag.Orbit:
                    if (mouse.rightButton.isPressed || mouse.leftButton.isPressed || mouse.middleButton.isPressed) CameraRig.Orbit(delta.x * 0.3f, delta.y * 0.3f);
                    else drag = Drag.None;
                    break;
                case Drag.Pan:
                    if (mouse.middleButton.isPressed) CameraRig.Pan(delta);
                    else drag = Drag.None;
                    break;
                case Drag.LightGuide:
                    if (mouse.leftButton.isPressed) DragGuide(pos);
                    else drag = Drag.None;
                    break;
                case Drag.Zoom:
                    if (mouse.middleButton.isPressed) CameraRig.Zoom(delta.y * 0.02f);
                    else drag = Drag.None;
                    break;
                case Drag.Snapped:
                    if (!mouse.leftButton.isPressed) drag = Drag.None;
                    break;
                case Drag.ClickEmpty:
                    if (!mouse.leftButton.isPressed)
                    {
                        if (pressedObject != null) SelectObject(pressedObject);
                        else DeselectAll();
                        pressedObject = null;
                        drag = Drag.None;
                    }
                    else if ((pos - dragStartMouse).sqrMagnitude > 16f)
                    {
                        // 何もない所（や選んでいない物体）からのドラッグはカメラの回転
                        pressedObject = null;
                        drag = Drag.Orbit;
                    }
                    break;
            }

            UpdateCursor(mouse, pos, overUI);
        }

        /// <summary>押せるもの（ボタン・タブ・ボーン・ギズモ・物体）の上では指、境目では左右の矢印にする</summary>
        void UpdateCursor(Mouse mouse, Vector2 pos, bool overUI)
        {
            var anyPressed = mouse.leftButton.isPressed || mouse.rightButton.isPressed || mouse.middleButton.isPressed;
            if (!anyPressed) uiPressCursor = null;
            CursorKind kind;
            if (uiPressCursor.HasValue) kind = uiPressCursor.Value;
            else if (drag == Drag.Gizmo || drag == Drag.PressBone || drag == Drag.LightGuide) kind = CursorKind.Hand;
            else if (drag == Drag.Orbit || drag == Drag.Pan || drag == Drag.Zoom) kind = CursorKind.SizeAll;
            else if (overUI) kind = UI.CursorAt(pos);
            else if (snapArmed && Gizmo.Hovered == GizmoHandle.None) kind = CursorKind.Hand;
            else kind = Gizmo.Hovered != GizmoHandle.None || Handles.Hovered.HasValue || hoveredObject != null || hoveredGuide >= 0 ? CursorKind.Hand : CursorKind.Default;
            if (overUI && drag == Drag.None && mouse.leftButton.wasPressedThisFrame) uiPressCursor = kind;
            CursorControl.Set(kind);
        }

        /// <summary>ギズモで何をしたかの名前（取り消し履歴に出す）</summary>
        static string GizmoLabel(GizmoHandle h) =>
            TransformGizmo.IsRotate(h) ? "回転" : h == GizmoHandle.Swivel ? "ひじ・ひざの向き" : "移動";

        void BeginGizmoDrag(GizmoHandle handle, Vector2 mouse)
        {
            if (ModelSelected && Model != null)
            {
                History.Record(null, GizmoLabel(handle));
                drag = Drag.Gizmo;
                Gizmo.BeginDrag(handle, mouse);
                dragStartRotation = Model.Root.rotation;
                dragStartPosition = Model.Root.position;
                return;
            }
            if (SelectedObject != null)
            {
                History.Record(null, GizmoLabel(handle));
                drag = Drag.Gizmo;
                Gizmo.BeginDrag(handle, mouse);
                dragStartRotation = SelectedObject.Data.rotation;
                dragStartPosition = SelectedObject.Data.position;
                return;
            }
            if (Model == null || !Selected.HasValue) return;
            var bone = Model.GetBone(Selected.Value);
            History.Record(null, GizmoLabel(handle));
            drag = Drag.Gizmo;
            Gizmo.BeginDrag(handle, mouse);
            dragStartRotation = bone.rotation;
            dragStartPosition = bone.position;
            PinFeetNow();
            if (handle == GizmoHandle.Swivel && TryGetChain(Selected.Value, out var u, out var m, out var e))
            {
                if (!SwivelVector(mouse, u, m, e, out swivelPrevious)) swivelPrevious = m.position - u.position;
            }
        }

        void ContinueGizmoDrag(Vector2 mouse, bool snap)
        {
            var handle = Gizmo.Active;
            if (ModelSelected && Model != null)
            {
                if (TransformGizmo.IsRotate(handle)) Model.Root.rotation = Gizmo.DragRotation(mouse, snap) * dragStartRotation;
                else Model.Root.position = dragStartPosition + Gizmo.DragOffset(mouse);
                NotifyPose();
                return;
            }
            if (SelectedObject != null)
            {
                var d = SelectedObject.Data;
                if (TransformGizmo.IsRotate(handle)) d.rotation = Gizmo.DragRotation(mouse, snap) * dragStartRotation;
                else d.position = dragStartPosition + Gizmo.DragOffset(mouse);
                Objects.Apply(SelectedObject);
                NotifyPose();
                return;
            }
            var b = Selected.Value;
            var bone = Model.GetBone(b);
            if (TransformGizmo.IsRotate(handle))
            {
                // 角度は FK（そのボーンだけを回す）
                bone.rotation = Gizmo.DragRotation(mouse, snap) * dragStartRotation;
                SolvePins();
            }
            else if (handle == GizmoHandle.Swivel)
            {
                if (TryGetChain(b, out var u, out var m, out var e) && SwivelVector(mouse, u, m, e, out var v))
                {
                    var axis = (e.position - u.position).normalized;
                    IKSolver.Swivel(u, e, Vector3.SignedAngle(swivelPrevious, v, axis));
                    swivelPrevious = v;
                }
            }
            else
            {
                MovePoint(b, dragStartPosition + Gizmo.DragOffset(mouse));
            }
            NotifyPose();
        }

        void EndGizmoDrag()
        {
            Gizmo.EndDrag();
            drag = Drag.None;
            NotifyPose();
        }

        bool guideBackSide;

        int PickGuide(Vector2 mouse)
        {
            if (!LightGuides.Show) return -1;
            for (var i = 0; i < 2; i++)
            {
                if (!LightGuides.IsShown(i) || !OverlayUtil.ToScreen(Camera, LightGuides.BallPosition(i), out var sp)) continue;
                if (Vector2.Distance(sp, mouse) < 14f) return i;
            }
            return -1;
        }

        /// <summary>メイン・補助ライトの玉を、モデルを囲む球の上で動かして、光の来る向き（水平の角度・高さ）を決める</summary>
        public void DragGuide(Vector2 mouse)
        {
            if (draggingGuide < 0) return;
            var c = LightGuides.Center;
            var r = LightGuides.Radius;
            var ray = Camera.ScreenPointToRay(mouse);
            var oc = ray.origin - c;
            var b = Vector3.Dot(oc, ray.direction);
            var disc = b * b - (oc.sqrMagnitude - r * r);
            Vector3 hit;
            // 玉がモデルの向こう側にあるときは、球の奥側の面で動かす（逆光にもできる）
            if (disc >= 0f) hit = ray.origin + ray.direction * (-b + (guideBackSide ? 1f : -1f) * Mathf.Sqrt(disc));
            else hit = c + (ray.origin + ray.direction * -b - c).normalized * r;
            var dir = (c - hit).normalized;
            var yaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
            var pitch = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(-dir.y, -1f, 1f)) * Mathf.Rad2Deg, -10f, 90f);
            if (draggingGuide == 0)
            {
                Stage.KeyYaw = yaw;
                Stage.KeyPitch = pitch;
            }
            else
            {
                Stage.FillYaw = yaw;
                Stage.FillPitch = pitch;
            }
            Stage.Apply();
            UI.RefreshStage();
        }

        /// <summary>
        /// IK で関節を target へ動かす。手首・足首・腰はそのまま IK、ひじ・ひざは手首・足首を止めたまま向きを変え、
        /// ほかの関節は親のボーンを回して target の方へ向ける
        /// </summary>
        public void MovePoint(HumanBodyBones b, Vector3 target)
        {
            if (Model == null) return;
            if (BoneInfo.IsMovable(b))
            {
                MoveEffector(b, target);
                return;
            }
            var bone = Model.GetBone(b);
            if (bone == null) return;
            if (TryGetLimb(b, out var upperB, out var endB))
            {
                var upper = Model.GetBone(upperB);
                var end = Model.GetBone(endB);
                if (upper == null || end == null) return;
                var axis = (end.position - upper.position).normalized;
                var current = Vector3.ProjectOnPlane(bone.position - upper.position, axis);
                var wanted = Vector3.ProjectOnPlane(target - upper.position, axis);
                if (current.sqrMagnitude > 1e-8f && wanted.sqrMagnitude > 1e-8f) IKSolver.Swivel(upper, end, Vector3.SignedAngle(current, wanted, axis));
                return;
            }
            // 頭・首・胸は、背骨のつながり（首・上胸・胸・背骨）に曲がりを分けて、1 か所で折れないようにする
            if (SpineChain.Contains(b) && SolveSpine(b, bone, target))
            {
                SolvePins();
                return;
            }
            if (!Model.TryGetParent(b, out var parentB)) return;
            var parent = Model.GetBone(parentB);
            var from = bone.position - parent.position;
            var to = target - parent.position;
            if (from.sqrMagnitude < 1e-8f || to.sqrMagnitude < 1e-8f) return;
            parent.rotation = Quaternion.FromToRotation(from, to) * parent.rotation;
            SolvePins();
        }

        static readonly HashSet<HumanBodyBones> SpineChain = new HashSet<HumanBodyBones>
        {
            HumanBodyBones.Chest, HumanBodyBones.UpperChest, HumanBodyBones.Neck, HumanBodyBones.Head,
        };

        static readonly HashSet<HumanBodyBones> SpineJoints = new HashSet<HumanBodyBones>
        {
            HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest, HumanBodyBones.Neck,
        };

        /// <summary>
        /// 背骨の関節（腰より上）を最大 3 つさかのぼり、CCD で少しずつ回して end を target へ近づける。
        /// 近い関節ほど大きく曲げる。使える関節がなければ false
        /// </summary>
        bool SolveSpine(HumanBodyBones b, Transform end, Vector3 target)
        {
            var joints = new List<Transform>();
            for (var cur = b; joints.Count < 3 && Model.TryGetParent(cur, out var p) && SpineJoints.Contains(p); cur = p)
            {
                var t = Model.GetBone(p);
                if (t != null) joints.Add(t);
            }
            if (joints.Count == 0) return false;
            for (var iter = 0; iter < 6; iter++)
            {
                for (var i = 0; i < joints.Count; i++)
                {
                    var j = joints[i];
                    var from = end.position - j.position;
                    var to = target - j.position;
                    if (from.sqrMagnitude < 1e-8f || to.sqrMagnitude < 1e-8f) continue;
                    var weight = i == 0 ? 0.6f : i == 1 ? 0.35f : 0.2f;
                    j.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(from, to), weight) * j.rotation;
                }
                if ((end.position - target).sqrMagnitude < 1e-6f) break;
            }
            return true;
        }

        /// <summary>ひじ・ひざ（middle）の付け根と先端</summary>
        static bool TryGetLimb(HumanBodyBones middle, out HumanBodyBones upper, out HumanBodyBones end)
        {
            switch (middle)
            {
                case HumanBodyBones.LeftLowerArm: (upper, end) = (HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftHand); return true;
                case HumanBodyBones.RightLowerArm: (upper, end) = (HumanBodyBones.RightUpperArm, HumanBodyBones.RightHand); return true;
                case HumanBodyBones.LeftLowerLeg: (upper, end) = (HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftFoot); return true;
                case HumanBodyBones.RightLowerLeg: (upper, end) = (HumanBodyBones.RightUpperLeg, HumanBodyBones.RightFoot); return true;
                default: upper = end = middle; return false;
            }
        }

        /// <summary>腰は平行移動、手足は IK で目標位置へ</summary>
        public void MoveEffector(HumanBodyBones b, Vector3 target)
        {
            if (Model == null) return;
            if (b == HumanBodyBones.Hips)
            {
                Model.Hips.position = target;
                SolvePins();
                return;
            }
            if (!BoneInfo.TryGetIkChain(b, out var upperB, out var middleB)) return;
            var upper = Model.GetBone(upperB);
            var middle = Model.GetBone(middleB);
            var end = Model.GetBone(b);
            if (upper == null || middle == null || end == null) return;
            IKSolver.SolveTwoBone(upper, middle, end, target, PoleFor(b));
        }

        Vector3 PoleFor(HumanBodyBones b)
        {
            var root = Model.Root;
            var isArm = b == HumanBodyBones.LeftHand || b == HumanBodyBones.RightHand;
            return isArm ? root.TransformDirection(new Vector3(0, -0.4f, -1f).normalized) : root.forward;
        }

        void SolvePinnedFeet()
        {
            foreach (var kv in pinned)
            {
                if (!BoneInfo.TryGetIkChain(kv.Key, out var u, out var m)) continue;
                var upper = Model.GetBone(u);
                var middle = Model.GetBone(m);
                var foot = Model.GetBone(kv.Key);
                if (upper == null || middle == null || foot == null) continue;
                IKSolver.SolveTwoBone(upper, middle, foot, kv.Value.pos, PoleFor(kv.Key));
                foot.rotation = kv.Value.rot;
            }
        }

        // ================================================================ 編集操作

        public void Undo()
        {
            if (History.Undo(out var label))
            {
                NotifyPose();
                SetStatus(label != null ? $"元に戻しました: {label}" : "元に戻しました");
            }
        }

        public void Redo()
        {
            if (History.Redo(out var label))
            {
                NotifyPose();
                SetStatus(label != null ? $"やり直しました: {label}" : "やり直しました");
            }
        }

        public void ResetPose()
        {
            if (!RequireModel()) return;
            History.Record(null, "T ポーズに戻す");
            Model.ResetPose();
            NotifyPose();
            SetStatus("T ポーズに戻しました");
        }

        public void ResetSelectedBone()
        {
            if (Model == null || !Selected.HasValue) return;
            History.Record(null, "ボーンの角度を戻す");
            Model.ResetBone(Selected.Value);
            NotifyPose();
        }

        public void Mirror()
        {
            if (!RequireModel()) return;
            History.Record(null, "左右反転");
            Model.Mirror();
            NotifyPose();
            SetStatus("ポーズを左右反転しました");
        }

        public void CopySide(bool leftToRight)
        {
            if (!RequireModel()) return;
            History.Record(null, "左右コピー");
            Model.CopySide(leftToRight);
            NotifyPose();
            SetStatus(leftToRight ? "左半身を右半身にコピーしました" : "右半身を左半身にコピーしました");
        }

        public void GroundFeet()
        {
            if (!RequireModel()) return;
            History.Record(null, "足を床に合わせる");
            Model.GroundFeet();
            NotifyPose();
        }

        public static Vector3 SignedEuler(Quaternion q)
        {
            var e = q.eulerAngles;
            return new Vector3(Mathf.DeltaAngle(0, e.x), Mathf.DeltaAngle(0, e.y), Mathf.DeltaAngle(0, e.z));
        }

        public void SetBoneEuler(HumanBodyBones b, Vector3 euler)
        {
            if (Model == null || !Model.TryGetBone(b, out var t)) return;
            History.Record("euler:" + b, "ボーンの角度");
            PinFeetNow();
            // euler は Blender と同じ軸（Z が上）の XYZ オイラー角
            t.localRotation = BlenderAxes.FromEuler(euler);
            SolvePins();
        }

        /// <summary>
        /// 今の足首（足を固定）・手首（手を固定）の位置と向きを覚える。
        /// 選んでいるボーンが動かしている手足そのもの（付け根・ひじ・ひざ・先端）のときは、その手足は固定しない
        /// </summary>
        internal void PinFeetNow()
        {
            pinned.Clear();
            if (Model == null) return;
            var ends = new List<HumanBodyBones>();
            if (PinFeet) ends.AddRange(new[] { HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot });
            if (PinHands) ends.AddRange(new[] { HumanBodyBones.LeftHand, HumanBodyBones.RightHand });
            foreach (var f in ends)
            {
                if (Selected.HasValue && InLimb(Selected.Value, f)) continue;
                if (Model.TryGetBone(f, out var ft)) pinned[f] = (ft.position, ft.rotation);
            }
        }

        static bool InLimb(HumanBodyBones b, HumanBodyBones end) =>
            b == end || BoneInfo.TryGetIkChain(end, out var upper, out var middle) && (b == upper || b == middle);

        /// <summary>固定した手足を、覚えた位置と向きに戻す</summary>
        void SolvePins()
        {
            if (pinned.Count > 0) SolvePinnedFeet();
        }

        public void TogglePinHands()
        {
            PinHands = !PinHands;
            SaveViewPrefs();
            SelectionChanged?.Invoke();
        }

        public void ApplyPreset(PresetPose preset)
        {
            if (!RequireModel()) return;
            History.Record(null, $"ポーズ「{preset.Name}」");
            ApplyPresetInternal(preset);
            NotifyPose();
            SetStatus($"ポーズ「{preset.Name}」を適用しました");
        }

        void ApplyPresetInternal(PresetPose preset)
        {
            Model.ApplyPose(preset.Body, StudioModel.ApplyParts.Body | StudioModel.ApplyParts.Hands);
            Model.ApplyHand(true, preset.Left);
            Model.ApplyHand(false, preset.Right);
            if (preset.Ground) Model.GroundLowest();

            var scale = Model.HipsHeight / IkTarget.ReferenceHipsHeight;
            foreach (var t in preset.Targets)
            {
                var anchor = Model.GetBone(t.Anchor);
                var end = Model.GetBone(t.Effector);
                if (anchor == null || end == null) continue;
                if (t.Rotation.HasValue) end.rotation = Model.Root.rotation * t.Rotation.Value;
                MoveEffector(t.Effector, anchor.position + Model.Root.TransformDirection(t.Offset * scale));
            }
        }

        public void ApplyPoseData(PoseData data, StudioModel.ApplyParts parts)
        {
            if (Model == null) return;
            History.Record(null, "ポーズの読み込み");
            Model.ApplyPose(data, parts);
            NotifyPose();
        }

        public void ApplyHand(HandTarget target, HandParams p, string undoKey = null)
        {
            if (!RequireModel()) return;
            History.Record(undoKey, "手の形");
            if (target != HandTarget.Right) Model.ApplyHand(true, p);
            if (target != HandTarget.Left) Model.ApplyHand(false, p);
            if (undoKey == null) NotifyPose();
        }

        /// <summary>手ごとに今の値を一部だけ書き換える（両手のとき、左右で違う他の指の値を消さない）</summary>
        public void EditHand(HandTarget target, Action<HandParams> edit, string undoKey)
        {
            if (Model == null) return;
            History.Record(undoKey, "手の形");
            foreach (var left in new[] { true, false })
            {
                if (target == (left ? HandTarget.Right : HandTarget.Left)) continue;
                var p = Model.GetHand(left).Clone();
                edit(p);
                Model.ApplyHand(left, p);
            }
        }

        public void SetExpression(ExpressionKey key, float weight)
        {
            if (Model == null) return;
            History.Record("expr:" + key.Name, "表情");
            Model.SetExpression(key, weight);
        }

        public void ApplyExpressionSet((ExpressionPreset key, float weight)[] weights)
        {
            if (!RequireModel()) return;
            History.Record(null, "表情プリセット");
            Model.ResetExpressions();
            foreach (var (key, weight) in weights) Model.SetExpression(ExpressionKey.CreateFromPreset(key), weight);
            NotifyPose();
        }

        public void ResetExpressions()
        {
            if (!RequireModel()) return;
            History.Record(null, "表情のリセット");
            Model.ResetExpressions();
            NotifyPose();
        }

        public void SetLook(LookMode mode, float yaw, float pitch)
        {
            if (Model == null) return;
            History.Record("look", "視線");
            Model.LookMode = mode;
            Model.LookYaw = yaw;
            Model.LookPitch = pitch;
        }

        // ================================================================ ポーズの保存と読み込み

        public bool SavePoseToLibrary(string name, bool includeExpressions)
        {
            if (Model == null) return false;
            var data = Model.ToPoseData(name, includeExpressions);
            byte[] thumb = null;
            try
            {
                thumb = MakeThumbnail();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            var path = PoseLibrary.SaveUserPose(name, data, thumb);
            SetStatus($"ポーズ「{name}」を保存しました");
            Debug.Log("[PosingStudio] Saved pose: " + path);
            return true;
        }

        byte[] MakeThumbnail()
        {
            // 体全体が入るよう、一時的にカメラを全身に合わせて撮る
            var pivot = CameraRig.Pivot;
            var distance = CameraRig.Distance;
            var yaw = CameraRig.Yaw;
            var pitch = CameraRig.Pitch;
            var fov = Camera.fieldOfView;
            try
            {
                var bounds = Model.GetBounds();
                var size = Mathf.Max(bounds.size.y, bounds.size.x);
                CameraRig.Set(bounds.center, yaw, pitch, CameraRig.FitDistance(size) * 1.05f);
                return Capture.Thumbnail(256);
            }
            finally
            {
                Camera.fieldOfView = fov;
                CameraRig.Set(pivot, yaw, pitch, distance);
            }
        }

        public void LoadPoseFromFile(string path, StudioModel.ApplyParts parts)
        {
            if (!RequireModel()) return;
            if ((parts & StudioModel.ApplyParts.All) == 0)
            {
                SetStatus("読み込む部分が選ばれていません");
                return;
            }
            try
            {
                var data = PoseData.FromJson(File.ReadAllText(path));
                ApplyPoseData(data, parts);
                SetStatus($"ポーズ「{(string.IsNullOrEmpty(data.name) ? Path.GetFileNameWithoutExtension(path) : data.name)}」を読み込みました");
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                UI.ShowMessage("ポーズを読み込めませんでした", e.Message);
            }
        }

        public void ImportPoseDialog()
        {
            if (!RequireModel()) return;
            if ((PoseParts & StudioModel.ApplyParts.All) == 0)
            {
                SetStatus("読み込む部分が選ばれていません");
                return;
            }
            var path = FileDialog.OpenFile("ポーズを読み込む", FileDialog.PoseFilter, LastDirectory("pose"));
            if (string.IsNullOrEmpty(path)) return;
            RememberDirectory("pose", path);
            ImportPose(path);
        }

        /// <summary>ポーズファイルを「当てはめる部分」の設定で読み込む（ファイルを開く・ドロップ）</summary>
        public void ImportPose(string path) => LoadPoseFromFile(path, PoseParts);

        public void ExportPoseDialog(bool includeExpressions)
        {
            if (!RequireModel()) return;
            var path = FileDialog.SaveFile("ポーズを書き出す", FileDialog.PoseFilter, "pose.json", "json", LastDirectory("pose"));
            if (string.IsNullOrEmpty(path)) return;
            RememberDirectory("pose", path);
            File.WriteAllText(path, Model.ToPoseData(Path.GetFileNameWithoutExtension(path), includeExpressions).ToJson());
            SetStatus("ポーズを書き出しました: " + path);
        }

        // ================================================================ カメラ

        public void FrameCamera(string preset)
        {
            if (Model == null)
            {
                CameraRig.Set(new Vector3(0, 0.9f, 0), 180f, 4f, 4.2f);
                return;
            }
            var root = Model.Root;
            var baseYaw = root.eulerAngles.y + 180f;
            var bounds = Model.GetBounds();
            var head = Model.GetBone(HumanBodyBones.Head);
            switch (preset)
            {
                case "正面":
                    CameraRig.Set(bounds.center, baseYaw, 0f, CameraRig.FitDistance(bounds.size.y));
                    break;
                case "右":
                    CameraRig.Set(bounds.center, baseYaw - 90f, 0f, CameraRig.FitDistance(bounds.size.y));
                    break;
                case "左":
                    CameraRig.Set(bounds.center, baseYaw + 90f, 0f, CameraRig.FitDistance(bounds.size.y));
                    break;
                case "背面":
                    CameraRig.Set(bounds.center, baseYaw + 180f, 0f, CameraRig.FitDistance(bounds.size.y));
                    break;
                case "顔":
                    var face = head != null ? head.position + Vector3.up * 0.06f : bounds.center;
                    CameraRig.Set(face, baseYaw, 0f, CameraRig.FitDistance(0.38f));
                    break;
                case "上半身":
                    var chest = Model.GetBone(HumanBodyBones.Chest) ?? Model.Hips;
                    var top = head != null ? head.position.y + 0.15f : bounds.max.y;
                    var center = new Vector3(chest.position.x, (top + Model.Hips.position.y) * 0.5f, chest.position.z);
                    CameraRig.Set(center, baseYaw, 0f, CameraRig.FitDistance(top - Model.Hips.position.y + 0.1f));
                    break;
                case "俯瞰":
                    CameraRig.Set(bounds.center, baseYaw + 30f, 35f, CameraRig.FitDistance(bounds.size.y) * 1.1f);
                    break;
                case "あおり":
                    CameraRig.Set(bounds.center, baseYaw - 20f, -20f, CameraRig.FitDistance(bounds.size.y) * 1.05f);
                    break;
                default: // 全身
                    CameraRig.Set(bounds.center, baseYaw + 15f, 6f, CameraRig.FitDistance(bounds.size.y));
                    break;
            }
        }

        /// <summary>Home: モデルと追加した物体・ライトがすべて入るように引く（Blender と同じく、見ている向きはそのまま）</summary>
        public void FrameAll()
        {
            var has = false;
            var bounds = new Bounds();
            void Add(Bounds b)
            {
                if (!has) bounds = b;
                else bounds.Encapsulate(b);
                has = true;
            }
            if (Model != null) Add(Model.GetBounds());
            foreach (var o in Objects.Items)
            {
                if (!o.Data.visible) continue;
                // 床や壁のような大きな板は入れると引きすぎるので、ライトの位置と小さめの物体だけ
                if (o.IsLight) Add(new Bounds(o.Transform.position, Vector3.one * 0.2f));
                else if (o.IsEffect) Add(new Bounds(o.Transform.position, Vector3.one * 0.5f * o.Transform.lossyScale.x));
                else if (o.Renderer != null && o.Renderer.bounds.size.magnitude < 3f) Add(o.Renderer.bounds);
            }
            if (!has)
            {
                FrameCamera("全身");
                return;
            }
            var size = Mathf.Max(bounds.size.y, Mathf.Max(bounds.size.x, bounds.size.z));
            CameraRig.Set(bounds.center, CameraRig.Yaw, CameraRig.Pitch, CameraRig.FitDistance(size) * 1.05f);
        }

        public void FocusSelection()
        {
            if (SelectedObject != null)
            {
                CameraRig.Pivot = SelectedObject.Transform.position;
                CameraRig.Distance = Mathf.Min(CameraRig.Distance, 3f);
                CameraRig.Apply();
                return;
            }
            if (Model == null) return;
            if (Selected.HasValue && Model.TryGetBone(Selected.Value, out var t))
            {
                CameraRig.Pivot = t.position;
                CameraRig.Distance = Mathf.Min(CameraRig.Distance, BoneInfo.IsFinger(Selected.Value) ? 0.35f : 1.2f);
                CameraRig.Apply();
            }
            else
            {
                FrameCamera("全身");
            }
        }

        // ================================================================ 撮影・背景

        public string TakeCapture()
        {
            try
            {
                // シーンを開いていれば、ファイル名の頭をシーン名にする（ファイル名に使えない文字は _ に）
                var prefix = CurrentScenePath != null ? Path.GetFileNameWithoutExtension(CurrentScenePath) : "pose";
                foreach (var c in Path.GetInvalidFileNameChars()) prefix = prefix.Replace(c, '_');
                Capture.FilePrefix = string.IsNullOrWhiteSpace(prefix) ? "pose" : prefix;
                var path = Capture.Capture();
                SetStatus("撮影しました: " + path);
                UI.FlashCapture();
                return path;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                UI.ShowMessage("撮影に失敗しました", e.Message);
                return null;
            }
        }

        /// <summary>撮影と同じ設定で描いた画像を、ファイルに保存せずクリップボードへ（チャットや SNS にそのまま貼る用）</summary>
        public void CopyCaptureToClipboard()
        {
            try
            {
                var tex = Capture.RenderWithSettings();
                try
                {
                    if (ImageClipboard.Copy(tex))
                    {
                        SetStatus($"{tex.width}×{tex.height} の画像をクリップボードにコピーしました");
                        UI.FlashCapture();
                    }
                    else SetStatus("クリップボードにコピーできませんでした");
                }
                finally
                {
                    Destroy(tex);
                }
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                UI.ShowMessage("コピーに失敗しました", e.Message);
            }
        }

        public void OpenCaptureFolder()
        {
            Directory.CreateDirectory(Capture.OutputDirectory);
            System.Diagnostics.Process.Start("explorer.exe", "\"" + Capture.OutputDirectory + "\"");
        }

        public void OpenBackgroundImageDialog()
        {
            var path = FileDialog.OpenFile("背景画像を開く", FileDialog.ImageFilter, LastDirectory("image"));
            if (string.IsNullOrEmpty(path)) return;
            RememberDirectory("image", path);
            LoadBackgroundImage(path);
        }

        public void LoadBackgroundImage(string path)
        {
            try
            {
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                if (!tex.LoadImage(File.ReadAllBytes(path))) throw new Exception("画像を読み込めませんでした");
                tex.wrapMode = TextureWrapMode.Clamp;
                Stage.SetBackgroundImage(tex, path);
                UI.RefreshStage();
                SetStatus("背景画像を設定しました");
            }
            catch (Exception e)
            {
                UI.ShowMessage("背景画像を読み込めませんでした", e.Message);
            }
        }

        void HandleDrop(string[] files)
        {
            foreach (var f in files)
            {
                var ext = Path.GetExtension(f).ToLowerInvariant();
                switch (ext)
                {
                    case ".vrm":
                        RememberDirectory("vrm", f);
                        if (Loading) pendingDropModel = f;
                        else RequestLoadModel(f);
                        return;
                    case ".vpworkspace":
                        OpenWorkspace(f);
                        return;
                    case ".vpscene":
                        OpenScene(f);
                        return;
                    case ".json":
                        ImportPose(f);
                        return;
                    case ".png":
                    case ".jpg":
                    case ".jpeg":
                        LoadBackgroundImage(f);
                        return;
                    case ".fbx":
                        // FBX はまとめて落とせば全部置く
                        RememberDirectory("fbx", f);
                        foreach (var m in files)
                            if (Path.GetExtension(m).Equals(".fbx", StringComparison.OrdinalIgnoreCase)) AddModelFile(m);
                        return;
                }
            }
            SetStatus("対応していないファイルです（.vrm / .fbx / .json / .vpscene / .vpworkspace / .png / .jpg）");
        }

        // ================================================================ 最近開いたファイル

        const int RecentLimit = 8;

        /// <summary>最近開いた・保存した VRM とシーン（新しい順、存在するものだけ）</summary>
        public List<string> RecentFiles
        {
            get
            {
                var list = new List<string>();
                // 区切りは、Windows のファイル名に使えない |
                foreach (var p in PlayerPrefs.GetString("recent", "").Split('|'))
                {
                    if (!string.IsNullOrEmpty(p) && File.Exists(p)) list.Add(p);
                }
                return list;
            }
        }

        public void RememberRecent(string path)
        {
            if (string.IsNullOrEmpty(path) || isAutoTest) return;
            var list = RecentFiles;
            list.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            list.Insert(0, path);
            if (list.Count > RecentLimit) list.RemoveRange(RecentLimit, list.Count - RecentLimit);
            PlayerPrefs.SetString("recent", string.Join("|", list));
            PlayerPrefs.Save();
        }

        /// <summary>最近のファイルを開く（拡張子で VRM かシーンかを決める）</summary>
        public void OpenRecent(string path)
        {
            if (!File.Exists(path))
            {
                SetStatus("ファイルが見つかりません: " + path);
                return;
            }
            if (path.EndsWith("." + SceneExtension, StringComparison.OrdinalIgnoreCase)) OpenScene(path);
            else if (path.EndsWith("." + WorkspaceExtension, StringComparison.OrdinalIgnoreCase)) OpenWorkspace(path);
            else RequestLoadModel(path);
        }

        static string LastDirectory(string kind) => PlayerPrefs.GetString("dir." + kind, null);

        static void RememberDirectory(string kind, string path)
        {
            var dir = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(dir)) return;
            PlayerPrefs.SetString("dir." + kind, dir);
            PlayerPrefs.Save();
        }
    }
}
