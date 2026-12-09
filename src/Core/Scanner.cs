using System;
using System.Collections.Generic;
using System.IO;

namespace MigraPC.Core
{
    public sealed class ScanResult
    {
        public long Files;
        public long Bytes;
        public long ExcludedFiles;
        /// <summary>File solo-cloud (attributo Offline): robocopy /XA:O li salta, non vengono scaricati.</summary>
        public long CloudSkipped;
        /// <summary>File OneDrive con segnaposto "da richiamare": robocopy li scaricherebbe copiandoli.</summary>
        public long CloudRecall;
        public long MaxFileBytes;
        public readonly List<string> BigFiles = new List<string>();
        public readonly List<string> SkippedLinks = new List<string>();
        public readonly List<string> Problems = new List<string>();
        public bool Cancelled;
    }

    public static class FolderScanner
    {
        private const FileAttributes Offline = FileAttributes.Offline;           // 0x1000
        private const int RecallOnOpen = 0x40000;                                 // FILE_ATTRIBUTE_RECALL_ON_OPEN
        private const int RecallOnDataAccess = 0x400000;                          // FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS

        public static ScanResult Scan(string root, Exclusions ex, bool skipCloud, long bigFileLimit, CancelFlag cancel)
        {
            return Scan(root, ex, skipCloud, bigFileLimit, cancel, true, null);
        }

        /// <summary>Conta file e byte come li copierebbe robocopy: salta collegamenti (junction), esclusioni e solo-cloud.</summary>
        public static ScanResult Scan(string root, Exclusions ex, bool skipCloud, long bigFileLimit, CancelFlag cancel, bool recursive, string[] onlyFiles)
        {
            ScanResult r = new ScanResult();
            if (!Directory.Exists(root)) return r;
            Stack<string> stack = new Stack<string>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                if (cancel != null && cancel.IsCancelled) { r.Cancelled = true; return r; }
                string dir = stack.Pop();
                DirectoryInfo di = new DirectoryInfo(dir);
                FileInfo[] files;
                try { files = di.GetFiles(); }
                catch (Exception e) { Util.Add(r.Problems, "Non leggibile: " + dir + " (" + e.Message + ")", 100); continue; }

                foreach (FileInfo f in files)
                {
                    if (onlyFiles != null && !MatchesAny(onlyFiles, f.Name)) continue;
                    if (ex != null && ex.IsFileExcluded(f.Name)) { r.ExcludedFiles++; continue; }
                    int attrs = (int)f.Attributes;
                    bool offline = (f.Attributes & Offline) != 0;
                    bool recall = (attrs & (RecallOnOpen | RecallOnDataAccess)) != 0;
                    if (offline && skipCloud) { r.CloudSkipped++; continue; }
                    if (recall) r.CloudRecall++;
                    long len;
                    try { len = f.Length; } catch (Exception) { len = 0; }
                    r.Files++;
                    r.Bytes += len;
                    if (len > r.MaxFileBytes) r.MaxFileBytes = len;
                    if (bigFileLimit > 0 && len > bigFileLimit) Util.Add(r.BigFiles, f.FullName, 50);
                }

                if (!recursive || onlyFiles != null) continue;
                DirectoryInfo[] subs;
                try { subs = di.GetDirectories(); }
                catch (Exception e) { Util.Add(r.Problems, "Non leggibile: " + dir + " (" + e.Message + ")", 100); continue; }
                foreach (DirectoryInfo s in subs)
                {
                    if (ex != null && ex.IsDirExcluded(s.Name)) continue;
                    if ((s.Attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        Util.Add(r.SkippedLinks, s.FullName, 100);
                        continue;
                    }
                    stack.Push(s.FullName);
                }
            }
            return r;
        }

        private static bool MatchesAny(string[] patterns, string name)
        {
            foreach (string p in patterns) if (Wildcard.IsMatch(p, name)) return true;
            return false;
        }
    }
}
