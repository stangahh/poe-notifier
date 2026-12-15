using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using PoeNotifier;

// Minimal test runner (no NUnit in the build image). Exit code 1 on any failure.
static class Tests
{
    static int fails;

    static void Check(bool ok, string name)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
        if (!ok) fails++;
    }

    static int Main(string[] args)
    {
        // Real fragments from PoE1/PoE2 Client.txt (CRLF endings, as on disk).
        var events = File.ReadAllLines(args[0]).Select(LogParser.Parse).Where(e => e != null).ToList();

        Check(events.Count(e => e.Kind == EventKind.LevelUp) == 5, "real fragment: 5 level-ups");
        Check(events.Any(e => e.Kind == EventKind.LevelUp && e.Name == "Stack" && e.Class == "Gemling Legionnaire" && e.Level == 24),
            "class names with spaces");
        Check(events.Count(e => e.Kind == EventKind.Death) == 3, "real fragment: 3 deaths");
        Check(events.Count == 8, "real fragment: nothing else matches");

        Check(LogParser.Parse("2024/12/07 22:02:27 1 3ef [INFO Client 1] #Eve: Bob (Witch) is now level 99") == null, "chat imitating level-up ignored (synthetic)");
        Check(LogParser.Parse("2024/12/07 22:02:27 1 3ef [INFO Client 1] #Eve: Bob has been slain.") == null, "chat imitating death ignored (synthetic)");

        var s = new Settings();
        var lvl = new LogEvent { Kind = EventKind.LevelUp, Name = "Bob", Class = "Witch", Level = 10 };
        var lvl7 = new LogEvent { Kind = EventKind.LevelUp, Name = "Bob", Class = "Witch", Level = 7 };
        var dead = new LogEvent { Kind = EventKind.Death, Name = "Bob" };
        Check(Notifier.Compose(lvl7, s) != null, "every=1 posts level 7");
        s.LevelEvery = 5;
        Check(Notifier.Compose(lvl7, s) == null, "every=5 skips level 7");
        Check(Notifier.Compose(lvl, s) != null, "every=5 posts level 10");
        Check(Notifier.Compose(dead, s) != null, "deaths unaffected by level interval");
        s.SendDeaths = false;
        Check(Notifier.Compose(dead, s) == null, "deaths can be switched off");

        var tmp = Path.Combine(Path.GetTempPath(), "poe-settings-" + Guid.NewGuid() + ".ini");
        var saved = new Settings { WebhookUrl = "https://x/y", LogPath = "D:\\a b\\Client.txt", LevelEvery = 5, SendDeaths = false, AskScreenshot = true, HotkeyOn = false, Hotkey = "Ctrl+Alt+F8" };
        saved.Save(tmp);
        var loaded = Settings.Load(tmp);
        Check(loaded.WebhookUrl == "https://x/y" && loaded.LogPath == "D:\\a b\\Client.txt" && loaded.LevelEvery == 5
              && !loaded.SendDeaths && loaded.AskScreenshot && !loaded.HotkeyOn && loaded.Hotkey == "Ctrl+Alt+F8", "settings round-trip (including screenshot options)");
        var oldIni = Path.GetTempFileName();
        File.WriteAllText(oldIni, "Screenshot=1\r\n");
        var fresh = Settings.Load(oldIni);
        Check(!fresh.AskScreenshot && fresh.HotkeyOn && fresh.Hotkey == "Ctrl+Shift+F9" && !new Settings().AskScreenshot, "screenshots: defaults are hotkey on, ask off, and an old Screenshot=1 does not switch on ask");
        uint hm, hv;
        Check(HotKey.TryParse("Ctrl+Shift+F9", out hm, out hv) && hm == 6 && hv == 0x78 && HotKey.TryParse("Alt+1", out hm, out hv) && hm == 1 && hv == 0x31, "hotkey: parses modifiers and keys");
        Check(!HotKey.TryParse("F9", out hm, out hv) && !HotKey.TryParse("Ctrl+", out hm, out hv) && !HotKey.TryParse("Win+F9", out hm, out hv) && !HotKey.TryParse("", out hm, out hv), "hotkey: needs a modifier and a real key");
        Check(HotKey.Format(System.Windows.Forms.Keys.F9, true, true, false) == "Ctrl+Shift+F9" && HotKey.Format(System.Windows.Forms.Keys.D5, false, false, true) == "Alt+5"
              && HotKey.Format(System.Windows.Forms.Keys.F9, false, false, false) == null && HotKey.Format(System.Windows.Forms.Keys.ControlKey, true, false, false) == null, "hotkey: formats key presses, rejects bare keys and lone modifiers");
        File.Delete(oldIni);
        File.Delete(tmp);

        // Screenshots are never resized: too big for Discord means lower JPEG quality only.
        var asked = new List<int>();
        Func<int, byte[]> bigAbove80 = q => { asked.Add(q); return new byte[q > 80 ? 9500000 : 1000000]; };
        var fitted = Notifier.Fit(bigAbove80, m => { });
        Check(fitted != null && fitted.Length == 1000000 && asked.SequenceEqual(new[] { 92, 85, 78 }), "fit: steps quality down until it fits");
        asked.Clear();
        string note = null;
        Check(Notifier.Fit(q => { asked.Add(q); return new byte[9500000]; }, m => note = m) == null && asked.Min() == 70 && note != null,
            "fit: gives up without an image rather than going below quality 70");
        Check(Notifier.Fit(q => new byte[10], m => { }).Length == 10, "fit: small image kept at first quality");

        // HDR tone mapping: SDR white -> ~1, mid tones untouched, highlights bounded, hue kept, out-of-gamut clamped.
        float r = 0, g = 0, b = 0;
        HdrCapture.ToneMap(ref r, ref g, ref b, 80f / 480f, 0.8f);
        Check(r == 0 && g == 0 && b == 0, "tonemap: black stays black");
        r = g = b = 3f;   // 0.5 of SDR white at a 480-nit white level
        HdrCapture.ToneMap(ref r, ref g, ref b, 80f / 480f, 0.8f);
        Check(Math.Abs(r - 0.5f) < 1e-5 && Math.Abs(g - 0.5f) < 1e-5, "tonemap: below the knee is unchanged");
        r = g = b = 6f;   // SDR white itself
        HdrCapture.ToneMap(ref r, ref g, ref b, 80f / 480f, 0.8f);
        Check(r > 0.9f && r < 1f, "tonemap: SDR white lands just under 1.0");
        float lo = 12f, hi = 1000f, dummy = 12f;
        HdrCapture.ToneMap(ref lo, ref dummy, ref dummy, 80f / 480f, 0.8f);
        float hi2 = hi, d2 = hi, d3 = hi;
        HdrCapture.ToneMap(ref hi2, ref d2, ref d3, 80f / 480f, 0.8f);
        Check(hi2 <= 1f && hi2 >= r, "tonemap: extreme highlights stay within 0..1 and never dim below SDR white");
        r = 6.3f; g = 6f; b = 5.7f;   // a bright, slightly warm white: compressed, but no channel clips
        HdrCapture.ToneMap(ref r, ref g, ref b, 80f / 480f, 0.8f);
        Check(r < 1f && Math.Abs(r / g - 1.05f) < 1e-3 && Math.Abs(g / b - 6f / 5.7f) < 1e-3, "tonemap: colour ratios kept when only luminance is compressed");
        r = -0.5f; g = 3f; b = 3f;
        HdrCapture.ToneMap(ref r, ref g, ref b, 80f / 480f, 0.8f);
        Check(r == 0, "tonemap: negative (out-of-sRGB) values clamp to 0");

        // The settings location can be redirected, so previews never touch the real file.
        string redirected = Path.Combine(Path.GetTempPath(), "poe-settings-" + Guid.NewGuid() + ".ini");
        Environment.SetEnvironmentVariable("POENOTIFIER_SETTINGS", redirected);
        bool redirectOk = Settings.DefaultFile == redirected;
        Environment.SetEnvironmentVariable("POENOTIFIER_SETTINGS", null);
        Check(redirectOk && Settings.DefaultFile != redirected && Settings.DefaultFile.EndsWith(Path.Combine("PoeNotifier", "settings.ini")), "settings: file location can be redirected for previews and tests");

        // Character list: new names are added ticked (newest first); ticks the user changed are never overridden.
        var cs = new Settings();
        Check(cs.Merge(new[] { "Spacer", "adsflooter" }) && cs.IsMine("ADSFLOOTER") && cs.IsMine("Spacer"), "characters: found names are the player's (case-insensitive)");
        Check(!cs.IsMine("Stranger"), "characters: unknown names are not the player's");
        cs.SetEnabled("Spacer", false);
        Check(!cs.Merge(new[] { "spacer" }) && !cs.IsMine("Spacer"), "characters: an unticked name stays unticked after a rescan");
        Check(cs.Merge(new[] { "Newbie" }) && cs.CharacterList()[0].Name == "Newbie", "characters: a newly found character goes to the top");
        cs.SetAllEnabled(false);
        Check(!cs.IsMine("Newbie") && !cs.IsMine("adsflooter"), "characters: all can be removed at once");
        var csv = Path.GetTempFileName();
        cs.SetEnabled("adsflooter", true);
        cs.Save(csv);
        var back = Settings.Load(csv);
        File.Delete(csv);
        Check(back.IsMine("adsflooter") && !back.IsMine("Spacer") && back.CharacterList().Length == 3 && back.CharacterList()[0].Name == "Newbie", "characters: list and ticks saved and loaded");

        // Character search: every character that reached level 2, newest first, once per name (level 20+ and chat don't count).
        var scanLog = Path.GetTempFileName();
        File.WriteAllText(scanLog,
            "2026/12/09 19:30:28 1 3ef [INFO Client 1] : Oldchar (Ranger) is now level 2\r\n" +
            "2026/12/10 10:00:00 1 3ef [INFO Client 1] : Oldchar (Ranger) is now level 20\r\n" +
            "2026/12/10 11:00:00 1 3ef [INFO Client 1] #Chatter: Fake (Witch) is now level 2\r\n" +
            "2026/12/11 17:14:00 1 3ef [INFO Client 1] : adsflooter (Gemling Legionnaire) is now level 2\r\n" +
            "2026/12/12 09:00:00 1 3ef [INFO Client 1] : Oldchar (Ranger) is now level 2\r\n");
        var scan = CharacterScan.LevelTwo(scanLog);
        File.Delete(scanLog);
        Check(scan.Count == 2, "scan: two distinct characters (got " + scan.Count + ")");
        Check(scan[0].Name == "Oldchar" && scan[0].Date == "2026/12/12" && scan[1].Name == "adsflooter", "scan: newest first, a repeated name keeps its newest entry");
        Check(scan[1].Class == "Gemling Legionnaire", "scan: class with a space");
        Check(!scan.Any(c => c.Name == "Fake" || c.Name == "Chatter"), "scan: chat imitating level 2 ignored");

        Integration();
        IntegrationHotkey();
        IntegrationAsk();
        DebugEvents();
        AskWaits();
        SwitchLog();
        Console.WriteLine(fails == 0 ? "ALL PASSED" : fails + " FAILED");
        return fails == 0 ? 0 : 1;
    }

    // Fake log + local webhook listener: only the player's own level 5s and death should post, with the screenshot attached.
    static void Integration()
    {
        var log = Path.Combine(Path.GetTempPath(), "poe-log-" + Guid.NewGuid() + ".txt");
        File.WriteAllText(log,
            "old line\r\n" +
            "2026/12/01 10:00:00 1 cff [INFO Client 1] : Bob (Witch) is now level 2\r\n" +
            "2026/12/02 10:00:00 1 cff [INFO Client 1] : Muted (Witch) is now level 2\r\n");
        var bodies = new List<string>();
        var listener = StartListener(8799, bodies);

        var s = new Settings { WebhookUrl = "http://127.0.0.1:8799/", LogPath = log, LevelEvery = 5 };
        s.Merge(new[] { "Muted" }); s.SetEnabled("Muted", false);   // the player switched this one off
        var n = new Notifier(s, w => new byte[] { 0xFF, 0xD8, 0x42, 0xFF, 0xD9 }, m => Console.WriteLine("  log: " + m));
        n.Start();
        Thread.Sleep(1500);
        File.AppendAllText(log,
            "2026/12/11 20:00:00 1 cff [INFO Client 1] : Bob (Witch) is now level 4\r\n" +
            "2026/12/11 20:00:01 1 cff [INFO Client 1] : Bob (Gemling Legionnaire) is now level 5\r\n" +
            "2026/12/11 20:00:02 1 cff [INFO Client 1] : Bob has been slain.\r\n" +
            "2026/12/11 20:00:03 1 cff [INFO Client 1] : Eve (Witch) is now level 5\r\n" +
            "2026/12/11 20:00:04 1 cff [INFO Client 1] : Eve has been slain.\r\n" +
            "2026/12/11 20:00:05 1 cff [INFO Client 1] : Muted (Witch) is now level 5\r\n" +
            "2026/12/11 20:00:06 1 cff [INFO Client 1] : Newbie (Ranger) is now level 2\r\n" +
            "2026/12/11 20:00:07 1 cff [INFO Client 1] : Newbie (Ranger) is now level 5\r\n");
        for (int i = 0; i < 50 && Count(bodies) < 3; i++) Thread.Sleep(100);
        Thread.Sleep(500);   // would catch an unexpected third post
        n.Stop();
        listener.Stop();

        List<string> got; lock (bodies) got = bodies.ToList();
        Check(got.Count == 3, "integration: exactly 3 posts (got " + got.Count + ")");
        Check(got.Any(b => b.Contains("Gemling Legionnaire") && b.Contains("level **5**") && !b.Contains("screenshot.jpg")),
            "integration: level 5 posted, text only when screenshots are off");
        Check(got.Any(b => b.Contains("has been slain")), "integration: death posted");
        Check(!got.Any(b => b.Contains("level **4**") || b.Contains("old line")), "integration: level 4 and history not posted");
        Check(!got.Any(b => b.Contains("Eve")), "integration: another player's level-up and death not posted");
        Check(!got.Any(b => b.Contains("Muted")), "integration: a character the player switched off is not posted");
        Check(got.Any(b => b.Contains("Newbie") && b.Contains("level **5**")), "integration: a character first seen at level 2 while running is posted");
        Check(s.IsMine("Bob") && s.IsMine("Newbie"), "integration: characters found from the log and live");
        File.Delete(log);
    }

    // Local stand-in for the Discord webhook: records every request body and content type, answers 204.
    static HttpListener StartListener(int port, List<string> bodies)
    {
        var listener = new HttpListener();
        listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
        listener.Start();
        new Thread(() =>
        {
            try
            {
                while (true)
                {
                    var ctx = listener.GetContext();
                    var ms = new MemoryStream();
                    ctx.Request.InputStream.CopyTo(ms);
                    lock (bodies) bodies.Add(Encoding.UTF8.GetString(ms.ToArray()) + "|" + ctx.Request.ContentType);
                    ctx.Response.StatusCode = 204;
                    ctx.Response.Close();
                }
            }
            catch { }
        }) { IsBackground = true }.Start();
        return listener;
    }

    // Hotkey mode (the default): posts are text only; pressing the hotkey adds one screenshot, captioned with the latest event.
    static void IntegrationHotkey()
    {
        var log = Path.Combine(Path.GetTempPath(), "poe-log-" + Guid.NewGuid() + ".txt");
        File.WriteAllText(log, "2026/12/01 10:00:00 1 cff [INFO Client 1] : Bob (Witch) is now level 2\r\n");
        var bodies = new List<string>();
        var listener = StartListener(8798, bodies);
        var s = new Settings { WebhookUrl = "http://127.0.0.1:8798/", LogPath = log };
        int captures = 0;
        var n = new Notifier(s, q => { captures++; return new byte[] { 0xFF, 0xD8, 0x42, 0xFF, 0xD9 }; }, m => { });
        n.Start();
        Thread.Sleep(1500);
        File.AppendAllText(log, "2026/12/11 20:00:01 1 cff [INFO Client 1] : Bob (Witch) is now level 5\r\n");
        for (int i = 0; i < 50 && Count(bodies) < 1; i++) Thread.Sleep(100);
        Thread.Sleep(300);
        Check(Count(bodies) == 1 && captures == 0, "hotkey mode: an event posts text only and takes no screenshot");
        n.PostScreenshot();
        Thread.Sleep(500);
        n.Stop();
        listener.Stop();
        List<string> got; lock (bodies) got = bodies.ToList();
        Check(got.Count == 2 && captures == 1, "hotkey mode: one key press posts exactly one screenshot (posts " + got.Count + ", captures " + captures + ")");
        Check(got.Count == 2 && got[1].Contains("multipart/form-data") && got[1].Contains("screenshot.jpg") && got[1].Contains("Bob"), "hotkey mode: screenshot is captioned with the latest event");
        File.Delete(log);
    }

    // "Ask before each post": nothing goes out until the Yes/No answer; yes attaches a screenshot to that post.
    static void IntegrationAsk()
    {
        var log = Path.Combine(Path.GetTempPath(), "poe-log-" + Guid.NewGuid() + ".txt");
        File.WriteAllText(log, "2026/12/01 10:00:00 1 cff [INFO Client 1] : Bob (Witch) is now level 2\r\n");
        var bodies = new List<string>();
        var listener = StartListener(8797, bodies);
        var s = new Settings { WebhookUrl = "http://127.0.0.1:8797/", LogPath = log, LevelEvery = 5, AskScreenshot = true };
        int captures = 0, asked = 0;
        var n = new Notifier(s, q => { captures++; return new byte[] { 0xFF, 0xD8, 0x42, 0xFF, 0xD9 }; }, m => { });
        // with screenshot for level 5, skip for level 10, text only for level 15
        n.AskScreenshot = msg => { asked++; return msg.Contains("level **5**") ? PostChoice.WithScreenshot : msg.Contains("level **15**") ? PostChoice.TextOnly : PostChoice.Skip; };
        n.Start();
        Thread.Sleep(1500);
        File.AppendAllText(log, "2026/12/11 20:00:01 1 cff [INFO Client 1] : Bob (Witch) is now level 5\r\n");
        for (int i = 0; i < 50 && Count(bodies) < 1; i++) Thread.Sleep(100);
        File.AppendAllText(log, "2026/12/11 20:00:02 1 cff [INFO Client 1] : Bob (Witch) is now level 10\r\n");
        Thread.Sleep(600);
        File.AppendAllText(log, "2026/12/11 20:00:03 1 cff [INFO Client 1] : Bob (Witch) is now level 15\r\n");
        for (int i = 0; i < 50 && Count(bodies) < 2; i++) Thread.Sleep(100);
        Thread.Sleep(1500);   // time for the unwanted level 10 post to show up if it were sent
        n.Stop();
        listener.Stop();
        List<string> got; lock (bodies) got = bodies.ToList();
        Check(got.Count == 2 && asked == 3 && captures == 1, "ask mode: asked three times, one screenshot, two posts (posts " + got.Count + ", asked " + asked + ", captures " + captures + ")");
        Check(got.Any(b => b.Contains("level **5**") && b.Contains("screenshot.jpg")) && got.Any(b => b.Contains("level **15**") && !b.Contains("screenshot.jpg")) && !got.Any(b => b.Contains("level **10**")),
            "ask mode: with screenshot attaches it, text only doesn't, skip posts nothing at all");
        File.Delete(log);
    }

    // While the question is unanswered nothing is captured or sent.
    static void AskWaits()
    {
        var bodies = new List<string>();
        var listener = StartListener(8795, bodies);
        var s = new Settings { WebhookUrl = "http://127.0.0.1:8795/", LevelEvery = 5, AskScreenshot = true };
        int captures = 0;
        var answer = new ManualResetEvent(false);
        var n = new Notifier(s, q => { captures++; return new byte[] { 0xFF, 0xD8, 0x42, 0xFF, 0xD9 }; }, m => { });
        n.AskScreenshot = msg => { answer.WaitOne(); return PostChoice.WithScreenshot; };
        n.Debug(false);
        Thread.Sleep(1200);   // the user has not answered yet
        int postsWhileWaiting = Count(bodies), capturesWhileWaiting = captures;
        answer.Set();
        for (int i = 0; i < 50 && Count(bodies) < 1; i++) Thread.Sleep(100);
        Thread.Sleep(200);
        listener.Stop();
        Check(postsWhileWaiting == 0 && capturesWhileWaiting == 0, "ask waits: nothing is sent or captured until answered (posts " + postsWhileWaiting + ", captures " + capturesWhileWaiting + ")");
        Check(Count(bodies) == 1 && captures == 1 && bodies.Any(b => b.Contains("screenshot.jpg")), "ask waits: yes then captures once and sends one post with the screenshot (posts " + Count(bodies) + ", captures " + captures + ")");
    }

    // Switching to another log while running (PoE 2 -> PoE 1) must not replay that log's history as new events.
    static void SwitchLog()
    {
        var a = Path.Combine(Path.GetTempPath(), "poe-log-" + Guid.NewGuid() + ".txt");
        var b = Path.Combine(Path.GetTempPath(), "poe-log-" + Guid.NewGuid() + ".txt");
        // the first log is the longer one, like the PoE 2 log against the PoE 1 log
        File.WriteAllText(a, "2026/12/01 10:00:00 1 cff [INFO Client 1] : Bob (Witch) is now level 2\r\n" + string.Concat(Enumerable.Repeat("2026/12/01 10:00:01 1 cff [INFO Client 1] : filler line to make this file long\r\n", 200)));
        File.WriteAllText(b, "2026/11/01 10:00:00 1 cff [INFO Client 1] : Bob (Ranger) is now level 5\r\n2026/11/01 10:05:00 1 cff [INFO Client 1] : Bob has been slain.\r\n");
        var bodies = new List<string>();
        var listener = StartListener(8793, bodies);
        var s = new Settings { WebhookUrl = "http://127.0.0.1:8793/", LogPath = a, LevelEvery = 5, SendDeaths = true };
        var n = new Notifier(s, null, m => { });
        n.Start();
        Thread.Sleep(1500);
        s.LogPath = b;   // what pressing the "PoE 1" button does
        Thread.Sleep(2500);
        int afterSwitch = Count(bodies);
        File.AppendAllText(b, "2026/12/11 20:00:00 1 cff [INFO Client 1] : Bob (Ranger) is now level 10\r\n");
        for (int i = 0; i < 50 && Count(bodies) < 1; i++) Thread.Sleep(100);
        Thread.Sleep(500);
        n.Stop();
        listener.Stop();
        Check(afterSwitch == 0, "switch log: the new log's history is not replayed (posts after switching: " + afterSwitch + ")");
        List<string> got; lock (bodies) got = bodies.ToList();
        Check(got.Count == 1 && got[0].Contains("level **10**"), "switch log: only new lines in the new log post (posts " + got.Count + ")");
        File.Delete(a); File.Delete(b);
    }

    // The debug buttons post marked, made-up events without touching the character list.
    static void DebugEvents()
    {
        var bodies = new List<string>();
        var listener = StartListener(8796, bodies);
        var s = new Settings { WebhookUrl = "http://127.0.0.1:8796/", LevelEvery = 5, SendDeaths = false };
        var n = new Notifier(s, null, m => { });
        n.Debug(false);
        n.Debug(true);   // deaths are off: nothing posted
        s.SendDeaths = true;
        n.Debug(true);
        Thread.Sleep(700);
        listener.Stop();
        List<string> got; lock (bodies) got = bodies.ToList();
        Check(got.Count == 2 && got.All(b => b.Contains("[debug]")) && got.Any(b => b.Contains("level **50**")) && got.Any(b => b.Contains("has been slain")), "debug: fake level-up and death post, marked [debug] (posts " + got.Count + ")");
        Check(s.CharacterList().Count() == 0, "debug: fake events do not add characters");
    }

    static int Count(List<string> l) { lock (l) return l.Count; }
}
