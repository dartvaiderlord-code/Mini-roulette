using System;
using System.IO;
using UnityEngine;
#if CAROUSEL_PORTABLE
using Raylib = Raylib_cs.Raylib;
using Music = Raylib_cs.Music;
#else
using UnityEngine.Networking;
#endif

namespace Carousel
{
    // Long songs stream from disk; loading a new one releases the previous decoder.
    internal sealed class MusicDeck : IDisposable
    {
        public bool Ready { get; private set; }
        public string Error { get; private set; }
        public float Duration { get; private set; }
#if CAROUSEL_PORTABLE
        Music stream;
        bool loaded;
        public MusicDeck(Transform parent) { }
#else
        readonly AudioSource source;
        UnityWebRequest request;
        AudioClip clip;
        public MusicDeck(Transform parent)
        {
            source = Shapes.Group(parent, "Музыка", Vector3.zero).gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
        }
#endif
        public void Open(string path)
        {
            Stop();
            if (!File.Exists(path)) { Error = "Файл песни отсутствует"; return; }
#if CAROUSEL_PORTABLE
            if (!Raylib.IsAudioDeviceReady()) { Error = "Нет устройства воспроизведения"; return; }
            stream = Raylib.LoadMusicStream(path);
            loaded = Raylib.IsMusicValid(stream);
            if (!loaded) { Error = "Не удалось прочитать аудио"; return; }
            Duration = Raylib.GetMusicTimeLength(stream);
            Ready = Duration > 0;
            if (!Ready) Error = "Неизвестная длительность файла";
#else
            string ext = Path.GetExtension(path).ToLowerInvariant();
            var type = ext == ".ogg" ? AudioType.OGGVORBIS : ext == ".wav" ? AudioType.WAV : AudioType.MPEG;
            request = UnityWebRequestMultimedia.GetAudioClip(new Uri(Path.GetFullPath(path)).AbsoluteUri,type);
            ((DownloadHandlerAudioClip)request.downloadHandler).streamAudio = true;
            request.SendWebRequest();
#endif
        }

        public void Pump(float gain)
        {
#if CAROUSEL_PORTABLE
            if (loaded) { Raylib.SetMusicVolume(stream,gain); Raylib.UpdateMusicStream(stream); }
#else
            source.volume = gain;
            if (request == null || !request.isDone) return;
            if (request.result == UnityWebRequest.Result.Success)
            {
                clip = DownloadHandlerAudioClip.GetContent(request);
                if (clip) { Duration = clip.length; source.clip = clip; Ready = Duration > 0; }
            }
            if (!Ready) Error = "Не удалось декодировать трек";
            request.Dispose();
            request = null;
#endif
        }

        public void Play(float seconds, bool loop)
        {
            if (!Ready) return;
            seconds = Mathf.Max(0, Mathf.Min(seconds, Duration-.025f));
#if CAROUSEL_PORTABLE
            stream.Looping = loop;
            Raylib.PlayMusicStream(stream);
            if (seconds > .05f) Raylib.SeekMusicStream(stream,seconds);
#else
            source.loop = loop;
            source.time = seconds;
            source.Play();
#endif
        }

        public void Stop()
        {
#if CAROUSEL_PORTABLE
            if (loaded) { Raylib.StopMusicStream(stream); Raylib.UnloadMusicStream(stream); loaded = false; }
#else
            if (request != null) { request.Abort(); request.Dispose(); request = null; }
            source.Stop(); source.clip = null;
            if (clip) UnityEngine.Object.Destroy(clip);
            clip = null;
#endif
            Ready = false; Duration = 0; Error = null;
        }
        public void Dispose()
        {
            Stop();
#if !CAROUSEL_PORTABLE
            UnityEngine.Object.Destroy(source.gameObject);
#endif
        }
    }
}
