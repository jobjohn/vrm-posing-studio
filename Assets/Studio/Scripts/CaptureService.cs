using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace PosingStudio
{
    /// <summary>指定した解像度で画面を撮り、PNG にする。ギズモは写さない</summary>
    public sealed class CaptureService
    {
        readonly Camera cam;
        readonly StudioStage stage;

        public int Width = 1920;
        public int Height = 1080;
        public bool Transparent;
        public int Supersample = 2;
        public bool UseViewportSize;
        /// <summary>保存するファイル名の頭（シーンを開いていればシーン名）</summary>
        public string FilePrefix = "pose";
        public string OutputDirectory;

        public CaptureService(Camera camera, StudioStage stage)
        {
            cam = camera;
            this.stage = stage;
            // 旧名（VRoid Posing Studio）のときのフォルダがあれば、そのまま使い続ける
            var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            var legacy = Path.Combine(pictures, "VRoidPosingStudio");
            OutputDirectory = Directory.Exists(legacy) ? legacy : Path.Combine(pictures, "VRMPosingStudio");
        }

        public float TargetAspect => UseViewportSize ? cam.pixelWidth / (float)Mathf.Max(1, cam.pixelHeight) : Width / (float)Mathf.Max(1, Height);

        /// <summary>
        /// 撮影時の縦の画角。撮る画像が画面より横長なら、画面と同じ横幅が写るように縦の画角を狭める
        /// （撮影範囲のガイド枠と実際の写りを一致させるため）
        /// </summary>
        public float CaptureFieldOfView(float aspect)
        {
            var viewAspect = cam.pixelWidth / (float)Mathf.Max(1, cam.pixelHeight);
            if (aspect <= viewAspect) return cam.fieldOfView;
            var halfH = Mathf.Atan(Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * viewAspect);
            return 2f * Mathf.Atan(Mathf.Tan(halfH) / aspect) * Mathf.Rad2Deg;
        }

        public Texture2D Render(int width, int height, bool transparent, int supersample)
        {
            width = Mathf.Clamp(width, 16, 8192);
            height = Mathf.Clamp(height, 16, 8192);
            supersample = Mathf.Clamp(supersample, 1, 4);
            while (supersample > 1 && (width * supersample > 16384 || height * supersample > 16384)) supersample--;

            var prevTarget = cam.targetTexture;
            var prevRect = cam.rect;
            var prevMask = cam.cullingMask;
            var prevFov = cam.fieldOfView;
            var prevClear = cam.clearFlags;
            var prevColor = cam.backgroundColor;
            var prevHdr = cam.allowHDR;

            var aspect = width / (float)height;
            var fov = CaptureFieldOfView(aspect);
            var big = RenderTexture.GetTemporary(new RenderTextureDescriptor(width * supersample, height * supersample, RenderTextureFormat.ARGB32, 24)
            {
                sRGB = true,
                msaaSamples = 1,
            });
            RenderTexture small = null;
            try
            {
                cam.cullingMask = prevMask & ~OverlayUtil.LayerMask;
                cam.rect = new Rect(0, 0, 1, 1);
                cam.fieldOfView = fov;
                cam.aspect = aspect;
                if (transparent)
                {
                    stage.SetBackgroundVisible(false);
                    cam.clearFlags = CameraClearFlags.SolidColor;
                    cam.backgroundColor = new Color(0, 0, 0, 0);
                    cam.allowHDR = false;
                }
                stage.FitBackground(aspect, fov);

                cam.targetTexture = big;
                var request = new RenderPipeline.StandardRequest { destination = big };
                if (RenderPipeline.SupportsRenderRequest(cam, request)) RenderPipeline.SubmitRenderRequest(cam, request);
                else cam.Render();

                var source = big;
                if (supersample > 1)
                {
                    small = RenderTexture.GetTemporary(new RenderTextureDescriptor(width, height, RenderTextureFormat.ARGB32, 0) { sRGB = true });
                    Downsample(big, small, supersample);
                    source = small;
                }

                var prevActive = RenderTexture.active;
                RenderTexture.active = source;
                var tex = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();
                RenderTexture.active = prevActive;
                return tex;
            }
            finally
            {
                cam.targetTexture = prevTarget;
                cam.rect = prevRect;
                cam.cullingMask = prevMask;
                cam.fieldOfView = prevFov;
                cam.clearFlags = prevClear;
                cam.backgroundColor = prevColor;
                cam.allowHDR = prevHdr;
                cam.ResetAspect();
                stage.SetBackgroundVisible(true);
                stage.FitBackground(cam.aspect, cam.fieldOfView);
                RenderTexture.ReleaseTemporary(big);
                if (small != null) RenderTexture.ReleaseTemporary(small);
            }
        }

        /// <summary>2 倍ずつバイリニアで縮小する（一度に縮めるとジャギーが残るため）</summary>
        static void Downsample(RenderTexture src, RenderTexture dst, int factor)
        {
            var current = src;
            var w = src.width;
            var h = src.height;
            while (w / 2 >= dst.width && h / 2 >= dst.height && (w / 2 > dst.width || h / 2 > dst.height))
            {
                w /= 2;
                h /= 2;
                var next = RenderTexture.GetTemporary(new RenderTextureDescriptor(w, h, RenderTextureFormat.ARGB32, 0) { sRGB = true });
                next.filterMode = FilterMode.Bilinear;
                Graphics.Blit(current, next);
                if (current != src) RenderTexture.ReleaseTemporary(current);
                current = next;
            }
            current.filterMode = FilterMode.Bilinear;
            Graphics.Blit(current, dst);
            if (current != src) RenderTexture.ReleaseTemporary(current);
        }

        public string Capture()
        {
            var tex = RenderWithSettings();
            try
            {
                Directory.CreateDirectory(OutputDirectory);
                var path = Path.Combine(OutputDirectory, $"{FilePrefix}_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");
                File.WriteAllBytes(path, tex.EncodeToPNG());
                return path;
            }
            finally
            {
                UnityEngine.Object.Destroy(tex);
            }
        }

        /// <summary>撮影と同じ設定（サイズ・透明・高画質）で描いた画像。使い終わったら Destroy する</summary>
        public Texture2D RenderWithSettings()
        {
            var w = UseViewportSize ? cam.pixelWidth : Width;
            var h = UseViewportSize ? cam.pixelHeight : Height;
            return Render(w, h, Transparent, Supersample);
        }

        /// <summary>ポーズ一覧用の正方形サムネイル</summary>
        public byte[] Thumbnail(int size)
        {
            var tex = Render(size, size, false, 2);
            try
            {
                return tex.EncodeToPNG();
            }
            finally
            {
                UnityEngine.Object.Destroy(tex);
            }
        }
    }
}
