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

        public bool IsLight => kind <= SceneObjectKind.SpotLight;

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

        public int Id => Data.id;
        public string Name => Data.name;
        public bool IsLight => Data.IsLight;
        public Transform Transform => Go.transform;
    }

    /// <summary>追加したライト・ステージの物体の一覧</summary>
    public sealed class SceneObjects
    {
        /// <summary>物体はこのレイヤーに置き、クリックで選べるようにする</summary>
        public const int Layer = 30;
        public const int LayerMask = 1 << Layer;

        public static readonly string[] KindNames = { "ディレクショナルライト", "ポイントライト", "スポットライト", "床", "壁", "箱", "円柱", "球" };
        public static readonly string[] ShadowNames = { "なし", "くっきり", "やわらか" };

        readonly Transform parent;
        readonly List<SceneObject> items = new List<SceneObject>();
        readonly Dictionary<PrimitiveType, Mesh> meshes = new Dictionary<PrimitiveType, Mesh>();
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
            }
            return Create(d);
        }

        public SceneObject Duplicate(SceneObject source)
        {
            var d = source.Data.Clone();
            d.id = 0;
            d.name = NewName(d.kind);
            return Create(d);
        }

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

        string NewName(SceneObjectKind kind)
        {
            var baseName = KindNames[(int)kind];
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
            if (o.Material != null) UnityEngine.Object.Destroy(o.Material);
            if (o.Go != null) UnityEngine.Object.Destroy(o.Go);
        }

        /// <summary>Data の内容を GameObject に反映する。種類が変わったときは部品を付け替える</summary>
        public void Apply(SceneObject o)
        {
            var d = o.Data;
            var t = o.Go.transform;
            t.SetPositionAndRotation(d.position, d.rotation);
            t.localScale = d.IsLight ? Vector3.one : d.scale;
            o.Go.name = d.name;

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
                if (o.Light != null)
                {
                    UnityEngine.Object.Destroy(o.Light);
                    o.Light = null;
                }
                if (o.Filter == null)
                {
                    o.Filter = o.Go.AddComponent<MeshFilter>();
                    o.Renderer = o.Go.AddComponent<MeshRenderer>();
                    o.Collider = o.Go.AddComponent<MeshCollider>();
                    if (litShader == null) litShader = Shader.Find("Universal Render Pipeline/Lit");
                    o.Material = new Material(litShader);
                    o.Renderer.sharedMaterial = o.Material;
                }
                var mesh = MeshFor(d.kind);
                o.Filter.sharedMesh = mesh;
                o.Collider.sharedMesh = mesh;
                o.Material.SetColor("_BaseColor", d.color);
                o.Material.SetFloat("_Smoothness", d.smoothness);
                o.Material.SetFloat("_Metallic", d.metallic);
                o.Renderer.shadowCastingMode = d.castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
                o.Renderer.receiveShadows = d.receiveShadows;
                o.Renderer.enabled = d.visible;
                o.Collider.enabled = d.visible;
            }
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
