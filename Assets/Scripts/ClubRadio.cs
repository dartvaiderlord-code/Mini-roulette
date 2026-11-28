using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using static Carousel.Shapes;

namespace Carousel
{
    public sealed partial class Club
    {
        static readonly string[] RadioModes = { "custom", "horror", "party" };
        readonly Dictionary<string, string> cachedSongs = new Dictionary<string, string>();
        MusicDeck deck;
        AudioSource radioNoise;
        AudioClip hiss;
        Station station;
        bool radioPanel, started;
        string ticket, mediaMessage = "";
        float songStart;
        Task<string> download;
        Task upload;
        CancellationTokenSource roomCancel, trackCancel;

        string MusicPath(string filename) => Path.Combine(Application.streamingAssetsPath, "Music", filename);
        static string RadioModeName(string mode) => mode == "custom" ? "Своя музыка" : mode == "horror" ? "Хоррор" : "Движуха";
        float SpeakerGain => stage.RadioGain * (speakerVolume / 100f);

        void InitRadio()
        {
            deck = new MusicDeck(transform);
            radioNoise = Group(transform, "Радио", Vector3.zero).gameObject.AddComponent<AudioSource>();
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
            trackCancel = null;
            if (download != null)
                download.ContinueWith(t => { if (t.Status == TaskStatus.RanToCompletion) DeleteSong(t.Result); else _ = t.Exception; });
            download = null;
        }

        static void DeleteSong(string path)
        {
            try { File.Delete(path); } catch (IOException) {} catch (UnauthorizedAccessException) {}
        }

        void ClearCache()
        {
            foreach (string path in cachedSongs.Values) DeleteSong(path);
            cachedSongs.Clear();
        }

        void ResetRadio(bool menu)
        {
            CancelDownload();
            roomCancel?.Cancel();
            roomCancel?.Dispose();
            roomCancel = menu ? new CancellationTokenSource() : null;
            if (upload != null) upload.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
            upload = null;
            deck.Stop();
            radioNoise.Stop();
            ClearCache();
            started = radioPanel = false;
            station = null;
            ticket = null;
            mediaMessage = "";
            stage.SpeakerState(false, false, false);
            if (menu)
            {
                deck.Open(MusicPath("Menu.ogg"));
                songStart = Time.realtimeSinceStartup;
            }
        }

        void AcceptStation(Envelope envelope, float queuedSeconds)
        {
            ticket = envelope.ticket;
            var next = envelope.state.radio;
            if (next == null || station?.seq == next.seq) return;

            bool replaced = station?.customVersion != next.customVersion;
            bool keepDownload = download != null && !replaced && !next.broken && next.track?.file == station?.track?.file;
            station = next;
            songStart = Time.realtimeSinceStartup + (next.starts - envelope.clock) / 1000f - queuedSeconds;
            deck.Stop();
            radioNoise.Stop();
            started = false;
            if (!keepDownload) CancelDownload();
            if (replaced) ClearCache();
            if (upload == null) mediaMessage = "";

            string file = next.track?.file;
            stage.SpeakerState(true, next.broken, !string.IsNullOrEmpty(file));
            if (next.broken || songStart > Time.realtimeSinceStartup + .025f)
                radioNoise.PlayOneShot(hiss, next.broken ? .60f : .70f);
            if (next.broken || string.IsNullOrEmpty(file)) return;

            if (RadioTransfer.IsCustom(file))
            {
                if (keepDownload) return;
                if (cachedSongs.TryGetValue(file, out string path) && File.Exists(path))
                {
                    deck.Open(path);
                    return;
                }
                trackCancel = CancellationTokenSource.CreateLinkedTokenSource(roomCancel.Token);
                download = RadioTransfer.Download(link.MediaHost, link.MediaPort, ticket, file, trackCancel.Token);
            }
            else if (Path.GetFileName(file) == file && file.EndsWith(".ogg", StringComparison.Ordinal))
                deck.Open(MusicPath(file));
            else
                mediaMessage = "Обновите клиент для этого набора песен";
        }

