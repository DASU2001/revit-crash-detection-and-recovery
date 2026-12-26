using System;
using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Text;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;

[assembly: System.Reflection.AssemblyVersion("2.0.0.0")]

namespace RevitPulse
{
    // Read-only heartbeat publisher for external watchdog.
    // No UI, no model write, no command execution, no process termination.
    // Build with /define:REVIT_YEAR_2018 or REVIT_YEAR_2019 or REVIT_YEAR_2020.
    public class PulseApp : IExternalApplication
    {
        private const uint MAGIC = 0x52555031; // "RUP1"
        private const uint PROTO = 1;
        private const int MMF_SIZE = 1024;
        private const int OFF_MAGIC = 0;
        private const int OFF_PROTO = 4;
        private const int OFF_YEAR = 8;
        private const int OFF_PID = 12;
        private const int OFF_SEQ = 16;
        private const int OFF_FLAGS = 20;
        private const int OFF_BEAT = 24;
        private const int OFF_SAVING = 32;
        private const int OFF_SAVED = 40;
        private const int OFF_PATHLEN = 48;
        private const int OFF_PATH = 52;
        private const int MAX_PATH_CHARS = 260;
        private const long THROTTLE_TICKS = 1000000; // 100 ms

#if REVIT_YEAR_2018
        private const uint REVIT_YEAR = 2018;
#elif REVIT_YEAR_2020
        private const uint REVIT_YEAR = 2020;
#else
        private const uint REVIT_YEAR = 2019;
#endif

        private MemoryMappedFile _mmf;
        private MemoryMappedViewAccessor _view;
        private uint _seq;
        private long _lastBeat;
        private long _savingSince;
        private long _lastSaved;
        private int _saving;
        private int _modified;
        private string _modelPath = "";
        private bool _ready;

        private UIApplication _ui;
        private Application _revitApp;
        private UIControlledApplication _controlledUiApp;
        private System.Windows.Forms.Timer _timer;

        public Result OnStartup(UIControlledApplication app)
        {
            try
            {
                // UIControlledApplication.ControlledApplication is ControlledApplication:
                // it cannot construct UIApplication and has no DocumentSaving events.
                // ApplicationInitialized provides the Application instance (2018-2020).
                _controlledUiApp = app;
                app.ControlledApplication.ApplicationInitialized += OnApplicationInitialized;
                return Result.Succeeded;
            }
            catch { return Result.Succeeded; }
        }

        private void OnApplicationInitialized(object sender, ApplicationInitializedEventArgs e)
        {
            try
            {
                Application a = sender as Application;
                if (a == null) return;

                uint pid = (uint)Process.GetCurrentProcess().Id;
                _mmf = MemoryMappedFile.CreateOrOpen("Local\\RevitPulse_" + pid.ToString(), MMF_SIZE);
                _view = _mmf.CreateViewAccessor(0, MMF_SIZE, MemoryMappedFileAccess.Write);
                _ready = true;

                _revitApp = a;
                _ui = new UIApplication(a);
                _ui.Idling += OnIdling;

                a.DocumentSaving += OnDocumentSaving;
                a.DocumentSavingAs += OnDocumentSavingAs;
                a.DocumentSaved += OnDocumentSaved;
                a.DocumentSavedAs += OnDocumentSavedAs;

                // Stable UI-thread heartbeat: fires while the message loop is alive,
                // independent of Idling (which pauses when Revit is idle or unfocused).
                _timer = new System.Windows.Forms.Timer();
                _timer.Interval = 200;
                _timer.Tick += OnTimerTick;
                _timer.Start();

                RefreshContext();
                WritePulse();
            }
            catch { _ready = false; }
        }

