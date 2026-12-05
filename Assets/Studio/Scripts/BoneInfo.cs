using System;
using System.Collections.Generic;
using UnityEngine;

namespace PosingStudio
{
    /// <summary>ヒューマノイドボーンの表示名・左右対応・分類</summary>
    public static class BoneInfo
    {
        public static readonly HumanBodyBones[] All = BuildAll();

        static HumanBodyBones[] BuildAll()
        {
            var list = new List<HumanBodyBones>();
            foreach (HumanBodyBones b in Enum.GetValues(typeof(HumanBodyBones)))
            {
                if (b != HumanBodyBones.LastBone) list.Add(b);
            }
            return list.ToArray();
        }

        public static bool IsFinger(HumanBodyBones b) =>
            b >= HumanBodyBones.LeftThumbProximal && b <= HumanBodyBones.RightLittleDistal;

        public static bool IsLeft(HumanBodyBones b) => b.ToString().StartsWith("Left", StringComparison.Ordinal);
        public static bool IsRight(HumanBodyBones b) => b.ToString().StartsWith("Right", StringComparison.Ordinal);

        public static HumanBodyBones Mirror(HumanBodyBones b)
        {
            var name = b.ToString();
            if (name.StartsWith("Left", StringComparison.Ordinal)) return (HumanBodyBones)Enum.Parse(typeof(HumanBodyBones), "Right" + name.Substring(4));
            if (name.StartsWith("Right", StringComparison.Ordinal)) return (HumanBodyBones)Enum.Parse(typeof(HumanBodyBones), "Left" + name.Substring(5));
            return b;
        }

        /// <summary>正規化ボーンのローカル回転を YZ 平面で鏡写しにする</summary>
        public static Quaternion MirrorRotation(Quaternion q) => new Quaternion(q.x, -q.y, -q.z, q.w);

        /// <summary>IK で動かせる末端ボーンなら、その上の 2 本（付け根・中間）を返す</summary>
        public static bool TryGetIkChain(HumanBodyBones end, out HumanBodyBones upper, out HumanBodyBones middle)
        {
            switch (end)
            {
                case HumanBodyBones.LeftHand: upper = HumanBodyBones.LeftUpperArm; middle = HumanBodyBones.LeftLowerArm; return true;
                case HumanBodyBones.RightHand: upper = HumanBodyBones.RightUpperArm; middle = HumanBodyBones.RightLowerArm; return true;
                case HumanBodyBones.LeftFoot: upper = HumanBodyBones.LeftUpperLeg; middle = HumanBodyBones.LeftLowerLeg; return true;
                case HumanBodyBones.RightFoot: upper = HumanBodyBones.RightUpperLeg; middle = HumanBodyBones.RightLowerLeg; return true;
            }
            upper = middle = HumanBodyBones.LastBone;
            return false;
        }

        public static bool IsMovable(HumanBodyBones b) => b == HumanBodyBones.Hips || TryGetIkChain(b, out _, out _);

        static readonly Dictionary<HumanBodyBones, string> Names = new Dictionary<HumanBodyBones, string>
        {
            { HumanBodyBones.Hips, "腰" },
            { HumanBodyBones.Spine, "背骨" },
            { HumanBodyBones.Chest, "胸" },
            { HumanBodyBones.UpperChest, "上胸" },
            { HumanBodyBones.Neck, "首" },
            { HumanBodyBones.Head, "頭" },
            { HumanBodyBones.Jaw, "あご" },
            { HumanBodyBones.LeftEye, "左目" },
            { HumanBodyBones.RightEye, "右目" },
            { HumanBodyBones.LeftShoulder, "左肩" },
            { HumanBodyBones.RightShoulder, "右肩" },
            { HumanBodyBones.LeftUpperArm, "左上腕" },
            { HumanBodyBones.RightUpperArm, "右上腕" },
            { HumanBodyBones.LeftLowerArm, "左ひじ" },
            { HumanBodyBones.RightLowerArm, "右ひじ" },
            { HumanBodyBones.LeftHand, "左手首" },
            { HumanBodyBones.RightHand, "右手首" },
            { HumanBodyBones.LeftUpperLeg, "左太もも" },
            { HumanBodyBones.RightUpperLeg, "右太もも" },
            { HumanBodyBones.LeftLowerLeg, "左ひざ" },
            { HumanBodyBones.RightLowerLeg, "右ひざ" },
            { HumanBodyBones.LeftFoot, "左足首" },
            { HumanBodyBones.RightFoot, "右足首" },
            { HumanBodyBones.LeftToes, "左つま先" },
            { HumanBodyBones.RightToes, "右つま先" },
        };

        static readonly string[] FingerNames = { "親指", "人差し指", "中指", "薬指", "小指" };

        public static string DisplayName(HumanBodyBones b)
        {
            if (Names.TryGetValue(b, out var n)) return n;
            if (IsFinger(b))
            {
                var index = (int)b - (int)HumanBodyBones.LeftThumbProximal;
                var side = index < 15 ? "左" : "右";
                index %= 15;
                return $"{side}{FingerNames[index / 3]}{index % 3 + 1}";
            }
            return b.ToString();
        }

        /// <summary>指ボーン。finger: 0=親指 … 4=小指、segment: 0=付け根 … 2=先</summary>
        public static HumanBodyBones Finger(bool left, int finger, int segment) =>
            (HumanBodyBones)((left ? (int)HumanBodyBones.LeftThumbProximal : (int)HumanBodyBones.RightThumbProximal) + finger * 3 + segment);
    }
}
