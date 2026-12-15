using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PoeNotifier
{
    // Stored as key=value lines in %APPDATA%\PoeNotifier\settings.ini (webhook URL is plain text).
    public class Settings
    {
        public string WebhookUrl = "";
        public string LogPath = "";
        public int LevelEvery = 1;        // post a level-up only when level % LevelEvery == 0
        public bool SendDeaths = true;
        // Screenshots happen only when the user acts (GGG: the screen may be read "once per manual key press"):
        public bool HotkeyOn = true;                  // press Hotkey in the game to post a screenshot on demand
        public string Hotkey = "Ctrl+Shift+F9";
        public bool AskScreenshot = false;            // before each post, ask Yes/No whether to attach a screenshot

        // Characters found in the log (they reach level 2) that the user has not switched off. Only ticked ones post.
        public class Character { public string Name; public bool Enabled; }
        readonly object charGate = new object();
        readonly List<Character> characters = new List<Character>();

        public Character[] CharacterList()
        {
            lock (charGate) return characters.Select(c => new Character { Name = c.Name, Enabled = c.Enabled }).ToArray();
        }

        // Adds names not seen before (ticked, newest first). Existing names keep their tick. True if anything was added.
        public bool Merge(IEnumerable<string> names)
        {
            lock (charGate)
            {
                var fresh = names.Distinct(StringComparer.OrdinalIgnoreCase)
                    .Where(n => !characters.Any(c => string.Equals(c.Name, n, StringComparison.OrdinalIgnoreCase)))
                    .Select(n => new Character { Name = n, Enabled = true }).ToList();
                characters.InsertRange(0, fresh);
                return fresh.Count > 0;
            }
        }

        public bool IsMine(string name)
        {
            lock (charGate) return characters.Any(c => c.Enabled && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        public void SetEnabled(string name, bool on)
        {
            lock (charGate) foreach (var c in characters) if (string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)) c.Enabled = on;
        }

        public void SetAllEnabled(bool on) { lock (charGate) foreach (var c in characters) c.Enabled = on; }

        // POENOTIFIER_SETTINGS points the app at a different settings file, so tests and screenshots can run the real
        // window without reading or overwriting the user's own settings (which include the webhook URL).
        public static string DefaultFile
        {
            get
            {
                string custom = Environment.GetEnvironmentVariable("POENOTIFIER_SETTINGS");
                if (!string.IsNullOrEmpty(custom)) return custom;
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PoeNotifier", "settings.ini");
            }
        }

        public static Settings Load(string file)
        {
            var s = new Settings();
            if (!File.Exists(file)) return s;
            foreach (var line in File.ReadAllLines(file))
            {
                int i = line.IndexOf('=');
                if (i < 0) continue;
                string k = line.Substring(0, i).Trim(), v = line.Substring(i + 1).Trim();
                switch (k)
                {
                    case "WebhookUrl": s.WebhookUrl = v; break;
                    case "LogPath": s.LogPath = v; break;
                    case "LevelEvery": int n; if (int.TryParse(v, out n) && n >= 1) s.LevelEvery = n; break;
                    case "SendDeaths": s.SendDeaths = v == "1"; break;
                    case "AskScreenshot": s.AskScreenshot = v == "1"; break;
                    case "HotkeyOn": s.HotkeyOn = v == "1"; break;
                    case "Hotkey": if (v.Length > 0) s.Hotkey = v; break;
                    case "Characters":
                        foreach (var item in v.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            int c = item.LastIndexOf(':');
                            if (c > 0) s.characters.Add(new Character { Name = item.Substring(0, c).Trim(), Enabled = item.Substring(c + 1).Trim() == "1" });
                        }
                        break;
                }
            }
            return s;
        }

        public void Save(string file)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllLines(file, new[]
            {
                "WebhookUrl=" + WebhookUrl,
                "LogPath=" + LogPath,
                "LevelEvery=" + LevelEvery,
                "SendDeaths=" + (SendDeaths ? "1" : "0"),
                "AskScreenshot=" + (AskScreenshot ? "1" : "0"),
                "HotkeyOn=" + (HotkeyOn ? "1" : "0"),
                "Hotkey=" + Hotkey,
                "Characters=" + string.Join(",", CharacterList().Select(c => c.Name + ":" + (c.Enabled ? "1" : "0"))),
            });
        }
    }
}
