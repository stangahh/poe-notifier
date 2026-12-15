using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PoeNotifier
{
    // The answer to the "ask before each post" prompt.
    public enum PostChoice { Skip, TextOnly, WithScreenshot }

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
        string watched;   // the log file offset refers to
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

        public Action CharactersChanged;   // raised (on a background thread) when a new character of the player is found
        volatile bool ready;

        public void Start()
        {
            Stop();
            ready = false;
            offset = new FileInfo(s.LogPath).Length;   // start at the end: don't replay history
            watched = s.LogPath;
            leftover = new byte[0];
            Running = true;
            timer = new Timer(_ => Poll(), null, 0, 1000);   // poll: file watchers are unreliable on some mounts
            log("watching " + s.LogPath);
            Task.Run(() => FindCharacters());   // events are held back until the player's characters are known
        }

        // The player's characters are the ones seen reaching level 2: the game never announces another player
        // reaching level 2, so a level 2 message is always the player's own character.
        void FindCharacters()
        {
            try
            {
                var found = CharacterScan.LevelTwo(s.LogPath);
                if (s.Merge(found.Select(c => c.Name)) && CharactersChanged != null) CharactersChanged();
                log(s.CharacterList().Count(c => c.Enabled) > 0
                    ? "recognised " + s.CharacterList().Count(c => c.Enabled) + " of your characters from the log"
                    : "no characters of yours found in this log yet - one is recognised when it reaches level 2");
            }
            catch (Exception e) { log("could not search the log for your characters: " + e.Message); }
            ready = true;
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
            if (!ready || !Monitor.TryEnter(gate)) return;
            try
            {
                if (!string.Equals(s.LogPath, watched, StringComparison.OrdinalIgnoreCase))
                {
                    // The log path was changed while running (e.g. the PoE 1 / PoE 2 buttons): begin at the end of the new
                    // file, as Start() does. Otherwise its whole history would be replayed as new events.
                    try { offset = new FileInfo(s.LogPath).Length; }
                    catch (Exception) { return; }   // a path still being typed or cleared: try again next tick
                    leftover = new byte[0];
                    watched = s.LogPath;
                    log("watching " + s.LogPath);
                    return;
                }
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

        // Debug buttons: run a made-up event through the same compose / post / ask path as a real one. It skips the
        // character filter and never touches the character list, and the post is marked so it can't pass for a real one.
        public void Debug(bool death)
        {
            var mine = s.CharacterList().FirstOrDefault(c => c.Enabled);
            string name = mine != null ? mine.Name : "TestCharacter";
            var ev = death
                ? new LogEvent { Kind = EventKind.Death, Name = name }
                : new LogEvent { Kind = EventKind.LevelUp, Name = name, Class = "Test Class", Level = Math.Max(1, s.LevelEvery) * 10 };
            var msg = Compose(ev, s);
            if (msg == null) { log("debug: deaths are switched off in the settings, so nothing was posted"); return; }
            msg = "[debug] " + msg;
            log(msg.Replace("**", ""));
            lastPosted = msg; lastPostedAt = DateTime.UtcNow;
            Task.Run(() => Send(msg));
        }

        public void HandleLine(string line)
        {
            var ev = LogParser.Parse(line);
            if (ev != null && ev.Kind == EventKind.LevelUp && ev.Level == 2 && s.Merge(new[] { ev.Name }) && CharactersChanged != null)
                CharactersChanged();
            if (ev == null || !s.IsMine(ev.Name)) return;
            var msg = Compose(ev, s);
            if (msg == null) return;
            log(msg.Replace("**", ""));
            lastPosted = msg; lastPostedAt = DateTime.UtcNow;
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

        // "Ask before each post": called before a post goes out. It blocks until the user answers.
        public Func<string, PostChoice> AskScreenshot;

        // A normal post. With "ask" on, nothing is captured or sent until the user has answered: with a screenshot,
        // text only, or skip (also the result of no answer), which posts nothing at all.
        public void Send(string content)
        {
            var choice = PostChoice.TextOnly;
            var ask = AskScreenshot;
            if (s.AskScreenshot && ask != null && screenshot != null)
            {
                try { choice = ask(content); } catch { choice = PostChoice.Skip; }
                if (choice == PostChoice.Skip) { log("not posted (you chose skip, or didn't answer)"); return; }
            }
            Post(content, choice == PostChoice.WithScreenshot);
        }

        // The user pressed the screenshot hotkey: post a screenshot, captioned with their latest event if it was recent.
        public void PostScreenshot()
        {
            string caption = lastPosted != null && DateTime.UtcNow - lastPostedAt < TimeSpan.FromMinutes(5)
                ? "\U0001F4F8 " + lastPosted : "\U0001F4F8 Screenshot";
            Post(caption, true);
        }

        string lastPosted;
        DateTime lastPostedAt;

        void Post(string content, bool withScreenshot)
        {
            try
            {
                byte[] shot = null;
                if (withScreenshot && screenshot != null)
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
