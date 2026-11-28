using System;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.IO;
namespace Carousel
{
    internal static class TrackPicker
    {
        [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
        sealed class Dialog
        {
            public int size;
            public IntPtr owner, instance;
            [MarshalAs(UnmanagedType.LPWStr)] public string filter;
            public IntPtr customFilter;
            public int maxCustomFilter, filterIndex=1;
            public IntPtr file;
            public int maxFile=32768;
            public IntPtr fileTitle;
            public int maxFileTitle;
            public string initialDir,title="Выберите музыку для колонки";
            public int flags=0x80000 | 0x1000 | 0x800 | 0x200 | 8;
            public short fileOffset,fileExtension;
            public string defaultExt;
            public IntPtr customData,hook,template,reserved;
            public int reservedFlags, flagsEx;
        }
        [DllImport("comdlg32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool GetOpenFileNameW([In,Out] Dialog dialog);
        [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();
        public static string[] Pick()
        {
            if(Environment.OSVersion.Platform!=PlatformID.Win32NT)return null;
            var d=new Dialog{owner=GetActiveWindow(),filter="Музыка (MP3, OGG, WAV)\0*.mp3;*.ogg;*.wav\0\0"};
            d.size=Marshal.SizeOf(typeof(Dialog));d.file=Marshal.AllocHGlobal(d.maxFile*2);
            try
            {
                Marshal.WriteInt32(d.file, 0);
                if (!GetOpenFileNameW(d)) return null;
                // For a multiple selection the dialog returns the directory followed by each filename.
                string first = Marshal.PtrToStringUni(d.file);
                var paths = new List<string>();
                int offset = first.Length + 1;
                while (d.fileOffset == first.Length + 1 && offset < d.maxFile && Marshal.ReadInt16(d.file, offset * 2) != 0)
                {
                    var file = Marshal.PtrToStringUni(IntPtr.Add(d.file, offset * 2));
                    paths.Add(Path.Combine(first, file));
                    offset += file.Length + 1;
                }
                return paths.Count == 0 ? new[] { first } : paths.ToArray();
            }
            finally{Marshal.FreeHGlobal(d.file);}
        }
    }
}
