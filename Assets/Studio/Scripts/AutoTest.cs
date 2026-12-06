using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;
using MouseButton = UnityEngine.InputSystem.LowLevel.MouseButton;
using UniVRM10;

namespace PosingStudio
{
    /// <summary>
    /// 動作確認用の自動テスト。起動引数 -autotest &lt;vrm&gt; &lt;出力フォルダ&gt; で実行し、
    /// 各機能を一通り動かして画面写真・撮影画像・ログを出力フォルダに残して終了する。
    /// </summary>
    public static class AutoTest
    {
        static StringBuilder log;
        static string outDir;
        static int failures;
        static StudioApp current;

        public static IEnumerator Run(StudioApp app, string vrmPath, string output)
        {
            current = app;
            // 前回の起動で最大化したウィンドウの大きさが残っていても、同じ大きさで試す
            Screen.SetResolution(1600, 900, FullScreenMode.Windowed);
            // ほかのアプリが前面にあっても、仮想マウス・キーボードの入力を受ける
            Application.runInBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            outDir = output;
            Directory.CreateDirectory(outDir);
            log = new StringBuilder();
            failures = 0;
            yield return Frames(10);
            Log($"start {DateTime.Now} screen={Screen.width}x{Screen.height}");

            yield return Frames(10);
            yield return Shot("01_empty");

            // ---- モデルがないとき
            Check(app.UI.CurrentTab == StudioUI.TabModel, "starts on the model page when no model is loaded");
            Check(app.UI.LastSessionButtonShown == app.HasLastSession, $"the empty screen offers the last session only when there is one ({app.HasLastSession})");
            // 起動直後の画面に「最近開いたファイル」が出る（ユーザーの記録は一時的に差し替えて、すぐ戻す）
            {
                var savedRecent = PlayerPrefs.HasKey("recent") ? PlayerPrefs.GetString("recent") : null;
                PlayerPrefs.SetString("recent", vrmPath);
                var shown = app.UI.RefreshRecentForTest();
                yield return Frames(3);
                yield return Shot("01c_recent");
                if (savedRecent == null) PlayerPrefs.DeleteKey("recent");
                else PlayerPrefs.SetString("recent", savedRecent);
                app.UI.RefreshRecentForTest();
                Check(shown == 1, $"the start screen lists recent files ({shown})");
            }
            Check(app.UI.OpenButtonText == "VRM を開く", $"model panel says open before loading ({app.UI.OpenButtonText})");
            app.Mirror();
            Check(app.UI.StatusText == "先に VRM を読み込んでください", $"actions without a model say so ({app.UI.StatusText})");
            app.UI.SelectTab(StudioUI.TabParts);
            yield return Frames(5);
            yield return Shot("01b_empty_pose");
            app.UI.SelectTab(StudioUI.TabModel);

            var load = app.LoadModel(vrmPath);
            while (!load.IsCompleted) yield return null;
            Check(load.Result && app.Model != null, "load model " + Path.GetFileName(vrmPath));
            if (app.Model == null)
            {
                Finish();
                yield break;
            }
            Check(app.UI.OpenButtonText == "モデルを入れ替える…", $"model panel says replace after loading ({app.UI.OpenButtonText})");
            Check(app.UI.StatusText.EndsWith("を読み込みました"), $"status says loaded ({app.UI.StatusText})");
            var m = app.Model;
            Log($"model={m.DisplayName} bones={new List<HumanBodyBones>(m.AvailableBones).Count} expressions={m.ExpressionKeys.Count}");
            Check(app.Mode == GizmoMode.Move, "starts in IK mode");

            // クリップボード用の画像（DIB）: 下の行から BGRA、透明な所は白（クリップボード自体には触らない）
            {
                var t = new Texture2D(2, 1, TextureFormat.RGBA32, false);
                t.SetPixels32(new[] { new Color32(255, 0, 0, 255), new Color32(0, 0, 0, 0) });
                t.Apply();
                var dib = ImageClipboard.ToDib(t);
                UnityEngine.Object.Destroy(t);
                Check(dib.Length == 40 + 8 && BitConverter.ToInt32(dib, 0) == 40 && BitConverter.ToInt32(dib, 4) == 2 && BitConverter.ToInt16(dib, 14) == 32
                    && dib[40] == 0 && dib[41] == 0 && dib[42] == 255 && dib[44] == 255 && dib[45] == 255 && dib[46] == 255,
                    "clipboard image is a 32-bit DIB with transparency flattened on white");
            }

            // 色温度: 低いほど赤く、6500K はほぼ白
            {
                var candle = ColorTemperature.ToColor(1900);
                var day = ColorTemperature.ToColor(6500);
                Check(candle.r > 0.99f && candle.b < 0.35f && day.r > 0.95f && day.g > 0.9f && day.b > 0.9f, $"color temperature presets ({candle} / {day})");
            }

            // 画面の軸は Blender と同じ（右手系・Z が上・キャラクターの左が +X）
            {
                var okRound = true;
                foreach (var e in new[] { new Vector3(10, 20, 30), new Vector3(-45, 60, 170), new Vector3(90, -30, -120), new Vector3(0, 0, 0) })
                {
                    var back = BlenderAxes.ToEuler(BlenderAxes.FromEuler(e));
                    for (var k = 0; k < 3; k++) okRound &= Mathf.Abs(Mathf.DeltaAngle(back[k], e[k])) < 0.01f;
                }
                Check(okRound, "Blender euler round trip");
                var d = BlenderAxes.Dirs;
                Check(Vector3.Distance(BlenderAxes.FromEuler(new Vector3(0, 0, 90)) * d[0], d[1]) < 1e-4f
                    && Vector3.Distance(BlenderAxes.FromEuler(new Vector3(90, 0, 0)) * d[1], d[2]) < 1e-4f
                    && Vector3.Distance(BlenderAxes.FromEuler(new Vector3(0, 90, 0)) * d[2], d[0]) < 1e-4f,
                    "Blender rotations are right-handed (X->Y about Z, Y->Z about X, Z->X about Y)");
                Check(BlenderAxes.ToBlender(Vector3.up).z > 0.99f && BlenderAxes.FromBlender(BlenderAxes.ToBlender(new Vector3(1, 2, 3))) == new Vector3(1, 2, 3), "Blender Z is up");
                var lh = app.Model.GetBone(HumanBodyBones.LeftHand).position - app.Model.Root.position;
                Check(BlenderAxes.ToBlender(lh).x > 0.1f, $"character left hand is on Blender +X ({BlenderAxes.ToBlender(lh)})");
            }
            yield return Frames(30);
            yield return Shot("02_loaded");

            // ---- IK
            var hand = m.GetBone(HumanBodyBones.LeftHand);
            // 肩の前方やや下（腕を前に伸ばす位置。必ず届く距離）
            var target = m.GetBone(HumanBodyBones.LeftUpperArm).position + m.Root.TransformDirection(new Vector3(0.05f, -0.15f, 0.3f));
            var handRot = hand.rotation;
            {
                var ua = m.GetBone(HumanBodyBones.LeftUpperArm);
                var la = m.GetBone(HumanBodyBones.LeftLowerArm);
                Log($"  arm: upper={ua.position} lower={la.position} hand={hand.position} target={target} " +
                    $"lab={Vector3.Distance(ua.position, la.position):F3} lbc={Vector3.Distance(la.position, hand.position):F3} reach={Vector3.Distance(ua.position, target):F3} " +
                    $"parents: hand<-{hand.parent.name} lower<-{la.parent.name}");
            }
            app.MoveEffector(HumanBodyBones.LeftHand, target);
            var err = Vector3.Distance(hand.position, target);
            Check(err < 0.01f, $"IK left hand reaches target (error {err * 1000f:F1} mm)");
            Check(Quaternion.Angle(handRot, hand.rotation) < 0.5f, "IK keeps hand orientation");
            var foot = m.GetBone(HumanBodyBones.RightFoot);
            var ftarget = foot.position + m.Root.TransformDirection(new Vector3(0, 0.25f, 0.2f));
            app.MoveEffector(HumanBodyBones.RightFoot, ftarget);
            err = Vector3.Distance(foot.position, ftarget);
            Check(err < 0.01f, $"IK right foot reaches target (error {err * 1000f:F1} mm)");
            var elbow = m.GetBone(HumanBodyBones.LeftLowerArm);
            var shoulder = m.GetBone(HumanBodyBones.LeftUpperArm);
            var bendDir = elbow.position - (shoulder.position + hand.position) * 0.5f;
            Log($"elbow bend direction (model space) = {m.Root.InverseTransformDirection(bendDir.normalized)}");
            yield return Frames(5);
            yield return Shot("03_ik");

            // ---- 足を固定して腰を下げる
            app.ApplyPreset(PoseLibrary.Presets[2]);
            var lf = m.GetBone(HumanBodyBones.LeftFoot).position;
            app.Select(HumanBodyBones.Hips);
            app.SetMode(GizmoMode.Move);

            app.PinFeetNow();
            app.MoveEffector(HumanBodyBones.Hips, m.Hips.position + Vector3.down * 0.2f);
            err = Vector3.Distance(m.GetBone(HumanBodyBones.LeftFoot).position, lf);
            Check(err < 0.01f, $"pinned feet stay when hips move down (error {err * 1000f:F1} mm)");
            yield return Frames(5);
            yield return Shot("04_hips_move_gizmo");

            // ---- 元に戻す / やり直し
            var before = m.Capture();
            app.Mirror();
            app.Undo();
            Check(SamePose(before, m.Capture()), "undo restores pose after mirror");
            app.Redo();
            app.Undo();
            Check(SamePose(before, m.Capture()), "redo + undo round trip");

            // ---- 左右反転を 2 回で元通り
            var b2 = m.Capture();
            m.Mirror();
            m.Mirror();
            Check(SamePose(b2, m.Capture()), "mirror twice is identity");

            // ---- プリセット
            app.Select(null);
            app.Capture.Transparent = false;
            foreach (var name in new[] { "自然に立つ", "ピース", "考える", "腕組み", "腰に手", "歩く", "いすに座る", "しゃがむ", "手を振る", "ばんざい" })
            {
                var preset = Array.Find(PoseLibrary.Presets, p => p.Name == name);
                app.ApplyPreset(preset);
                app.FrameCamera("全身");
                yield return Frames(20);
                Save(app, "preset_" + name, 720, 1080, false);
            }

            // ---- 手
            app.ApplyPreset(Array.Find(PoseLibrary.Presets, p => p.Name == "自然に立つ"));
            var rh = m.GetBone(HumanBodyBones.RightHand);
            app.CameraRig.Set(rh.position, m.Root.eulerAngles.y + 90f + 180f, 10f, 0.45f);
            foreach (var (name, h) in PoseLibrary.HandPresets)
            {
                app.ApplyHand(HandTarget.Both, h);
                yield return Frames(3);
                Save(app, "hand_" + name, 600, 600, false);
            }
            app.CameraRig.Set(rh.position, m.Root.eulerAngles.y + 180f, 70f, 0.45f);
            app.ApplyHand(HandTarget.Both, PoseLibrary.HandFist);
            yield return Frames(3);
            Save(app, "hand_fist_top", 600, 600, false);

            // ---- 表情
            app.FrameCamera("顔");
            foreach (var (name, set) in new[]
                     {
                         ("happy", new[] { (ExpressionPreset.happy, 1f) }),
                         ("angry", new[] { (ExpressionPreset.angry, 1f) }),
                         ("wink", new[] { (ExpressionPreset.happy, 0.45f), (ExpressionPreset.blinkRight, 1f) }),
                         ("surprised", new[] { (ExpressionPreset.surprised, 1f), (ExpressionPreset.oh, 0.5f) }),
                     })
            {
                app.ApplyExpressionSet(set);
                yield return Frames(5);
                Save(app, "face_" + name, 600, 600, false);
            }
            app.SetLook(LookMode.Manual, 25, 10);
            yield return Frames(5);
            Save(app, "face_look_manual", 600, 600, false);
            app.SetLook(LookMode.Camera, 0, 0);
            app.ResetExpressions();

            // ---- 透過撮影
            app.ApplyPreset(Array.Find(PoseLibrary.Presets, p => p.Name == "ピース"));
            app.ApplyExpressionSet(new[] { (ExpressionPreset.happy, 1f) });
            app.FrameCamera("全身");
            yield return Frames(10);
            app.Capture.Transparent = true;
            app.Capture.Width = 1080;
            app.Capture.Height = 1350;
            app.Capture.OutputDirectory = outDir;
            var path = app.TakeCapture();
            Check(path != null && File.Exists(path), "capture writes png");
            if (path != null)
            {
                var tex = new Texture2D(2, 2);
                tex.LoadImage(File.ReadAllBytes(path));
                var corner = tex.GetPixel(2, 2);
                var centerAlpha = 0f;
                for (var y = tex.height / 3; y < tex.height * 2 / 3; y += 8) centerAlpha = Mathf.Max(centerAlpha, tex.GetPixel(tex.width / 2, y).a);
                Check(tex.width == 1080 && tex.height == 1350, $"capture size {tex.width}x{tex.height}");
                Check(corner.a < 0.01f, $"transparent background (corner alpha {corner.a:F3})");
                Check(centerAlpha > 0.9f, $"model is opaque in capture (center alpha {centerAlpha:F3})");
                File.Move(path, Path.Combine(outDir, "capture_transparent.png"));
                UnityEngine.Object.Destroy(tex);
            }
            app.Capture.Transparent = false;
            path = app.TakeCapture();
            if (path != null) File.Move(path, Path.Combine(outDir, "capture_normal.png"));

            // ---- ライト・背景
            app.Stage.Background = BackgroundMode.Solid;
            app.Stage.BackgroundBottom = new Color(0f, 0.75f, 0.2f);
            app.Stage.Floor = FloorMode.Grid;
            app.Stage.KeyYaw = 110;
            app.Stage.KeyPitch = 15;
            app.Stage.KeyColor = new Color(1f, 0.7f, 0.45f);
            app.Stage.Apply();
            app.UI.RefreshStage();
            yield return Frames(5);
            Save(app, "stage_greenback_grid", 1280, 720, false);
            app.Stage.Background = BackgroundMode.Gradient;
            app.Stage.BackgroundBottom = new Color(0.13f, 0.13f, 0.16f);
            app.Stage.Floor = FloorMode.ShadowOnly;
            app.Stage.KeyYaw = 150;
            app.Stage.KeyPitch = 40;
            app.Stage.KeyColor = new Color(1f, 0.97f, 0.92f);
            app.Stage.Apply();
            app.UI.RefreshStage();

            // ---- ポーズの保存と読み込み
            app.ApplyPreset(Array.Find(PoseLibrary.Presets, p => p.Name == "考える"));
            app.ApplyHand(HandTarget.Right, PoseLibrary.HandPoint);
            var saved = m.Capture();
            app.SavePoseToLibrary("自動テスト", true);
            var entry = PoseLibrary.ListUserPoses().Find(e => e.Name == "自動テスト");
            Check(entry != null && entry.ThumbnailPath != null, "pose saved to library with thumbnail");
            app.ResetPose();
            if (entry != null)
            {
                app.LoadPoseFromFile(entry.JsonPath, StudioModel.ApplyParts.All);
                Check(SamePose(saved, m.Capture(), false), "pose file round trip");

                // ファイルの読み込みも「当てはめる部分」の設定に従う
                app.ResetPose();
                var reset = m.Capture();
                app.PoseParts = 0;
                app.ImportPose(entry.JsonPath);
                Check(SamePose(reset, m.Capture()) && app.UI.StatusText == "読み込む部分が選ばれていません",
                    $"import with no parts selected leaves pose unchanged ({app.UI.StatusText})");
                app.PoseParts = StudioModel.ApplyParts.Body;
                app.ImportPose(entry.JsonPath);
                var bodyOnly = m.Capture();
                var finger = HumanBodyBones.RightIndexProximal;
                Check(Quaternion.Angle(bodyOnly.Rotations[HumanBodyBones.RightUpperArm], saved.Rotations[HumanBodyBones.RightUpperArm]) < 0.05f
                      && (!reset.Rotations.ContainsKey(finger) || Quaternion.Angle(bodyOnly.Rotations[finger], reset.Rotations[finger]) < 0.05f),
                    "import uses the shared parts setting (body only)");
                app.PoseParts = StudioModel.ApplyParts.All;
                if (entry.ThumbnailPath != null) File.Copy(entry.ThumbnailPath, Path.Combine(outDir, "library_thumbnail.png"), true);
                PoseLibrary.DeleteUserPose(entry);
            }

            // ---- 両手の指スライダーは、動かした指だけを両手に反映する
            app.ApplyHand(HandTarget.Left, PoseLibrary.HandFist);
            app.ApplyHand(HandTarget.Right, PoseLibrary.HandPoint);
            app.EditHand(HandTarget.Both, p => p.curl[0] = 0.2f, "test:hand");
            Check(Mathf.Approximately(m.GetHand(false).curl[1], PoseLibrary.HandPoint.curl[1])
                  && Mathf.Approximately(m.GetHand(true).curl[1], PoseLibrary.HandFist.curl[1])
                  && Mathf.Approximately(m.GetHand(true).curl[0], 0.2f) && Mathf.Approximately(m.GetHand(false).curl[0], 0.2f),
                "both-hands finger edit keeps the other fingers of each hand");
            Check(!PoseLibrary.UserPoseExists("自動テスト"), "deleted pose no longer exists");

            // ---- 画面（ギズモ・各タブ）
            app.FrameCamera("全身");
            app.Select(HumanBodyBones.RightUpperArm);
            app.SetMode(GizmoMode.Rotate);
            yield return Frames(5);
            yield return Shot("05_gizmo_rotate");
            app.Select(HumanBodyBones.LeftHand);
            app.SetMode(GizmoMode.Move);
            yield return Frames(5);
            yield return Shot("06_gizmo_move");
            app.SetMode(GizmoMode.Rotate);
            for (var i = 0; i < app.UI.TabCount; i++)
            {
                app.UI.SelectTab(i);
                yield return Frames(5);
                yield return Shot($"tab_{i}");
            }
            app.UI.SelectTab(StudioUI.TabParts);

            yield return InputTest(app);

            // ---- モデルの入れ替え（同じ VRM を開き直して、ポーズを引き継ぐ）
            app.ApplyPreset(Array.Find(PoseLibrary.Presets, p => p.Name == "考える"));
            app.ApplyHand(HandTarget.Right, PoseLibrary.HandPoint);
            app.ApplyExpressionSet(new[] { (ExpressionPreset.happy, 1f) });
            var carried = app.Model.Capture();
            var oldModel = app.Model;
            app.RequestLoadModel(vrmPath);
            yield return Frames(3);
            Check(app.UI.IsModalOpen, "opening a model while one is loaded asks before replacing");
            yield return Shot("11_replace_dialog");
            app.UI.CloseModal(false);
            yield return Frames(2);
            Check(app.Model == oldModel && !app.Loading, "cancel keeps the current model");
            var reload = app.LoadModel(vrmPath, true);
            while (!reload.IsCompleted) yield return null;
            Check(reload.Result && app.Model != oldModel && app.Model != null && SamePose(carried, app.Model.Capture()), "replace with carry-over keeps the pose");
            Check(app.UI.StatusText.Contains("入れ替えました"), $"status says replaced ({app.UI.StatusText})");
            Check(app.UI.OpenButtonText == "モデルを入れ替える…", "model panel still says replace after replacing");
            yield return Frames(5);
            yield return Shot("12_replaced");

            // UI を 130% にしても、どのページの文字も見切れないか（1600×900）
            app.UI.SetUiScale(1.3f);
            yield return Frames(5);
            for (var i = 0; i < app.UI.TabCount; i++)
            {
                app.UI.SelectTab(i);
                yield return Frames(3);
                CheckTextFit($"ui130 tab {i}");
            }
            yield return Shot("ui130");
            app.UI.ShowHelp();
            yield return Frames(3);
            CheckTextFit("ui130 help");
            yield return Shot("ui130_help");
            app.UI.CloseModal(false);
            app.UI.SetUiScale(1f);
            yield return Frames(3);

            // ほかの画面サイズでも、どのページの文字も見切れないか
            foreach (var (w, h) in new[] { (1280, 720), (2560, 1440) })
            {
                Screen.SetResolution(w, h, FullScreenMode.Windowed);
                yield return Frames(10);
                for (var i = 0; i < app.UI.TabCount; i++)
                {
                    app.UI.SelectTab(i);
                    yield return Frames(3);
                    CheckTextFit($"{w}x{h} tab {i}");
                }
                // 物体の設定ページ（ライトと形のもの、それぞれ 1 つずつ）
                var lightObj = app.Objects.Items.FirstOrDefault(o => o.IsLight);
                var shapeObj = app.Objects.Items.FirstOrDefault(o => !o.IsLight);
                foreach (var o in new[] { lightObj, shapeObj })
                {
                    if (o == null) continue;
                    app.SelectObject(o);
                    yield return Frames(3);
                    CheckTextFit($"{w}x{h} {o.Name}");
                }
                app.UI.MenuBar.OpenByTitle("ヘルプ");
                app.UI.MenuBar.Invoke("操作方法…");
                yield return Frames(3);
                CheckTextFit($"{w}x{h} help");
                app.UI.CloseModal(false);
                yield return Shot($"size_{w}x{h}");
            }
            // 小さいノート PC の画面で UI を 115% にしても見切れないか
            Screen.SetResolution(1280, 720, FullScreenMode.Windowed);
            foreach (var scale in new[] { 1.15f, 1.3f })
            {
                app.UI.SetUiScale(scale);
                yield return Frames(10);
                for (var i = 0; i < app.UI.TabCount; i++)
                {
                    app.UI.SelectTab(i);
                    yield return Frames(3);
                    CheckTextFit($"1280x720 ui{Mathf.RoundToInt(scale * 100)} tab {i}");
                }
                yield return Shot($"size_1280x720_ui{Mathf.RoundToInt(scale * 100)}");
            }
            app.UI.SetUiScale(1f);

            Finish();
        }

