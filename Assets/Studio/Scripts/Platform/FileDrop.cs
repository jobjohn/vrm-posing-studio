using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace PosingStudio
{
    /// <summary>
    /// エクスプローラーからウィンドウへのファイルのドラッグ＆ドロップを受け取る（Windows のプレイヤーのみ）。
    /// メインウィンドウで WM_DROPFILES を有効にし、メッセージフックで拾う。
    /// </summary>
    public static class FileDrop
    {
        static readonly ConcurrentQueue<string[]> Dropped = new ConcurrentQueue<string[]>();

        public static bool TryDequeue(out string[] files) => Dropped.TryDequeue(out files);

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        const int WH_GETMESSAGE = 3;
        const uint WM_DROPFILES = 0x0233;

        delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
        delegate bool EnumThreadDelegate(IntPtr hWnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        struct Msg
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public int x;
            public int y;
        }

        [DllImport("user32.dll", SetLastError = true)]
        static extern IntPtr SetWindowsHookEx(int idHook, HookProc fn, IntPtr hMod, uint threadId);

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        static extern IntPtr CallNextHookEx(IntPtr hhk, int code, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        static extern bool EnumThreadWindows(uint threadId, EnumThreadDelegate fn, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int GetClassName(IntPtr hWnd, StringBuilder name, int max);

        [DllImport("kernel32.dll")]
        static extern uint GetCurrentThreadId();

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr GetModuleHandle(string name);

        [DllImport("shell32.dll")]
        static extern void DragAcceptFiles(IntPtr hwnd, bool accept);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern uint DragQueryFile(IntPtr hDrop, uint index, StringBuilder file, uint size);

        [DllImport("shell32.dll")]
        static extern void DragFinish(IntPtr hDrop);

        static HookProc hookProc;
        static IntPtr hook;
        static IntPtr window;

        public static void Install()
        {
            if (hook != IntPtr.Zero) return;
            var threadId = GetCurrentThreadId();
            window = FindUnityWindow();
            if (window == IntPtr.Zero)
            {
                Debug.LogWarning("[FileDrop] Unity window not found");
                return;
            }
            hookProc = Callback;
            hook = SetWindowsHookEx(WH_GETMESSAGE, hookProc, GetModuleHandle(null), threadId);
            DragAcceptFiles(window, true);
        }

        /// <summary>このスレッドの Unity のメインウィンドウ</summary>
        internal static IntPtr FindUnityWindow()
        {
            var found = IntPtr.Zero;
            EnumThreadWindows(GetCurrentThreadId(), (hWnd, _) =>
            {
                var sb = new StringBuilder(64);
                GetClassName(hWnd, sb, sb.Capacity);
                if (sb.ToString() != "UnityWndClass") return true;
                found = hWnd;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        public static void Uninstall()
        {
            if (hook == IntPtr.Zero) return;
            DragAcceptFiles(window, false);
            UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero;
        }

        static IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code == 0)
            {
                var msg = Marshal.PtrToStructure<Msg>(lParam);
                if (msg.message == WM_DROPFILES)
                {
                    var hDrop = msg.wParam;
                    var count = DragQueryFile(hDrop, 0xFFFFFFFF, null, 0);
                    var files = new List<string>();
                    for (uint i = 0; i < count; i++)
                    {
                        var len = DragQueryFile(hDrop, i, null, 0);
                        var sb = new StringBuilder((int)len + 1);
                        DragQueryFile(hDrop, i, sb, len + 1);
                        files.Add(sb.ToString());
                    }
                    DragFinish(hDrop);
                    Dropped.Enqueue(files.ToArray());
                }
            }
            return CallNextHookEx(hook, code, wParam, lParam);
        }
#else
        public static void Install() { }
        public static void Uninstall() { }
        internal static IntPtr FindUnityWindow() => IntPtr.Zero;
#endif
    }
}
