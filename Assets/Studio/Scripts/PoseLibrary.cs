using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace PosingStudio
{
    /// <summary>
    /// 組み込みのポーズ。体は正規化ボーンの角度、手は HandParams で持つ。
    /// 顔や腰に手を添えるポーズは角度だけでは体格によってずれるので、IK の目標（Targets）で手の位置を決める
    /// </summary>
    public sealed class PresetPose
    {
        public string Name;
        /// <summary>ポーズタブでの分類</summary>
        public string Category;
        /// <summary>メニューバーの「ポーズ」にも出す（よく使うもの）</summary>
        public bool InMenu;
        /// <summary>当てた後、一番低い関節を床に着ける（床に座る・ひざをつくポーズ）</summary>
        public bool Ground;
        public PoseData Body;
        public HandParams Left;
        public HandParams Right;
        public readonly List<IkTarget> Targets = new List<IkTarget>();
    }

    /// <summary>
    /// 手足を置く位置。Anchor ボーンからのずれ（モデル空間・腰の高さ 0.85m の体格でのメートル）と、
    /// 末端のモデル空間での向き。どちらも実際の向き（キャラクターの右が +X）で書く
    /// </summary>
    public sealed class IkTarget
    {
        public const float ReferenceHipsHeight = 0.85f;

        public HumanBodyBones Effector;
        public HumanBodyBones Anchor;
        public Vector3 Offset;
        public Quaternion? Rotation;

        public IkTarget Mirrored() => new IkTarget
        {
            Effector = BoneInfo.Mirror(Effector),
            Anchor = BoneInfo.Mirror(Anchor),
            Offset = new Vector3(-Offset.x, Offset.y, Offset.z),
            Rotation = Rotation.HasValue ? BoneInfo.MirrorRotation(Rotation.Value) : (Quaternion?)null,
        };
    }

    public sealed class UserPoseEntry
    {
        public string Name;
        public string JsonPath;
        public string ThumbnailPath;
        public DateTime Modified;
    }

    /// <summary>組み込みポーズと、ユーザーが保存したポーズ（persistentDataPath/Poses）の一覧</summary>
    public static class PoseLibrary
    {
        public static readonly HandParams HandRelaxed = HandParams.Of(0.25f, 0.2f, 0.3f, 0.36f, 0.42f, 0.1f);
        public static readonly HandParams HandOpen = HandParams.Of(0f, 0f, 0f, 0f, 0f, 0.6f);
        public static readonly HandParams HandFist = HandParams.Of(0.75f, 1f, 1f, 1f, 1f, 0f);
        public static readonly HandParams HandPeace = HandParams.Of(0.8f, 0f, 0f, 1f, 1f, 0.9f);
        public static readonly HandParams HandPoint = HandParams.Of(0.7f, 0f, 1f, 1f, 1f, 0f);
        public static readonly HandParams HandGrip = HandParams.Of(0.5f, 0.6f, 0.6f, 0.6f, 0.6f, 0f);
        public static readonly HandParams HandOk = HandParams.Of(0.65f, 0.65f, 0.05f, 0.15f, 0.2f, 0.4f);
        public static readonly HandParams HandThumbsUp = HandParams.Of(-0.2f, 1f, 1f, 1f, 1f, 0f);
        public static readonly HandParams HandFlat = HandParams.Of(0f, 0f, 0f, 0f, 0f, 0f);

        public static readonly (string name, HandParams hand)[] HandPresets =
        {
            ("自然", HandRelaxed),
            ("パー", HandOpen),
            ("グー", HandFist),
            ("ピース", HandPeace),
            ("指差し", HandPoint),
            ("握る", HandGrip),
            ("OK", HandOk),
            ("いいね", HandThumbsUp),
            ("まっすぐ", HandFlat),
        };

        /// <summary>ポーズタブに並べる分類の順番</summary>
        public static readonly string[] Categories = { "基本", "立つ", "ジェスチャー", "動き", "座る・しゃがむ" };

        static string category = "基本";
        static bool inMenu;

        public static readonly PresetPose[] Presets = BuildPresets();

        static PresetPose[] BuildPresets()
        {
            var list = new List<PresetPose>();

            category = "基本"; inMenu = true;
            list.Add(Make("T ポーズ", HandFlat, HandFlat, p => { }));

            list.Add(Make("A ポーズ", HandRelaxed, HandRelaxed, p =>
            {
                Sym(p, HumanBodyBones.LeftUpperArm, 0, 0, -55);
            }));

            category = "立つ";
            list.Add(Make("自然に立つ", HandRelaxed, HandRelaxed, p =>
            {
                Sym(p, HumanBodyBones.LeftShoulder, 0, 0, -4);
                Sym(p, HumanBodyBones.LeftUpperArm, 0, -6, -70);
                Sym(p, HumanBodyBones.LeftLowerArm, 0, -14, 0);
                Sym(p, HumanBodyBones.LeftHand, 0, 0, -6);
                p.SetEuler(HumanBodyBones.Spine, 2, 0, 0);
                p.SetEuler(HumanBodyBones.Head, 3, 0, 0);
                Sym(p, HumanBodyBones.LeftUpperLeg, 0, 0, 2);
            }));

            list.Add(Make("片足重心", HandRelaxed, HandRelaxed, p =>
            {
                Sym(p, HumanBodyBones.LeftUpperArm, 0, -6, -72);
                Sym(p, HumanBodyBones.LeftLowerArm, 0, -16, 0);
                p.SetEuler(HumanBodyBones.Hips, 0, 6, 4);
                p.SetEuler(HumanBodyBones.Spine, 2, -3, -3);
                p.SetEuler(HumanBodyBones.Chest, 0, -2, -3);
                p.SetEuler(HumanBodyBones.Head, 4, 6, 4);
                p.SetEuler(HumanBodyBones.LeftUpperLeg, -10, 0, -2);
                p.SetEuler(HumanBodyBones.LeftLowerLeg, 18, 0, 0);
                p.SetEuler(HumanBodyBones.LeftFoot, -6, 0, 0);
                p.SetEuler(HumanBodyBones.RightUpperLeg, 0, 0, -4);
                p.hipsOffset = new Vector3(0.03f, -0.01f, 0);
            }));

            list.Add(Make("腰に手", HandGrip, HandGrip, p =>
            {
                Sym(p, HumanBodyBones.LeftUpperArm, 0, 28, -52);
                Sym(p, HumanBodyBones.LeftLowerArm, 0, -105, 0);
                Sym(p, HumanBodyBones.LeftHand, 0, 0, 10);
                p.SetEuler(HumanBodyBones.Spine, -2, 0, 0);
                Sym(p, HumanBodyBones.LeftUpperLeg, 0, 0, 5);
            }));
            {
                // 指先を前下に、手のひらを腰に当てる
                var hipHand = new IkTarget
                {
                    Effector = HumanBodyBones.RightHand,
                    Anchor = HumanBodyBones.Hips,
                    Offset = new Vector3(0.16f, 0.06f, 0f),
                    Rotation = Quaternion.Euler(30, 0, 0) * Quaternion.Euler(0, 0, -90) * Quaternion.Euler(0, -90, 0),
                };
                Last(list).Targets.Add(hipHand);
                Last(list).Targets.Add(hipHand.Mirrored());
            }

            category = "ジェスチャー";
            list.Add(Make("ピース", HandRelaxed, HandPeace, p =>
            {
                p.SetEuler(HumanBodyBones.LeftUpperArm, 0, -6, -70);
                p.SetEuler(HumanBodyBones.LeftLowerArm, 0, -14, 0);
                p.SetEuler(HumanBodyBones.RightUpperArm, 0, 45, 55);
                p.SetEuler(HumanBodyBones.RightLowerArm, 0, 130, 0);
                p.SetEuler(HumanBodyBones.RightHand, 0, 0, -15);
                p.SetEuler(HumanBodyBones.Head, 2, 0, 8);
            }));
            Last(list).Targets.Add(new IkTarget
            {
                Effector = HumanBodyBones.RightHand,
                Anchor = HumanBodyBones.Head,
                Offset = new Vector3(0.14f, 0f, 0.12f),
                // 指を上へ、手のひらを前へ向け、少し顔の方へ傾ける
                Rotation = Quaternion.Euler(0, 0, 15) * Quaternion.Euler(0, -90, 90),
            });

            list.Add(Make("手を振る", HandRelaxed, HandOpen, p =>
            {
                p.SetEuler(HumanBodyBones.LeftUpperArm, 0, -6, -70);
                p.SetEuler(HumanBodyBones.LeftLowerArm, 0, -14, 0);
                p.SetEuler(HumanBodyBones.RightUpperArm, 0, 15, 25);
                p.SetEuler(HumanBodyBones.RightLowerArm, 0, 0, -100);
                p.SetEuler(HumanBodyBones.RightHand, 0, 0, -10);
                p.SetEuler(HumanBodyBones.Head, 0, 0, 5);
            }));

            list.Add(Make("考える", HandRelaxed, HandGrip, p =>
            {
                p.SetEuler(HumanBodyBones.RightUpperArm, 0, 50, 68);
                p.SetEuler(HumanBodyBones.RightLowerArm, 0, 140, 0);
                p.SetEuler(HumanBodyBones.RightHand, 0, 0, 25);
                p.SetEuler(HumanBodyBones.LeftUpperArm, 0, -40, -70);
                p.SetEuler(HumanBodyBones.LeftLowerArm, 0, -95, 0);
                p.SetEuler(HumanBodyBones.Head, 10, -5, 6);
                p.SetEuler(HumanBodyBones.Spine, 4, 0, 0);
            }));
            Last(list).Targets.Add(new IkTarget
            {
                Effector = HumanBodyBones.RightHand,
                Anchor = HumanBodyBones.Head,
                Offset = new Vector3(0.02f, -0.13f, 0.1f),
                // あごの下で、手のひらを顔の方へ
                Rotation = Quaternion.Euler(0, 90, 90),
            });
            Last(list).Targets.Add(new IkTarget
            {
                Effector = HumanBodyBones.LeftHand,
                Anchor = HumanBodyBones.RightLowerArm,
                Offset = new Vector3(-0.02f, -0.05f, 0.02f),
                // 右ひじを手のひらで下から支える
                Rotation = Quaternion.Euler(0, 0, 180),
            });

            category = "立つ";
            list.Add(Make("腕組み", HandGrip, HandGrip, p =>
            {
                Sym(p, HumanBodyBones.LeftUpperArm, 0, -28, -66);
                Sym(p, HumanBodyBones.LeftLowerArm, 0, -118, 0);
                p.SetEuler(HumanBodyBones.LeftLowerArm, 8, -118, 0);
                p.SetEuler(HumanBodyBones.Spine, -3, 0, 0);
                p.SetEuler(HumanBodyBones.Head, -2, 0, 0);
            }));

            category = "ジェスチャー";
            list.Add(Make("ばんざい", HandOpen, HandOpen, p =>
            {
                Sym(p, HumanBodyBones.LeftUpperArm, 0, -10, 75);
                Sym(p, HumanBodyBones.LeftLowerArm, 0, -10, 0);
                p.SetEuler(HumanBodyBones.Head, -8, 0, 0);
                p.SetEuler(HumanBodyBones.Spine, -4, 0, 0);
            }));

            category = "動き";
            list.Add(Make("歩く", HandRelaxed, HandRelaxed, p =>
            {
                p.SetEuler(HumanBodyBones.LeftUpperLeg, -25, 0, 0);
                p.SetEuler(HumanBodyBones.LeftLowerLeg, 8, 0, 0);
                p.SetEuler(HumanBodyBones.LeftFoot, 10, 0, 0);
                p.SetEuler(HumanBodyBones.RightUpperLeg, 15, 0, 0);
                p.SetEuler(HumanBodyBones.RightLowerLeg, 25, 0, 0);
                p.SetEuler(HumanBodyBones.RightFoot, -5, 0, 0);
                p.SetEuler(HumanBodyBones.LeftUpperArm, 0, 22, -74);
                p.SetEuler(HumanBodyBones.LeftLowerArm, 0, -12, 0);
                p.SetEuler(HumanBodyBones.RightUpperArm, 0, 22, 74);
                p.SetEuler(HumanBodyBones.RightLowerArm, 0, 30, 0);
                p.SetEuler(HumanBodyBones.Spine, 3, 4, 0);
                p.SetEuler(HumanBodyBones.Chest, 0, 4, 0);
                p.SetEuler(HumanBodyBones.Head, 0, -6, 0);
                p.hipsOffset = new Vector3(0, -0.03f, 0);
            }));

            category = "座る・しゃがむ";
            list.Add(Make("いすに座る", HandRelaxed, HandRelaxed, p =>
            {
                Sym(p, HumanBodyBones.LeftUpperLeg, -88, 0, 4);
                Sym(p, HumanBodyBones.LeftLowerLeg, 86, 0, 0);
                Sym(p, HumanBodyBones.LeftFoot, 2, 0, 0);
                Sym(p, HumanBodyBones.LeftUpperArm, 0, -30, -72);
                Sym(p, HumanBodyBones.LeftLowerArm, 0, -38, 0);
                p.SetEuler(HumanBodyBones.Spine, 4, 0, 0);
                p.SetEuler(HumanBodyBones.Head, 4, 0, 0);
                p.hipsOffset = new Vector3(0, -0.47f, -0.05f);
            }));

            list.Add(Make("しゃがむ", HandRelaxed, HandRelaxed, p =>
            {
                Sym(p, HumanBodyBones.LeftUpperLeg, -115, 0, 12);
                Sym(p, HumanBodyBones.LeftLowerLeg, 150, 0, 0);
                Sym(p, HumanBodyBones.LeftFoot, -30, 0, 0);
                p.SetEuler(HumanBodyBones.Spine, 25, 0, 0);
                p.SetEuler(HumanBodyBones.Chest, 10, 0, 0);
                p.SetEuler(HumanBodyBones.Head, -25, 0, 0);
                Sym(p, HumanBodyBones.LeftUpperArm, 0, -55, -55);
                Sym(p, HumanBodyBones.LeftLowerArm, 0, -60, 0);
                p.hipsOffset = new Vector3(0, -0.62f, -0.05f);
            }));
            Last(list).Ground = true;


            // ---------------------------------------------------------------- 追加のポーズ（メニューバーには出さず、ポーズタブに並べる）
            inMenu = false;

            category = "立つ";
            list.Add(Make("気をつけ", HandFlat, HandFlat, p =>
            {
                Sym(p, HumanBodyBones.LeftUpperArm, 0, 0, -84);
                Sym(p, HumanBodyBones.LeftLowerArm, 0, -4, 0);
                p.SetEuler(HumanBodyBones.Spine, -2, 0, 0);
            }));

            list.Add(Make("後ろで手を組む", HandRelaxed, HandRelaxed, p =>
            {
                Sym(p, HumanBodyBones.LeftUpperArm, 0, 25, -70);
                Sym(p, HumanBodyBones.LeftLowerArm, 0, -70, 0);
                p.SetEuler(HumanBodyBones.Spine, -3, 0, 0);
                p.SetEuler(HumanBodyBones.Head, -3, 0, 4);
            }));
            BothHands(Last(list), HumanBodyBones.Hips, new Vector3(0.04f, -0.02f, -0.17f), null);

            list.Add(Make("前で手を組む", HandRelaxed, HandRelaxed, p =>
            {
                Sym(p, HumanBodyBones.LeftUpperArm, 0, -15, -72);
                Sym(p, HumanBodyBones.LeftLowerArm, 0, -60, 0);
                p.SetEuler(HumanBodyBones.Head, 6, 0, 6);
                Sym(p, HumanBodyBones.LeftUpperLeg, 0, 0, -2);
            }));
            BothHands(Last(list), HumanBodyBones.Hips, new Vector3(0.03f, -0.08f, 0.16f), null);

            list.Add(Make("片手を腰に", HandRelaxed, HandGrip, p =>
            {
                L(p, HumanBodyBones.LeftUpperArm, 0, -6, -70);
                L(p, HumanBodyBones.LeftLowerArm, 0, -14, 0);
                R(p, HumanBodyBones.LeftUpperArm, 0, 28, -52);
                R(p, HumanBodyBones.LeftLowerArm, 0, -105, 0);
                p.SetEuler(HumanBodyBones.Hips, 0, 0, 3);
                p.SetEuler(HumanBodyBones.Head, 0, 0, -4);
                p.hipsOffset = new Vector3(-0.02f, 0f, 0f);
            }));
            Last(list).Targets.Add(new IkTarget
            {
                Effector = HumanBodyBones.RightHand,
                Anchor = HumanBodyBones.Hips,
                Offset = new Vector3(0.16f, 0.06f, 0f),
                Rotation = Quaternion.Euler(30, 0, 0) * Quaternion.Euler(0, 0, -90) * Quaternion.Euler(0, -90, 0),
            });

            list.Add(Make("胸に手", HandRelaxed, HandFlat, p =>
            {
                L(p, HumanBodyBones.LeftUpperArm, 0, -6, -70);
                L(p, HumanBodyBones.LeftLowerArm, 0, -14, 0);
                R(p, HumanBodyBones.LeftUpperArm, 0, -40, -60);
                R(p, HumanBodyBones.LeftLowerArm, 0, -120, 0);
                p.SetEuler(HumanBodyBones.Head, 6, 0, 0);
            }));
            Last(list).Targets.Add(new IkTarget { Effector = HumanBodyBones.RightHand, Anchor = HumanBodyBones.Chest, Offset = new Vector3(-0.03f, 0.02f, 0.13f) });

            list.Add(Make("振り向く", HandRelaxed, HandRelaxed, p =>
            {
                Sym(p, HumanBodyBones.LeftUpperArm, 0, -6, -72);
                Sym(p, HumanBodyBones.LeftLowerArm, 0, -14, 0);
                p.SetEuler(HumanBodyBones.Spine, 0, 15, 0);
                p.SetEuler(HumanBodyBones.Chest, 0, 18, 0);
                p.SetEuler(HumanBodyBones.Neck, 0, 18, 0);
                p.SetEuler(HumanBodyBones.Head, 0, 25, 0);
            }));

            list.Add(Make("首をかしげる", HandRelaxed, HandRelaxed, p =>
            {
                Sym(p, HumanBodyBones.LeftUpperArm, 0, -6, -70);
                Sym(p, HumanBodyBones.LeftLowerArm, 0, -14, 0);
                p.SetEuler(HumanBodyBones.Neck, 0, 0, 6);
                p.SetEuler(HumanBodyBones.Head, 2, 0, 14);
            }));

            category = "ジェスチャー";
            list.Add(Make("両手ピース", HandPeace, HandPeace, p =>
            {
                Sym(p, HumanBodyBones.LeftUpperArm, 0, -45, -55);
                Sym(p, HumanBodyBones.LeftLowerArm, 0, -130, 0);
                Sym(p, HumanBodyBones.LeftHand, 0, 0, 15);
            }));
            {
                var peace = new IkTarget
                {
                    Effector = HumanBodyBones.RightHand,
                    Anchor = HumanBodyBones.Head,
                    Offset = new Vector3(0.15f, 0f, 0.12f),
                    Rotation = Quaternion.Euler(0, 0, 15) * Quaternion.Euler(0, -90, 90),
                };
                Last(list).Targets.Add(peace);
                Last(list).Targets.Add(peace.Mirrored());
            }

            list.Add(Make("指差し", HandRelaxed, HandPoint, p =>
            {
                L(p, HumanBodyBones.LeftUpperArm, 0, -6, -70);
                L(p, HumanBodyBones.LeftLowerArm, 0, -14, 0);
                R(p, HumanBodyBones.LeftUpperArm, 0, -80, 5);
                R(p, HumanBodyBones.LeftLowerArm, 0, -5, 0);
                p.SetEuler(HumanBodyBones.Chest, 0, -6, 0);
            }));

            list.Add(Make("敬礼", HandRelaxed, HandFlat, p =>
            {
                L(p, HumanBodyBones.LeftUpperArm, 0, 0, -84);
                L(p, HumanBodyBones.LeftLowerArm, 0, -4, 0);
                R(p, HumanBodyBones.LeftUpperArm, 0, -30, 10);
                R(p, HumanBodyBones.LeftLowerArm, 0, -140, 0);
            }));
            Last(list).Targets.Add(new IkTarget { Effector = HumanBodyBones.RightHand, Anchor = HumanBodyBones.Head, Offset = new Vector3(0.09f, 0.07f, 0.08f) });

            list.Add(Make("ガッツポーズ", HandRelaxed, HandFist, p =>
            {
                L(p, HumanBodyBones.LeftUpperArm, 0, -6, -70);
                L(p, HumanBodyBones.LeftLowerArm, 0, -14, 0);
                R(p, HumanBodyBones.LeftUpperArm, 0, -10, 65);
                R(p, HumanBodyBones.LeftLowerArm, 0, -35, 0);
                p.SetEuler(HumanBodyBones.Head, -6, 0, 0);
                p.SetEuler(HumanBodyBones.Spine, -3, 0, 0);
            }));

            list.Add(Make("手を挙げる", HandRelaxed, HandOpen, p =>
            {
                L(p, HumanBodyBones.LeftUpperArm, 0, -6, -70);
                L(p, HumanBodyBones.LeftLowerArm, 0, -14, 0);
                R(p, HumanBodyBones.LeftUpperArm, 0, -5, 82);
                R(p, HumanBodyBones.LeftLowerArm, 0, -5, 0);
            }));

            list.Add(Make("両手を広げる", HandOpen, HandOpen, p =>
            {
                Sym(p, HumanBodyBones.LeftUpperArm, 0, -20, 12);
                Sym(p, HumanBodyBones.LeftLowerArm, 0, -10, 0);
                p.SetEuler(HumanBodyBones.Spine, -4, 0, 0);
                p.SetEuler(HumanBodyBones.Head, -6, 0, 0);
            }));

            list.Add(Make("お辞儀", HandFlat, HandFlat, p =>
            {
                Sym(p, HumanBodyBones.LeftUpperArm, 0, -20, -78);
                Sym(p, HumanBodyBones.LeftLowerArm, 0, -10, 0);
                p.SetEuler(HumanBodyBones.Spine, 22, 0, 0);
                p.SetEuler(HumanBodyBones.Chest, 12, 0, 0);
                p.SetEuler(HumanBodyBones.Head, 5, 0, 0);
            }));

            list.Add(Make("祈る", HandFlat, HandFlat, p =>
            {
                Sym(p, HumanBodyBones.LeftUpperArm, 0, -35, -65);
                Sym(p, HumanBodyBones.LeftLowerArm, 0, -115, 0);
                p.SetEuler(HumanBodyBones.Head, 12, 0, 0);
            }));
            BothHands(Last(list), HumanBodyBones.Chest, new Vector3(0.015f, -0.02f, 0.2f), null);

            list.Add(Make("頭をかく", HandRelaxed, HandRelaxed, p =>
            {
                L(p, HumanBodyBones.LeftUpperArm, 0, -6, -70);
                L(p, HumanBodyBones.LeftLowerArm, 0, -14, 0);
                R(p, HumanBodyBones.LeftUpperArm, 0, -10, 30);
                R(p, HumanBodyBones.LeftLowerArm, 0, -140, 0);
                p.SetEuler(HumanBodyBones.Head, 4, 0, -6);
            }));
            Last(list).Targets.Add(new IkTarget { Effector = HumanBodyBones.RightHand, Anchor = HumanBodyBones.Head, Offset = new Vector3(0.08f, 0.07f, -0.05f) });

            list.Add(Make("驚く", HandOpen, HandOpen, p =>
            {
                Sym(p, HumanBodyBones.LeftUpperArm, 0, -30, -35);
                Sym(p, HumanBodyBones.LeftLowerArm, 0, -80, 0);
                p.SetEuler(HumanBodyBones.Spine, -6, 0, 0);
                p.SetEuler(HumanBodyBones.Head, -6, 0, 0);
            }));

            category = "動き";
            list.Add(Make("走る", HandGrip, HandGrip, p =>
            {
                p.SetEuler(HumanBodyBones.LeftUpperLeg, -50, 0, 0);
                p.SetEuler(HumanBodyBones.LeftLowerLeg, 60, 0, 0);
                p.SetEuler(HumanBodyBones.LeftFoot, 10, 0, 0);
                p.SetEuler(HumanBodyBones.RightUpperLeg, 25, 0, 0);
                p.SetEuler(HumanBodyBones.RightLowerLeg, 85, 0, 0);
                p.SetEuler(HumanBodyBones.RightFoot, 20, 0, 0);
                L(p, HumanBodyBones.LeftUpperArm, 0, 35, -70);
                L(p, HumanBodyBones.LeftLowerArm, 0, -80, 0);
                R(p, HumanBodyBones.LeftUpperArm, 0, -45, -70);
                R(p, HumanBodyBones.LeftLowerArm, 0, -95, 0);
                p.SetEuler(HumanBodyBones.Spine, 10, 0, 0);
                p.SetEuler(HumanBodyBones.Head, -6, 0, 0);
                p.hipsOffset = new Vector3(0, -0.05f, 0);
            }));

            list.Add(Make("ジャンプ", HandOpen, HandOpen, p =>
            {
                Sym(p, HumanBodyBones.LeftUpperLeg, -30, 0, 4);
                Sym(p, HumanBodyBones.LeftLowerLeg, 75, 0, 0);
                Sym(p, HumanBodyBones.LeftFoot, 30, 0, 0);
                Sym(p, HumanBodyBones.LeftUpperArm, 0, -10, 60);
                Sym(p, HumanBodyBones.LeftLowerArm, 0, -15, 0);
                p.SetEuler(HumanBodyBones.Head, -8, 0, 0);
                p.hipsOffset = new Vector3(0, 0.25f, 0);
            }));

            list.Add(Make("キック", HandFist, HandFist, p =>
            {
                p.SetEuler(HumanBodyBones.RightUpperLeg, -80, 0, 0);
                p.SetEuler(HumanBodyBones.RightLowerLeg, 10, 0, 0);
                p.SetEuler(HumanBodyBones.RightFoot, 20, 0, 0);
                Sym(p, HumanBodyBones.LeftUpperArm, 0, -30, -30);
                Sym(p, HumanBodyBones.LeftLowerArm, 0, -90, 0);
                p.SetEuler(HumanBodyBones.Spine, -10, 0, 0);
                p.hipsOffset = new Vector3(0, -0.02f, 0);
            }));

            list.Add(Make("パンチ", HandFist, HandFist, p =>
            {
                L(p, HumanBodyBones.LeftUpperArm, 0, -40, -60);
                L(p, HumanBodyBones.LeftLowerArm, 0, -130, 0);
                R(p, HumanBodyBones.LeftUpperArm, 0, -85, 5);
                R(p, HumanBodyBones.LeftLowerArm, 0, -5, 0);
                p.SetEuler(HumanBodyBones.Spine, 0, -10, 0);
                p.SetEuler(HumanBodyBones.Chest, 0, -10, 0);
                p.SetEuler(HumanBodyBones.Head, 0, 15, 0);
                p.SetEuler(HumanBodyBones.LeftUpperLeg, -15, 0, 0);
                p.SetEuler(HumanBodyBones.LeftLowerLeg, 20, 0, 0);
                p.SetEuler(HumanBodyBones.RightUpperLeg, 15, 0, 0);
                p.SetEuler(HumanBodyBones.RightLowerLeg, 10, 0, 0);
                p.hipsOffset = new Vector3(0, -0.04f, 0);
            }));

            list.Add(Make("構え", HandFist, HandFist, p =>
            {
                Sym(p, HumanBodyBones.LeftUpperArm, 0, -40, -60);
                Sym(p, HumanBodyBones.LeftLowerArm, 0, -135, 0);
                p.SetEuler(HumanBodyBones.LeftUpperLeg, -15, 0, 4);
                p.SetEuler(HumanBodyBones.LeftLowerLeg, 25, 0, 0);
                p.SetEuler(HumanBodyBones.RightUpperLeg, 12, 0, -4);
                p.SetEuler(HumanBodyBones.RightLowerLeg, 20, 0, 0);
                p.SetEuler(HumanBodyBones.Spine, 8, 0, 0);
                p.SetEuler(HumanBodyBones.Head, -5, 0, 0);
                p.hipsOffset = new Vector3(0, -0.06f, 0);
            }));

            list.Add(Make("片足立ち", HandOpen, HandOpen, p =>
            {
                p.SetEuler(HumanBodyBones.RightUpperLeg, -45, 0, 0);
                p.SetEuler(HumanBodyBones.RightLowerLeg, 90, 0, 0);
                p.SetEuler(HumanBodyBones.RightFoot, 20, 0, 0);
                Sym(p, HumanBodyBones.LeftUpperArm, 0, 0, -30);
                Sym(p, HumanBodyBones.LeftLowerArm, 0, -10, 0);
            }));

            category = "座る・しゃがむ";
            list.Add(Make("正座", HandRelaxed, HandRelaxed, p =>
            {
                Sym(p, HumanBodyBones.LeftUpperLeg, -90, 0, 3);
                Sym(p, HumanBodyBones.LeftLowerLeg, 155, 0, 0);
                Sym(p, HumanBodyBones.LeftFoot, 50, 0, 0);
                Sym(p, HumanBodyBones.LeftUpperArm, 0, -20, -75);
                Sym(p, HumanBodyBones.LeftLowerArm, 0, -50, 0);
                p.hipsOffset = new Vector3(0, -0.6f, 0);
            }));
            Last(list).Ground = true;

            list.Add(Make("あぐら", HandRelaxed, HandRelaxed, p =>
            {
                Sym(p, HumanBodyBones.LeftUpperLeg, -85, 70, 55);
                Sym(p, HumanBodyBones.LeftLowerLeg, 135, 0, 0);
                Sym(p, HumanBodyBones.LeftFoot, 0, 0, 0);
                Sym(p, HumanBodyBones.LeftUpperArm, 0, -20, -75);
                Sym(p, HumanBodyBones.LeftLowerArm, 0, -40, 0);
                p.SetEuler(HumanBodyBones.Spine, 6, 0, 0);
                p.hipsOffset = new Vector3(0, -0.74f, 0);
            }));
            Last(list).Ground = true;

            list.Add(Make("体育座り", HandGrip, HandGrip, p =>
            {
                Sym(p, HumanBodyBones.LeftUpperLeg, -120, 0, 5);
                Sym(p, HumanBodyBones.LeftLowerLeg, 130, 0, 0);
                Sym(p, HumanBodyBones.LeftFoot, -10, 0, 0);
                Sym(p, HumanBodyBones.LeftUpperArm, 0, -70, -50);
                Sym(p, HumanBodyBones.LeftLowerArm, 0, -40, 0);
                p.SetEuler(HumanBodyBones.Spine, 20, 0, 0);
                p.SetEuler(HumanBodyBones.Head, 5, 0, 0);
                p.hipsOffset = new Vector3(0, -0.72f, 0);
            }));
            Last(list).Ground = true;

            list.Add(Make("ひざ立ち", HandRelaxed, HandRelaxed, p =>
            {
                Sym(p, HumanBodyBones.LeftLowerLeg, 90, 0, 0);
                Sym(p, HumanBodyBones.LeftFoot, 40, 0, 0);
                Sym(p, HumanBodyBones.LeftUpperArm, 0, -6, -72);
                Sym(p, HumanBodyBones.LeftLowerArm, 0, -14, 0);
                p.hipsOffset = new Vector3(0, -0.38f, 0);
            }));
            Last(list).Ground = true;

            list.Add(Make("片ひざ立ち", HandRelaxed, HandRelaxed, p =>
            {
                p.SetEuler(HumanBodyBones.LeftUpperLeg, -90, 0, 0);
                p.SetEuler(HumanBodyBones.LeftLowerLeg, 90, 0, 0);
                p.SetEuler(HumanBodyBones.RightUpperLeg, 5, 0, 0);
                p.SetEuler(HumanBodyBones.RightLowerLeg, 90, 0, 0);
                p.SetEuler(HumanBodyBones.RightFoot, 40, 0, 0);
                L(p, HumanBodyBones.LeftUpperArm, 0, -40, -60);
                L(p, HumanBodyBones.LeftLowerArm, 0, -40, 0);
                R(p, HumanBodyBones.LeftUpperArm, 0, -6, -72);
                R(p, HumanBodyBones.LeftLowerArm, 0, -14, 0);
                p.SetEuler(HumanBodyBones.Spine, 6, 0, 0);
                p.hipsOffset = new Vector3(0, -0.38f, 0);
            }));
            Last(list).Ground = true;

            return list.ToArray();
        }

        /// <summary>
        /// プリセットの角度は「キャラクターの左が +X」として書いてある。
        /// VRM は +Z を向くので実際の左は -X。鏡写しにして実際の向きに合わせる
        /// </summary>
        static PresetPose Last(List<PresetPose> list) => list[list.Count - 1];

        static PresetPose Make(string name, HandParams left, HandParams right, Action<PoseData> build)
        {
            var p = new PoseData { name = name };
            build(p);
            for (var i = 0; i < p.bones.Count; i++)
            {
                var b = p.bones[i];
                p.bones[i] = new PoseData.BoneRotation { bone = b.bone, rotation = BoneInfo.MirrorRotation(b.rotation) };
            }
            p.hipsOffset.x = -p.hipsOffset.x;
            return new PresetPose { Name = name, Category = category, InMenu = inMenu, Body = p, Left = left, Right = right };
        }

        /// <summary>左側の角度を指定して、右側に鏡写しで同じ角度を入れる</summary>
        static void Sym(PoseData p, HumanBodyBones left, float x, float y, float z)
        {
            var q = Quaternion.Euler(x, y, z);
            p.Set(left, q);
            p.Set(BoneInfo.Mirror(left), BoneInfo.MirrorRotation(q));
        }

        /// <summary>左側のボーンに、左側の書き方で角度を入れる</summary>
        static void L(PoseData p, HumanBodyBones left, float x, float y, float z) => p.Set(left, Quaternion.Euler(x, y, z));

        /// <summary>左側の書き方の角度を、右側のボーンに鏡写しで入れる（片腕だけ動かすポーズ用）</summary>
        static void R(PoseData p, HumanBodyBones left, float x, float y, float z) => p.Set(BoneInfo.Mirror(left), BoneInfo.MirrorRotation(Quaternion.Euler(x, y, z)));

        /// <summary>両手を anchor からのずれ（右手の値。左手は鏡写し）に置く</summary>
        static void BothHands(PresetPose preset, HumanBodyBones anchor, Vector3 rightOffset, Quaternion? rightRotation)
        {
            var t = new IkTarget { Effector = HumanBodyBones.RightHand, Anchor = anchor, Offset = rightOffset, Rotation = rightRotation };
            preset.Targets.Add(t);
            preset.Targets.Add(t.Mirrored());
        }

        // ---------------------------------------------------------------- ユーザーのポーズ

        public static string UserDirectory
        {
            get
            {
                var dir = Path.Combine(Application.persistentDataPath, "Poses");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public static List<UserPoseEntry> ListUserPoses()
        {
            var result = new List<UserPoseEntry>();
            foreach (var json in Directory.GetFiles(UserDirectory, "*.json"))
            {
                var thumb = Path.ChangeExtension(json, ".png");
                result.Add(new UserPoseEntry
                {
                    Name = Path.GetFileNameWithoutExtension(json),
                    JsonPath = json,
                    ThumbnailPath = File.Exists(thumb) ? thumb : null,
                    Modified = File.GetLastWriteTime(json),
                });
            }
            return result.OrderByDescending(e => e.Modified).ToList();
        }

        public static string SaveUserPose(string name, PoseData data, byte[] thumbnailPng)
        {
            var safe = MakeSafeFileName(name);
            var path = Path.Combine(UserDirectory, safe + ".json");
            data.name = name;
            File.WriteAllText(path, data.ToJson());
            if (thumbnailPng != null) File.WriteAllBytes(Path.ChangeExtension(path, ".png"), thumbnailPng);
            return path;
        }

        /// <summary>同じ名前（ファイル名）のポーズがすでにあるか</summary>
        public static bool UserPoseExists(string name) => File.Exists(Path.Combine(UserDirectory, MakeSafeFileName(name) + ".json"));

        public static void DeleteUserPose(UserPoseEntry entry)
        {
            if (File.Exists(entry.JsonPath)) File.Delete(entry.JsonPath);
            if (entry.ThumbnailPath != null && File.Exists(entry.ThumbnailPath)) File.Delete(entry.ThumbnailPath);
        }

        public static string MakeSafeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) name = "ポーズ";
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name.Trim();
        }
    }
}
