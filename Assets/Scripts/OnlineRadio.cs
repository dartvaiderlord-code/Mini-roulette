using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace Carousel
{
    [Serializable] internal class WebStation
    {
        public bool active,host;
        public string playlist,video;
        public int seq,index,volume;
        public long starts;
    }

    // A visible official YouTube player, controlled by the local game via a private
    // loopback URL. Its watchdog pauses playback if the game stops responding.
    internal sealed class OnlineRadio : IDisposable
    {
        TcpListener listener;
        string url, prefix, page;
        long lastPoll;
        volatile string snapshot = "{}";
        public readonly ConcurrentQueue<int> Ended = new ConcurrentQueue<int>();
        public volatile string Status;
        public void Open(bool automatic)
        {
            if (listener == null)
            {
                page=File.ReadAllText(Path.Combine(Application.streamingAssetsPath,"RadioPlayer.html"));
                prefix="/"+Guid.NewGuid().ToString("N")+"/";
                listener=new TcpListener(IPAddress.Loopback,0);listener.Start();
                url="http://127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port+prefix;
                Accept(listener);
            }
            if (automatic && DateTime.UtcNow.Ticks - Interlocked.Read(ref lastPoll) < TimeSpan.TicksPerSecond * 2) return;
            string edge=null;
            foreach(var folder in new[]{Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.LocalApplicationData})
            {
                var path=Path.Combine(Environment.GetFolderPath(folder),"Microsoft","Edge","Application","msedge.exe");
                if(File.Exists(path)){edge=path;break;}
            }
            using (Process.Start(edge == null ? new ProcessStartInfo(url){UseShellExecute=true} :
                new ProcessStartInfo(edge,"--app="+url){UseShellExecute=false})) {}
        }
        public void Publish(WebStation state) { snapshot=JsonUtility.ToJson(state); }
        async void Accept(TcpListener server)
        {
            try
            {
                while (true)
                {
                    var client=await server.AcceptTcpClientAsync().ConfigureAwait(false);
                    _=Task.Run(()=>Serve(client));
                }
            }
            catch (SocketException) {}
            catch (InvalidOperationException) {}
        }
        void Serve(TcpClient client)
        {
            using(client)
            try
            {
                client.ReceiveTimeout=client.SendTimeout=2500;
                var s=client.GetStream();
                var header=new StringBuilder();int b;
                while(header.Length<8192 && (b=s.ReadByte())>=0)
                {
                    header.Append((char)b);
                    if(b==10 && header.Length>=4 && header[header.Length-3]=='\n')break;
                }
                string[] first=header.ToString().Split('\n')[0].Trim().Split(' ');
                string path=first.Length==3 && first[1].StartsWith(prefix,StringComparison.Ordinal)?first[1].Substring(prefix.Length):null;
                string text="",type="text/plain",status="404 Not Found";
                if(first[0]=="GET" && path==""){text=page;type="text/html; charset=utf-8";status="200 OK";}
                else if(first[0]=="GET" && path=="state"){Interlocked.Exchange(ref lastPoll, DateTime.UtcNow.Ticks);text=snapshot;type="application/json";status="200 OK";}
                else if(first[0]=="POST" && path!=null)
                {
                    if(path.StartsWith("end/") && int.TryParse(path.Substring(4),out int seq) && Ended.Count<4)Ended.Enqueue(seq);
                    else if(path=="ready")Status="";
                    else if(path=="blocked")Status="Нажмите ▶ в окне YouTube";
                    else if(path=="error")Status="YouTube не разрешил воспроизведение. Проверьте сеть или смените трек";
                    status="204 No Content";
                }
                var bytes=Encoding.UTF8.GetBytes(text);
                var head=Encoding.ASCII.GetBytes("HTTP/1.1 "+status+"\r\nConnection: close\r\nCache-Control: no-store\r\nReferrer-Policy: strict-origin-when-cross-origin\r\nContent-Type: "+type+"\r\nContent-Length: "+bytes.Length+"\r\n\r\n");
                s.Write(head,0,head.Length);s.Write(bytes,0,bytes.Length);
            }
            catch(IOException){} catch(SocketException){} catch(ObjectDisposedException){}
        }
        public void Dispose(){snapshot="{}";listener?.Stop();listener=null;}
    }
}
