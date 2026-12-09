using System;
using System.Collections.Generic;
using System.IO;

namespace MigraPC.Core
{
    public sealed class BackupException : Exception
    {
        public BackupException(string message) : base(message) { }
    }

    public sealed class ProgressInfo
    {
        public string Stage = "";
        public int ItemIndex;
        public int ItemCount;
        public long DoneBytes;
        public long TotalBytes;     // 0 = non determinabile (barra indeterminata)
    }

    public sealed class SaveItem
    {
        public string Key;
        public string Label;
        public string Kind = EntryKind.Folder;
        public string SourceDir;
        public string[] FileNames;                 // solo per EntryKind.Files
        public List<BookmarkSource> Bookmarks;     // solo per EntryKind.Bookmarks
        public long Files, Bytes, MaxFile;
        public bool Selected = true;
        public bool Available = true;
        public string Note = "";
        public List<string> BigFiles = new List<string>();

        public string SubDir { get { return "dati\\" + Util.SafeName(Key); } }
        public bool UsesRobocopy { get { return Kind == EntryKind.Folder || Kind == EntryKind.Files; } }
    }

    public sealed class SavePlan
    {
        public ProfileInfo Profile;
        public string DestBase;
        public Settings Settings = new Settings();
        public bool IncludeWifi;
        public VerifyMode Verify = VerifyMode.Sample;
        public readonly List<SaveItem> Items = new List<SaveItem>();
        public readonly List<string> Warnings = new List<string>();

        public List<SaveItem> SelectedItems()
        {
            List<SaveItem> r = new List<SaveItem>();
            foreach (SaveItem i in Items) if (i.Selected && i.Available) r.Add(i);
            return r;
        }

        public long TotalBytes() { long n = 0; foreach (SaveItem i in SelectedItems()) n += i.Bytes; return n; }
        public long TotalFiles() { long n = 0; foreach (SaveItem i in SelectedItems()) n += i.Files; return n; }
        public long MaxFile() { long n = 0; foreach (SaveItem i in SelectedItems()) if (i.MaxFile > n) n = i.MaxFile; return n; }

        public double EstimateSeconds()
        {
            double bytesPerSec = Math.Max(1, Settings.SpeedMBs) * 1024.0 * 1024.0;
            return TotalBytes() / bytesPerSec + TotalFiles() * 0.004;
        }
    }

    public static class SavePlanBuilder
    {
        /// <summary>Costruisce l'elenco di cose salvabili per un profilo e ne misura la dimensione.</summary>
        public static SavePlan Build(ProfileInfo profile, string currentProfile, Settings settings, CancelFlag cancel, Action<string> status)
        {
            SavePlan plan = new SavePlan();
            plan.Profile = profile; plan.Settings = settings; plan.Verify = settings.Verify; plan.IncludeWifi = settings.IncludeWifi;
            Exclusions ex = settings.ToExclusions();
            string documents = null;

            foreach (FolderKind k in KnownFolders.All)
            {
                if (cancel != null && cancel.IsCancelled) break;
                if (status != null) status("Controllo " + KnownFolders.Label(k) + "...");
                string note;
                string path = FolderResolver.Resolve(profile.Path, k, currentProfile, out note);
                if (note != null) plan.Warnings.Add(note);
                if (k == FolderKind.Documents) documents = path;
                SaveItem it = new SaveItem();
                it.Key = KnownFolders.Key(k); it.Label = KnownFolders.Label(k); it.SourceDir = path;
                if (!Directory.Exists(path)) { it.Available = false; it.Selected = false; it.Note = "cartella non trovata"; plan.Items.Add(it); continue; }
                FillFromScan(it, FolderScanner.Scan(path, ex, settings.SkipCloudOnly, DiskCheck.Fat32MaxFile, cancel), plan);
                it.Selected = it.Files > 0;
                plan.Items.Add(it);
            }

            AddOutlook(plan, profile, documents, ex, cancel, status);
            AddBookmarks(plan, profile);
            return plan;
        }

        public static SaveItem ScanExtraFolder(SavePlan plan, string path, CancelFlag cancel)
        {
            string full = Path.GetFullPath(path);
            if (Util.IsRoot(full)) throw new BackupException("Scegli una cartella, non un intero disco.");
            if (!Directory.Exists(full)) throw new BackupException("La cartella non esiste: " + full);
            foreach (SaveItem x in plan.Items)
                if (x.SourceDir != null && Util.IsUnder(full, x.SourceDir) && x.Selected && x.UsesRobocopy)
                    throw new BackupException("Questa cartella e' gia' dentro \"" + x.Label + "\".");
            int n = 1;
            foreach (SaveItem x in plan.Items) if (x.Key.StartsWith("Extra", StringComparison.Ordinal)) n++;
            SaveItem it = new SaveItem();
            it.Key = "Extra" + n + "_" + Util.SafeName(Path.GetFileName(Util.TrimSlash(full)));
            it.Label = Path.GetFileName(Util.TrimSlash(full)) + " (cartella aggiunta)";
            it.SourceDir = full;
            FillFromScan(it, FolderScanner.Scan(full, plan.Settings.ToExclusions(), plan.Settings.SkipCloudOnly, DiskCheck.Fat32MaxFile, cancel), plan);
            plan.Items.Add(it);
            return it;
        }

