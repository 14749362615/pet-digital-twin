using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace AnimalTwin
{
    internal static class WindowsPetPhotoPicker
    {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct OpenFile
        {
            public int structureSize;
            public IntPtr owner, instance, filter, customFilter;
            public int customFilterSize, filterIndex;
            public IntPtr file;
            public int fileSize;
            public IntPtr fileTitle;
            public int fileTitleSize;
            public IntPtr initialDirectory, title;
            public int flags;
            public short fileOffset, extensionOffset;
            public IntPtr defaultExtension, customData, hook, template, reserved;
            public int reservedValue, extendedFlags;
        }

        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GetOpenFileNameW(ref OpenFile data);
        [DllImport("comdlg32.dll", ExactSpelling = true)] static extern uint CommDlgExtendedError();
        [DllImport("user32.dll", ExactSpelling = true)] static extern IntPtr GetActiveWindow();

        static string[] Select(IntPtr owner)
        {
            const int capacity = 65536;
            IntPtr file = IntPtr.Zero, filter = IntPtr.Zero, title = IntPtr.Zero;
            try
            {
                file = Marshal.AllocHGlobal(capacity * 2);
                Marshal.Copy(new char[capacity], 0, file, capacity);
                filter = Marshal.StringToHGlobalUni("宠物照片（JPG、PNG、WebP）\0*.jpg;*.jpeg;*.png;*.webp\0\0");
                title = Marshal.StringToHGlobalUni("选择宠物照片");
                var data = new OpenFile {
                    structureSize = Marshal.SizeOf(typeof(OpenFile)), owner = owner, file = file, fileSize = capacity,
                    filter = filter, filterIndex = 1, title = title,
                    // Explorer layout, multiselect, existing paths/files, preserve the player's working directory.
                    flags = 0x80000 | 0x200 | 0x800 | 0x1000 | 0x8 | 0x4
                };
                if (!GetOpenFileNameW(ref data))
                {
                    if (CommDlgExtendedError() == 0) return Array.Empty<string>();
                    throw ClientErrors.ForUser(new IOException("文件选择器未能读取所选照片。请重新选择，或减少一次选择的文件数量。"));
                }
                string raw = Marshal.PtrToStringUni(file, capacity);
                int end = raw.IndexOf("\0\0", StringComparison.Ordinal);
                if (end < 0) throw new IOException("Invalid file picker response");
                var parts = raw.Substring(0, end).Split('\0');
                if (parts.Length == 1) return parts;
                var paths = new string[parts.Length - 1];
                for (int i = 0; i < paths.Length; i++) paths[i] = Path.Combine(parts[0], parts[i + 1]);
                return paths;
            }
            finally
            {
                Marshal.FreeHGlobal(file); Marshal.FreeHGlobal(filter); Marshal.FreeHGlobal(title);
            }
        }
#endif

        public static Task<string[]> Choose()
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            var completion = new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            IntPtr owner = GetActiveWindow();
            var picker = new Thread(() =>
            {
                try { completion.SetResult(Select(owner)); }
                catch (Exception e) { completion.SetException(e); }
            }) { IsBackground = true };
            picker.SetApartmentState(ApartmentState.STA);
            picker.Start();
            return completion.Task;
#else
            throw ClientErrors.ForUser(new PlatformNotSupportedException("请使用 Windows 客户端选择本地照片。"));
#endif
        }
    }
}