        // ---------------------------------------------------------------- マウス・キーボード操作（仮想デバイス）

        static Mouse mouse;
        static Keyboard keyboard;

        static IEnumerator InputTest(StudioApp app)
        {
            var m = app.Model;
            mouse = InputSystem.AddDevice<Mouse>("AutoTestMouse");
            keyboard = InputSystem.AddDevice<Keyboard>("AutoTestKeyboard");
            app.ApplyPreset(Array.Find(PoseLibrary.Presets, p => p.Name == "自然に立つ"));
            app.Select(null);
            app.SetMode(GizmoMode.Rotate);
            app.FrameCamera("正面");
            yield return Frames(5);

            // 関節をクリックして選択
            var arm = m.GetBone(HumanBodyBones.RightLowerArm);
            var p = (Vector2)app.Camera.WorldToScreenPoint(arm.position);
            yield return MouseAt(p, false);
            yield return MouseAt(p, true);
            yield return MouseAt(p, false);
            Check(app.Selected == HumanBodyBones.RightLowerArm, $"click selects bone (selected={app.Selected})");

            // 回転リングをドラッグ
            Vector2 ring = default;
            var found = false;
            for (var a = 0; a < 360 && !found; a += 5)
            {
                for (var r = 70f; r <= 100f && !found; r += 3f)
                {
                    var c = p + new Vector2(Mathf.Cos(a * Mathf.Deg2Rad), Mathf.Sin(a * Mathf.Deg2Rad)) * r;
                    var h = app.Gizmo.HitTest(c);
                    if (h >= GizmoHandle.RotateX && h <= GizmoHandle.RotateZ)
                    {
                        ring = c;
                        found = true;
                    }
                }
            }
            Check(found, "rotation ring is pickable");
            var before = arm.localRotation;
            var undoBefore = app.History.CanUndo;
            yield return MouseAt(ring, false);
            yield return MouseAt(ring, true);
            for (var i = 1; i <= 6; i++) yield return MouseAt(ring + new Vector2(10 * i, 6 * i), true);
            yield return MouseAt(ring + new Vector2(60, 36), false);
            var angle = Quaternion.Angle(before, arm.localRotation);
            Check(angle > 5f, $"dragging ring rotates bone ({angle:F1} deg)");
            Check(app.Selected == HumanBodyBones.RightLowerArm, "selection kept after gizmo drag");
            yield return Shot("07_after_ring_drag");

            // Ctrl+Z で元に戻る
            yield return Keys(Key.LeftCtrl, Key.Z);
            Check(Quaternion.Angle(before, arm.localRotation) < 0.05f, "Ctrl+Z undoes the drag");
            yield return Keys(Key.LeftCtrl, Key.Y);
            Check(Quaternion.Angle(before, arm.localRotation) > 5f, "Ctrl+Y redoes the drag");

            // W で移動モード、手首の矢印をドラッグして IK
            yield return Keys(Key.Escape);
            Check(app.Selected == null, "Esc deselects");
            var hand = m.GetBone(HumanBodyBones.RightHand);
            p = app.Camera.WorldToScreenPoint(hand.position);
            yield return MouseAt(p, false);
            yield return MouseAt(p, true);
            yield return MouseAt(p, false);
            Check(app.Selected == HumanBodyBones.RightHand, $"click selects hand (selected={app.Selected})");
            yield return Keys(Key.Tab);
            Check(app.Mode == GizmoMode.Move, "Tab switches to IK mode");
            yield return Frames(2);
            var handStart = hand.position;
            var upperStart = m.GetBone(HumanBodyBones.RightUpperArm).localRotation;
            // 中央の四角（画面に平行な移動）をつかんで上へ
            yield return MouseAt(p, false);
            Check(app.Gizmo.HitTest(p) == GizmoHandle.MovePlane, $"move handle under cursor ({app.Gizmo.HitTest(p)})");
            yield return MouseAt(p, true);
            for (var i = 1; i <= 8; i++) yield return MouseAt(p + new Vector2(-4 * i, 12 * i), true);
            yield return MouseAt(p + new Vector2(-32, 96), false);
            var moved = Vector3.Distance(handStart, hand.position);
            Check(moved > 0.05f, $"IK drag moves hand ({moved * 100f:F1} cm)");
            Check(Quaternion.Angle(upperStart, m.GetBone(HumanBodyBones.RightUpperArm).localRotation) > 3f, "IK drag rotates upper arm");
            yield return Shot("08_after_ik_drag");

            // IK モードでも、リングで手首の角度だけを変えられる（FK。手の位置は動かない）
            {
                var hp = (Vector2)app.Camera.WorldToScreenPoint(hand.position);
                var ringAt = FindHandle(app, hp, h => TransformGizmo.IsRotate(h) && h != GizmoHandle.RotateView);
                Check(ringAt.HasValue, "IK mode shows rotation rings on the hand");
                if (ringAt.HasValue)
                {
                    var pos0 = hand.position;
                    var rot0 = hand.rotation;
                    yield return DragMouse(ringAt.Value, ringAt.Value + new Vector2(50, 30));
                    Check(Quaternion.Angle(rot0, hand.rotation) > 5f && Vector3.Distance(pos0, hand.position) < 0.001f,
                        $"ring in IK mode rotates the hand in place ({Quaternion.Angle(rot0, hand.rotation):F1} deg, moved {Vector3.Distance(pos0, hand.position) * 1000f:F2} mm)");
                }

                // ピンクの丸でひじの向きを変える（手の位置はそのまま）
                yield return Frames(2);
                Check(app.Gizmo.ShowSwivel, "IK mode shows the elbow direction handle");
                var elbowT = m.GetBone(HumanBodyBones.RightLowerArm);
                var sw = (Vector2)app.Camera.WorldToScreenPoint(app.Gizmo.SwivelHandle);
                Check(app.Gizmo.HitTest(sw) == GizmoHandle.Swivel, $"elbow handle is pickable ({app.Gizmo.HitTest(sw)})");
                var elbow0 = elbowT.position;
                var hand0 = hand.position;
                yield return DragMouse(sw, sw + new Vector2(0, 60));
                Check(Vector3.Distance(elbow0, elbowT.position) > 0.01f && Vector3.Distance(hand0, hand.position) < 0.002f,
                    $"elbow handle swivels the arm (elbow moved {Vector3.Distance(elbow0, elbowT.position) * 100f:F1} cm, hand {Vector3.Distance(hand0, hand.position) * 1000f:F2} mm)");
                yield return Shot("08b_after_swivel");
            }

            // IK モードでは関節をそのままつかんでドラッグできる
            yield return Keys(Key.Escape);
            {
                var lf = m.GetBone(HumanBodyBones.LeftFoot);
                var fp = (Vector2)app.Camera.WorldToScreenPoint(lf.position);
                var f0 = lf.position;
                yield return DragMouse(fp, fp + new Vector2(0, 50));
                Check(app.Selected == HumanBodyBones.LeftFoot && Vector3.Distance(f0, lf.position) > 0.03f,
                    $"dragging a joint in IK mode selects and moves it ({Vector3.Distance(f0, lf.position) * 100f:F1} cm)");
            }
            yield return Keys(Key.Tab);
            Check(app.Mode == GizmoMode.Rotate, "Tab switches to FK mode");

            // 何もない所の右ドラッグでカメラが回る
            var yaw = app.CameraRig.Yaw;
            var empty = new Vector2(app.Camera.pixelRect.xMax - 60, app.Camera.pixelRect.center.y);
            // 前の操作のボタンを確実に離してから押す（押した瞬間を取りこぼすとドラッグが始まらない）
            InputSystem.QueueStateEvent(mouse, new MouseState { position = empty });
            yield return Frames(2);
            InputSystem.QueueStateEvent(mouse, new MouseState { position = empty }.WithButton(MouseButton.Right));
            yield return Frames(2);
            for (var i = 0; i < 5; i++)
            {
                InputSystem.QueueStateEvent(mouse, new MouseState { position = empty, delta = new Vector2(20, 0) }.WithButton(MouseButton.Right));
                yield return Frames(2);
            }
            InputSystem.QueueStateEvent(mouse, new MouseState { position = empty });
            yield return Frames(2);
            Check(Mathf.Abs(Mathf.DeltaAngle(yaw, app.CameraRig.Yaw)) > 5f, $"right drag orbits camera ({Mathf.DeltaAngle(yaw, app.CameraRig.Yaw):F1} deg)");

            // 何もない所をクリックで選択解除
            yield return MouseAt(empty, true);
            yield return MouseAt(empty, false);
            Check(app.Selected == null, "click on empty space deselects");

            // ワークスペース: オブジェクトの一覧。選ぶとインスペクタが切り替わり、ボーンを選んでいる間はモデルの行が選ばれる
            Check(app.UI.Outliner.ItemCount == 7, $"workspace lists the objects without bones ({app.UI.Outliner.ItemCount})");
            app.UI.Outliner.SelectForTest(OutlinerView.Kind.KeyLight);
            yield return Frames(2);
            Check(app.UI.CurrentTab == StudioUI.TabLight, "selecting a light in the workspace opens the light inspector");
            // インスペクタ: ポーズのボーン一覧から選ぶ
            app.UI.SelectTab(StudioUI.TabParts);
            yield return Frames(2);
            var chip = app.UI.BoneButton(HumanBodyBones.LeftLowerLeg);
            Check(chip != null && chip.enabledInHierarchy, "inspector has a button for the left knee");
            if (chip != null)
            {
                using (var ev = NavigationSubmitEvent.GetPooled())
                {
                    ev.target = chip;
                    chip.SendEvent(ev);
                }
            }
            yield return Frames(2);
            Check(app.Selected == HumanBodyBones.LeftLowerLeg, $"inspector bone button selects the bone (selected={app.Selected})");
            Check(chip != null && chip.ClassListContains("btn--on"), "selected bone button is highlighted");
            Check(app.UI.Outliner.SelectedKind == OutlinerView.Kind.Model, $"bone selection highlights the model in the workspace ({app.UI.Outliner.SelectedKind})");
            app.Select(HumanBodyBones.RightIndexDistal);
            yield return Frames(2);
            Check(app.UI.BoneButton(HumanBodyBones.RightIndexDistal).ClassListContains("btn--on"), "viewport finger selection shows in the inspector");
            yield return Shot("09_inspector_bones");

            // ダイアログ中はショートカットが効かず、Esc は閉じるだけ（選択は残る）、Enter は OK
            var confirmed = false;
            app.UI.Confirm("自動テスト", "ダイアログの確認", () => confirmed = true);
            yield return Frames(2);
            yield return Shot("09b_modal");
            var yawBefore = app.CameraRig.Yaw;
            yield return Keys(Key.Digit4);
            Check(Mathf.Approximately(yawBefore, app.CameraRig.Yaw) && app.UI.IsModalOpen, "shortcuts are blocked while a dialog is open");
            yield return Keys(Key.Escape);
            Check(!app.UI.IsModalOpen && !confirmed && app.Selected == HumanBodyBones.RightIndexDistal, "Esc closes the dialog without OK or deselecting");
            app.UI.Confirm("自動テスト", "ダイアログの確認", () => confirmed = true);
            yield return Frames(2);
            yield return Keys(Key.Enter);
            Check(!app.UI.IsModalOpen && confirmed, "Enter confirms the dialog");

            // Ctrl+S でライブラリの名前の欄へ。名前は全選択される
            app.UI.SelectTab(StudioUI.TabParts);
            yield return Keys(Key.LeftCtrl, Key.S);
            yield return Frames(3);
            Check(app.UI.CurrentTab == StudioUI.TabLibrary && app.UI.PoseNameFocusedAndSelected, "Ctrl+S focuses the pose name field with its text selected");
            yield return Shot("09c_ctrl_s");
            app.UI.BlurFocus();
            yield return Frames(2);

            // 境目のドラッグでパネルの幅が変わる
            // ビューポートから離れる向きにドラッグすると広がる（左右の入れ替えで向きが変わる）
            var outward = app.UI.WorkspaceOnRight ? 1f : -1f; // ワークスペース右置き: インスペクタの境目は右へ、ワークスペースの境目は左へドラッグで広がる
            yield return DragSplitter(app, app.UI.PanelSplitter, app.UI.ParameterPanel, 120f * outward, "parameter panel");
            yield return DragSplitter(app, app.UI.OutlinerSplitter, app.UI.Outliner, -80f * outward, "outliner");
            yield return Frames(3);
            yield return Shot("10_resized_panels");
            // テストで変えた幅は保存しない
            PlayerPrefs.DeleteKey("ui.panelWidth");
            PlayerPrefs.DeleteKey("ui.outlinerWidth");
            app.UI.ParameterPanel.style.width = StyleKeyword.Null;
            app.UI.Outliner.style.width = StyleKeyword.Null;
            yield return Frames(3);

            // 向きのギズモ: 軸は Blender と同じで Z が上。X の丸をクリックすると +X 側（キャラクターの左、Unity の -X）から見る
            {
                var gz = app.UI.ViewGizmo.AxisWorldPosition(2);
                Check(gz.y < app.UI.ViewGizmo.worldBound.center.y - 20f, "view gizmo shows Z pointing up like Blender");
                var gx = app.UI.PanelToScreen(app.UI.ViewGizmo.AxisWorldPosition(0));
                yield return MouseAt(gx, false);
                yield return MouseAt(gx, true);
                yield return MouseAt(gx, false);
                Check(Mathf.Abs(Mathf.DeltaAngle(app.CameraRig.Yaw, 90f)) < 1f && Mathf.Abs(app.CameraRig.Pitch) < 1f,
                    $"view gizmo X snaps the camera (yaw {app.CameraRig.Yaw:F1}, pitch {app.CameraRig.Pitch:F1})");
                yield return Shot("13_view_x");
                app.FrameCamera("全身");
            }

            // メニュー: ポーズのプリセットを選ぶ
            app.Select(HumanBodyBones.RightLowerArm);
            Check(app.UI.MenuBar.OpenByTitle("ポーズ") && app.UI.IsPopupOpen, "pose menu opens");
            yield return Frames(3);
            yield return Shot("14_menu_pose");
            Check(app.UI.MenuBar.Invoke("ピース") && app.UI.StatusText.Contains("ピース") && !app.UI.IsPopupOpen,
                $"pose menu applies a preset and closes ({app.UI.StatusText})");
            // Ctrl++ / Ctrl+0 で UI の大きさを変える・戻す
            yield return Keys(Key.LeftCtrl, Key.Equals);
            Check(Mathf.Approximately(app.UI.UiScale, 1.15f), $"Ctrl++ enlarges the UI ({app.UI.UiScale})");
            yield return Keys(Key.LeftCtrl, Key.Digit0);
            Check(Mathf.Approximately(app.UI.UiScale, 1f), "Ctrl+0 resets the UI size");
            yield return Keys(Key.F1);
            Check(app.UI.IsModalOpen, "F1 opens the controls");
            app.UI.CloseModal(false);
            yield return Frames(2);
            // ヘルプの操作方法も、文字が見切れずに収まる
            app.UI.MenuBar.OpenByTitle("ヘルプ");
            Check(app.UI.MenuBar.Invoke("操作方法…") && app.UI.IsModalOpen, "help opens the controls dialog");
            yield return Frames(3);
            CheckTextFit("help");
            app.UI.CloseModal(false);
            yield return Frames(2);
            app.UI.MenuBar.OpenByTitle("表示");
            yield return Frames(3);
            yield return Shot("15_menu_view");
            app.UI.ClosePopup();

            // カメラの一覧はカメラボタンで開き、Esc で閉じる（選択は残る）
            app.UI.OpenCameraPopup();
            yield return Frames(3);
            Check(app.UI.IsCameraPopupOpen, "camera button opens the camera list");
            yield return Shot("16_camera_popup");
            yield return Keys(Key.Escape);
            Check(!app.UI.IsPopupOpen && app.Selected == HumanBodyBones.RightLowerArm, "Esc closes the camera list and keeps the selection");

            // 撮影メニューから三分割線を出す・消す
            var thirds0 = app.UI.ShowThirds;
            app.UI.MenuBar.OpenByTitle("撮影");
            Check(app.UI.MenuBar.Invoke("三分割線") && app.UI.ShowThirds != thirds0, "the capture menu toggles the rule-of-thirds grid");
            yield return Shot("16b_thirds");
            if (app.UI.ShowThirds != thirds0) app.UI.ToggleThirds();

            // B で撮影範囲の枠を切り替える
            var guide = app.UI.ShowGuide;
            yield return Keys(Key.B);
            Check(app.UI.ShowGuide != guide, "B toggles the capture frame");
            yield return Keys(Key.B);

            // カーソル: 境目は左右の矢印、メニューやボタンは指
            Check(app.UI.CursorAt(app.UI.PanelToScreen(app.UI.OutlinerSplitter.worldBound.center)) == CursorKind.SizeWE, "splitter shows the resize cursor");
            Check(app.UI.CursorAt(app.UI.PanelToScreen(app.UI.MenuBar[0].worldBound.center)) == CursorKind.Hand, "menu title shows the hand cursor");
            var hoverPos = app.UI.PanelToScreen(app.UI.MenuBar[1].worldBound.center);
            yield return MouseAt(hoverPos, false);
            Check(CursorControl.Current == CursorKind.Hand, $"hovering a menu title sets the hand cursor ({CursorControl.Current})");

            // N でインスペクタ、Ctrl+Space で両側のパネルをまとめて隠す・戻す（Blender と同じ）
            yield return Keys(Key.N);
            var nHidden = !app.UI.PanelVisible;
            yield return Keys(Key.N);
            Check(nHidden && app.UI.PanelVisible, "N toggles the inspector");
            yield return Keys(Key.LeftCtrl, Key.Space);
            var maximized = !app.UI.PanelVisible && !app.UI.OutlinerVisible;
            yield return Keys(Key.LeftCtrl, Key.Space);
            Check(maximized && app.UI.PanelVisible && app.UI.OutlinerVisible, "Ctrl+Space maximizes the viewport and restores it");

            // パラメーターをたたんで、タブで開き直す
            app.UI.SetPanelVisible(false);
            yield return Frames(3);
            yield return Shot("17_panel_hidden");
            app.UI.SelectTab(StudioUI.TabLight);
            Check(app.UI.PanelVisible, "selecting a tab shows the parameter panel again");

            yield return BlenderTest(app);

            InputSystem.RemoveDevice(mouse);
            InputSystem.RemoveDevice(keyboard);
        }

