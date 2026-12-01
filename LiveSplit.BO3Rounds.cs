using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Xml;
using LiveSplit.Model;
using LiveSplit.UI;
using LiveSplit.UI.Components;

[assembly: ComponentFactory(typeof(LiveSplit.BO3Rounds.Factory))]

namespace LiveSplit.BO3Rounds
{
    public class Factory : IComponentFactory
    {
        public string ComponentName { get { return "BO3 Round Splits"; } }
        public string Description { get { return "Auto start/split/reset for BO3 Zombies round runs."; } }
        public ComponentCategory Category { get { return ComponentCategory.Control; } }
        public string UpdateName { get { return ComponentName; } }
        public string XMLURL { get { return ""; } }
        public string UpdateURL { get { return ""; } }
        public Version Version { get { return new Version(1, 1, 2); } }
        public IComponent Create(LiveSplitState state) { return new Component(state); }
    }

    public class Settings
    {
        public bool AutoStart = true;
        public bool AutoSplit = true;
        public bool AutoReset = true;
        public string Category = "Round speedrun";
        public int MaxRound = 100;
        public bool Unlimited = false;
        public string SplitTiming = "Text fade";
        public string LastSplitTiming = "Text fade";
        public readonly HashSet<int> Rounds = new HashSet<int>();
    }

    public class Component : IComponent
    {
        private const int OFFSET_ROUND = 0xA55BDEC;
        private const int OFFSET_LEVELTIME = 0xA5502C0;
        private const int OFFSET_MAP = 0x940C5E8;
        private const int OFFSET_PAUSED = 0x347EE08;

