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
    [Serializable] public class RadioTrack { public string file, title; public long duration; public float bpm, beatOffset; }
    [Serializable] public class Station { public string mode; public int seq, customCount, customVersion; public long starts; public bool broken; public RadioTrack track; }
    [Serializable] internal class TransferRequest { public string type, ticket, file, name; public int size, count; }
    [Serializable] internal class TransferReply { public bool ready = false, ok = false; public int size = 0; public string error = null; }

    internal static class RadioTransfer
    {
        public const int MaxSize = 32 * 1024 * 1024;
        public const int MaxPlaylistSize = 128 * 1024 * 1024;
        public const int MaxTracks = 32;

        public static bool IsCustom(string key)
        {
            if (string.IsNullOrEmpty(key) || key.Length != 68) return false;
            for (int i = 0; i < 64; i++)
                if (!(key[i] >= '0' && key[i] <= '9' || key[i] >= 'a' && key[i] <= 'f')) return false;
            return Supported(Path.GetExtension(key));
        }

        public static bool Supported(string ext) => ext == ".ogg" || ext == ".mp3" || ext == ".wav";

        static Task<T> Exchange<T>(string host, int port, CancellationToken cancel, Func<NetworkStream, T> exchange)
        {
            return Task.Run(() =>
            {
                cancel.ThrowIfCancellationRequested();
                using (var socket = new TcpClient())
                using (cancel.Register(socket.Close))
                {
                    socket.SendTimeout = socket.ReceiveTimeout = 30000;
                    if (!socket.ConnectAsync(host, port).Wait(8000)) throw new IOException("Сервер музыки не ответил");
                    using (var stream = socket.GetStream()) return exchange(stream);
                }
            }, cancel);
        }

        public static Task Upload(string host, int port, string ticket, string[] paths, CancellationToken cancel)
        {
            return Exchange(host, port, cancel, stream =>
            {
                Write(stream, new TransferRequest { type = "playlist", ticket = ticket, count = paths.Length });
                if (!ReadReply(stream).ready) throw new IOException("Обновите игровой сервер для загрузки подборки");
                foreach (string path in paths)
                {
                    using (var input = File.OpenRead(path))
                    {
                        long size = input.Length;
                        if (size <= 0 || size > MaxSize) throw new IOException("Выберите файлы до 32 МиБ каждый");
                        var name = Path.GetFileNameWithoutExtension(path);
                        if (name.Length > 64) name = name.Substring(0, 64);
                        Write(stream, new TransferRequest { file = Path.GetExtension(path).ToLowerInvariant(), name = name, size = (int)size });
                        if (!ReadReply(stream).ready) throw new IOException("Сервер отклонил файл");
                        Copy(input, stream, (int)size);
                        if (!ReadReply(stream).ok) throw new IOException("Сервер отклонил файл");
                    }
                }
                if (!ReadReply(stream).ok) throw new IOException("Сервер отклонил подборку");
                return true;
            });
        }

        public static Task<string> Download(string host, int port, string ticket, string key, CancellationToken cancel)
        {
            return Exchange(host, port, cancel, stream =>
            {
                if (!IsCustom(key)) throw new IOException("Некорректное имя трека");
                Write(stream, new TransferRequest { type = "fetch", ticket = ticket, file = key });
                int size = ReadReply(stream).size;
                if (size <= 0 || size > MaxSize) throw new IOException("Неверный размер песни");
                var path = Path.Combine(Path.GetTempPath(), "Carousel-" + Guid.NewGuid().ToString("N") + Path.GetExtension(key));
                try
                {
                    using (var output = File.Create(path)) Copy(stream, output, size);
                    using (var sha = SHA256.Create())
                    using (var input = File.OpenRead(path))
                        if (!BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "").Equals(key.Substring(0, 64), StringComparison.OrdinalIgnoreCase))
                            throw new IOException("Контрольная сумма не совпала");
                    cancel.ThrowIfCancellationRequested();
                    return path;
                }
                catch
                {
                    File.Delete(path);
                    throw;
                }
            });
        }

        static void Copy(Stream input, Stream output, int left)
        {
            var block = new byte[16384];
            while (left > 0)
            {
                int count = input.Read(block, 0, Math.Min(left, block.Length));
                if (count == 0) throw new IOException("Передача аудио прервалась");
                output.Write(block, 0, count);
                left -= count;
            }
        }

        static void Write(Stream stream, TransferRequest request)
        {
            byte[] header = Encoding.UTF8.GetBytes(JsonUtility.ToJson(request) + "\n");
            stream.Write(header, 0, header.Length);
        }

        static TransferReply ReadReply(NetworkStream stream)
        {
            using (var line = new MemoryStream())
            {
                while (line.Length < 2048)
                {
                    int b = stream.ReadByte();
                    if (b < 0) throw new IOException("Игровой сервер закрыл соединение с колонкой");
                    if (b == 10)
                    {
                        var reply = JsonUtility.FromJson<TransferReply>(Encoding.UTF8.GetString(line.ToArray()));
                        if (reply == null || !string.IsNullOrEmpty(reply.error))
                            throw new IOException(reply?.error ?? "Неверный ответ сервера");
                        return reply;
                    }
                    line.WriteByte((byte)b);
                }
            }
            throw new IOException("Неверный ответ сервера");
        }
    }
}