        public Result OnShutdown(UIControlledApplication app)
        {
            try
            {
                _ready = false;
                if (_timer != null) { _timer.Stop(); _timer.Dispose(); _timer = null; }
                if (_ui != null) { _ui.Idling -= OnIdling; _ui = null; }
                if (_revitApp != null)
                {
                    _revitApp.DocumentSaving -= OnDocumentSaving;
                    _revitApp.DocumentSavingAs -= OnDocumentSavingAs;
                    _revitApp.DocumentSaved -= OnDocumentSaved;
                    _revitApp.DocumentSavedAs -= OnDocumentSavedAs;
                    _revitApp = null;
                }
                if (_controlledUiApp != null)
                {
                    _controlledUiApp.ControlledApplication.ApplicationInitialized -= OnApplicationInitialized;
                    _controlledUiApp = null;
                }
                if (_view != null) { _view.Dispose(); _view = null; }
                if (_mmf != null) { _mmf.Dispose(); _mmf = null; }
            }
            catch { }
            return Result.Succeeded;
        }

        private void RefreshContext()
        {
            try
            {
                if (_ui == null) return;
                UIDocument uidoc = _ui.ActiveUIDocument;
                if (uidoc == null) { _modified = 0; return; }
                Document doc = uidoc.Document;
                if (doc == null) { _modified = 0; return; }
                _modified = doc.IsModified ? 1 : 0;
                if (!string.IsNullOrEmpty(doc.PathName)) _modelPath = doc.PathName;
            }
            catch { }
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            try
            {
                if (!_ready) return;
                RefreshContext();
                WritePulse();
            }
            catch { }
        }

        private void OnIdling(object sender, IdlingEventArgs e)
        {
            // Context refresh only; the UI-thread Timer owns the heartbeat.
            RefreshContext();
        }

        private void MarkSaving()
        {
            try
            {
                _saving = 1;
                if (_savingSince == 0) _savingSince = DateTime.UtcNow.Ticks;
                WritePulse();
            }
            catch { }
        }

        private void MarkSaved(Document doc)
        {
            try
            {
                _saving = 0;
                _savingSince = 0;
                _lastSaved = DateTime.UtcNow.Ticks;
                if (doc != null)
                {
                    if (!string.IsNullOrEmpty(doc.PathName)) _modelPath = doc.PathName;
                    _modified = doc.IsModified ? 1 : 0;
                }
                WritePulse();
            }
            catch { }
        }

        private void OnDocumentSaving(object sender, DocumentSavingEventArgs e) { MarkSaving(); }
        private void OnDocumentSavingAs(object sender, DocumentSavingAsEventArgs e) { MarkSaving(); }
        private void OnDocumentSaved(object sender, DocumentSavedEventArgs e) { MarkSaved(e.Document); }
        private void OnDocumentSavedAs(object sender, DocumentSavedAsEventArgs e) { MarkSaved(e.Document); }

        private void WritePulse()
        {
            if (!_ready || _view == null) return;
            try
            {
                _seq++;
                long now = DateTime.UtcNow.Ticks;
                uint flags = (uint)((_modified & 1) | ((_saving & 1) << 1));

                _view.Write(OFF_PROTO, PROTO);
                _view.Write(OFF_YEAR, REVIT_YEAR);
                _view.Write(OFF_PID, (uint)Process.GetCurrentProcess().Id);
                _view.Write(OFF_SEQ, _seq);
                _view.Write(OFF_FLAGS, flags);
                _view.Write(OFF_SAVING, _savingSince);
                _view.Write(OFF_SAVED, _lastSaved);

                byte[] pathBuf = new byte[MAX_PATH_CHARS * 2];
                if (!string.IsNullOrEmpty(_modelPath))
                {
                    byte[] b = Encoding.Unicode.GetBytes(_modelPath);
                    int len = Math.Min(b.Length, pathBuf.Length);
                    Buffer.BlockCopy(b, 0, pathBuf, 0, len);
                    _view.Write(OFF_PATHLEN, len / 2);
                }
                else
                {
                    _view.Write(OFF_PATHLEN, 0);
                }
                _view.WriteArray(OFF_PATH, pathBuf, 0, pathBuf.Length);
                _view.Write(OFF_MAGIC, MAGIC);

                // Committed last: external reader checks this timestamp and MAGIC together.
                _view.Write(OFF_BEAT, now);
                _lastBeat = now;
            }
            catch { }
        }
    }
}
