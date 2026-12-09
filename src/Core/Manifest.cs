using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace MigraPC.Core
{
    public static class EntryKind
    {
        public const string Folder = "cartella";     // albero di cartelle copiato con robocopy
        public const string Files = "file";          // file singoli (solo livello superiore)
        public const string Bookmarks = "segnalibri";
        public const string Wifi = "wifi";
    }

    public static class BackupStatus
    {
        public const string Running = "in corso";
        public const string Done = "completato";
        public const string WithErrors = "con errori";
        public const string Cancelled = "annullato";
    }

    public sealed class ManifestEntry
    {
        public string Key;
        public string Label;
        public string Kind;
        public string SourcePath;
        public string SubDir;          // relativa alla cartella di backup, es. dati\Desktop
        public long Files;             // trovati all'anteprima
        public long Bytes;
        public long Copied;
        public long Skipped;
        public long Failed;
        public long CopiedBytes;
        public long MaxFile;           // file piu' grande (serve a controllare FAT32 al ripristino)
        public int ExitCode;
        public string Status = "";     // ok | errori | annullato | saltato
        public string Note = "";
    }

    public sealed class Manifest
    {
        public const int FormatVersion = 1;

        public string AppVersion;
        public DateTime Created;
        public string PcName;
        public string UserName;
        public string ProfilePath;
        public string WindowsVersion;
        public string DestFormat;
        public string Status = BackupStatus.Running;
        public readonly List<ManifestEntry> Entries = new List<ManifestEntry>();
        public readonly List<string> Warnings = new List<string>();
        public readonly List<string> Errors = new List<string>();
        public string VerifyMode = "nessuna";
        public long VerifyChecked;
        public long VerifyDifferent;
        public readonly List<string> VerifyProblems = new List<string>();

        public long TotalFiles { get { long n = 0; foreach (ManifestEntry e in Entries) n += e.Files; return n; } }
        public long TotalBytes { get { long n = 0; foreach (ManifestEntry e in Entries) n += e.Bytes; return n; } }

        public static bool IsSafeRelative(string rel)
        {
            if (string.IsNullOrEmpty(rel)) return false;
            if (Path.IsPathRooted(rel) || rel.StartsWith("\\") || rel.StartsWith("/")) return false;
            if (rel.IndexOf(':') >= 0) return false;
            if (rel.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return false;
            foreach (string part in rel.Split('\\', '/'))
                if (part == "..") return false;
            return true;
        }

        public string ToJson()
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["formato"] = FormatVersion;
            d["app"] = AppInfo.Name;
            d["versioneApp"] = AppVersion;
            d["creato"] = Created.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
            d["pc"] = PcName;
            d["utente"] = UserName;
            d["profilo"] = ProfilePath;
            d["windows"] = WindowsVersion;
            d["formatoDisco"] = DestFormat;
            d["stato"] = Status;
            List<object> es = new List<object>();
            foreach (ManifestEntry e in Entries)
            {
                Dictionary<string, object> x = new Dictionary<string, object>();
                x["chiave"] = e.Key; x["etichetta"] = e.Label; x["tipo"] = e.Kind;
                x["origine"] = e.SourcePath; x["sottocartella"] = e.SubDir;
                x["file"] = e.Files; x["byte"] = e.Bytes;
                x["copiati"] = e.Copied; x["saltati"] = e.Skipped; x["errori"] = e.Failed;
                x["byteCopiati"] = e.CopiedBytes; x["fileMax"] = e.MaxFile; x["codiceRobocopy"] = e.ExitCode;
                x["esito"] = e.Status; x["nota"] = e.Note;
                es.Add(x);
            }
            d["voci"] = es;
            d["avvisi"] = new List<object>(Warnings.ToArray());
            d["erroriElenco"] = new List<object>(Errors.ToArray());
            Dictionary<string, object> v = new Dictionary<string, object>();
            v["modo"] = VerifyMode; v["controllati"] = VerifyChecked; v["differenti"] = VerifyDifferent;
            v["problemi"] = new List<object>(VerifyProblems.ToArray());
            d["verifica"] = v;
            JavaScriptSerializer js = new JavaScriptSerializer();
            js.MaxJsonLength = int.MaxValue;
            return Json.Pretty(js.Serialize(d));
        }

        public static Manifest FromJson(string json)
        {
            JavaScriptSerializer js = new JavaScriptSerializer();
            js.MaxJsonLength = int.MaxValue;
            Dictionary<string, object> d;
            try { d = js.Deserialize<Dictionary<string, object>>(json); }
            catch (Exception e) { throw new InvalidDataException("Il file manifest.json non e' leggibile: " + e.Message); }
            if (d == null || !d.ContainsKey("formato")) throw new InvalidDataException("Il file non sembra un manifest di MigraPC.");
            int fmt = Convert.ToInt32(d["formato"]);
            if (fmt > FormatVersion) throw new InvalidDataException("Questo backup e' stato creato da una versione piu' nuova di MigraPC.");

            Manifest m = new Manifest();
            m.AppVersion = Str(d, "versioneApp");
            DateTime dt;
            if (DateTime.TryParseExact(Str(d, "creato"), "yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt)) m.Created = dt;
            m.PcName = Str(d, "pc"); m.UserName = Str(d, "utente"); m.ProfilePath = Str(d, "profilo");
            m.WindowsVersion = Str(d, "windows"); m.DestFormat = Str(d, "formatoDisco");
            m.Status = Str(d, "stato");
            foreach (object o in List(d, "voci"))
            {
                Dictionary<string, object> x = o as Dictionary<string, object>;
                if (x == null) continue;
                ManifestEntry e = new ManifestEntry();
                e.Key = Str(x, "chiave"); e.Label = Str(x, "etichetta"); e.Kind = Str(x, "tipo");
                e.SourcePath = Str(x, "origine"); e.SubDir = Str(x, "sottocartella");
                e.Files = Num(x, "file"); e.Bytes = Num(x, "byte");
                e.Copied = Num(x, "copiati"); e.Skipped = Num(x, "saltati"); e.Failed = Num(x, "errori");
                e.CopiedBytes = Num(x, "byteCopiati"); e.MaxFile = Num(x, "fileMax"); e.ExitCode = (int)Num(x, "codiceRobocopy");
                e.Status = Str(x, "esito"); e.Note = Str(x, "nota");
                m.Entries.Add(e);
            }
            foreach (object o in List(d, "avvisi")) m.Warnings.Add(Convert.ToString(o));
            foreach (object o in List(d, "erroriElenco")) m.Errors.Add(Convert.ToString(o));
            object vo;
            if (d.TryGetValue("verifica", out vo))
            {
                Dictionary<string, object> v = vo as Dictionary<string, object>;
                if (v != null)
                {
                    m.VerifyMode = Str(v, "modo"); m.VerifyChecked = Num(v, "controllati"); m.VerifyDifferent = Num(v, "differenti");
                    foreach (object o in List(v, "problemi")) m.VerifyProblems.Add(Convert.ToString(o));
                }
            }
            return m;
        }

        /// <summary>Controlla che le sottocartelle del manifest non escano dalla cartella di backup.</summary>
        public void Validate()
        {
            foreach (ManifestEntry e in Entries)
            {
                if (string.IsNullOrEmpty(e.Key) || !Manifest.IsSafeRelative(e.Key))
                    throw new InvalidDataException("Voce con nome non valido nel manifest.");
                if (e.Kind != EntryKind.Wifi || !string.IsNullOrEmpty(e.SubDir))
                    if (!IsSafeRelative(e.SubDir))
                        throw new InvalidDataException("Percorso non sicuro nel manifest: " + e.SubDir);
            }
        }

        public static Manifest Load(string backupDir)
        {
            string p = Path.Combine(backupDir, "manifest.json");
            if (!File.Exists(p)) throw new FileNotFoundException("In questa cartella non c'e' manifest.json: non e' un backup di MigraPC.");
            Manifest m = FromJson(File.ReadAllText(p, Encoding.UTF8));
            m.Validate();
            return m;
        }

        public void Save(string backupDir)
        {
            string p = Path.Combine(backupDir, "manifest.json");
            string tmp = p + ".tmp";
            File.WriteAllText(tmp, ToJson(), new UTF8Encoding(false));
            if (File.Exists(p)) File.Delete(p);
            File.Move(tmp, p);
        }

        private static string Str(Dictionary<string, object> d, string k)
        {
            object o;
            return d.TryGetValue(k, out o) && o != null ? Convert.ToString(o, CultureInfo.InvariantCulture) : "";
        }

        private static long Num(Dictionary<string, object> d, string k)
        {
            object o;
            if (d.TryGetValue(k, out o) && o != null) return Convert.ToInt64(o, CultureInfo.InvariantCulture);
            return 0;
        }

        private static IEnumerable List(Dictionary<string, object> d, string k)
        {
            object o;
            if (d.TryGetValue(k, out o) && o is IEnumerable && !(o is string)) return (IEnumerable)o;
            return new object[0];
        }
    }
}
