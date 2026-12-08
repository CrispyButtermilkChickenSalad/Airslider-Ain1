using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Xml.Serialization;

namespace Airslider
{
    [Serializable]
    public class Settings
    {
        public string Chuni = @"D:\Chuni\NewPlus\Play.bat";
        public string Umiguri = @"D:\Program Files\UMIGURI_NEXT\UMIGURI.exe";
        public string Shim = @"D:\Chuni\slidershim.exe";
        public string Launcher = @"D:\Chuni\Launcher\publish-chuni\ChuniLauncher.Net.exe";
        public string Preset = "OpeNITHM / Tasoller";
        public bool AutoUmiguriLighting = true;
        public int Previous = (int)Keys.A;
        public int Next = (int)Keys.I;
        public int Start = (int)Keys.G;
    }

    static class Logic
    {
        public static string ActionFor(Keys key, Settings settings)
        {
            if (key == Keys.Up || key == Keys.Left) return "Previous";
            if (key == Keys.Down || key == Keys.Right) return "Next";
            if (key == Keys.Enter) return "Start";
            if (settings.Preset == "Custom")
            {
                if ((int)key == settings.Previous) return "Previous";
                if ((int)key == settings.Next) return "Next";
                if ((int)key == settings.Start) return "Start";
                return null;
            }
            string[] groups = settings.Preset == "Yuancon"
                ? new[] { "D6,D5,D4,D3,D2,D1,Z,Y,X,W,V,U", "T,S,R,Q,P,O,N,M", "L,K,J,I,H,G,F,E,D,C,B,A" }
                : new[] { "D1,Q,D2,W,D3,E,A,Z,S,X,D,C", "D4,R,D5,T,F,V,G,B", "D6,Y,D7,U,D8,I,H,N,J,M,K,Oemcomma" };
            for (int i = 0; i < groups.Length; i++)
                foreach (string name in groups[i].Split(','))
                    if (String.Equals(name, key.ToString(), StringComparison.OrdinalIgnoreCase))
                        return new[] { "Previous", "Start", "Next" }[i];
            return null;
        }

        public static string DescribeKey(Keys key)
        {
            switch (key)
            {
                case Keys.OemQuestion: return "digital air 1 (/)";
                case Keys.OemPeriod: return "digital air 2 (.)";
                case Keys.OemQuotes: return "digital air 3 (')";
                case Keys.OemSemicolon: return "digital air 4 (;)";
                case Keys.OemCloseBrackets: return "digital air 5 (])";
                case Keys.OemOpenBrackets: return "digital air 6 ([)";
                case Keys.Home: case Keys.PageUp: case Keys.PageDown: case Keys.End:
                    return "possible analog air: " + key;
                default: return key.ToString();
            }
        }

        public static ProcessStartInfo StartInfo(string path)
        {
            if (String.IsNullOrWhiteSpace(path) || !File.Exists(path))
                throw new FileNotFoundException("Choose an existing executable or batch file in Paths.", path);
            path = Path.GetFullPath(path);
            string extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension != ".exe" && extension != ".bat" && extension != ".cmd")
                throw new InvalidOperationException("Choose an .exe, .bat, or .cmd file.");
            var info = new ProcessStartInfo();
            info.WorkingDirectory = Path.GetDirectoryName(path);
            info.UseShellExecute = false;
            if (extension == ".exe") info.FileName = path;
            else
            {
                info.FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe");
                info.Arguments = "/d /s /c \"\"" + path + "\"\"";
            }
            return info;
        }
    }

    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--self-test")
                return SelfTest.Run(args);
#if TEST
            if (args.Length == 5 && args[0] == "--route-self-test")
                return RouteTest.Run(args[1], args[2], args[3], Int32.Parse(args[4]));
