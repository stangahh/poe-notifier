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
        var saved = new Settings { WebhookUrl = "https://x/y", LogPath = "D:\\a b\\Client.txt", LevelEvery = 5, SendDeaths = false, Screenshot = false, Gamma = 1.4 };
        saved.Save(tmp);
        var loaded = Settings.Load(tmp);
        Check(loaded.WebhookUrl == "https://x/y" && loaded.LogPath == "D:\\a b\\Client.txt" && loaded.LevelEvery == 5
              && !loaded.SendDeaths && !loaded.Screenshot && loaded.Gamma == 1.4, "settings round-trip");
        File.Delete(tmp);

        Integration();
        Console.WriteLine(fails == 0 ? "ALL PASSED" : fails + " FAILED");
        return fails == 0 ? 0 : 1;
    }

    // Fake log + local webhook listener: only level 5 and the death should post, with the screenshot attached.
    static void Integration()
    {
        var log = Path.Combine(Path.GetTempPath(), "poe-log-" + Guid.NewGuid() + ".txt");
        File.WriteAllText(log, "old line\r\n");
        var bodies = new List<string>();
        var listener = new HttpListener();
        listener.Prefixes.Add("http://127.0.0.1:8799/");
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

        var s = new Settings { WebhookUrl = "http://127.0.0.1:8799/", LogPath = log, LevelEvery = 5, Screenshot = true };
        var n = new Notifier(s, w => new byte[] { 0xFF, 0xD8, 0x42, 0xFF, 0xD9 }, m => Console.WriteLine("  log: " + m));
        n.Start();
        Thread.Sleep(1500);
        File.AppendAllText(log,
            "2026/12/11 20:00:00 1 cff [INFO Client 1] : Bob (Witch) is now level 4\r\n" +
            "2026/12/11 20:00:01 1 cff [INFO Client 1] : Bob (Gemling Legionnaire) is now level 5\r\n" +
            "2026/12/11 20:00:02 1 cff [INFO Client 1] : Bob has been slain.\r\n");
        for (int i = 0; i < 50 && Count(bodies) < 2; i++) Thread.Sleep(100);
        Thread.Sleep(500);   // would catch an unexpected third post
        n.Stop();
        listener.Stop();

        List<string> got; lock (bodies) got = bodies.ToList();
        Check(got.Count == 2, "integration: exactly 2 posts (got " + got.Count + ")");
        Check(got.Any(b => b.Contains("Gemling Legionnaire") && b.Contains("level **5**") && b.Contains("multipart/form-data") && b.Contains("screenshot.jpg")),
            "integration: level 5 posted with screenshot attached");
        Check(got.Any(b => b.Contains("has been slain")), "integration: death posted");
        Check(!got.Any(b => b.Contains("level **4**") || b.Contains("old line")), "integration: level 4 and history not posted");
        File.Delete(log);
    }

    static int Count(List<string> l) { lock (l) return l.Count; }
}
