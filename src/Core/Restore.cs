using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MigraPC.Core
{
    public sealed class RestoreItem
    {
        public ManifestEntry Entry;
        public string SourceDir;      // dentro il backup
        public string Target;         // cartella di destinazione sul PC nuovo (vuota per Wi-Fi)
        public bool Selected = true;
        public bool Available = true;
        public long DryCopy = -1;     // file che verrebbero copiati (-1 = non calcolato)
        public long DrySkip = -1;
        public string Note = "";
        public bool UsesRobocopy { get { return Entry.Kind == EntryKind.Folder || Entry.Kind == EntryKind.Files; } }
    }

    public sealed class RestorePlan
    {
        public string BackupDir;
        public Manifest Manifest;
        public ProfileInfo Target;
        public readonly List<RestoreItem> Items = new List<RestoreItem>();
        public readonly List<string> Warnings = new List<string>();

        public List<RestoreItem> SelectedItems()
        {
            List<RestoreItem> r = new List<RestoreItem>();
            foreach (RestoreItem i in Items) if (i.Selected && i.Available) r.Add(i);
            return r;
        }

        public long TotalBytes() { long n = 0; foreach (RestoreItem i in SelectedItems()) n += i.Entry.Bytes; return n; }
        public long TotalFiles() { long n = 0; foreach (RestoreItem i in SelectedItems()) n += i.Entry.Files; return n; }
    }

    public static class RestoreEngine
    {
        public static RestorePlan BuildPlan(string backupDir, ProfileInfo target, string currentProfile)
        {
            RestorePlan plan = new RestorePlan();
            plan.BackupDir = backupDir; plan.Target = target;
            plan.Manifest = Manifest.Load(backupDir);
            if (plan.Manifest.Status != BackupStatus.Done)
                plan.Warnings.Add("Questo backup risulta \"" + plan.Manifest.Status + "\": potrebbe essere incompleto.");

            foreach (ManifestEntry e in plan.Manifest.Entries)
            {
                RestoreItem it = new RestoreItem();
                it.Entry = e;
                it.SourceDir = Util.CombineSafe(backupDir, e.SubDir);
                it.Target = TargetFor(e, target, currentProfile, plan);
                if (e.Status == "annullato" || e.Status == "saltato" || e.Status == "in attesa") { it.Selected = false; it.Note = "non salvato (" + e.Status + ")"; }
                if (!Directory.Exists(it.SourceDir)) { it.Available = false; it.Selected = false; it.Note = "mancante nel backup"; }
                else if (it.UsesRobocopy && e.Files == 0) it.Selected = false;
                plan.Items.Add(it);
            }
            return plan;
        }

        private static string TargetFor(ManifestEntry e, ProfileInfo target, string currentProfile, RestorePlan plan)
        {
            string note;
            FolderKind k;
            if (KnownFolders.TryParseKey(e.Key, out k))
            {
                string p = FolderResolver.Resolve(target.Path, k, currentProfile, out note);
                if (note != null) plan.Warnings.Add(note);
                return p;
            }
            string docs = FolderResolver.Resolve(target.Path, FolderKind.Documents, currentProfile, out note);
            if (e.Key.StartsWith("OutlookPst", StringComparison.Ordinal)) return Path.Combine(docs, "File di Outlook");
            if (e.Key == "OutlookFirme") return OutlookFinder.SignaturesDir(target.Path);
            if (e.Key == "Segnalibri")
                return Path.Combine(FolderResolver.Resolve(target.Path, FolderKind.Desktop, currentProfile, out note), "Segnalibri importati");
            if (e.Key == "Wifi") return "";
            return Path.Combine(docs, "Cartelle importate", Util.SafeName(e.Label));
        }

        /// <summary>Controlli sul disco di destinazione. Restituisce i blocchi (vuoto = si puo' procedere) e gli avvisi.</summary>
        public static List<string> Precheck(RestorePlan plan, List<string> warnings)
        {
            List<string> blocks = new List<string>();
            Dictionary<string, long> needByRoot = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, long> maxByRoot = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (RestoreItem i in plan.SelectedItems())
            {
                if (!i.UsesRobocopy || string.IsNullOrEmpty(i.Target)) continue;
                string root = Path.GetPathRoot(Path.GetFullPath(i.Target));
                long n; needByRoot.TryGetValue(root, out n); needByRoot[root] = n + i.Entry.Bytes;
                long mx; maxByRoot.TryGetValue(root, out mx); if (i.Entry.MaxFile > mx) maxByRoot[root] = i.Entry.MaxFile;
                if (Util.IsUnder(i.Target, plan.BackupDir) || Util.IsUnder(plan.BackupDir, i.Target))
                    blocks.Add("La destinazione di \"" + i.Entry.Label + "\" coincide con il backup o lo contiene: scegli un'altra cartella.");
            }
            foreach (KeyValuePair<string, long> kv in needByRoot)
            {
                DiskInfo d = DiskCheck.Query(kv.Key);
                if (!d.Ok) { warnings.Add("Disco " + kv.Key + ": " + d.Error); continue; }
                DiskVerdict v = DiskCheck.Evaluate(d.Format, d.FreeBytes, kv.Value, maxByRoot[kv.Key]);
                blocks.AddRange(v.Blocks);
                foreach (string w in v.Warnings) warnings.Add(kv.Key + " " + w);
            }
            return blocks;
        }

        private static RobocopyOptions OptionsFor(RestoreItem it, string logFile, bool fft, int threads, bool listOnly)
        {
            RobocopyOptions o = new RobocopyOptions();
            o.Source = it.SourceDir; o.Dest = it.Target;
            o.Recursive = it.Entry.Kind == EntryKind.Folder;
            o.Restore = true; o.Fft = fft; o.Threads = threads; o.ListOnly = listOnly;
            o.SkipOffline = false;   // nel backup non ci sono file solo-cloud
            o.LogFile = logFile;
            return o;
        }

        private static bool NeedFft(string target)
        {
            DiskInfo d = DiskCheck.Query(target);
            if (!d.Ok) return false;
            return DiskCheck.Evaluate(d.Format, long.MaxValue, 0, 0).NeedFft;
        }

        /// <summary>Anteprima precisa: robocopy /L dice quanti file verrebbero copiati e quanti esistono gia'.</summary>
        public static void DryRun(RestorePlan plan, Settings settings, Action<string> status, CancelFlag cancel)
        {
            string tmp = Path.Combine(Path.GetTempPath(), "MigraPC-anteprima-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                foreach (RestoreItem it in plan.SelectedItems())
                {
                    if (cancel != null && cancel.IsCancelled) return;
                    if (!it.UsesRobocopy) continue;
                    if (status != null) status("Controllo: " + it.Entry.Label);
                    RobocopyOptions o = OptionsFor(it, Path.Combine(tmp, Util.SafeName(it.Entry.Key) + ".log"), false, settings.Threads, true);
                    RobocopyResult r = RobocopyRunner.Run(o, null, cancel);
                    if (r.Cancelled) return;
                    if (r.SummaryFound) { it.DryCopy = r.FilesCopied; it.DrySkip = r.FilesSkipped + r.FilesMismatch; }
                }
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch (Exception) { }
            }
        }

        public static ReportData Run(RestorePlan plan, Settings settings, string currentProfile, Action<ProgressInfo> onProgress, Action<string> log, CancelFlag cancel)
        {
            if (log == null) log = delegate { };
            if (onProgress == null) onProgress = delegate { };
            List<RestoreItem> items = plan.SelectedItems();
            if (items.Count == 0) throw new BackupException("Non hai scelto niente da ripristinare.");
            List<string> warn = new List<string>();
            List<string> blocks = Precheck(plan, warn);
            if (blocks.Count > 0) throw new BackupException(string.Join(" ", blocks.ToArray()));

            ReportData rep = new ReportData();
            rep.Title = "Rapporto di ripristino"; rep.Mode = "Ripristino";
            rep.Pc = Environment.MachineName; rep.User = plan.Target.Name; rep.Date = DateTime.Now; rep.BackupDir = plan.BackupDir;
            rep.Warnings.AddRange(plan.Warnings); rep.Warnings.AddRange(warn);
            rep.Warnings.Add("Ripristino senza sovrascrivere: i file gia' presenti sul PC non sono stati toccati e nulla e' stato cancellato.");

            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string logDir = Path.Combine(plan.BackupDir, "log");
            try
            {
                Directory.CreateDirectory(logDir);
                string probe = Path.Combine(logDir, ".scrittura");
                File.WriteAllText(probe, "x"); File.Delete(probe);
            }
            catch (Exception)
            {
                logDir = Path.Combine(Path.GetTempPath(), "MigraPC-log-" + stamp);
                Directory.CreateDirectory(logDir);
                rep.Warnings.Add("Il backup e' in sola lettura: i log sono in " + logDir);
            }

            long total = plan.TotalBytes(), done = 0;
            int idx = 0;
            bool anyError = false, cancelled = false;
            foreach (RestoreItem it in items)
            {
                if (cancel != null && cancel.IsCancelled) { cancelled = true; break; }
                idx++;
                ReportRow row = new ReportRow();
                row.Label = it.Entry.Label; row.Where = it.Target; row.Files = it.Entry.Files; row.Bytes = it.Entry.Bytes;
                ProgressInfo pi = new ProgressInfo();
                pi.ItemIndex = idx; pi.ItemCount = items.Count; pi.TotalBytes = total; pi.DoneBytes = done; pi.Stage = "Ripristino: " + it.Entry.Label;
                onProgress(pi);
                log("--- " + it.Entry.Label + " -> " + it.Target);
                try
                {
                    if (it.UsesRobocopy)
                    {
                        long doneBefore = done;
                        long itemBytes = it.Entry.Bytes;
                        RobocopyOptions o = OptionsFor(it, Path.Combine(logDir, "ripristino-" + stamp + "-" + Util.SafeName(it.Entry.Key) + ".log"),
                                                       NeedFft(it.Target), settings.Threads, false);
                        RobocopyResult r = RobocopyRunner.Run(o, delegate (long processed)
                        {
                            ProgressInfo p2 = new ProgressInfo();
                            p2.ItemIndex = idx; p2.ItemCount = items.Count; p2.TotalBytes = total; p2.Stage = "Ripristino: " + it.Entry.Label;
                            p2.DoneBytes = Math.Min(total, doneBefore + Math.Min(processed, itemBytes > 0 ? itemBytes : processed));
                            onProgress(p2);
                        }, cancel);
                        row.Copied = r.FilesCopied; row.Skipped = r.FilesSkipped + r.FilesMismatch; row.Failed = r.FilesFailed;
                        if (r.Cancelled)
                        {
                            row.Status = "annullato"; cancelled = true;
                            if (r.LastFiles.Count > 0)
                                rep.Warnings.Add("Ripristino annullato in \"" + it.Entry.Label + "\". Gli ultimi file in copia potrebbero essere incompleti (e non verranno ricopiati perche' esistono gia'): " + string.Join("; ", r.LastFiles.ToArray()));
                        }
                        else if (r.LaunchError != null) { row.Status = "errori"; rep.Errors.Add(it.Entry.Label + ": " + r.LaunchError); }
                        else if (RobocopyExit.IsSuccess(r.ExitCode)) row.Status = "ok";
                        else
                        {
                            row.Status = "errori";
                            if (row.Failed == 0) row.Failed = Math.Max(1, r.ErrorCount);
                            rep.Errors.Add(it.Entry.Label + ": " + RobocopyExit.Describe(r.ExitCode));
                            foreach (string l in r.Errors.GetRange(0, Math.Min(20, r.Errors.Count))) rep.Errors.Add("   " + l);
                        }
                        log("robocopy codice " + r.ExitCode + ": " + RobocopyExit.Describe(r.ExitCode));
                    }
                    else if (it.Entry.Kind == EntryKind.Bookmarks) RestoreBookmarks(it, row, rep, log);
                    else if (it.Entry.Kind == EntryKind.Wifi) RestoreWifi(it, row, rep, log);
                }
                catch (Exception ex)
                {
                    row.Status = "errori"; rep.Errors.Add(it.Entry.Label + ": " + ex.Message); log("ERRORE: " + ex.Message);
                }
                if (row.Status == "errori") anyError = true;
                rep.Rows.Add(row);
                done += it.Entry.Bytes;
            }
            if (cancel != null && cancel.IsCancelled) cancelled = true;
            rep.Status = cancelled ? BackupStatus.Cancelled : (anyError ? BackupStatus.WithErrors : BackupStatus.Done);
            rep.VerifyLine = "Il ripristino non e' verificato con SHA-256: i file esistenti non vengono sostituiti, quindi un confronto darebbe falsi allarmi.";

            string name = "ripristino_" + stamp;
            try { ReportWriter.Write(rep, plan.BackupDir, name); }
            catch (Exception)
            {
                try
                {
                    string note; string desk = FolderResolver.Resolve(plan.Target.Path, FolderKind.Desktop, currentProfile, out note);
                    ReportWriter.Write(rep, desk, name);
                    rep.BackupDir = plan.BackupDir + " (rapporto sul Desktop)";
                }
                catch (Exception ex2) { log("Rapporto non scritto: " + ex2.Message); }
            }
            return rep;
        }

        private static void RestoreBookmarks(RestoreItem it, ReportRow row, ReportData rep, Action<string> log)
        {
            long copied = 0, skipped = 0;
            CopyTreeNoOverwrite(it.SourceDir, it.Target, ref copied, ref skipped);
            string guide = Path.Combine(it.Target, "ISTRUZIONI.txt");
            if (!File.Exists(guide))
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("Preferiti salvati da MigraPC");
                sb.AppendLine();
                sb.AppendLine("Per Chrome, Edge, Firefox e gli altri browser: apri il file .html di questa cartella.");
                sb.AppendLine("1. Chrome/Edge: Impostazioni > Importa preferiti e impostazioni > File HTML dei preferiti.");
                sb.AppendLine("2. Firefox: Segnalibri > Gestisci segnalibri > Importa e salva > Importa segnalibri da HTML.");
                sb.AppendLine();
                sb.AppendLine("Le cartelle con il nome del browser contengono i file originali (Bookmarks, places.sqlite).");
                sb.AppendLine("Non vengono copiati dentro i profili dei browser: cosi' i preferiti gia' presenti non si perdono.");
                File.WriteAllText(guide, sb.ToString(), new UTF8Encoding(true));
            }
            row.Copied = copied; row.Skipped = skipped; row.Status = "ok";
            row.Note = "importa il file .html dal browser (vedi ISTRUZIONI.txt)";
            log("Preferiti copiati in " + it.Target);
        }

        private static void CopyTreeNoOverwrite(string src, string dst, ref long copied, ref long skipped)
        {
            Directory.CreateDirectory(dst);
            foreach (string f in Directory.GetFiles(src))
            {
                string d = Path.Combine(dst, Path.GetFileName(f));
                if (File.Exists(d)) { skipped++; continue; }
                File.Copy(f, d, false);
                copied++;
            }
            foreach (string sub in Directory.GetDirectories(src))
                CopyTreeNoOverwrite(sub, Path.Combine(dst, Path.GetFileName(sub)), ref copied, ref skipped);
        }

        private static void RestoreWifi(RestoreItem it, ReportRow row, ReportData rep, Action<string> log)
        {
            List<string> existing = Wifi.ListProfileNames();
            long added = 0, skipped = 0, failed = 0;
            foreach (string xml in Directory.GetFiles(it.SourceDir, "*.xml"))
            {
                string name = null;
                try { name = Wifi.ProfileNameFromXml(xml); } catch (Exception) { }
                if (name != null && existing.Exists(delegate (string n) { return string.Equals(n, name, StringComparison.OrdinalIgnoreCase); }))
                { skipped++; continue; }
                ToolResult r = Wifi.Add(xml);
                if (r.Ok) added++;
                else { failed++; rep.Errors.Add("Wi-Fi " + (name ?? Path.GetFileName(xml)) + ": netsh codice " + r.ExitCode); }
            }
            row.Copied = added; row.Skipped = skipped; row.Failed = failed;
            row.Status = failed > 0 ? "errori" : "ok";
            row.Note = "senza password: vanno reinserite alla prima connessione";
            rep.Warnings.Add("Wi-Fi: reti aggiunte " + added + ", gia' presenti " + skipped + ". Le password vanno reinserite.");
            log("Wi-Fi: " + added + " aggiunte");
        }
    }
}