        /// <param name="dx">右へのドラッグ量（UI のピクセル）</param>
        static IEnumerator DragSplitter(StudioApp app, VisualElement splitter, VisualElement panel, float dx, string what)
        {
            var w0 = panel.resolvedStyle.width;
            var picked = splitter.panel.Pick(splitter.worldBound.center);
            Log($"  {what} splitter bound={splitter.worldBound} picked={picked?.GetType().Name}({string.Join(",", picked?.GetClasses() ?? new string[0])})");
            var start = app.UI.PanelToScreen(splitter.worldBound.center);
            var end = app.UI.PanelToScreen(splitter.worldBound.center + new Vector2(dx, 0));
            yield return MouseAt(start, false);
            yield return MouseAt(start, true);
            for (var i = 1; i <= 5; i++) yield return MouseAt(Vector2.Lerp(start, end, i / 5f), true);
            yield return MouseAt(end, false);
            yield return Frames(2);
            var w1 = panel.resolvedStyle.width;
            Check(w1 - w0 > Mathf.Abs(dx) * 0.6f, $"dragging splitter resizes {what} ({w0:F0} -> {w1:F0})");
        }

        /// <summary>p のまわりを探して、条件に合うギズモのハンドルがある画面の位置</summary>
        static Vector2? FindHandle(StudioApp app, Vector2 p, Func<GizmoHandle, bool> match)
        {
            for (var a = 0; a < 360; a += 5)
            {
                for (var r = 70f; r <= 100f; r += 3f)
                {
                    var c = p + new Vector2(Mathf.Cos(a * Mathf.Deg2Rad), Mathf.Sin(a * Mathf.Deg2Rad)) * r;
                    if (match(app.Gizmo.HitTest(c))) return c;
                }
            }
            return null;
        }

