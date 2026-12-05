using UnityEngine;

namespace PosingStudio
{
    /// <summary>
    /// ライトタブを開いている間、メインライト・補助ライトがどちらから当たっているかをビューポートに描く
    /// （光の来る側に玉を置き、モデルの中心へ線を引く）。撮影には写らない
    /// </summary>
    public sealed class StageLightGuides : MonoBehaviour
    {
        const float BallPixels = 14f;

        public bool Show;

        Camera cam;
        StudioStage stage;
        System.Func<Vector3> center;
        System.Func<float> radius;
        readonly Transform[] balls = new Transform[2];
        readonly Material[] ballMaterials = new Material[2];
        readonly LineRenderer[] lines = new LineRenderer[2];
        readonly Material[] lineMaterials = new Material[2];

        public void Initialize(Camera camera, StudioStage studioStage, System.Func<Vector3> modelCenter, System.Func<float> modelRadius)
        {
            cam = camera;
            stage = studioStage;
            center = modelCenter;
            radius = modelRadius;
            for (var i = 0; i < 2; i++)
            {
                ballMaterials[i] = OverlayUtil.CreateMaterial(Color.white, true, false);
                balls[i] = OverlayUtil.CreateMeshObject(i == 0 ? "Key Guide" : "Fill Guide", transform, OverlayUtil.Sphere, ballMaterials[i]).transform;
                lineMaterials[i] = OverlayUtil.CreateMaterial(Color.white, false, false);
                lines[i] = OverlayUtil.CreateLine(i == 0 ? "Key Guide Line" : "Fill Guide Line", transform, lineMaterials[i], false);
                lines[i].positionCount = 2;
            }
        }

        /// <summary>光の来る側の玉の位置（i = 0 メイン、1 補助）</summary>
        public Vector3 BallPosition(int i)
        {
            var dir = Direction(i);
            return center() - dir * radius();
        }

        /// <summary>光が進む向き</summary>
        Vector3 Direction(int i) =>
            i == 0 ? Quaternion.Euler(stage.KeyPitch, stage.KeyYaw, 0) * Vector3.forward : Quaternion.Euler(stage.FillPitch, stage.FillYaw, 0) * Vector3.forward;

        public bool IsShown(int i) => balls[i].gameObject.activeSelf;
        public Vector3 Center => center();
        public float Radius => radius();

        void LateUpdate()
        {
            for (var i = 0; i < 2; i++)
            {
                var on = Show && (i == 0 ? stage.KeyEnabled : stage.FillEnabled);
                balls[i].gameObject.SetActive(on);
                lines[i].gameObject.SetActive(on);
                if (!on) continue;
                var c = center();
                var p = BallPosition(i);
                var wpp = OverlayUtil.WorldPerPixel(cam, p);
                balls[i].position = p;
                balls[i].localScale = Vector3.one * wpp * BallPixels;
                var color = i == 0 ? stage.KeyColor : stage.FillColor;
                color.a = 1f;
                ballMaterials[i].SetColor("_Color", color);
                color.a = 0.7f;
                lineMaterials[i].SetColor("_Color", color);
                // 玉からモデルへ向かう線（モデルの手前で止める）
                lines[i].SetPosition(0, p);
                lines[i].SetPosition(1, Vector3.Lerp(p, c, 0.75f));
                lines[i].widthMultiplier = wpp * 2f;
            }
        }
    }
}
