using System;
using System.Runtime.InteropServices;

namespace PosingStudio
{
    public enum CursorKind
    {
        Default,
        Hand,
        SizeWE,
        SizeAll,
        IBeam,
    }

    /// <summary>
    /// マウスカーソルの形を Windows の標準カーソルに切り替える（Windows のプレイヤーのみ）。
    /// Unity は WM_SETCURSOR で矢印に戻すので、ウィンドウプロシージャを差し替えて先に答える。
    /// </summary>
    public static class CursorControl
    {
        public static CursorKind Current { get; private set; }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        const int GWLP_WNDPROC = -4;
        const uint WM_SETCURSOR = 0x0020;
        const int HTCLIENT = 1;

        delegate IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value);

        [DllImport("user32.dll", EntryPoint = "CallWindowProcW")]
        static extern IntPtr CallWindowProc(IntPtr prev, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        static extern IntPtr LoadCursor(IntPtr instance, IntPtr id);

        [DllImport("user32.dll")]
        static extern IntPtr SetCursor(IntPtr cursor);

        static WndProc proc;
        static IntPtr window;
        static IntPtr previous;
        static IntPtr handle;

        public static void Install()
        {
            if (previous != IntPtr.Zero) return;
            window = FileDrop.FindUnityWindow();
            if (window == IntPtr.Zero) return;
            proc = Hook;
            previous = SetWindowLongPtr(window, GWLP_WNDPROC, Marshal.GetFunctionPointerForDelegate(proc));
        }

        public static void Uninstall()
        {
            if (previous == IntPtr.Zero) return;
            SetWindowLongPtr(window, GWLP_WNDPROC, previous);
            previous = IntPtr.Zero;
        }

        static IntPtr Hook(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            if (msg == WM_SETCURSOR && (lParam.ToInt64() & 0xFFFF) == HTCLIENT && handle != IntPtr.Zero)
            {
                SetCursor(handle);
                return (IntPtr)1;
            }
            return CallWindowProc(previous, hWnd, msg, wParam, lParam);
        }

        public static void Set(CursorKind kind)
        {
            if (kind == Current) return;
            Current = kind;
            if (previous == IntPtr.Zero) return;
            int id;
            switch (kind)
            {
                case CursorKind.Hand: id = 32649; break;
                case CursorKind.SizeWE: id = 32644; break;
                case CursorKind.SizeAll: id = 32646; break;
                case CursorKind.IBeam: id = 32513; break;
                default: id = 32512; break;
            }
            var h = LoadCursor(IntPtr.Zero, (IntPtr)id);
            handle = kind == CursorKind.Default ? IntPtr.Zero : h;
            SetCursor(h);
        }
#else
        public static void Install() { }
        public static void Uninstall() { }
        public static void Set(CursorKind kind) => Current = kind;
#endif
    }
}