        /// <summary>Blender 風の G/R/S・関節のドラッグ・ライトとステージの追加</summary>
        static IEnumerator BlenderTest(StudioApp app)
        {
            var m = app.Model;
            app.ApplyPreset(Array.Find(PoseLibrary.Presets, p => p.Name == "自然に立つ"));
            app.DeselectAll();
            app.SetMode(GizmoMode.Rotate);
            app.FrameCamera("正面");
            yield return Frames(5);
            Vector2 ToScreen(Vector3 w) => app.Camera.WorldToScreenPoint(w);

            // IK モードでは、手首・足首以外の関節（頭）もドラッグで動かせる
            yield return Keys(Key.Tab);
            Check(app.Mode == GizmoMode.Move, "Tab toggles back to IK");
            var head = m.GetBone(HumanBodyBones.Head);
            var h0 = head.position;
            var torsoBone = m.HasBone(HumanBodyBones.UpperChest) ? HumanBodyBones.UpperChest : HumanBodyBones.Chest;
            var torso0 = m.GetBone(torsoBone).localRotation;
            var neck0 = m.GetBone(HumanBodyBones.Neck).localRotation;
            var hp = ToScreen(head.position);
            yield return DragMouse(hp, hp + new Vector2(40, 0));
            Check(app.Selected == HumanBodyBones.Head && Vector3.Distance(h0, head.position) > 0.01f,
                $"dragging the head joint in IK mode moves it ({Vector3.Distance(h0, head.position) * 100f:F1} cm, selected={app.Selected})");
            var neckTurn = Quaternion.Angle(neck0, m.GetBone(HumanBodyBones.Neck).localRotation);
            var torsoTurn = Quaternion.Angle(torso0, m.GetBone(torsoBone).localRotation);
            Check(neckTurn > 0.3f && torsoTurn > 0.1f && neckTurn > torsoTurn, $"the head drag bends the neck most and the chest a little ({neckTurn:F1} / {torsoTurn:F1} deg)");

            // ひじはドラッグで向きが変わり、手首はそのまま
            var elbow = m.GetBone(HumanBodyBones.LeftLowerArm);
            var lhand = m.GetBone(HumanBodyBones.LeftHand);
            var e0 = elbow.position;
            var lh0 = lhand.position;
            var ep = ToScreen(elbow.position);
            yield return DragMouse(ep, ep + new Vector2(50, 0));
            Check(Vector3.Distance(e0, elbow.position) > 0.005f && Vector3.Distance(lh0, lhand.position) < 0.005f,
                $"dragging the elbow swivels it and keeps the hand ({Vector3.Distance(e0, elbow.position) * 100f:F1} cm, hand {Vector3.Distance(lh0, lhand.position) * 1000f:F1} mm)");

            // G: 選んだ手首をマウスで動かし、クリックで確定
            app.Select(HumanBodyBones.RightHand);
            var rh = m.GetBone(HumanBodyBones.RightHand);
            var rp = ToScreen(rh.position);
            yield return MouseAt(rp, false);
            var r0 = rh.position;
            yield return Keys(Key.G);
            Check(app.Modal == StudioApp.ModalOp.Grab, "G starts moving the selection");
            yield return MouseAt(rp + new Vector2(0, 60), false);
            yield return MouseAt(rp + new Vector2(0, 60), true);
            yield return MouseAt(rp + new Vector2(0, 60), false);
            Check(app.Modal == StudioApp.ModalOp.None && Vector3.Distance(r0, rh.position) > 0.03f,
                $"G and click moves the hand ({Vector3.Distance(r0, rh.position) * 100f:F1} cm)");
            // 取り消し履歴に操作の名前が残り、編集メニューに「元に戻す: 移動」と出る
            Check(app.History.UndoLabel == "移動", $"the undo history names the operation ({app.History.UndoLabel})");
            app.UI.MenuBar.OpenByTitle("編集");
            yield return Frames(2);
            Check(app.UI.MenuBar.Invoke("元に戻す: 移動") && Vector3.Distance(r0, rh.position) < 0.001f && app.UI.StatusText.Contains("元に戻しました: 移動"), "the edit menu shows and undoes the named operation");
            yield return Keys(Key.LeftCtrl, Key.Y);
            // G → Esc は元に戻す（選択はそのまま）
            var r1 = rh.position;
            rp = ToScreen(rh.position);
            yield return MouseAt(rp, false);
            yield return Keys(Key.G);
            yield return MouseAt(rp + new Vector2(50, 0), false);
            var movedDuring = Vector3.Distance(r1, rh.position);
            yield return Keys(Key.Escape);
            Check(movedDuring > 0.01f && Vector3.Distance(r1, rh.position) < 0.001f && app.Selected == HumanBodyBones.RightHand,
                $"Esc cancels G and restores ({movedDuring * 100f:F1} cm during)");
            // R → Z → マウスを 90° 回して Enter
            var q0 = rh.rotation;
            yield return MouseAt(rp + new Vector2(60, 0), false);
            yield return Keys(Key.R);
            yield return Keys(Key.Z);
            for (var i = 1; i <= 6; i++)
            {
                var a = i * 15f * Mathf.Deg2Rad;
                yield return MouseAt(rp + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 60f, false);
            }
            yield return Keys(Key.Enter);
            var turned = Quaternion.Angle(q0, rh.rotation);
            Check(app.Modal == StudioApp.ModalOp.None && Mathf.Abs(turned - 90f) < 10f, $"R Z rotates the bone by the mouse angle ({turned:F1} deg)");
            yield return Keys(Key.LeftAlt, Key.R);
            Check(app.UI.StatusText.Contains("角度を戻しました"), "Alt+R clears the bone rotation");

            // Shift+A で追加メニュー → ポイントライト
            app.DeselectAll();
            yield return Keys(Key.LeftShift, Key.A);
            Check(app.UI.IsPopupOpen, "Shift+A opens the add menu");
            Check(app.UI.MenuBar.Invoke("ポイントライト") && app.Objects.Items.Count == 1 && app.SelectedObject != null && app.SelectedObject.Data.kind == SceneObjectKind.PointLight,
                "add menu adds a point light and selects it");
            var light = app.SelectedObject;
            yield return Frames(3);
            Check(app.UI.CurrentTab == StudioUI.TabObject, "an added object opens its settings in the inspector");
            // ポイントライトには向きがないので、回転のリングも R も出さない
            Check(!app.Gizmo.ShowRings, "a point light shows no rotation rings");
            yield return Keys(Key.R);
            Check(app.Modal == StudioApp.ModalOp.None && app.UI.StatusText.Contains("向きはありません"), "R on a point light explains it has no direction");
            Check(app.UI.Outliner.ItemCount == 8 && app.UI.Outliner.SelectedKind == OutlinerView.Kind.Object, "workspace lists and selects the added light");
            yield return Shot("18_point_light");
            var lit = AverageColor(app);
            app.SetObjectVisible(light, false);
            var unlit = AverageColor(app);
            app.SetObjectVisible(light, true);
            Check(lit.grayscale > unlit.grayscale + 0.003f, $"the added light brightens the image ({unlit.grayscale:F3} -> {lit.grayscale:F3})");

            // ライトの印をクリックで選べる
            app.DeselectAll();
            yield return Frames(2);
            var lp = ToScreen(light.Transform.position);
            Check(app.Markers.Pick(lp) == light, "light marker is pickable");
            yield return MouseAt(lp, false);
            yield return MouseAt(lp, true);
            yield return MouseAt(lp, false);
            Check(app.SelectedObject == light, "clicking the light marker selects it");
            // G → X で X 軸だけ動く
            var lpos0 = light.Data.position;
            yield return Keys(Key.G);
            yield return Keys(Key.X);
            yield return MouseAt(lp + new Vector2(80, 40), false);
            Check(app.UI.SelectionLabelText.Contains("移動") && app.UI.SelectionLabelText.Contains("X"), $"the viewport label shows the value while moving ({app.UI.SelectionLabelText})");
            yield return Keys(Key.Enter);
            var dpos = light.Data.position - lpos0;
            Check(Mathf.Abs(dpos.x) > 0.05f && Mathf.Abs(dpos.y) < 1e-4f && Mathf.Abs(dpos.z) < 1e-4f, $"G X moves along X only ({dpos})");
            // 数値の入力: G Z 0.5 Enter で真上へ 0.5 m
            var lpos1 = light.Data.position;
            yield return Keys(Key.G);
            yield return Keys(Key.Z);
            yield return Keys(Key.Digit0);
            yield return Keys(Key.Period);
            yield return Keys(Key.Digit5);
            yield return Keys(Key.Enter);
            Check(Vector3.Distance(light.Data.position - lpos1, Vector3.up * 0.5f) < 1e-4f, $"typing G Z 0.5 moves exactly 0.5 m up ({light.Data.position - lpos1})");
            // 種類を変えるとライトも変わる
            app.EditObject(light, d => d.kind = SceneObjectKind.SpotLight, null);
            yield return Frames(2);
            Check(light.Light != null && light.Light.type == LightType.Spot, "changing the kind turns it into a spot light");
            Check(app.Markers.ShowsCone(light.Id) && app.Gizmo.ShowRings, "a spot light shows its cone and rotation rings");
            app.AimAtModel(light);

            // 箱を追加して S で拡大、R で回す（画面上でマウスと同じ向き）
            var box = app.AddObject(SceneObjectKind.Box);
            yield return Frames(3);
            var bp = ToScreen(box.Transform.position);
            yield return MouseAt(bp + new Vector2(40, 0), false);
            yield return Keys(Key.S);
            yield return MouseAt(bp + new Vector2(80, 0), false);
            yield return MouseAt(bp + new Vector2(80, 0), true);
            yield return MouseAt(bp + new Vector2(80, 0), false);
            Check(box.Data.scale.x > 0.9f && box.Data.scale.x < 1.1f, $"S scales the box ({box.Data.scale.x:F2})");
            // 数値の入力: S 2 Enter で 2 倍、R Z 9 0 Enter で Blender と同じ右手系の 90°（+X が +Y へ）
            var scaleBefore = box.Data.scale;
            yield return Keys(Key.S);
            yield return Keys(Key.Digit2);
            yield return Keys(Key.Enter);
            Check(Vector3.Distance(box.Data.scale, scaleBefore * 2f) < 1e-4f, $"typing S 2 doubles the size ({box.Data.scale})");
            yield return Keys(Key.R);
            yield return Keys(Key.Z);
            yield return Keys(Key.Digit9);
            yield return Keys(Key.Digit0);
            yield return Keys(Key.Enter);
            Check(Vector3.Distance(box.Data.rotation * BlenderAxes.Dirs[0], BlenderAxes.Dirs[1]) < 1e-3f, "typing R Z 90 turns +X to +Y like Blender");
            // 画面上の向きは、箱の上方向（数値の R Z 90 の後でも画面に沿っている軸）で測る
            Vector2 RightOnScreen() => ToScreen(box.Transform.position + box.Transform.up * 0.2f) - ToScreen(box.Transform.position);
            var s0 = RightOnScreen();
            yield return MouseAt(bp + new Vector2(60, 0), false);
            yield return Keys(Key.R);
            for (var i = 1; i <= 6; i++)
            {
                var a = i * 15f * Mathf.Deg2Rad;
                yield return MouseAt(bp + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 60f, false);
            }
            yield return Keys(Key.Enter);
            var turn = Vector2.SignedAngle(s0, RightOnScreen());
            Check(Mathf.Abs(turn - 90f) < 15f, $"R turns the box the same way as the mouse ({turn:F1} deg on screen)");
            yield return Shot("19_objects");

            // 物体はクリックで選べる
            yield return Keys(Key.Escape);
            Check(app.SelectedObject == null, "Esc deselects the object");
            bp = ToScreen(box.Transform.position);
            yield return MouseAt(bp, false);
            yield return MouseAt(bp, true);
            yield return MouseAt(bp, false);
            Check(app.SelectedObject == box, "clicking a stage object selects it");
            yield return Frames(2);
            Check(app.Markers.OutlinedCount >= 1, "the selected stage object is outlined");

            // 元に戻す: 回転（マウス・数値）・拡大（数値・マウス）・追加の 5 回で箱が消え、やり直しで戻る
            for (var i = 0; i < 5; i++) yield return Keys(Key.LeftCtrl, Key.Z);
            Check(app.Objects.Items.Count == 1 && app.SelectedObject == null, $"undo removes the added box ({app.Objects.Items.Count})");
            var boxId = box.Id;
            yield return Keys(Key.LeftCtrl, Key.Y);
            Check(app.Objects.Items.Count == 2, "redo brings the box back");
            // やり直しで作り直されるので、箱を取り直す
            box = app.Objects.Find(boxId);

            // Shift+D で複製してそのまま移動、Esc で移動だけ取り消し。Delete で削除、X は確かめてから削除
            app.SelectObject(app.Objects.Items[1]);
            yield return MouseAt(app.Camera.pixelRect.center, false);
            yield return Keys(Key.LeftShift, Key.D);
            Check(app.Objects.Items.Count == 3 && app.Modal == StudioApp.ModalOp.Grab, "Shift+D duplicates and starts moving");
            yield return Keys(Key.Escape);
            Check(app.Objects.Items.Count == 3 && app.Modal == StudioApp.ModalOp.None, "Esc after Shift+D keeps the copy");
            yield return Keys(Key.Delete);
            Check(app.Objects.Items.Count == 2 && app.SelectedObject == null, "Delete removes the selected object");
            app.SelectObject(app.Objects.Items[1]);
            yield return Keys(Key.X);
            Check(app.UI.IsModalOpen, "X asks before deleting");
            yield return Keys(Key.Escape);
            Check(app.Objects.Items.Count == 2, "cancelling the X dialog keeps the object");

            // 追加した物体はファイルに書き出して、次の起動で同じように戻せる
            {
                var json = app.Objects.ToJson();
                var before = app.Objects.Capture();
                foreach (var o in new List<SceneObject>(app.Objects.Items)) app.DeleteObject(o);
                Check(app.Objects.Items.Count == 0, "objects can be cleared");
                var loaded = app.Objects.LoadJson(json);
                var after = app.Objects.Capture();
                var same = loaded && after.Count == before.Count;
                for (var i = 0; same && i < before.Count; i++)
                {
                    same &= after[i].id == before[i].id && after[i].kind == before[i].kind && after[i].name == before[i].name
                        && Vector3.Distance(after[i].position, before[i].position) < 1e-4f && Quaternion.Angle(after[i].rotation, before[i].rotation) < 0.01f
                        && Vector3.Distance(after[i].scale, before[i].scale) < 1e-4f && after[i].color == before[i].color;
                }
                Check(same, $"workspace objects survive a save and reload ({after.Count} objects)");
                Check(!app.Objects.LoadJson("not json") && app.Objects.Items.Count == before.Count, "a broken workspace file is ignored");
                box = app.Objects.Find(boxId);
                light = app.Objects.Find(light.Id);
            }

            // F2 で名前の欄へ。名前を変えるとワークスペースにも出る
            app.SelectObject(box);
            yield return Frames(2);
            yield return Keys(Key.F2);
            yield return Frames(2);
            Check(app.UI.IsTyping, "F2 focuses the name field of the selected object");
            app.UI.ObjectNameField.value = "撮影台";
            yield return Frames(2);
            Check(box.Name == "撮影台" && app.UI.Outliner.HasItemLabel("撮影台"), "renaming updates the object and the workspace");
            Check(app.UI.SelectionLabelText.StartsWith("撮影台"), $"renaming updates the viewport label ({app.UI.SelectionLabelText})");
            app.UI.BlurFocus();
            yield return Frames(2);

            // 床に置く: 浮かせた箱の底が床（モデルの足元）にそろう
            app.EditObject(box, d => d.position += Vector3.up, null);
            app.DropToFloor(box);
            Check(Mathf.Abs(box.Renderer.bounds.min.y - m.Root.position.y) < 1e-3f, $"drop to floor puts the bottom on the floor ({box.Renderer.bounds.min.y:F3})");

            // ワークスペースの行の右クリックメニュー
            app.UI.Outliner.OpenContextMenuForTest(box);
            yield return Frames(2);
            Check(app.UI.IsPopupOpen && app.SelectedObject == box, "right-clicking a workspace row opens its menu and selects it");
            yield return Shot("20b_row_menu");
            Check(app.UI.MenuBar.Invoke("隠す") && !box.Data.visible && !app.UI.IsPopupOpen, "the row menu hides the object");
            app.SetObjectVisible(box, true);
            yield return Frames(2);

            // ワークスペースの空いた所（下の方）の右クリック: その場に追加メニューが出て、画面からはみ出さない
            {
                var ob = app.UI.Outliner.worldBound;
                app.UI.ShowAddMenuAt(new Vector2(ob.xMin + 40f, ob.yMax - 30f));
                yield return Frames(3);
                var menu = app.UI.PopupContentBound;
                var screen = app.UI.Root.worldBound;
                Check(app.UI.IsPopupOpen && menu.yMax <= screen.yMax + 1f && menu.xMax <= screen.xMax + 1f, $"right-clicking empty workspace space opens the add menu inside the screen ({menu})");
                yield return Shot("20c_workspace_add_menu");
                var before = app.Objects.Items.Count;
                Check(app.UI.MenuBar.Invoke("球") && app.Objects.Items.Count == before + 1 && !app.UI.IsPopupOpen, "the right-click add menu adds an object");
                app.DeleteObject(app.SelectedObject);
                yield return Frames(2);
            }

            // モデル全体: ワークスペースのモデルの行を選び、G X 1 Enter で Blender の +X へ 1 m、R Z 90 Enter で向きを変え、Ctrl+Z で戻す
            {
                var root = m.Root;
                var rootPos = root.position;
                var rootRot = root.rotation;
                app.UI.Outliner.SelectForTest(OutlinerView.Kind.Model);
                yield return Frames(2);
                Check(app.ModelSelected && app.Gizmo.Visible, "selecting the model row selects the whole model");
                yield return Keys(Key.G);
                yield return Keys(Key.X);
                yield return Keys(Key.Digit1);
                yield return Keys(Key.Enter);
                Check(Vector3.Distance(root.position - rootPos, BlenderAxes.Dirs[0]) < 1e-4f, $"G X 1 moves the whole model 1 m along Blender X ({root.position - rootPos})");
                yield return Keys(Key.R);
                yield return Keys(Key.Z);
                yield return Keys(Key.Digit9);
                yield return Keys(Key.Digit0);
                yield return Keys(Key.Enter);
                Check(Mathf.Abs(Quaternion.Angle(rootRot, root.rotation) - 90f) < 0.5f, $"R Z 90 turns the whole model ({Quaternion.Angle(rootRot, root.rotation):F1} deg)");
                yield return Keys(Key.LeftCtrl, Key.Z);
                yield return Keys(Key.LeftCtrl, Key.Z);
                Check(Vector3.Distance(root.position, rootPos) < 1e-4f && Quaternion.Angle(root.rotation, rootRot) < 0.01f, "undo puts the model back");
            }

            // 追加したディレクショナルライトは影を落とせないので、影の設定は触れない（スポットライトは触れる）
            {
                var sun = app.AddObject(SceneObjectKind.DirectionalLight);
                yield return Frames(3);
                var sunLocked = !app.UI.ObjectShadowEditable;
                app.SelectObject(light);
                yield return Frames(3);
                Check(sunLocked && app.UI.ObjectShadowEditable, "shadow settings are locked only for added directional lights");
                app.DeleteObject(sun);
            }

            // ライト・背景の設定（ライトタブなど）も Ctrl+Z / Ctrl+Y で戻せる
            {
                var key0 = app.Stage.KeyIntensity;
                yield return Frames(2);
                app.Stage.KeyIntensity = key0 + 1f;
                app.Stage.Apply();
                yield return Frames(2);
                yield return Keys(Key.LeftCtrl, Key.Z);
                Check(Mathf.Abs(app.Stage.KeyIntensity - key0) < 1e-4f, $"undo reverts a light setting ({app.Stage.KeyIntensity:F2})");
                yield return Keys(Key.LeftCtrl, Key.Y);
                Check(Mathf.Abs(app.Stage.KeyIntensity - (key0 + 1f)) < 1e-4f, "redo re-applies the light setting");
                app.Stage.KeyIntensity = key0;
                app.Stage.Apply();
                yield return Frames(2);
            }

            // ライトタブでは、メイン・補助ライトの来る向きに玉が出て、ドラッグで向きを変えられる（Ctrl+Z で戻る）
            {
                app.DeselectAll();
                app.FrameCamera("全身");
                app.UI.SelectTab(StudioUI.TabLight);
                yield return Frames(3);
                Check(app.LightGuides.IsShown(0) && app.LightGuides.IsShown(1), "the light tab shows where the main and fill lights come from");
                yield return Shot("21_light_guides");
                var kp = ToScreen(app.LightGuides.BallPosition(0));
                var yaw0 = app.Stage.KeyYaw;
                yield return DragMouse(kp, kp + new Vector2(-80, 0));
                var turnedYaw = Mathf.DeltaAngle(yaw0, app.Stage.KeyYaw);
                Check(Mathf.Abs(turnedYaw) > 5f, $"dragging the main light ball turns the light ({turnedYaw:F1} deg)");
                yield return Frames(2);
                yield return Keys(Key.LeftCtrl, Key.Z);
                Check(Mathf.Abs(Mathf.DeltaAngle(yaw0, app.Stage.KeyYaw)) < 0.01f, "undo restores the light direction");
                app.UI.SelectTab(StudioUI.TabParts);
                yield return Frames(3);
                Check(!app.LightGuides.IsShown(0), "the light guides hide on other tabs");
            }

            // workspace.json には、物体に加えてライト・背景の設定も残り、次の起動で戻る
            {
                var ws = app.WorkspaceJson();
                var k0 = app.Stage.KeyIntensity;
                var bg0 = app.Stage.BackgroundTop;
                var count0 = app.Objects.Items.Count;
                app.Stage.KeyIntensity = k0 + 0.7f;
                app.Stage.BackgroundTop = Color.red;
                app.Stage.Apply();
                Check(app.ApplyWorkspaceJson(ws) && Mathf.Abs(app.Stage.KeyIntensity - k0) < 1e-4f && app.Stage.BackgroundTop == bg0 && app.Objects.Items.Count == count0,
                    "the workspace file restores light and background settings with the objects");
                box = app.Objects.Find(boxId);
                yield return Frames(2);
            }

            // シーンファイル: 保存しておけば、カメラ・撮影の設定・モデルの位置・ポーズを変えても、開き直すと戻る
            {
                var sceneJson = app.SceneJson();
                var yawS = app.CameraRig.Yaw;
                var widthS = app.Capture.Width;
                var rootS = m.Root.position;
                var poseS = m.Capture();
                app.CameraRig.Set(app.CameraRig.Pivot, yawS + 40f, app.CameraRig.Pitch, app.CameraRig.Distance);
                app.Capture.Width = 777;
                m.Root.position += Vector3.right;
                app.ResetPose();
                var task = app.ApplySceneJson(sceneJson);
                while (!task.IsCompleted) yield return null;
                Check(task.Result && Mathf.Abs(Mathf.DeltaAngle(app.CameraRig.Yaw, yawS)) < 0.01f && app.Capture.Width == widthS
                    && Vector3.Distance(m.Root.position, rootS) < 1e-4f && SamePose(poseS, m.Capture(), false),
                    "a scene file restores the pose, model position, camera and capture settings");
                var bad = app.ApplySceneJson("{}");
                while (!bad.IsCompleted) yield return null;
                Check(!bad.Result && app.UI.IsModalOpen, "a broken scene file shows a message");
                app.UI.CloseModal(false);
                box = app.Objects.Find(boxId);
                yield return Frames(2);
            }

            // Ctrl+C / Ctrl+Shift+V: 左手首の角度をコピーして、右手首に左右反転して貼る
            {
                app.Select(HumanBodyBones.LeftHand);
                var lt = m.GetBone(HumanBodyBones.LeftHand);
                var rt = m.GetBone(HumanBodyBones.RightHand);
                lt.localRotation = Quaternion.Euler(20f, 35f, -50f);
                yield return Keys(Key.LeftCtrl, Key.C);
                app.Select(HumanBodyBones.RightHand);
                yield return Keys(Key.LeftCtrl, Key.LeftShift, Key.V);
                Check(Quaternion.Angle(rt.localRotation, BoneInfo.MirrorRotation(lt.localRotation)) < 0.01f, "Ctrl+C then Ctrl+Shift+V pastes the mirrored angle to the other side");
                yield return Keys(Key.LeftCtrl, Key.V);
                Check(Quaternion.Angle(rt.localRotation, lt.localRotation) < 0.01f, "Ctrl+V pastes the same angle");
                yield return Keys(Key.LeftCtrl, Key.Z);
                Check(Quaternion.Angle(rt.localRotation, BoneInfo.MirrorRotation(lt.localRotation)) < 0.01f, "undo reverts a paste");
            }

            // シーンを保存すると、タイトルにシーン名が出て、変更すると * が付き、開き直すと消える
            {
                var scenePath = Path.Combine(outDir, "テスト.vpscene");
                Check(app.SaveScene(scenePath) && !app.SceneDirty, "saving a scene marks it saved");
                yield return Frames(2);
                Check(app.UI.TitleText.StartsWith("テスト") && !app.UI.TitleText.Contains("*"), $"the title shows the scene name ({app.UI.TitleText})");
                app.EditObject(box, d => d.position += Vector3.up * 0.1f, null);
                yield return Frames(2);
                Check(app.SceneDirty && app.UI.TitleText.Contains("*"), $"a change marks the scene unsaved in the title ({app.UI.TitleText})");
                Check(!app.ConfirmQuit() && app.UI.IsModalOpen, "quitting with unsaved scene changes asks first");
                yield return Shot("23_quit_confirm");
                yield return Keys(Key.Escape);
                Check(!app.UI.IsModalOpen && app.SceneDirty, "cancel keeps the app open and the changes");
                // カメラだけ動かしても「保存していない変更」になる
                app.SaveScene(scenePath);
                app.CameraRig.Orbit(30f, 0f);
                Check(app.SceneDirty, "moving only the camera also marks the scene unsaved");
                // 保存していない変更があるので、開く前にたずねる（Enter = 保存して続ける）
                app.OpenScene(scenePath);
                Check(app.UI.IsModalOpen, "opening a scene with unsaved changes asks first");
                app.UI.CloseModal(true);
                for (var i = 0; i < 60 && app.SceneDirty; i++) yield return null;
                Check(!app.SceneDirty, "reopening the scene clears the unsaved mark");
                var shotPath = app.TakeCapture();
                Check(shotPath != null && Path.GetFileName(shotPath).StartsWith("テスト_"), $"captures are named after the open scene ({Path.GetFileName(shotPath)})");
                box = app.Objects.Find(boxId);
                yield return Frames(2);
            }

            // 新しいシーン: 追加した物体とライトの設定が初期状態に戻り、Ctrl+Z で元に戻せる
            {
                var countBefore = app.Objects.Items.Count;
                var keyBefore = app.Stage.KeyIntensity;
                app.Stage.KeyIntensity = keyBefore + 0.5f;
                app.Stage.Apply();
                yield return Frames(2);
                yield return Keys(Key.LeftCtrl, Key.N);
                // シーンに保存していない変更があるので、たずねられる（保存して続ける）
                if (app.UI.IsModalOpen) app.UI.CloseModal(true);
                yield return Frames(2);
                Check(app.Objects.Items.Count == 0 && Mathf.Abs(app.Stage.KeyIntensity - 1f) < 1e-4f && app.CurrentScenePath == null, $"Ctrl+N starts a new scene ({app.Objects.Items.Count} objects, key {app.Stage.KeyIntensity:F2})");
                yield return Keys(Key.LeftCtrl, Key.Z);
                Check(app.Objects.Items.Count == countBefore && Mathf.Abs(app.Stage.KeyIntensity - (keyBefore + 0.5f)) < 1e-4f, "undo brings the previous scene back");
                app.Stage.KeyIntensity = keyBefore;
                app.Stage.Apply();
                box = app.Objects.Find(boxId);
                yield return Frames(2);
            }

            // ファイルメニューに最近開いたファイルの欄がある（自動テスト中は記録しない）
            app.UI.MenuBar.OpenByTitle("ファイル");
            yield return Frames(2);
            Check(app.UI.IsPopupOpen, "the file menu opens with the recent files section");
            yield return Shot("22_file_menu");
            app.UI.ClosePopup();

            yield return LayoutAndWorkspaceFileTest(app);
            box = app.Objects.Find(boxId);

            // 手を固定: 腰を下げても、手首はその場に残る（固定しないと一緒に下がる）
            {
                var lh = m.GetBone(HumanBodyBones.LeftHand);
                app.Select(HumanBodyBones.Hips);
                app.PinHands = true;
                app.PinFeetNow();
                var pinnedStart = lh.position;
                app.MoveEffector(HumanBodyBones.Hips, m.Hips.position + Vector3.down * 0.08f);
                var stayed = Vector3.Distance(pinnedStart, lh.position);
                app.PinHands = false;
                app.PinFeetNow();
                var lh1 = lh.position;
                app.MoveEffector(HumanBodyBones.Hips, m.Hips.position + Vector3.down * 0.05f);
                var moved = Vector3.Distance(lh1, lh.position);
                Check(stayed < 0.002f && moved > 0.03f, $"pinned hands stay when the hips move ({stayed * 1000f:F1} mm vs {moved * 100f:F1} cm unpinned)");
                yield return Frames(2);
            }

            // Home: 遠くに置いた物体も画面に入る
            {
                var far = app.AddObject(SceneObjectKind.Sphere);
                app.EditObject(far, d => d.position = new Vector3(3f, 0.25f, 0f), null);
                app.FrameCamera("顔");
                yield return Keys(Key.Home);
                var fp = (Vector3)ToScreen(far.Transform.position);
                Check(app.Camera.pixelRect.Contains(fp) && app.Camera.pixelRect.Contains(ToScreen(m.GetBone(HumanBodyBones.Head).position)), $"Home frames the model and far objects ({fp})");
                app.DeleteObject(far);
            }

            // 常にモデルに向ける: 新しいスポットライトは動かしてもモデルの中心を向き続け、R では回らない
            {
                var aimed = app.AddObject(SceneObjectKind.SpotLight);
                yield return Frames(2);
                yield return Keys(Key.G);
                yield return Keys(Key.X);
                yield return Keys(Key.Digit1);
                yield return Keys(Key.Enter);
                yield return Frames(2);
                var toCenter = (m.GetBounds().center - aimed.Transform.position).normalized;
                var aimDot = Vector3.Dot(aimed.Transform.forward, toCenter);
                Check(aimed.Data.aimAtModel && aimDot > 0.999f, $"an aimed spot light keeps facing the model after moving (dot {aimDot:F4})");
                yield return Keys(Key.R);
                Check(app.Modal == StudioApp.ModalOp.None && app.UI.StatusText.Contains("常にモデルを向いています"), "R on an aimed light explains why it does not rotate");
                Check(!app.UI.SelectionLabelText.Contains("R:"), $"the label does not offer R for an aimed light ({app.UI.SelectionLabelText})");
                yield return Shot("24_aimed_spot");
                app.DeleteObject(aimed);
            }

            // モデルを隠すと、関節も選べなくなる
            {
                m.Visible = false;
                yield return Frames(2);
                var hp2 = ToScreen(m.GetBone(HumanBodyBones.Head).position);
                Check(!app.Handles.TryPick(hp2, out _), "joints of a hidden model cannot be picked");
                m.Visible = true;
                yield return Frames(2);
                Check(app.Handles.TryPick(hp2, out _), "joints come back when the model is shown");
            }

            // インスペクタのボーンのボタンにカーソルを乗せると、ビューポートのその関節が光る
            {
                app.UI.SelectTab(StudioUI.TabParts);
                yield return Frames(3);
                var chipPos = app.UI.PanelToScreen(app.UI.BoneButton(HumanBodyBones.LeftLowerLeg).worldBound.center);
                yield return MouseAt(chipPos, false);
                yield return Frames(2);
                Check(app.Handles.Highlight == HumanBodyBones.LeftLowerLeg, $"hovering a bone button highlights the joint ({app.Handles.Highlight})");
                yield return MouseAt(app.Camera.pixelRect.center, false);
                yield return Frames(2);
                Check(app.Handles.Highlight == null, "leaving the button clears the highlight");
            }

            // ワークスペースの物体の行にカーソルを乗せると、ビューポートのその物体が光る
            {
                app.DeselectAll();
                yield return Frames(2);
                var row = app.UI.Outliner.RowFor(box);
                Check(row != null, "the box has a workspace row");
                if (row != null)
                {
                    yield return MouseAt(app.UI.PanelToScreen(row.worldBound.center), false);
                    yield return Frames(3);
                    Check(app.Markers.HighlightId == box.Id && app.Markers.OutlinedCount >= 1, "hovering a workspace row outlines the object in the viewport");
                    yield return MouseAt(app.Camera.pixelRect.center, false);
                    yield return Frames(2);
                    Check(app.Markers.HighlightId == 0, "leaving the row clears the outline");
                }
            }

            // アイコンだけのボタンに、カーソルを止めるとツールチップが出る
            {
                var up = app.UI.PanelToScreen(app.UI.UndoButton.worldBound.center);
                yield return MouseAt(up, false);
                Check(app.UI.ShownTooltip == null, "no tooltip right away");
                yield return new WaitForSecondsRealtime(0.9f);
                yield return Frames(2);
                Check(app.UI.ShownTooltip != null && app.UI.ShownTooltip.Contains("元に戻す"), $"hovering the undo icon shows its tooltip ({app.UI.ShownTooltip})");
                yield return Shot("25_tooltip");
                yield return MouseAt(app.Camera.pixelRect.center, false);
                yield return Frames(2);
                Check(app.UI.ShownTooltip == null, "the tooltip hides when the cursor leaves");
            }

            // FK モードでは、腰以外のボーンは G で動かない（理由を出す）
            {
                app.SetMode(GizmoMode.Rotate);
                app.Select(HumanBodyBones.LeftLowerArm);
                yield return Keys(Key.G);
                Check(app.Modal == StudioApp.ModalOp.None && app.UI.StatusText.Contains("FK モードでは回転だけ"), "G in FK mode explains that only rotation is allowed");
                app.Select(HumanBodyBones.Hips);
                yield return Keys(Key.G);
                Check(app.Modal == StudioApp.ModalOp.Grab, "G on the hips still works in FK mode");
                yield return Keys(Key.Escape);
                app.SetMode(GizmoMode.Move);
            }

            yield return EffectTest(app, m);

            // 箱を選んだままにして、物体の設定ページも文字の見切れを調べる
            app.SelectObject(box);
            yield return Frames(3);
            yield return Shot("20_object_settings");
        }

