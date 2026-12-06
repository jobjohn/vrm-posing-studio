using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace PosingStudio
{
    /// <summary>
    /// 実行中に FBX（バイナリ、FBX 2011 以降 = バージョン 7000 以上）を読み、動かない 1 つのメッシュにする。
    /// ノードの位置・回転・大きさは焼き込み、マテリアルごとにサブメッシュを分ける。色と拡散テクスチャ（外部ファイル・埋め込み）を読む。
    /// ボーン・アニメーションは読まない（スキンメッシュはバインドポーズの形になる）
    /// </summary>
    public static class FbxLoader
    {
        public sealed class Result
        {
            public Mesh Mesh;
            public Material[] Materials;
            public List<Texture2D> Textures = new List<Texture2D>();
        }

        // ================================================================ バイナリの読み取り

        sealed class Node
        {
            public string Name;
            public object[] Props;
            public List<Node> Children = new List<Node>();

            public Node Child(string name)
            {
                foreach (var c in Children)
                    if (c.Name == name) return c;
                return null;
            }

            public IEnumerable<Node> All(string name)
            {
                foreach (var c in Children)
                    if (c.Name == name) yield return c;
            }

            public object Prop(int i) => Props != null && i < Props.Length ? Props[i] : null;
            public string Str(int i) => Prop(i) as string;
            public long Long(int i) => ToLong(Prop(i));
        }

        static long ToLong(object v)
        {
            switch (v)
            {
                case long l: return l;
                case int i: return i;
                case short s: return s;
                case bool b: return b ? 1 : 0;
                case double d: return (long)d;
                case float f: return (long)f;
                default: return 0;
            }
        }

        static double ToDouble(object v)
        {
            switch (v)
            {
                case double d: return d;
                case float f: return f;
                case long l: return l;
                case int i: return i;
                case short s: return s;
                default: return 0;
            }
        }

        static double[] Doubles(Node n)
        {
            switch (n?.Prop(0))
            {
                case double[] d: return d;
                case float[] f: return Array.ConvertAll(f, x => (double)x);
                default: return null;
            }
        }

        static int[] Ints(Node n)
        {
            switch (n?.Prop(0))
            {
                case int[] i: return i;
                case long[] l: return Array.ConvertAll(l, x => (int)x);
                default: return null;
            }
        }

        static Node Parse(byte[] data, out int version)
        {
            const string magic = "Kaydara FBX Binary  ";
            if (data.Length < 27 || Encoding.ASCII.GetString(data, 0, magic.Length) != magic)
            {
                var head = Encoding.ASCII.GetString(data, 0, Math.Min(data.Length, 200));
                if (head.Contains("FBX") || head.Contains(";"))
                    throw new Exception("テキスト形式（ASCII）の FBX には対応していません。バイナリ形式で書き出してください。");
                throw new Exception("FBX ファイルではありません。");
            }
            version = BitConverter.ToInt32(data, 23);
            if (version < 7000) throw new Exception($"古い FBX（バージョン {version}）には対応していません。FBX 2011 以降の形式で書き出してください。");
            var root = new Node { Name = "", Props = Array.Empty<object>() };
            var pos = 27;
            var wide = version >= 7500;
            while (pos < data.Length)
            {
                var n = ReadNode(data, ref pos, wide);
                if (n == null) break;
                root.Children.Add(n);
            }
            return root;
        }

        static Node ReadNode(byte[] d, ref int pos, bool wide)
        {
            long end, count;
            if (wide)
            {
                end = BitConverter.ToInt64(d, pos);
                count = BitConverter.ToInt64(d, pos + 8);
                pos += 24;
            }
            else
            {
                end = BitConverter.ToUInt32(d, pos);
                count = BitConverter.ToUInt32(d, pos + 4);
                pos += 12;
            }
            int nameLen = d[pos++];
            if (end == 0) return null; // 子の並びの終わり
            var node = new Node { Name = Encoding.ASCII.GetString(d, pos, nameLen) };
            pos += nameLen;
            node.Props = new object[count];
            for (var i = 0; i < count; i++) node.Props[i] = ReadProp(d, ref pos);
            while (pos < end)
            {
                var c = ReadNode(d, ref pos, wide);
                if (c == null) break;
                node.Children.Add(c);
            }
            pos = (int)end;
            return node;
        }

        static object ReadProp(byte[] d, ref int pos)
        {
            var type = (char)d[pos++];
            switch (type)
            {
                case 'Y': { var v = BitConverter.ToInt16(d, pos); pos += 2; return v; }
                case 'C': { var v = d[pos] != 0; pos += 1; return v; }
                case 'I': { var v = BitConverter.ToInt32(d, pos); pos += 4; return v; }
                case 'F': { var v = BitConverter.ToSingle(d, pos); pos += 4; return v; }
                case 'D': { var v = BitConverter.ToDouble(d, pos); pos += 8; return v; }
                case 'L': { var v = BitConverter.ToInt64(d, pos); pos += 8; return v; }
                case 'S':
                {
                    var len = BitConverter.ToInt32(d, pos);
                    pos += 4;
                    var s = Encoding.UTF8.GetString(d, pos, len);
                    pos += len;
                    return s;
                }
                case 'R':
                {
                    var len = BitConverter.ToInt32(d, pos);
                    pos += 4;
                    var b = new byte[len];
                    Buffer.BlockCopy(d, pos, b, 0, len);
                    pos += len;
                    return b;
                }
                case 'f': return ReadArray(d, ref pos, 4, (src, n) => { var a = new float[n]; Buffer.BlockCopy(src, 0, a, 0, n * 4); return a; });
                case 'd': return ReadArray(d, ref pos, 8, (src, n) => { var a = new double[n]; Buffer.BlockCopy(src, 0, a, 0, n * 8); return a; });
                case 'i': return ReadArray(d, ref pos, 4, (src, n) => { var a = new int[n]; Buffer.BlockCopy(src, 0, a, 0, n * 4); return a; });
                case 'l': return ReadArray(d, ref pos, 8, (src, n) => { var a = new long[n]; Buffer.BlockCopy(src, 0, a, 0, n * 8); return a; });
                case 'b': return ReadArray(d, ref pos, 1, (src, n) => { var a = new bool[n]; for (var i = 0; i < n; i++) a[i] = src[i] != 0; return a; });
                default: throw new Exception($"FBX の読み取りに失敗しました（不明な型 '{type}'）。");
            }
        }

        static object ReadArray(byte[] d, ref int pos, int elem, Func<byte[], int, object> make)
        {
            var n = BitConverter.ToInt32(d, pos);
            var encoding = BitConverter.ToInt32(d, pos + 4);
            var len = BitConverter.ToInt32(d, pos + 8);
            pos += 12;
            byte[] raw;
            if (encoding == 1)
            {
                // zlib: 先頭 2 バイトのヘッダーを飛ばして deflate で展開
                raw = new byte[n * elem];
                using (var ms = new MemoryStream(d, pos + 2, len - 2))
                using (var z = new DeflateStream(ms, CompressionMode.Decompress))
                {
                    var read = 0;
                    while (read < raw.Length)
                    {
                        var r = z.Read(raw, read, raw.Length - read);
                        if (r <= 0) break;
                        read += r;
                    }
                }
            }
            else
            {
                raw = new byte[n * elem];
                Buffer.BlockCopy(d, pos, raw, 0, raw.Length);
            }
            pos += len;
            return make(raw, n);
        }

        // ================================================================ シーンの組み立て

        sealed class ModelNode
        {
            public long Id;
            public long Parent;
            public Matrix4x4 Local = Matrix4x4.identity;
            public Matrix4x4 Geometric = Matrix4x4.identity;
            public Matrix4x4? Global;
            public List<long> Geometries = new List<long>();
            public List<long> Materials = new List<long>();
        }

        sealed class MaterialInfo
        {
            public string Name;
            public Color Color = new Color(0.8f, 0.8f, 0.8f);
            public float Opacity = 1f;
            public long Texture;
        }

        public static Result Load(string path)
        {
            var data = File.ReadAllBytes(path);
            var root = Parse(data, out _);
            var objects = root.Child("Objects") ?? throw new Exception("FBX に物体が入っていません。");

            var models = new Dictionary<long, ModelNode>();
            var geometries = new Dictionary<long, Node>();
            var materials = new Dictionary<long, MaterialInfo>();
            var textures = new Dictionary<long, Node>();
            var videos = new Dictionary<long, Node>();
            foreach (var n in objects.Children)
            {
                var id = n.Long(0);
                switch (n.Name)
                {
                    case "Model":
                        models[id] = ReadModel(n, id);
                        break;
                    case "Geometry":
                        if (n.Str(2) == "Mesh") geometries[id] = n;
                        break;
                    case "Material":
                        materials[id] = ReadMaterial(n);
                        break;
                    case "Texture":
                        textures[id] = n;
                        break;
                    case "Video":
                        videos[id] = n;
                        break;
                }
            }

            var textureVideo = new Dictionary<long, long>();
            var connections = root.Child("Connections");
            if (connections != null)
            {
                foreach (var c in connections.All("C"))
                {
                    var kind = c.Str(0);
                    var child = c.Long(1);
                    var parent = c.Long(2);
                    if (models.TryGetValue(child, out var cm) && (parent == 0 || models.ContainsKey(parent))) cm.Parent = parent;
                    else if (geometries.ContainsKey(child) && models.TryGetValue(parent, out var gm)) gm.Geometries.Add(child);
                    else if (materials.ContainsKey(child) && models.TryGetValue(parent, out var mm)) mm.Materials.Add(child);
                    else if (textures.ContainsKey(child) && materials.TryGetValue(parent, out var mat))
                    {
                        var prop = kind == "OP" ? c.Str(3) : null;
                        // 色のテクスチャだけ使う（法線マップなどは使わない）
                        if (mat.Texture == 0 && (prop == null || prop == "DiffuseColor" || prop == "Maya|baseColor" || prop == "3dsMax|Parameters|base_color_map" || prop == "base_color_map"))
                            mat.Texture = child;
                    }
                    else if (videos.ContainsKey(child) && textures.ContainsKey(parent)) textureVideo[parent] = child;
                }
            }

            var axes = AxisConversion(root.Child("GlobalSettings"));

            // マテリアルの並び（ファイル全体で 1 つの並び。サブメッシュの番号になる）
            var materialOrder = new List<long>();
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var submeshes = new List<List<int>>();
            var hasNormals = true;

            foreach (var m in models.Values)
            {
                if (m.Geometries.Count == 0) continue;
                var global = GlobalOf(m, models) * m.Geometric;
                foreach (var gid in m.Geometries)
                {
                    var slots = new List<int>();
                    foreach (var mid in m.Materials)
                    {
                        var slot = materialOrder.IndexOf(mid);
                        if (slot < 0)
                        {
                            slot = materialOrder.Count;
                            materialOrder.Add(mid);
                        }
                        slots.Add(slot);
                    }
                    hasNormals &= AppendGeometry(geometries[gid], axes * global, slots, vertices, normals, uvs, submeshes, materialOrder);
                }
            }
            if (vertices.Count == 0) throw new Exception("FBX に形（メッシュ）が入っていません。");

            var mesh = new Mesh { name = Path.GetFileNameWithoutExtension(path), indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            if (hasNormals) mesh.SetNormals(normals);
            var used = new List<int>();
            for (var i = 0; i < submeshes.Count; i++)
                if (submeshes[i] != null && submeshes[i].Count > 0) used.Add(i);
            mesh.subMeshCount = used.Count;
            for (var i = 0; i < used.Count; i++) mesh.SetTriangles(submeshes[used[i]], i, false);
            mesh.RecalculateBounds();
            if (!hasNormals) mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.UploadMeshData(false);

            var result = new Result { Mesh = mesh, Materials = new Material[used.Count] };
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            var dir = Path.GetDirectoryName(path);
            var loaded = new Dictionary<long, Texture2D>();
            for (var i = 0; i < used.Count; i++)
            {
                var slot = used[i];
                var info = slot < materialOrder.Count && materials.TryGetValue(materialOrder[slot], out var mi) ? mi : new MaterialInfo { Name = "Default" };
                var mat = new Material(shader) { name = info.Name };
                mat.SetColor("_BaseColor", new Color(info.Color.r, info.Color.g, info.Color.b, 1f));
                mat.SetFloat("_Smoothness", 0.2f);
                if (info.Texture != 0)
                {
                    if (!loaded.TryGetValue(info.Texture, out var tex))
                    {
                        tex = LoadTexture(textures[info.Texture], textureVideo.TryGetValue(info.Texture, out var vid) ? videos[vid] : null, dir);
                        loaded[info.Texture] = tex;
                        if (tex != null) result.Textures.Add(tex);
                    }
                    if (tex != null)
                    {
                        mat.SetTexture("_BaseMap", tex);
                        // テクスチャを貼るときは色で暗くしない（FBX の DiffuseColor は 0.8 のことが多い）
                        mat.SetColor("_BaseColor", Color.white);
                        if (HasCutout(tex)) MakeCutout(mat);
                    }
                }
                result.Materials[i] = mat;
            }
            return result;
        }

        static ModelNode ReadModel(Node n, long id)
        {
            var m = new ModelNode { Id = id };
            Vector3 t = Vector3.zero, r = Vector3.zero, s = Vector3.one;
            Vector3 pre = Vector3.zero, post = Vector3.zero;
            Vector3 rp = Vector3.zero, sp = Vector3.zero, roff = Vector3.zero, soff = Vector3.zero;
            Vector3 gt = Vector3.zero, gr = Vector3.zero, gs = Vector3.one;
            var order = 0;
            var props = n.Child("Properties70");
            if (props != null)
            {
                foreach (var p in props.All("P"))
                {
                    switch (p.Str(0))
                    {
                        case "Lcl Translation": t = Vec(p); break;
                        case "Lcl Rotation": r = Vec(p); break;
                        case "Lcl Scaling": s = Vec(p); break;
                        case "PreRotation": pre = Vec(p); break;
                        case "PostRotation": post = Vec(p); break;
                        case "RotationPivot": rp = Vec(p); break;
                        case "ScalingPivot": sp = Vec(p); break;
                        case "RotationOffset": roff = Vec(p); break;
                        case "ScalingOffset": soff = Vec(p); break;
                        case "GeometricTranslation": gt = Vec(p); break;
                        case "GeometricRotation": gr = Vec(p); break;
                        case "GeometricScaling": gs = Vec(p); break;
                        case "RotationOrder": order = (int)p.Long(4); break;
                    }
                }
            }
            // FBX の変換: T * Roff * Rp * Rpre * R * Rpost^-1 * Rp^-1 * Soff * Sp * S * Sp^-1
            m.Local = Matrix4x4.Translate(t) * Matrix4x4.Translate(roff) * Matrix4x4.Translate(rp)
                * Euler(pre, 0) * Euler(r, order) * Euler(post, 0).inverse
                * Matrix4x4.Translate(-rp) * Matrix4x4.Translate(soff) * Matrix4x4.Translate(sp)
                * Matrix4x4.Scale(s) * Matrix4x4.Translate(-sp);
            m.Geometric = Matrix4x4.Translate(gt) * Euler(gr, 0) * Matrix4x4.Scale(gs);
            return m;
        }

        static Vector3 Vec(Node p) => new Vector3((float)ToDouble(p.Prop(4)), (float)ToDouble(p.Prop(5)), (float)ToDouble(p.Prop(6)));

        /// <summary>FBX のオイラー角（度）。order は FBX の EFbxRotationOrder（0 = XYZ: X を最初に回す）</summary>
        static Matrix4x4 Euler(Vector3 deg, int order)
        {
            if (deg == Vector3.zero) return Matrix4x4.identity;
            var x = Matrix4x4.Rotate(Quaternion.AngleAxis(deg.x, Vector3.right));
            var y = Matrix4x4.Rotate(Quaternion.AngleAxis(deg.y, Vector3.up));
            var z = Matrix4x4.Rotate(Quaternion.AngleAxis(deg.z, Vector3.forward));
            switch (order)
            {
                case 1: return y * z * x; // XZY
                case 2: return x * z * y; // YZX
                case 3: return z * x * y; // YXZ
                case 4: return y * x * z; // ZXY
                case 5: return x * y * z; // ZYX
                default: return z * y * x; // XYZ
            }
        }

        static Matrix4x4 GlobalOf(ModelNode m, Dictionary<long, ModelNode> models)
        {
            if (m.Global.HasValue) return m.Global.Value;
            var g = m.Local;
            if (m.Parent != 0 && m.Parent != m.Id && models.TryGetValue(m.Parent, out var p))
            {
                m.Global = Matrix4x4.identity; // 親子が輪になっていても止まるように
                g = GlobalOf(p, models) * m.Local;
            }
            m.Global = g;
            return g;
        }

        /// <summary>FBX の軸と単位を Unity（Y が上、左手系、メートル）に合わせる行列</summary>
        static Matrix4x4 AxisConversion(Node globalSettings)
        {
            int up = 1, upSign = 1, front = 2, frontSign = 1, coord = 0, coordSign = 1;
            var unit = 1.0;
            var props = globalSettings?.Child("Properties70");
            if (props != null)
            {
                foreach (var p in props.All("P"))
                {
                    switch (p.Str(0))
                    {
                        case "UpAxis": up = (int)p.Long(4); break;
                        case "UpAxisSign": upSign = (int)p.Long(4); break;
                        case "FrontAxis": front = (int)p.Long(4); break;
                        case "FrontAxisSign": frontSign = (int)p.Long(4); break;
                        case "CoordAxis": coord = (int)p.Long(4); break;
                        case "CoordAxisSign": coordSign = (int)p.Long(4); break;
                        case "UnitScaleFactor": unit = ToDouble(p.Prop(4)); break;
                    }
                }
            }
            Vector3 Axis(int i, int sign)
            {
                var v = Vector3.zero;
                v[Mathf.Clamp(i, 0, 2)] = sign < 0 ? -1f : 1f;
                return v;
            }
            // ファイルの右・上・前を、Y が上の右手系の X・Y・Z へ
            var right = Axis(coord, coordSign);
            var upV = Axis(up, upSign);
            var frontV = Axis(front, frontSign);
            // 右手系にならない組み合わせなら、前の符号を反対にする（FrontAxisSign の書き方がツールで違うため）
            if (Vector3.Dot(Vector3.Cross(right, upV), frontV) < 0f) frontV = -frontV;
            var toYUp = Matrix4x4.identity;
            toYUp.SetRow(0, new Vector4(right.x, right.y, right.z, 0f));
            toYUp.SetRow(1, new Vector4(upV.x, upV.y, upV.z, 0f));
            toYUp.SetRow(2, new Vector4(frontV.x, frontV.y, frontV.z, 0f));
            // 右手系 → Unity の左手系は X を反対に（Unity の FBX 取り込みと同じ）。単位はセンチ（1）→ メートル
            var meters = (float)(unit * 0.01);
            if (meters <= 0f) meters = 0.01f;
            return Matrix4x4.Scale(new Vector3(-meters, meters, meters)) * toYUp;
        }

        struct VertexKey : IEquatable<VertexKey>
        {
            public int Control;
            public Vector3 Normal;
            public Vector2 Uv;

            public bool Equals(VertexKey o) => Control == o.Control && Normal.Equals(o.Normal) && Uv.Equals(o.Uv);
            public override bool Equals(object obj) => obj is VertexKey k && Equals(k);
            public override int GetHashCode() => Control * 397 ^ Normal.GetHashCode() * 17 ^ Uv.GetHashCode();
        }

        /// <summary>メッシュ 1 つ分を足す。法線があれば true</summary>
        static bool AppendGeometry(Node g, Matrix4x4 matrix, List<int> slots,
            List<Vector3> vertices, List<Vector3> normals, List<Vector2> uvs, List<List<int>> submeshes, List<long> materialOrder)
        {
            var pos = Doubles(g.Child("Vertices"));
            var index = Ints(g.Child("PolygonVertexIndex"));
            if (pos == null || index == null) return true;

            var normalLayer = g.Child("LayerElementNormal");
            var uvLayer = g.Child("LayerElementUV");
            var matLayer = g.Child("LayerElementMaterial");
            var normalData = Doubles(normalLayer?.Child("Normals"));
            var normalIndex = Ints(normalLayer?.Child("NormalsIndex"));
            var uvData = Doubles(uvLayer?.Child("UV"));
            var uvIndex = Ints(uvLayer?.Child("UVIndex"));
            var matData = Ints(matLayer?.Child("Materials"));
            var normalMap = normalLayer?.Child("MappingInformationType")?.Str(0) ?? "";
            var normalRef = normalLayer?.Child("ReferenceInformationType")?.Str(0) ?? "";
            var uvMap = uvLayer?.Child("MappingInformationType")?.Str(0) ?? "";
            var uvRef = uvLayer?.Child("ReferenceInformationType")?.Str(0) ?? "";
            var matMap = matLayer?.Child("MappingInformationType")?.Str(0) ?? "AllSame";

            var normalMatrix = matrix.inverse.transpose;
            // 裏返る変換（Unity への X 反転、負の大きさ）なら、三角形の向きも反対に
            var flip = matrix.determinant < 0f;

            var weld = new Dictionary<VertexKey, int>();
            var poly = new List<int>();
            var polyIndex = 0;
            for (var corner = 0; corner < index.Length; corner++)
            {
                var raw = index[corner];
                var last = raw < 0;
                var control = last ? ~raw : raw;
                if (control * 3 + 2 >= pos.Length) control = 0;

                var p = matrix.MultiplyPoint3x4(new Vector3((float)pos[control * 3], (float)pos[control * 3 + 1], (float)pos[control * 3 + 2]));
                var n = Vector3.zero;
                if (normalData != null)
                {
                    var ni = LayerIndex(normalMap, normalRef, normalIndex, corner, control, polyIndex);
                    if (ni >= 0 && ni * 3 + 2 < normalData.Length)
                        n = normalMatrix.MultiplyVector(new Vector3((float)normalData[ni * 3], (float)normalData[ni * 3 + 1], (float)normalData[ni * 3 + 2])).normalized;
                }
                var uv = Vector2.zero;
                if (uvData != null)
                {
                    var ui = LayerIndex(uvMap, uvRef, uvIndex, corner, control, polyIndex);
                    if (ui >= 0 && ui * 2 + 1 < uvData.Length) uv = new Vector2((float)uvData[ui * 2], (float)uvData[ui * 2 + 1]);
                }
                var key = new VertexKey { Control = control, Normal = n, Uv = uv };
                if (!weld.TryGetValue(key, out var vi))
                {
                    vi = vertices.Count;
                    vertices.Add(p);
                    normals.Add(n);
                    uvs.Add(uv);
                    weld[key] = vi;
                }
                poly.Add(vi);

                if (!last) continue;
                // 多角形を扇形に三角形へ分ける
                var local = 0;
                if (matData != null && matData.Length > 0)
                    local = matMap == "AllSame" ? matData[0] : polyIndex < matData.Length ? matData[polyIndex] : matData[0];
                int slot;
                if (slots.Count == 0)
                {
                    // マテリアルの付いていない物は、共通の「なし」の枠（番号 -1 を並びの末尾に）
                    slot = materialOrder.IndexOf(-1);
                    if (slot < 0)
                    {
                        slot = materialOrder.Count;
                        materialOrder.Add(-1);
                    }
                }
                else slot = slots[Mathf.Clamp(local, 0, slots.Count - 1)];
                while (submeshes.Count <= slot) submeshes.Add(null);
                var tris = submeshes[slot] ??= new List<int>();
                for (var k = 1; k + 1 < poly.Count; k++)
                {
                    if (flip)
                    {
                        tris.Add(poly[0]);
                        tris.Add(poly[k + 1]);
                        tris.Add(poly[k]);
                    }
                    else
                    {
                        tris.Add(poly[0]);
                        tris.Add(poly[k]);
                        tris.Add(poly[k + 1]);
                    }
                }
                poly.Clear();
                polyIndex++;
            }
            return normalData != null;
        }

        static int LayerIndex(string mapping, string reference, int[] indices, int corner, int control, int polygon)
        {
            int i;
            switch (mapping)
            {
                case "ByVertice":
                case "ByVertex":
                case "ByControlPoint":
                    i = control;
                    break;
                case "ByPolygon":
                    i = polygon;
                    break;
                case "AllSame":
                    i = 0;
                    break;
                default: // ByPolygonVertex
                    i = corner;
                    break;
            }
            if (reference == "IndexToDirect" || reference == "Index")
            {
                if (indices == null || i >= indices.Length) return -1;
                i = indices[i];
            }
            return i;
        }

        static MaterialInfo ReadMaterial(Node n)
        {
            var name = n.Str(1) ?? "";
            var cut = name.IndexOf('\0');
            var info = new MaterialInfo { Name = cut >= 0 ? name.Substring(0, cut) : name };
            var factor = 1f;
            var props = n.Child("Properties70");
            if (props == null) return info;
            foreach (var p in props.All("P"))
            {
                switch (p.Str(0))
                {
                    case "DiffuseColor":
                    case "Maya|baseColor":
                        var v = Vec(p);
                        info.Color = new Color(v.x, v.y, v.z);
                        break;
                    case "DiffuseFactor":
                        factor = (float)ToDouble(p.Prop(4));
                        break;
                    case "Opacity":
                        info.Opacity = (float)ToDouble(p.Prop(4));
                        break;
                }
            }
            // DiffuseFactor が 0 のファイル（色が真っ黒になる）は無視する
            if (factor > 0.01f) info.Color *= factor;
            info.Color.a = 1f;
            return info;
        }

        // ================================================================ テクスチャ

        static Texture2D LoadTexture(Node texture, Node video, string dir)
        {
            byte[] bytes = null;
            if (video?.Child("Content")?.Prop(0) is byte[] content && content.Length > 0) bytes = content;
            if (bytes == null)
            {
                foreach (var candidate in TextureCandidates(texture, video, dir))
                {
                    try
                    {
                        if (!File.Exists(candidate)) continue;
                        bytes = File.ReadAllBytes(candidate);
                        break;
                    }
                    catch (Exception)
                    {
                        // パスの文字が不正などは次の候補へ
                    }
                }
            }
            if (bytes == null) return null;
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
            // png / jpg だけ（tga・psd などは読めないので色だけになる）
            if (!tex.LoadImage(bytes, false))
            {
                UnityEngine.Object.Destroy(tex);
                return null;
            }
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.anisoLevel = 4;
            tex.Apply(true, false);
            return tex;
        }

        static IEnumerable<string> TextureCandidates(Node texture, Node video, string dir)
        {
            var names = new List<string>();
            void Add(string s)
            {
                if (!string.IsNullOrWhiteSpace(s) && !names.Contains(s)) names.Add(s);
            }
            Add(texture.Child("RelativeFilename")?.Str(0));
            Add(texture.Child("FileName")?.Str(0));
            Add(video?.Child("RelativeFilename")?.Str(0));
            Add(video?.Child("Filename")?.Str(0));
            foreach (var n in names)
            {
                var norm = n.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
                if (Path.IsPathRooted(norm)) yield return norm;
                else yield return Path.Combine(dir, norm);
                // 別の PC で作ったファイルは絶対パスがずれているので、ファイル名だけで FBX の横・textures フォルダ・.fbm フォルダを探す
                var file = Path.GetFileName(norm);
                yield return Path.Combine(dir, file);
                yield return Path.Combine(dir, "textures", file);
                yield return Path.Combine(dir, "Textures", file);
                foreach (var fbm in SafeDirectories(dir, "*.fbm")) yield return Path.Combine(fbm, file);
            }
        }

        static string[] SafeDirectories(string dir, string pattern)
        {
            try
            {
                return Directory.GetDirectories(dir, pattern);
            }
            catch (Exception)
            {
                return Array.Empty<string>();
            }
        }

        /// <summary>透明な部分のある画像か（葉っぱや髪の切り抜き）</summary>
        static bool HasCutout(Texture2D tex)
        {
            var px = tex.GetPixels32(0);
            var step = Mathf.Max(1, px.Length / 65536);
            for (var i = 0; i < px.Length; i += step)
                if (px[i].a < 128) return true;
            return false;
        }

        static void MakeCutout(Material mat)
        {
            mat.SetFloat("_AlphaClip", 1f);
            mat.SetFloat("_Cutoff", 0.5f);
            mat.EnableKeyword("_ALPHATEST_ON");
            mat.SetFloat("_Cull", (float)CullMode.Off);
            mat.renderQueue = (int)RenderQueue.AlphaTest;
        }
    }
}
