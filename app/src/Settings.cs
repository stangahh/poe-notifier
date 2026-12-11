using System;
using System.IO;

namespace PoeNotifier
{
    // Stored as key=value lines in %APPDATA%\PoeNotifier\settings.ini (webhook URL is plain text).
    public class Settings
    {
        public string WebhookUrl = "";
        public string LogPath = "";
        public int LevelEvery = 1;        // post a level-up only when level % LevelEvery == 0
        public bool SendDeaths = true;
        public bool Screenshot = true;
        public bool HdrFix = true;        // Windows HDR is on: correct the washed-out look of HDR captures

        public static string DefaultFile
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PoeNotifier", "settings.ini"); }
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
                    case "Screenshot": s.Screenshot = v == "1"; break;
                    case "HdrFix": s.HdrFix = v == "1"; break;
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
                "Screenshot=" + (Screenshot ? "1" : "0"),
                "HdrFix=" + (HdrFix ? "1" : "0"),
            });
        }
    }
}
