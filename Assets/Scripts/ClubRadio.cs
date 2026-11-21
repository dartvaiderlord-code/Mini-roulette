using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using static Carousel.Shapes;

namespace Carousel
{
    public sealed partial class Club
    {
        MusicDeck deck;
        AudioSource radioNoise;
        AudioClip hiss;
        OnlineRadio online;
        Station station;
        bool radioPanel, started;
        string ticket, cachedKey, cachedPath, uploadPath = "", onlineUrl = "", mediaMessage = "";
        float songStart, nextWebState;
        Task<string> download, upload;
        CancellationTokenSource roomCancel, trackCancel;
        string MusicPath(string filename) => Path.Combine(Application.streamingAssetsPath,"Music",filename);
        static string RadioModeName(string mode) => mode=="offline" ? "Офлайн" : mode=="youtube" ? "YouTube" : "Избранное";

        float SpeakerGain => stage.RadioGain * (speakerVolume / 100f);

        void InitRadio()
        {
            deck = new MusicDeck(transform);
            online = new OnlineRadio();
            radioNoise = Group(transform,"Радио",Vector3.zero).gameObject.AddComponent<AudioSource>();
            radioNoise.volume = speakerVolume / 100f;
#if CAROUSEL_PORTABLE
            hiss = AudioClip.FromFile("Static");
#else
            hiss = Resources.Load<AudioClip>("Audio/Static");
#endif
            ResetRadio(true);
        }

