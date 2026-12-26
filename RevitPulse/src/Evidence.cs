using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace RevitWatch
{
    internal class EvidenceSnapshot
    {
        public string JournalHint = "";
        public string WaitChain = "";
        public int Tdr24h;
        public int Hang24h;
        public DateTime Updated = DateTime.MinValue;
    }

    internal static class EvidenceCollector
    {
        [DllImport("advapi32.dll", EntryPoint = "OpenThreadWaitChainSession")]
        private static extern IntPtr OpenThreadWaitChainSession(uint flags, IntPtr callback);

        [DllImport("advapi32.dll", EntryPoint = "GetThreadWaitChain")]
        private static extern bool GetThreadWaitChain(IntPtr session, IntPtr context, uint flags, uint threadId, ref uint nodeCount, [Out] byte[] nodes, out int isCycle);

        [DllImport("advapi32.dll", EntryPoint = "CloseThreadWaitChainSession")]
        private static extern void CloseThreadWaitChainSession(IntPtr session);

        private const int WCT_NODE_SIZE = 272; // WAITCHAIN_NODE_INFO, WCT_OBJNAME_LENGTH=128
        private const uint WCTP_GETINFO_ALL_FLAGS = 0x00000007;

        internal static string GetWaitChainSummary(uint tid)
        {
            if (tid == 0) return "";
            IntPtr session = IntPtr.Zero;
            try
            {
                session = OpenThreadWaitChainSession(0, IntPtr.Zero);
                if (session == IntPtr.Zero) return "";
                uint count = 16;
                byte[] nodes = new byte[16 * WCT_NODE_SIZE];
                int cycle;
                if (!GetThreadWaitChain(session, IntPtr.Zero, WCTP_GETINFO_ALL_FLAGS, tid, ref count, nodes, out cycle)) return "";
                StringBuilder sb = new StringBuilder();
                uint n = Math.Min(count, 16u);
                for (uint i = 0; i < n; i++)
                {
                    int off = (int)(i * WCT_NODE_SIZE);
                    uint objType = BitConverter.ToUInt32(nodes, off);
                    uint objStatus = BitConverter.ToUInt32(nodes, off + 4);
                    uint pid = BitConverter.ToUInt32(nodes, off + 8);
                    uint wtid = BitConverter.ToUInt32(nodes, off + 12);
                    if (objType == 3) sb.Append("Thread(" + pid + "/" + wtid + ")");
                    else sb.Append("Lock(type=" + objType + ",status=" + objStatus + ")");
                    if (i + 1 < n) sb.Append(" -> ");
                }
                if (cycle != 0) sb.Append(" [DEADLOCK_CYCLE]");
                return sb.ToString();
            }
            catch { return ""; }
            finally
            {
                try { if (session != IntPtr.Zero) CloseThreadWaitChainSession(session); } catch { }
            }
        }

        internal static string ReadJournalTail()
        {
            try
            {
                string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Autodesk", "Revit");
                if (!Directory.Exists(root)) return "";
                string newest = null;
                DateTime newestT = DateTime.MinValue;
                foreach (string f in Directory.GetFiles(root, "journal.*.txt", SearchOption.AllDirectories))
                {
                    DateTime t = File.GetLastWriteTimeUtc(f);
                    if (t > newestT) { newestT = t; newest = f; }
                }
                if (newest == null) return "";
                byte[] buf;
                using (FileStream fs = new FileStream(newest, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    long start = Math.Max(0, fs.Length - 65536);
                    fs.Seek(start, SeekOrigin.Begin);
                    buf = new byte[(int)(fs.Length - start)];
                    int read = 0;
                    while (read < buf.Length)
                    {
                        int r = fs.Read(buf, read, buf.Length - read);
                        if (r <= 0) break;
                        read += r;
                    }
                }
                string txt = Encoding.Default.GetString(buf);
                string[] lines = txt.Split('\n');
                string lastCmd = "";
                bool saving = false;
                for (int i = lines.Length - 1; i >= 0; i--)
                {
                    string ln = lines[i].Trim();
                    if (ln.Length == 0) continue;
                    if (saving == false && (ln.IndexOf("ID_FILE_SAVE", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        ln.IndexOf("SynchronizeWithCentral", StringComparison.OrdinalIgnoreCase) >= 0)) saving = true;
                    if (lastCmd.Length == 0 && (ln.IndexOf("Jrn.Command", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        ln.IndexOf("Jrn.Data", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        lastCmd = ln.Length > 110 ? ln.Substring(0, 110) : ln;
                    }
                    if (lastCmd.Length > 0 && saving) break;
                }
                if (saving) return "SAVE_IN_JOURNAL | " + lastCmd;
                return lastCmd;
            }
            catch { return ""; }
        }

        internal static void CollectSystemEvents(out int tdr24h, out int hang24h)
        {
            tdr24h = 0; hang24h = 0;
            DateTime since = DateTime.Now.AddHours(-24);
            try
            {
                using (EventLog sys = new EventLog("System"))
                {
                    for (int i = sys.Entries.Count - 1; i >= 0 && i > sys.Entries.Count - 120; i--)
                    {
                        EventLogEntry e = sys.Entries[i];
                        if (e.TimeGenerated < since) break;
                        if (e.InstanceId == 4101) tdr24h++;
                    }
                }
            }
            catch { }
            try
            {
                using (EventLog app = new EventLog("Application"))
                {
                    for (int i = app.Entries.Count - 1; i >= 0 && i > app.Entries.Count - 200; i--)
                    {
                        EventLogEntry e = app.Entries[i];
                        if (e.TimeGenerated < since) break;
                        if (e.InstanceId == 1002 && e.Message != null && e.Message.IndexOf("Revit", StringComparison.OrdinalIgnoreCase) >= 0) hang24h++;
                    }
                }
            }
            catch { }
        }
    }
}
