using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PosingStudio
{
    /// <summary>G/R/S のその場変形（Blender 風）と、追加した物体の操作</summary>
    public sealed partial class StudioApp
    {
        public enum ModalOp
        {
            None,
            Grab,
            Rotate,
            Scale,
        }

        static readonly string[] AxisNames = { "X", "Y", "Z" };
        static readonly Color[] AxisColors = { new Color(1f, 0.3f, 0.32f, 1f), new Color(0.45f, 0.95f, 0.35f, 1f), new Color(0.3f, 0.55f, 1f, 1f) };

        ModalOp modal;
        public ModalOp Modal => modal;
        /// <summary>G/R/S の最中の値（ビューポート左下にも出す）</summary>
        public string ModalInfo { get; private set; } = "";
        object modalCancelState;
        bool modalRecorded;
        Vector2 modalStartMouse;
        Vector2 modalPrevVector;
        float modalAngle;
        int modalAxis = -1;
        /// <summary>G/R/S の最中に打った数値（Blender と同じく、打つとマウスより優先）</summary>
        string modalNumber = "";
        bool modalLocal;
        Vector3 modalPivot;
        Vector3 modalStartPosition;
        Quaternion modalStartRotation;
        Vector3 modalStartScale;
        LineRenderer modalLine;
        Material modalLineMaterial;

        // ================================================================ 取り消し履歴の中身

        sealed class AppState
        {
            public StudioModel.Snapshot Model;
            public List<SceneObjectData> Scene;
            /// <summary>ライト・環境光・背景・床（StudioStage の公開フィールドを JSON で）</summary>
            public string Stage;
        }

        object CaptureState() => new AppState { Model = Model?.Capture(), Scene = Objects.Capture(), Stage = JsonUtility.ToJson(Stage) };

        /// <summary>最後に見たライト・背景の設定。UI で変わったら、変わる前の状態を取り消し履歴に積む</summary>
        string lastStageJson;

        /// <summary>
        /// ライト・背景・床のスライダーやプリセットは数が多いので、1 つずつ履歴に積むのではなく、
        /// 毎フレーム設定を見比べて、変わっていたら変わる前の状態を積む（スライダーを動かし続けている間は 1 回分にまとめる）
        /// </summary>
        void TrackStageChanges()
        {
            var json = JsonUtility.ToJson(Stage);
            if (lastStageJson != null && json != lastStageJson)
            {
                History.Push(new AppState { Model = Model?.Capture(), Scene = Objects.Capture(), Stage = lastStageJson }, "stage", "ライト・背景の設定");
            }
            lastStageJson = json;
        }

        void RestoreState(object state)
        {
            var s = (AppState)state;
            if (Model != null && s.Model != null) Model.Restore(s.Model);
            Objects.Restore(s.Scene);
            if (s.Stage != null)
            {
                JsonUtility.FromJsonOverwrite(s.Stage, Stage);
                Stage.Apply();
                lastStageJson = JsonUtility.ToJson(Stage);
                UI.RefreshStage();
            }
            if (SelectedObject != null)
            {
                var again = Objects.Find(SelectedObject.Id);
                if (again == null) SelectObject(null);
                else if (again != SelectedObject)
                {
                    SelectedObject = again;
                    SelectionChanged?.Invoke();
                }
            }
            NotifyPose();
        }

        // ================================================================ G/R/S

        /// <summary>G（移動）・R（回転）・S（拡大縮小）を始める。マウスで動かし、クリック・Enter で確定、右クリック・Esc で取り消し</summary>
        public void BeginModal(ModalOp op, bool record = true)
        {
            if (modal != ModalOp.None || op == ModalOp.None) return;
            var mouse = Mouse.current != null ? Mouse.current.position.ReadValue() : Camera.pixelRect.center;
            if (SelectedObject != null)
            {
                if (op == ModalOp.Scale && SelectedObject.IsLight)
                {
                    SetStatus("ライトは拡大縮小できません");
                    return;
                }
                if (op == ModalOp.Rotate && IsAimed(SelectedObject))
                {
                    SetStatus("このライトは常にモデルを向いています（設定の「常にモデルに向ける」をオフにすると回せます）");
                    return;
                }
                if (op == ModalOp.Rotate && SelectedObject.Data.kind == SceneObjectKind.PointLight)
                {
                    SetStatus("ポイントライトは全方向を照らすので、向きはありません");
                    return;
                }
                var d = SelectedObject.Data;
                modalStartPosition = d.position;
                modalStartRotation = d.rotation;
                modalStartScale = d.scale;
            }
            else if (ModelSelected && Model != null)
            {
                if (op == ModalOp.Scale)
                {
                    SetStatus("モデルの大きさは変えられません（G で移動、R で回転）");
                    return;
                }
                modalStartPosition = Model.Root.position;
                modalStartRotation = Model.Root.rotation;
            }
            else if (Model != null && Selected.HasValue && Model.TryGetBone(Selected.Value, out var t))
            {
                if (op == ModalOp.Scale)
                {
                    SetStatus("ボーンは拡大縮小できません（S は追加した物体に使えます）");
                    return;
                }
                // FK モードは回転だけ。移動できるのは体全体を動かす腰だけ（Blender のポーズモードと同じ）
                if (op == ModalOp.Grab && Mode == GizmoMode.Rotate && Selected.Value != HumanBodyBones.Hips)
                {
                    SetStatus("FK モードでは回転だけです（R で回転、Tab で IK モードにすると G で動かせます）");
                    return;
                }
                modalStartPosition = t.position;
                modalStartRotation = t.rotation;
                PinFeetNow();
            }
            else
            {
                SetStatus("先にボーンか物体を選んでください");
                return;
            }
            modalPivot = modalStartPosition;
            modalCancelState = CaptureState();
            modalRecorded = record;
            if (record) History.Record(null, op == ModalOp.Grab ? "移動" : op == ModalOp.Rotate ? "回転" : "拡大縮小");
            modal = op;
            modalStartMouse = mouse;
            modalPrevVector = mouse - PivotScreen();
            modalAngle = 0f;
            modalAxis = -1;
            modalLocal = false;
            modalNumber = "";
            drag = Drag.None;
            UpdateModal(mouse, false);
        }

        void HandleModalKeys(Keyboard kb)
        {
            var mouse = Mouse.current != null ? Mouse.current.position.ReadValue() : modalStartMouse;
            if (kb.escapeKey.wasPressedThisFrame) CancelModal();
            else if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame) ConfirmModal();
            else if (kb.xKey.wasPressedThisFrame) SetModalAxis(0, mouse);
            else if (kb.yKey.wasPressedThisFrame) SetModalAxis(1, mouse);
            else if (kb.zKey.wasPressedThisFrame) SetModalAxis(2, mouse);
            else if (TypeModalNumber(kb)) UpdateModal(mouse, false);
        }

        static readonly Key[] DigitKeys =
        {
            Key.Digit0, Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5, Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9,
            Key.Numpad0, Key.Numpad1, Key.Numpad2, Key.Numpad3, Key.Numpad4, Key.Numpad5, Key.Numpad6, Key.Numpad7, Key.Numpad8, Key.Numpad9,
        };

        /// <summary>数字・小数点・マイナス（符号の切り替え）・Backspace で数値を打つ。打ったら true</summary>
        bool TypeModalNumber(Keyboard kb)
        {
            var before = modalNumber;
            for (var i = 0; i < DigitKeys.Length; i++)
            {
                if (kb[DigitKeys[i]].wasPressedThisFrame) modalNumber += (i % 10).ToString();
            }
            if ((kb.periodKey.wasPressedThisFrame || kb.numpadPeriodKey.wasPressedThisFrame) && !modalNumber.Contains(".")) modalNumber += ".";
            if (kb.minusKey.wasPressedThisFrame || kb.numpadMinusKey.wasPressedThisFrame)
            {
                modalNumber = modalNumber.StartsWith("-") ? modalNumber.Substring(1) : "-" + modalNumber;
            }
            if (kb.backspaceKey.wasPressedThisFrame && modalNumber.Length > 0) modalNumber = modalNumber.Substring(0, modalNumber.Length - 1);
            if (modalNumber == before) return false;
            // 軸を決めずに移動量を打ったときは、Blender と同じく X 軸にする
            if (modal == ModalOp.Grab && modalAxis < 0 && modalNumber.Length > 0) modalAxis = 0;
            return true;
        }

        bool TryTypedValue(out float value)
        {
            value = 0f;
            return modalNumber.Length > 0 && modalNumber != "-" && modalNumber != "." && modalNumber != "-."
                && float.TryParse(modalNumber, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value);
        }

        /// <summary>X/Y/Z: 1 回目は全体の軸、同じキーをもう一度でローカルの軸、3 回目で軸なし</summary>
        public void SetModalAxis(int axis, Vector2 mouse)
        {
            if (modal == ModalOp.None) return;
            if (modalAxis == axis)
            {
                if (!modalLocal) modalLocal = true;
                else modalAxis = -1;
            }
            else
            {
                modalAxis = axis;
                modalLocal = false;
            }
            UpdateModal(mouse, false);
        }

        Vector2 PivotScreen() => Camera.WorldToScreenPoint(modalPivot);

        Vector3? ModalAxisWorld()
        {
            if (modalAxis < 0) return null;
            // X/Y/Z は Blender と同じ軸（Z が上、Y が奥）
            var a = BlenderAxes.Dirs[modalAxis];
            return modalLocal ? (modalStartRotation * a).normalized : a;
        }

        public void UpdateModal(Vector2 mouse, bool snap)
        {
            if (modal == ModalOp.None) return;
            var axis = ModalAxisWorld();
            var pivot = PivotScreen();
            var typed = TryTypedValue(out var number);
            var typedText = modalNumber.Length > 0 ? $"　入力: {modalNumber}" : "";
            string info;
            switch (modal)
            {
                case ModalOp.Grab when typed && axis.HasValue:
                    ApplyGrab(axis.Value * number);
                    info = $"移動 {number:0.###} m";
                    break;
                case ModalOp.Rotate when typed:
                {
                    // 打った角度は Blender と同じ右手系（軸の先から見て反時計回りが +）。軸なしは画面の奥向きで、画面上で反時計回りが +
                    var forward = Camera.transform.forward;
                    ApplyRotate(axis.HasValue ? Quaternion.AngleAxis(-number, axis.Value) : Quaternion.AngleAxis(number, forward));
                    info = $"回転 {number:0.###}°";
                    break;
                }
                case ModalOp.Scale when typed:
                    ApplyScale(Mathf.Approximately(number, 0f) ? 0.01f : number);
                    info = $"拡大縮小 ×{number:0.###}";
                    break;
                case ModalOp.Grab:
                {
                    Vector3 offset;
                    if (axis.HasValue) offset = axis.Value * (AxisParameter(axis.Value, mouse) - AxisParameter(axis.Value, modalStartMouse));
                    else
                    {
                        var plane = new Plane(-Camera.transform.forward, modalPivot);
                        offset = PlanePoint(plane, mouse) - PlanePoint(plane, modalStartMouse);
                    }
                    if (snap) offset = new Vector3(Mathf.Round(offset.x * 20f), Mathf.Round(offset.y * 20f), Mathf.Round(offset.z * 20f)) / 20f;
                    ApplyGrab(offset);
                    info = $"移動 {offset.magnitude:F3} m";
                    break;
                }
                case ModalOp.Rotate:
                {
                    // 画面上で回り込んだ角度を足していく（1 周以上も回せる）
                    var v = mouse - pivot;
                    if (v.sqrMagnitude > 9f && modalPrevVector.sqrMagnitude > 9f) modalAngle += Vector2.SignedAngle(modalPrevVector, v);
                    if (v.sqrMagnitude > 9f) modalPrevVector = v;
                    var angle = snap ? Mathf.Round(modalAngle / 5f) * 5f : modalAngle;
                    // 軸なしは画面の奥向き。軸がこちらを向いているときは向きを逆にして、マウスを回した向きに回るようにする
                    var forward = Camera.transform.forward;
                    var a = axis ?? forward;
                    var applied = axis.HasValue && Vector3.Dot(a, forward) < 0f ? -angle : angle;
                    ApplyRotate(Quaternion.AngleAxis(applied, a));
                    info = $"回転 {angle:F1}°";
                    break;
                }
                default:
                {
                    var f = (mouse - pivot).magnitude / Mathf.Max(8f, (modalStartMouse - pivot).magnitude);
                    if (snap) f = Mathf.Round(f * 10f) / 10f;
                    f = Mathf.Max(0.01f, f);
                    ApplyScale(f);
                    info = $"拡大縮小 ×{f:F2}";
                    break;
                }
            }
            var axisText = modalAxis < 0 ? "" : $"　軸: {(modalLocal ? "ローカル " : "")}{AxisNames[modalAxis]}";
            ModalInfo = $"{info}{axisText}{typedText}";
            SetStatus($"{info}{axisText}{typedText}　（クリック・Enter: 確定　右クリック・Esc: 取り消し　X/Y/Z: 軸　数字: 値を入力　Ctrl: きざみ）");
            UpdateModalLine(axis);
        }

        float AxisParameter(Vector3 axis, Vector2 mouse)
        {
            var ray = Camera.ScreenPointToRay(mouse);
            var w0 = modalPivot - ray.origin;
            var b = Vector3.Dot(axis, ray.direction);
            var denom = 1f - b * b;
            if (Mathf.Abs(denom) < 1e-4f) return 0f;
            return (b * Vector3.Dot(ray.direction, w0) - Vector3.Dot(axis, w0)) / denom;
        }

        Vector3 PlanePoint(Plane plane, Vector2 mouse)
        {
            var ray = Camera.ScreenPointToRay(mouse);
            return plane.Raycast(ray, out var t) ? ray.GetPoint(t) : modalPivot;
        }

        void ApplyGrab(Vector3 offset)
        {
            if (SelectedObject != null)
            {
                SelectedObject.Data.position = modalStartPosition + offset;
                Objects.Apply(SelectedObject);
            }
            else if (ModelSelected && Model != null)
            {
                Model.Root.position = modalStartPosition + offset;
            }
            else if (Selected.HasValue)
            {
                MovePoint(Selected.Value, modalStartPosition + offset);
            }
            NotifyPose();
        }

        void ApplyRotate(Quaternion q)
        {
            if (SelectedObject != null)
            {
                SelectedObject.Data.rotation = q * modalStartRotation;
                Objects.Apply(SelectedObject);
            }
            else if (ModelSelected && Model != null)
            {
                Model.Root.rotation = q * modalStartRotation;
            }
            else if (Selected.HasValue && Model.TryGetBone(Selected.Value, out var t))
            {
                t.rotation = q * modalStartRotation;
                SolvePins();
            }
            NotifyPose();
        }

        void ApplyScale(float f)
        {
            if (SelectedObject == null) return;
            var s = modalStartScale;
            if (modalAxis < 0) s *= f;
            else s[BlenderAxes.ScaleComponent[modalAxis]] *= f;
            SelectedObject.Data.scale = s;
            Objects.Apply(SelectedObject);
            NotifyPose();
        }

        public void ConfirmModal()
        {
            if (modal == ModalOp.None) return;
            var op = modal;
            modal = ModalOp.None;
            modalCancelState = null;
            UpdateModalLine(null);
            History.Break();
            NotifyPose();
            SetStatus(op == ModalOp.Grab ? "移動しました" : op == ModalOp.Rotate ? "回転しました" : "拡大縮小しました");
            SelectionChanged?.Invoke();
        }

        public void CancelModal()
        {
            if (modal == ModalOp.None) return;
            modal = ModalOp.None;
            RestoreState(modalCancelState);
            modalCancelState = null;
            if (modalRecorded) History.DiscardLast();
            UpdateModalLine(null);
            SetStatus("取り消しました");
            SelectionChanged?.Invoke();
        }

        /// <summary>軸を決めているあいだ、その軸を長い線で示す</summary>
        void UpdateModalLine(Vector3? axis)
        {
            if (modalLine == null)
            {
                modalLineMaterial = OverlayUtil.CreateMaterial(Color.white, false, false);
                modalLine = OverlayUtil.CreateLine("Modal Axis", transform, modalLineMaterial, false);
                modalLine.positionCount = 2;
            }
            modalLine.gameObject.SetActive(axis.HasValue);
            if (!axis.HasValue) return;
            modalLine.SetPosition(0, modalPivot - axis.Value * 50f);
            modalLine.SetPosition(1, modalPivot + axis.Value * 50f);
            modalLine.widthMultiplier = OverlayUtil.WorldPerPixel(Camera, modalPivot) * 1.5f;
            modalLineMaterial.SetColor("_Color", AxisColors[modalAxis]);
        }

        // ================================================================ ボーンの角度のコピーと貼り付け（Blender のポーズモードと同じ）

        Quaternion? copiedRotation;
        HumanBodyBones copiedBone;

        /// <summary>Ctrl+C: 選んでいるボーンの角度を覚える</summary>
        public void CopyBoneRotation()
        {
            if (Model == null || !Selected.HasValue || !Model.TryGetBone(Selected.Value, out var t)) return;
            copiedRotation = t.localRotation;
            copiedBone = Selected.Value;
            SetStatus($"{BoneInfo.DisplayName(copiedBone)} の角度をコピーしました（Ctrl+V で貼り付け、Ctrl+Shift+V で左右反転して貼り付け）");
        }

        /// <summary>Ctrl+V: 覚えた角度を選んでいるボーンへ。flipped なら左右反転して貼る（左手の角度を右手へ、など）</summary>
        public void PasteBoneRotation(bool flipped)
        {
            if (Model == null || !Selected.HasValue || !Model.TryGetBone(Selected.Value, out var t)) return;
            if (!copiedRotation.HasValue)
            {
                SetStatus("先に Ctrl+C でボーンの角度をコピーしてください");
                return;
            }
            History.Record(null, flipped ? "左右反転して貼り付け" : "角度の貼り付け");
            PinFeetNow();
            t.localRotation = flipped ? BoneInfo.MirrorRotation(copiedRotation.Value) : copiedRotation.Value;
            SolvePins();
            NotifyPose();
            SetStatus($"{BoneInfo.DisplayName(copiedBone)} の角度を{(flipped ? "左右反転して" : "")} {BoneInfo.DisplayName(Selected.Value)} に貼り付けました");
        }

        // ================================================================ 戻す（Alt+G/R/S）

        public void ClearLocation()
        {
            if (SelectedObject != null)
            {
                EditObject(SelectedObject, d => d.position = Vector3.zero, null);
                SetStatus("位置を戻しました");
            }
            else if (ModelSelected && Model != null)
            {
                History.Record(null, "モデルの位置を戻す");
                Model.Root.position = Vector3.zero;
                NotifyPose();
                SetStatus("モデルの位置を戻しました");
            }
            else if (Selected.HasValue) SetStatus("ボーンの位置は戻せません（Alt+R で角度を戻します）");
        }

        public void ClearRotation()
        {
            if (SelectedObject != null)
            {
                EditObject(SelectedObject, d => d.rotation = Quaternion.identity, null);
                SetStatus("向きを戻しました");
            }
            else if (ModelSelected && Model != null)
            {
                History.Record(null, "モデルの向きを戻す");
                Model.Root.rotation = Quaternion.identity;
                NotifyPose();
                SetStatus("モデルの向きを戻しました");
            }
            else if (Selected.HasValue)
            {
                ResetSelectedBone();
                SetStatus("ボーンの角度を戻しました");
            }
        }

        public void ClearScale()
        {
            if (SelectedObject == null || SelectedObject.IsLight) return;
            EditObject(SelectedObject, d => d.scale = Vector3.one, null);
            SetStatus("大きさを戻しました");
        }

        // ================================================================ 追加した物体

        /// <summary>物体の設定を変える（取り消し履歴に積む）。key が同じ連続の変更は 1 回分にまとめる</summary>
        public void EditObject(SceneObject o, System.Action<SceneObjectData> edit, string key)
        {
            if (o == null) return;
            var oldName = o.Data.name;
            var oldKind = o.Data.kind;
            var oldAim = o.Data.aimAtModel;
            History.Record(key, $"{o.Name} の変更");
            edit(o.Data);
            Objects.Apply(o);
            if (o.Data.name != oldName || o.Data.kind != oldKind || o.Data.aimAtModel != oldAim)
            {
                Objects.NotifyListChanged();
                // 名前はビューポート左下の表示やインスペクタの見出しにも出ているので、選択の表示も更新する
                if (o == SelectedObject) SelectionChanged?.Invoke();
            }
            NotifyPose();
        }

        public SceneObject AddObject(SceneObjectKind kind)
        {
            History.Record(null, $"{SceneObjects.KindNames[(int)kind]}の追加");
            var target = Model != null ? Model.GetBounds().center : new Vector3(0f, 0.9f, 0f);
            var o = Objects.Add(kind, target);
            SelectObject(o);
            SetStatus($"{o.Name} を追加しました（G で移動、R で回転）");
            return o;
        }

        // ================================================================ 3D モデル（FBX）を置く

        public void AddModelDialog()
        {
            var path = FileDialog.OpenFile("FBX モデルを置く", FileDialog.ModelFilter, LastDirectory("fbx"));
            if (string.IsNullOrEmpty(path)) return;
            RememberDirectory("fbx", path);
            AddModelFile(path);
        }

        /// <summary>FBX を読んでキャラクターの横の床に置く。読めなければメッセージを出して null</summary>
        public SceneObject AddModelFile(string path)
        {
            try
            {
                Objects.LoadModel(path);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[PosingStudio] FBX {path}: {e}");
                UI.ShowMessage("FBX を読み込めませんでした", e.Message);
                return null;
            }
            History.Record(null, "モデルの追加");
            var target = Model != null ? Model.GetBounds().center : new Vector3(0f, 0.9f, 0f);
            var o = Objects.AddModel(path, target);
            SelectObject(o);
            SetStatus($"{o.Name} を置きました（G で移動、R で回転、S で大きさ。V か Ctrl+クリックで体の面に吸着）");
            return o;
        }

        public void DuplicateSelected()
        {
            var o = SelectedObject;
            if (o == null)
            {
                SetStatus("複製できるのは追加した物体です");
                return;
            }
            History.Record(null, $"{o.Name} の複製");
            var copy = Objects.Duplicate(o);
            SelectObject(copy);
            // Blender と同じく、複製したらそのまま移動を始める
            BeginModal(ModalOp.Grab, false);
        }

        public void DeleteSelected(bool confirm)
        {
            var o = SelectedObject;
            if (o == null)
            {
                if (Selected.HasValue) SetStatus("ボーンは削除できません");
                else if (ModelSelected) SetStatus("モデルは削除できません（入れ替えは「ファイル」の「VRM を開く」）");
                return;
            }
            if (confirm) UI.Confirm("削除", $"「{o.Name}」を削除しますか？", () => DeleteObject(o));
            else DeleteObject(o);
        }

        public void DeleteObject(SceneObject o)
        {
            if (o == null) return;
            History.Record(null, $"{o.Name} の削除");
            if (SelectedObject == o) SelectObject(null);
            Objects.Remove(o);
            SetStatus($"{o.Name} を削除しました");
            NotifyPose();
        }

        public void SetObjectVisible(SceneObject o, bool visible)
        {
            EditObject(o, d => d.visible = visible, null);
            Objects.NotifyListChanged();
        }

        void HideSelectedOrToggleBones()
        {
            if (ModelSelected && Model != null)
            {
                Model.Visible = false;
                UI.RefreshStage();
                SetStatus($"{Model.DisplayName} を隠しました（Alt+H で表示）");
                return;
            }
            if (SelectedObject == null)
            {
                ToggleBones();
                return;
            }
            var o = SelectedObject;
            SetObjectVisible(o, false);
            SetStatus($"{o.Name} を隠しました（Alt+H ですべて表示）");
        }

        void ShowAllObjects()
        {
            if (Model != null && !Model.Visible)
            {
                Model.Visible = true;
                UI.RefreshStage();
            }
            var any = false;
            foreach (var o in Objects.Items) any |= !o.Data.visible;
            if (!any) return;
            History.Record(null, "すべて表示");
            foreach (var o in Objects.Items)
            {
                o.Data.visible = true;
                Objects.Apply(o);
            }
            Objects.NotifyListChanged();
            NotifyPose();
            SetStatus("隠した物体をすべて表示しました");
        }

        // ================================================================ 追加した物体の保存（次の起動で元に戻す）

        /// <summary>追加したライト・物体をファイルに残すか（自動テスト中はユーザーのファイルに触らない）</summary>
        bool persistWorkspace;
        string savedWorkspaceJson;
        float nextWorkspaceSave;

        public static string WorkspacePath => System.IO.Path.Combine(Application.persistentDataPath, "workspace.json");

        /// <summary>workspace.json の中身: 追加した物体と、ライト・環境光・背景・床の設定</summary>
        [System.Serializable]
        sealed class WorkspaceFile
        {
            public string objects;
            public string stage;
        }

        /// <summary>今の物体とライト・背景の設定を、workspace.json の形で</summary>
        public string WorkspaceJson() => JsonUtility.ToJson(new WorkspaceFile { objects = Objects.ToJson(), stage = JsonUtility.ToJson(Stage) });

        /// <summary>workspace.json の中身を戻す。最初の版（物体だけ）のファイルも読める。includeObjects が false なら、ライト・背景の設定だけ戻す</summary>
        public bool ApplyWorkspaceJson(string json, bool includeObjects = true)
        {
            WorkspaceFile file = null;
            try
            {
                file = JsonUtility.FromJson<WorkspaceFile>(json);
            }
            catch (System.Exception)
            {
                return false;
            }
            if (file == null || string.IsNullOrEmpty(file.objects)) return !includeObjects || Objects.LoadJson(json);
            var ok = !includeObjects || Objects.LoadJson(file.objects);
            if (!string.IsNullOrEmpty(file.stage))
            {
                // 背景画像はテクスチャそのものは残せないので、ファイルの場所から読み直す
                JsonUtility.FromJsonOverwrite(file.stage, Stage);
                var imagePath = Stage.BackgroundImagePath;
                var mode = Stage.Background;
                Stage.BackgroundImage = null;
                if (!string.IsNullOrEmpty(imagePath) && System.IO.File.Exists(imagePath))
                {
                    LoadBackgroundImage(imagePath);
                    Stage.Background = mode;
                }
                else if (mode == BackgroundMode.Image) Stage.Background = BackgroundMode.Gradient;
                Stage.Apply();
                lastStageJson = JsonUtility.ToJson(Stage);
                UI.RefreshStage();
            }
            return ok;
        }

        void LoadWorkspace()
        {
            persistWorkspace = true;
            try
            {
                if (!System.IO.File.Exists(WorkspacePath)) return;
                // 起動直後は、追加したライト・物体・エフェクトは置かない（何もない状態から始める）。前回の物体は「前回の続きを開く」で戻せる
                if (ApplyWorkspaceJson(System.IO.File.ReadAllText(WorkspacePath), false))
                {
                    SetStatus("前回のライト・背景の設定を読み込みました");
                }
                savedWorkspaceJson = WorkspaceJson();
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[PosingStudio] Workspace load: " + e.Message);
            }
        }

        /// <summary>変わっていたら保存する（数秒おき・終了時）</summary>
        void SaveWorkspaceIfChanged(bool now = false)
        {
            if (!persistWorkspace || modal != ModalOp.None && !now) return;
            if (!now && Time.unscaledTime < nextWorkspaceSave) return;
            nextWorkspaceSave = Time.unscaledTime + 2f;
            var json = WorkspaceJson();
            if (json == savedWorkspaceJson) return;
            try
            {
                System.IO.File.WriteAllText(WorkspacePath, json);
                savedWorkspaceJson = json;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[PosingStudio] Workspace save: " + e.Message);
            }
        }

        /// <summary>物体の底を床（モデルの足元の高さ）にそろえる。拡大縮小や回転の後に浮いたり沈んだりしたとき用</summary>
        public void DropToFloor(SceneObject o)
        {
            if (o == null || o.IsLight || o.Renderer == null) return;
            var floorY = Model != null ? Model.Root.position.y : 0f;
            var dy = floorY - o.Renderer.bounds.min.y;
            EditObject(o, d => d.position += Vector3.up * dy, null);
            SetStatus($"{o.Name} を床に置きました");
        }

        /// <summary>「常にモデルに向ける」をオンにしたライトを、モデルの中心へ向け直す（毎フレーム。動かしたら自動で追う）</summary>
        void UpdateAimedLights()
        {
            Vector3? center = null;
            foreach (var o in Objects.Items)
            {
                if (!o.IsLight || !o.Data.aimAtModel || o.Data.kind == SceneObjectKind.PointLight) continue;
                center ??= Model != null ? Model.GetBounds().center : new Vector3(0f, 0.9f, 0f);
                var dir = center.Value - o.Data.position;
                if (dir.sqrMagnitude < 1e-6f) continue;
                var want = Quaternion.LookRotation(dir);
                if (Quaternion.Angle(want, o.Data.rotation) < 0.01f) continue;
                o.Data.rotation = want;
                Objects.Apply(o);
            }
        }

        static bool IsAimed(SceneObject o) => o != null && o.IsLight && o.Data.aimAtModel && o.Data.kind != SceneObjectKind.PointLight;

        /// <summary>R で回せる物体か（ポイントライトと、常にモデルに向けているライトは回せない）</summary>
        public static bool CanRotate(SceneObject o) => o != null && o.Data.kind != SceneObjectKind.PointLight && !IsAimed(o);

        /// <summary>ライトをモデル（なければ原点付近）に向ける</summary>
        public void AimAtModel(SceneObject o)
        {
            if (o == null || !o.IsLight) return;
            var target = Model != null ? Model.GetBounds().center : new Vector3(0f, 0.9f, 0f);
            var dir = target - o.Data.position;
            if (dir.sqrMagnitude < 1e-6f) return;
            EditObject(o, d => d.rotation = Quaternion.LookRotation(dir), null);
        }

        // ================================================================ ボーンに付ける（手から火球を出す、など）

        /// <summary>付けられる場所（インスペクタの「付ける場所」の並び）</summary>
        public static readonly (string Label, HumanBodyBones? Bone)[] AttachTargets =
        {
            ("付けない", null),
            ("右手", HumanBodyBones.RightHand),
            ("左手", HumanBodyBones.LeftHand),
            ("頭", HumanBodyBones.Head),
            ("胸", HumanBodyBones.Chest),
            ("腰", HumanBodyBones.Hips),
            ("右足", HumanBodyBones.RightFoot),
            ("左足", HumanBodyBones.LeftFoot),
        };

        /// <summary>物体をボーンに付ける（今の場所のまま。以後ボーンが動くと一緒に動く）。null で外す</summary>
        public void AttachObject(SceneObject o, HumanBodyBones? bone)
        {
            if (o == null) return;
            if (!bone.HasValue)
            {
                if (!o.Data.IsAttached) return;
                EditObject(o, d => d.attachBone = 0, null);
                SetStatus($"{o.Name} をボーンから外しました");
                return;
            }
            if (Model == null || !Model.TryGetBone(bone.Value, out var t))
            {
                SetStatus("ボーンに付けるには、先にモデルを読み込んでください");
                return;
            }
            EditObject(o, d =>
            {
                d.attachBone = (int)bone.Value + 1;
                SceneObjects.StoreAttachOffset(d, t);
            }, null);
            o.Synced = false;
            SetStatus($"{o.Name} を{BoneInfo.DisplayName(bone.Value)}に付けました（ポーズを変えると一緒に動きます）");
        }

        /// <summary>手のひらの前に置いて手に付ける（手のひらから外へ向ける）</summary>
        public void PutInHand(SceneObject o, bool left)
        {
            if (o == null) return;
            if (Model == null || !Model.TryGetBone(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand, out _))
            {
                SetStatus("手に持たせるには、先にモデルを読み込んでください");
                return;
            }
            EditObject(o, d => PlaceInHand(d, left), null);
            o.Synced = false;
            SetStatus($"{o.Name} を{(left ? "左手" : "右手")}に持たせました（手を動かすと一緒に動きます）");
        }

        /// <summary>手のひらの前の位置・手のひらから外への向きにして、手に付ける</summary>
        void PlaceInHand(SceneObjectData d, bool left)
        {
            var hand = left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;
            if (Model == null || !Model.TryGetBone(hand, out var t)) return;
            // 中指の付け根があれば、手首からそこまでを手のひらの長さとする
            var fingers = Model.TryGetBone(left ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal, out var mp)
                ? mp.position
                : t.position + t.rotation * (left ? Vector3.left : Vector3.right) * 0.08f;
            // 正規化したボーンは T ポーズで回転なし、手のひらは下向き。なので手のひらの向きは -Y
            var palmNormal = t.rotation * Vector3.down;
            var size = Mathf.Max(0.01f, d.scale.x);
            d.position = t.position + (fingers - t.position) * 0.85f + palmNormal * (0.06f + 0.08f * size);
            d.rotation = Quaternion.FromToRotation(Vector3.up, palmNormal);
            d.attachBone = (int)hand + 1;
            SceneObjects.StoreAttachOffset(d, t);
        }

        /// <summary>エフェクトの形を変える（粒の出かたを引き直す）</summary>
        public void ReseedEffect(SceneObject o)
        {
            if (o == null || !o.IsEffect) return;
            EditObject(o, d => d.seed = SceneObjects.RandomSeed(), null);
        }

        /// <summary>メニューの「右手に火球」: 火球を追加して右手に持たせる</summary>
        public SceneObject AddFireballInHand()
        {
            if (Model == null) return AddObject(SceneObjectKind.Fireball);
            // 追加と持たせるを 1 回の取り消しにまとめる
            History.Record(null, "右手に火球");
            var o = Objects.Add(SceneObjectKind.Fireball, Model.GetBounds().center);
            PlaceInHand(o.Data, false);
            o.Synced = false;
            Objects.Apply(o);
            SelectObject(o);
            NotifyPose();
            SetStatus($"{o.Name} を右手に持たせました（手を動かすと一緒に動きます。G で位置を調整）");
            return o;
        }
    }
}