        void CancelDownload()
        {
            trackCancel?.Cancel();
            trackCancel?.Dispose();
            trackCancel=null;
            if (download!=null)
                download.ContinueWith(t => { if (t.Status==TaskStatus.RanToCompletion) DeleteSong(t.Result); else _=t.Exception; });
            download=null;
        }
        static void DeleteSong(string path)
        {
            if (path==null) return;
            try { File.Delete(path); } catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
        void ResetRadio(bool menu)
        {
            CancelDownload();
            roomCancel?.Cancel(); roomCancel?.Dispose();
            roomCancel=menu?new CancellationTokenSource():null;
            if(upload!=null)upload.ContinueWith(t=>{_=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
            upload=null;
            deck.Stop(); radioNoise.Stop();
            DeleteSong(cachedPath);cachedKey=cachedPath=null;
            online.Publish(new WebStation()); online.Status="";
            started=radioPanel=false;station=null;ticket=null;mediaMessage="";
            stage.SpeakerState(false,false,false);
            if(menu){deck.Open(MusicPath("Menu.ogg"));songStart=Time.realtimeSinceStartup;}
        }

        void AcceptStation(Envelope e, float queuedSeconds)
        {
            ticket=e.ticket;
            var next=e.state.radio;
            if(next==null)
            {
                if(station==null && menuWasPlaying){deck.Stop();menuWasPlaying=false;}
                return;
            }
            menuWasPlaying=false;
            bool changed=station==null || station.seq!=next.seq;
            bool wasOnline=station!=null && station.mode=="youtube" && !station.broken;
            bool keepDownload = download != null && !next.broken && next.track?.file == station?.track?.file;
            if (next.youtube != null && (station == null || station.youtube?.video != next.youtube.video || station.youtube?.playlist != next.youtube.playlist))
                onlineUrl = string.IsNullOrEmpty(next.youtube.video)
                    ? "https://www.youtube.com/playlist?list="+next.youtube.playlist
                    : "https://www.youtube.com/watch?v="+next.youtube.video;
            station=next;
            if(!changed)return;
            songStart=Time.realtimeSinceStartup + (next.starts-e.clock)/1000f - queuedSeconds;
            deck.Stop();radioNoise.Stop();started=false;
            if (!keepDownload) CancelDownload();
            bool web=next.mode=="youtube" && !next.broken;
            mediaMessage=""; nextWebState=0;
            if (!web) online.Publish(new WebStation());
            stage.SpeakerState(true,next.broken,!next.broken);
            if(next.broken){radioNoise.PlayOneShot(hiss,.60f);return;}
            if(songStart>Time.realtimeSinceStartup+.025f)radioNoise.PlayOneShot(hiss,.70f);
            if(web)
            {
                if(!wasOnline){online.Status="";PublishWeb();OpenWeb(true);}
                return;
            }
            string file=next.track?.file??"";
            if(RadioTransfer.IsCustom(file))
            {
                if(keepDownload)return;
                if(file==cachedKey && File.Exists(cachedPath)){deck.Open(cachedPath);return;}
                trackCancel=CancellationTokenSource.CreateLinkedTokenSource(roomCancel.Token);
                download=RadioTransfer.Run(link.MediaHost,link.MediaPort,ticket,file,false,trackCancel.Token);
            }
            else if(file.Length==9 && file.StartsWith("Mix",StringComparison.Ordinal) &&
                    int.TryParse(file.Substring(3,2),out int n) && n>=1 && n<=10 && file.EndsWith(".ogg",StringComparison.Ordinal))
                deck.Open(MusicPath(file));
            else mediaMessage="Обновите клиент для этого набора песен";
        }
        bool menuWasPlaying=true;
        void BeginImport()
        {
            try
            {
                string path=uploadPath.Trim().Trim('"');
                if(!Path.IsPathRooted(path) || !File.Exists(path))throw new IOException("Укажите путь к файлу");
                if(!RadioTransfer.Supported(Path.GetExtension(path).ToLowerInvariant()))throw new IOException("Поддерживаются MP3, OGG и WAV");
                var bytes=new FileInfo(path).Length;
                if(bytes<=0 || bytes>RadioTransfer.MaxSize)throw new IOException("Выберите файл до 32 МиБ");
                mediaMessage="Передача трека в комнату…";
                upload=RadioTransfer.Run(link.MediaHost,link.MediaPort,ticket,path,true,roomCancel.Token);
            }
            catch(Exception ex){mediaMessage=ex.GetBaseException().Message;}
        }

        void OpenWeb(bool automatic=false)
        {
            try { online.Open(automatic); }
            catch(Exception) { mediaMessage="Откройте проигрыватель кнопкой в меню колонки"; }
        }
        void PublishWeb()
        {
            long now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            online.Publish(new WebStation{active=true,host=me==table.host,index=station.index,seq=station.seq,
                playlist=station.youtube?.playlist,video=station.youtube?.video,
                starts=now+(long)((songStart-Time.realtimeSinceStartup)*1000),volume=(int)(volume*SpeakerGain)});
        }

        void TickRadio()
        {
            if(deck==null)return;
            bool menu=table==null;
            if(menu)menuWasPlaying=true;
            if(upload!=null && upload.IsCompleted)
            {
                mediaMessage=upload.IsFaulted?upload.Exception.GetBaseException().Message:"Трек загружен в комнату";
                upload=null;
            }
            if(download!=null && download.IsCompleted)
            {
                if(download.Status==TaskStatus.RanToCompletion)
                {
                    DeleteSong(cachedPath);cachedKey=station.track.file;cachedPath=download.Result;deck.Open(cachedPath);
                }
                else mediaMessage=download.Exception?.GetBaseException().Message??"Загрузка прервана";
                download=null;
            }
            float clock=Time.realtimeSinceStartup;
            float elapsed=clock-songStart;
            bool web=!menu && station!=null && station.mode=="youtube" && !station.broken;
            if(web && clock>=nextWebState){PublishWeb();nextWebState=clock+.24f;}
            while(online.Ended.TryDequeue(out int seq))
                if(web && table.host==me && seq==station.seq)link.Send(new Command{type="advance",seq=seq});
            deck.Pump(menu ? .51f : SpeakerGain);
            if(!started && deck.Ready && elapsed>=0){deck.Play(menu?elapsed%deck.Duration:elapsed,menu);started=true;}
            if(!menu && station!=null)stage.AnimateSpeaker(elapsed,station.track?.bpm??0,station.track?.beatOffset??0);
        }

        void RadioUI()
        {
            if(table?.radio==null){radioPanel=false;return;}
            float x=(width-574)/2,y=(height-424)/2;
            Panel(x,y,574,424);Fill(x+2,y+2,570,55,Sea);
            Label(x+20,y+7,525,42,"Колонка",26,Paper,true);
            bool owner=table.host==me, change=owner && !station.broken;
            Label(x+20,y+67,531,35,station.broken?"Сломана до следующей партии":(station.track?.title??""),20,Dark,true);
            string[] modes={"youtube","offline","favorite"};
            for(int i=0;i<modes.Length;i++)
            {
                var mode=modes[i];
                if(Button(x+20+i*180,y+112,172,38,RadioModeName(mode),station.mode==mode?Vermilion:Sea,change))
                    link.Send(new Command{type="station",mode=mode});
            }
            if(station.mode=="youtube" && !station.broken)
            {
                if(Button(x+20,y+167,252,35,"Открыть проигрыватель"))OpenWeb();
                if(Button(x+285,y+167,264,35,string.IsNullOrEmpty(station.youtube?.video)?"Следующий трек":"Перезапустить эфир",Sea,owner))link.Send(new Command{type="advance",seq=station.seq});
            }
            if (station.mode=="youtube" && station.youtube!=null)
            {
                Label(x+20,y+215,531,26,owner?"Ссылка YouTube на плейлист или трансляцию":"Источник YouTube выбирает ведущий",16);
                if (owner)
                {
                    onlineUrl=Input(x+20,y+249,352,onlineUrl,1536);
                    if (Button(x+380,y+249,170,40,"Применить",Sea,change && !string.IsNullOrWhiteSpace(onlineUrl)))
                    {
                        mediaMessage="";
                        link.Send(new Command{type="source",url=onlineUrl.Trim()});
                    }
                }
            }
            else
            {
                Label(x+20,y+214,535,25,owner?"Свой трек для «Избранного» · MP3 / OGG / WAV":"Режим и избранный трек выбирает ведущий",16);
                if(owner)
                {
                    uploadPath=Input(x+20,y+245,349,uploadPath,1024);
                    if(Button(x+377,y+245,172,40,"Обзор…",Muted,change && upload==null))
                    {
                        var path=TrackPicker.Pick(); if(path!=null)uploadPath=path;
                    }
                    if(Button(x+20,y+297,228,35,"Загрузить в комнату",Sea,change && uploadPath.Length>0 && upload==null))BeginImport();
                }
            }
            string status=mediaMessage;
            if(string.IsNullOrEmpty(status))status=deck.Error??(station.mode=="youtube"?online.Status:"");
            Label(x+20,y+337,534,31,status??"",15,Vermilion);
            if(Button(x+20,y+374,224,34,"Назад",Muted))radioPanel=false;
        }
    }
}
