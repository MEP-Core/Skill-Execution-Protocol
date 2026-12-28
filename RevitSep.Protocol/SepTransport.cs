using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace RevitSep.Protocol
{
    /// <summary>
    /// Length-prefixed UTF-8 JSON framing over Windows Named Pipes + local instance registry.
    /// </summary>
    public static class SepTransport
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        public static async Task WriteMessageAsync(Stream stream, string json, CancellationToken ct = default)
        {
            byte[] payload = Utf8NoBom.GetBytes(json);
            byte[] lenBytes = BitConverter.GetBytes(payload.Length);
            await stream.WriteAsync(lenBytes, 0, 4, ct).ConfigureAwait(false);
            await stream.WriteAsync(payload, 0, payload.Length, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
        }

        public static async Task<string> ReadMessageAsync(Stream stream, CancellationToken ct = default)
        {
            byte[] lenBuf = new byte[4];
            if (!await ReadExactAsync(stream, lenBuf, 4, ct).ConfigureAwait(false))
                return null;

            int len = BitConverter.ToInt32(lenBuf, 0);
            if (len <= 0 || len > 64 * 1024 * 1024)
                throw new InvalidDataException($"Invalid SEP frame length: {len}");

            byte[] payload = new byte[len];
            if (!await ReadExactAsync(stream, payload, len, ct).ConfigureAwait(false))
                throw new EndOfStreamException("Unexpected EOF while reading SEP frame.");

            return Utf8NoBom.GetString(payload);
        }

        private static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, int count, CancellationToken ct)
        {
            int offset = 0;
            while (offset < count)
            {
                int read = await stream.ReadAsync(buffer, offset, count - offset, ct).ConfigureAwait(false);
                if (read == 0)
                {
                    if (offset == 0) return false;
                    throw new EndOfStreamException();
                }
                offset += read;
            }
            return true;
        }

        public static async Task<SepResponse> SendRequestAsync(string pipeName, SepRequest request, int timeoutMs = 180000, CancellationToken ct = default)
        {
            using (var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous))
            {
                await client.ConnectAsync(Math.Min(timeoutMs, 10000), ct).ConfigureAwait(false);
                string reqJson = JsonConvert.SerializeObject(request);
                await WriteMessageAsync(client, reqJson, ct).ConfigureAwait(false);

                using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    cts.CancelAfter(timeoutMs);
                    string respJson = await ReadMessageAsync(client, cts.Token).ConfigureAwait(false);
                    if (string.IsNullOrEmpty(respJson))
                        return SepResponse.Fail(request.Id, "EMPTY_RESPONSE", "Revit SEP host closed connection without response.");
                    return JsonConvert.DeserializeObject<SepResponse>(respJson);
                }
            }
        }

        public static List<SepInstanceInfo> DiscoverInstances(bool cleanupStale = true)
        {
            var result = new List<SepInstanceInfo>();
            string dir = SepConstants.GetRegistryDirectory();
            if (!Directory.Exists(dir)) return result;

            foreach (string file in Directory.GetFiles(dir, "*.json"))
            {
                try
                {
                    string json = File.ReadAllText(file, Encoding.UTF8);
                    var info = JsonConvert.DeserializeObject<SepInstanceInfo>(json);
                    if (info == null || info.ProcessId <= 0) continue;

                    bool alive = false;
                    try
                    {
                        var proc = Process.GetProcessById(info.ProcessId);
                        alive = !proc.HasExited;
                    }
                    catch
                    {
                        alive = false;
                    }

                    if (alive)
                    {
                        result.Add(info);
                    }
                    else if (cleanupStale)
                    {
                        try { File.Delete(file); } catch { }
                    }
                }
                catch { }
            }

            return result.OrderBy(i => i.RevitVersion).ThenBy(i => i.ProcessId).ToList();
        }
    }
}
