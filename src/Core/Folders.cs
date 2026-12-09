using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace MigraPC.Core
{
    public enum FolderKind { Desktop, Documents, Pictures, Music, Videos, Downloads }

    public sealed class ProfileInfo
    {
        public string Name;
        public string Path;
        public bool IsCurrent;
        public override string ToString() { return Name + (IsCurrent ? " (utente attuale)" : ""); }
    }

    public static class KnownFolders
    {
        public static readonly FolderKind[] All =
        {
            FolderKind.Desktop, FolderKind.Documents, FolderKind.Pictures,
            FolderKind.Music, FolderKind.Videos, FolderKind.Downloads
        };

        [DllImport("shell32.dll")]
        private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);

        public static Guid IdOf(FolderKind k)
        {
            switch (k)
            {
                case FolderKind.Desktop: return new Guid("B4BFCC3A-DB2C-424C-B029-7FE99A87C641");
                case FolderKind.Documents: return new Guid("FDD39AD0-238F-46AF-ADB4-6C85480369C7");
                case FolderKind.Pictures: return new Guid("33E28130-4E1E-4676-835A-98395C3BC3BB");
                case FolderKind.Music: return new Guid("4BD8D571-6D19-48D3-BE97-422220080E43");
                case FolderKind.Videos: return new Guid("18989B1D-99B5-455B-841C-AB7C74E4DDFC");
                default: return new Guid("374DE290-123F-4565-9164-39C4925E467B");
            }
        }

        public static string Label(FolderKind k)
        {
            switch (k)
            {
                case FolderKind.Desktop: return "Desktop";
                case FolderKind.Documents: return "Documenti";
                case FolderKind.Pictures: return "Immagini";
                case FolderKind.Music: return "Musica";
                case FolderKind.Videos: return "Video";
                default: return "Download";
            }
        }

        public static string Key(FolderKind k) { return k.ToString(); }

        public static bool TryParseKey(string key, out FolderKind kind)
        {
            foreach (FolderKind k in All)
                if (string.Equals(k.ToString(), key, StringComparison.Ordinal)) { kind = k; return true; }
            kind = FolderKind.Desktop;
            return false;
        }

        /// <summary>Percorso reale della cartella per l'utente che sta eseguendo il programma (segue spostamenti e OneDrive).</summary>
        public static string GetCurrentUserPath(FolderKind k)
        {
            IntPtr p = IntPtr.Zero;
            try
            {
                int hr = SHGetKnownFolderPath(IdOf(k), 0x4000 /* KF_FLAG_DONT_VERIFY */, IntPtr.Zero, out p);
                if (hr == 0 && p != IntPtr.Zero) return Marshal.PtrToStringUni(p);
            }
            catch (Exception) { }
            finally { if (p != IntPtr.Zero) Marshal.FreeCoTaskMem(p); }
            return null;
        }

        public static string CurrentProfilePath()
        {
            return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }
    }

    public static class Profiles
    {
        private static readonly string[] Skip = { "Public", "Default", "Default User", "All Users", "desktop.ini" };

        public static string UsersRoot()
        {
            string sys = Environment.GetEnvironmentVariable("SystemDrive");
            if (string.IsNullOrEmpty(sys)) sys = "C:";
            return sys + "\\Users";
        }

        public static List<ProfileInfo> List(string usersRoot, string currentProfile)
        {
            List<ProfileInfo> r = new List<ProfileInfo>();
            try
            {
                if (Directory.Exists(usersRoot))
                {
                    foreach (string d in Directory.GetDirectories(usersRoot))
                    {
                        string name = System.IO.Path.GetFileName(d);
                        if (Array.IndexOf(Skip, name) >= 0) continue;
                        bool looksLikeProfile = File.Exists(System.IO.Path.Combine(d, "NTUSER.DAT")) || Directory.Exists(System.IO.Path.Combine(d, "AppData"));
                        bool isCurrent = SamePath(d, currentProfile);
                        if (!looksLikeProfile && !isCurrent) continue;
                        ProfileInfo pi = new ProfileInfo();
                        pi.Name = name; pi.Path = d; pi.IsCurrent = isCurrent;
                        r.Add(pi);
                    }
                }
            }
            catch (Exception) { }
            if (currentProfile != null && !r.Exists(delegate (ProfileInfo x) { return x.IsCurrent; }) && Directory.Exists(currentProfile))
            {
                ProfileInfo pi = new ProfileInfo();
                pi.Name = System.IO.Path.GetFileName(currentProfile); pi.Path = currentProfile; pi.IsCurrent = true;
                r.Insert(0, pi);
            }
            r.Sort(delegate (ProfileInfo a, ProfileInfo b)
            {
                if (a.IsCurrent != b.IsCurrent) return a.IsCurrent ? -1 : 1;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            return r;
        }

        public static bool SamePath(string a, string b)
        {
            if (a == null || b == null) return false;
            return string.Equals(Util.TrimSlash(a), Util.TrimSlash(b), StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Trova le cartelle note di un profilo, anche di un utente diverso da quello attuale.</summary>
    public static class FolderResolver
    {
        private static string[] Names(FolderKind k)
        {
            switch (k)
            {
                case FolderKind.Desktop: return new[] { "Desktop" };
                case FolderKind.Documents: return new[] { "Documents", "Documenti" };
                case FolderKind.Pictures: return new[] { "Pictures", "Immagini" };
                case FolderKind.Music: return new[] { "Music", "Musica" };
                case FolderKind.Videos: return new[] { "Videos", "Video" };
                default: return new[] { "Downloads" };
            }
        }

        public static string DefaultName(FolderKind k) { return Names(k)[0]; }

        public static string Resolve(string profilePath, FolderKind kind, string currentProfile, out string note)
        {
            note = null;
            if (Profiles.SamePath(profilePath, currentProfile))
            {
                string api = KnownFolders.GetCurrentUserPath(kind);
                if (!string.IsNullOrEmpty(api)) return api;
            }
            return ResolveByLayout(profilePath, kind, out note);
        }

        /// <summary>Cerca la cartella guardando la struttura del profilo (cartella locale, poi OneDrive).</summary>
        public static string ResolveByLayout(string profilePath, FolderKind kind, out string note)
        {
            note = null;
            string local = System.IO.Path.Combine(profilePath, DefaultName(kind));
            foreach (string n in Names(kind))
            {
                string c = System.IO.Path.Combine(profilePath, n);
                if (Directory.Exists(c)) { local = c; break; }
            }
            bool localHas = HasContent(local);
            List<string> cloud = new List<string>();
            try
            {
                foreach (string od in Directory.GetDirectories(profilePath, "OneDrive*"))
                    foreach (string n in Names(kind))
                    {
                        string c = System.IO.Path.Combine(od, n);
                        if (Directory.Exists(c)) cloud.Add(c);
                    }
            }
            catch (Exception) { }
            if (localHas)
            {
                if (cloud.Count > 0 && HasContent(cloud[0]))
                    note = KnownFolders.Label(kind) + ": esiste anche una cartella OneDrive con file (" + cloud[0] + "), non inclusa.";
                return local;
            }
            if (cloud.Count > 0) return cloud[0];
            return local;
        }

        private static bool HasContent(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) return false;
                using (IEnumerator<string> e = Directory.EnumerateFileSystemEntries(dir).GetEnumerator())
                    return e.MoveNext();
            }
            catch (Exception) { return false; }
        }
    }
}
