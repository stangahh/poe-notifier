using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PoeNotifier
{
    public class Notifier : IDisposable
    {
        const int MaxUpload = 9000000;   // stay under Discord's 10 MB webhook upload limit
        static readonly HttpClient Http = CreateClient();

        static HttpClient CreateClient()
        {
            // Without target-framework metadata .NET Framework defaults to TLS 1.0, which Discord rejects.
            System.Net.ServicePointManager.SecurityProtocol |= (System.Net.SecurityProtocolType)3072; // Tls12
            return new HttpClient();
        }

        readonly Settings s;
        readonly Func<int, byte[]> screenshot;   // arg: JPEG quality; always full resolution; may be null
        readonly Action<string> log;
        readonly object gate = new object();
        Timer timer;
        long offset;
        byte[] leftover = new byte[0];

        public bool Running { get; private set; }

        public Notifier(Settings settings, Func<int, byte[]> screenshot, Action<string> log)
        {
            s = settings; this.screenshot = screenshot; this.log = log;
        }

        // Returns the message to post for an event, or null if settings say to skip it.
        public static string Compose(LogEvent ev, Settings s)
        {
            if (ev == null) return null;
            if (ev.Kind == EventKind.Death)
                return s.SendDeaths ? "\U0001F480 **" + ev.Name + "** has been slain." : null;
            if (s.LevelEvery > 1 && ev.Level % s.LevelEvery != 0) return null;
            return "\U0001F389 **" + ev.Name + "** (" + ev.Class + ") is now level **" + ev.Level + "**";
        }

        public void Start()
        {
            Stop();
            offset = new FileInfo(s.LogPath).Length;   // start at the end: don't replay history
            leftover = new byte[0];
            Running = true;
            timer = new Timer(_ => Poll(), null, 0, 1000);   // poll: file watchers are unreliable on some mounts
            log("watching " + s.LogPath);
        }

        public void Stop()
        {
            if (timer != null) { timer.Dispose(); timer = null; }
            if (Running) log("stopped");
            Running = false;
        }

        public void Dispose() { Stop(); }

        void Poll()
        {
            if (!Monitor.TryEnter(gate)) return;
            try
            {
                long size = new FileInfo(s.LogPath).Length;
                if (size < offset) { offset = 0; leftover = new byte[0]; }   // truncated/rotated
                if (size == offset) return;

                byte[] chunk = new byte[size - offset];
                int n = 0;
                using (var fs = new FileStream(s.LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    fs.Seek(offset, SeekOrigin.Begin);
                    while (n < chunk.Length) { int r = fs.Read(chunk, n, chunk.Length - n); if (r <= 0) break; n += r; }
                }
                offset += n;

                // Work on bytes so a multibyte character split across reads isn't corrupted.
                var all = new byte[leftover.Length + n];
                Buffer.BlockCopy(leftover, 0, all, 0, leftover.Length);
                Buffer.BlockCopy(chunk, 0, all, leftover.Length, n);
                int last = Array.LastIndexOf(all, (byte)'\n');
                if (last < 0) { leftover = all; return; }
                leftover = new byte[all.Length - last - 1];
                Buffer.BlockCopy(all, last + 1, leftover, 0, leftover.Length);
                foreach (var line in Encoding.UTF8.GetString(all, 0, last).Split(new[] { '\n' }))
                    HandleLine(line);
            }
            catch (Exception e) { log("read failed: " + e.Message); }
            finally { Monitor.Exit(gate); }
        }

        public void HandleLine(string line)
        {
            var msg = Compose(LogParser.Parse(line), s);
            if (msg == null) return;
            log(msg.Replace("**", ""));
            Task.Run(() => Send(msg));
        }

        // Never shrinks the image: when it is too big for Discord, only the JPEG quality goes down.
        public static byte[] Fit(Func<int, byte[]> capture, Action<string> log)
        {
            byte[] shot = null;
            foreach (int quality in new[] { 92, 85, 78, 70 })
            {
                shot = capture(quality);
                if (shot == null || shot.Length <= MaxUpload) return shot;
            }
            log("screenshot is too big for Discord even at quality 70, posting without it");
            return null;
        }

        public void Send(string content)
        {
            try
            {
                byte[] shot = null;
                if (s.Screenshot && screenshot != null)
                {
                    try { shot = Fit(screenshot, log); }
                    catch (Exception e) { log("screenshot failed: " + e.Message); }
                }

                var json = "{\"content\":" + JsonString(content) + "}";
                HttpContent body;
                if (shot != null)
                {
                    var form = new MultipartFormDataContent();
                    form.Add(new StringContent(json, Encoding.UTF8, "application/json"), "payload_json");
                    var file = new ByteArrayContent(shot);
                    file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
                    form.Add(file, "files[0]", "screenshot.jpg");
                    body = form;
                }
                else body = new StringContent(json, Encoding.UTF8, "application/json");

                using (body)
                {
                    var res = Http.PostAsync(s.WebhookUrl, body).Result;
                    if (!res.IsSuccessStatusCode) log("webhook responded " + (int)res.StatusCode);
                }
            }
            catch (Exception e) { log("webhook failed: " + Chain(e)); }
        }

        static string Chain(Exception e)
        {
            var parts = new List<string>();
            for (; e != null; e = e.InnerException)
                if (!(e is AggregateException)) parts.Add(e.Message);
            return string.Join(" -> ", parts);
        }

        static string JsonString(string v)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in v)
            {
                if (c == '"') sb.Append("\\\"");
                else if (c == '\\') sb.Append("\\\\");
                else if (c < 0x20) sb.AppendFormat("\\u{0:x4}", (int)c);
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }
    }
}
