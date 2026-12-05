using System;
using System.Collections.Generic;
using UnityEngine;

namespace PosingStudio
{
    /// <summary>
    /// ファイルに保存するポーズ。正規化ボーン（T ポーズで全ボーンの回転が単位回転）のローカル回転で持つので、
    /// 体格の違う別の VRM にもそのまま当てられる。
    /// </summary>
    [Serializable]
    public sealed class PoseData
    {
        public int version = 1;
        public string name;
        public List<BoneRotation> bones = new List<BoneRotation>();
        /// <summary>腰の移動量。腰の高さを 1 とした比率</summary>
        public Vector3 hipsOffset;
        public bool hasExpressions;
        public List<ExpressionWeight> expressions = new List<ExpressionWeight>();
        public int lookMode;
        public float lookYaw;
        public float lookPitch;

        [Serializable]
        public struct BoneRotation
        {
            public string bone;
            public Quaternion rotation;
        }

        [Serializable]
        public struct ExpressionWeight
        {
            public string name;
            public float weight;
        }

        public string ToJson() => JsonUtility.ToJson(this, true);

        public static PoseData FromJson(string json)
        {
            var data = JsonUtility.FromJson<PoseData>(json);
            if (data == null || data.bones == null) throw new FormatException("ポーズファイルの形式が正しくありません");
            return data;
        }

        public bool TryGet(HumanBodyBones bone, out Quaternion rotation)
        {
            var name = bone.ToString();
            foreach (var b in bones)
            {
                if (b.bone == name)
                {
                    rotation = b.rotation;
                    return true;
                }
            }
            rotation = Quaternion.identity;
            return false;
        }

        public void Set(HumanBodyBones bone, Quaternion rotation)
        {
            var name = bone.ToString();
            for (var i = 0; i < bones.Count; i++)
            {
                if (bones[i].bone == name)
                {
                    bones[i] = new BoneRotation { bone = name, rotation = rotation };
                    return;
                }
            }
            bones.Add(new BoneRotation { bone = name, rotation = rotation });
        }

        public void SetEuler(HumanBodyBones bone, float x, float y, float z) => Set(bone, Quaternion.Euler(x, y, z));
    }
}
