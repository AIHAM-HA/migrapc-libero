using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace MigraPC.Core
{
    public enum VerifyMode { None = 0, Sample = 1, Full = 2 }

    /// <summary>Impostazioni salvate in impostazioni.json accanto a MigraPC.exe (se il file manca si usano i valori predefiniti).</summary>
    public sealed class Settings
    {
        public const string FileName = "impostazioni.json";

        public List<string> ExcludeDirs = new List<string> { "$RECYCLE.BIN", "System Volume Information" };
        public List<string> ExcludeFiles = new List<string> { "Thumbs.db", "desktop.ini", "~$*", "*.tmp" };
        public int Threads = 8;
        public VerifyMode Verify = VerifyMode.Sample;
        public bool SkipCloudOnly = true;
        public bool IncludeWifi = false;
        public int SpeedMBs = 60;

        public Exclusions ToExclusions()
        {
            Exclusions e = new Exclusions();
            e.Dirs.AddRange(ExcludeDirs);
            e.Files.AddRange(ExcludeFiles);
            return e;
        }

        public void Normalize()
        {
            if (Threads < 1) Threads = 1;
            if (Threads > 32) Threads = 32;
            if (SpeedMBs < 1) SpeedMBs = 1;
            if (SpeedMBs > 5000) SpeedMBs = 5000;
            ExcludeDirs = Clean(ExcludeDirs);
            ExcludeFiles = Clean(ExcludeFiles);
        }

        private static List<string> Clean(List<string> src)
        {
            List<string> r = new List<string>();
            if (src == null) return r;
            foreach (string s in src)
            {
                string t = (s ?? "").Trim();
                // Un nome con barre o virgolette non e' un nome semplice: lo scartiamo per non confondere robocopy.
                if (t.Length == 0 || t.IndexOfAny(new[] { '\\', '/', '"', ':' }) >= 0) continue;
                r.Add(t);
            }
            return r;
        }

        public static string DefaultPath()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            return Path.Combine(dir, FileName);
        }

        public static Settings Load(string path)
        {
            Settings s = new Settings();
            try
            {
                if (path != null && File.Exists(path))
                {
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    js.MaxJsonLength = 4 * 1024 * 1024;
                    Dictionary<string, object> d = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
                    if (d.ContainsKey("escludiCartelle")) s.ExcludeDirs = ToList(d["escludiCartelle"]);
                    if (d.ContainsKey("escludiFile")) s.ExcludeFiles = ToList(d["escludiFile"]);
                    if (d.ContainsKey("thread")) s.Threads = Convert.ToInt32(d["thread"]);
                    if (d.ContainsKey("verifica")) s.Verify = ParseVerify(Convert.ToString(d["verifica"]));
                    if (d.ContainsKey("saltaSoloCloud")) s.SkipCloudOnly = Convert.ToBoolean(d["saltaSoloCloud"]);
                    if (d.ContainsKey("wifi")) s.IncludeWifi = Convert.ToBoolean(d["wifi"]);
                    if (d.ContainsKey("velocitaStimataMBs")) s.SpeedMBs = Convert.ToInt32(d["velocitaStimataMBs"]);
                }
            }
            catch (Exception)
            {
                // File illeggibile: si torna ai valori predefiniti invece di bloccare l'app.
                s = new Settings();
            }
            s.Normalize();
            return s;
        }

        public void Save(string path)
        {
            Normalize();
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["escludiCartelle"] = ExcludeDirs;
            d["escludiFile"] = ExcludeFiles;
            d["thread"] = Threads;
            d["verifica"] = VerifyName(Verify);
            d["saltaSoloCloud"] = SkipCloudOnly;
            d["wifi"] = IncludeWifi;
            d["velocitaStimataMBs"] = SpeedMBs;
            JavaScriptSerializer js = new JavaScriptSerializer();
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, Json.Pretty(js.Serialize(d)));
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        public static string VerifyName(VerifyMode m)
        {
            switch (m)
            {
                case VerifyMode.None: return "nessuna";
                case VerifyMode.Full: return "completa";
                default: return "campione";
            }
        }

        public static VerifyMode ParseVerify(string s)
        {
            if (s == null) return VerifyMode.Sample;
            s = s.ToLowerInvariant();
            if (s == "nessuna") return VerifyMode.None;
            if (s == "completa") return VerifyMode.Full;
            return VerifyMode.Sample;
        }

        private static List<string> ToList(object o)
        {
            List<string> r = new List<string>();
            System.Collections.IEnumerable en = o as System.Collections.IEnumerable;
            if (en == null || o is string) return r;
            foreach (object x in en) r.Add(Convert.ToString(x));
            return r;
        }
    }

    /// <summary>Formattazione JSON leggibile (indentata) senza librerie esterne.</summary>
    public static class Json
    {
        public static string Pretty(string json)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            int indent = 0;
            bool inStr = false;
            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (inStr)
                {
                    sb.Append(c);
                    if (c == '\\' && i + 1 < json.Length) { sb.Append(json[++i]); }
                    else if (c == '"') inStr = false;
                    continue;
                }
                switch (c)
                {
                    case '"': inStr = true; sb.Append(c); break;
                    case '{':
                    case '[':
                        sb.Append(c);
                        if (i + 1 < json.Length && (json[i + 1] == '}' || json[i + 1] == ']')) break;
                        indent++; sb.Append("\r\n").Append(' ', indent * 2); break;
                    case '}':
                    case ']':
                        if (i > 0 && (json[i - 1] == '{' || json[i - 1] == '[')) { sb.Append(c); break; }
                        indent--; sb.Append("\r\n").Append(' ', indent * 2).Append(c); break;
                    case ',': sb.Append(c).Append("\r\n").Append(' ', indent * 2); break;
                    case ':': sb.Append(": "); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }
    }
}
