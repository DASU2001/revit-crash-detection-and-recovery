using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace RevitWatchSetup
{
    internal static class Program
    {
        internal const string AppName = "RevitWatch";
        internal const string RegKey = @"SOFTWARE\RevitWatch";
        internal const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\RevitWatch";
        internal const string ShortcutName = "RevitWatch.lnk";
        internal static readonly int[] Years = { 2018, 2019, 2020 };

        internal static string DefaultDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName); }
        }

        internal static string CommonDesktop
        {
            get
            {
                string p = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
                if (string.IsNullOrEmpty(p)) p = Path.Combine(Environment.GetEnvironmentVariable("PUBLIC") ?? @"C:\Users\Public", "Desktop");
                return p;
            }
        }

        internal static string AddinDir(int year)
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "Autodesk", "Revit", "Addins", year.ToString());
        }

        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (!IsAdmin())
            {
                MessageBox.Show("Administrator privileges are required to install or uninstall RevitWatch.\nRight-click Setup.exe and choose \"Run as administrator\".",
                    "RevitWatch Setup", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            bool uninstall = false;
            foreach (string a in args)
            {
                if (a == "/uninstall" || a == "/u" || a == "-uninstall" || a == "-u") uninstall = true;
            }

            if (uninstall)
            {
                DialogResult r = MessageBox.Show("Uninstall RevitWatch?\nThis removes the three heartbeat add-ins, desktop shortcut, and install folder (rescue backups are kept).",
                    "Uninstall RevitWatch", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r != DialogResult.Yes) return;
                try
                {
                    MessageBox.Show(Installer.Uninstall(), "Uninstall RevitWatch", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Uninstall failed: " + ex.Message, "Uninstall RevitWatch", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                return;
            }

            Application.Run(new MainForm());
        }

        internal static bool IsAdmin()
        {
            try
            {
                WindowsIdentity id = WindowsIdentity.GetCurrent();
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }
    }

    internal static class Installer
    {
        private const int MOVEFILE_DELAY_UNTIL_REBOOT = 0x4;

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool MoveFileEx(string lpExistingFileName, string lpNewFileName, int dwFlags);

        private static void Extract(string resource, string target)
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
            {
                if (s == null) throw new InvalidOperationException("Missing embedded resource: " + resource);
                string dir = Path.GetDirectoryName(target);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                using (FileStream fs = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    byte[] buf = new byte[65536];
                    int n;
                    while ((n = s.Read(buf, 0, buf.Length)) > 0) fs.Write(buf, 0, n);
                }
            }
        }

        private static string AddinXml(int year, string dllPath)
        {
            string safe = SecurityElement.Escape(dllPath);
            return "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n"
                + "<RevitAddIns>\r\n"
                + "  <AddIn Type=\"Application\">\r\n"
                + "    <Name>RevitPulse " + year + " (Read-only heartbeat)</Name>\r\n"
                + "    <Assembly>" + safe + "</Assembly>\r\n"
                + "    <AddInId>{8A6F1C20-4D3B-4E12-9A01-" + year + "00000001}</AddInId>\r\n"
                + "    <FullClassName>RevitPulse.PulseApp</FullClassName>\r\n"
                + "    <VendorId>LOCALPULSE</VendorId>\r\n"
                + "    <VendorDescription>Read-only heartbeat publisher for RevitWatch</VendorDescription>\r\n"
                + "  </AddIn>\r\n"
                + "</RevitAddIns>\r\n";
        }

        private static void CreateShortcut(string lnkPath, string exePath, string workDir)
        {
            ShellLink link = new ShellLink();
            try
            {
                IShellLinkW sl = (IShellLinkW)link;
                sl.SetPath(exePath);
                sl.SetWorkingDirectory(workDir);
                sl.SetDescription("RevitWatch - Revit Real-time Monitor and Rescue");
                sl.SetIconLocation(exePath, 0);
                IPersistFile pf = (IPersistFile)link;
                if (File.Exists(lnkPath)) File.Delete(lnkPath);
                pf.Save(lnkPath, true);
            }
            finally
            {
                Marshal.ReleaseComObject(link);
            }
        }

        internal static string Install(string dir, bool createDesktopShortcut)
        {
            dir = Path.GetFullPath(dir.Trim());
            string root = Path.GetPathRoot(dir);
            if (string.Equals(dir, root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Install directory cannot be a drive root.");

            Process[] running = Process.GetProcessesByName("RevitWatch");
            foreach (Process p in running)
            {
                try { p.Dispose(); } catch { }
            }
            if (running.Length > 0)
                throw new InvalidOperationException("RevitWatch.exe is running. Close it from the tray before installing.");

            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

            string watchExe = Path.Combine(dir, "RevitWatch.exe");
            if (File.Exists(watchExe))
            {
                string bak = watchExe + ".bak_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
                File.Copy(watchExe, bak, true);
            }

            Extract("RevitWatch.exe", watchExe);
            Extract("lang.zh.txt", Path.Combine(dir, "lang", "zh.txt"));
            Extract("lang.en.txt", Path.Combine(dir, "lang", "en.txt"));
            foreach (int y in Program.Years)
            {
                Extract("RevitPulse." + y + ".dll", Path.Combine(dir, "RevitPulse", y.ToString(), "RevitPulse.dll"));
            }

            string setupExe = Path.Combine(dir, "Setup.exe");
            string sourceSetup = Assembly.GetExecutingAssembly().Location;
            if (!string.Equals(sourceSetup, setupExe, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Copy(sourceSetup, setupExe, true); }
                catch { setupExe = sourceSetup; }
            }

            StringBuilder sb = new StringBuilder();
            foreach (int y in Program.Years)
            {
                string adir = Program.AddinDir(y);
                if (!Directory.Exists(adir)) Directory.CreateDirectory(adir);
                string dll = Path.Combine(dir, "RevitPulse", y.ToString(), "RevitPulse.dll");
                string target = Path.Combine(adir, "RevitPulse.addin");
                File.WriteAllText(target, AddinXml(y, dll), new UTF8Encoding(false));
                sb.AppendLine("  [OK] Revit " + y + ": " + target);
            }

            string desktopLnk = Path.Combine(Program.CommonDesktop, Program.ShortcutName);
            if (createDesktopShortcut)
            {
                try
                {
                    CreateShortcut(desktopLnk, watchExe, dir);
                    sb.AppendLine("  [OK] Desktop shortcut: " + desktopLnk);
                }
                catch (Exception ex)
                {
                    sb.AppendLine("  [WARN] Failed to create desktop shortcut: " + ex.Message);
                }
            }

            using (RegistryKey k = Registry.LocalMachine.CreateSubKey(Program.RegKey))
            {
                if (k != null) k.SetValue("InstallDir", dir);
            }
            RegisterUninstall(dir, watchExe, setupExe);

            sb.Insert(0, "Installation complete. Location: " + dir + "\r\n");
            sb.AppendLine("Restart Revit to load the heartbeat add-in. On the unsigned add-in warning, choose \"Always Load\".");
            sb.AppendLine("The watchdog is not started automatically; open it from the desktop shortcut and arm rescue manually.");
            return sb.ToString();
        }

        private static void RegisterUninstall(string dir, string watchExe, string setupExe)
        {
            using (RegistryKey k = Registry.LocalMachine.CreateSubKey(Program.UninstallKey))
            {
                if (k == null) return;
                k.SetValue("DisplayName", "RevitWatch v2 (Revit Real-time Monitor and Rescue)");
                k.SetValue("DisplayVersion", "2.0");
                k.SetValue("Publisher", "DASU2001");
                k.SetValue("InstallLocation", dir);
                k.SetValue("UninstallString", "\"" + setupExe + "\" /uninstall");
                k.SetValue("DisplayIcon", watchExe);
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        internal static string GetInstallDir()
        {
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(Program.RegKey))
            {
                if (k == null) return null;
                return k.GetValue("InstallDir") as string;
            }
        }

        internal static string Uninstall()
        {
            string dir = GetInstallDir();
            StringBuilder sb = new StringBuilder();
            int removed = 0;

            foreach (int y in Program.Years)
            {
                string target = Path.Combine(Program.AddinDir(y), "RevitPulse.addin");
                if (File.Exists(target))
                {
                    File.Delete(target);
                    removed++;
                    sb.AppendLine("  [OK] Removed " + target);
                }
            }

            string desktopLnk = Path.Combine(Program.CommonDesktop, Program.ShortcutName);
            if (File.Exists(desktopLnk))
            {
                File.Delete(desktopLnk);
                sb.AppendLine("  [OK] Removed desktop shortcut");
            }

            if (!string.IsNullOrEmpty(dir))
            {
                dir = Path.GetFullPath(dir);
                string root = Path.GetPathRoot(dir);
                if (!string.Equals(dir, root, StringComparison.OrdinalIgnoreCase) && Directory.Exists(dir))
                {
                    string selfExe = Assembly.GetExecutingAssembly().Location;
                    foreach (string f in Directory.GetFiles(dir))
                    {
                        if (string.Equals(Path.GetFullPath(f), selfExe, StringComparison.OrdinalIgnoreCase)) continue;
                        File.Delete(f);
                    }
                    foreach (string d in Directory.GetDirectories(dir))
                    {
                        if (string.Equals(Path.GetFileName(d), "revit_rescue_backup", StringComparison.OrdinalIgnoreCase)) continue;
                        Directory.Delete(d, true);
                    }
                    string[] left = Directory.GetFileSystemEntries(dir);
                    bool onlyExpected = true;
                    foreach (string e in left)
                    {
                        string name = Path.GetFileName(e);
                        bool isBackup = string.Equals(name, "revit_rescue_backup", StringComparison.OrdinalIgnoreCase);
                        bool isSelf = string.Equals(Path.GetFullPath(e), selfExe, StringComparison.OrdinalIgnoreCase);
                        if (!isBackup && !isSelf) { onlyExpected = false; break; }
                    }
                    if (onlyExpected)
                    {
                        if (File.Exists(selfExe) && string.Equals(Path.GetDirectoryName(Path.GetFullPath(selfExe)), dir, StringComparison.OrdinalIgnoreCase))
                        {
                            try { MoveFileEx(selfExe, null, MOVEFILE_DELAY_UNTIL_REBOOT); } catch { }
                        }
                        bool hasBackup = false;
                        foreach (string e in left)
                            if (string.Equals(Path.GetFileName(e), "revit_rescue_backup", StringComparison.OrdinalIgnoreCase)) hasBackup = true;
                        if (hasBackup)
                        {
                            sb.AppendLine("  [OK] Removed install files; rescue backups kept in " + dir);
                        }
                        else
                        {
                            try
                            {
                                Directory.Delete(dir, true);
                                sb.AppendLine("  [OK] Removed install directory " + dir);
                            }
                            catch
                            {
                                sb.AppendLine("  [WARN] Setup.exe will be removed after reboot; install directory: " + dir);
                            }
                        }
                    }
                    else
                    {
                        sb.AppendLine("  [WARN] Install directory contains other files and was kept: " + dir);
                    }
                }
            }

            try
            {
                Registry.LocalMachine.DeleteSubKeyTree(Program.UninstallKey, false);
                Registry.LocalMachine.DeleteSubKeyTree(Program.RegKey, false);
            }
            catch { }

            sb.Insert(0, "Uninstall complete.\r\n");
            sb.AppendLine("Restart Revit to unload the heartbeat add-in. Rescue backups (if any) are kept.");
            return sb.ToString();
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLink { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        private interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, out IntPtr pfd, uint fFlags);
            void GetIDList(out IntPtr ppidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
            void GetHotkey(out short pwHotkey);
            void SetHotkey(short wHotkey);
            void GetShowCmd(out int piShowCmd);
            void SetShowCmd(int iShowCmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
            void Resolve(IntPtr hwnd, uint fFlags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("0000010B-0000-0000-C000-000000000046")]
        private interface IPersistFile
        {
            void GetClassID(out Guid pClassID);
            void IsDirty();
            void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
            void Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
            void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
            void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
        }
    }

    internal sealed class MainForm : Form
    {
        private readonly TextBox _dirBox = new TextBox();
        private readonly CheckBox _shortcut = new CheckBox();
        private readonly Label _status = new Label();
        private readonly Button _install = new Button();
        private readonly Button _uninstall = new Button();

        public MainForm()
        {
            Text = "RevitWatch v2 Setup";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(560, 330);
            Font = new Font("Segoe UI", 9F);

            Label title = new Label();
            title.Text = "RevitWatch v2 - Revit Real-time Monitor and Rescue";
            title.Font = new Font("Segoe UI", 12F, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(0x1F, 0x4E, 0x79);
            title.Location = new Point(20, 16);
            title.Size = new Size(520, 28);
            Controls.Add(title);

            Label intro = new Label();
            intro.Text = "Installs the read-only heartbeat add-ins (Revit 2018 / 2019 / 2020) and the watchdog.\r\n"
                       + "Does not start the watchdog automatically and never modifies model files.";
            intro.Location = new Point(20, 48);
            intro.Size = new Size(520, 38);
            Controls.Add(intro);

            GroupBox grp = new GroupBox();
            grp.Text = "Install Location";
            grp.Location = new Point(20, 96);
            grp.Size = new Size(520, 82);
            Controls.Add(grp);

            _dirBox.Location = new Point(12, 26);
            _dirBox.Size = new Size(390, 23);
            _dirBox.ReadOnly = true;
            _dirBox.TabStop = false;
            string existing = Installer.GetInstallDir();
            _dirBox.Text = string.IsNullOrEmpty(existing) || !Directory.Exists(existing) ? Program.DefaultDir : existing;
            grp.Controls.Add(_dirBox);

            Button browse = new Button();
            browse.Text = "Browse...";
            browse.Location = new Point(412, 25);
            browse.Size = new Size(94, 25);
            browse.Click += Browse_Click;
            grp.Controls.Add(browse);

            _shortcut.Text = "Create RevitWatch shortcut on All Users desktop";
            _shortcut.Checked = true;
            _shortcut.Location = new Point(12, 56);
            _shortcut.Size = new Size(490, 20);
            grp.Controls.Add(_shortcut);

            _status.Location = new Point(20, 196);
            _status.Size = new Size(520, 56);
            _status.ForeColor = Color.FromArgb(0x33, 0x33, 0x33);
            _status.Text = "Restart Revit after install. On the unsigned add-in warning, choose \"Always Load\".";
            Controls.Add(_status);

            _install.Text = "Install";
            _install.Location = new Point(310, 276);
            _install.Size = new Size(105, 32);
            _install.Click += Install_Click;
            Controls.Add(_install);

            _uninstall.Text = "Uninstall";
            _uninstall.Location = new Point(425, 276);
            _uninstall.Size = new Size(105, 32);
            _uninstall.Enabled = !string.IsNullOrEmpty(existing);
            _uninstall.Click += Uninstall_Click;
            Controls.Add(_uninstall);

            Button cancel = new Button();
            cancel.Text = "Exit";
            cancel.Location = new Point(195, 276);
            cancel.Size = new Size(105, 32);
            cancel.Click += delegate { Close(); };
            Controls.Add(cancel);

            AcceptButton = _install;
            CancelButton = cancel;
        }

        private void Browse_Click(object sender, EventArgs e)
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "Select RevitWatch install location";
                dlg.SelectedPath = _dirBox.Text;
                dlg.ShowNewFolderButton = true;
                if (dlg.ShowDialog(this) == DialogResult.OK) _dirBox.Text = dlg.SelectedPath;
            }
        }

        private void Install_Click(object sender, EventArgs e)
        {
            _install.Enabled = false;
            Cursor = Cursors.WaitCursor;
            try
            {
                string msg = Installer.Install(_dirBox.Text, _shortcut.Checked);
                _status.Text = msg;
                _uninstall.Enabled = true;
                MessageBox.Show(this, msg, "Installation Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                _status.Text = "Installation failed: " + ex.Message;
                MessageBox.Show(this, "Installation failed: " + ex.Message, "RevitWatch Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                Cursor = Cursors.Default;
                _install.Enabled = true;
            }
        }

        private void Uninstall_Click(object sender, EventArgs e)
        {
            DialogResult r = MessageBox.Show(this,
                "Uninstall RevitWatch?\nThis removes the three heartbeat add-ins, desktop shortcut, and install folder (rescue backups are kept).",
                "Uninstall RevitWatch", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (r != DialogResult.Yes) return;
            Cursor = Cursors.WaitCursor;
            try
            {
                string msg = Installer.Uninstall();
                _status.Text = msg;
                _uninstall.Enabled = false;
                MessageBox.Show(this, msg, "Uninstall Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Uninstall failed: " + ex.Message, "RevitWatch Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }
    }
}