        /// <summary>左右の入れ替え（既定はワークスペースが右）と、ワークスペースファイルの保存・新規・開く・取り消し</summary>
        static IEnumerator LayoutAndWorkspaceFileTest(StudioApp app)
        {
            var ui = app.UI;
            // 床の格子: 既定で表示・表示メニューで切り替え・オーバーレイのレイヤー（撮影に写らない）
            Check(app.Grid.Visible && app.Grid.gameObject.layer == OverlayUtil.Layer || app.Grid.Visible && app.Grid.GetComponentInChildren<MeshRenderer>().gameObject.layer == OverlayUtil.Layer,
                "the floor grid guide is shown by default on the overlay layer");
            yield return Shot("28a_grid_guide");
            ui.MenuBar.OpenByTitle("表示");
            yield return Frames(2);
            Check(ui.MenuBar.Invoke("床の格子（撮影には写らない）") && !app.Grid.Visible, "the view menu hides the floor grid");
            ui.MenuBar.OpenByTitle("表示");
            yield return Frames(2);
            Check(ui.MenuBar.Invoke("床の格子（撮影には写らない）") && app.Grid.Visible, "the view menu shows the floor grid again");

            Check(ui.WorkspaceOnRight && ui.ParameterPanel.worldBound.xMax < ui.Outliner.worldBound.xMin,
                $"by default the workspace is on the right and the inspector on the left ({ui.ParameterPanel.worldBound.xMax:F0} < {ui.Outliner.worldBound.xMin:F0})");
            ui.MenuBar.OpenByTitle("表示");
            yield return Frames(2);
            CheckTextFit("view menu");
            Check(ui.MenuBar.Invoke("ワークスペースを左・インスペクタを右に置く") && !ui.WorkspaceOnRight, "the view menu moves the workspace to the left");
            yield return Frames(3);
            Check(ui.Outliner.worldBound.xMax < ui.ParameterPanel.worldBound.xMin, "after swapping, the workspace is left of the inspector");
            yield return Shot("28_layout_classic");
            // 入れ替えた後も、境目のドラッグはビューポートから離れる向きで広がる
            yield return DragSplitter(app, ui.PanelSplitter, ui.ParameterPanel, -120f, "parameter panel (swapped)");
            yield return DragSplitter(app, ui.OutlinerSplitter, ui.Outliner, 80f, "outliner (swapped)");
            PlayerPrefs.DeleteKey("ui.panelWidth");
            PlayerPrefs.DeleteKey("ui.outlinerWidth");
            ui.ParameterPanel.style.width = StyleKeyword.Null;
            ui.Outliner.style.width = StyleKeyword.Null;
            ui.MenuBar.OpenByTitle("表示");
            yield return Frames(2);
            Check(ui.MenuBar.Invoke("ワークスペースを右・インスペクタを左に置く") && ui.WorkspaceOnRight, "the view menu puts the workspace back on the right");
            yield return Frames(3);
            Check(ui.ParameterPanel.worldBound.xMax < ui.Outliner.worldBound.xMin, "the workspace is on the right again");

            // ワークスペースファイル: 保存 → 新しいワークスペース → 開く → 取り消し
            var wsPath = Path.Combine(outDir, "テスト舞台." + StudioApp.WorkspaceExtension);
            if (File.Exists(wsPath)) File.Delete(wsPath);
            var count0 = app.Objects.Items.Count;
            var key0 = app.Stage.KeyIntensity;
            Check(count0 > 0, $"there are objects to save ({count0})");
            Check(app.SaveWorkspaceFile(wsPath) && File.Exists(wsPath) && app.CurrentWorkspacePath == wsPath, "the workspace is saved to a file");
            Check(ui.Outliner.TitleText == "テスト舞台", $"the workspace header shows the file name ({ui.Outliner.TitleText})");
            app.Stage.KeyIntensity = key0 + 0.7f;
            app.Stage.Apply();
            app.NewWorkspace();
            yield return Frames(2);
            Check(app.Objects.Items.Count == 0 && Mathf.Abs(app.Stage.KeyIntensity - 1f) < 1e-4f && app.CurrentWorkspacePath == null && ui.Outliner.TitleText == "ワークスペース",
                $"new workspace clears objects and lights ({app.Objects.Items.Count} objects, key {app.Stage.KeyIntensity:F2})");
            Check(app.OpenWorkspace(wsPath), "the workspace file opens");
            yield return Frames(3);
            Check(app.Objects.Items.Count == count0 && Mathf.Abs(app.Stage.KeyIntensity - key0) < 1e-4f && app.CurrentWorkspacePath == wsPath,
                $"opening the workspace brings back the objects and lights ({app.Objects.Items.Count} objects, key {app.Stage.KeyIntensity:F2})");
            yield return Shot("29_workspace_opened");
            yield return Keys(Key.LeftCtrl, Key.Z);
            Check(app.Objects.Items.Count == 0, $"undo goes back to before opening the workspace ({app.Objects.Items.Count})");
            yield return PoseTabTest(app);
            yield return SnapTest(app);
            yield return PerspectiveTest(app);
            app.OpenWorkspace(wsPath);
            yield return Frames(2);
            // ワークスペースファイルではないものは開かない（今の物体はそのまま）
            var badPath = Path.Combine(outDir, "壊れた." + StudioApp.WorkspaceExtension);
            File.WriteAllText(badPath, "{\"hello\":1}");
            Check(!app.OpenWorkspace(badPath) && ui.IsModalOpen && app.Objects.Items.Count == count0, "a broken workspace file is refused and the objects stay");
            ui.CloseModal(false);
            // ファイルメニューにワークスペースの項目がある（文字が見切れない）
            ui.MenuBar.OpenByTitle("ファイル");
            yield return Frames(2);
            CheckTextFit("file menu");
            yield return Shot("30_file_menu_workspace");
            ui.ClosePopup();
            yield return Frames(2);
        }

