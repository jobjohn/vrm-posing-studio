using System;
using System.Runtime.InteropServices;

namespace PosingStudio
{
    /// <summary>Windows の標準ファイルダイアログ（comdlg32）</summary>
    public static class FileDialog
    {
        public const string VrmFilter = "VRM ファイル (*.vrm)\0*.vrm\0すべてのファイル (*.*)\0*.*\0\0";
        public const string PoseFilter = "ポーズ (*.json)\0*.json\0すべてのファイル (*.*)\0*.*\0\0";
        public const string ImageFilter = "画像 (*.png;*.jpg;*.jpeg)\0*.png;*.jpg;*.jpeg\0すべてのファイル (*.*)\0*.*\0\0";
        public const string ModelFilter = "FBX モデル (*.fbx)\0*.fbx\0すべてのファイル (*.*)\0*.*\0\0";
        public const string SceneFilter = "シーン (*.vpscene)\0*.vpscene\0すべてのファイル (*.*)\0*.*\0\0";
        public const string WorkspaceFilter = "ワークスペース (*.vpworkspace)\0*.vpworkspace\0すべてのファイル (*.*)\0*.*\0\0";

        public static string OpenFile(string title, string filter, string initialDirectory = null)
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            return Show(title, filter, initialDirectory, null, null, false);
#else
            return null;
#endif
        }

        public static string SaveFile(string title, string filter, string defaultName, string defaultExtension, string initialDirectory = null)
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            return Show(title, filter, initialDirectory, defaultName, defaultExtension, true);
#else
            return null;
#endif
        }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        const int MaxPath = 4096;
        const int OFN_OVERWRITEPROMPT = 0x00000002;
        const int OFN_NOCHANGEDIR = 0x00000008;
        const int OFN_PATHMUSTEXIST = 0x00000800;
        const int OFN_FILEMUSTEXIST = 0x00001000;
        const int OFN_EXPLORER = 0x00080000;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        class OpenFileName
        {
            public int structSize;
            public IntPtr owner;
            public IntPtr instance;
            public string filter;
            public string customFilter;
            public int maxCustomFilter;
            public int filterIndex;
            public IntPtr file;
            public int maxFile;
            public string fileTitle;
            public int maxFileTitle;
            public string initialDir;
            public string title;
            public int flags;
            public short fileOffset;
            public short fileExtension;
            public string defExt;
            public IntPtr custData;
            public IntPtr hook;
            public string templateName;
            public IntPtr reservedPtr;
            public int reservedInt;
            public int flagsEx;
        }

        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool GetOpenFileNameW([In, Out] OpenFileName ofn);

        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool GetSaveFileNameW([In, Out] OpenFileName ofn);

        [DllImport("user32.dll")]
        static extern IntPtr GetActiveWindow();

        static string Show(string title, string filter, string initialDirectory, string defaultName, string defaultExtension, bool save)
        {
            var buffer = Marshal.AllocHGlobal(MaxPath * 2);
            try
            {
                var initial = new char[MaxPath];
                if (!string.IsNullOrEmpty(defaultName))
                {
                    defaultName.CopyTo(0, initial, 0, Math.Min(defaultName.Length, MaxPath - 1));
                }
                Marshal.Copy(initial, 0, buffer, MaxPath);

                var ofn = new OpenFileName
                {
                    structSize = Marshal.SizeOf(typeof(OpenFileName)),
                    owner = GetActiveWindow(),
                    filter = filter,
                    filterIndex = 1,
                    file = buffer,
                    maxFile = MaxPath,
                    initialDir = initialDirectory,
                    title = title,
                    defExt = defaultExtension,
                    flags = OFN_EXPLORER | OFN_NOCHANGEDIR | OFN_PATHMUSTEXIST | (save ? OFN_OVERWRITEPROMPT : OFN_FILEMUSTEXIST),
                };
                var ok = save ? GetSaveFileNameW(ofn) : GetOpenFileNameW(ofn);
                return ok ? Marshal.PtrToStringUni(buffer) : null;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
#endif
    }
}
