using System;
using System.Collections.Generic;
using UnityEngine;

namespace PosingStudio
{
    /// <summary>
    /// モデルの今の形（スキンメッシュを焼いたもの）に光線を当てる。三角形ごとに一番強く効いている人型ボーンを覚えておき、
    /// 自分の腕・脚には当たらないようにできる（手を吸着するとき、自分の手や腕のメッシュを拾わないため）
    /// </summary>
    public sealed class ModelSurface
    {
        public struct Hit
        {
            public Vector3 Point;
            public Vector3 Normal;
            public float Distance;
            /// <summary>当たった三角形に一番効いている人型ボーン（分からなければ null）</summary>
            public HumanBodyBones? Bone;
        }

        Vector3[] positions;
        Vector3[] normals;
        int[] triangles;
        HumanBodyBones?[] triangleBones;

        public int TriangleCount => triangles != null ? triangles.Length / 3 : 0;

        /// <summary>今のポーズのメッシュを焼いて作る（クリックした瞬間に 1 回）</summary>
        public static ModelSurface Build(StudioModel model)
        {
            var s = new ModelSurface();
            var pos = new List<Vector3>();
            var nor = new List<Vector3>();
            var tris = new List<int>();
            var triBones = new List<HumanBodyBones?>();
            var humanoid = model.Instance.Humanoid;
            var boneCache = new Dictionary<Transform, HumanBodyBones?>();

            HumanBodyBones? Resolve(Transform t)
            {
                if (t == null) return null;
                if (boneCache.TryGetValue(t, out var cached)) return cached;
                HumanBodyBones? result = null;
                for (var p = t; p != null; p = p.parent)
                {
                    if (humanoid != null && humanoid.TryGetBoneForTransform(p, out var hb)) { result = hb; break; }
                    if (model.TryGetBoneType(p, out var cb)) { result = cb; break; }
                }
                boneCache[t] = result;
                return result;
            }

            var baked = new Mesh();
            foreach (var r in model.Instance.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
                Mesh mesh;
                Matrix4x4 m;
                HumanBodyBones?[] vertexBones;
                if (r is SkinnedMeshRenderer smr && smr.sharedMesh != null)
                {
                    baked.Clear();
                    smr.BakeMesh(baked, true);
                    mesh = baked;
                    m = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
                    vertexBones = new HumanBodyBones?[mesh.vertexCount];
                    var weights = smr.sharedMesh.boneWeights;
                    var smrBones = smr.bones;
                    for (var i = 0; i < vertexBones.Length && i < weights.Length; i++)
                    {
                        var w = weights[i];
                        var bi = w.boneIndex0;
                        if (bi >= 0 && bi < smrBones.Length) vertexBones[i] = Resolve(smrBones[bi]);
                    }
                    if (weights.Length == 0)
                    {
                        var rb = Resolve(smr.rootBone != null ? smr.rootBone : smr.transform);
                        for (var i = 0; i < vertexBones.Length; i++) vertexBones[i] = rb;
                    }
                }
                else if (r is MeshRenderer && r.TryGetComponent<MeshFilter>(out var mf) && mf.sharedMesh != null && mf.sharedMesh.isReadable)
                {
                    mesh = mf.sharedMesh;
                    m = r.transform.localToWorldMatrix;
                    vertexBones = new HumanBodyBones?[mesh.vertexCount];
                    var rb = Resolve(r.transform);
                    for (var i = 0; i < vertexBones.Length; i++) vertexBones[i] = rb;
                }
                else continue;

                var verts = mesh.vertices;
                var ns = mesh.normals;
                var baseIndex = pos.Count;
                for (var i = 0; i < verts.Length; i++)
                {
                    pos.Add(m.MultiplyPoint3x4(verts[i]));
                    nor.Add(i < ns.Length ? m.MultiplyVector(ns[i]).normalized : Vector3.up);
                }
                for (var sub = 0; sub < mesh.subMeshCount; sub++)
                {
                    if (mesh.GetTopology(sub) != MeshTopology.Triangles) continue;
                    var t = mesh.GetTriangles(sub);
                    for (var i = 0; i + 2 < t.Length; i += 3)
                    {
                        tris.Add(baseIndex + t[i]);
                        tris.Add(baseIndex + t[i + 1]);
                        tris.Add(baseIndex + t[i + 2]);
                        triBones.Add(vertexBones[t[i]] ?? vertexBones[t[i + 1]] ?? vertexBones[t[i + 2]]);
                    }
                }
            }
            UnityEngine.Object.Destroy(baked);
            s.positions = pos.ToArray();
            s.normals = nor.ToArray();
            s.triangles = tris.ToArray();
            s.triangleBones = triBones.ToArray();
            return s;
        }

        /// <summary>center から radius 以内の三角形だけを残した、軽い面（指を沿わせるときの何十回もの判定用）</summary>
        public ModelSurface Near(Vector3 center, float radius)
        {
            var s = new ModelSurface { positions = positions, normals = normals };
            var tris = new List<int>();
            var bones = new List<HumanBodyBones?>();
            var r2 = radius * radius;
            for (var i = 0; i < triangles.Length; i += 3)
            {
                var a = positions[triangles[i]];
                var b = positions[triangles[i + 1]];
                var c = positions[triangles[i + 2]];
                if ((a - center).sqrMagnitude > r2 && (b - center).sqrMagnitude > r2 && (c - center).sqrMagnitude > r2) continue;
                tris.Add(triangles[i]);
                tris.Add(triangles[i + 1]);
                tris.Add(triangles[i + 2]);
                bones.Add(triangleBones[i / 3]);
            }
            s.triangles = tris.ToArray();
            s.triangleBones = bones.ToArray();
            return s;
        }

