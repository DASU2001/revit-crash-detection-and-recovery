using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyVersion("2.0.0.0")]

namespace RevitWatch
{
    internal static class Native
    {
        [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", SetLastError = true)]
        internal static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);

        [DllImport("user32.dll")]
        internal static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        [DllImport("user32.dll")]
        internal static extern bool IsHungAppWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        internal static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        internal static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        internal static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll", EntryPoint = "FindWindowW", CharSet = CharSet.Unicode)]
        internal static extern IntPtr FindWindow(string cls, string title);

        [DllImport("user32.dll", EntryPoint = "GetWindowTextW", CharSet = CharSet.Unicode)]
        internal static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int maxCount);

        [DllImport("user32.dll")]
        internal static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO info);

        [DllImport("user32.dll")]
        internal static extern bool IsIconic(IntPtr hWnd);

        [StructLayout(LayoutKind.Sequential)]
        internal struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        internal struct GUITHREADINFO
        {
            public uint cbSize;
            public uint flags;
            public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret;
            public RECT rcCaret;
        }
    }

    internal class Pulse
    {
        public uint Magic, Proto, Year, Pid, Seq, Flags, PathLen;
        public long BeatUtc, SavingSinceUtc, LastSavedUtc;
        public string ModelPath = "";
        public bool Saving { get { return (Flags & 2) != 0; } }
        public bool Modified { get { return (Flags & 1) != 0; } }
    }

    internal static class PulseReader
    {
        private const uint MAGIC = 0x52555031;
        private const int OFF_MAGIC = 0, OFF_PROTO = 4, OFF_YEAR = 8, OFF_PID = 12, OFF_SEQ = 16;
        private const int OFF_FLAGS = 20, OFF_BEAT = 24, OFF_SAVING = 32, OFF_SAVED = 40, OFF_PATHLEN = 48, OFF_PATH = 52;
        private const int MMF_SIZE = 1024, MAX_CHARS = 260;

        internal static bool TryRead(uint pid, out Pulse p)
        {
            p = null;
            try
            {
                using (MemoryMappedFile mmf = MemoryMappedFile.OpenExisting("Local\\RevitPulse_" + pid.ToString(), MemoryMappedFileRights.Read))
                using (MemoryMappedViewAccessor v = mmf.CreateViewAccessor(0, MMF_SIZE, MemoryMappedFileAccess.Read))
                {
                    long beat = v.ReadInt64(OFF_BEAT);
                    uint magic = v.ReadUInt32(OFF_MAGIC);
                    if (magic != MAGIC || beat <= 0) return false;
                    p = new Pulse();
                    p.Magic = magic; p.Proto = v.ReadUInt32(OFF_PROTO);
                    p.Year = v.ReadUInt32(OFF_YEAR); p.Pid = v.ReadUInt32(OFF_PID);
                    p.Seq = v.ReadUInt32(OFF_SEQ); p.Flags = v.ReadUInt32(OFF_FLAGS);
                    p.BeatUtc = beat; p.SavingSinceUtc = v.ReadInt64(OFF_SAVING);
                    p.LastSavedUtc = v.ReadInt64(OFF_SAVED); p.PathLen = v.ReadUInt32(OFF_PATHLEN);
                    int chars = (int)Math.Min(p.PathLen, (uint)MAX_CHARS);
                    if (chars > 0)
                    {
                        byte[] buf = new byte[chars * 2];
                        v.ReadArray(OFF_PATH, buf, 0, buf.Length);
                        p.ModelPath = Encoding.Unicode.GetString(buf).TrimEnd('\0');
                    }
                    return p.Pid == pid;
                }
            }
            catch { return false; }
        }

        private static MemoryMappedFile _syntheticKeepAlive;

        internal static void ReleaseSynthetic()
        {
            try { if (_syntheticKeepAlive != null) { _syntheticKeepAlive.Dispose(); _syntheticKeepAlive = null; } } catch { }
        }

        internal static bool WriteSynthetic(uint pid, uint year, uint seq, uint flags, long beatUtc, string model)
        {
            try
            {
                // Keep the MMF alive after writing: Windows deletes a named mapping
                // as soon as the last handle is closed.
                if (_syntheticKeepAlive != null) ReleaseSynthetic();
                _syntheticKeepAlive = MemoryMappedFile.CreateOrOpen("Local\\RevitPulse_" + pid.ToString(), MMF_SIZE);
                using (MemoryMappedViewAccessor v = _syntheticKeepAlive.CreateViewAccessor(0, MMF_SIZE, MemoryMappedFileAccess.Write))
                {
                    v.Write(OFF_PROTO, (uint)1);
                    v.Write(OFF_YEAR, year);
                    v.Write(OFF_PID, pid);
                    v.Write(OFF_SEQ, seq);
                    v.Write(OFF_FLAGS, flags);
                    v.Write(OFF_SAVING, (long)0);
                    v.Write(OFF_SAVED, (long)0);
                    byte[] buf = new byte[MAX_CHARS * 2];
                    if (!string.IsNullOrEmpty(model))
                    {
                        byte[] b = Encoding.Unicode.GetBytes(model);
                        int len = Math.Min(b.Length, buf.Length);
                        Buffer.BlockCopy(b, 0, buf, 0, len);
                        v.Write(OFF_PATHLEN, len / 2);
                    }
                    else v.Write(OFF_PATHLEN, 0);
                    v.WriteArray(OFF_PATH, buf, 0, buf.Length);
                    v.Write(OFF_MAGIC, MAGIC);
                    v.Write(OFF_BEAT, beatUtc);
                }
                return true;
            }
            catch { return false; }
        }
    }

    internal class Sample
    {
        public Process Proc;
        public int Pid;
        public IntPtr MainHwnd;
        public uint UiTid;
        public bool HasPulse;
        public Pulse Pulse;
        public double BeatAgeSec = -1;
        public double PumpRttMs = -1;
        public bool PumpOk;
        public bool HungFlag;
        public bool ModalByGui;
        public string ModalTitle = "";
        public double UiCpuSec = -1;
        public double UiCpuDelta;
        public double UptimeSec;
    }

    internal class Program
    {
        private const int TICK_MS = 2000;
        private const double BEAT_STALE_SEC = 3.0;
        private const double BEAT_DEAD_SEC = 6.0;
        private const double PUMP_TIMEOUT_MS = 1500;
        private const double UI_CPU_BUSY = 0.25;
        private const int ENTER_BAD = 4;
        private const int EXIT_BAD = 2;
        private const int BALLOON_COOLDOWN_SEC = 60;
        private const int RESCUE_MAX_MIN = 30;
        private const int BACKUP_KEEP_MAX = 10;
        private const int RING_MAX = 60;
        private const string WINDOW_TITLE = "RevitWatch";
        private static string StateText(string s)
        {
            return L("state." + s);
        }

        private static Dictionary<string, string> _strings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static string _lang = "zh";

        private static void LoadLang(string lang)
        {
            _lang = (lang == "en") ? "en" : "zh";
            _strings.Clear();
            string file = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "lang", _lang + ".txt");
            if (!File.Exists(file)) return;
            try
            {
                foreach (string line in File.ReadAllLines(file, Encoding.UTF8))
                {
                    if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#")) continue;
                    int i = line.IndexOf('=');
                    if (i > 0) _strings[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                }
            }
            catch { }
        }

        private static string L(string key, params object[] args)
        {
            string v;
            if (!_strings.TryGetValue(key, out v)) v = key;
            return (args == null || args.Length == 0) ? v : string.Format(v, args);
        }

        private static Mutex _mutex;
        private static Form _form;
        private static System.Windows.Forms.Timer _timer;
        private static NotifyIcon _tray;
        private static Icon _iconGray, _iconGreen, _iconAmber, _iconRed;
        private static Label _lblState, _lblEvidence, _lblAdvice, _lblStatus, _lblLang;
        private static Button _btnRescue;
        private static ComboBox _langBox;
        private static ToolStripItem _menuShow, _menuExit;
        private static int _badCount, _okCount, _lastTid, _recoveredTicks;
        private static double _lastUiCpu = -1, _lastPid = -1;
        private static DateTime _stateSince = DateTime.Now, _lastBalloon = DateTime.MinValue, _rescueStartedAt = DateTime.MinValue;
        private static string _lastState = "", _lastAdvice = "", _lastEvidence = "";
        private static int _lastElapsedSec = 0;
        private static string _eventLog = Path.Combine(Path.GetTempPath(), "revit_watch_events.jsonl");
        private static string _stateFile = Path.Combine(Path.GetTempPath(), "revit_watch_state.json");
        private static List<string> _ring = new List<string>();
        private static List<double> _rttHist = new List<double>();
        private static EvidenceSnapshot _ev = new EvidenceSnapshot();
        private static bool _rescueOn, _rescueBusy, _sawHang, _backupPending, _evBusy, _allowExit;
        private static string _backupDir = "", _backupModel = "";

        [STAThread]
        private static void Main(string[] args)
        {
            if (args != null && args.Length > 0 && args[0].Equals("-SelfTest", StringComparison.OrdinalIgnoreCase))
            {
                RunSelfTest();
                return;
            }
            bool created;
            _mutex = new Mutex(true, "Local\\RevitWatch_SingleInstance", out created);
            if (!created)
            {
                IntPtr existing = Native.FindWindow(null, WINDOW_TITLE);
                if (existing != IntPtr.Zero)
                {
                    Native.ShowWindow(existing, 9);
                    Native.SetForegroundWindow(existing);
                }
                return;
            }
            Application.EnableVisualStyles();
            LoadState();
            LoadLang(_lang);
            BuildUi();
            Application.Run(_form);
        }

        private static Icon MakeIcon(Color c)
        {
            try
            {
                using (Bitmap b = new Bitmap(16, 16))
                {
                    using (Graphics g = Graphics.FromImage(b)) { g.Clear(c); }
                    return Icon.FromHandle(b.GetHicon());
                }
            }
            catch { return SystemIcons.Application; }
        }

        private static void BuildUi()
        {
            _iconGray = MakeIcon(Color.Gray);
            _iconGreen = MakeIcon(Color.SeaGreen);
            _iconAmber = MakeIcon(Color.DarkOrange);
            _iconRed = MakeIcon(Color.Firebrick);

            _form = new Form();
            _form.Text = WINDOW_TITLE;
            _form.Size = new Size(780, 480);
            _form.StartPosition = FormStartPosition.CenterScreen;
            _form.FormBorderStyle = FormBorderStyle.FixedDialog;
            _form.MaximizeBox = false;
            _form.Font = new Font("Segoe UI", 9);

            _lblState = new Label(); _lblState.Location = new Point(16, 14); _lblState.Size = new Size(720, 34);
            _lblState.Font = new Font("Segoe UI", 14, FontStyle.Bold);
            _lblState.Text = L("ui.initializing");
            _form.Controls.Add(_lblState);

            _lblEvidence = new Label(); _lblEvidence.Location = new Point(16, 56); _lblEvidence.Size = new Size(730, 100);
            _form.Controls.Add(_lblEvidence);

            _lblAdvice = new Label(); _lblAdvice.Location = new Point(16, 164); _lblAdvice.Size = new Size(730, 40);
            _form.Controls.Add(_lblAdvice);

            _btnRescue = new Button(); _btnRescue.Text = L("ui.armRescue");
            _btnRescue.Location = new Point(16, 212); _btnRescue.Size = new Size(300, 36);
            _btnRescue.Click += OnRescueClick;
            _form.Controls.Add(_btnRescue);

            _lblStatus = new Label(); _lblStatus.Location = new Point(16, 258); _lblStatus.Size = new Size(730, 130);
            _lblStatus.Text = L("ui.statusIntro");
            _form.Controls.Add(_lblStatus);

            _lblLang = new Label();
            _lblLang.Location = new Point(16, 402);
            _lblLang.Size = new Size(60, 24);
            _form.Controls.Add(_lblLang);

            _langBox = new ComboBox();
            _langBox.DropDownStyle = ComboBoxStyle.DropDownList;
            _langBox.Location = new Point(76, 398);
            _langBox.Size = new Size(120, 24);
            _langBox.Items.Add(L("ui.langZh"));
            _langBox.Items.Add(L("ui.langEn"));
            _langBox.SelectedIndex = (_lang == "en") ? 1 : 0;
            _langBox.SelectedIndexChanged += delegate
            {
                string next = (_langBox.SelectedIndex == 1) ? "en" : "zh";
                if (next == _lang) return;
                LoadLang(next);
                SaveState();
                ApplyLanguage();
            };
            _form.Controls.Add(_langBox);

            ContextMenuStrip menu = new ContextMenuStrip();
            _menuShow = menu.Items.Add(L("ui.trayShow"));
            _menuShow.Click += delegate { _form.Show(); _form.BringToFront(); };
            _menuExit = menu.Items.Add(L("ui.trayExit"));
            _menuExit.Click += delegate { _allowExit = true; _tray.Visible = false; Application.Exit(); };

            _tray = new NotifyIcon();
            _tray.Icon = _iconGray;
            _tray.Text = "RevitWatch";
            _tray.Visible = true;
            _tray.ContextMenuStrip = menu;
            _tray.DoubleClick += delegate { _form.Show(); _form.BringToFront(); };

            _form.FormClosing += delegate(object snd, FormClosingEventArgs ce)
            {
                if (!_allowExit) { ce.Cancel = true; _form.Hide(); }
            };
            _form.Resize += delegate
            {
                if (_form.WindowState == FormWindowState.Minimized) { _form.Hide(); }
            };
            _form.FormClosed += delegate { _timer.Stop(); _tray.Visible = false; _tray.Dispose(); };

            _timer = new System.Windows.Forms.Timer(); _timer.Interval = TICK_MS; _timer.Tick += OnTick; _timer.Start();
            OnTick(null, null);
        }

        private static void LoadState()
        {
            try
            {
                if (!File.Exists(_stateFile)) return;
                string t = File.ReadAllText(_stateFile);
                string b = ExtractJson(t, "backupDir");
                string m = ExtractJson(t, "backupModel");
                string lg = ExtractJson(t, "lang");
                if (!string.IsNullOrEmpty(b) && Directory.Exists(b)) _backupDir = b;
                if (!string.IsNullOrEmpty(m) && File.Exists(m)) _backupModel = m;
                _lang = (lg == "en") ? "en" : "zh";
            }
            catch { }
        }

        private static void SaveState()
        {
            try
            {
                string json = "{\"backupDir\":\"" + EscapeJson(_backupDir) + "\",\"backupModel\":\"" + EscapeJson(_backupModel) + "\",\"lang\":\"" + _lang + "\",\"ts\":\"" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\"}";
                File.WriteAllText(_stateFile, json, new UTF8Encoding(false));
            }
            catch { }
        }

        private static void PruneBackups(string root)
        {
            try
            {
                if (!Directory.Exists(root)) return;
                List<string> names = new List<string>();
                foreach (string d in Directory.GetDirectories(root))
                {
                    string n = Path.GetFileName(d);
                    DateTime dt;
                    if (n.Length == 15 && DateTime.TryParseExact(n, "yyyyMMdd_HHmmss",
                        System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out dt))
                        names.Add(n);
                }
                names.Sort(StringComparer.Ordinal);
                int remove = names.Count - BACKUP_KEEP_MAX;
                for (int i = 0; i < remove; i++)
                {
                    try { Directory.Delete(Path.Combine(root, names[i]), true); }
                    catch { }
                }
            }
            catch { }
        }

        private static void ApplyLanguage()
        {
            try
            {
                _lblLang.Text = L("ui.language");
                _langBox.Items[0] = L("ui.langZh");
                _langBox.Items[1] = L("ui.langEn");
                _menuShow.Text = L("ui.trayShow");
                _menuExit.Text = L("ui.trayExit");
                _btnRescue.Text = _rescueOn ? L("ui.stopRescue") : L("ui.armRescue");
                _lblState.Text = StateText(_lastState) + "   " + DateTime.Now.ToString("HH:mm:ss") + L("ui.elapsed", _lastElapsedSec);
                _lblEvidence.Text = _lastEvidence;
                _lblAdvice.Text = _lastAdvice;
                _lblStatus.Text = L("ui.statusIntro");
                _tray.Text = L("ui.trayPrefix") + StateText(_lastState);
            }
            catch { }
        }

        private static string EscapeJson(string s)
        {
            if (s == null) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", " ").Replace("\n", " ");
        }

        private static string ExtractJson(string json, string key)
        {
            try
            {
                string pat = "\"" + key + "\":\"";
                int i = json.IndexOf(pat, StringComparison.Ordinal);
                if (i < 0) return "";
                i += pat.Length;
                int j = json.IndexOf('"', i);
                return j > i ? json.Substring(i, j - i) : "";
            }
            catch { return ""; }
        }

        private static string GetWindowTitle(IntPtr h)
        {
            try
            {
                StringBuilder sb = new StringBuilder(512);
                if (Native.GetWindowText(h, sb, sb.Capacity) > 0) return sb.ToString();
            }
            catch { }
            return "";
        }

        private static Sample Collect()
        {
            Sample s = new Sample();
            Process[] procs = Process.GetProcessesByName("Revit");
            if (procs == null || procs.Length == 0) return s;

            IntPtr fg = Native.GetForegroundWindow();
            uint fgPid = 0;
            if (fg != IntPtr.Zero) Native.GetWindowThreadProcessId(fg, out fgPid);

            Process chosen = null;
            foreach (Process p in procs)
                if (fgPid != 0 && (uint)p.Id == fgPid) { chosen = p; break; }
            if (chosen == null)
            {
                int bestAge = int.MaxValue;
                foreach (Process p in procs)
                {
                    Pulse tmp;
                    if (PulseReader.TryRead((uint)p.Id, out tmp))
                    {
                        long now = DateTime.UtcNow.Ticks;
                        int age = (int)((now - tmp.BeatUtc) / 10000000);
                        if (age < bestAge) { bestAge = age; chosen = p; s.HasPulse = true; s.Pulse = tmp; }
                    }
                }
            }
            if (chosen == null)
            {
                foreach (Process p in procs)
                {
                    try { if (p.MainWindowHandle != IntPtr.Zero && !string.IsNullOrEmpty(p.MainWindowTitle)) { chosen = p; break; } }
                    catch { }
                }
            }
            if (chosen == null) return s;

            if (!s.HasPulse)
            {
                Pulse tmp;
                if (PulseReader.TryRead((uint)chosen.Id, out tmp)) { s.HasPulse = true; s.Pulse = tmp; }
            }
            s.Proc = chosen; s.Pid = chosen.Id;
            long nowTicks = DateTime.UtcNow.Ticks;
            if (s.HasPulse) s.BeatAgeSec = (nowTicks - s.Pulse.BeatUtc) / 10000000.0;

            try { s.MainHwnd = chosen.MainWindowHandle; } catch { }
            try { s.UptimeSec = (DateTime.Now - chosen.StartTime).TotalSeconds; } catch { }
            if (s.MainHwnd != IntPtr.Zero)
            {
                uint pid;
                s.UiTid = Native.GetWindowThreadProcessId(s.MainHwnd, out pid);
                s.HungFlag = Native.IsHungAppWindow(s.MainHwnd);
                Stopwatch sw = Stopwatch.StartNew();
                IntPtr res;
                IntPtr r = Native.SendMessageTimeout(s.MainHwnd, 0, IntPtr.Zero, IntPtr.Zero, 2, (uint)PUMP_TIMEOUT_MS, out res);
                sw.Stop();
                s.PumpRttMs = sw.Elapsed.TotalMilliseconds;
                s.PumpOk = r != IntPtr.Zero;
                if (s.UiTid != 0)
                {
                    Native.GUITHREADINFO gi = new Native.GUITHREADINFO();
                    gi.cbSize = (uint)Marshal.SizeOf(typeof(Native.GUITHREADINFO));
                    if (Native.GetGUIThreadInfo(s.UiTid, ref gi))
                    {
                        s.ModalByGui = (gi.hwndCapture != IntPtr.Zero || gi.hwndMenuOwner != IntPtr.Zero || gi.hwndMoveSize != IntPtr.Zero);
                        if (gi.hwndActive != IntPtr.Zero && gi.hwndActive != s.MainHwnd) s.ModalTitle = GetWindowTitle(gi.hwndActive);
                    }
                }
            }
            if (s.UiTid != 0)
            {
                try
                {
                    foreach (ProcessThread t in chosen.Threads)
                        if (t.Id == (int)s.UiTid) { s.UiCpuSec = t.TotalProcessorTime.TotalSeconds; break; }
                }
                catch { }
            }
            return s;
        }

        private static double GetRttBaseline()
        {
            if (_rttHist.Count < 8) return 200;
            List<double> sorted = new List<double>(_rttHist);
            sorted.Sort();
            double p95 = sorted[(int)Math.Min(sorted.Count - 1, sorted.Count * 0.95)];
            return Math.Min(1000, Math.Max(200, p95 * 3));
        }

        private static string Evaluate(Sample s, double nowT)
        {
            if (s.Proc == null) { _badCount = 0; _okCount = 0; _lastTid = 0; _lastUiCpu = -1; return "NOT_RUNNING|" + L("ev.noRevitProcess") + "|" + L("advice.notRunning"); }

            if (s.UiCpuSec >= 0)
            {
                if ((int)s.UiTid == _lastTid && _lastPid == s.Pid && _lastUiCpu >= 0) s.UiCpuDelta = s.UiCpuSec - _lastUiCpu;
                _lastUiCpu = s.UiCpuSec; _lastTid = (int)s.UiTid; _lastPid = s.Pid;
            }
            else { _lastUiCpu = -1; _lastTid = (int)s.UiTid; _lastPid = s.Pid; }

            if (s.PumpOk && s.PumpRttMs >= 0)
            {
                _rttHist.Add(s.PumpRttMs);
                while (_rttHist.Count > 40) _rttHist.RemoveAt(0);
            }
            double rttBase = GetRttBaseline();

            string ev = string.Format("PID={0}  heartbeat={1}  beatAge={2}  pump={3} ({4}ms, base={5:0}ms)  hungFlag={6}  modal={7}{8}  uiCpuDelta={9}s",
                s.Pid,
                s.HasPulse ? ("alive seq=" + s.Pulse.Seq + " yr=" + s.Pulse.Year) : "MISSING (fallback)",
                s.BeatAgeSec < 0 ? "--" : s.BeatAgeSec.ToString("F1") + "s",
                s.PumpOk ? "pass" : "timeout",
                s.PumpRttMs < 0 ? "--" : s.PumpRttMs.ToString("F0"),
                rttBase,
                s.HungFlag ? "yes" : "no",
                s.ModalByGui ? "yes" : "no",
                string.IsNullOrEmpty(s.ModalTitle) ? "" : (" [" + s.ModalTitle + "]"),
                s.UiCpuDelta < 0 ? "--" : s.UiCpuDelta.ToString("F3"));

            if (s.HasPulse)
            {
                ev += "  model=" + (string.IsNullOrEmpty(s.Pulse.ModelPath) ? "(none)" : Path.GetFileName(s.Pulse.ModelPath));
                ev += "  modified=" + (s.Pulse.Modified ? "YES" : "no");
                if (s.Pulse.Saving) ev += "  savingSince=" + DateTime.FromBinary(s.Pulse.SavingSinceUtc).ToString("HH:mm:ss");
            }

            if (s.UptimeSec < 120) return "STARTING|" + ev + "|" + L("advice.starting");
            if (s.HasPulse && s.Pulse.Saving) return "SAVING|" + ev + "|" + L("advice.saving");

            bool uiBusy = s.UiCpuDelta >= UI_CPU_BUSY;
            bool beatDead = s.HasPulse && s.BeatAgeSec >= BEAT_DEAD_SEC;
            bool pumpStall = !s.PumpOk || (s.PumpRttMs >= Math.Min(PUMP_TIMEOUT_MS * 0.8, rttBase));

            string state, advice;
            if (!pumpStall)
            {
                _badCount = 0; _okCount++;
                state = (s.PumpRttMs > rttBase) ? "DEGRADED" : "HEALTHY";
                if (beatDead) advice = L("advice.idleBeat");
                else advice = (state == "DEGRADED") ? L("advice.degraded") : L("advice.healthy");
            }
            else if (uiBusy)
            {
                _badCount++; _okCount = 0;
                state = "BUSY_COMPUTING";
                advice = L("advice.busy");
            }
            else if (s.HasPulse && beatDead)
            {
                _badCount++; _okCount = 0;
                state = (_badCount >= ENTER_BAD) ? "CONFIRMED_HANG" : "SUSPECT_HANG";
                advice = L("advice.hang");
            }
            else if (!s.HasPulse)
            {
                _badCount++; _okCount = 0;
                state = (_badCount >= ENTER_BAD) ? "SUSPECT_HANG_FALLBACK" : "OBSERVING";
                advice = L("advice.fallback");
            }
            else
            {
                _badCount = 0; _okCount++;
                state = "HEALTHY";
                advice = L("advice.alive");
            }
            if (_okCount >= EXIT_BAD) _badCount = 0;
            return state + "|" + ev + "|" + advice;
        }

        private static void RefreshEvidence(object unused)
        {
            if (_evBusy) return;
            _evBusy = true;
            try
            {
                EvidenceSnapshot e = new EvidenceSnapshot();
                e.JournalHint = EvidenceCollector.ReadJournalTail();
                int tdr, hang;
                EvidenceCollector.CollectSystemEvents(out tdr, out hang);
                e.Tdr24h = tdr; e.Hang24h = hang;
                e.Updated = DateTime.Now;
                _ev = e;
            }
            catch { }
            finally { _evBusy = false; }
        }

        private static void LogState(string state, string evidence, bool dumpRing = false)
        {
            try
            {
                string json = "{\"ts\":\"" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") +
                    "\",\"state\":\"" + EscapeJson(state) + "\",\"evidence\":\"" + EscapeJson(evidence) + "\"}\r\n";
                File.AppendAllText(_eventLog, json, new UTF8Encoding(false));
                if (dumpRing)
                {
                    StringBuilder sb = new StringBuilder();
                    for (int i = 0; i < _ring.Count; i++) sb.Append("{\"ts\":\"context\",\"state\":\"RING\",\"evidence\":\"" + EscapeJson(_ring[i]) + "\"}\r\n");
                    File.AppendAllText(_eventLog, sb.ToString(), new UTF8Encoding(false));
                }
                FileInfo fi = new FileInfo(_eventLog);
                if (fi.Length > 2 * 1024 * 1024)
                {
                    string[] all = File.ReadAllLines(_eventLog);
                    int keep = Math.Max(0, all.Length - 400);
                    StringBuilder sb = new StringBuilder();
                    for (int i = keep; i < all.Length; i++) sb.Append(all[i]).Append("\r\n");
                    File.WriteAllText(_eventLog, sb.ToString(), new UTF8Encoding(false));
                }
            }
            catch { }
        }

        private static void OnTick(object sender, EventArgs e)
        {
            try
            {
                Sample s = Collect();
                double nowT = (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;
                string[] parts = Evaluate(s, nowT).Split('|');
                string state = parts[0], ev = parts[1], advice = parts[2];

                if (_ev.Updated == DateTime.MinValue || (DateTime.Now - _ev.Updated).TotalSeconds > 15)
                    ThreadPool.QueueUserWorkItem(RefreshEvidence);

                string evFull = ev;
                if (_ev.Updated != DateTime.MinValue)
                    evFull += "  |  journal=" + (string.IsNullOrEmpty(_ev.JournalHint) ? "--" : (_ev.JournalHint.Length > 90 ? _ev.JournalHint.Substring(0, 90) : _ev.JournalHint))
                             + "  tdr24h=" + _ev.Tdr24h + "  hang24h=" + _ev.Hang24h;

                Color c = Color.Gray; Icon ic = _iconGray;
                if (state == "HEALTHY") { c = Color.SeaGreen; ic = _iconGreen; }
                else if (state == "DEGRADED" || state == "BUSY_COMPUTING" || state == "SAVING") { c = Color.DarkOrange; ic = _iconAmber; }
                else if (state == "SUSPECT_HANG" || state == "SUSPECT_HANG_FALLBACK" || state == "OBSERVING") { c = Color.Goldenrod; ic = _iconAmber; }
                else if (state == "CONFIRMED_HANG") { c = Color.Firebrick; ic = _iconRed; }

                _lastElapsedSec = (int)(DateTime.Now - _stateSince).TotalSeconds;
                _lblState.ForeColor = c;
                _lblState.Text = StateText(state) + "   " + DateTime.Now.ToString("HH:mm:ss") + L("ui.elapsed", _lastElapsedSec);
                _lblEvidence.Text = evFull;
                _lblAdvice.Text = advice;
                _lastEvidence = evFull;
                _lastAdvice = advice;
                _tray.Icon = ic;

                if (state != _lastState)
                {
                    bool dumpRing = (state == "CONFIRMED_HANG");
                    LogState(state, evFull, dumpRing);
                    if (state == "CONFIRMED_HANG" && (DateTime.Now - _lastBalloon).TotalSeconds >= BALLOON_COOLDOWN_SEC)
                    {
                        _tray.ShowBalloonTip(5000, "RevitWatch", L("ui.balloon"), ToolTipIcon.Warning);
                        _lastBalloon = DateTime.Now;
                    }
                    _lastState = state; _stateSince = DateTime.Now;
                }
                _ring.Add(DateTime.Now.ToString("HH:mm:ss") + " " + state + " " + ev);
                while (_ring.Count > RING_MAX) _ring.RemoveAt(0);
                _tray.Text = L("ui.trayPrefix") + StateText(state);

                if (_ev.Updated != DateTime.MinValue && state == "CONFIRMED_HANG" && string.IsNullOrEmpty(_ev.WaitChain))
                {
                    uint tid = s.UiTid;
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        try { _ev.WaitChain = EvidenceCollector.GetWaitChainSummary(tid); }
                        catch { }
                    });
                }
                if (state == "CONFIRMED_HANG" && !string.IsNullOrEmpty(_ev.WaitChain))
                    _lblAdvice.Text = advice + L("ui.waitChain") + _ev.WaitChain;

                if (_rescueOn && !_rescueBusy && !_backupPending) RunRescueStep(s, state);
            }
            catch (Exception ex) { _lblStatus.Text = L("ui.samplingError") + ex.Message; }
        }

        private static void CreateBackupAsync(Sample s)
        {
            _backupPending = true;
            _btnRescue.Enabled = false;
            _lblStatus.Text = L("rescue.backingUp");
            int pid = s.Pid;
            string model = s.HasPulse ? s.Pulse.ModelPath : "";
            ThreadPool.QueueUserWorkItem(delegate
            {
                string dir = "";
                string modelOk = "";
                try
                {
                    string backupRoot = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "revit_rescue_backup");
                    dir = Path.Combine(backupRoot, DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                    Directory.CreateDirectory(dir);
                    PruneBackups(backupRoot);
                    string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Autodesk", "Revit");
                    string newest = null; DateTime newestT = DateTime.MinValue;
                    foreach (string f in Directory.GetFiles(root, "journal.*.txt", SearchOption.AllDirectories))
                    {
                        DateTime t = File.GetLastWriteTimeUtc(f);
                        if (t > newestT) { newestT = t; newest = f; }
                    }
                    if (newest != null)
                    {
                        using (FileStream src = new FileStream(newest, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        using (FileStream dst = File.Create(Path.Combine(dir, "journal_backup.txt")))
                        {
                            src.CopyTo(dst);
                        }
                    }
                    if (!string.IsNullOrEmpty(model) && File.Exists(model))
                    {
                        string dst = Path.Combine(dir, Path.GetFileName(model));
                        File.Copy(model, dst, true);
                        if (new FileInfo(dst).Length == new FileInfo(model).Length) modelOk = model;
                    }
                    string yr = "";
                    try
                    {
                        Pulse p;
                        if (PulseReader.TryRead((uint)pid, out p) && p.Year >= 2018 && p.Year <= 2025) yr = p.Year.ToString();
                    }
                    catch { }
                    if (!string.IsNullOrEmpty(yr))
                    {
                        string au = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Autodesk", "Revit", "Autodesk Revit " + yr, "Autosave");
                        if (Directory.Exists(au))
                        {
                            string[] files = Directory.GetFiles(au, "*.rvt");
                            Array.Sort(files, delegate(string a, string b) { return File.GetLastWriteTimeUtc(b).CompareTo(File.GetLastWriteTimeUtc(a)); });
                            int take = Math.Min(2, files.Length);
                            if (take > 0)
                            {
                                string auDst = Path.Combine(dir, "Autosave");
                                Directory.CreateDirectory(auDst);
                                for (int i = 0; i < take; i++) File.Copy(files[i], Path.Combine(auDst, Path.GetFileName(files[i])), true);
                            }
                        }
                    }
                }
                catch { }
                _backupDir = dir;
                _backupModel = modelOk;
                SaveState();
                _backupPending = false;
                try
                {
                    if (!string.IsNullOrEmpty(modelOk))
                    {
                        _rescueOn = true; _sawHang = false; _recoveredTicks = 0;
                        _rescueStartedAt = DateTime.Now;
                        _btnRescue.Text = L("ui.stopRescue");
                        _lblStatus.Text = L("rescue.armed", modelOk, dir);
                    }
                    else
                    {
                        _lblStatus.Text = L("rescue.backupFailed", dir);
                    }
                    _btnRescue.Enabled = true;
                }
                catch { }
            });
        }

        private static bool JournalHasSave()
        {
            try
            {
                string hint = EvidenceCollector.ReadJournalTail();
                return hint != null && hint.IndexOf("SAVE_IN_JOURNAL", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch { return false; }
        }

        private static void RunRescueStep(Sample s, string state)
        {
            if (s.Proc == null)
            {
                _rescueOn = false; _sawHang = false; _recoveredTicks = 0;
                _btnRescue.Text = L("ui.armRescue");
                _lblStatus.Text = L("rescue.restarted", _backupDir);
                LogState("REVIT_RESTARTED", "rescue auto-disabled");
                return;
            }
            if ((DateTime.Now - _rescueStartedAt).TotalMinutes >= RESCUE_MAX_MIN)
            {
                _rescueOn = false; _sawHang = false; _recoveredTicks = 0;
                _btnRescue.Text = L("ui.armRescue");
                _lblStatus.Text = L("rescue.timeout", RESCUE_MAX_MIN, _backupDir);
                return;
            }
            if (state == "SAVING") { _recoveredTicks = 0; _lblStatus.Text = L("rescue.savingWait", _backupDir); return; }

            if (state == "SUSPECT_HANG" || state == "CONFIRMED_HANG" || state == "SUSPECT_HANG_FALLBACK")
            {
                _sawHang = true; _recoveredTicks = 0;
                _lblStatus.Text = L("rescue.hangObserved", DateTime.Now.ToString("HH:mm:ss"), _backupDir);
                return;
            }
            if (!_sawHang)
            {
                _lblStatus.Text = L("rescue.armedNoHang", _backupDir);
                return;
            }
            if (state != "HEALTHY" && state != "DEGRADED") { _recoveredTicks = 0; _lblStatus.Text = L("rescue.watching", _backupDir); return; }

            _recoveredTicks++;
            if (_recoveredTicks < 2) { _lblStatus.Text = L("rescue.confirming", _recoveredTicks, _backupDir); return; }
            if (string.IsNullOrEmpty(_backupModel)) { _lblStatus.Text = L("rescue.noBackup", _backupDir); return; }

            _rescueBusy = true;
            try
            {
                long before = File.GetLastWriteTimeUtc(_backupModel).Ticks;
                if (Native.SetForegroundWindow(s.MainHwnd))
                {
                    Thread.Sleep(200);
                    if (Native.GetForegroundWindow() == s.MainHwnd)
                    {
                        SendKeys.SendWait("^s");
                        Thread.Sleep(900);
                        if (Native.GetForegroundWindow() != s.MainHwnd)
                        {
                            _lblStatus.Text = L("rescue.foregroundChanged", _backupDir);
                            return;
                        }
                        long after = File.GetLastWriteTimeUtc(_backupModel).Ticks;
                        bool saved = (after != before) || JournalHasSave();
                        if (saved)
                        {
                            _rescueOn = false; _sawHang = false; _recoveredTicks = 0;
                            _btnRescue.Text = L("ui.armRescue");
                            _lblStatus.Text = L("rescue.verified", _backupDir);
                            LogState("SAVE_VERIFIED", _backupModel);
                        }
                        else _lblStatus.Text = L("rescue.unverified", _backupDir);
                    }
                    else _lblStatus.Text = L("rescue.notRevit", _backupDir);
                }
                else _lblStatus.Text = L("rescue.cannotForeground", _backupDir);
            }
            finally { _rescueBusy = false; }
        }

        private static void OnRescueClick(object sender, EventArgs e)
        {
            if (!_rescueOn)
            {
                Sample s = Collect();
                string model = (s.HasPulse) ? s.Pulse.ModelPath : "";
                if (string.IsNullOrEmpty(model) || !File.Exists(model))
                {
                    MessageBox.Show(L("rescue.noModel"), "RevitWatch", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                CreateBackupAsync(s);
            }
            else
            {
                _rescueOn = false; _sawHang = false; _recoveredTicks = 0;
                _btnRescue.Text = L("ui.armRescue");
                _lblStatus.Text = L("rescue.stopped");
            }
        }

        private static void RunSelfTest()
        {
            string log = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "selftest.log");
            string log2 = Path.Combine(Path.GetTempPath(), "revit_watch_selftest.log");
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("=== RevitWatch SelfTest " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ===");
            try
            {
                uint fakePid = (uint)(Process.GetCurrentProcess().Id + 500000);
                long now = DateTime.UtcNow.Ticks;
                bool ok1 = PulseReader.WriteSynthetic(fakePid, 2019, 1, 0, now, "C:\\Fake\\SelfTest.rvt");
                Pulse rd;
                bool ok2 = PulseReader.TryRead(fakePid, out rd);
                sb.AppendLine("1) MMF write=" + ok1 + " read=" + ok2 + " year=" + (rd == null ? 0 : rd.Year) + " model=" + (rd == null ? "" : rd.ModelPath));
                if (rd == null) throw new Exception("Synthetic MMF read failed");
                _badCount = 0; _okCount = 0; _lastUiCpu = -1; _lastTid = 0;
                Sample s = new Sample();
                s.Proc = Process.GetCurrentProcess(); s.Pid = (int)fakePid; s.UiTid = 1; s.UptimeSec = 300;
                s.HasPulse = true; s.Pulse = rd; s.PumpOk = true; s.PumpRttMs = 2; s.UiCpuSec = 0;
                Evaluate(s, 1);
                s.Pulse.BeatUtc = now - 10L * 10000000;
                s.BeatAgeSec = 10;
                s.PumpOk = false; s.PumpRttMs = 1500; s.UiCpuDelta = 0; _lastUiCpu = -1;
                List<string> seq = new List<string>();
                for (int i = 0; i < ENTER_BAD; i++) seq.Add(Evaluate(s, 2 + i).Split('|')[0]);
                StringBuilder expect = new StringBuilder();
                for (int i = 0; i < ENTER_BAD; i++) expect.Append(i == 0 ? "" : " -> ").Append(i == ENTER_BAD - 1 ? "CONFIRMED_HANG" : "SUSPECT_HANG");
                sb.AppendLine("2) Stall sequence: " + string.Join(" -> ", seq.ToArray()) + " (expect " + expect.ToString() + ")");
                bool ok3 = (seq[ENTER_BAD - 1] == "CONFIRMED_HANG");
                for (int i = 0; i < ENTER_BAD - 1; i++) if (seq[i] != "SUSPECT_HANG") ok3 = false;
                s.Pulse.BeatUtc = DateTime.UtcNow.Ticks;
                s.BeatAgeSec = 0;
                s.PumpOk = true; s.PumpRttMs = 1;
                string d = Evaluate(s, 2 + ENTER_BAD).Split('|')[0];
                bool ok4 = (d == "HEALTHY");
                sb.AppendLine("3) Recovery: " + d + " (expect HEALTHY)");
                sb.AppendLine("4) JournalTail='" + EvidenceCollector.ReadJournalTail() + "'");
                sb.AppendLine("RESULT=" + ((ok1 && ok2 && ok3 && ok4) ? "PASS" : "FAIL"));
            }
            catch (Exception ex)
            {
                sb.AppendLine("EXCEPTION: " + ex.ToString());
                sb.AppendLine("RESULT=FAIL");
            }
            finally
            {
                PulseReader.ReleaseSynthetic();
                try { File.WriteAllText(log, sb.ToString(), new UTF8Encoding(false)); } catch { }
                try { File.WriteAllText(log2, sb.ToString(), new UTF8Encoding(false)); } catch { }
            }
        }
    }
}