        /// <summary>ポーズタブ: プリセットごとにボタンがあり、押すと当たる。全プリセットを一枚の画像（poses_atlas.png）に並べて残す</summary>
        static IEnumerator PoseTabTest(StudioApp app)
        {
            var m = app.Model;
            var savedPose = m.ToPoseData("", true);
            var rootPos = m.Root.position;
            var rootRot = m.Root.rotation;
            var rig = app.CameraRig;
            var (pivot, yaw, pitch, dist) = (rig.Pivot, rig.Yaw, rig.Pitch, rig.Distance);

            app.UI.SelectTab(StudioUI.TabPose);
            yield return Frames(3);
            yield return Shot("31_pose_tab");
            var buttons = app.UI.Root.Query<Button>().Where(b => b.name != null && b.name.StartsWith("pose-preset:")).ToList();
            Check(buttons.Count == PoseLibrary.Presets.Length, $"the pose tab has a button for every preset ({buttons.Count}/{PoseLibrary.Presets.Length})");
            var jump = buttons.Find(b => b.name == "pose-preset:ジャンプ");
            if (jump != null)
            {
                using (var e = NavigationSubmitEvent.GetPooled()) { e.target = jump; jump.SendEvent(e); }
                yield return Frames(2);
            }
            Check(app.UI.StatusText.Contains("ジャンプ"), $"pressing a pose button applies it ({app.UI.StatusText})");
            app.UI.SelectTab(StudioUI.TabParts);
            yield return Frames(2);
            CheckTextFit("parts tab");

            // 全プリセットを 8 列で並べた画像
            const int tw = 200, th = 300, cols = 8;
            var rows = (PoseLibrary.Presets.Length + cols - 1) / cols;
            var atlas = new Texture2D(tw * cols, th * rows, TextureFormat.RGBA32, false);
            var names = new List<string>();
            for (var i = 0; i < PoseLibrary.Presets.Length; i++)
            {
                var preset = PoseLibrary.Presets[i];
                app.ApplyPreset(preset);
                rig.Set(m.Root.position + Vector3.up * 0.75f, m.Root.eulerAngles.y + 180f + 55f, 6f, 4.8f);
                // 揺れもの（髪・スカート）が落ち着くまで待つ
                yield return Frames(40);
                var tex = app.Capture.Render(tw, th, false, 1);
                atlas.SetPixels((i % cols) * tw, (rows - 1 - i / cols) * th, tw, th, tex.GetPixels());
                File.WriteAllBytes(Path.Combine(outDir, $"pose_{i:D2}.png"), tex.EncodeToPNG());
                UnityEngine.Object.Destroy(tex);
                names.Add($"{i}: {preset.Category} / {preset.Name}");
            }
            atlas.Apply();
            File.WriteAllBytes(Path.Combine(outDir, "poses_atlas.png"), atlas.EncodeToPNG());
            File.WriteAllLines(Path.Combine(outDir, "poses_atlas.txt"), names);
            UnityEngine.Object.Destroy(atlas);

            m.ApplyPose(savedPose, StudioModel.ApplyParts.All);
            m.Root.SetPositionAndRotation(rootPos, rootRot);
            rig.Set(pivot, yaw, pitch, dist);
            yield return Frames(2);
        }