        private static void FillFromScan(SaveItem it, ScanResult s, SavePlan plan)
        {
            it.Files = s.Files; it.Bytes = s.Bytes; it.MaxFile = s.MaxFileBytes; it.BigFiles = s.BigFiles;
            List<string> notes = new List<string>();
            if (s.SkippedLinks.Count > 0)
            {
                notes.Add(s.SkippedLinks.Count + " collegamenti saltati");
                plan.Warnings.Add(it.Label + ": collegamenti (junction) non seguiti, quindi i loro file non sono copiati: " + string.Join("; ", s.SkippedLinks.GetRange(0, Math.Min(5, s.SkippedLinks.Count)).ToArray()));
            }
            if (s.CloudSkipped > 0)
            {
                notes.Add(s.CloudSkipped + " file solo online non copiati");
                plan.Warnings.Add(it.Label + ": " + s.CloudSkipped + " file sono solo nel cloud (OneDrive) e non vengono scaricati ne' copiati.");
            }
            if (s.CloudRecall > 0)
                plan.Warnings.Add(it.Label + ": " + s.CloudRecall + " file OneDrive 'da richiamare' verranno scaricati durante la copia (puo' essere lento e usare rete).");
            if (s.ExcludedFiles > 0) notes.Add(s.ExcludedFiles + " esclusi");
            if (s.Problems.Count > 0)
            {
                notes.Add(s.Problems.Count + " percorsi non leggibili");
                plan.Warnings.Add(it.Label + ": " + s.Problems[0]);
            }
            it.Note = string.Join(", ", notes.ToArray());
        }

        private static void AddOutlook(SavePlan plan, ProfileInfo profile, string documents, Exclusions ex, CancelFlag cancel, Action<string> status)
        {
            if (status != null) status("Cerco i file di Outlook...");
            List<string> pst = OutlookFinder.FindPst(profile.Path, documents);
            bool running = Processes.OutlookRunning();
            // I PST dentro una cartella gia' scelta (es. Documenti) vengono copiati con quella cartella: niente doppioni.
            Dictionary<string, List<string>> byDir = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (string f in pst)
            {
                string dir = Path.GetDirectoryName(f);
                bool covered = false;
                foreach (SaveItem x in plan.Items)
                    if (x.Selected && x.Available && x.SourceDir != null && Util.IsUnder(dir, x.SourceDir)) { covered = true; break; }
                if (covered)
                {
                    if (running) plan.Warnings.Add("Outlook e' aperto e il file " + f + " fa parte di una cartella da copiare: potrebbe non copiarsi. Chiudi Outlook e riprova.");
                    continue;
                }
                if (!byDir.ContainsKey(dir)) byDir[dir] = new List<string>();
                byDir[dir].Add(Path.GetFileName(f));
            }
            int idx = 0;
            foreach (KeyValuePair<string, List<string>> kv in byDir)
            {
                idx++;
                SaveItem it = new SaveItem();
                it.Key = idx == 1 ? "OutlookPst" : "OutlookPst" + idx;
                it.Label = "Posta di Outlook (file PST)";
                it.Kind = EntryKind.Files; it.SourceDir = kv.Key; it.FileNames = kv.Value.ToArray();
                ScanResult s = FolderScanner.Scan(kv.Key, null, false, DiskCheck.Fat32MaxFile, cancel, false, it.FileNames);
                it.Files = s.Files; it.Bytes = s.Bytes; it.MaxFile = s.MaxFileBytes; it.BigFiles = s.BigFiles;
                if (running) { it.Selected = false; it.Note = "Outlook e' aperto: chiudilo e ricontrolla"; plan.Warnings.Add("Outlook e' aperto: i file PST non vengono selezionati. Chiudi Outlook e premi Ricontrolla."); }
                plan.Items.Add(it);
            }
            string sig = OutlookFinder.SignaturesDir(profile.Path);
            if (Directory.Exists(sig))
            {
                SaveItem it = new SaveItem();
                it.Key = "OutlookFirme"; it.Label = "Firme di Outlook"; it.SourceDir = sig;
                FillFromScan(it, FolderScanner.Scan(sig, ex, false, 0, cancel), plan);
                it.Selected = it.Files > 0;
                plan.Items.Add(it);
            }
        }

        private static void AddBookmarks(SavePlan plan, ProfileInfo profile)
        {
            List<BookmarkSource> src = BrowserFinder.Find(profile.Path);
            if (src.Count == 0) return;
            SaveItem it = new SaveItem();
            it.Key = "Segnalibri"; it.Label = "Preferiti dei browser"; it.Kind = EntryKind.Bookmarks; it.Bookmarks = src;
            it.SourceDir = profile.Path;
            long bytes = 0;
            foreach (BookmarkSource b in src)
            {
                try { bytes += new FileInfo(b.FilePath).Length; } catch (Exception) { }
                if (b.IsFirefox && BrowserFinder.BrowserRunning(b))
                    plan.Warnings.Add("Firefox e' aperto: il suo file dei preferiti verra' saltato. Chiudi Firefox e premi Ricontrolla.");
            }
            it.Files = src.Count; it.Bytes = bytes; it.MaxFile = bytes;
            it.Note = src.Count + " profili browser";
            plan.Items.Add(it);
        }
    }
}