        /// <summary>
        /// 面の上に、だいたい spacing おきに点を散らす（吸着できる場所の目印）。skip が true を返すボーンの面には置かない。
        /// 同じ種で散らすので、毎回同じ並びになる
        /// </summary>
        public void Sample(float spacing, Func<HumanBodyBones?, bool> skip, List<Vector3> points, List<Vector3> pointNormals)
        {
            var rng = new System.Random(1);
            var density = 1f / (spacing * spacing);
            for (var i = 0; i < triangles.Length; i += 3)
            {
                if (skip != null && skip(triangleBones[i / 3])) continue;
                SampleTriangle(rng, density, positions[triangles[i]], positions[triangles[i + 1]], positions[triangles[i + 2]],
                    normals[triangles[i]] + normals[triangles[i + 1]] + normals[triangles[i + 2]], points, pointNormals);
            }
        }

        /// <summary>メッシュ（物体）の面に点を散らす。多すぎる大きな物体（床など）は、max 個ほどになるよう間隔を広げる</summary>
        public static void SampleMesh(Mesh mesh, Matrix4x4 m, float spacing, int max, List<Vector3> points, List<Vector3> pointNormals)
        {
            if (!mesh.isReadable) return;
            var verts = mesh.vertices;
            for (var i = 0; i < verts.Length; i++) verts[i] = m.MultiplyPoint3x4(verts[i]);
            var tris = new List<int>();
            var area = 0f;
            for (var sub = 0; sub < mesh.subMeshCount; sub++)
            {
                if (mesh.GetTopology(sub) != MeshTopology.Triangles) continue;
                var t = mesh.GetTriangles(sub);
                tris.AddRange(t);
                for (var i = 0; i + 2 < t.Length; i += 3) area += Vector3.Cross(verts[t[i + 1]] - verts[t[i]], verts[t[i + 2]] - verts[t[i]]).magnitude * 0.5f;
            }
            spacing = Mathf.Max(spacing, Mathf.Sqrt(area / Mathf.Max(1, max)));
            var rng = new System.Random(1);
            var density = 1f / (spacing * spacing);
            for (var i = 0; i + 2 < tris.Count; i += 3)
                SampleTriangle(rng, density, verts[tris[i]], verts[tris[i + 1]], verts[tris[i + 2]], Vector3.zero, points, pointNormals);
        }

        static void SampleTriangle(System.Random rng, float density, Vector3 a, Vector3 b, Vector3 c, Vector3 smooth, List<Vector3> points, List<Vector3> pointNormals)
        {
            var cross = Vector3.Cross(b - a, c - a);
            var expected = cross.magnitude * 0.5f * density;
            var n = (int)expected;
            if (rng.NextDouble() < expected - n) n++;
            if (n == 0) return;
            // 面の向き。頂点の法線（なめらかな向き）があればそちら側に合わせる
            var normal = cross.normalized;
            if (smooth.sqrMagnitude > 1e-8f && Vector3.Dot(normal, smooth) < 0f) normal = -normal;
            for (var k = 0; k < n; k++)
            {
                var r1 = Mathf.Sqrt((float)rng.NextDouble());
                var r2 = (float)rng.NextDouble();
                points.Add(a * (1f - r1) + b * (r1 * (1f - r2)) + c * (r1 * r2));
                pointNormals.Add(normal);
            }
        }

        /// <summary>一番手前の面。skip が true を返すボーンの三角形は無視する。法線は光線の来た側を向ける</summary>
        public bool Raycast(Ray ray, float maxDistance, Func<HumanBodyBones?, bool> skip, out Hit hit)
        {
            hit = default;
            var best = maxDistance;
            var found = -1;
            float bu = 0, bv = 0;
            var o = ray.origin;
            var d = ray.direction;
            for (var i = 0; i < triangles.Length; i += 3)
            {
                var p0 = positions[triangles[i]];
                var e1 = positions[triangles[i + 1]] - p0;
                var e2 = positions[triangles[i + 2]] - p0;
                var pv = Vector3.Cross(d, e2);
                var det = Vector3.Dot(e1, pv);
                if (det > -1e-10f && det < 1e-10f) continue;
                var inv = 1f / det;
                var tv = o - p0;
                var u = Vector3.Dot(tv, pv) * inv;
                if (u < 0f || u > 1f) continue;
                var qv = Vector3.Cross(tv, e1);
                var v = Vector3.Dot(d, qv) * inv;
                if (v < 0f || u + v > 1f) continue;
                var t = Vector3.Dot(e2, qv) * inv;
                if (t <= 0f || t >= best) continue;
                if (skip != null && skip(triangleBones[i / 3])) continue;
                best = t;
                found = i;
                bu = u;
                bv = v;
            }
            if (found < 0) return false;
            var n = normals[triangles[found]] * (1f - bu - bv) + normals[triangles[found + 1]] * bu + normals[triangles[found + 2]] * bv;
            if (n.sqrMagnitude < 1e-10f) n = Vector3.Cross(positions[triangles[found + 1]] - positions[triangles[found]], positions[triangles[found + 2]] - positions[triangles[found]]);
            n.Normalize();
            if (Vector3.Dot(n, d) > 0f) n = -n;
            hit = new Hit { Point = o + d * best, Normal = n, Distance = best, Bone = triangleBones[found / 3] };
            return true;
        }
    }
}
