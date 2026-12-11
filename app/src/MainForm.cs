using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace PoeNotifier
{
    public class MainForm : Form
    {
        readonly Settings s = Settings.Load(Settings.DefaultFile);
        readonly Notifier notifier;
        readonly NotifyIcon tray = new NotifyIcon();
        readonly Button toggle = new Button();
        readonly Label status = new Label();
        readonly TextBox webhook = new TextBox(), logPath = new TextBox(), activity = new TextBox();
        readonly NumericUpDown every = new NumericUpDown(), gamma = new NumericUpDown();
        readonly CheckBox deaths = new CheckBox(), shot = new CheckBox();
        bool exiting, loading = true;

        public MainForm()
        {
            notifier = new Notifier(s, w => Screenshot.Capture(s.Gamma, w, 92), Log);

            Text = "PoE Notifier";
            ClientSize = new Size(540, 470);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;

            toggle.SetBounds(16, 14, 508, 46);
            toggle.Font = new Font(Font.FontFamily, 13, FontStyle.Bold);
            toggle.Click += (o, e) => Toggle();

            status.SetBounds(16, 66, 508, 20);

            Label("Discord webhook URL", 16, 96);
            webhook.SetBounds(16, 116, 400, 24);
            var test = new Button { Text = "Send test" };
            test.SetBounds(424, 114, 100, 28);
            test.Click += (o, e) => SendTest();

            Label("Client.txt", 16, 150);
            logPath.SetBounds(16, 170, 508, 24);
            var poe2 = Btn("Find PoE 2", 16, 200, 110, () => AutoFind("Path of Exile 2"));
            var poe1 = Btn("Find PoE 1", 132, 200, 110, () => AutoFind("Path of Exile"));
            var browse = Btn("Browse...", 248, 200, 110, Browse);

            Label("Post level-ups every", 16, 246);
            every.SetBounds(150, 243, 60, 24);
            every.Minimum = 1; every.Maximum = 100;
            Label("level(s)  (1 = every level, 5 = levels 5, 10, 15...)", 218, 246);

            deaths.Text = "Post deaths";
            deaths.SetBounds(16, 276, 200, 24);
            shot.Text = "Attach a screenshot of the game window";
            shot.SetBounds(16, 304, 400, 24);

            Label("Screenshot gamma (fixes washed-out HDR; 1.0 = off)", 16, 336);
            gamma.SetBounds(360, 333, 64, 24);
            gamma.DecimalPlaces = 1; gamma.Increment = 0.1M; gamma.Minimum = 0.5M; gamma.Maximum = 3M;

            activity.SetBounds(16, 366, 508, 88);
            activity.Multiline = true; activity.ReadOnly = true; activity.ScrollBars = ScrollBars.Vertical;

            Controls.AddRange(new Control[] { toggle, status, webhook, test, logPath, poe2, poe1, browse, every, deaths, shot, gamma, activity });

            webhook.Text = s.WebhookUrl; logPath.Text = s.LogPath;
            every.Value = Math.Max(1, Math.Min(100, s.LevelEvery));
            deaths.Checked = s.SendDeaths; shot.Checked = s.Screenshot;
            gamma.Value = (decimal)Math.Max(0.5, Math.Min(3, s.Gamma));
            if (logPath.Text == "") AutoFind("Path of Exile 2");
            loading = false;

            EventHandler changed = (o, e) => { ReadControls(); };
            webhook.TextChanged += changed; logPath.TextChanged += changed; every.ValueChanged += changed;
            deaths.CheckedChanged += changed; shot.CheckedChanged += changed; gamma.ValueChanged += changed;

            tray.Icon = SystemIcons.Application;
            tray.Text = "PoE Notifier";
            var menu = new ContextMenuStrip();
            menu.Items.Add("Open", null, (o, e) => ShowWindow());
            menu.Items.Add("Start / Stop", null, (o, e) => Toggle());
            menu.Items.Add("Exit", null, (o, e) => { exiting = true; Close(); });
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += (o, e) => ShowWindow();
            tray.Visible = true;

            Refresh_();
        }

        void Label(string text, int x, int y)
        {
            Controls.Add(new Label { Text = text, AutoSize = true, Location = new Point(x, y) });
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
            s.Screenshot = shot.Checked;
            s.Gamma = (double)gamma.Value;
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

        void SendTest()
        {
            ReadControls();
            if (s.WebhookUrl == "") { MessageBox.Show("Enter a webhook URL first."); return; }
            Log("sending test message...");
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
            toggle.BackColor = on ? Color.FromArgb(120, 200, 120) : SystemColors.Control;
            status.Text = on ? "Watching the log. Posts happen while the game is running." : "Not watching.";
            tray.Text = on ? "PoE Notifier (on)" : "PoE Notifier (off)";
        }

        public void Log(string msg)
        {
            if (IsDisposed) return;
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
    }
}
