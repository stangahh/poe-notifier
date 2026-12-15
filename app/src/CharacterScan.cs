using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace PoeNotifier
{
    public class FoundCharacter
    {
        public string Name, Class, Date;   // Date: when the log first saw it reach level 2 (yyyy/MM/dd)
    }

    public static class CharacterScan
    {
        // Every character that reached level 2 in the log, newest first (one entry per name). A new character's
        // level 2 comes within minutes of creating it, so this finds the characters the player has made.
        // It can also list another player who happened to be seen at level 2, so the user picks which are theirs.
        public static List<FoundCharacter> LevelTwo(string path)
        {
            var seen = new Dictionary<string, FoundCharacter>(StringComparer.OrdinalIgnoreCase);
            var all = new List<FoundCharacter>();
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var r = new StreamReader(fs, Encoding.UTF8, false, 1 << 20))
            {
                string line;
                while ((line = r.ReadLine()) != null)
                {
                    if (line.IndexOf(" is now level 2", StringComparison.Ordinal) < 0) continue;   // cheap check before the regex
                    var ev = LogParser.Parse(line);
                    if (ev == null || ev.Kind != EventKind.LevelUp || ev.Level != 2) continue;
                    var c = new FoundCharacter { Name = ev.Name, Class = ev.Class, Date = line.Length >= 10 ? line.Substring(0, 10) : "" };
                    all.Add(c);
                }
            }
            all.Reverse();
            var result = new List<FoundCharacter>();
            foreach (var c in all)
                if (!seen.ContainsKey(c.Name)) { seen[c.Name] = c; result.Add(c); }
            return result;
        }
    }
}
