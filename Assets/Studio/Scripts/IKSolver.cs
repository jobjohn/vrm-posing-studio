using UnityEngine;

namespace PosingStudio
{
    /// <summary>腕・脚の 2 ボーン IK。末端の向き（ワールド回転）は保ったまま、付け根と中間の関節を曲げて目標に届かせる</summary>
    public static class IKSolver
    {
        /// <param name="pole">関節が真っすぐに伸びているときに、中間の関節（ひじ・ひざ）を突き出す向き</param>
        public static void SolveTwoBone(Transform upper, Transform middle, Transform end, Vector3 target, Vector3 pole)
        {
            var endRotation = end.rotation;

            var a = upper.position;
            var b = middle.position;
            var c = end.position;
            var lab = (b - a).magnitude;
            var lbc = (c - b).magnitude;
            if (lab < 1e-5f || lbc < 1e-5f) return;

            var lat = Mathf.Clamp((target - a).magnitude, Mathf.Abs(lab - lbc) + 1e-4f, lab + lbc - 1e-4f);

            // 1. 中間の関節の内角を、目標までの距離に合う角度にする（余弦定理）
            var current = Vector3.Angle(a - b, c - b);
            var cos = (lab * lab + lbc * lbc - lat * lat) / (2 * lab * lbc);
            var desired = Mathf.Acos(Mathf.Clamp(cos, -1f, 1f)) * Mathf.Rad2Deg;

            var bendAxis = Vector3.Cross(c - b, a - b);
            if (bendAxis.sqrMagnitude < 1e-8f || current > 179f)
            {
                // 真っすぐ伸びているときは曲げる向きが決まらないので、pole の反対側へ先端を振る
                bendAxis = Vector3.Cross(c - b, -pole);
                if (bendAxis.sqrMagnitude < 1e-8f) bendAxis = Vector3.Cross(c - b, Vector3.up);
            }
            bendAxis.Normalize();

            var before = middle.rotation;
            middle.rotation = Quaternion.AngleAxis(current - desired, bendAxis) * before;
            var after = Vector3.Angle(upper.position - middle.position, end.position - middle.position);
            if (Mathf.Abs(after - desired) > 0.5f)
            {
                middle.rotation = Quaternion.AngleAxis(desired - current, bendAxis) * before;
            }

            // 2. 付け根を回して、先端を目標の方向へ向ける
            var toEnd = end.position - upper.position;
            var toTarget = target - upper.position;
            if (toEnd.sqrMagnitude > 1e-8f && toTarget.sqrMagnitude > 1e-8f)
            {
                upper.rotation = Quaternion.FromToRotation(toEnd, toTarget) * upper.rotation;
            }

            end.rotation = endRotation;
        }

        /// <summary>付け根から目標への軸まわりに腕・脚全体をひねる（ひじ・ひざの向きを変える）</summary>
        public static void Swivel(Transform upper, Transform end, float degrees)
        {
            var endRotation = end.rotation;
            var axis = end.position - upper.position;
            if (axis.sqrMagnitude < 1e-8f) return;
            upper.rotation = Quaternion.AngleAxis(degrees, axis.normalized) * upper.rotation;
            end.rotation = endRotation;
        }
    }
}
