using System.Text.RegularExpressions;

namespace PoeNotifier
{
    public enum EventKind { LevelUp, Death }

    public class LogEvent
    {
        public EventKind Kind;
        public string Name;
        public string Class;   // level-ups only
        public int Level;      // level-ups only
    }

    public static class LogParser
    {
        // Anchored on "] : " so chat lines ("] #Name: ...") can't match.
        // Class can contain spaces in PoE2 ("Gemling Legionnaire"); lines end in CRLF.
        static readonly Regex LevelUp = new Regex(@"\[INFO Client \d+\] : (\S+) \(([^)]+)\) is now level (\d+)\s*$");
        static readonly Regex Death = new Regex(@"\[INFO Client \d+\] : (\S+) has been slain\.\s*$");

        public static LogEvent Parse(string line)
        {
            var m = LevelUp.Match(line);
            if (m.Success)
                return new LogEvent { Kind = EventKind.LevelUp, Name = m.Groups[1].Value, Class = m.Groups[2].Value, Level = int.Parse(m.Groups[3].Value) };
            m = Death.Match(line);
            if (m.Success)
                return new LogEvent { Kind = EventKind.Death, Name = m.Groups[1].Value };
            return null;
        }
    }
}