        private const uint PROCESS_VM_READ = 0x0010;
        private const uint PROCESS_QUERY_INFORMATION = 0x0400;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ReadProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress,
            [Out] byte[] lpBuffer, int dwSize, out IntPtr lpNumberOfBytesRead);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr hObject);

        private readonly LiveSplitState state;
        private readonly TimerModel timer;
        private readonly Settings settings = new Settings();

        private Process process;
        private IntPtr handle = IntPtr.Zero;
        private IntPtr roundAddr = IntPtr.Zero;
        private IntPtr timeAddr = IntPtr.Zero;
        private IntPtr mapAddr = IntPtr.Zero;
        private IntPtr pauseAddr = IntPtr.Zero;

        private int lastRound = -1;
        private int lastLevelTime = -1;
        private bool wasPaused;
        private bool sawRoundOne;
        private DateTime nextAttach = DateTime.MinValue;

        private SettingsControl settingsControl;
        private readonly Dictionary<string, Action> contextMenu = new Dictionary<string, Action>();

        public Component(LiveSplitState state)
        {
            this.state = state;
            timer = new TimerModel { CurrentState = state };

            for (int i = 5; i <= 100; i += 5)
                settings.Rounds.Add(i);
        }

        public string ComponentName { get { return "BO3 Round Splits"; } }
        public float HorizontalWidth { get { return 0; } }
        public float VerticalHeight { get { return 0; } }
        public float MinimumWidth { get { return 0; } }
        public float MinimumHeight { get { return 0; } }
        public float PaddingTop { get { return 0; } }
        public float PaddingBottom { get { return 0; } }
        public float PaddingLeft { get { return 0; } }
        public float PaddingRight { get { return 0; } }
        public IDictionary<string, Action> ContextMenuControls { get { return contextMenu; } }

        public void DrawVertical(Graphics g, LiveSplitState st, float width, Region clipRegion) { }
        public void DrawHorizontal(Graphics g, LiveSplitState st, float height, Region clipRegion) { }

        public void Dispose() { Detach(); }

        public Control GetSettingsControl(LayoutMode mode)
        {
            if (settingsControl == null)
                settingsControl = new SettingsControl(settings);
            return settingsControl;
        }

        public XmlNode GetSettings(XmlDocument document)
        {
            XmlElement el = document.CreateElement("Settings");

            Append(document, el, "AutoStart", settings.AutoStart ? "1" : "0");
            Append(document, el, "AutoSplit", settings.AutoSplit ? "1" : "0");
            Append(document, el, "AutoReset", settings.AutoReset ? "1" : "0");
            Append(document, el, "Category", settings.Category);
            Append(document, el, "MaxRound", settings.MaxRound.ToString());
            Append(document, el, "Unlimited", settings.Unlimited ? "1" : "0");
            Append(document, el, "SplitTiming", settings.SplitTiming);
            Append(document, el, "LastSplitTiming", settings.LastSplitTiming);

            List<int> rounds = new List<int>(settings.Rounds);
            rounds.Sort();
            Append(document, el, "Rounds", string.Join(",", rounds.ToArray()));

            return el;
        }

        public void SetSettings(XmlNode settingsNode)
        {
            if (settingsNode == null) return;

            settings.AutoStart = ReadBool(settingsNode, "AutoStart", true);
            settings.AutoSplit = ReadBool(settingsNode, "AutoSplit", true);
            settings.AutoReset = ReadBool(settingsNode, "AutoReset", true);

            XmlNode cat = settingsNode.SelectSingleNode("Category");
            if (cat != null && cat.InnerText.Length > 0) settings.Category = cat.InnerText;

            XmlNode max = settingsNode.SelectSingleNode("MaxRound");
            int parsed;
            if (max != null && int.TryParse(max.InnerText, out parsed)) settings.MaxRound = parsed;

            settings.Unlimited = ReadBool(settingsNode, "Unlimited", false);

            XmlNode st = settingsNode.SelectSingleNode("SplitTiming");
            if (st != null && st.InnerText.Length > 0) settings.SplitTiming = st.InnerText;

            XmlNode lst = settingsNode.SelectSingleNode("LastSplitTiming");
            if (lst != null && lst.InnerText.Length > 0) settings.LastSplitTiming = lst.InnerText;

            XmlNode roundsNode = settingsNode.SelectSingleNode("Rounds");
            if (roundsNode != null)
            {
                settings.Rounds.Clear();
                foreach (string part in roundsNode.InnerText.Split(','))
                {
                    int r;
                    if (int.TryParse(part, out r)) settings.Rounds.Add(r);
                }
            }
        }

        private static void Append(XmlDocument doc, XmlElement parent, string name, string value)
        {
            XmlElement child = doc.CreateElement(name);
            child.InnerText = value;
            parent.AppendChild(child);
        }

        private static bool ReadBool(XmlNode node, string name, bool fallback)
        {
            XmlNode n = node.SelectSingleNode(name);
            if (n == null) return fallback;
            return n.InnerText == "1" || n.InnerText.Equals("true", StringComparison.OrdinalIgnoreCase);
        }

        public void Update(IInvalidator invalidator, LiveSplitState st, float width, float height, LayoutMode mode)
        {
            if (process == null || handle == IntPtr.Zero || process.HasExited)
            {
                if (DateTime.UtcNow < nextAttach) return;
                nextAttach = DateTime.UtcNow.AddSeconds(2);
                if (!Attach()) return;
            }

            int round = ReadInt(roundAddr);
            int levelTime = ReadInt(timeAddr);
            int pausedFlag = ReadByte(pauseAddr);

            if (round == 1)
                sawRoundOne = true;

            UpdateMapCategory();
            EnsureSplits();

            // Pause/resume the LiveSplit timer with the game's pause menu.
            if (pausedFlag != 0 && !wasPaused && state.CurrentPhase == TimerPhase.Running)
            {
                timer.Pause();
                wasPaused = true;
            }
            else if (pausedFlag == 0 && wasPaused)
            {
                if (state.CurrentPhase == TimerPhase.Paused)
                    timer.Pause();
                wasPaused = false;
            }

            if (round == int.MinValue)
            {
                Detach();
                return;
            }

            bool running = state.CurrentPhase == TimerPhase.Running || state.CurrentPhase == TimerPhase.Paused;

            bool restarted = (lastLevelTime > 0 && levelTime >= 0 && levelTime < lastLevelTime)
                          || (lastRound >= 0 && round < lastRound)
                          || (round == 0 && lastRound > 0);

            if (restarted && settings.AutoReset)
            {
                if (running || state.CurrentPhase == TimerPhase.Ended)
                    timer.Reset();

                lastRound = round;
                lastLevelTime = levelTime;
                sawRoundOne = false;
                return;
            }

            if (settings.AutoStart && !running && sawRoundOne)
                timer.Start();

            if (settings.AutoSplit && sawRoundOne && lastRound >= 0 && round > lastRound)
            {
                bool crossed = false;
                foreach (int r in settings.Rounds)
                {
                    if (r > lastRound && r <= round) { crossed = true; break; }
                }
                if (crossed) timer.Split();
            }

            lastRound = round;
            lastLevelTime = levelTime;
        }

        private bool Attach()
        {
            Detach();

            foreach (string name in new[] { "blackops3", "boiii" })
            {
                Process[] found = Process.GetProcessesByName(name);
                if (found.Length == 0) continue;

                process = found[0];
                try
                {
                    handle = OpenProcess(PROCESS_VM_READ | PROCESS_QUERY_INFORMATION, false, process.Id);
                    if (handle == IntPtr.Zero) { process = null; continue; }

                    IntPtr baseAddr = IntPtr.Zero;

                    foreach (ProcessModule m in process.Modules)
                    {
                        if (string.Equals(m.ModuleName, "blackops3.exe", StringComparison.OrdinalIgnoreCase))
                        {
                            baseAddr = m.BaseAddress;
                            break;
                        }
                    }

                    if (baseAddr == IntPtr.Zero)
                        baseAddr = process.MainModule.BaseAddress;

                    roundAddr = IntPtr.Add(baseAddr, OFFSET_ROUND);
                    timeAddr = IntPtr.Add(baseAddr, OFFSET_LEVELTIME);
                    mapAddr = IntPtr.Add(baseAddr, OFFSET_MAP);
                    pauseAddr = IntPtr.Add(baseAddr, OFFSET_PAUSED);

                    lastRound = -1;
                    lastLevelTime = -1;
                    return true;
                }
                catch
                {
                    Detach();
                }
            }

            return false;
        }

        private void Detach()
        {
            if (handle != IntPtr.Zero)
            {
                CloseHandle(handle);
                handle = IntPtr.Zero;
            }
            process = null;
            roundAddr = IntPtr.Zero;
            timeAddr = IntPtr.Zero;
            mapAddr = IntPtr.Zero;
            pauseAddr = IntPtr.Zero;
        }

        private int ReadInt(IntPtr address)
        {
            if (handle == IntPtr.Zero || address == IntPtr.Zero) return int.MinValue;
            byte[] buffer = new byte[4];
            IntPtr read;
            if (!ReadProcessMemory(handle, address, buffer, 4, out read)) return int.MinValue;
            if (read.ToInt64() != 4) return int.MinValue;
            return BitConverter.ToInt32(buffer, 0);
        }

        private int ReadByte(IntPtr address)
        {
            if (handle == IntPtr.Zero || address == IntPtr.Zero) return 0;
            byte[] buffer = new byte[1];
            IntPtr read;
            if (!ReadProcessMemory(handle, address, buffer, 1, out read)) return 0;
            return buffer[0];
        }

        private string ReadString(IntPtr address, int length)        {
            if (handle == IntPtr.Zero || address == IntPtr.Zero) return null;

            byte[] buffer = new byte[length];
            IntPtr read;
            if (!ReadProcessMemory(handle, address, buffer, length, out read)) return null;

            int n = 0;
            while (n < buffer.Length && buffer[n] != 0) n++;
            return System.Text.Encoding.ASCII.GetString(buffer, 0, n);
        }

        private void EnsureSplits()
        {
            if (state.Run == null) return;
            if (state.Run.Count > 0) return;
            if (state.CurrentPhase != TimerPhase.NotRunning) return;

            if (string.IsNullOrEmpty(state.Run.GameName))
                state.Run.GameName = "Call of Duty: Black Ops III Zombies";

            for (int r = 5; r <= 255; r += 5)
                state.Run.Add(new Segment("Round " + r, Time.Zero, Time.Zero, null, Time.Zero));
        }

        private void UpdateMapCategory()
        {            if (state.Run == null) return;

            string map = ReadString(mapAddr, 13);
            if (string.IsNullOrEmpty(map)) return;

            // Ignore frontend maps (core_frontend, core_speciali, ...).
            if (!map.StartsWith("zm_", StringComparison.OrdinalIgnoreCase)) return;

            string display = MapDisplayName(map);
            string current = state.Run.CategoryName ?? "";

            bool isRoundCategory = current.IndexOf("Round", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isOurMap = string.Equals(current, display, StringComparison.OrdinalIgnoreCase);

            if ((isRoundCategory || isOurMap) && !string.Equals(current, display, StringComparison.Ordinal))
                state.Run.CategoryName = display;
        }

        private static string MapDisplayName(string map)
        {
            switch (map)
            {
                case "zm_zod": return "Shadows of Evil";
                case "zm_factory": return "The Giant";
                case "zm_castle": return "Der Eisendrache";
                case "zm_island": return "Zetsubou No Shima";
                case "zm_stalingrad": return "Gorod Krovi";
                case "zm_genesis": return "Revelations";
                case "zm_prototype": return "Nacht Der Untoten";
                case "zm_asylum": return "Verruckt";
                case "zm_sumpf": return "Shi No Numa";
                case "zm_theater": return "Kino Der Toten";
                case "zm_cosmodrome": return "Ascension";
                case "zm_temple": return "Shangri-La";
                case "zm_moon": return "Moon";
                case "zm_tomb": return "Origins";
                default: return map;
            }
        }
    }

    public class SettingsControl : UserControl
    {
        private readonly Settings settings;

        private CheckBox startBox;
        private CheckBox splitBox;
        private CheckBox resetBox;
        private ComboBox categoryBox;
        private NumericUpDown maxRoundBox;
        private CheckBox unlimitedBox;
        private ComboBox splitTimingBox;
        private ComboBox lastSplitTimingBox;
        private FlowLayoutPanel roundsPanel;

        public SettingsControl(Settings settings)
        {
            this.settings = settings;

            Width = 400;
            Height = 560;

            int y = 4;

            startBox = new CheckBox { Text = "Start", Left = 8, Top = y, AutoSize = true, Checked = settings.AutoStart };
            splitBox = new CheckBox { Text = "Split", Left = 90, Top = y, AutoSize = true, Checked = settings.AutoSplit };
            resetBox = new CheckBox { Text = "Reset", Left = 170, Top = y, AutoSize = true, Checked = settings.AutoReset };
            Controls.Add(startBox);
            Controls.Add(splitBox);
            Controls.Add(resetBox);

            startBox.CheckedChanged += delegate { settings.AutoStart = startBox.Checked; };
            splitBox.CheckedChanged += delegate { settings.AutoSplit = splitBox.Checked; };
            resetBox.CheckedChanged += delegate { settings.AutoReset = resetBox.Checked; };

            y += 30;
            Controls.Add(new Label { Text = "Category:", Left = 8, Top = y + 3, AutoSize = true });
            categoryBox = new ComboBox { Left = 80, Top = y, Width = 180, DropDownStyle = ComboBoxStyle.DropDownList };
            categoryBox.Items.AddRange(new object[] {
                "Round speedrun"
            });
            categoryBox.SelectedItem = settings.Category;
            if (categoryBox.SelectedIndex < 0) categoryBox.SelectedIndex = 0;
            Controls.Add(categoryBox);
            categoryBox.SelectedIndexChanged += delegate
            {
                if (categoryBox.SelectedItem != null)
                    settings.Category = categoryBox.SelectedItem.ToString();
            };

            y += 32;
            Controls.Add(new Label { Text = "Split on selected rounds.", Left = 8, Top = y, AutoSize = true });

            y += 26;
            Controls.Add(new Label { Text = "Max round:", Left = 8, Top = y + 3, AutoSize = true });
            maxRoundBox = new NumericUpDown { Left = 85, Top = y, Width = 60, Minimum = 1, Maximum = 255, Value = settings.MaxRound };
            Controls.Add(maxRoundBox);
            unlimitedBox = new CheckBox { Text = "Unlimited", Left = 155, Top = y + 3, AutoSize = true, Checked = settings.Unlimited };
            Controls.Add(unlimitedBox);

            maxRoundBox.ValueChanged += delegate { settings.MaxRound = (int)maxRoundBox.Value; RebuildRounds(); };
            unlimitedBox.CheckedChanged += delegate { settings.Unlimited = unlimitedBox.Checked; };

            y += 30;
            Controls.Add(new Label { Text = "Split timing:", Left = 8, Top = y + 3, AutoSize = true });
            splitTimingBox = new ComboBox { Left = 90, Top = y, Width = 110, DropDownStyle = ComboBoxStyle.DropDownList };
            splitTimingBox.Items.AddRange(new object[] { "Text fade", "Instant" });
            splitTimingBox.SelectedItem = settings.SplitTiming;
            if (splitTimingBox.SelectedIndex < 0) splitTimingBox.SelectedIndex = 0;
            Controls.Add(splitTimingBox);

            Controls.Add(new Label { Text = "Last split timing:", Left = 210, Top = y + 3, AutoSize = true });
            lastSplitTimingBox = new ComboBox { Left = 310, Top = y, Width = 80, DropDownStyle = ComboBoxStyle.DropDownList };
            lastSplitTimingBox.Items.AddRange(new object[] { "Text fade", "Instant" });
            lastSplitTimingBox.SelectedItem = settings.LastSplitTiming;
            if (lastSplitTimingBox.SelectedIndex < 0) lastSplitTimingBox.SelectedIndex = 0;
            Controls.Add(lastSplitTimingBox);

            splitTimingBox.SelectedIndexChanged += delegate
            {
                if (splitTimingBox.SelectedItem != null) settings.SplitTiming = splitTimingBox.SelectedItem.ToString();
            };
            lastSplitTimingBox.SelectedIndexChanged += delegate
            {
                if (lastSplitTimingBox.SelectedItem != null) settings.LastSplitTiming = lastSplitTimingBox.SelectedItem.ToString();
            };

            y += 30;
            Controls.Add(new Label { Text = "Split at rounds:", Left = 8, Top = y, AutoSize = true });

            y += 24;
            Button every5 = new Button { Text = "Every 5", Left = 8, Top = y, Width = 85 };
            Button every10 = new Button { Text = "Every 10", Left = 99, Top = y, Width = 85 };
            Button everyRound = new Button { Text = "Every round", Left = 190, Top = y, Width = 90 };
            Button none = new Button { Text = "None", Left = 286, Top = y, Width = 60 };
            Controls.Add(every5);
            Controls.Add(every10);
            Controls.Add(everyRound);
            Controls.Add(none);

            every5.Click += delegate { SelectEvery(5); };
            every10.Click += delegate { SelectEvery(10); };
            everyRound.Click += delegate { SelectEvery(1); };
            none.Click += delegate { settings.Rounds.Clear(); RebuildRounds(); };

            y += 32;
            roundsPanel = new FlowLayoutPanel
            {
                Left = 8,
                Top = y,
                Width = 380,
                Height = Math.Max(120, Height - y - 8),
                AutoScroll = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true
            };
            Controls.Add(roundsPanel);

            RebuildRounds();
        }

        private void SelectEvery(int step)
        {
            settings.Rounds.Clear();
            for (int i = step; i <= settings.MaxRound; i += step)
                settings.Rounds.Add(i);
            RebuildRounds();
        }

        private void RebuildRounds()
        {
            roundsPanel.SuspendLayout();

            while (roundsPanel.Controls.Count > 0)
            {
                Control c = roundsPanel.Controls[0];
                roundsPanel.Controls.RemoveAt(0);
                c.Dispose();
            }

            for (int i = 1; i <= settings.MaxRound; i++)
            {
                int round = i;
                CheckBox cb = new CheckBox
                {
                    Text = i.ToString(),
                    Checked = settings.Rounds.Contains(i),
                    AutoSize = true,
                    Width = 34,
                    Margin = new Padding(2)
                };
                cb.CheckedChanged += delegate
                {
                    if (cb.Checked) settings.Rounds.Add(round);
                    else settings.Rounds.Remove(round);
                };
                roundsPanel.Controls.Add(cb);
            }

            roundsPanel.ResumeLayout();
        }
    }
}
