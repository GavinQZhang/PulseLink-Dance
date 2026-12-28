using System;
using System.Runtime.InteropServices;

namespace PulseLink.UnityRuntime
{
    internal static class WindowsFileDialog
    {
        public static string OpenAudio()
        {
#if UNITY_EDITOR
            return global::UnityEditor.EditorUtility.OpenFilePanel("导入本地音乐", "", "mp3,wav,flac,ogg,m4a,aac,wma,opus,aiff");
#elif UNITY_STANDALONE_WIN
            var value = new OpenFileName();
            value.structSize = Marshal.SizeOf(typeof(OpenFileName));
            value.filter = "音频文件\0*.mp3;*.wav;*.flac;*.ogg;*.m4a;*.aac;*.wma;*.opus;*.aiff\0所有文件\0*.*\0\0";
            value.file = new string('\0', 32768); value.maxFile = value.file.Length;
            value.title = "导入本地音乐（4 秒至 15 分钟）";
            value.flags = 0x00080000 | 0x00001000 | 0x00000800 | 0x02000000; // Explorer / file+path exist / do not add to Recent.
            return GetOpenFileName(value) ? value.file.TrimEnd('\0') : null;
#else
            throw new PlatformNotSupportedException("当前音乐导入对话框面向 Windows；其他平台入口已保留。");
#endif
        }
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        sealed class OpenFileName
        {
            public int structSize;
            public IntPtr owner, instance;
            [MarshalAs(UnmanagedType.LPWStr)] public string filter;
            public IntPtr customFilter;
            public int maxCustomFilter, filterIndex;
            [MarshalAs(UnmanagedType.LPWStr)] public string file;
            public int maxFile;
            public IntPtr fileTitle;
            public int maxFileTitle;
            public IntPtr initialDirectory;
            [MarshalAs(UnmanagedType.LPWStr)] public string title;
            public int flags;
            public short fileOffset, fileExtension;
            public IntPtr defaultExtension, customData, hook, templateName, reserved;
            public int reserved2, flagsEx;
        }
        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GetOpenFileName([In, Out] OpenFileName value);
#endif
    }
}
