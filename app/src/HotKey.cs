using System;
using System.Windows.Forms;

namespace PoeNotifier
{
    // The screenshot hotkey is stored as text such as "Ctrl+Shift+F9".
    public static class HotKey
    {
        public const string Default = "Ctrl+Shift+F9";

        // Text for a key press the user made while choosing a hotkey; null if it is only a modifier or has no Ctrl/Alt/Shift.
        public static string Format(Keys key, bool ctrl, bool shift, bool alt)
        {
            if (key == Keys.ControlKey || key == Keys.ShiftKey || key == Keys.Menu || key == Keys.LWin || key == Keys.RWin || key == Keys.None) return null;
            if (!ctrl && !shift && !alt) return null;
            string name = key >= Keys.D0 && key <= Keys.D9 ? ((int)key - (int)Keys.D0).ToString() : key.ToString();
            return (ctrl ? "Ctrl+" : "") + (alt ? "Alt+" : "") + (shift ? "Shift+" : "") + name;
        }

        // modifiers use RegisterHotKey's bits: Alt 1, Ctrl 2, Shift 4.
        public static bool TryParse(string text, out uint modifiers, out uint vk)
        {
            modifiers = 0; vk = 0;
            if (string.IsNullOrEmpty(text)) return false;
            var parts = text.Split('+');
            for (int i = 0; i < parts.Length - 1; i++)
            {
                switch (parts[i].Trim().ToLowerInvariant())
                {
                    case "ctrl": modifiers |= 2; break;
                    case "alt": modifiers |= 1; break;
                    case "shift": modifiers |= 4; break;
                    default: return false;
                }
            }
            string k = parts[parts.Length - 1].Trim();
            Keys key;
            if (k.Length == 1 && char.IsDigit(k[0])) k = "D" + k;
            if (modifiers == 0 || !Enum.TryParse(k, true, out key) || key == Keys.None) return false;
            vk = (uint)key;
            return true;
        }
    }
}
