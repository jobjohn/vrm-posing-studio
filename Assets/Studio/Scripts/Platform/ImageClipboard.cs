using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace PosingStudio
{
    /// <summary>
    /// 画像を Windows のクリップボードに入れる。ふつうのアプリ向けの DIB（背景は白で埋める）と、
    /// 透明を保てるアプリ向けの "PNG" 形式の両方を入れる
    /// </summary>
    public static class ImageClipboard
    {
        /// <summary>クリップボードに入れられたら true</summary>
        public static bool Copy(Texture2D image)
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            var dib = ToDib(image);
            var png = image.EncodeToPNG();
            if (!OpenClipboard(IntPtr.Zero)) return false;
            try
            {
                EmptyClipboard();
                var ok = SetData(CF_DIB, dib);
                var pngFormat = RegisterClipboardFormat("PNG");
                if (pngFormat != 0) SetData(pngFormat, png);
                return ok;
            }
            finally
            {
                CloseClipboard();
            }
#else
            return false;
#endif
        }

        /// <summary>32 ビットの DIB（BITMAPINFOHEADER と、下の行から並ぶ BGRA）。透明な所は白と合成する</summary>
        public static byte[] ToDib(Texture2D image)
        {
            var w = image.width;
            var h = image.height;
            var px = image.GetPixels32();
            var bytes = new byte[40 + w * h * 4];
            void Int(int offset, int v) => BitConverter.GetBytes(v).CopyTo(bytes, offset);
            void Short(int offset, short v) => BitConverter.GetBytes(v).CopyTo(bytes, offset);
            Int(0, 40);          // biSize
            Int(4, w);           // biWidth
            Int(8, h);           // biHeight（正: 下の行から）
            Short(12, 1);        // biPlanes
            Short(14, 32);       // biBitCount
            Int(16, 0);          // biCompression = BI_RGB
            Int(20, w * h * 4);  // biSizeImage
            // Unity の GetPixels32 も下の行から並ぶので、そのまま詰める
            for (var i = 0; i < px.Length; i++)
            {
                var c = px[i];
                var a = c.a / 255f;
                var o = 40 + i * 4;
                bytes[o] = (byte)Mathf.RoundToInt(c.b * a + 255 * (1 - a));
                bytes[o + 1] = (byte)Mathf.RoundToInt(c.g * a + 255 * (1 - a));
                bytes[o + 2] = (byte)Mathf.RoundToInt(c.r * a + 255 * (1 - a));
                bytes[o + 3] = 255;
            }
            return bytes;
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        const uint CF_DIB = 8;
        const uint GMEM_MOVEABLE = 0x0002;

        static bool SetData(uint format, byte[] data)
        {
            var h = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)data.Length);
            if (h == IntPtr.Zero) return false;
            var p = GlobalLock(h);
            if (p == IntPtr.Zero)
            {
                GlobalFree(h);
                return false;
            }
            Marshal.Copy(data, 0, p, data.Length);
            GlobalUnlock(h);
            // 成功したらメモリはクリップボードのものになるので、解放しない
            if (SetClipboardData(format, h) != IntPtr.Zero) return true;
            GlobalFree(h);
            return false;
        }

        [DllImport("user32.dll", SetLastError = true)] static extern bool OpenClipboard(IntPtr hWndNewOwner);
        [DllImport("user32.dll", SetLastError = true)] static extern bool CloseClipboard();
        [DllImport("user32.dll", SetLastError = true)] static extern bool EmptyClipboard();
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);
        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern uint RegisterClipboardFormat(string lpszFormat);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr GlobalLock(IntPtr hMem);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GlobalUnlock(IntPtr hMem);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr GlobalFree(IntPtr hMem);
#endif
    }
}