namespace MigraPC.Core
{
    public sealed class FoundBackup
    {
        public string Path;
        public string Display;
        public override string ToString() { return Display; }
    }

    public static class BackupFinder
    {
        /// <summary>Cerca backup di MigraPC in una cartella: la cartella stessa, la sua sottocartella MigraPC o le sue sottocartelle dirette.</summary>
        public static List<FoundBackup> Find(string folder)
        {
            List<FoundBackup> r = new List<FoundBackup>();
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return r;
            List<string> candidates = new List<string>();
            if (File.Exists(System.IO.Path.Combine(folder, "manifest.json"))) candidates.Add(folder);
            else
            {
                string sub = System.IO.Path.Combine(folder, "MigraPC");
                string root = Directory.Exists(sub) ? sub : folder;
                try { candidates.AddRange(Directory.GetDirectories(root)); } catch (Exception) { }
            }
            foreach (string c in candidates)
            {
                if (!File.Exists(System.IO.Path.Combine(c, "manifest.json"))) continue;
                FoundBackup f = new FoundBackup();
                f.Path = c;
                try
                {
                    Manifest m = Manifest.Load(c);
                    f.Display = System.IO.Path.GetFileName(c) + "  -  " + m.Created.ToString("dd/MM/yyyy HH:mm") + "  -  " + m.Status;
                }
                catch (Exception) { f.Display = System.IO.Path.GetFileName(c) + "  -  manifest non leggibile"; }
                r.Add(f);
            }
            r.Sort(delegate (FoundBackup a, FoundBackup b) { return string.Compare(b.Path, a.Path, StringComparison.OrdinalIgnoreCase); });
            return r;
        }
    }
}
