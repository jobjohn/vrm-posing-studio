using UnityEngine;
using UnityEngine.Rendering;

namespace PosingStudio
{
    public enum BackgroundMode
    {
        Solid = 0,
        Gradient = 1,
        Image = 2,
    }

    public enum FloorMode
    {
        None = 0,
        ShadowOnly = 1,
        Grid = 2,
        Solid = 3,
    }

    /// <summary>ライト・環境光・背景・床</summary>
    public sealed class StudioStage : MonoBehaviour
    {
        // ---- メインライト
        public float KeyYaw = 150f;
        public float KeyPitch = 40f;
        public float KeyIntensity = 1.0f;
        public Color KeyColor = new Color(1f, 0.97f, 0.92f);
        public bool Shadows = true;
        public float ShadowStrength = 0.75f;

        // ---- 表示・非表示（ワークスペースの目のボタン）
        public bool KeyEnabled = true;
        public bool FillEnabled = true;
        public bool BackgroundVisible = true;
        public bool FloorVisible = true;

        // ---- 補助ライト（逆光・リム）
        public float FillYaw = -30f;
        public float FillPitch = 20f;
        public float FillIntensity = 0.35f;
        public Color FillColor = new Color(0.75f, 0.85f, 1f);

        // ---- 環境光
        public float AmbientIntensity = 0.5f;
        public Color AmbientColor = new Color(0.82f, 0.85f, 0.95f);

        // ---- 背景
        public BackgroundMode Background = BackgroundMode.Gradient;
        public Color BackgroundTop = new Color(0.36f, 0.38f, 0.45f);
        public Color BackgroundBottom = new Color(0.13f, 0.13f, 0.16f);
        public Texture2D BackgroundImage;
        public string BackgroundImagePath;

        // ---- 床
        public FloorMode Floor = FloorMode.ShadowOnly;
        public Color FloorColor = new Color(0.45f, 0.45f, 0.5f);
        public float FloorShadowStrength = 0.55f;

        Light key;
        Light fill;
        Transform backgroundQuad;
        Material backgroundMaterial;
        Transform floorQuad;
        Material floorMaterial;
        Camera cam;

        public Light KeyLight => key;

        public void Initialize(Camera camera)
        {
            cam = camera;

            key = CreateLight("Key Light");
            key.shadows = LightShadows.Soft;
            key.shadowBias = 0.02f;
            key.shadowNormalBias = 0.2f;
            fill = CreateLight("Fill Light");
            fill.shadows = LightShadows.None;
            RenderSettings.sun = key;

            backgroundMaterial = new Material(Resources.Load<Shader>("Shaders/StudioBackground"));
            backgroundQuad = CreateQuad("Background", backgroundMaterial).transform;
            backgroundQuad.SetParent(cam.transform, false);

            floorMaterial = new Material(Resources.Load<Shader>("Shaders/StudioFloor"));
            var floor = CreateQuad("Floor", floorMaterial);
            floor.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            floor.GetComponent<MeshRenderer>().receiveShadows = true;
            floorQuad = floor.transform;
            floorQuad.SetParent(transform, false);
            floorQuad.localRotation = Quaternion.Euler(90, 0, 0);
            floorQuad.localScale = new Vector3(40, 40, 1);

            Apply();
        }

        Light CreateLight(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            return light;
        }

        static GameObject CreateQuad(string name, Material material)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = name;
            Destroy(go.GetComponent<Collider>());
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            return go;
        }

        public void SetBackgroundImage(Texture2D texture, string path)
        {
            if (BackgroundImage != null && BackgroundImage != texture) Destroy(BackgroundImage);
            BackgroundImage = texture;
            BackgroundImagePath = path;
            Background = BackgroundMode.Image;
            Apply();
        }

        public void Apply()
        {
            key.transform.rotation = Quaternion.Euler(KeyPitch, KeyYaw, 0);
            key.intensity = KeyIntensity;
            key.color = KeyColor;
            key.shadows = Shadows ? LightShadows.Soft : LightShadows.None;
            key.shadowStrength = ShadowStrength;
            key.enabled = KeyEnabled;

            fill.transform.rotation = Quaternion.Euler(FillPitch, FillYaw, 0);
            fill.intensity = FillIntensity;
            fill.color = FillColor;
            fill.enabled = FillEnabled && FillIntensity > 0.001f;

            var ambient = AmbientColor * AmbientIntensity;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = ambient;
            var sh = new SphericalHarmonicsL2();
            sh.AddAmbientLight(ambient);
            RenderSettings.ambientProbe = sh;

            backgroundMaterial.SetColor("_TopColor", Background == BackgroundMode.Solid ? BackgroundBottom : BackgroundTop);
            backgroundMaterial.SetColor("_BottomColor", BackgroundBottom);
            var useImage = Background == BackgroundMode.Image && BackgroundImage != null;
            backgroundMaterial.SetFloat("_UseTex", useImage ? 1 : 0);
            backgroundMaterial.SetTexture("_MainTex", useImage ? BackgroundImage : Texture2D.whiteTexture);
            backgroundMaterial.SetFloat("_TexAspect", useImage ? BackgroundImage.width / (float)BackgroundImage.height : 1);

            floorQuad.gameObject.SetActive(FloorVisible && Floor != FloorMode.None);
            backgroundQuad.gameObject.SetActive(BackgroundVisible);
            var floorColor = FloorColor;
            floorColor.a = Floor == FloorMode.Solid ? 1f : 0f;
            floorMaterial.SetColor("_BaseColor", floorColor);
            floorMaterial.SetFloat("_GridAlpha", Floor == FloorMode.Grid ? 1f : 0f);
            floorMaterial.SetFloat("_ShadowStrength", Shadows ? FloorShadowStrength : 0f);
        }

        /// <summary>床の高さ（ワールド）</summary>
        public float FloorHeight => floorQuad != null ? floorQuad.position.y : 0f;

        public void SetFloorHeight(float y)
        {
            var p = floorQuad.localPosition;
            p.y = y;
            floorQuad.localPosition = p;
        }

        /// <summary>背景板をカメラの視界いっぱいに広げる。撮影で縦横比が変わるときにも呼ぶ</summary>
        public void FitBackground(float aspect, float fieldOfView)
        {
            var distance = cam.farClipPlane * 0.9f;
            var height = 2f * distance * Mathf.Tan(fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.02f;
            backgroundQuad.localPosition = new Vector3(0, 0, distance);
            backgroundQuad.localRotation = Quaternion.identity;
            backgroundQuad.localScale = new Vector3(height * aspect, height, 1);
            backgroundMaterial.SetFloat("_QuadAspect", aspect);
        }

        public void SetBackgroundVisible(bool visible)
        {
            backgroundQuad.gameObject.SetActive(visible && BackgroundVisible);
        }

        public void SetFloorVisible(bool visible)
        {
            floorQuad.gameObject.SetActive(visible && FloorVisible && Floor != FloorMode.None);
        }

        void LateUpdate()
        {
            if (cam != null && cam.targetTexture == null) FitBackground(cam.aspect, cam.fieldOfView);
        }
    }
}
