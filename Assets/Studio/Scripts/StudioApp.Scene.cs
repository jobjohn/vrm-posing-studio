using System;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

namespace PosingStudio
{
    /// <summary>
    /// シーンファイル（.vpscene）: モデルの場所・ポーズ・モデルの位置・追加した物体・ライトと背景・カメラ・撮影の設定をまとめて保存して開く。
    /// 撮影のセットアップをいくつも持っておき、切り替えられるようにする
    /// </summary>
    public sealed partial class StudioApp
    {
        public const string SceneExtension = "vpscene";

        /// <summary>開いている（最後に保存した・開いた）シーンファイル。まだなければ null</summary>
        public string CurrentScenePath { get; private set; }
        int savedVersion;

        /// <summary>シーンを保存・開いてから、変更があるか</summary>
        public bool SceneDirty => CurrentScenePath != null && (History.Version != savedVersion || ViewSettingsKey() != savedViewKey);

        string savedViewKey;

        /// <summary>取り消し履歴に入らない設定（カメラと撮影の設定）も、変わったら「保存していない変更」にする</summary>
        string ViewSettingsKey() =>
            $"{CameraRig.Pivot}|{CameraRig.Yaw:F2}|{CameraRig.Pitch:F2}|{CameraRig.Distance:F3}|{CameraRig.FieldOfView:F2}|{Capture.Width}x{Capture.Height}|{Capture.Supersample}|{Capture.Transparent}|{Capture.UseViewportSize}";

        /// <summary>ウィンドウと上部バーに出す名前（シーン名と、保存していない変更の * 印）</summary>
        public string WindowTitleText => CurrentScenePath == null
            ? "VRoid Posing Studio"
            : $"{Path.GetFileNameWithoutExtension(CurrentScenePath)}{(SceneDirty ? " *" : "")} — VRoid Posing Studio";

        bool quitConfirmed;

        /// <summary>
        /// 終了してよいか。シーンに保存していない変更があれば、保存するかをたずねて false（ダイアログのボタンで改めて終了する）
        /// </summary>
        public bool ConfirmQuit()
        {
            if (quitConfirmed || !SceneDirty) return true;
            UI.ShowModal("終了",
                $"「{Path.GetFileNameWithoutExtension(CurrentScenePath)}」に保存していない変更があります。",
                ("キャンセル", null),
                ("保存せずに終了", () =>
                {
                    quitConfirmed = true;
                    Application.Quit();
                }),
                ("保存して終了", () =>
                {
                    if (!SaveScene(CurrentScenePath)) return;
                    quitConfirmed = true;
                    Application.Quit();
                }));
            return false;
        }

        void MarkSceneSaved(string path)
        {
            CurrentScenePath = path;
            savedVersion = History.Version;
            savedViewKey = ViewSettingsKey();
        }

        [Serializable]
        sealed class SceneFile
        {
            public int version = 1;
            public string modelPath;
            public string pose;
            public Vector3 rootPosition;
            public Quaternion rootRotation = Quaternion.identity;
            public string workspace;
            public Vector3 cameraPivot;
            public float cameraYaw;
            public float cameraPitch;
            public float cameraDistance;
            public float fieldOfView;
            public int captureWidth;
            public int captureHeight;
            public int supersample;
            public bool transparent;
            public bool useViewportSize;
        }

        public string SceneJson()
        {
            var f = new SceneFile
            {
                workspace = WorkspaceJson(),
                cameraPivot = CameraRig.Pivot,
                cameraYaw = CameraRig.Yaw,
                cameraPitch = CameraRig.Pitch,
                cameraDistance = CameraRig.Distance,
                fieldOfView = CameraRig.FieldOfView,
                captureWidth = Capture.Width,
                captureHeight = Capture.Height,
                supersample = Capture.Supersample,
                transparent = Capture.Transparent,
                useViewportSize = Capture.UseViewportSize,
            };
            if (Model != null)
            {
                f.modelPath = Model.SourcePath;
                f.pose = Model.ToPoseData("", true).ToJson();
                f.rootPosition = Model.Root.position;
                f.rootRotation = Model.Root.rotation;
            }
            return JsonUtility.ToJson(f, true);
        }

        /// <summary>シーンを開く。モデルが違えば読み込み直してから、ポーズ・物体・ライト・カメラ・撮影の設定を戻す</summary>
        public async Task<bool> ApplySceneJson(string json)
        {
            SceneFile f;
            try
            {
                f = JsonUtility.FromJson<SceneFile>(json);
            }
            catch (Exception)
            {
                f = null;
            }
            if (f == null || f.version < 1 || string.IsNullOrEmpty(f.workspace))
            {
                UI.ShowMessage("シーンを開けませんでした", "シーンファイルではないか、壊れています。");
                return false;
            }

            var missingModel = false;
            if (!string.IsNullOrEmpty(f.modelPath))
            {
                var same = Model != null && string.Equals(Path.GetFullPath(Model.SourcePath), Path.GetFullPath(f.modelPath), StringComparison.OrdinalIgnoreCase);
                if (!same)
                {
                    if (File.Exists(f.modelPath)) await LoadModel(f.modelPath);
                    else missingModel = true;
                }
            }
            // 取り消しで開く前に戻れるように（モデルを読み込み直したときは履歴が消えている）
            History.Record(null, "シーンを開く");
            if (Model != null && !missingModel && !string.IsNullOrEmpty(f.pose))
            {
                Model.ApplyPose(PoseData.FromJson(f.pose), StudioModel.ApplyParts.All);
                Model.Root.SetPositionAndRotation(f.rootPosition, f.rootRotation);
            }
            ApplyWorkspaceJson(f.workspace);
            DeselectAll();
            CameraRig.FieldOfView = f.fieldOfView > 1f ? f.fieldOfView : CameraRig.FieldOfView;
            CameraRig.Set(f.cameraPivot, f.cameraYaw, f.cameraPitch, f.cameraDistance > 0.01f ? f.cameraDistance : CameraRig.Distance);
            if (f.captureWidth > 0) Capture.Width = f.captureWidth;
            if (f.captureHeight > 0) Capture.Height = f.captureHeight;
            if (f.supersample > 0) Capture.Supersample = f.supersample;
            Capture.Transparent = f.transparent;
            Capture.UseViewportSize = f.useViewportSize;
            UI.RefreshStage();
            NotifyPose();
            SetStatus(missingModel
                ? $"シーンを開きました。モデル「{Path.GetFileName(f.modelPath)}」が見つからないので、ポーズは当てていません"
                : "シーンを開きました");
            return true;
        }

