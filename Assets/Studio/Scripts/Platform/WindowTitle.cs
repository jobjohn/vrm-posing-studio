using System;
using System.Runtime.InteropServices;

namespace PosingStudio
{
    /// <summary>ウィンドウのタイトルを変える（開いているシーンの名前と、保存していない変更の印を出す）</summary>
    public static class WindowTitle
    {
        public static void Set(string title)
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            var h = FileDrop.FindUnityWindow();
            if (h != IntPtr.Zero) SetWindowTextW(h, title);
#endif
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool SetWindowTextW(IntPtr hWnd, string lpString);
#endif
    }
}
