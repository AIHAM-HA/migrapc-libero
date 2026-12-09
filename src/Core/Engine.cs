using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MigraPC.Core
{
    public sealed class SaveOutcome
    {
        public string BackupDir;
        public Manifest Manifest;
        public ReportData Report;
        public bool Cancelled;
    }

    public static class BackupEngine
    {
        public static string UniqueDir(string baseDir, string name)
        {
            Directory.CreateDirectory(baseDir);
            string cand = Path.Combine(baseDir, name);
            int n = 2;
            while (Directory.Exists(cand) || File.Exists(cand)) cand = Path.Combine(baseDir, name + "_" + (n++));
            Directory.CreateDirectory(cand);
            return cand;
        }

        public static void CheckPlan(SavePlan plan, out DiskInfo disk, out DiskVerdict verdict)
        {
            if (plan.SelectedItems().Count == 0 && !plan.IncludeWifi) throw new BackupException("Non hai scelto niente da salvare.");
            if (string.IsNullOrEmpty(plan.DestBase)) throw new BackupException("Scegli dove salvare il backup.");
            if (!Directory.Exists(plan.DestBase)) throw new BackupException("La destinazione non esiste: " + plan.DestBase);
            disk = DiskCheck.Query(plan.DestBase);
            if (!disk.Ok) throw new BackupException(disk.Error);
            verdict = DiskCheck.Evaluate(disk.Format, disk.FreeBytes, plan.TotalBytes(), plan.MaxFile());
            // La destinazione non deve stare dentro una cartella che stiamo copiando (si copierebbe il backup dentro se' stesso).
            foreach (SaveItem i in plan.SelectedItems())
                if (i.UsesRobocopy && i.SourceDir != null && Util.IsUnder(plan.DestBase, i.SourceDir))
                    verdict.Blocks.Add("La destinazione e' dentro la cartella da salvare (" + i.Label + "): scegli un altro disco o un'altra cartella.");
        }

        public static SaveOutcome Save(SavePlan plan, Action<ProgressInfo> onProgress, Action<string> log, CancelFlag cancel)
        {
            if (log == null) log = delegate { };
            if (onProgress == null) onProgress = delegate { };
            DiskInfo disk; DiskVerdict verdict;
            CheckPlan(plan, out disk, out verdict);
            if (!verdict.Allowed) throw new BackupException(string.Join(" ", verdict.Blocks.ToArray()));

            string name = Util.SafeName(Environment.MachineName + "_" + plan.Profile.Name + "_" + DateTime.Now.ToString("yyyy-MM-dd"));
            string backupDir = UniqueDir(Path.Combine(plan.DestBase, "MigraPC"), name);
            string logDir = Path.Combine(backupDir, "log");
            Directory.CreateDirectory(logDir);
            Directory.CreateDirectory(Path.Combine(backupDir, "dati"));

            Manifest m = new Manifest();
            m.AppVersion = AppInfo.Version; m.Created = DateTime.Now; m.PcName = Environment.MachineName;
            m.UserName = plan.Profile.Name; m.ProfilePath = plan.Profile.Path;
            m.WindowsVersion = Environment.OSVersion.VersionString; m.DestFormat = disk.Format;
            m.Warnings.AddRange(plan.Warnings);
            m.Warnings.AddRange(verdict.Warnings);
            m.VerifyMode = Settings.VerifyName(plan.Verify);

            List<SaveItem> items = plan.SelectedItems();
            Dictionary<SaveItem, ManifestEntry> entries = new Dictionary<SaveItem, ManifestEntry>();
            foreach (SaveItem it in items)
            {
                ManifestEntry e = new ManifestEntry();
                e.Key = it.Key; e.Label = it.Label; e.Kind = it.Kind; e.SourcePath = it.SourceDir; e.SubDir = it.SubDir;
                e.Files = it.Files; e.Bytes = it.Bytes; e.MaxFile = it.MaxFile; e.Status = "in attesa";
                m.Entries.Add(e); entries[it] = e;
            }
            ManifestEntry wifiEntry = null;
            if (plan.IncludeWifi)
            {
                wifiEntry = new ManifestEntry();
                wifiEntry.Key = "Wifi"; wifiEntry.Label = "Reti Wi-Fi (senza password)"; wifiEntry.Kind = EntryKind.Wifi;
                wifiEntry.SubDir = "dati\\Wifi"; wifiEntry.Status = "in attesa";
                m.Entries.Add(wifiEntry);
            }
            m.Save(backupDir);
            log("Backup in: " + backupDir);

            SaveOutcome outcome = new SaveOutcome();
            outcome.BackupDir = backupDir; outcome.Manifest = m;

            long total = plan.TotalBytes();
            long done = 0;
            int idx = 0;
            int count = items.Count + (wifiEntry != null ? 1 : 0);
            bool anyError = false;

            foreach (SaveItem it in items)
            {
                if (cancel != null && cancel.IsCancelled) break;
                idx++;
                ManifestEntry e = entries[it];
                ProgressInfo pi = new ProgressInfo();
                pi.ItemIndex = idx; pi.ItemCount = count; pi.TotalBytes = total; pi.DoneBytes = done;
                pi.Stage = "Copio: " + it.Label;
                onProgress(pi);
                log("--- " + it.Label + " (" + it.Files + " file, " + Util.FormatBytes(it.Bytes) + ")");
                try
                {
                    if (it.UsesRobocopy) CopyWithRobocopy(plan, it, e, backupDir, logDir, verdict.NeedFft, m, done, total, idx, count, onProgress, log, cancel);
                    else if (it.Kind == EntryKind.Bookmarks) CopyBookmarks(it, e, backupDir, m, log);
                }
                catch (Exception ex)
                {
                    e.Status = "errori";
                    m.Errors.Add(it.Label + ": " + ex.Message);
                    log("ERRORE: " + ex.Message);
                }
                if (e.Status == "errori") anyError = true;
                done += it.Bytes;
                m.Save(backupDir);
            }

            if (wifiEntry != null && !(cancel != null && cancel.IsCancelled))
            {
                ProgressInfo pi = new ProgressInfo();
                pi.ItemIndex = count; pi.ItemCount = count; pi.TotalBytes = total; pi.DoneBytes = done; pi.Stage = "Salvo le reti Wi-Fi";
                onProgress(pi);
                ExportWifi(wifiEntry, backupDir, m, log);
                if (wifiEntry.Status == "errori") anyError = true;
                m.Save(backupDir);
            }

            bool cancelled = cancel != null && cancel.IsCancelled;
            if (!cancelled && plan.Verify != VerifyMode.None)
                RunVerify(plan, items, entries, backupDir, m, onProgress, log, cancel);
            if (cancel != null && cancel.IsCancelled) cancelled = true;

            foreach (ManifestEntry e in m.Entries) if (e.Status == "in attesa") e.Status = "annullato";
            m.Status = cancelled ? BackupStatus.Cancelled : (anyError || m.VerifyDifferent > 0 ? BackupStatus.WithErrors : BackupStatus.Done);
            if (m.Errors.Count > 0 && !cancelled && m.Status == BackupStatus.Done) m.Status = BackupStatus.WithErrors;
            m.Save(backupDir);

            outcome.Cancelled = cancelled;
            outcome.Report = ReportData.FromManifest(m, backupDir);
            try { ReportWriter.Write(outcome.Report, backupDir, "rapporto"); }
            catch (Exception ex) { log("Rapporto non scritto: " + ex.Message); }
            log("Fine: " + m.Status);
            return outcome;
        }

        private static void CopyWithRobocopy(SavePlan plan, SaveItem it, ManifestEntry e, string backupDir, string logDir, bool fft, Manifest m,
                                             long doneBefore, long total, int idx, int count, Action<ProgressInfo> onProgress, Action<string> log, CancelFlag cancel)
        {
            RobocopyOptions o = new RobocopyOptions();
            o.Source = it.SourceDir;
            o.Dest = Path.Combine(backupDir, it.SubDir);
            o.Files = it.Kind == EntryKind.Files ? it.FileNames : null;
            o.Recursive = it.Kind == EntryKind.Folder;
            o.Fft = fft; o.Threads = plan.Settings.Threads; o.SkipOffline = plan.Settings.SkipCloudOnly;
            o.LogFile = Path.Combine(logDir, "robocopy-" + Util.SafeName(it.Key) + ".log");
            if (it.Kind == EntryKind.Folder)
            {
                o.ExcludeDirs.AddRange(plan.Settings.ExcludeDirs);
                o.ExcludeFiles.AddRange(plan.Settings.ExcludeFiles);
            }
            RobocopyResult r = RobocopyRunner.Run(o, delegate (long processed)
            {
                ProgressInfo pi = new ProgressInfo();
                pi.ItemIndex = idx; pi.ItemCount = count; pi.TotalBytes = total;
                pi.DoneBytes = Math.Min(total, doneBefore + Math.Min(processed, it.Bytes > 0 ? it.Bytes : processed));
                pi.Stage = "Copio: " + it.Label;
                onProgress(pi);
            }, cancel);
            ApplyResult(e, r, m, it.Label, log);
        }

        internal static void ApplyResult(ManifestEntry e, RobocopyResult r, Manifest m, string label, Action<string> log)
        {
            e.ExitCode = r.ExitCode;
            e.Copied = r.FilesCopied; e.Skipped = r.FilesSkipped + r.FilesMismatch; e.Failed = r.FilesFailed; e.CopiedBytes = r.BytesCopied;
            if (r.Cancelled)
            {
                e.Status = "annullato";
                if (r.LastFiles.Count > 0)
                    m.Warnings.Add("Copia annullata durante \"" + label + "\". Gli ultimi file in copia potrebbero essere incompleti: " + string.Join("; ", r.LastFiles.ToArray()));
                log("Annullato.");
                return;
            }
            if (r.LaunchError != null) { e.Status = "errori"; m.Errors.Add(label + ": " + r.LaunchError); log("ERRORE: " + r.LaunchError); return; }
            log("robocopy codice " + r.ExitCode + ": " + RobocopyExit.Describe(r.ExitCode));
            if (RobocopyExit.IsSuccess(r.ExitCode))
            {
                e.Status = "ok";
                if ((r.ExitCode & 4) != 0) m.Warnings.Add(label + ": " + RobocopyExit.Describe(r.ExitCode));
            }
            else
            {
                e.Status = "errori";
                if (e.Failed == 0) e.Failed = Math.Max(1, r.ErrorCount);
                m.Errors.Add(label + ": " + RobocopyExit.Describe(r.ExitCode));
                foreach (string line in r.Errors.GetRange(0, Math.Min(20, r.Errors.Count))) m.Errors.Add("   " + line);
            }
        }

        private static void CopyBookmarks(SaveItem it, ManifestEntry e, string backupDir, Manifest m, Action<string> log)
        {
            string root = Path.Combine(backupDir, it.SubDir);
            Directory.CreateDirectory(root);
            long files = 0, bytes = 0;
            foreach (BookmarkSource b in it.Bookmarks)
            {
                if (b.IsFirefox && BrowserFinder.BrowserRunning(b))
                {
                    m.Warnings.Add("Firefox aperto: preferiti del profilo " + b.ProfileName + " non copiati.");
                    continue;
                }
                try
                {
                    string dir = Path.Combine(root, b.DestName);
                    Directory.CreateDirectory(dir);
                    string dst = Path.Combine(dir, Path.GetFileName(b.FilePath));
                    File.Copy(b.FilePath, dst, false);
                    files++; bytes += new FileInfo(dst).Length;
                    if (!b.IsFirefox)
                    {
                        string html = BookmarkHtml.FromChromiumJson(File.ReadAllText(b.FilePath, Encoding.UTF8));
                        File.WriteAllText(Path.Combine(root, b.DestName + ".html"), html, new UTF8Encoding(false));
                    }
                    log("Preferiti copiati: " + b.Browser + " " + b.ProfileName);
                }
                catch (Exception ex)
                {
                    m.Warnings.Add("Preferiti " + b.Browser + " " + b.ProfileName + ": " + ex.Message);
                }
            }
            e.Copied = files; e.CopiedBytes = bytes; e.Files = files; e.Bytes = bytes;
            e.Status = "ok";
            if (files == 0) { e.Status = "saltato"; e.Note = "nessun file copiato"; }
        }

        private static void ExportWifi(ManifestEntry e, string backupDir, Manifest m, Action<string> log)
        {
            string dir = Path.Combine(backupDir, e.SubDir);
            ToolResult r = Wifi.Export(dir);
            int n = 0;
            try { n = Directory.GetFiles(dir, "*.xml").Length; } catch (Exception) { }
            e.Files = n; e.Copied = n;
            if (r.Error != null) { e.Status = "errori"; m.Errors.Add("Wi-Fi: " + r.Error); }
            else if (!r.Ok && n == 0) { e.Status = "errori"; m.Errors.Add("Wi-Fi: netsh ha dato codice " + r.ExitCode + " (forse non c'e' una scheda Wi-Fi)."); }
            else e.Status = "ok";
            e.Note = "le password Wi-Fi NON vengono copiate: sul nuovo PC vanno reinserite";
            m.Warnings.Add("Wi-Fi: " + n + " profili salvati senza password; sul nuovo PC vanno reinserite.");
            log("Wi-Fi: " + n + " profili");
        }

        private static void RunVerify(SavePlan plan, List<SaveItem> items, Dictionary<SaveItem, ManifestEntry> entries, string backupDir,
                                      Manifest m, Action<ProgressInfo> onProgress, Action<string> log, CancelFlag cancel)
        {
            VerifyResult vr = new VerifyResult();
            foreach (SaveItem it in items)
            {
                if (!it.UsesRobocopy) continue;
                ManifestEntry e = entries[it];
                if (e.Status != "ok") continue;
                log("Verifica SHA-256: " + it.Label);
                VerifyTree(it, backupDir, plan.Verify, vr, onProgress, cancel);
                if (vr.Cancelled) break;
            }
            m.VerifyChecked = vr.Checked; m.VerifyDifferent = vr.Different;
            m.VerifyProblems.AddRange(vr.Problems);
            if (vr.Different > 0) m.Errors.Add("Verifica: " + vr.Different + " file copiati risultano DIVERSI dall'originale.");
            log("Verifica: " + vr.Checked + " controllati, " + vr.Different + " diversi.");
        }

        private static void VerifyTree(SaveItem it, string backupDir, VerifyMode mode, VerifyResult vr, Action<ProgressInfo> onProgress, CancelFlag cancel)
        {
            Verifier.VerifyTree(it.SourceDir, Path.Combine(backupDir, it.SubDir), it.Kind == EntryKind.Folder, mode, it.Files, vr,
                delegate (string rel)
                {
                    ProgressInfo pi = new ProgressInfo();
                    pi.Stage = "Verifica: " + rel;
                    onProgress(pi);
                }, cancel);
        }
    }
}