        // ================================================================ 前回の続き（自動で残すシーン）

        public static string LastSessionPath => Path.Combine(Application.persistentDataPath, "last." + SceneExtension);
        string savedLastSession;
        float nextLastSessionSave;

        public bool HasLastSession => File.Exists(LastSessionPath);

        /// <summary>モデルがあれば、今の状態を数秒おきに「前回の続き」として残す（終了時も）</summary>
        void SaveLastSessionIfChanged(bool now = false)
        {
            if (!persistWorkspace || Model == null || Loading) return;
            if (!now && (Time.unscaledTime < nextLastSessionSave || modal != ModalOp.None || drag != Drag.None)) return;
            nextLastSessionSave = Time.unscaledTime + 3f;
            try
            {
                var json = SceneJson();
                if (json == savedLastSession) return;
                File.WriteAllText(LastSessionPath, json);
                savedLastSession = json;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[PosingStudio] Last session save: " + e.Message);
            }
        }

        /// <summary>前回終了したときのモデル・ポーズ・ライト・カメラに戻す</summary>
        public void OpenLastSession() => ConfirmDiscard("前回の続きを開く", OpenLastSessionNow);

        void OpenLastSessionNow()
        {
            if (!HasLastSession)
            {
                SetStatus("前回の続きはありません");
                return;
            }
            try
            {
                _ = ApplySceneJson(File.ReadAllText(LastSessionPath));
            }
            catch (Exception e)
            {
                UI.ShowMessage("前回の続きを開けませんでした", e.Message);
            }
        }

        /// <summary>Ctrl+N: ライト・背景・追加した物体・カメラを初期状態にする（モデルとポーズはそのまま）。Ctrl+Z で戻せる</summary>
        public void NewScene() => ConfirmDiscard("新しいシーン", () =>
        {
            History.Record(null, "新しいシーン");
            DeselectAll();
            foreach (var o in new System.Collections.Generic.List<SceneObject>(Objects.Items)) Objects.Remove(o);
            JsonUtility.FromJsonOverwrite(defaultStageJson, Stage);
            Stage.Apply();
            lastStageJson = JsonUtility.ToJson(Stage);
            UI.RefreshStage();
            FrameCamera("全身");
            CurrentScenePath = null;
            NotifyPose();
            SetStatus("新しいシーンにしました（モデルとポーズはそのままです。Ctrl+Z で戻せます）");
        });

        public void SaveSceneDialog()
        {
            var path = FileDialog.SaveFile("シーンを保存", FileDialog.SceneFilter, "scene." + SceneExtension, SceneExtension, LastDirectory("scene"));
            if (string.IsNullOrEmpty(path)) return;
            RememberDirectory("scene", path);
            SaveScene(path);
        }

        public bool SaveScene(string path)
        {
            try
            {
                File.WriteAllText(path, SceneJson());
                MarkSceneSaved(path);
                RememberRecent(path);
                SetStatus("シーンを保存しました: " + path);
                return true;
            }
            catch (Exception e)
            {
                UI.ShowMessage("シーンを保存できませんでした", e.Message);
                return false;
            }
        }

        /// <summary>
        /// 今のシーンに保存していない変更があれば、保存するかをたずねてから proceed する（保存して続ける / 保存せずに続ける / キャンセル）
        /// </summary>
        public void ConfirmDiscard(string what, Action proceed)
        {
            if (!SceneDirty)
            {
                proceed();
                return;
            }
            UI.ShowModal(what,
                $"「{Path.GetFileNameWithoutExtension(CurrentScenePath)}」に保存していない変更があります。",
                ("キャンセル", null),
                ("保存せずに続ける", proceed),
                ("保存して続ける", () =>
                {
                    if (SaveScene(CurrentScenePath)) proceed();
                }));
        }

        public void OpenSceneDialog()
        {
            ConfirmDiscard("シーンを開く", () =>
            {
                var path = FileDialog.OpenFile("シーンを開く", FileDialog.SceneFilter, LastDirectory("scene"));
                if (string.IsNullOrEmpty(path)) return;
                RememberDirectory("scene", path);
                OpenSceneNow(path);
            });
        }

        /// <summary>シーンを開く（保存していない変更があれば先にたずねる）</summary>
        public void OpenScene(string path) => ConfirmDiscard("シーンを開く", () => OpenSceneNow(path));

        void OpenSceneNow(string path)
        {
            try
            {
                var task = ApplySceneJson(File.ReadAllText(path));
                RememberRecent(path);
                // 開き終わったら（モデルの読み込みを待って）、この時点を「保存済み」にする
                task.ContinueWith(t => { if (t.Result) MarkSceneSaved(path); }, System.Threading.Tasks.TaskScheduler.FromCurrentSynchronizationContext());
            }
            catch (Exception e)
            {
                UI.ShowMessage("シーンを開けませんでした", e.Message);
            }
        }
    }
}