        /// <summary>
        /// パース表示: 入れると画角が広がり、中心の部位を向いてそこを回る中心にし、その部位の見た目の大きさは変わらない。
        /// 強さを変えても同じ。中心を変えると向き直す。やめると元の画角に戻る
        /// </summary>
        static IEnumerator PerspectiveTest(StudioApp app)
        {
            var m = app.Model;
            var rig = app.CameraRig;
            app.FrameCamera("全身");
            yield return Frames(2);
            var fov0 = rig.FieldOfView;
            var camPos0 = rig.transform.position;
            app.SetPerspectiveTarget(Array.FindIndex(StudioApp.PerspectiveTargets, p => p.Label == "右手"));
            app.SetPerspectiveFov(75f);
            var hand = m.GetBone(HumanBodyBones.RightHand).position;
            // 見た目の大きさ ∝ 1 / (距離 × tan(画角/2))
            float Size(float dist) => 1f / (dist * Mathf.Tan(rig.FieldOfView * 0.5f * Mathf.Deg2Rad));
            var size0 = Size(Vector3.Distance(camPos0, hand));
            app.TogglePerspective();
            yield return Frames(2);
            var size1 = Size(Vector3.Distance(rig.transform.position, hand));
            Check(app.PerspectiveMode && Mathf.Abs(rig.FieldOfView - 75f) < 0.1f && Vector3.Distance(rig.Pivot, hand) < 0.01f,
                $"perspective widens the view and centers on the right hand (fov {rig.FieldOfView:F0}, pivot off {Vector3.Distance(rig.Pivot, hand):F3} m)");
            Check(Mathf.Abs(size1 / size0 - 1f) < 0.02f, $"the right hand keeps its size on screen ({size1 / size0:F3})");
            app.SetPerspectiveFov(95f);
            yield return Frames(2);
            var size2 = Size(Vector3.Distance(rig.transform.position, hand));
            Check(Mathf.Abs(rig.FieldOfView - 95f) < 0.1f && Mathf.Abs(size2 / size0 - 1f) < 0.02f, $"a stronger perspective still keeps the hand size ({size2 / size0:F3})");
            yield return Shot("35_perspective");
            CheckTextFit("perspective panel");
            app.SetPerspectiveTarget(Array.FindIndex(StudioApp.PerspectiveTargets, p => p.Label == "顔"));
            yield return Frames(2);
            var head = m.GetBone(HumanBodyBones.Head).position;
            Check(Vector3.Distance(rig.Pivot, head) < 0.01f, "choosing the face re-centers on the head");
            yield return Shot("36_perspective_face");
            app.TogglePerspective();
            yield return Frames(2);
            Check(!app.PerspectiveMode && Mathf.Abs(rig.FieldOfView - fov0) < 0.1f, $"turning it off restores the field of view ({rig.FieldOfView:F0} / {fov0:F0})");
            app.FrameCamera("全身");
            yield return Frames(2);
        }

        /// <summary>
        /// 吸着: 選んでから V で吸着先選びが始まり、黄色い点が出る。左手を左の腰の面に付ける（手のひらが面に触れ、指が曲がる、手の向きは前腕に合う）・
        /// 付けたら終わる・取り消しで戻る・手の向きを合わせないオプション・物体（箱・FBX）を頭や肩に吸着してボーンに付ける
        /// </summary>
        static IEnumerator SnapTest(StudioApp app)
        {
            var m = app.Model;
            var savedPose = m.ToPoseData("", true);
            app.ApplyPreset(Array.Find(PoseLibrary.Presets, p => p.Name == "T ポーズ"));
            yield return Frames(2);
            app.DeselectAll();
            yield return Keys(Key.V);
            Check(!app.SnapPicking && app.UI.StatusText.Contains("選んでから"), "V with nothing selected asks to select first");
            app.Select(HumanBodyBones.LeftIndexIntermediate);
            Check(app.SnapLimb == HumanBodyBones.LeftHand, "selecting a finger snaps its hand");
            yield return Keys(Key.V);
            Check(app.SnapPicking && app.SnapDots.CandidateCount > 3000, $"V starts picking and finds fine dot spots on snappable surfaces ({app.SnapDots.CandidateCount} spots)");
            var hand = m.GetBone(HumanBodyBones.LeftHand);
            var before = hand.position;
            var hips = m.GetBone(HumanBodyBones.Hips);
            var side = -m.Root.right;
            var waist = m.GetBone(HumanBodyBones.Spine);
            app.FrameCamera("全身");
            app.CameraRig.Set(waist.position, m.Root.eulerAngles.y + 180f - 55f, 5f, 1.3f);
            // 揺れ物（髪）が落ち着き、点が焼き直される（1 秒ごと）のを待つ
            yield return new WaitForSecondsRealtime(2.5f);
            yield return Frames(2);
            // 点はカーソルの近くにだけ出る: 腰の上にカーソルを置くと点が出て、何もない所では出ない
            app.SnapPreviewAt = (Vector2)app.Camera.WorldToScreenPoint(waist.position + side * 0.12f);
            yield return Frames(3);
            var near = app.SnapDots.Count;
            app.SnapPreviewAt = new Vector2(8f, 8f);
            yield return Frames(3);
            var far = app.SnapDots.Count;
            Check(near > 20 && near < app.SnapDots.CandidateCount / 4 && far == 0, $"dots show only near the cursor ({near} near, {far} far from the body, {app.SnapDots.CandidateCount} spots)");
            app.SnapPreviewAt = (Vector2)app.Camera.WorldToScreenPoint(waist.position + side * 0.12f);
            yield return Frames(3);
            yield return Shot("33_snap_dots");
            app.SnapPreviewAt = null;
            // 左（モデルの -X。VRM は +Z を向くので左は -X）の外から腰の横へ水平に光線を当てる。手前の左腕は自分の腕なので無視される
            var ray = new Ray(waist.position + side * 1.2f, -side);
            var t0 = Time.realtimeSinceStartup;
            var ok = app.SnapSelected(ray);
            var ms = (Time.realtimeSinceStartup - t0) * 1000f;
            yield return Frames(2);
            Check(!app.SnapPicking && app.SnapDots.Count == 0 && app.SnapDots.CandidateCount == 0, "snapping ends the picking and hides the dots");
            var middle = m.GetBone(HumanBodyBones.LeftMiddleProximal);
            var palm = (hand.position + middle.position) * 0.5f;
            var distToHip = Vector3.Distance(palm, app.LastSnapPoint);
            Check(ok && app.UI.StatusText.Contains("吸着") && !app.UI.StatusText.Contains("ひじ"), $"clicking the hip snaps the left hand ({app.UI.StatusText}, {ms:F0} ms)");
            Check(Vector3.Distance(before, hand.position) > 0.2f && distToHip < 0.05f, $"the palm lands on the clicked point ({distToHip:F3} m)");
            // 手の向きは前腕の向き（面に沿わせたもの）に合う
            var normal = (Vector3)side;
            var elbow = m.GetBone(HumanBodyBones.LeftLowerArm);
            var forearm = Vector3.ProjectOnPlane(hand.position - elbow.position, normal);
            var fingers = Vector3.ProjectOnPlane(middle.position - hand.position, normal);
            var bend = Vector3.Angle(forearm, fingers);
            Check(bend < 20f, $"the hand follows the forearm ({bend:F0}°)");
            var curls = m.GetHand(true).curl;
            Log($"  snapped finger curls: {string.Join(", ", curls.Select(c => c.ToString("F2")))}");
            yield return Frames(20);
            yield return Shot("32_snap_hand_hip");
            yield return Keys(Key.LeftCtrl, Key.Z);
            Check(Vector3.Distance(before, hand.position) < 0.01f, "undo brings the hand back");
            // 手の向きを合わせないオプション: 吸着はするが、前腕には合わせない
            app.ToggleSnapAlignHand();
            Check(!app.SnapAlignHand, "the hand-alignment option can be turned off");
            Check(app.SnapSelected(ray) && Vector3.Distance(Vector3.ProjectOnPlane(hand.position, normal), Vector3.ProjectOnPlane(app.LastSnapPoint, normal)) < 0.15f, "snapping without alignment still works");
            Log($"  bend without alignment: {Vector3.Angle(Vector3.ProjectOnPlane(hand.position - elbow.position, normal), Vector3.ProjectOnPlane(middle.position - hand.position, normal)):F0}°");
            yield return Keys(Key.LeftCtrl, Key.Z);
            app.ToggleSnapAlignHand();
            // 何もない所では吸着しない
            Check(!app.SnapSelected(new Ray(hips.position + Vector3.up * 5f, Vector3.up)), "snapping at empty space does nothing");
            // Esc でやめる
            yield return Keys(Key.V);
            yield return Keys(Key.Escape);
            Check(!app.SnapPicking, "Esc cancels the picking");

            // 物体: 箱を頭の上に吸着すると、底が頭に付き、頭のボーンに付く
            var head = m.GetBone(HumanBodyBones.Head);
            var box = app.AddObject(SceneObjectKind.Box);
            app.EditObject(box, d => d.scale = Vector3.one * 0.12f, null);
            yield return Keys(Key.V);
            Check(app.SnapPicking, "V starts picking for a selected object");
            var top = m.GetBounds().max.y;
            var headRay = new Ray(new Vector3(head.position.x, top + 1f, head.position.z), Vector3.down);
            Check(app.SnapSelected(headRay), $"the box snaps onto the head ({app.UI.StatusText})");
            yield return Frames(2);
            var bottom = box.Transform.TransformPoint(new Vector3(0f, -0.5f, 0f));
            Check(box.Data.IsAttached && Vector3.Distance(bottom, app.LastSnapPoint) < 0.01f, $"the box sits on the clicked point and is attached ({(box.Data.IsAttached ? BoneInfo.DisplayName(box.Data.AttachedBone) : "none")}, {Vector3.Distance(bottom, app.LastSnapPoint):F3} m)");
            var boxBefore = box.Transform.position;
            var neck = m.GetBone(HumanBodyBones.Neck) ?? head;
            var neckRot = neck.localRotation;
            neck.localRotation = Quaternion.Euler(0f, 0f, 30f) * neckRot;
            yield return Frames(2);
            Check(Vector3.Distance(boxBefore, box.Transform.position) > 0.03f, "the snapped box follows the head");
            neck.localRotation = neckRot;
            app.DeleteObject(box);

            // FBX: 読み込んで、左腕（T ポーズで横に伸ばした腕のひじの上）に吸着する（このマシンにサンプルがあるときだけ）
            const string fbx = @"D:\Dev\UE\drpg01 5.8\SourceArt\MassageGame\fbx\SM_aroma_candle.fbx";
            if (System.IO.File.Exists(fbx))
            {
                var model = app.AddModelFile(fbx);
                Check(model != null && model.IsModel && model.Filter.sharedMesh.vertexCount > 0, $"an FBX loads as an object ({(model != null ? model.Filter.sharedMesh.vertexCount : 0)} vertices, {(model != null ? model.Renderer.sharedMaterials.Length : 0)} materials, size {(model != null ? model.Renderer.bounds.size.ToString("F2") : "-")})");
                if (model != null)
                {
                    yield return Keys(Key.V);
                    var shoulder = m.GetBone(HumanBodyBones.LeftLowerArm);
                    Check(app.SnapSelected(new Ray(shoulder.position + Vector3.up * 1f, Vector3.down)) && model.Data.IsAttached && model.Data.AttachedBone != HumanBodyBones.Head, $"the FBX snaps onto the arm ({app.UI.StatusText})");
                    app.FrameCamera("全身");
                    app.CameraRig.Set(shoulder.position, m.Root.eulerAngles.y + 180f - 30f, 15f, 1.0f);
                    yield return Frames(10);
                    yield return Shot("34_snap_fbx_arm");
                    app.DeleteObject(model);
                }
            }
            else Log("  (FBX sample not found, skipped)");
            m.ApplyPose(savedPose, StudioModel.ApplyParts.All);
            app.FrameCamera("全身");
            yield return Frames(2);
        }

