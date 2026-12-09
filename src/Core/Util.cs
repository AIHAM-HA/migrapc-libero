using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace MigraPC.Core
{
    /// <summary>Segnale di annullamento condiviso tra interfaccia e motore.</summary>
    public sealed class CancelFlag
    {
        private volatile bool _cancelled;
        public bool IsCancelled { get { return _cancelled; } }
        public void Cancel() { _cancelled = true; }
    }

    public static class AppInfo
    {
        public const string Name = "MigraPC Libero";

        public static string Version
        {
            get { return typeof(AppInfo).Assembly.GetName().Version.ToString(3); }
        }
    }

    public static class Util
    {
        private static readonly CultureInfo It = new CultureInfo("it-IT");

        public static string FormatBytes(long bytes)
        {
            if (bytes < 0) bytes = 0;
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            double v = bytes;
            int u = 0;
            while (v >= 1024 && u < units.Length - 1) { v /= 1024; u++; }
            if (u == 0) return bytes.ToString(It) + " B";
            return v.ToString(v >= 100 ? "0" : (v >= 10 ? "0.0" : "0.00"), It) + " " + units[u];
        }

        public static string FormatDuration(double seconds)
        {
            if (seconds < 0 || double.IsNaN(seconds) || double.IsInfinity(seconds)) return "-";
            if (seconds < 60) return "meno di 1 minuto";
            int minutes = (int)Math.Round(seconds / 60.0);
            if (minutes < 60) return "circa " + minutes + " min";
            int h = minutes / 60;
            int m = minutes % 60;
            return "circa " + h + " h " + m.ToString("00") + " min";
        }

        /// <summary>Rende una stringa utilizzabile come nome di file o cartella.</summary>
        public static string SafeName(string s)
        {
            if (string.IsNullOrEmpty(s)) return "_";
            char[] bad = Path.GetInvalidFileNameChars();
            StringBuilder sb = new StringBuilder();
            foreach (char c in s)
            {
                if (Array.IndexOf(bad, c) >= 0 || c < ' ') sb.Append('_'); else sb.Append(c);
            }
            string r = sb.ToString().Trim().TrimEnd('.', ' ');
            return r.Length == 0 ? "_" : r;
        }

        /// <summary>Vero se il percorso e' la radice di un disco (C:\ oppure \\server\share).</summary>
        public static bool IsRoot(string path)
        {
            string full = Path.GetFullPath(path);
            string root = Path.GetPathRoot(full);
            return string.Equals(full.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        public static string TrimSlash(string path)
        {
            return path.TrimEnd('\\', '/');
        }

        public static string SystemExe(string name)
        {
            return Path.Combine(Environment.SystemDirectory, name);
        }

        /// <summary>Vero se child e' uguale a parent o si trova sotto parent.</summary>
        public static bool IsUnder(string child, string parent)
        {
            string c = TrimSlash(Path.GetFullPath(child)) + "\\";
            string p = TrimSlash(Path.GetFullPath(parent)) + "\\";
            return c.StartsWith(p, StringComparison.OrdinalIgnoreCase);
        }

        public static string CombineSafe(string root, string relative)
        {
            if (!Manifest.IsSafeRelative(relative))
                throw new InvalidDataException("Percorso non valido nel manifest: " + relative);
            string full = Path.GetFullPath(Path.Combine(root, relative));
            if (!IsUnder(full, root))
                throw new InvalidDataException("Percorso fuori dalla cartella di backup: " + relative);
            return full;
        }

        public static void Add(List<string> list, string text, int cap)
        {
            if (list.Count < cap) list.Add(text);
        }
    }

    /// <summary>Confronto con caratteri jolly * e ? senza distinzione tra maiuscole e minuscole.</summary>
    public static class Wildcard
    {
        public static bool IsMatch(string pattern, string text)
        {
            if (pattern == null || text == null) return false;
            string p = pattern.ToLowerInvariant();
            string t = text.ToLowerInvariant();
            int pi = 0, ti = 0, star = -1, mark = 0;
            while (ti < t.Length)
            {
                if (pi < p.Length && (p[pi] == '?' || p[pi] == t[ti])) { pi++; ti++; }
                else if (pi < p.Length && p[pi] == '*') { star = pi++; mark = ti; }
                else if (star >= 0) { pi = star + 1; ti = ++mark; }
                else return false;
            }
            while (pi < p.Length && p[pi] == '*') pi++;
            return pi == p.Length;
        }
    }

    /// <summary>Elenchi di esclusione (stesse regole di /XD e /XF di robocopy, solo per nome).</summary>
    public sealed class Exclusions
    {
        public readonly List<string> Dirs = new List<string>();
        public readonly List<string> Files = new List<string>();

        public bool IsDirExcluded(string name)
        {
            foreach (string d in Dirs) if (Wildcard.IsMatch(d, name)) return true;
            return false;
        }

        public bool IsFileExcluded(string name)
        {
            foreach (string f in Files) if (Wildcard.IsMatch(f, name)) return true;
            return false;
        }
    }
}
