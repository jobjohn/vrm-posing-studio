using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PosingStudio
{
    public enum SceneObjectKind
    {
        DirectionalLight,
        PointLight,
        SpotLight,
        Floor,
        Wall,
        Box,
        Cylinder,
        Sphere,
        // エフェクト（粒子）。保存ファイルには番号で残るので、足すときは末尾に
        Fire,
        Fireball,
        WaterSplash,
        Bubbles,
        Wind,
        Leaves,
        Petals,
        Snow,
        Smoke,
        Sparkles,
        // 読み込んだ 3D モデル（FBX）
        Model,
    }

    public enum ShadowMode
    {
        None = 0,
        Hard = 1,
        Soft = 2,
    }

    /// <summary>追加したライト・ステージの物体の設定。これが正で、GameObject は Apply で合わせる（取り消し履歴にもこのまま積む）</summary>
    [Serializable]
    public sealed class SceneObjectData
    {
        public int id;
        public SceneObjectKind kind;
        public string name;
        public bool visible = true;
        public Vector3 position;
        public Quaternion rotation = Quaternion.identity;
        public Vector3 scale = Vector3.one;
        public Color color = Color.white;

        // ライト
        public float intensity = 1f;
        public float range = 8f;
        public float spotAngle = 45f;
        /// <summary>スポットの内側（くっきり明るい部分）の割合 0〜100</summary>
        public float innerSpotPercent = 60f;
        public ShadowMode shadows = ShadowMode.Soft;
        public float shadowStrength = 0.8f;
        /// <summary>動かしても常にモデルの中心を向く（Blender の Track To 拘束と同じ）</summary>
        public bool aimAtModel;

        // 物体
        public float smoothness = 0.3f;
        public float metallic;
        public bool castShadows = true;
        public bool receiveShadows = true;

        // エフェクト（色は color、量は intensity、大きさは scale.x を使う）
        /// <summary>動きの速さ（1 がふつう）</summary>
        public float speed = 1f;
        /// <summary>粒の出かたを決める種。変えると形が変わる（同じ種なら毎回同じ形）</summary>
        public int seed = 1;
        /// <summary>動きを止めて、今の形のままにする（静止画用）</summary>
        public bool paused;
        /// <summary>周りを照らす明るさ（0 で照らさない）</summary>
        public float glow;

        /// <summary>付けているボーン（HumanBodyBones + 1。0 は付けていない）。ボーンが動くと一緒に動く</summary>
        public int attachBone;
        /// <summary>付けているボーンから見た位置と向き</summary>
        public Vector3 attachOffset;
        public Quaternion attachRotation = Quaternion.identity;

        /// <summary>読み込んだモデルのファイル（kind が Model のとき）</summary>
        public string modelPath;

        public bool IsLight => kind <= SceneObjectKind.SpotLight;
        public bool IsEffect => kind >= SceneObjectKind.Fire && kind <= SceneObjectKind.Sparkles;
        /// <summary>読み込んだ 3D モデル（FBX）</summary>
        public bool IsModel => kind == SceneObjectKind.Model;
        /// <summary>床・壁・箱などの形と、読み込んだモデル</summary>
        public bool IsShape => !IsLight && !IsEffect;
        public bool IsAttached => attachBone > 0;
        public HumanBodyBones AttachedBone => (HumanBodyBones)(attachBone - 1);

        public SceneObjectData Clone() => (SceneObjectData)MemberwiseClone();
    }

    /// <summary>ワークスペースに置いた物体 1 つ</summary>
    public sealed class SceneObject
    {
        public SceneObjectData Data;
        public GameObject Go;
        public Light Light;
        public MeshFilter Filter;
        public MeshRenderer Renderer;
        public MeshCollider Collider;
        public Material Material;
        public EffectFactory.Instance Effect;
        public string EffectSignature;
        /// <summary>止めているエフェクトを最後に作ったときの置き場所（動かしたら、その場所で作り直す）</summary>
        public Matrix4x4 EffectPose;
        /// <summary>ボーンに合わせて最後に置いた位置と向き。Data の位置がこれと違えば、ユーザーが動かしたということ</summary>
        public Vector3 SyncedPosition;
        public Quaternion SyncedRotation;
        public bool Synced;

        public int Id => Data.id;
        public string Name => Data.name;
        public bool IsLight => Data.IsLight;
        public bool IsEffect => Data.IsEffect;
        public bool IsShape => Data.IsShape;
        public bool IsModel => Data.IsModel;
        /// <summary>ビューポートに印（球）を出してクリックで選ぶ物体（ライトとエフェクト）</summary>
        public bool HasMarker => Data.IsLight || Data.IsEffect;
        public Transform Transform => Go.transform;
    }

    /// <summary>追加したライト・ステージの物体の一覧</summary>
    public sealed class SceneObjects
    {
        /// <summary>物体はこのレイヤーに置き、クリックで選べるようにする</summary>
        public const int Layer = 30;
        public const int LayerMask = 1 << Layer;

        public static readonly string[] KindNames =
        {
            "ディレクショナルライト", "ポイントライト", "スポットライト", "床", "壁", "箱", "円柱", "球",
            "炎", "火球", "水しぶき", "泡", "風", "木の葉", "花びら", "雪", "煙", "キラキラ", "モデル",
        };
        public static readonly string[] ShadowNames = { "なし", "くっきり", "やわらか" };

        readonly Transform parent;
        readonly List<SceneObject> items = new List<SceneObject>();
        readonly Dictionary<PrimitiveType, Mesh> meshes = new Dictionary<PrimitiveType, Mesh>();
        /// <summary>読み込んだモデル（同じファイルは 1 回だけ読む。読めなかったものは null）</summary>
        readonly Dictionary<string, FbxLoader.Result> models = new Dictionary<string, FbxLoader.Result>(StringComparer.OrdinalIgnoreCase);
        Shader litShader;
        int nextId = 1;

        public IReadOnlyList<SceneObject> Items => items;
        /// <summary>物体の追加・削除・名前や種類の変更</summary>
        public event Action ListChanged;

        public SceneObjects(Transform parent)
        {
            this.parent = parent;
        }

        public SceneObject Find(int id) => items.Find(o => o.Id == id);

        /// <summary>種類ごとの初期値で新しく置く。target はライトを向ける先（モデルの中心）</summary>
        public SceneObject Add(SceneObjectKind kind, Vector3 target)
        {
            var d = new SceneObjectData { kind = kind, name = NewName(kind) };
            switch (kind)
            {
                case SceneObjectKind.DirectionalLight:
                    d.position = target + new Vector3(0.8f, 1.4f, 1.6f);
                    d.rotation = Quaternion.Euler(40f, 200f, 0f);
                    d.color = new Color(1f, 0.97f, 0.92f);
                    d.intensity = 0.8f;
                    break;
                case SceneObjectKind.PointLight:
                    d.position = target + new Vector3(0.9f, 0.6f, 1.0f);
                    d.color = new Color(1f, 0.85f, 0.7f);
                    d.intensity = 2f;
                    d.range = 5f;
                    d.shadows = ShadowMode.None;
                    break;
                case SceneObjectKind.SpotLight:
                    d.position = target + new Vector3(0f, 1.6f, 1.8f);
                    d.aimAtModel = true;
                    d.rotation = Quaternion.LookRotation(target - d.position);
                    d.intensity = 4f;
                    d.range = 8f;
                    d.spotAngle = 40f;
                    break;
                case SceneObjectKind.Floor:
                    d.position = new Vector3(0f, -0.01f, 0f);
                    d.scale = new Vector3(4f, 0.02f, 4f);
                    d.color = new Color(0.62f, 0.62f, 0.65f);
                    d.castShadows = false;
                    break;
                case SceneObjectKind.Wall:
                    d.position = new Vector3(0f, 1.25f, -1.5f);
                    d.scale = new Vector3(4f, 2.5f, 0.05f);
                    d.color = new Color(0.85f, 0.85f, 0.87f);
                    break;
                case SceneObjectKind.Box:
                    d.position = new Vector3(0.8f, 0.25f, 0f);
                    d.scale = Vector3.one * 0.5f;
                    d.color = new Color(0.75f, 0.75f, 0.78f);
                    break;
                case SceneObjectKind.Cylinder:
                    // Unity の円柱は高さ 2 なので、高さ 0.5 m にするには y を 0.25 に
                    d.position = new Vector3(-0.8f, 0.25f, 0f);
                    d.scale = new Vector3(0.4f, 0.25f, 0.4f);
                    d.color = new Color(0.75f, 0.75f, 0.78f);
                    break;
                case SceneObjectKind.Sphere:
                    d.position = new Vector3(0.8f, 0.25f, 0.6f);
                    d.scale = Vector3.one * 0.5f;
                    d.color = new Color(0.75f, 0.75f, 0.78f);
                    break;
                default:
                    SetEffectDefaults(d, target);
                    break;
            }
            return Create(d);
        }

        /// <summary>エフェクトのはじめの置き場所と設定。target はモデルの中心、足元は y = 0 付近</summary>
        static void SetEffectDefaults(SceneObjectData d, Vector3 target)
        {
            var floor = new Vector3(target.x, 0f, target.z);
            d.color = EffectFactory.DefaultColor(d.kind);
            d.glow = EffectFactory.DefaultGlow(d.kind);
            d.intensity = 1f;
            d.seed = NewSeed();
            d.castShadows = false;
            switch (d.kind)
            {
                case SceneObjectKind.Fire:
                    d.position = floor + new Vector3(0.75f, 0f, 0.35f);
                    break;
                case SceneObjectKind.Fireball:
                    d.position = target + new Vector3(0.55f, 0.25f, 0.45f);
                    break;
                case SceneObjectKind.WaterSplash:
                    d.position = floor + new Vector3(0.7f, 0f, 0.45f);
                    break;
                case SceneObjectKind.Bubbles:
                    d.position = target + new Vector3(0f, 0.1f, 0.3f);
                    break;
                case SceneObjectKind.Wind:
                    // 横から吹き抜ける（+Z が流れる向き。キャラクターの右から左へ）
                    d.position = target;
                    d.rotation = Quaternion.LookRotation(Vector3.left);
                    break;
                case SceneObjectKind.Leaves:
                case SceneObjectKind.Petals:
                    d.position = target;
                    d.rotation = Quaternion.LookRotation(Vector3.left);
                    break;
                case SceneObjectKind.Snow:
                    d.position = target;
                    break;
                case SceneObjectKind.Smoke:
                    d.position = floor + new Vector3(-0.75f, 0f, 0.35f);
                    break;
                case SceneObjectKind.Sparkles:
                    d.position = target + new Vector3(0f, 0.2f, 0.15f);
                    break;
            }
        }

        static int NewSeed() => UnityEngine.Random.Range(1, 1_000_000);

        public SceneObject Duplicate(SceneObject source)
        {
            var d = source.Data.Clone();
            d.id = 0;
            d.name = NewName(d.kind, d.modelPath);
            // エフェクトは形を変えて、同じ見た目が 2 つ並ばないようにする
            if (d.IsEffect) d.seed = NewSeed();
            return Create(d);
        }

        /// <summary>エフェクトの形を変える（種を引き直す）</summary>
        public static int RandomSeed() => NewSeed();

        SceneObject Create(SceneObjectData d)
        {
            if (d.id == 0) d.id = nextId++;
            else nextId = Mathf.Max(nextId, d.id + 1);
            var go = new GameObject(d.name) { layer = Layer };
            go.transform.SetParent(parent, false);
            var o = new SceneObject { Data = d, Go = go };
            items.Add(o);
            Apply(o);
            ListChanged?.Invoke();
            return o;
        }

        string NewName(SceneObjectKind kind, string modelPath = null)
        {
            var baseName = kind == SceneObjectKind.Model && !string.IsNullOrEmpty(modelPath)
                ? System.IO.Path.GetFileNameWithoutExtension(modelPath)
                : KindNames[(int)kind];
            for (var n = 1; ; n++)
            {
                var name = $"{baseName} {n}";
                if (!items.Exists(o => o.Data.name == name)) return name;
            }
        }

        public void Remove(SceneObject o)
        {
            if (!items.Remove(o)) return;
            Destroy(o);
            ListChanged?.Invoke();
        }

        static void Destroy(SceneObject o)
        {
            RemoveEffect(o);
            if (o.Material != null) UnityEngine.Object.Destroy(o.Material);
            if (o.Go != null) UnityEngine.Object.Destroy(o.Go);
        }

        /// <summary>Data の内容を GameObject に反映する。種類が変わったときは部品を付け替える</summary>
        public void Apply(SceneObject o)
        {
            var d = o.Data;
            var t = o.Go.transform;
            t.SetPositionAndRotation(d.position, d.rotation);
            // エフェクトは縦横同じ割合で（粒の形がゆがまないように）
            t.localScale = d.IsLight ? Vector3.one : d.IsEffect ? Vector3.one * Mathf.Max(0.01f, d.scale.x) : d.scale;
            o.Go.name = d.name;

            if (d.IsEffect)
            {
                RemoveMesh(o);
                RemoveLight(o);
                var signature = EffectFactory.Signature(d);
                if (o.Effect == null || o.EffectSignature != signature)
                {
                    RemoveEffect(o);
                    o.Effect = EffectFactory.Build(t, d);
                    o.EffectSignature = signature;
                    o.EffectPose = t.localToWorldMatrix;
                }
                else if (d.paused && o.EffectPose != t.localToWorldMatrix)
                {
                    // 止めているときに動かしたら、新しい場所で同じ形に作り直す（世界に残った粒が置き去りにならないように）
                    EffectFactory.Restart(o.Effect, d);
                    o.EffectPose = t.localToWorldMatrix;
                }
                EffectFactory.ApplyLive(o.Effect, d);
                return;
            }
            RemoveEffect(o);

            if (d.IsLight)
            {
                RemoveMesh(o);
                if (o.Light == null) o.Light = o.Go.AddComponent<Light>();
                var l = o.Light;
                l.type = d.kind == SceneObjectKind.DirectionalLight ? LightType.Directional : d.kind == SceneObjectKind.PointLight ? LightType.Point : LightType.Spot;
                l.color = d.color;
                l.intensity = d.intensity;
                l.range = d.range;
                l.spotAngle = d.spotAngle;
                l.innerSpotAngle = d.spotAngle * Mathf.Clamp01(d.innerSpotPercent / 100f);
                l.shadows = d.shadows == ShadowMode.None ? LightShadows.None : d.shadows == ShadowMode.Hard ? LightShadows.Hard : LightShadows.Soft;
                l.shadowStrength = d.shadowStrength;
                l.shadowBias = 0.02f;
                l.shadowNormalBias = 0.2f;
                l.renderMode = LightRenderMode.ForcePixel;
                l.enabled = d.visible;
            }
            else
            {
                RemoveLight(o);
                if (o.Filter == null)
                {
                    o.Filter = o.Go.AddComponent<MeshFilter>();
                    o.Renderer = o.Go.AddComponent<MeshRenderer>();
                    o.Collider = o.Go.AddComponent<MeshCollider>();
                    if (litShader == null) litShader = Shader.Find("Universal Render Pipeline/Lit");
                    o.Material = new Material(litShader);
                    o.Renderer.sharedMaterial = o.Material;
                }
                var model = d.IsModel ? ModelFor(d.modelPath) : null;
                var mesh = model != null ? model.Mesh : MeshFor(d.kind);
                if (o.Filter.sharedMesh != mesh) o.Filter.sharedMesh = mesh;
                if (o.Collider.sharedMesh != mesh) o.Collider.sharedMesh = mesh;
                // モデルはファイルのマテリアルのまま（読めなかったときは箱で代わりに出す）
                if (model != null) o.Renderer.sharedMaterials = model.Materials;
                else if (o.Renderer.sharedMaterial != o.Material || o.Renderer.sharedMaterials.Length != 1) o.Renderer.sharedMaterial = o.Material;
                o.Material.SetColor("_BaseColor", d.color);
                o.Material.SetFloat("_Smoothness", d.smoothness);
                o.Material.SetFloat("_Metallic", d.metallic);
                o.Renderer.shadowCastingMode = d.castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
                o.Renderer.receiveShadows = d.receiveShadows;
                o.Renderer.enabled = d.visible;
                o.Collider.enabled = d.visible;
            }
        }

        static void RemoveLight(SceneObject o)
        {
            if (o.Light == null) return;
            UnityEngine.Object.Destroy(o.Light);
            o.Light = null;
        }

        static void RemoveEffect(SceneObject o)
        {
            if (o.Effect == null) return;
            UnityEngine.Object.Destroy(o.Effect.Root);
            o.Effect = null;
            o.EffectSignature = null;
        }

        /// <summary>
        /// ボーンに付けた物体を、ボーンに合わせて動かす（毎フレーム）。
        /// 前回合わせた位置からユーザーが動かしていたら、その場所をボーンから見た新しい位置として覚え直す
        /// </summary>
        public void UpdateAttachments(Func<HumanBodyBones, Transform> boneOf)
        {
            foreach (var o in items)
            {
                var d = o.Data;
                if (!d.IsAttached)
                {
                    o.Synced = false;
                    continue;
                }
                var bone = boneOf(d.AttachedBone);
                if (bone == null)
                {
                    o.Synced = false;
                    continue;
                }
                var moved = o.Synced && ((d.position - o.SyncedPosition).sqrMagnitude > 1e-10f || Quaternion.Angle(d.rotation, o.SyncedRotation) > 0.001f);
                if (moved) StoreAttachOffset(d, bone);
                else
                {
                    var p = bone.TransformPoint(d.attachOffset);
                    var r = bone.rotation * d.attachRotation;
                    if ((p - d.position).sqrMagnitude > 1e-10f || Quaternion.Angle(r, d.rotation) > 0.001f)
                    {
                        d.position = p;
                        d.rotation = r;
                        Apply(o);
                    }
                }
                o.SyncedPosition = d.position;
                o.SyncedRotation = d.rotation;
                o.Synced = true;
            }
        }

        /// <summary>今の位置と向きを、ボーンから見た位置と向きとして覚える</summary>
        public static void StoreAttachOffset(SceneObjectData d, Transform bone)
        {
            d.attachOffset = bone.InverseTransformPoint(d.position);
            d.attachRotation = Quaternion.Inverse(bone.rotation) * d.rotation;
        }

        static void RemoveMesh(SceneObject o)
        {
            if (o.Filter == null) return;
            UnityEngine.Object.Destroy(o.Collider);
            UnityEngine.Object.Destroy(o.Renderer);
            UnityEngine.Object.Destroy(o.Filter);
            UnityEngine.Object.Destroy(o.Material);
            o.Collider = null;
            o.Renderer = null;
            o.Filter = null;
            o.Material = null;
        }

        /// <summary>モデルのファイルを読む（読んだものは覚えておく）。読めなければ例外</summary>
        public FbxLoader.Result LoadModel(string path)
        {
            if (models.TryGetValue(path, out var cached) && cached != null) return cached;
            var r = FbxLoader.Load(path);
            models[path] = r;
            return r;
        }

        /// <summary>覚えているモデル。まだなら読む。読めなければ null（警告だけ出す）</summary>
        FbxLoader.Result ModelFor(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (models.TryGetValue(path, out var cached)) return cached;
            try
            {
                return LoadModel(path);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[PosingStudio] Model {path}: {e.Message}");
                models[path] = null;
                return null;
            }
        }

        /// <summary>モデルを置く。はじめはキャラクターの横の床の上（モデルの一番下が床に付くように）</summary>
        public SceneObject AddModel(string path, Vector3 target)
        {
            var model = LoadModel(path);
            var d = new SceneObjectData { kind = SceneObjectKind.Model, modelPath = path, name = NewName(SceneObjectKind.Model, path) };
            var b = model.Mesh.bounds;
            d.position = new Vector3(target.x + 0.5f + b.extents.x - b.center.x, -b.min.y, target.z - b.center.z);
            return Create(d);
        }

        Mesh MeshFor(SceneObjectKind kind)
        {
            var type = kind == SceneObjectKind.Cylinder ? PrimitiveType.Cylinder : kind == SceneObjectKind.Sphere ? PrimitiveType.Sphere : PrimitiveType.Cube;
            if (meshes.TryGetValue(type, out var m)) return m;
            var go = GameObject.CreatePrimitive(type);
            m = go.GetComponent<MeshFilter>().sharedMesh;
            UnityEngine.Object.Destroy(go);
            meshes[type] = m;
            return m;
        }

        /// <summary>画面のクリック位置にある物体（ライトは除く）</summary>
        public SceneObject Raycast(Ray ray)
        {
            if (!Physics.Raycast(ray, out var hit, 1000f, LayerMask)) return null;
            return items.Find(o => o.Collider == hit.collider);
        }

        /// <summary>画面のクリック位置にある物体と、当たった面（吸着用）</summary>
        public SceneObject Raycast(Ray ray, out RaycastHit hit) => Raycast(ray, null, out hit);

        /// <summary>ignore を除いた、一番手前の物体と当たった面</summary>
        public SceneObject Raycast(Ray ray, SceneObject ignore, out RaycastHit hit)
        {
            hit = default;
            SceneObject best = null;
            foreach (var h in Physics.RaycastAll(ray, 1000f, LayerMask))
            {
                if (best != null && h.distance >= hit.distance) continue;
                var c = h.collider;
                var o = items.Find(x => x.Collider == c);
                if (o == null || o == ignore) continue;
                best = o;
                hit = h;
            }
            return best;
        }

        // ================================================================ 取り消し履歴

        public List<SceneObjectData> Capture()
        {
            var list = new List<SceneObjectData>(items.Count);
            foreach (var o in items) list.Add(o.Data.Clone());
            return list;
        }

        public void Restore(List<SceneObjectData> state)
        {
            var changed = false;
            for (var i = items.Count - 1; i >= 0; i--)
            {
                if (state.Exists(d => d.id == items[i].Id)) continue;
                Destroy(items[i]);
                items.RemoveAt(i);
                changed = true;
            }
            foreach (var d in state)
            {
                var o = Find(d.id);
                if (o == null)
                {
                    Create(d.Clone());
                    changed = true;
                    continue;
                }
                changed |= o.Data.name != d.name || o.Data.kind != d.kind;
                o.Data = d.Clone();
                // 戻した値どうしは食い違わないので、ボーンに付けたものは覚えている位置（ボーンから見た位置）を正とする
                o.Synced = false;
                Apply(o);
            }
            // 並びも元に戻す
            items.Sort((a, b) => state.FindIndex(d => d.id == a.Id).CompareTo(state.FindIndex(d => d.id == b.Id)));
            if (changed) ListChanged?.Invoke();
        }

        public void NotifyListChanged() => ListChanged?.Invoke();

        // ================================================================ ファイルへの保存（次の起動で元に戻す）

        [Serializable]
        sealed class SaveFile
        {
            public List<SceneObjectData> objects = new List<SceneObjectData>();
        }

        public string ToJson() => JsonUtility.ToJson(new SaveFile { objects = Capture() }, true);

        /// <summary>保存したファイルの物体に置き換える。読めなければ何もしないで false</summary>
        public bool LoadJson(string json)
        {
            SaveFile file;
            try
            {
                file = JsonUtility.FromJson<SaveFile>(json);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[PosingStudio] Workspace file: " + e.Message);
                return false;
            }
            if (file?.objects == null) return false;
            file.objects.RemoveAll(d => d == null || !Enum.IsDefined(typeof(SceneObjectKind), d.kind));
            Restore(file.objects);
            return true;
        }
    }
}