        /// <summary>エフェクト: 種類ごとに粒が出る・右手に火球・手を動かすと付いてくる・保存して戻せる・止められる・取り消せる</summary>
        static IEnumerator EffectTest(StudioApp app, StudioModel m)
        {
            var before = app.Objects.Items.Count;
            var made = new List<SceneObject>();
            for (var k = SceneObjectKind.Fire; k <= SceneObjectKind.Sparkles; k++) made.Add(app.AddObject(k));
            yield return Frames(5);
            var empty = made.Where(fx => fx.Effect == null || fx.Effect.Systems.Sum(ps => ps.particleCount) == 0).Select(fx => fx.Name).ToList();
            Check(empty.Count == 0, $"every effect kind shows particles (empty: {string.Join(", ", empty)})");
            Check(made.All(fx => fx.Data.IsEffect && app.UI.Outliner.RowFor(fx) != null), "effects are listed in the workspace");
            var glow = made.First(fx => fx.Data.kind == SceneObjectKind.Fire);
            Check(glow.Effect.Glow.enabled && glow.Effect.Glow.intensity > 0f, "fire lights its surroundings");
            app.FrameCamera("全身");
            yield return Frames(10);
            yield return Shot("26_effects");
            foreach (var fx in made) app.DeleteObject(fx);
            Check(app.Objects.Items.Count == before, "effects can be deleted");

            // 右手に火球
            var ball = app.AddFireballInHand();
            yield return Frames(3);
            var rh = m.GetBone(HumanBodyBones.RightHand);
            var near = Vector3.Distance(ball.Transform.position, rh.position);
            Check(ball.Data.IsAttached && ball.Data.AttachedBone == HumanBodyBones.RightHand && near < 0.35f, $"「右手に火球」puts a fireball at the right hand ({near * 100f:F0} cm)");
            var offset0 = rh.InverseTransformPoint(ball.Transform.position);
            app.MoveEffector(HumanBodyBones.RightHand, rh.position + m.Root.TransformDirection(new Vector3(0f, 0.25f, 0.2f)));
            yield return Frames(3);
            var follow = Vector3.Distance(rh.InverseTransformPoint(ball.Transform.position), offset0);
            Check(follow < 0.005f, $"the fireball follows the hand when the arm moves ({follow * 1000f:F1} mm)");
            app.SelectObject(ball);
            app.FrameCamera("上半身");
            yield return Frames(10);
            yield return Shot("27_fireball_in_hand");
            var shotPath = Path.Combine(outDir, "capture_fireball.png");
            File.WriteAllBytes(shotPath, app.Capture.Render(540, 675, false, 1).EncodeToPNG());

            // G で少しずらすと、ずらした場所のまま手に付いてくる
            app.SelectObject(ball);
            yield return Frames(2);
            yield return Keys(Key.G);
            yield return Keys(Key.Z);
            yield return Keys(Key.Digit1);
            yield return Keys(Key.Enter);
            yield return Frames(2);
            var offset1 = rh.InverseTransformPoint(ball.Transform.position);
            app.MoveEffector(HumanBodyBones.RightHand, rh.position + m.Root.TransformDirection(new Vector3(0f, -0.15f, 0.1f)));
            yield return Frames(3);
            var follow2 = Vector3.Distance(rh.InverseTransformPoint(ball.Transform.position), offset1);
            Check(Vector3.Distance(offset1, offset0) > 0.05f && follow2 < 0.005f, $"a moved fireball keeps its new place on the hand ({follow2 * 1000f:F1} mm)");

            // 保存して戻すと、手に付いたまま
            var json = app.WorkspaceJson();
            app.AttachObject(ball, null);
            app.EditObject(ball, d => d.position = Vector3.zero, null);
            Check(app.ApplyWorkspaceJson(json), "workspace with an effect loads");
            yield return Frames(3);
            var restored = app.Objects.Items.FirstOrDefault(o => o.Data.kind == SceneObjectKind.Fireball);
            Check(restored != null && restored.Data.IsAttached && Vector3.Distance(rh.InverseTransformPoint(restored.Transform.position), offset1) < 0.005f,
                "a saved fireball comes back attached to the hand");
            ball = restored ?? ball;

            // 止める
            app.EditObject(ball, d => d.paused = true, null);
            yield return Frames(5);
            var count = ball.Effect.Systems.Sum(ps => ps.particleCount);
            yield return Frames(10);
            Check(ball.Effect.Systems.All(ps => ps.isPaused) && count > 0 && ball.Effect.Systems.Sum(ps => ps.particleCount) == count, "pausing freezes the effect");

            // 設定ページ（文字の見切れも調べる）
            app.SelectObject(ball);
            app.FrameCamera("上半身");
            yield return Frames(5);
            yield return Shot("27b_effect_settings");

            // 取り消すと火球が消える（追加と持たせるは 1 回の取り消し）
            app.DeleteObject(ball);
            var b2 = app.AddFireballInHand();
            yield return Frames(2);
            app.Undo();
            yield return Frames(2);
            Check(app.Objects.Find(b2.Id) == null, "undo removes the fireball in one step");
        }

        static Color AverageColor(StudioApp app)
        {
            var tex = app.Capture.Render(192, 240, false, 1);
            var px = tex.GetPixels();
            UnityEngine.Object.Destroy(tex);
            var sum = Color.clear;
            foreach (var c in px) sum += c;
            return sum / px.Length;
        }

        static IEnumerator DragMouse(Vector2 from, Vector2 to)
        {
            yield return MouseAt(from, false);
            yield return MouseAt(from, true);
            for (var i = 1; i <= 6; i++) yield return MouseAt(Vector2.Lerp(from, to, i / 6f), true);
            yield return MouseAt(to, false);
        }

        static IEnumerator MouseAt(Vector2 position, bool leftDown)
        {
            var state = new MouseState { position = position };
            if (leftDown) state = state.WithButton(MouseButton.Left);
            InputSystem.QueueStateEvent(mouse, state);
            yield return null;
            yield return null;
        }

        static IEnumerator Keys(params Key[] keys)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
        }

        static bool SamePose(StudioModel.Snapshot a, StudioModel.Snapshot b, bool compareExpressions = true)
        {
            foreach (var kv in a.Rotations)
            {
                if (!b.Rotations.TryGetValue(kv.Key, out var q)) return false;
                if (Quaternion.Angle(kv.Value, q) > 0.05f)
                {
                    Log($"  differs: {kv.Key} {Quaternion.Angle(kv.Value, q):F3} deg");
                    return false;
                }
            }
            if (Vector3.Distance(a.Hips, b.Hips) > 0.0005f)
            {
                Log($"  differs: hips {a.Hips} vs {b.Hips}");
                return false;
            }
            if (compareExpressions)
            {
                for (var i = 0; i < a.Expressions.Count; i++)
                {
                    if (Mathf.Abs(a.Expressions[i].Value - b.Expressions[i].Value) > 0.001f) return false;
                }
            }
            return true;
        }

        static void Save(StudioApp app, string name, int w, int h, bool transparent)
        {
            var tex = app.Capture.Render(w, h, transparent, 1);
            File.WriteAllBytes(Path.Combine(outDir, name + ".png"), tex.EncodeToPNG());
            UnityEngine.Object.Destroy(tex);
        }

        static IEnumerator Shot(string name)
        {
            var path = Path.Combine(outDir, "screen_" + name + ".png");
            // ウィンドウなし（-batchmode）では画面を写せないので、カメラと UI を別々に描いて重ねる
            if (Application.isBatchMode && current != null && current.UI != null) yield return OffscreenShot(path);
            else
            {
                ScreenCapture.CaptureScreenshot(path);
                yield return null;
                yield return null;
            }
            CheckTextFit(name);
        }

        /// <summary>カメラの絵の上に、UI を透明な背景で描いたものを重ねて PNG にする</summary>
        static IEnumerator OffscreenShot(string path)
        {
            var w = Screen.width;
            var h = Screen.height;
            var ps = current.UI.PanelSettings;
            var uiRT = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
            var camRT = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
            var prevClear = ps.clearColor;
            var prevClearValue = ps.colorClearValue;
            ps.targetTexture = uiRT;
            ps.clearColor = true;
            ps.colorClearValue = Color.clear;
            yield return null;
            yield return null;

            var cam = current.Camera;
            var prevTarget = cam.targetTexture;
            var rect = cam.pixelRect;
            cam.targetTexture = camRT;
            cam.pixelRect = rect;
            cam.Render();
            cam.targetTexture = prevTarget;
            cam.pixelRect = rect;

            var ui = Read(uiRT);
            var scene = Read(camRT);
            ps.targetTexture = null;
            ps.clearColor = prevClear;
            ps.colorClearValue = prevClearValue;
            var a = ui.GetPixels32();
            var b = scene.GetPixels32();
            for (var i = 0; i < a.Length; i++)
            {
                var t = a[i].a / 255f;
                b[i] = new Color32(
                    (byte)(a[i].r * t + b[i].r * (1 - t)),
                    (byte)(a[i].g * t + b[i].g * (1 - t)),
                    (byte)(a[i].b * t + b[i].b * (1 - t)),
                    255);
            }
            scene.SetPixels32(b);
            File.WriteAllBytes(path, scene.EncodeToPNG());
            UnityEngine.Object.Destroy(ui);
            UnityEngine.Object.Destroy(scene);
            uiRT.Release();
            camRT.Release();
            UnityEngine.Object.Destroy(uiRT);
            UnityEngine.Object.Destroy(camRT);
            yield return null;
        }

        static Texture2D Read(RenderTexture rt)
        {
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            return tex;
        }

        /// <summary>
        /// 画面に見えている文字がすべて枠に収まっているか（見切れ・はみ出し・省略記号がないか）を調べる。
        /// 画面写真を撮るたびに呼ぶ。スクロールで見えていない部分は対象外
        /// </summary>
        static void CheckTextFit(string state)
        {
            var root = current != null && current.UI != null ? current.UI.Root : null;
            if (root == null) return;
            var problems = new List<string>();
            root.Query<TextElement>().ForEach(te =>
            {
                var text = te.text;
                if (string.IsNullOrEmpty(text) || !IsShown(te)) return;
                // 文字は余白も使って描かれるので、枠の内側（余白を含む）と比べる
                var st = te.resolvedStyle;
                var r = te.contentRect;
                r = Rect.MinMaxRect(r.xMin - st.paddingLeft, r.yMin - st.paddingTop, r.xMax + st.paddingRight, r.yMax + st.paddingBottom);
                // 文字があるのに大きさが 0 なのは、余白などに押しつぶされて消えている
                if (float.IsNaN(r.width) || r.width < 1f || r.height < 1f)
                {
                    problems.Add($"「{text}」({Describe(te)}) is squashed to {r.width:F0}x{r.height:F0}");
                    return;
                }
                var wraps = st.whiteSpace == WhiteSpace.Normal;
                var size = wraps
                    ? te.MeasureTextSize(text, r.width, VisualElement.MeasureMode.Exactly, 0, VisualElement.MeasureMode.Undefined)
                    : te.MeasureTextSize(text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined);
                var name = $"「{text.Replace("\n", " ")}」({Describe(te)})";
                // 「…」で省略する欄（長い名前）は、横に収まらなくても意図どおり
                var ellipsis = st.textOverflow == TextOverflow.Ellipsis;
                if (!wraps && !ellipsis && size.x > r.width + 1f) problems.Add($"{name} width {size.x:F0}>{r.width:F0}");
                if (size.y > r.height + 1f) problems.Add($"{name} height {size.y:F0}>{r.height:F0}");

                // 親の枠からのはみ出し（スクロールの中は、見えている範囲だけを見る）
                var wb = te.worldBound;
                for (var p = te.hierarchy.parent; p != null; p = p.hierarchy.parent)
                {
                    if (p.ClassListContains("unity-scroll-view__content-container")) break;
                    if (p.resolvedStyle.position == Position.Absolute && p.ClassListContains("popup-layer")) break;
                    var pb = p.worldBound;
                    if (wb.xMin < pb.xMin - 1f || wb.xMax > pb.xMax + 1f || wb.yMin < pb.yMin - 1f || wb.yMax > pb.yMax + 1f)
                    {
                        problems.Add($"{name} sticks out of {Describe(p)}");
                        break;
                    }
                }
            });
            Check(problems.Count == 0, $"[{state}] all visible text fits ({problems.Count} problems)");
            foreach (var p in problems) Log("    " + p);
        }

        static bool IsShown(VisualElement e)
        {
            for (var v = e; v != null; v = v.hierarchy.parent)
            {
                var s = v.resolvedStyle;
                if (s.display == DisplayStyle.None || s.visibility == Visibility.Hidden || s.opacity < 0.01f) return false;
            }
            return true;
        }

        static string Describe(VisualElement e)
        {
            var cls = string.Join(".", e.GetClasses());
            return string.IsNullOrEmpty(cls) ? e.GetType().Name : e.GetType().Name + "." + cls;
        }

        static IEnumerator Frames(int n)
        {
            for (var i = 0; i < n; i++) yield return null;
        }

        static void Check(bool ok, string what)
        {
            if (!ok) failures++;
            Log((ok ? "PASS " : "FAIL ") + what);
        }

        static void Log(string s)
        {
            Debug.Log("[AutoTest] " + s);
            log.AppendLine(s);
        }

        static void Finish()
        {
            Log(failures == 0 ? "ALL PASSED" : $"{failures} FAILED");
            File.WriteAllText(Path.Combine(outDir, "autotest.log"), log.ToString());
            Application.Quit(failures == 0 ? 0 : 1);
        }
    }
}
