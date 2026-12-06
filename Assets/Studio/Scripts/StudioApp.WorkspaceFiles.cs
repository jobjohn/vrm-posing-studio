using System;
using System.IO;
using UnityEngine;

namespace PosingStudio
{
    /// <summary>
    /// ワークスペースファイル（.vpworkspace）: 追加した物体・ライト・エフェクトと、環境光・背景・床の設定をまとめて保存して開く。
    /// モデルやポーズは含まないので、同じ舞台を別のモデル・ポーズで使い回せる（モデルやカメラも含めるならシーンファイル）
    /// </summary>
    public sealed partial class StudioApp
    {
        public const string WorkspaceExtension = "vpworkspace";

        /// <summary>開いている（最後に保存した・開いた）ワークスペースファイル。まだなければ null</summary>
        public string CurrentWorkspacePath
        {
            get => currentWorkspacePath;
            private set
            {
                currentWorkspacePath = value;
                UI?.Outliner?.SetFileName(value);
            }
        }
        string currentWorkspacePath;

        /// <summary>ワークスペースを空にする（物体を消し、ライト・背景を初期設定に戻す）。Ctrl+Z で戻せる</summary>
        public void NewWorkspace()
        {
            History.Record(null, "新しいワークスペース");
            DeselectAll();
            foreach (var o in new System.Collections.Generic.List<SceneObject>(Objects.Items)) Objects.Remove(o);
            JsonUtility.FromJsonOverwrite(defaultStageJson, Stage);
            Stage.Apply();
            lastStageJson = JsonUtility.ToJson(Stage);
            UI.RefreshStage();
            CurrentWorkspacePath = null;
            NotifyPose();
            SetStatus("新しいワークスペースにしました（Ctrl+Z で戻せます）");
        }

        public void OpenWorkspaceDialog()
        {
            var path = FileDialog.OpenFile("ワークスペースを開く", FileDialog.WorkspaceFilter, LastDirectory("workspace"));
            if (string.IsNullOrEmpty(path)) return;
            RememberDirectory("workspace", path);
            OpenWorkspace(path);
        }

        /// <summary>ワークスペースファイルを開いて、今の物体・ライト・背景と置き換える。Ctrl+Z で戻せる</summary>
        public bool OpenWorkspace(string path)
        {
            string json;
            try
            {
                json = File.ReadAllText(path);
            }
            catch (Exception e)
            {
                UI.ShowMessage("ワークスペースを開けませんでした", e.Message);
                return false;
            }
            if (!IsWorkspaceJson(json))
            {
                UI.ShowMessage("ワークスペースを開けませんでした", "ワークスペースファイルではないか、壊れています。");
                return false;
            }
            History.Record(null, "ワークスペースを開く");
            DeselectAll();
            if (!ApplyWorkspaceJson(json))
            {
                UI.ShowMessage("ワークスペースを開けませんでした", "ワークスペースファイルではないか、壊れています。");
                return false;
            }
            CurrentWorkspacePath = path;
            RememberRecent(path);
            NotifyPose();
            SetStatus($"ワークスペース「{Path.GetFileNameWithoutExtension(path)}」を開きました（物体 {Objects.Items.Count} 個）");
            return true;
        }

        static bool IsWorkspaceJson(string json)
        {
            try
            {
                var f = JsonUtility.FromJson<WorkspaceFile>(json);
                return f != null && !string.IsNullOrEmpty(f.objects) && !string.IsNullOrEmpty(f.stage);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>開いているワークスペースファイルに上書き保存する。まだなければ名前を付けて保存</summary>
        public void SaveWorkspace()
        {
            if (CurrentWorkspacePath == null) SaveWorkspaceDialog();
            else SaveWorkspaceFile(CurrentWorkspacePath);
        }

        public void SaveWorkspaceDialog()
        {
            var name = CurrentWorkspacePath != null ? Path.GetFileName(CurrentWorkspacePath) : "workspace." + WorkspaceExtension;
            var path = FileDialog.SaveFile("ワークスペースを保存", FileDialog.WorkspaceFilter, name, WorkspaceExtension, LastDirectory("workspace"));
            if (string.IsNullOrEmpty(path)) return;
            RememberDirectory("workspace", path);
            SaveWorkspaceFile(path);
        }

        public bool SaveWorkspaceFile(string path)
        {
            try
            {
                File.WriteAllText(path, WorkspaceJson());
                CurrentWorkspacePath = path;
                RememberRecent(path);
                SetStatus("ワークスペースを保存しました: " + path);
                return true;
            }
            catch (Exception e)
            {
                UI.ShowMessage("ワークスペースを保存できませんでした", e.Message);
                return false;
            }
        }
    }
}
