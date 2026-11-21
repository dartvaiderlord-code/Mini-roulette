using System;
using System.Runtime.InteropServices;
using System.Text;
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
            public string initialDir,title="Выберите трек для колонки";
            public int flags=0x80000|0x1000|0x800|8;
            public short fileOffset,fileExtension;
            public string defaultExt;
            public IntPtr customData,hook,template,reserved;
            public int reservedFlags, flagsEx;
        }
        [DllImport("comdlg32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool GetOpenFileNameW([In,Out] Dialog dialog);
        [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();
        public static string Pick()
        {
            if(Environment.OSVersion.Platform!=PlatformID.Win32NT)return null;
            var d=new Dialog{owner=GetActiveWindow(),filter="Музыка (MP3, OGG, WAV)\0*.mp3;*.ogg;*.wav\0\0"};
            d.size=Marshal.SizeOf(typeof(Dialog));d.file=Marshal.AllocHGlobal(d.maxFile*2);
            try{Marshal.WriteInt16(d.file,0);return GetOpenFileNameW(d)?Marshal.PtrToStringUni(d.file):null;}
            finally{Marshal.FreeHGlobal(d.file);}
        }
    }
}
