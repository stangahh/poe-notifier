using System;
using System.Linq;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PoeNotifier
{
    public class MainForm : Form
    {
        readonly Settings s = Settings.Load(Settings.DefaultFile);
        readonly Notifier notifier;
        readonly NotifyIcon tray = new NotifyIcon();
        readonly Button toggle = new Button();
        readonly ToolStripMenuItem trayToggle = new ToolStripMenuItem();
        readonly Label status = new Label();
        readonly TextBox webhook = new TextBox(), logPath = new TextBox(), activity = new TextBox();
        readonly FlowLayoutPanel chips = new FlowLayoutPanel();
        readonly Label charCount = new Label();
        Panel charRule;   // the divider after the "MY CHARACTERS" heading; stops short of the count and All/None
        readonly ToolTip tips = new ToolTip();
        bool populating;
        readonly NumericUpDown every = new NumericUpDown();
        readonly CheckBox deaths = new CheckBox();
        readonly CheckBox askShot = new CheckBox(), hotkeyOn = new CheckBox();
        readonly TextBox hotkeyBox = new TextBox();
        readonly Label shotNote = new Label();
        readonly object askGate = new object();   // one Yes/No prompt at a time
        const int HotkeyId = 1;
        static readonly int[] LevelPresets = { 1, 2, 5 };
        readonly CheckBox[] levelChips = new CheckBox[3];
        bool syncingChips;
        bool exiting, loading = true;

        static readonly Color Bg = Color.FromArgb(30, 30, 30), Field = Color.FromArgb(45, 45, 45),
            Fg = Color.FromArgb(230, 230, 230), Edge = Color.FromArgb(70, 70, 70), OnGreen = Color.FromArgb(46, 125, 50),
            Muted = Color.FromArgb(140, 140, 140), Accent = Color.FromArgb(76, 175, 80);

        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint modifiers, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string idList);

        public MainForm()
        {
            notifier = new Notifier(s, q => Screenshot.Capture(q, Log), Log);
            notifier.AskScreenshot = AskScreenshot;

            var v = typeof(MainForm).Assembly.GetName().Version;
            Text = "PoE Notifier " + (v.Major + v.Minor + v.Build == 0 ? "(dev build)" : "v" + v.ToString(3));
            ClientSize = new Size(560, 632);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;

            toggle.SetBounds(20, 16, 520, 48);
            toggle.Font = new Font(Font.FontFamily, 13, FontStyle.Bold);
            toggle.Click += (o, e) => Toggle();

            status.SetBounds(20, 70, 520, 18);
            status.ForeColor = Muted; status.Tag = "keep";

            Section("DISCORD", 20, 100);
            Frame(webhook, 20, 120, 418, 28);
            var test = Btn("Send test", 446, 120, 94, SendTest);

            Section("GAME LOG", 20, 162);
            Frame(logPath, 20, 182, 328, 28);
            var poe2 = Btn("PoE 2", 356, 182, 56, () => AutoFind("Path of Exile 2"));
            var poe1 = Btn("PoE 1", 416, 182, 56, () => AutoFind("Path of Exile"));
            var browse = Btn("Browse", 476, 182, 64, Browse);
            tips.SetToolTip(poe2, "Find the Path of Exile 2 Client.txt automatically");
            tips.SetToolTip(poe1, "Find the Path of Exile 1 Client.txt automatically");

            charRule = Section("MY CHARACTERS", 20, 224);
            charCount.AutoSize = true; charCount.ForeColor = Muted; charCount.Tag = "keep";
            var all = Btn("All", 416, 218, 56, () => SetAllCharacters(true));
            var none = Btn("None", 476, 218, 64, () => SetAllCharacters(false));
            all.Height = none.Height = 22; all.Font = none.Font = new Font(Font.FontFamily, 8);
            tips.SetToolTip(all, "Post for every character found");
            tips.SetToolTip(none, "Post for none of them");
            var chipFrame = new Panel { Bounds = new Rectangle(20, 246, 520, 110), Padding = new Padding(1), BackColor = Edge, Tag = "keep" };
            chips.Dock = DockStyle.Fill; chips.AutoScroll = true; chips.WrapContents = true; chips.FlowDirection = FlowDirection.LeftToRight;
            chips.Padding = new Padding(8, 8, 2, 2); chips.BackColor = Field; chips.Tag = "keep";
            chipFrame.Controls.Add(chips);
            tips.SetToolTip(chips, "Found automatically when a character reaches level 2. Click a name to turn it off or on.");

            Section("POSTING", 20, 368);
            Label("Level-ups every", 20, 398);
            for (int i = 0; i < LevelPresets.Length; i++)
            {
                int n = LevelPresets[i];
                var c = levelChips[i] = new CheckBox
                {
                    Text = n.ToString(), Appearance = Appearance.Button, AutoSize = false, FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false,
                    Cursor = Cursors.Hand, Tag = "keep", Font = new Font(Font.FontFamily, 8.5f), TextAlign = ContentAlignment.MiddleCenter
                };
                c.FlatAppearance.BorderColor = Edge;
                c.SetBounds(122 + i * 38, 395, 32, 24);
                c.CheckedChanged += (o, e) => { if (!syncingChips) every.Value = n; SyncLevelChips(); };   // clicking the lit chip can't turn it off
                tips.SetToolTip(c, n == 1 ? "Post every level" : n == 2 ? "Post every 2nd level" : "Post every 5th level: 5, 10, 15...");
            }
            Label("Custom:", 240, 398);
            every.SetBounds(296, 395, 54, 24);
            every.Minimum = 1; every.Maximum = 100;
            Label("level(s)", 358, 398);
            tips.SetToolTip(every, "1 = every level, 5 = levels 5, 10, 15...");
            deaths.Text = "Deaths";
            deaths.SetBounds(450, 396, 80, 24);

            Label("Screenshots", 20, 430);
            askShot.Text = "Ask me before each post (with screenshot, text only, or skip)";
            askShot.AutoSize = true; askShot.Location = new Point(100, 426);
            tips.SetToolTip(askShot, "Before each post, a small Yes/No prompt appears at the bottom of the screen (it doesn't take focus from the game). The post waits up to 30 seconds for your answer: post it with a screenshot, as text only, or skip it. No answer skips it");
            hotkeyOn.Text = "On demand:";
            hotkeyOn.AutoSize = true; hotkeyOn.Location = new Point(100, 456);
            tips.SetToolTip(hotkeyOn, "Press the hotkey in the game to post a screenshot (captioned with your latest event, if recent). Works while the notifier is ON");
            Frame(hotkeyBox, 100 + hotkeyOn.PreferredSize.Width + 12, 454, 150, 28);
            hotkeyBox.ReadOnly = true; hotkeyBox.TextAlign = HorizontalAlignment.Center; hotkeyBox.Cursor = Cursors.Hand;
            tips.SetToolTip(hotkeyBox, "Click here, then press the new key combination (with Ctrl, Alt or Shift). Esc cancels");
            hotkeyBox.KeyDown += (o, e) =>
            {
                e.Handled = e.SuppressKeyPress = true;
                if (e.KeyCode == Keys.Escape) { hotkeyBox.Text = s.Hotkey; ActiveControl = null; return; }
                string text = HotKey.Format(e.KeyCode, e.Control, e.Shift, e.Alt);
                if (text != null) { hotkeyBox.Text = text; ActiveControl = null; }
            };
            shotNote.SetBounds(20, 488, 520, 32); shotNote.Font = new Font(Font.FontFamily, 8); shotNote.Tag = "keep";

            Section("ACTIVITY", 20, 526);
            Frame(activity, 20, 546, 520, 56);
            activity.Multiline = true; activity.ReadOnly = true; activity.ScrollBars = ScrollBars.Vertical;

            var notice = new Label { Text = "This product isn't affiliated with or endorsed by Grinding Gear Games in any way.", AutoSize = false, Tag = "keep", ForeColor = Muted };
            notice.SetBounds(20, 610, 520, 16); notice.Font = new Font(Font.FontFamily, 7.5f);

            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--debug") >= 0)   // run PoeNotifier.exe --debug
            {
                var fakeLevel = new Button { Text = "Fake level-up", Tag = "debug" }; fakeLevel.SetBounds(372, 452, 78, 26);
                var fakeDeath = new Button { Text = "Fake death", Tag = "debug" }; fakeDeath.SetBounds(456, 452, 76, 26);
                fakeLevel.Click += (o, e) => notifier.Debug(false);
                fakeDeath.Click += (o, e) => notifier.Debug(true);
                tips.SetToolTip(fakeLevel, "Debug: post a made-up level-up, the same way a real one would be (shows the screenshot prompt in Ask mode)");
                tips.SetToolTip(fakeDeath, "Debug: post a made-up death (needs Deaths ticked)");
                Controls.AddRange(new Control[] { fakeLevel, fakeDeath });
            }
            Controls.AddRange(new Control[] { toggle, status, test, poe2, poe1, browse, all, none, charCount, chipFrame, levelChips[0], levelChips[1], levelChips[2], every, deaths, askShot, hotkeyOn, shotNote, notice });

            webhook.Text = s.WebhookUrl; logPath.Text = s.LogPath;
            every.Value = Math.Max(1, Math.Min(100, s.LevelEvery));
            SyncLevelChips();
            deaths.Checked = s.SendDeaths; askShot.Checked = s.AskScreenshot; hotkeyOn.Checked = s.HotkeyOn; hotkeyBox.Text = s.Hotkey; UpdateShotNote();
            if (logPath.Text == "") AutoFind("Path of Exile 2");
            loading = false;
            ShowCharacters();
            FindCharacters();
            notifier.CharactersChanged = () =>
            {
                try { BeginInvoke(new Action(() => { ShowCharacters(); SaveSettings(); })); }
                catch (ObjectDisposedException) { }
            };

            EventHandler changed = (o, e) => { ReadControls(); };
            webhook.TextChanged += changed; logPath.TextChanged += changed; every.ValueChanged += changed; every.ValueChanged += (o, e) => SyncLevelChips();
            deaths.CheckedChanged += changed; askShot.CheckedChanged += changed; hotkeyOn.CheckedChanged += changed; hotkeyBox.TextChanged += changed;

            logPath.TextChanged += (o, e) => { if (!loading) FindCharacters(); };

            tray.Icon = SystemIcons.Application;
            tray.Text = "PoE Notifier";
            var menu = new ContextMenuStrip();
            menu.Items.Add("Open", null, (o, e) => ShowWindow());
            trayToggle.Click += (o, e) => Toggle();
            menu.Items.Add(trayToggle);
            menu.Items.Add("Exit", null, (o, e) => { exiting = true; Close(); });
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += (o, e) => ShowWindow();
            tray.Visible = true;

            ApplyDark(this);
            Refresh_();
        }

        // Dark colours for every control; dark scrollbars/spinners via the DarkMode_Explorer visual style.
        static void ApplyDark(Control c)
        {
            if (!(c.Tag is string && (string)c.Tag == "keep"))   // "keep" = styled by hand
            {
                c.BackColor = c is TextBoxBase || c is NumericUpDown || c is Button || c is ComboBox ? Field : Bg;
                c.ForeColor = Fg;
            }
            var b = c as Button;
            if (b != null) { b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = Edge; b.UseVisualStyleBackColor = false; }
            c.HandleCreated += (o, e) => SetWindowTheme(c.Handle, "DarkMode_Explorer", null);
            foreach (Control child in c.Controls) ApplyDark(child);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int on = 1;   // dark title bar (Windows 10 1903+ / 11); attribute 20, or 19 on older builds
            if (DwmSetWindowAttribute(Handle, 20, ref on, 4) != 0) DwmSetWindowAttribute(Handle, 19, ref on, 4);
            ApplyHotkey();
        }

        void Label(string text, int x, int y)
        {
            Controls.Add(new Label { Text = text, AutoSize = true, Location = new Point(x, y) });
        }

        // Small grey caps heading with a hairline running to the right edge.
        Panel Section(string text, int x, int y)
        {
            var l = new Label { Text = text, AutoSize = true, Location = new Point(x, y), ForeColor = Muted, Tag = "keep" };
            l.Font = new Font(Font.FontFamily, 7.5f, FontStyle.Bold);
            Controls.Add(l);
            int w = TextRenderer.MeasureText(text, l.Font).Width;
            var rule = new Panel { Bounds = new Rectangle(x + w + 6, y + 7, 540 - (x + w + 6), 1), BackColor = Edge, Tag = "keep" };
            Controls.Add(rule);
            return rule;
        }

        // A text box inside a slim 1px frame (brightens when focused) instead of the heavy default border.
        void Frame(TextBox t, int x, int y, int w, int h)
        {
            var p = new Panel { Bounds = new Rectangle(x, y, w, h), BackColor = Field, Padding = new Padding(8, 5, 8, 3), Tag = "keep" };
            t.BorderStyle = BorderStyle.None; t.BackColor = Field;
            if (t.Multiline) { t.Dock = DockStyle.Fill; p.Padding = new Padding(8, 6, 4, 4); } else t.Dock = DockStyle.Fill;
            p.Controls.Add(t);
            p.Paint += (o, e) => { using (var pen = new Pen(t.Focused ? Accent : Edge)) e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1); };
            t.Enter += (o, e) => p.Invalidate(); t.Leave += (o, e) => p.Invalidate();
            Controls.Add(p);
        }
        void Frame(TextBox t, int x, int y, int w) { Frame(t, x, y, w, 28); }

        // One character: a small pill. Green = posts, grey and struck through = excluded. Click toggles.
        CheckBox Chip(Settings.Character c)
        {
            var chip = new CheckBox
            {
                Text = c.Name, Appearance = Appearance.Button, AutoSize = false, UseMnemonic = false, Checked = c.Enabled,
                FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, Margin = new Padding(0, 0, 6, 6), Padding = new Padding(3, 1, 3, 1),
                UseVisualStyleBackColor = false, Tag = "keep", Font = new Font(Font.FontFamily, 8.5f)
            };
            chip.Size = new Size(TextRenderer.MeasureText(c.Name, chip.Font, new Size(int.MaxValue, 24), TextFormatFlags.NoPadding).Width + 14, 24);
            chip.FlatAppearance.BorderColor = Edge;
            chip.FlatAppearance.CheckedBackColor = OnGreen;
            StyleChip(chip);
            string name = c.Name;
            chip.CheckedChanged += (o, e) =>
            {
                StyleChip(chip);
                if (populating || loading) return;
                s.SetEnabled(name, chip.Checked);
                SaveSettings();
                UpdateCharacterCount();
            };
            return chip;
        }

        void StyleChip(CheckBox chip)
        {
            chip.BackColor = chip.Checked ? OnGreen : Field;
            chip.ForeColor = chip.Checked ? Color.White : Muted;
            chip.Font = new Font(chip.Font, chip.Checked ? FontStyle.Regular : FontStyle.Strikeout);
        }

        void UpdateCharacterCount()
        {
            var list = s.CharacterList();
            charCount.Text = list.Length == 0 ? "none found yet" : list.Count(c => c.Enabled) + " of " + list.Length + " on";
            charCount.Location = new Point(408 - charCount.PreferredWidth, 223);   // right-aligned against the All button
            charRule.Width = Math.Max(0, charCount.Left - 8 - charRule.Left);
        }

        Button Btn(string text, int x, int y, int w, Action click)
        {
            var b = new Button { Text = text };
            b.SetBounds(x, y, w, 28);
            b.Click += (o, e) => click();
            return b;
        }

        void ReadControls()
        {
            if (loading) return;
            s.WebhookUrl = webhook.Text.Trim();
            s.LogPath = logPath.Text.Trim();
            s.LevelEvery = (int)every.Value;
            s.SendDeaths = deaths.Checked;
            s.AskScreenshot = askShot.Checked; s.HotkeyOn = hotkeyOn.Checked; s.Hotkey = hotkeyBox.Text;
            UpdateShotNote();
            ApplyHotkey();
            SaveSettings();
        }

        void SaveSettings()
        {
            try { s.Save(Settings.DefaultFile); } catch (Exception e) { Log("could not save settings: " + e.Message); }
        }

        void Toggle()
        {
            if (notifier.Running) { notifier.Stop(); Refresh_(); return; }
            ReadControls();
            Uri u;
            if (!Uri.TryCreate(s.WebhookUrl, UriKind.Absolute, out u) || !(u.Scheme == "https" || u.Scheme == "http"))
            { MessageBox.Show("Enter a valid webhook URL first."); return; }
            if (!File.Exists(s.LogPath))
            { MessageBox.Show("Client.txt not found. Use Find or Browse to point at it."); return; }
            try { notifier.Start(); }
            catch (Exception e) { MessageBox.Show("Could not start: " + e.Message); }
            Refresh_();
        }

        // A preset chip is lit when the number matches it; any other number leaves them all off (that's "custom").
        void SyncLevelChips()
        {
            if (syncingChips) return;
            syncingChips = true;
            for (int i = 0; i < levelChips.Length; i++)
            {
                var c = levelChips[i];
                c.Checked = (int)every.Value == LevelPresets[i];
                c.FlatAppearance.CheckedBackColor = OnGreen;
                c.BackColor = c.Checked ? OnGreen : Field;
                c.ForeColor = c.Checked ? Color.White : Muted;
            }
            syncingChips = false;
        }

        void UpdateShotNote()
        {
            shotNote.ForeColor = Muted;
            shotNote.Text = "Screenshots are only taken when you act: the hotkey, or With screenshot on the prompt. GGG's rules allow reading the screen once per manual key press.";
        }

        // Shown before a post in "ask" mode. Blocks the calling (background) thread until the user answers or it times out.
        PostChoice AskScreenshot(string msg)
        {
            lock (askGate)
            {
                var choice = PostChoice.Skip;
                var done = new System.Threading.ManualResetEvent(false);
                try
                {
                    BeginInvoke(new Action(() => new ShotPrompt(System.Text.RegularExpressions.Regex.Replace(msg.Replace("**", ""), @"[\uD800-\uDFFF]+\s*", ""), r => { choice = r; done.Set(); }).Show()));
                }
                catch (InvalidOperationException) { return PostChoice.Skip; }   // window already closed
                done.WaitOne(TimeSpan.FromSeconds(40));
                return choice;
            }
        }

        // Registered while "On demand" is ticked and the hotkey text is valid (and no other program holds it).
        void ApplyHotkey()
        {
            if (!IsHandleCreated) return;
            UnregisterHotKey(Handle, HotkeyId);
            uint mods, vk;
            if (!s.HotkeyOn) return;
            if (!HotKey.TryParse(s.Hotkey, out mods, out vk)) { Log("the hotkey \"" + s.Hotkey + "\" isn't valid"); return; }
            if (!RegisterHotKey(Handle, HotkeyId, mods | 0x4000, vk))   // 0x4000: no auto-repeat
                Log("could not register " + s.Hotkey + " (another program is using it)");
        }

        void OnHotkey()
        {
            if (!notifier.Running) { Log("Turn the notifier ON first, then press " + s.Hotkey + " for a screenshot."); return; }
            Log("screenshot requested (" + s.Hotkey + ")");
            System.Threading.Tasks.Task.Run(() => notifier.PostScreenshot());
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312 && m.WParam.ToInt32() == HotkeyId) { OnHotkey(); return; }   // WM_HOTKEY
            base.WndProc(ref m);
        }

        void ShowCharacters()
        {
            populating = true;
            chips.SuspendLayout();
            foreach (Control old in chips.Controls.Cast<Control>().ToList()) { chips.Controls.Remove(old); old.Dispose(); }
            foreach (var c in s.CharacterList()) chips.Controls.Add(Chip(c));
            chips.ResumeLayout();
            populating = false;
            UpdateCharacterCount();
        }

        void SetAllCharacters(bool on)
        {
            s.SetAllEnabled(on);
            ShowCharacters();
            SaveSettings();
        }

        // Finds the player's characters in the log (they reach level 2) so the list is filled before the notifier is even turned on.
        void FindCharacters()
        {
            string path = logPath.Text.Trim();
            if (!File.Exists(path)) return;
            System.Threading.Tasks.Task.Run(() => CharacterScan.LevelTwo(path)).ContinueWith(t =>
            {
                if (t.IsFaulted) return;
                try { BeginInvoke(new Action(() => { if (s.Merge(t.Result.Select(c => c.Name))) { ShowCharacters(); SaveSettings(); } })); }
                catch (ObjectDisposedException) { }
            });
        }

        void SendTest()
        {
            ReadControls();
            if (s.WebhookUrl == "") { MessageBox.Show("Enter a webhook URL first."); return; }
            Log("sending test message...");
            // This window would cover the game (and show the webhook URL), so it steps aside while the screenshot is taken.
            System.Threading.Tasks.Task.Run(() => notifier.Send("\U0001F9EA PoE Notifier test message"));
        }

        void AutoFind(string game)
        {
            var found = FindLog(game);
            if (found != null) logPath.Text = found;
            else MessageBox.Show("Couldn't find " + game + " automatically. Use Browse.");
        }

        static string FindLog(string game)
        {
            var rels = new[]
            {
                @"SteamLibrary\steamapps\common\", @"Program Files (x86)\Steam\steamapps\common\",
                @"Program Files\Steam\steamapps\common\", @"Steam\steamapps\common\",
                @"Program Files (x86)\Grinding Gear Games\",
            };
            foreach (var d in DriveInfo.GetDrives())
            {
                if (!d.IsReady) continue;
                foreach (var rel in rels)
                {
                    var p = Path.Combine(d.Name, rel, game, "logs", "Client.txt");
                    if (File.Exists(p)) return p;
                }
            }
            return null;
        }

        void Browse()
        {
            using (var dlg = new OpenFileDialog { Filter = "Client.txt|Client.txt|All files|*.*" })
                if (dlg.ShowDialog() == DialogResult.OK) logPath.Text = dlg.FileName;
        }

        void Refresh_()
        {
            bool on = notifier.Running;
            toggle.Text = on ? "ON  -  click to turn off" : "OFF  -  click to turn on";
            toggle.BackColor = on ? OnGreen : Field;
            status.Text = on ? "Watching the log. Posts happen while the game is running." : "Not watching.";
            tray.Text = on ? "PoE Notifier (on)" : "PoE Notifier (off)";
            trayToggle.Checked = on;
            trayToggle.Text = on ? "ON  -  click to turn off" : "OFF  -  click to turn on";
        }

        public void Log(string msg)
        {
            if (IsDisposed) return;
            msg = System.Text.RegularExpressions.Regex.Replace(msg, @"[\uD800-\uDFFF]+\s*", "");   // the Activity box can't draw emoji well; Discord still gets them
            Action add = () => { activity.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + msg + "\r\n"); };
            try { if (InvokeRequired) BeginInvoke(add); else add(); } catch (ObjectDisposedException) { }
        }

        void ShowWindow() { Show(); WindowState = FormWindowState.Normal; Activate(); }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!exiting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;   // keep running in the tray
                Hide();
                tray.ShowBalloonTip(2000, "PoE Notifier", "Still running in the tray. Right-click the icon to exit.", ToolTipIcon.Info);
                return;
            }
            notifier.Stop();
            tray.Visible = false;
            base.OnFormClosing(e);
        }
    
        // A small always-on-top Yes/No box that never takes focus, so the game keeps keyboard focus even when it is clicked.
        class ShotPrompt : Form
        {
            readonly Action<PostChoice> answer;
            readonly Timer expire = new Timer { Interval = 30000 };

            public ShotPrompt(string text, Action<PostChoice> answer)
            {
                this.answer = answer;
                FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
                BackColor = Bg; ForeColor = Color.White; ClientSize = new Size(400, 82); Font = new Font("Segoe UI", 9f);
                Padding = new Padding(1);

                if (text.Length > 70) text = text.Substring(0, 69) + "\u2026";
                var label = new Label { Text = text + "\nPost this to Discord?", AutoSize = false, ForeColor = Color.White, BackColor = Bg };
                label.SetBounds(12, 8, 376, 36);
                var withShot = Button("With screenshot", 12, 140, PostChoice.WithScreenshot); var textOnly = Button("Text only", 160, 110, PostChoice.TextOnly); var skip = Button("Skip", 278, 110, PostChoice.Skip);
                Controls.AddRange(new Control[] { label, withShot, textOnly, skip });

                var area = Screen.FromHandle(Screenshot.GameWindow() == IntPtr.Zero ? Handle : Screenshot.GameWindow()).WorkingArea;
                Location = new Point(area.Left + (area.Width - Width) / 2, area.Bottom - Height - 24);   // bottom centre
                expire.Tick += (o, e) => Done(PostChoice.Skip);
                expire.Start();
            }

            Button Button(string text, int x, int width, PostChoice choice)
            {
                var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, UseVisualStyleBackColor = false,
                    BackColor = choice == PostChoice.WithScreenshot ? OnGreen : Field, ForeColor = Color.White };
                b.FlatAppearance.BorderColor = Edge;
                b.SetBounds(x, 48, width, 26);
                b.Click += (o, e) => Done(choice);
                return b;
            }

            bool finished;
            void Done(PostChoice choice)
            {
                if (finished) return;
                finished = true;
                expire.Stop(); expire.Dispose();
                Close();                 // closed first so it is gone before the screenshot is taken
                answer(choice);
            }

            protected override bool ShowWithoutActivation { get { return true; } }

            protected override CreateParams CreateParams
            {
                get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80; return cp; }   // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                using (var pen = new Pen(Edge)) e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            }

            protected override void OnFormClosed(FormClosedEventArgs e) { Done(PostChoice.Skip); base.OnFormClosed(e); }
        }
    }
}