#endif
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                if (args.Length != 0 && (args.Length != 2 || args[0] != "--settings" || !File.Exists(args[1])))
                    throw new ArgumentException("Expected --settings followed by an existing settings file.");
                Application.Run(new MainForm(args.Length == 2 ? Path.GetFullPath(args[1]) : null));
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Airslider error", MessageBoxButtons.OK, MessageBoxIcon.Error); return 1; }
            return 0;
        }
    }

    class MainForm : Form
    {
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr handle, int command);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr handle);

        readonly string configPath;
        readonly Settings settings;
        readonly TabControl tabs = new TabControl();
        readonly ListBox games = new ListBox();
        readonly Label status = new Label();
        readonly Label diagnostics = new Label();
        readonly Label mapping = new Label();
        readonly ComboBox preset = new ComboBox();
        readonly Dictionary<string, TextBox> paths = new Dictionary<string, TextBox>();
        readonly HashSet<Keys> held = new HashSet<Keys>();
        readonly LightingRoute lighting;
        readonly Timer lightingTimer = new Timer();
        string capture;
        DateTime lastAction = DateTime.MinValue;

        public MainForm(string settingsOverride)
        {
            configPath = settingsOverride ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Airslider-Ain1", "settings.xml");
            lighting = new LightingRoute(Path.Combine(Path.GetDirectoryName(configPath), "umiguri-handoff.xml"), 7124);
            if (File.Exists(configPath))
            {
                try { using (var stream = File.OpenRead(configPath)) settings = (Settings)new XmlSerializer(typeof(Settings)).Deserialize(stream); }
                catch (Exception ex) { throw new InvalidOperationException("Cannot read settings at " + configPath + ". Fix or move the file before starting; it was not overwritten.\n" + ex.Message, ex); }
            }
            else settings = new Settings();
            if (settings.Preset != "OpeNITHM / Tasoller" && settings.Preset != "Yuancon" && settings.Preset != "Custom")
                throw new InvalidOperationException("Unknown controller preset in " + configPath + ".");

            Text = settingsOverride == null ? "Airslider Ain1" : "Airslider Ain1 - alternate settings";
            MinimumSize = new Size(700, 510);
            Size = new Size(820, 600);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 10);
            KeyPreview = true;
            tabs.Dock = DockStyle.Fill;
            Controls.Add(tabs);
            BuildPlay();
            BuildController();
            BuildPaths();
            KeyDown += OnKeyDown;
            KeyUp += OnKeyUp;
            Deactivate += delegate { held.Clear(); };
            tabs.SelectedIndexChanged += delegate { held.Clear(); capture = null; RefreshMapping(); };
            lightingTimer.Interval = 1000;
            lightingTimer.Tick += delegate { CheckLighting(); };
            FormClosing += delegate(object sender, FormClosingEventArgs e)
            {
                if (lighting.Active && e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true;
                    MessageBox.Show(this, "Close UMIGURI first so Airslider can restore the previous lighting settings.", "Lighting handoff");
                }
            };
            if (lighting.NeedsRecovery)
                Shown += delegate { MessageBox.Show(this, "A previous UMIGURI lighting handoff needs recovery. Close UMIGURI, then use Recover lighting on the Controller tab.", "Lighting recovery"); };
        }

        static TableLayoutPanel MakeLayout(int rows)
        {
            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 1, RowCount = rows };
            return panel;
        }

        static Label LabelText(string text, int height)
        {
            return new Label { Text = text, Dock = DockStyle.Fill, AutoSize = false, Height = height, TextAlign = ContentAlignment.MiddleLeft };
        }

        static Button ButtonText(string text)
        {
            return new Button { Text = text, AutoSize = true, Padding = new Padding(8, 3, 8, 3), Margin = new Padding(0, 3, 10, 3) };
        }

        void BuildPlay()
        {
            var tab = new TabPage("Play");
            tabs.TabPages.Add(tab);
            var panel = MakeLayout(5);
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            tab.Controls.Add(panel);
            panel.Controls.Add(LabelText("Select a game", 55));
            games.Dock = DockStyle.Fill;
            games.Font = new Font("Segoe UI", 17);
            games.Items.AddRange(new object[] { "CHUNITHM", "UMIGURI" });
            games.SelectedIndex = 0;
            games.DoubleClick += delegate { LaunchSelected(); };
            panel.Controls.Add(games);
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill };
            var previous = ButtonText("Previous");
            var next = ButtonText("Next");
            var launch = ButtonText("Start selected game");
            previous.Click += delegate { MoveSelection(-1); };
            next.Click += delegate { MoveSelection(1); };
            launch.Click += delegate { LaunchSelected(); };
            buttons.Controls.AddRange(new Control[] { previous, next, launch });
            panel.Controls.Add(buttons);
            panel.Controls.Add(LabelText("Slider: left = previous, centre = start, right = next.  Keyboard: arrows + Enter.", 55));
            status.Text = "Ready";
            status.Dock = DockStyle.Fill;
            panel.Controls.Add(status);
        }

        void BuildController()
        {
            var tab = new TabPage("Controller");
            tabs.TabPages.Add(tab);
            var panel = MakeLayout(9);
            tab.Controls.Add(panel);
            panel.Controls.Add(LabelText("Keyboard output layout", 30));
            preset.DropDownStyle = ComboBoxStyle.DropDownList;
            preset.Width = 270;
            preset.Items.AddRange(new object[] { "OpeNITHM / Tasoller", "Yuancon", "Custom" });
            preset.SelectedItem = settings.Preset;
            preset.SelectedIndexChanged += delegate
            {
                settings.Preset = (string)preset.SelectedItem;
                SaveSettings();
                RefreshMapping();
            };
            panel.Controls.Add(preset);
            mapping.Dock = DockStyle.Fill;
            panel.Controls.Add(mapping);
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
            foreach (string action in new[] { "Previous", "Next", "Start" })
            {
                string selected = action;
                var button = ButtonText("Capture " + action);
                button.Click += delegate { capture = selected; diagnostics.Text = "Press a key for " + selected + " (Escape cancels)."; ActiveControl = null; };
                buttons.Controls.Add(button);
            }
            panel.Controls.Add(buttons);
            diagnostics.Text = "Diagnostics: focus this tab and touch the slider or air sensors.";
            diagnostics.Dock = DockStyle.Fill;
            panel.Controls.Add(diagnostics);
            panel.Controls.Add(LabelText("Keys are observed only in this window. Air labels describe expected OpeNITHM keyboard keys, not verified sensors.", 45));
            var shim = ButtonText("Open slidershim settings");
            shim.Click += delegate { OpenShim(); };
            panel.Controls.Add(shim);
            var recover = ButtonText("Recover lighting");
            recover.Click += delegate
            {
                try
                {
                    if (!lighting.NeedsRecovery) { MessageBox.Show(this, "There is no lighting handoff to recover.", "Lighting recovery"); return; }
                    lighting.Restore();
                    MessageBox.Show(this, "Previous lighting settings restored.", "Lighting recovery");
                }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "Lighting recovery failed", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            };
            panel.Controls.Add(recover);
            panel.Controls.Add(LabelText("For LEDs, use slidershim's lighting settings and observe the hardware. This app never opens a serial port.", 45));
            RefreshMapping();
        }

        void BuildPaths()
        {
            var tab = new TabPage("Paths");
            tabs.TabPages.Add(tab);
            var panel = MakeLayout(7);
            tab.Controls.Add(panel);
            AddPath(panel, "CHUNITHM", settings.Chuni);
            AddPath(panel, "UMIGURI", settings.Umiguri);
            AddPath(panel, "slidershim", settings.Shim);
            AddPath(panel, "ChuniLauncher", settings.Launcher);
            var automatic = new CheckBox { Text = "Set up UMIGURI lighting automatically (restarts selected shim)", Checked = settings.AutoUmiguriLighting, AutoSize = true };
            automatic.CheckedChanged += delegate { settings.AutoUmiguriLighting = automatic.Checked; SaveSettings(); };
            panel.Controls.Add(automatic);
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
            var save = ButtonText("Save paths");
            save.Click += delegate { SavePaths(); };
            var launcher = ButtonText("Open ChuniLauncher");
            launcher.Click += delegate
            {
                if (MessageBox.Show("ChuniLauncher may open controller ports configured in its own games.ini. If slidershim owns a port, do not configure both to use it. Continue?", "Controller ports", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) == DialogResult.OK)
                    StartPath(paths["ChuniLauncher"].Text, false);
            };
            buttons.Controls.AddRange(new Control[] { save, launcher });
            panel.Controls.Add(buttons);
            panel.Controls.Add(LabelText("Paths are stored separately; existing game and tool configurations are not changed.", 45));
        }

        void AddPath(TableLayoutPanel panel, string name, string value)
        {
            var row = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3 };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 125));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 95));
            row.Controls.Add(LabelText(name, 35), 0, 0);
            var text = new TextBox { Text = value, Dock = DockStyle.Fill };
            paths.Add(name, text);
            row.Controls.Add(text, 1, 0);
            var browse = ButtonText("Browse");
            browse.Click += delegate
            {
                using (var dialog = new OpenFileDialog { Filter = "Programs and batch files|*.exe;*.bat;*.cmd|All files|*.*", CheckFileExists = true })
                    if (dialog.ShowDialog(this) == DialogResult.OK) text.Text = dialog.FileName;
            };
            row.Controls.Add(browse, 2, 0);
            panel.Controls.Add(row);
        }

        void SavePaths()
        {
            settings.Chuni = paths["CHUNITHM"].Text.Trim();
            settings.Umiguri = paths["UMIGURI"].Text.Trim();
            settings.Shim = paths["slidershim"].Text.Trim();
            settings.Launcher = paths["ChuniLauncher"].Text.Trim();
            if (SaveSettings()) status.Text = "Paths saved.";
        }

        bool SaveSettings()
        {
            try
            {
                string directory = Path.GetDirectoryName(configPath);
                Directory.CreateDirectory(directory);
                string temporary = configPath + ".tmp";
                using (var stream = File.Create(temporary)) new XmlSerializer(typeof(Settings)).Serialize(stream, settings);
                if (File.Exists(configPath)) File.Replace(temporary, configPath, null);
                else File.Move(temporary, configPath);
                return true;
            }
            catch (Exception ex) { MessageBox.Show(this, "Could not save settings: " + ex.Message, "Airslider", MessageBoxButtons.OK, MessageBoxIcon.Error); return false; }
        }

        void RefreshMapping()
        {
            mapping.Text = settings.Preset == "Custom"
                ? "Custom: previous " + (Keys)settings.Previous + " | next " + (Keys)settings.Next + " | start " + (Keys)settings.Start
                : "Preset: left zones = previous | centre zones = start | right zones = next";
        }

        void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (tabs.SelectedIndex == 1)
            {
                diagnostics.Text = "Down: " + Logic.DescribeKey(e.KeyCode);
                if (capture != null)
                {
                    if (e.KeyCode != Keys.Escape)
                    {
                        if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down || e.KeyCode == Keys.Left || e.KeyCode == Keys.Right || e.KeyCode == Keys.Enter)
                        {
                            diagnostics.Text = "Arrow keys and Enter are reserved for keyboard navigation; choose another key.";
                            e.SuppressKeyPress = true;
                            return;
                        }
                        if ((capture != "Previous" && settings.Previous == (int)e.KeyCode) ||
                            (capture != "Next" && settings.Next == (int)e.KeyCode) ||
                            (capture != "Start" && settings.Start == (int)e.KeyCode))
                        {
                            diagnostics.Text = "That key is already assigned to another action.";
                            e.SuppressKeyPress = true;
                            return;
                        }
                        if (capture == "Previous") settings.Previous = (int)e.KeyCode;
                        if (capture == "Next") settings.Next = (int)e.KeyCode;
                        if (capture == "Start") settings.Start = (int)e.KeyCode;
                        settings.Preset = "Custom";
                        preset.SelectedItem = "Custom";
                        SaveSettings();
                        RefreshMapping();
                        diagnostics.Text = "Captured " + capture + ": " + e.KeyCode;
                    }
                    else diagnostics.Text = "Capture cancelled.";
                    capture = null;
                    e.SuppressKeyPress = true;
                }
                return;
            }
            if (tabs.SelectedIndex != 0) return;
            string action = Logic.ActionFor(e.KeyCode, settings);
            if (action == null) return;
            e.SuppressKeyPress = true;
            if (!held.Add(e.KeyCode)) return;
            if ((DateTime.UtcNow - lastAction).TotalMilliseconds < 350) return;
            lastAction = DateTime.UtcNow;
            if (action == "Previous") MoveSelection(-1);
            if (action == "Next") MoveSelection(1);
            if (action == "Start") LaunchSelected();
        }

        void OnKeyUp(object sender, KeyEventArgs e)
        {
            held.Remove(e.KeyCode);
            if (tabs.SelectedIndex == 1 && capture == null) diagnostics.Text = "Up: " + Logic.DescribeKey(e.KeyCode);
        }

        void MoveSelection(int delta)
        {
            games.SelectedIndex = Math.Max(0, Math.Min(games.Items.Count - 1, games.SelectedIndex + delta));
        }

        void LaunchSelected()
        {
            if (lighting.Active || lighting.NeedsRecovery)
            {
                MessageBox.Show(this, "Finish or recover the current UMIGURI lighting handoff before starting another game.", "Lighting handoff");
                return;
            }
            if (games.SelectedIndex == 0) { StartPath(settings.Chuni, true); return; }
            if (!settings.AutoUmiguriLighting) { StartPath(settings.Umiguri, true); return; }
            try
            {
                Process[] chuniProcesses = Process.GetProcessesByName("chusanApp");
                foreach (Process process in chuniProcesses) process.Dispose();
                if (chuniProcesses.Length != 0)
                    throw new InvalidOperationException("Close CHUNITHM before switching the shim to UMIGURI lighting.");
                string shimConfig = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"impress labs\slidershim\config\config.json");
                string gameConfig = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settings.Umiguri)), @"core\config\game.json");
                lighting.Start(settings.Shim, shimConfig, settings.Umiguri, gameConfig);
                lightingTimer.Start();
                held.Clear();
                WindowState = FormWindowState.Minimized;
                status.Text = "UMIGURI lighting route started. Physical output is not verified.";
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "UMIGURI launch failed", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        void CheckLighting()
        {
            try
            {
                if (!lighting.GameExited) return;
                lightingTimer.Stop();
                lighting.Restore();
                status.Text = "Previous lighting settings restored.";
            }
            catch (Exception ex)
            {
                lightingTimer.Stop();
                MessageBox.Show(this, ex.Message + "\nUse Recover lighting after closing UMIGURI.", "Lighting recovery failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        void StartPath(string path, bool minimize)
        {
            try
            {
                Process process = Process.Start(Logic.StartInfo(path));
                if (process == null) throw new InvalidOperationException("Windows did not start the program.");
                process.Dispose();
                if (minimize) { held.Clear(); WindowState = FormWindowState.Minimized; }
                status.Text = "Started " + Path.GetFileName(path) + ".";
            }
            catch (Exception ex) { MessageBox.Show(this, "Could not start " + path + ":\n" + ex.Message, "Launch failed", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        void OpenShim()
        {
            try
            {
                Process[] instances = Process.GetProcessesByName("slidershim");
                if (instances.Length == 0) { StartPath(settings.Shim, false); return; }
                bool shown = false;
                foreach (Process process in instances)
                {
                    using (process)
                    {
                        if (process.MainWindowHandle != IntPtr.Zero)
                        {
                            ShowWindow(process.MainWindowHandle, 9);
                            SetForegroundWindow(process.MainWindowHandle);
                            shown = true;
                        }
                    }
                }
                if (!shown) MessageBox.Show(this, "slidershim is already running. Open its window from the system tray.", "slidershim");
            }
            catch (Exception ex) { MessageBox.Show(this, "Could not open slidershim: " + ex.Message, "Airslider", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }
    }

    static class SelfTest
    {
        static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
        public static int Run(string[] args)
        {
            try
            {
                var settings = new Settings();
                Check(Logic.ActionFor(Keys.A, settings) == "Previous", "left slider");
                Check(Logic.ActionFor(Keys.G, settings) == "Start", "centre slider");
                Check(Logic.ActionFor(Keys.I, settings) == "Next", "right slider");
                Check(Logic.ActionFor(Keys.Enter, settings) == "Start", "keyboard fallback");
                settings.Preset = "Yuancon";
                Check(Logic.ActionFor(Keys.D6, settings) == "Previous" && Logic.ActionFor(Keys.A, settings) == "Next", "Yuancon layout");
                Check(Logic.ActionFor(Keys.U, settings) == "Previous" && Logic.ActionFor(Keys.Q, settings) == "Start", "Yuancon zone boundaries");
                settings.Preset = "Custom";
                settings.Next = (int)Keys.F12;
                Check(Logic.ActionFor(Keys.F12, settings) == "Next" && Logic.ActionFor(Keys.I, settings) == null, "custom layout");
                Check(Logic.DescribeKey(Keys.OemQuestion).Contains("air 1"), "air diagnostic");
                bool failed = false;
                try { Logic.StartInfo(@"Z:\missing\game.exe"); } catch (FileNotFoundException) { failed = true; }
                Check(failed, "missing path rejected");
                if (args.Length > 1)
                {
                    var info = Logic.StartInfo(args[1]);
                    Check(info.WorkingDirectory == Path.GetDirectoryName(Path.GetFullPath(args[1])), "working directory");
                    using (var process = Process.Start(info)) { process.WaitForExit(); Check(process.ExitCode == 0, "test batch exit"); }
                }
                return 0;
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "Airslider-selftest-error.txt"), ex.ToString());
                return 1;
            }
        }
    }
}
