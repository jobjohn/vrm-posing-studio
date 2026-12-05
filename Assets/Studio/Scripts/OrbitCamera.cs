using UnityEngine;

namespace PosingStudio
{
    /// <summary>注視点を中心に回る撮影カメラ</summary>
    public sealed class OrbitCamera : MonoBehaviour
    {
        public Vector3 Pivot = new Vector3(0, 1f, 0);
        public float Yaw = 180f;
        public float Pitch = 5f;
        public float Distance = 3f;
        public float Roll;

        public Camera Camera { get; private set; }

        public float FieldOfView
        {
            get => Camera.fieldOfView;
            set => Camera.fieldOfView = Mathf.Clamp(value, 5f, 100f);
        }

        void Awake()
        {
            Camera = GetComponent<Camera>();
        }

        public void Orbit(float dx, float dy)
        {
            Yaw += dx;
            Pitch = Mathf.Clamp(Pitch - dy, -89f, 89f);
            Apply();
        }

        public void Pan(Vector2 pixels)
        {
            // 画面上の移動量と注視点の移動量が一致するように、距離と画角から換算する
            var worldPerPixel = 2f * Distance * Mathf.Tan(Camera.fieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(1f, Camera.pixelHeight);
            Pivot -= (transform.right * pixels.x + transform.up * pixels.y) * worldPerPixel;
            Apply();
        }

        public void Zoom(float steps)
        {
            Distance = Mathf.Clamp(Distance * Mathf.Pow(0.88f, steps), 0.1f, 50f);
            Apply();
        }

        /// <summary>注視点を前後に動かさずにカメラを寄せる（ドリー）</summary>
        public void Dolly(float amount)
        {
            var forward = transform.forward;
            Pivot += forward * amount;
            Apply();
        }

        public void Set(Vector3 pivot, float yaw, float pitch, float distance)
        {
            Pivot = pivot;
            Yaw = yaw;
            Pitch = pitch;
            Distance = distance;
            Apply();
        }

        /// <summary>対象の大きさが画面に収まる距離を求める</summary>
        public float FitDistance(float height)
        {
            return height * 0.5f / Mathf.Tan(Camera.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.15f;
        }

        public void Apply()
        {
            var rotation = Quaternion.Euler(Pitch, Yaw, Roll);
            transform.SetPositionAndRotation(Pivot - rotation * Vector3.forward * Distance, rotation);
        }
    }
}