        void BeginImport(string[] paths)
        {
            if (paths == null || paths.Length == 0) return;
            try
            {
                if (paths.Length > RadioTransfer.MaxTracks) throw new IOException("Выберите до 32 треков");
                long bytes = 0;
                foreach (string path in paths)
                {
                    if (!RadioTransfer.Supported(Path.GetExtension(path).ToLowerInvariant()))
                        throw new IOException("Поддерживаются MP3, OGG и WAV");
                    long size = new FileInfo(path).Length;
                    if (size <= 0 || size > RadioTransfer.MaxSize)
                        throw new IOException("Выберите файлы до 32 МиБ каждый");
                    bytes += size;
                }
                if (bytes > RadioTransfer.MaxPlaylistSize) throw new IOException("Лимит подборки — 128 МиБ");
                mediaMessage = "Загружается подборка из " + paths.Length + " треков…";
                upload = RadioTransfer.Upload(link.MediaHost, link.MediaPort, ticket, paths, roomCancel.Token);
            }
            catch (Exception ex)
            {
                mediaMessage = ex.Message;
            }
        }

        void TickRadio()
        {
            if (deck == null) return;
            bool menu = table == null;
            if (upload != null && upload.IsCompleted)
            {
                mediaMessage = upload.IsFaulted ? upload.Exception.GetBaseException().Message : "Подборка загружена";
                upload = null;
            }
            if (download != null && download.IsCompleted)
            {
                if (download.Status == TaskStatus.RanToCompletion)
                {
                    string path = download.Result;
                    cachedSongs[station.track.file] = path;
                    deck.Open(path);
                }
                else
                    mediaMessage = download.Exception?.GetBaseException().Message ?? "Загрузка прервана";
                download = null;
                trackCancel.Dispose();
                trackCancel = null;
            }
            float elapsed = Time.realtimeSinceStartup - songStart;
            deck.Pump(menu ? .51f : SpeakerGain);
            if (!started && deck.Ready && elapsed >= 0)
            {
                deck.Play(menu ? elapsed % deck.Duration : elapsed, menu);
                started = true;
            }
            if (!menu && station != null)
                stage.AnimateSpeaker(elapsed, station.track?.bpm ?? 0, station.track?.beatOffset ?? 0);
        }

        void RadioUI()
        {
            if (station == null) { radioPanel = false; return; }
            float x = (width - 574) / 2, y = (height - 314) / 2;
            Panel(x, y, 574, 314);
            Fill(x + 2, y + 2, 570, 55, Sea);
            Label(x + 20, y + 7, 525, 42, "Колонка", 26, Paper, true);
            bool owner = table.host == me;
            bool change = owner && !station.broken && upload == null;
            string title = station.track?.title;
            if (station.broken) title = "Сломана до следующей партии";
            else if (string.IsNullOrEmpty(title)) title = station.mode == "custom" ? "Подборка пуста" : "Подборка недоступна";
            Label(x + 20, y + 67, 531, 35, title, 20, Dark, true);
            for (int i = 0; i < RadioModes.Length; i++)
            {
                string mode = RadioModes[i];
                if (Button(x + 20 + i * 180, y + 112, 172, 38, RadioModeName(mode), station.mode == mode ? Vermilion : Sea, change))
                    link.Send(new Command { type = "station", mode = mode });
            }
            if (station.mode == "custom" && owner && !station.broken)
            {
                if (Button(x + 20, y + 172, 220, 38, "Выбрать файлы…", Sea, change))
                    BeginImport(TrackPicker.Pick());
                Label(x + 258, y + 178, 290, 26, "MP3 / OGG / WAV   ·   файлов: " + station.customCount, 16);
            }
            else if (!owner)
                Label(x + 20, y + 173, 525, 36, "Музыку выбирает ведущий комнаты", 16);
            Label(x + 20, y + 218, 534, 28, string.IsNullOrEmpty(mediaMessage) ? deck.Error ?? "" : mediaMessage, 15, Vermilion);
            if (Button(x + 20, y + 261, 224, 34, "Назад", Muted)) radioPanel = false;
        }
    }
}
