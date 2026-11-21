using System;
using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace Carousel
{
    [Serializable] public class RadioTrack { public string file,title; public long duration; public float bpm,beatOffset; }
    [Serializable] public class YouTubeSource { public string playlist,video; }
    [Serializable] public class Station { public string mode; public int seq,index; public long starts; public bool broken; public RadioTrack track; public YouTubeSource youtube; }
    [Serializable] internal class TransferRequest { public string type,ticket,file,name; public int size; }
    [Serializable] internal class TransferReply { public bool ready=false,ok=false; public int size=0; public string error=null; }

    internal static class RadioTransfer
    {
        public const int MaxSize = 32 * 1024 * 1024;
        public static bool IsCustom(string key)
        {
            if (string.IsNullOrEmpty(key) || key.Length != 68) return false;
            for (int i=0; i<64; i++)
                if (!(key[i]>='0' && key[i]<='9' || key[i]>='a' && key[i]<='f')) return false;
            return Supported(Path.GetExtension(key));
        }
        public static bool Supported(string ext) => ext == ".ogg" || ext == ".mp3" || ext == ".wav";

        public static Task<string> Run(string host, int port, string ticket, string file, bool upload, CancellationToken cancel)
        {
            return Task.Run(() =>
            {
                cancel.ThrowIfCancellationRequested();
                using (var socket = new TcpClient())
                using (cancel.Register(socket.Close))
                {
                    socket.SendTimeout = socket.ReceiveTimeout = 30000;
                    if (!socket.ConnectAsync(host,port).Wait(8000)) throw new IOException("Сервер музыки не ответил");
                    using (var stream = socket.GetStream())
                    {
                        var req = new TransferRequest { type=upload?"upload":"fetch",ticket=ticket,file=file };
                        if (upload)
                        {
                            var info = new FileInfo(file);
                            if (info.Length <= 0 || info.Length > MaxSize) throw new IOException("Выберите файл до 32 МиБ");
                            req.file=info.Extension.ToLowerInvariant();req.name=Path.GetFileNameWithoutExtension(info.Name);
                            req.size=(int)info.Length;
                        }
                        else if (!IsCustom(file)) throw new IOException("Некорректное имя трека");
                        byte[] header = Encoding.UTF8.GetBytes(JsonUtility.ToJson(req)+"\n");
                        stream.Write(header,0,header.Length);
                        var reply = ReadReply(stream);
                        if (upload)
                        {
                            if (!reply.ready) throw new IOException("Сервер отклонил загрузку");
                            using (var input=File.OpenRead(file)) input.CopyTo(stream);
                            if (!ReadReply(stream).ok) throw new IOException("Трек не принят");
                            return "";
                        }
                        if (reply.size <= 0 || reply.size > MaxSize) throw new IOException("Неверный размер песни");
                        var folder=Path.Combine(Path.GetTempPath(),"CarouselMusic");
                        Directory.CreateDirectory(folder);
                        var path=Path.Combine(folder,Guid.NewGuid().ToString("N")+Path.GetExtension(file));
                        try
                        {
                            using (var output=File.Create(path))
                            {
                                byte[] block=new byte[16384]; int left=reply.size;
                                while(left>0)
                                {
                                    int n=stream.Read(block,0,Math.Min(left,block.Length));
                                    if(n==0)throw new EndOfStreamException();
                                    output.Write(block,0,n);left-=n;
                                }
                            }
                            using (var sha=SHA256.Create())
                            using (var data=File.OpenRead(path))
                                if (!BitConverter.ToString(sha.ComputeHash(data)).Replace("-","").Equals(file.Substring(0,64),StringComparison.OrdinalIgnoreCase))
                                    throw new IOException("Контрольная сумма не совпала");
                            cancel.ThrowIfCancellationRequested();
                            return path;
                        }
                        catch { File.Delete(path);throw; }
                    }
                }
            },cancel);
        }
        static TransferReply ReadReply(NetworkStream stream)
        {
            using(var line=new MemoryStream())
            {
                while(line.Length<2048)
                {
                    int b=stream.ReadByte();if(b<0)throw new EndOfStreamException();
                    if(b==10)
                    {
                        var r=JsonUtility.FromJson<TransferReply>(Encoding.UTF8.GetString(line.ToArray()));
                        if(r==null || !string.IsNullOrEmpty(r.error))throw new IOException(r?.error ?? "Неверный ответ сервера");
                        return r;
                    }
                    line.WriteByte((byte)b);
                }
            }
            throw new IOException("Неверный ответ сервера");
        }
    }
}
