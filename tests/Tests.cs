using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using MigraPC.Core;

namespace MigraPC.Tests
{
    internal static class T
    {
        public static int Passed, Failed;

        public static void Run(string name, Action a)
        {
            try { a(); Passed++; Console.WriteLine("OK    " + name); }
            catch (Exception e)
            {
                Failed++;
                Console.WriteLine("FAIL  " + name + " -> " + e.Message);
                if (!(e is AssertException)) Console.WriteLine("      " + e.GetType().Name + ": " + e.StackTrace);
            }
        }

        public static void True(bool c, string msg) { if (!c) throw new AssertException(msg); }

        public static void Eq<X>(X expected, X actual, string msg)
        {
            if (!object.Equals(expected, actual)) throw new AssertException(msg + " (atteso '" + expected + "', trovato '" + actual + "')");
        }

        public static void Throws<E>(Action a, string msg) where E : Exception
        {
            try { a(); }
            catch (E) { return; }
            throw new AssertException(msg + " (eccezione " + typeof(E).Name + " non lanciata)");
        }
    }

    internal sealed class AssertException : Exception
    {
        public AssertException(string m) : base(m) { }
    }

    internal static class Fs
    {
        public static void W(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }

        public static void WB(string path, int size, int seed)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            byte[] b = new byte[size];
            new Random(seed).NextBytes(b);
            File.WriteAllBytes(path, b);
        }

        public static string Hash(string path)
        {
            using (SHA256 s = SHA256.Create()) return BitConverter.ToString(s.ComputeHash(File.ReadAllBytes(path)));
        }

        /// <summary>Fotografia di una cartella: percorso relativo -> hash (cartelle -> "DIR").</summary>
        public static SortedDictionary<string, string> Snapshot(string root)
        {
            SortedDictionary<string, string> d = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string f in Directory.GetFiles(root, "*", SearchOption.AllDirectories)) d[f.Substring(root.Length)] = Hash(f);
            foreach (string f in Directory.GetDirectories(root, "*", SearchOption.AllDirectories)) d[f.Substring(root.Length)] = "DIR";
            return d;
        }

        public static void SameSnapshot(SortedDictionary<string, string> a, SortedDictionary<string, string> b, string what)
        {
            foreach (KeyValuePair<string, string> kv in a)
            {
                string o;
                T.True(b.TryGetValue(kv.Key, out o), what + ": manca " + kv.Key);
                T.Eq(kv.Value, o, what + ": contenuto diverso in " + kv.Key);
            }
            foreach (string k in b.Keys) T.True(a.ContainsKey(k), what + ": elemento in piu' " + k);
        }
    }

    internal static class Program
    {
        private static int Main()
        {
            Console.WriteLine("MigraPC Libero - test " + AppInfo.Version);
            PureTests();
            string tmp = Path.Combine(Path.GetTempPath(), "Mig ra PC test citta' " + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tmp);
            try
            {
                FsTests(tmp);
                CopyTests(tmp);
            }
            finally
            {
                try { Directory.Delete(tmp, true); }
                catch (Exception e) { Console.WriteLine("Pulizia temp non riuscita: " + e.Message); }
            }
            Console.WriteLine();
            Console.WriteLine("Risultato: " + T.Passed + " ok, " + T.Failed + " falliti");
            return T.Failed == 0 ? 0 : 1;
        }

        // ------------------------------------------------------------------ logica pura
        private static void PureTests()
        {
            T.Run("Wildcard: * e ? senza maiuscole", delegate
            {
                T.True(Wildcard.IsMatch("*.tmp", "FILE.TMP"), "*.tmp");
                T.True(Wildcard.IsMatch("~$*", "~$doc.docx"), "~$*");
                T.True(Wildcard.IsMatch("a?c", "abc"), "a?c");
                T.True(!Wildcard.IsMatch("a?c", "ac"), "a?c non deve combaciare con ac");
                T.True(!Wildcard.IsMatch("*.tmp", "file.tmp.txt"), "estensione diversa");
                T.True(Wildcard.IsMatch("Thumbs.db", "thumbs.DB"), "nome esatto");
            });

            T.Run("Robocopy salvataggio: opzioni attese e mai distruttive", delegate
            {
                RobocopyOptions o = new RobocopyOptions();
                o.Source = @"C:\Users\x\Desktop\"; o.Dest = @"E:\MigraPC\a b\dati\Desktop"; o.LogFile = @"E:\MigraPC\a b\log\r.log";
                o.ExcludeDirs.Add("System Volume Information"); o.ExcludeFiles.Add("*.tmp");
                List<string> a = RobocopyArgs.Build(o);
                string cl = RobocopyArgs.ToCommandLine(a);
                foreach (string must in new[] { "/E", "/COPY:DAT", "/DCOPY:T", "/R:2", "/W:2", "/MT:8", "/XJ", "/NP" })
                    T.True(a.Contains(must), "manca " + must);
                T.Eq(@"C:\Users\x\Desktop", a[0], "origine senza barra finale");
                T.True(cl.Contains("\"E:\\MigraPC\\a b\\dati\\Desktop\""), "destinazione tra virgolette: " + cl);
                T.True(cl.Contains("\"/UNILOG+:E:\\MigraPC\\a b\\log\\r.log\""), "log unicode: " + cl);
                T.True(cl.Contains("/XD \"System Volume Information\""), "esclusione cartelle: " + cl);
                T.True(cl.Contains("/XF *.tmp"), "esclusione file");
                T.True(!a.Contains("/XC") && !a.Contains("/XN") && !a.Contains("/XO"), "in salvataggio non si escludono file diversi");
                foreach (string bad in new[] { "/MIR", "/PURGE", "/MOV", "/MOVE" })
                {
                    string b = bad;
                    T.True(!a.Exists(delegate (string t) { return t.Equals(b, StringComparison.OrdinalIgnoreCase); }), "presente " + bad);
                }
            });

            T.Run("Robocopy ripristino: /XC /XN /XO, /FFT, /L", delegate
            {
                RobocopyOptions o = new RobocopyOptions();
                o.Source = @"E:\b\dati\Desktop"; o.Dest = @"C:\Users\n\Desktop"; o.Restore = true; o.Fft = true; o.ListOnly = true;
                List<string> a = RobocopyArgs.Build(o);
                foreach (string must in new[] { "/XC", "/XN", "/XO", "/FFT", "/L", "/E" }) T.True(a.Contains(must), "manca " + must);
            });

            T.Run("Robocopy: file singoli senza /E", delegate
            {
                RobocopyOptions o = new RobocopyOptions();
                o.Source = @"C:\Users\x\Documents\File di Outlook"; o.Dest = @"E:\b\dati\OutlookPst"; o.Files = new[] { "a.pst" };
                List<string> a = RobocopyArgs.Build(o);
                T.True(!a.Contains("/E"), "/E non deve esserci");
                T.Eq("a.pst", a[2], "nome file dopo la destinazione");
            });

            T.Run("Robocopy: radici di disco rifiutate, opzioni vietate bloccate", delegate
            {
                RobocopyOptions o = new RobocopyOptions(); o.Source = @"C:\"; o.Dest = @"E:\x";
                T.Throws<ArgumentException>(delegate { RobocopyArgs.Build(o); }, "origine = radice disco");
                o.Source = @"C:\x"; o.Dest = @"E:\";
                T.Throws<ArgumentException>(delegate { RobocopyArgs.Build(o); }, "destinazione = radice disco");
                foreach (string bad in new[] { "/MIR", "/purge", "/MOV", "/MOVE", "/MOVE+" })
                {
                    string b = bad;
                    T.Throws<InvalidOperationException>(delegate { RobocopyArgs.AssertSafe(new List<string> { "a", "b", b }); }, b);
                }
            });

            T.Run("Robocopy: codici di uscita 0-7 ok, 8 o piu' errore", delegate
            {
                for (int c = 0; c <= 7; c++) T.True(RobocopyExit.IsSuccess(c), "codice " + c);
                foreach (int c in new[] { 8, 9, 15, 16, 17, 24, 31, -1 }) T.True(!RobocopyExit.IsSuccess(c), "codice " + c);
                T.True(RobocopyExit.Describe(1).Contains("copiati"), "descrizione 1");
                T.True(RobocopyExit.Describe(8).Contains("ERRORE"), "descrizione 8");
                T.True(RobocopyExit.Describe(16).Contains("GRAVE"), "descrizione 16");
                T.True(RobocopyExit.Describe(0).Contains("gia' a posto"), "descrizione 0");
            });

            T.Run("Log robocopy: righe file e riepilogo (italiano e inglese)", delegate
            {
                long size; string path;
                T.True(RobocopyLog.TryParseFileLine("\t    Nuovo file\t\t       6\tC:\\a b\\x.txt", out size, out path), "riga italiana");
                T.Eq(6L, size, "dimensione"); T.Eq(@"C:\a b\x.txt", path, "percorso");
                T.True(RobocopyLog.TryParseFileLine("\t    New File  \t\t  1234567\tD:\\y\\z.bin", out size, out path), "riga inglese");
                T.Eq(1234567L, size, "dimensione en");
                T.True(!RobocopyLog.TryParseFileLine("   Avviato: giovedi 10 dicembre", out size, out path), "riga non file");
                T.True(RobocopyLog.IsErrorLine("2026/12/10 00:00:00 ERRORE 5 (0x00000005) Copia file C:\\x"), "errore it");
                T.True(RobocopyLog.IsErrorLine("2026/12/10 00:00:00 ERROR 32 (0x00000020) Copying File C:\\x"), "errore en");
                string it = "              Totale   Copiato  IgnorateNon corrispondentiNon riuscitaSupplementari\r\n" +
                            "Directory:         2         2         0         0         0         0\r\n" +
                            "     File:         3         2         1         0         1         0\r\n" +
                            "     Byte:        14        12         2         0         0         0\r\n" +
                            "   Durata:   0:00:00   0:00:00                       0:00:00   0:00:00\r\n";
                RobocopyResult r = new RobocopyResult();
                T.True(RobocopyLog.TryParseSummary(it, r), "riepilogo");
                T.Eq(3L, r.FilesTotal, "totale"); T.Eq(2L, r.FilesCopied, "copiati"); T.Eq(1L, r.FilesSkipped, "ignorati");
                T.Eq(1L, r.FilesFailed, "non riusciti"); T.Eq(12L, r.BytesCopied, "byte copiati");
            });

            T.Run("Disco: FAT32 blocca file oltre 4 GB, exFAT usa /FFT, NTFS libero", delegate
            {
                DiskVerdict v = DiskCheck.Evaluate("FAT32", 100L << 30, 10L << 30, 5L << 30);
                T.True(!v.Allowed, "FAT32 con file da 5 GB deve bloccare"); T.True(v.NeedFft, "FAT32 richiede /FFT");
                v = DiskCheck.Evaluate("FAT32", 100L << 30, 10L << 30, 4294967295L);
                T.True(v.Allowed, "un file da 4 GiB - 1 byte e' ammesso");
                v = DiskCheck.Evaluate("exFAT", 100L << 30, 10L << 30, 50L << 30);
                T.True(v.Allowed && v.NeedFft, "exFAT: ammesso con /FFT");
                v = DiskCheck.Evaluate("NTFS", 100L << 30, 10L << 30, 50L << 30);
                T.True(v.Allowed && !v.NeedFft && v.Warnings.Count == 0, "NTFS: nessun avviso");
            });

            T.Run("Disco: spazio insufficiente blocca, spazio al limite avvisa", delegate
            {
                DiskVerdict v = DiskCheck.Evaluate("NTFS", 5L << 30, 6L << 30, 1L << 20);
                T.True(!v.Allowed, "meno spazio del necessario");
                v = DiskCheck.Evaluate("NTFS", (10L << 30) + (50L << 20), 10L << 30, 1L << 20);
                T.True(v.Allowed && v.Warnings.Count == 1, "quasi pieno: avviso");
            });

            T.Run("Disco: formato e spazio reali del disco di sistema", delegate
            {
                DiskInfo d = DiskCheck.Query(Environment.SystemDirectory);
                T.True(d.Ok, "query: " + d.Error);
                T.True(d.Format.Length > 0 && d.TotalBytes > 0 && d.FreeBytes > 0 && d.FreeBytes <= d.TotalBytes, "valori coerenti");
            });

            T.Run("Manifest: scrittura e lettura identiche", delegate
            {
                Manifest m = SampleManifest();
                Manifest r = Manifest.FromJson(m.ToJson());
                T.Eq(m.PcName, r.PcName, "pc"); T.Eq(m.Status, r.Status, "stato");
                T.Eq(2, r.Entries.Count, "voci");
                T.Eq(@"C:\Users\città\Desktop", r.Entries[0].SourcePath, "percorso con accento e barre");
                T.Eq(1234567890123L, r.Entries[0].Bytes, "byte oltre 32 bit");
                T.Eq(5L, r.Entries[1].Failed, "errori");
                T.Eq("a \"virgolette\" e \\ barra", r.Warnings[0], "escape JSON");
                T.Eq(new DateTime(2026, 12, 10, 8, 30, 5), r.Created, "data");
                T.Eq(3L, r.VerifyChecked, "verifica");
            });

            T.Run("Manifest: percorsi che escono dal backup rifiutati", delegate
            {
                foreach (string bad in new[] { @"..\fuori", @"dati\..\..\x", @"C:\Windows", @"\\server\share", "/etc", "", @"dati\a:b" })
                    T.True(!Manifest.IsSafeRelative(bad), "accettato: " + bad);
                T.True(Manifest.IsSafeRelative(@"dati\Desktop"), "percorso valido");
                Manifest m = SampleManifest(); m.Entries[0].SubDir = @"..\..\Windows";
                T.Throws<InvalidDataException>(delegate { m.Validate(); }, "validate");
                T.Throws<InvalidDataException>(delegate { Util.CombineSafe(@"E:\backup", @"..\x"); }, "CombineSafe");
            });

            T.Run("Manifest: file non valido o di versione futura rifiutato", delegate
            {
                T.Throws<InvalidDataException>(delegate { Manifest.FromJson("non e' json"); }, "testo");
                T.Throws<InvalidDataException>(delegate { Manifest.FromJson("{\"a\":1}"); }, "json senza formato");
                T.Throws<InvalidDataException>(delegate { Manifest.FromJson("{\"formato\":99}"); }, "formato futuro");
            });

            T.Run("Cartelle note: GUID giusti (confronto con Windows)", delegate
            {
                Check(FolderKind.Desktop, Environment.SpecialFolder.DesktopDirectory);
                Check(FolderKind.Documents, Environment.SpecialFolder.MyDocuments);
                Check(FolderKind.Pictures, Environment.SpecialFolder.MyPictures);
                Check(FolderKind.Music, Environment.SpecialFolder.MyMusic);
                Check(FolderKind.Videos, Environment.SpecialFolder.MyVideos);
                string dl = KnownFolders.GetCurrentUserPath(FolderKind.Downloads);
                T.True(!string.IsNullOrEmpty(dl) && dl.EndsWith("Downloads", StringComparison.OrdinalIgnoreCase), "Download: " + dl);
            });

            T.Run("Verifica SHA-256: vettore noto e campione deterministico", delegate
            {
                string f = Path.GetTempFileName();
                try
                {
                    File.WriteAllText(f, "abc");
                    T.Eq("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD", Verifier.Sha256(f, null), "SHA-256 di abc");
                }
                finally { File.Delete(f); }
                int sel = 0;
                for (int i = 0; i < 10000; i++) if (Verifier.IsSelected("cartella\\file" + i + ".txt", VerifyMode.Sample, 100)) sel++;
                T.True(sel > 40 && sel < 200, "circa 1% dei file, trovati " + sel);
                T.Eq(Verifier.IsSelected("x\\y.txt", VerifyMode.Sample, 7), Verifier.IsSelected("x\\y.txt", VerifyMode.Sample, 7), "deterministico");
                T.True(Verifier.IsSelected("qualunque", VerifyMode.Full, 100), "completa = tutti");
                T.True(!Verifier.IsSelected("qualunque", VerifyMode.None, 1), "nessuna = nessuno");
            });

            T.Run("Preferiti: JSON di Chrome -> HTML importabile", delegate
            {
                string json = "{\"roots\":{\"bookmark_bar\":{\"name\":\"Barra\",\"type\":\"folder\",\"children\":[" +
                              "{\"type\":\"url\",\"name\":\"Sito <uno> & co\",\"url\":\"https://esempio.it/?a=1&b=2\"}," +
                              "{\"type\":\"folder\",\"name\":\"Lavoro\",\"children\":[{\"type\":\"url\",\"name\":\"Due\",\"url\":\"https://due.it\"}]}]}," +
                              "\"other\":{\"name\":\"Altri\",\"type\":\"folder\",\"children\":[]}}}";
                string html = BookmarkHtml.FromChromiumJson(json);
                T.True(html.StartsWith("<!DOCTYPE NETSCAPE-Bookmark-file-1>"), "intestazione");
                T.True(html.Contains("HREF=\"https://esempio.it/?a=1&amp;b=2\""), "url codificato");
                T.True(html.Contains(">Sito &lt;uno&gt; &amp; co</A>"), "nome codificato");
                T.True(html.Contains("<H3>Lavoro</H3>") && html.Contains("https://due.it"), "cartella annidata");
            });

            T.Run("Rapporto: testo e HTML (con codifica dei caratteri speciali)", delegate
            {
                ReportData r = ReportData.FromManifest(SampleManifest(), @"E:\MigraPC\x");
                r.Warnings.Add("<script>alert(1)</script>");
                string html = ReportWriter.Html(r), txt = ReportWriter.Text(r);
                T.True(!html.Contains("<script>alert"), "script non codificato");
                T.True(html.Contains("&lt;script&gt;"), "script codificato");
                T.True(txt.Contains("Desktop") && txt.Contains("Esito:"), "testo");
                T.True(txt.Contains("password"), "nota su cio' che non si copia");
            });

            T.Run("Impostazioni: salvataggio, lettura e nomi non validi scartati", delegate
            {
                string f = Path.Combine(Path.GetTempPath(), "migrapc-imp-" + Guid.NewGuid().ToString("N") + ".json");
                try
                {
                    Settings s = new Settings();
                    s.ExcludeFiles.Add("C:\\x\\y"); s.ExcludeDirs.Add("node_modules"); s.Threads = 99; s.Verify = VerifyMode.Full; s.IncludeWifi = true;
                    s.Save(f);
                    Settings r = Settings.Load(f);
                    T.Eq(32, r.Threads, "thread limitati a 32"); T.Eq(VerifyMode.Full, r.Verify, "verifica"); T.True(r.IncludeWifi, "wifi");
                    T.True(r.ExcludeDirs.Contains("node_modules"), "cartella esclusa");
                    T.True(!r.ExcludeFiles.Contains("C:\\x\\y"), "nome con percorso scartato");
                    File.WriteAllText(f, "{rotto");
                    T.Eq(8, Settings.Load(f).Threads, "file rotto: valori predefiniti");
                    T.Eq(8, Settings.Load(Path.Combine(Path.GetTempPath(), "non-esiste.json")).Threads, "file assente: valori predefiniti");
                }
                finally { if (File.Exists(f)) File.Delete(f); }
            });

            T.Run("Utilita': dimensioni, durate, nomi sicuri", delegate
            {
                T.Eq("0 B", Util.FormatBytes(0), "0");
                T.Eq("1,00 KB", Util.FormatBytes(1024), "KB");
                T.True(Util.FormatBytes(5L << 30).StartsWith("5,00"), "GB");
                T.True(Util.SafeName("a:b*c?").IndexOfAny(Path.GetInvalidFileNameChars()) < 0, "caratteri vietati");
                T.Eq("_", Util.SafeName("..."), "solo punti");
                T.True(Util.IsRoot(@"C:\") && !Util.IsRoot(@"C:\Users"), "radice");
                T.True(Util.IsUnder(@"C:\a\b", @"C:\A"), "sotto");
                T.True(!Util.IsUnder(@"C:\ab", @"C:\a"), "prefisso non e' sotto");
                T.True(Util.FormatDuration(30).Contains("meno di 1"), "durata breve");
                T.True(Util.FormatDuration(3 * 3600 + 600).Contains("3 h"), "durata lunga");
            });
        }

        private static void Check(FolderKind k, Environment.SpecialFolder sf)
        {
            string a = KnownFolders.GetCurrentUserPath(k), b = Environment.GetFolderPath(sf);
            if (string.IsNullOrEmpty(b)) return;
            T.True(string.Equals(Util.TrimSlash(a ?? ""), Util.TrimSlash(b), StringComparison.OrdinalIgnoreCase), k + ": " + a + " <> " + b);
        }

        private static Manifest SampleManifest()
        {
            Manifest m = new Manifest();
            m.AppVersion = "1.0.0"; m.Created = new DateTime(2026, 12, 10, 8, 30, 5); m.PcName = "PC-VECCHIO"; m.UserName = "citta";
            m.ProfilePath = @"C:\Users\citta"; m.WindowsVersion = "10.0"; m.DestFormat = "NTFS"; m.Status = BackupStatus.WithErrors;
            ManifestEntry a = new ManifestEntry();
            a.Key = "Desktop"; a.Label = "Desktop"; a.Kind = EntryKind.Folder; a.SourcePath = @"C:\Users\città\Desktop"; a.SubDir = @"dati\Desktop";
            a.Files = 10; a.Bytes = 1234567890123L; a.Copied = 10; a.Status = "ok";
            ManifestEntry b = new ManifestEntry();
            b.Key = "Documents"; b.Label = "Documenti"; b.Kind = EntryKind.Folder; b.SourcePath = @"C:\Users\citta\Documents"; b.SubDir = @"dati\Documents";
            b.Files = 20; b.Bytes = 100; b.Failed = 5; b.Status = "errori"; b.ExitCode = 9;
            m.Entries.Add(a); m.Entries.Add(b);
            m.Warnings.Add("a \"virgolette\" e \\ barra"); m.Errors.Add("errore uno");
            m.VerifyMode = "campione"; m.VerifyChecked = 3; m.VerifyDifferent = 0;
            return m;
        }

        // ------------------------------------------------------------------ file system reale (solo cartelle temporanee)
        private static void FsTests(string tmp)
        {
            T.Run("Profili: elenco utenti ignora Public/Default", delegate
            {
                string users = Path.Combine(tmp, "UsersProva");
                Directory.CreateDirectory(Path.Combine(users, "Public"));
                Directory.CreateDirectory(Path.Combine(users, "Default"));
                Fs.W(Path.Combine(users, "mario", "NTUSER.DAT"), "x");
                Fs.W(Path.Combine(users, "anna", "NTUSER.DAT"), "x");
                Directory.CreateDirectory(Path.Combine(users, "cartellaqualsiasi"));
                List<ProfileInfo> l = Profiles.List(users, Path.Combine(users, "anna"));
                T.Eq(2, l.Count, "solo due profili");
                T.Eq("anna", l[0].Name, "l'utente attuale e' primo"); T.True(l[0].IsCurrent, "attuale");
            });

            T.Run("Cartelle di un altro profilo: locale, OneDrive e nomi italiani", delegate
            {
                string p = Path.Combine(tmp, "profiloOD");
                Directory.CreateDirectory(Path.Combine(p, "Desktop"));
                Fs.W(Path.Combine(p, "OneDrive", "Desktop", "a.txt"), "x");
                string note;
                string d = FolderResolver.ResolveByLayout(p, FolderKind.Desktop, out note);
                T.Eq(Path.Combine(p, "OneDrive", "Desktop"), d, "Desktop su OneDrive");
                Fs.W(Path.Combine(p, "Desktop", "b.txt"), "x");
                d = FolderResolver.ResolveByLayout(p, FolderKind.Desktop, out note);
                T.Eq(Path.Combine(p, "Desktop"), d, "Desktop locale"); T.True(note != null, "avviso sul doppione OneDrive");
                Directory.CreateDirectory(Path.Combine(p, "Documenti"));
                T.Eq(Path.Combine(p, "Documenti"), FolderResolver.ResolveByLayout(p, FolderKind.Documents, out note), "Documenti italiano");
                T.Eq(Path.Combine(p, "Pictures"), FolderResolver.ResolveByLayout(p, FolderKind.Pictures, out note), "predefinita se manca");
            });

            T.Run("Scanner: conta come robocopy (esclusioni, collegamenti saltati)", delegate
            {
                string r = Path.Combine(tmp, "scan");
                Fs.W(Path.Combine(r, "a.txt"), "12345");
                Fs.W(Path.Combine(r, "Thumbs.db"), "x"); Fs.W(Path.Combine(r, "~$lock.docx"), "x"); Fs.W(Path.Combine(r, "x.tmp"), "x");
                Fs.W(Path.Combine(r, "sub", "b.txt"), "1234567890");
                Fs.W(Path.Combine(r, "$RECYCLE.BIN", "c.txt"), "zzz");
                Fs.W(Path.Combine(tmp, "scan-target", "t.txt"), "contenuto del bersaglio");
                string link = Path.Combine(r, "collegamento");
                bool junction = MakeJunction(link, Path.Combine(tmp, "scan-target"));
                ScanResult s = FolderScanner.Scan(r, new Settings().ToExclusions(), true, 0, null);
                T.Eq(2L, s.Files, "file contati"); T.Eq(15L, s.Bytes, "byte"); T.Eq(3L, s.ExcludedFiles, "file esclusi");
                if (junction)
                {
                    T.Eq(1, s.SkippedLinks.Count, "collegamento saltato");
                    Directory.Delete(link);   // toglie solo il collegamento
                }
                else Console.WriteLine("      (junction non creabile qui: parte del test saltata)");
            });

            T.Run("Verifica: una copia corrotta viene scoperta", delegate
            {
                string a = Path.Combine(tmp, "v-src"), b = Path.Combine(tmp, "v-dst");
                Directory.CreateDirectory(b);
                for (int i = 0; i < 5; i++)
                {
                    Fs.WB(Path.Combine(a, "f" + i + ".bin"), 5000, i);
                    File.Copy(Path.Combine(a, "f" + i + ".bin"), Path.Combine(b, "f" + i + ".bin"));
                }
                VerifyResult ok = new VerifyResult();
                Verifier.VerifyTree(a, b, true, VerifyMode.Full, 5, ok, null, null);
                T.Eq(5L, ok.Checked, "controllati"); T.Eq(0L, ok.Different, "nessuna differenza");
                byte[] x = File.ReadAllBytes(Path.Combine(b, "f3.bin")); x[100] ^= 0xFF; File.WriteAllBytes(Path.Combine(b, "f3.bin"), x);
                VerifyResult bad = new VerifyResult();
                Verifier.VerifyTree(a, b, true, VerifyMode.Full, 5, bad, null, null);
                T.Eq(1L, bad.Different, "una differenza"); T.True(bad.Problems[0].Contains("f3.bin"), "indica il file");
            });

            T.Run("Cartella di backup: mai riusata, nome unico", delegate
            {
                string b = Path.Combine(tmp, "uniq");
                string d1 = BackupEngine.UniqueDir(b, "PC_utente_2026-12-10");
                Fs.W(Path.Combine(d1, "gia.txt"), "dati");
                string d2 = BackupEngine.UniqueDir(b, "PC_utente_2026-12-10");
                T.True(d1 != d2 && d2.EndsWith("_2"), "secondo nome: " + d2);
                T.True(File.Exists(Path.Combine(d1, "gia.txt")), "il primo non e' toccato");
            });
        }

        private static bool MakeJunction(string link, string target)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                    "/c mklink /J \"" + link + "\" \"" + target + "\"");
                psi.CreateNoWindow = true; psi.UseShellExecute = false; psi.RedirectStandardOutput = true;
                using (Process p = Process.Start(psi)) { p.StandardOutput.ReadToEnd(); p.WaitForExit(); return p.ExitCode == 0; }
            }
            catch (Exception) { return false; }
        }

        // ------------------------------------------------------------------ copia reale salva -> ripristina
        private static void CopyTests(string tmp)
        {
            string users = Path.Combine(tmp, "Users");
            string old = Path.Combine(users, "vecchio");
            string nuovo = Path.Combine(users, "nuovo");
            string disco = Path.Combine(tmp, "disco esterno");
            Directory.CreateDirectory(disco);
            string other = Path.Combine(tmp, "nessuno");   // "utente attuale" fittizio: si usa la struttura delle cartelle

            DateTime oldDate = DateTime.Now.AddDays(-3);
            Fs.W(Path.Combine(old, "NTUSER.DAT"), "x");
            Fs.W(Path.Combine(old, "Desktop", "nota.txt"), "nota dal vecchio PC");
            Fs.W(Path.Combine(old, "Desktop", "Thumbs.db"), "da escludere");
            Fs.W(Path.Combine(old, "Documents", "Contratto è già firmato.docx"), "contratto");
            Fs.W(Path.Combine(old, "Documents", "sub dir", "deep.txt"), "profondo");
            Directory.CreateDirectory(Path.Combine(old, "Documents", "cartella vuota"));
            Fs.WB(Path.Combine(old, "Documents", "grande.bin"), 3 * 1024 * 1024 + 17, 42);
            Fs.WB(Path.Combine(old, "Pictures", "foto.jpg"), 20000, 7);
            Fs.W(Path.Combine(old, "Downloads", "scarto.tmp"), "da escludere");
            Fs.W(Path.Combine(old, "Downloads", "setup.txt"), "scaricato");
            string chrome = Path.Combine(old, @"AppData\Local\Google\Chrome\User Data\Default");
            Fs.W(Path.Combine(chrome, "Bookmarks"),
                "{\"roots\":{\"bookmark_bar\":{\"name\":\"B\",\"type\":\"folder\",\"children\":[{\"type\":\"url\",\"name\":\"Uno\",\"url\":\"https://uno.it\"}]}}}");
            foreach (string f in Directory.GetFiles(old, "*", SearchOption.AllDirectories)) File.SetLastWriteTime(f, oldDate);

            SortedDictionary<string, string> before = Fs.Snapshot(old);
            Settings st = new Settings(); st.Threads = 4; st.Verify = VerifyMode.Full;
            ProfileInfo pOld = new ProfileInfo(); pOld.Name = "vecchio"; pOld.Path = old;

            SavePlan plan = null;
            SaveOutcome o1 = null;
            T.Run("Salva: anteprima del profilo con cartelle, esclusioni e preferiti", delegate
            {
                plan = SavePlanBuilder.Build(pOld, other, st, null, null);
                Dictionary<string, SaveItem> by = new Dictionary<string, SaveItem>();
                foreach (SaveItem i in plan.Items) by[i.Key] = i;
                T.Eq(1L, by["Desktop"].Files, "Desktop: Thumbs.db escluso");
                T.Eq(3L, by["Documents"].Files, "Documenti: 3 file");
                T.Eq(3L * 1024 * 1024 + 17 + 9 + 8, by["Documents"].Bytes, "byte Documenti");
                T.True(!by["Music"].Selected && !by["Videos"].Selected, "cartelle vuote non selezionate");
                T.Eq(1L, by["Downloads"].Files, "Download: .tmp escluso");
                T.True(by.ContainsKey("Segnalibri") && by["Segnalibri"].Files == 1, "preferiti Chrome trovati");
                T.True(plan.TotalBytes() > 3L * 1024 * 1024, "totale");
                T.True(plan.EstimateSeconds() > 0, "tempo stimato");
                plan.DestBase = disco;
            });
            if (plan == null) return;

            T.Run("Salva: copia reale su disco temporaneo", delegate
            {
                int progress = 0;
                o1 = BackupEngine.Save(plan, delegate { progress++; }, null, new CancelFlag());
                Manifest m = o1.Manifest;
                T.Eq(BackupStatus.Done, m.Status, "stato: " + string.Join(" | ", m.Errors.ToArray()));
                T.Eq(0, m.Errors.Count, "nessun errore");
                string dati = Path.Combine(o1.BackupDir, "dati");
                T.True(File.Exists(Path.Combine(dati, "Desktop", "nota.txt")), "nota.txt copiata");
                T.True(!File.Exists(Path.Combine(dati, "Desktop", "Thumbs.db")), "Thumbs.db non copiato");
                T.True(!File.Exists(Path.Combine(dati, "Downloads", "scarto.tmp")), ".tmp non copiato");
                T.True(File.Exists(Path.Combine(dati, "Documents", "Contratto è già firmato.docx")), "nome con accenti e spazi");
                T.True(Directory.Exists(Path.Combine(dati, "Documents", "cartella vuota")), "cartella vuota copiata");
                T.Eq(Fs.Hash(Path.Combine(old, "Documents", "grande.bin")), Fs.Hash(Path.Combine(dati, "Documents", "grande.bin")), "file grande identico");
                T.True(File.Exists(Path.Combine(dati, "Segnalibri", "Chrome_Default", "Bookmarks")), "Bookmarks copiato");
                T.True(File.Exists(Path.Combine(dati, "Segnalibri", "Chrome_Default.html")), "HTML dei preferiti");
                T.True(File.Exists(Path.Combine(o1.BackupDir, "manifest.json")) && File.Exists(Path.Combine(o1.BackupDir, "rapporto.txt")) &&
                       File.Exists(Path.Combine(o1.BackupDir, "rapporto.html")), "manifest e rapporti");
                T.True(Directory.GetFiles(Path.Combine(o1.BackupDir, "log"), "robocopy-*.log").Length >= 4, "log di robocopy");
                T.True(progress > 0, "avanzamento segnalato");
                T.True(m.VerifyChecked == 6 && m.VerifyDifferent == 0, "verifica completa: " + m.VerifyChecked + " controllati");
                Manifest back = Manifest.Load(o1.BackupDir);
                T.Eq(m.Entries.Count, back.Entries.Count, "manifest riletto");
                foreach (ManifestEntry e in back.Entries) T.True(e.Status == "ok", e.Key + " stato " + e.Status);
                T.True(o1.BackupDir.Contains("vecchio") && o1.BackupDir.Contains(Environment.MachineName), "nome cartella PC_utente_data");
                Fs.SameSnapshot(before, Fs.Snapshot(old), "origine dopo il salvataggio");
            });
            if (o1 == null) return;

            T.Run("Salva due volte: seconda cartella separata, la prima resta intatta", delegate
            {
                SortedDictionary<string, string> snap1 = Fs.Snapshot(o1.BackupDir);
                SavePlan p2 = SavePlanBuilder.Build(pOld, other, st, null, null);
                p2.DestBase = disco; p2.Verify = VerifyMode.None;
                SaveOutcome o2 = BackupEngine.Save(p2, null, null, new CancelFlag());
                T.True(o2.BackupDir != o1.BackupDir, "cartelle diverse");
                T.Eq(BackupStatus.Done, o2.Manifest.Status, "seconda copia");
                Fs.SameSnapshot(snap1, Fs.Snapshot(o1.BackupDir), "prima copia");
            });

            T.Run("Salva annullato: stato 'annullato', nulla copiato, manifest presente", delegate
            {
                SavePlan p3 = SavePlanBuilder.Build(pOld, other, st, null, null);
                p3.DestBase = disco;
                CancelFlag c = new CancelFlag(); c.Cancel();
                SaveOutcome o3 = BackupEngine.Save(p3, null, null, c);
                T.True(o3.Cancelled, "annullato"); T.Eq(BackupStatus.Cancelled, Manifest.Load(o3.BackupDir).Status, "stato nel manifest");
                T.Eq(0, Directory.GetFiles(Path.Combine(o3.BackupDir, "dati"), "*", SearchOption.AllDirectories).Length, "nessun dato copiato");
            });

            T.Run("Salva: destinazione dentro la cartella da copiare e piano vuoto vengono bloccati", delegate
            {
                SavePlan p = SavePlanBuilder.Build(pOld, other, st, null, null);
                p.DestBase = Path.Combine(old, "Desktop");
                T.Throws<BackupException>(delegate { BackupEngine.Save(p, null, null, null); }, "destinazione dentro Desktop");
                SavePlan e = new SavePlan(); e.Profile = pOld; e.DestBase = disco;
                T.Throws<BackupException>(delegate { BackupEngine.Save(e, null, null, null); }, "niente selezionato");
            });

            // ---- ripristino con file in conflitto gia' presenti sul PC nuovo
            Fs.W(Path.Combine(nuovo, "NTUSER.DAT"), "x");
            Fs.W(Path.Combine(nuovo, "Desktop", "nota.txt"), "LOCALE: non sovrascrivere");                          // piu' recente dell'origine
            string contratto = Path.Combine(nuovo, "Documents", "Contratto è già firmato.docx");
            Fs.W(contratto, "versione piu' vecchia locale");
            File.SetLastWriteTime(contratto, new DateTime(2000, 1, 1));                                              // piu' vecchia dell'origine
            string deep = Path.Combine(nuovo, "Documents", "sub dir", "deep.txt");
            Fs.W(deep, "stessa data, dimensione diversa!!");
            File.SetLastWriteTime(deep, oldDate);                                                                    // "cambiato": stessa data, altra dimensione
            Fs.W(Path.Combine(nuovo, "Documents", "solo-qui.txt"), "file che esiste solo sul PC nuovo");
            SortedDictionary<string, string> preExisting = Fs.Snapshot(nuovo);
            ProfileInfo pNew = new ProfileInfo(); pNew.Name = "nuovo"; pNew.Path = nuovo;
            RestorePlan rp = null;

            T.Run("Ripristina: anteprima esatta (robocopy /L) senza toccare nulla", delegate
            {
                rp = RestoreEngine.BuildPlan(o1.BackupDir, pNew, other);
                T.True(rp.Items.Count >= 5, "voci nel piano");
                RestoreEngine.DryRun(rp, st, null, null);
                RestoreItem docs = rp.Items.Find(delegate (RestoreItem i) { return i.Entry.Key == "Documents"; });
                RestoreItem desk = rp.Items.Find(delegate (RestoreItem i) { return i.Entry.Key == "Desktop"; });
                T.Eq(Path.Combine(nuovo, "Documents"), docs.Target, "mappatura Documenti");
                T.Eq(1L, docs.DryCopy, "Documenti: solo grande.bin da copiare"); T.Eq(2L, docs.DrySkip, "Documenti: 2 gia' presenti");
                T.Eq(0L, desk.DryCopy, "Desktop: niente da copiare"); T.Eq(1L, desk.DrySkip, "Desktop: nota.txt gia' presente");
                Fs.SameSnapshot(preExisting, Fs.Snapshot(nuovo), "PC nuovo dopo l'anteprima");
            });
            if (rp == null) return;

            T.Run("Ripristina: copia reale, nulla sovrascritto e nulla cancellato", delegate
            {
                ReportData rep = RestoreEngine.Run(rp, st, other, null, null, new CancelFlag());
                T.Eq(BackupStatus.Done, rep.Status, "stato: " + string.Join(" | ", rep.Errors.ToArray()));
                T.Eq("LOCALE: non sovrascrivere", File.ReadAllText(Path.Combine(nuovo, "Desktop", "nota.txt")), "nota.txt locale intatta");
                T.Eq("versione piu' vecchia locale", File.ReadAllText(contratto), "file piu' vecchio intatto");
                T.Eq("stessa data, dimensione diversa!!", File.ReadAllText(deep), "file 'cambiato' intatto");
                T.Eq("file che esiste solo sul PC nuovo", File.ReadAllText(Path.Combine(nuovo, "Documents", "solo-qui.txt")), "file in piu' ancora li'");
                foreach (KeyValuePair<string, string> kv in preExisting)
                    if (kv.Value != "DIR")
                        T.Eq(kv.Value, Fs.Hash(nuovo + kv.Key), "contenuto preesistente invariato: " + kv.Key);
                T.Eq(Fs.Hash(Path.Combine(old, "Documents", "grande.bin")), Fs.Hash(Path.Combine(nuovo, "Documents", "grande.bin")), "file nuovo copiato identico");
                T.Eq(Fs.Hash(Path.Combine(old, "Pictures", "foto.jpg")), Fs.Hash(Path.Combine(nuovo, "Pictures", "foto.jpg")), "cartella Immagini creata e copiata");
                T.True(Directory.Exists(Path.Combine(nuovo, "Documents", "cartella vuota")), "cartella vuota ricreata");
                T.True(File.Exists(Path.Combine(nuovo, "Downloads", "setup.txt")), "Download ripristinati");
                T.True(File.Exists(Path.Combine(nuovo, "Desktop", "Segnalibri importati", "Chrome_Default.html")), "preferiti HTML sul Desktop");
                T.True(File.Exists(Path.Combine(nuovo, "Desktop", "Segnalibri importati", "ISTRUZIONI.txt")), "istruzioni preferiti");
                T.Eq(1, Directory.GetFiles(o1.BackupDir, "ripristino_*.txt").Length, "rapporto di ripristino nella cartella di backup");
                Fs.SameSnapshot(before, Fs.Snapshot(old), "origine intatta");
                T.True(File.Exists(Path.Combine(o1.BackupDir, "dati", "Documents", "grande.bin")), "backup ancora intero");
            });

            T.Run("Ripristina di nuovo: non copia niente (nessun doppione, nessuna sovrascrittura)", delegate
            {
                SortedDictionary<string, string> afterFirst = Fs.Snapshot(nuovo);
                RestorePlan rp2 = RestoreEngine.BuildPlan(o1.BackupDir, pNew, other);
                ReportData r2 = RestoreEngine.Run(rp2, st, other, null, null, new CancelFlag());
                long copied = 0;
                foreach (ReportRow r in r2.Rows) if (r.Label.IndexOf("Preferiti", StringComparison.OrdinalIgnoreCase) < 0) copied += r.Copied;
                T.Eq(0L, copied, "file copiati alla seconda esecuzione");
                Fs.SameSnapshot(afterFirst, Fs.Snapshot(nuovo), "PC nuovo dopo il secondo ripristino");
            });

            T.Run("Ripristina: manifest con percorso malevolo rifiutato", delegate
            {
                string evil = Path.Combine(tmp, "backup-evil");
                Directory.CreateDirectory(evil);
                Manifest m = new Manifest(); m.Status = BackupStatus.Done;
                ManifestEntry e = new ManifestEntry(); e.Key = "Desktop"; e.Label = "Desktop"; e.Kind = EntryKind.Folder; e.SubDir = @"..\..\Windows"; e.Status = "ok";
                m.Entries.Add(e);
                File.WriteAllText(Path.Combine(evil, "manifest.json"), m.ToJson());
                T.Throws<InvalidDataException>(delegate { RestoreEngine.BuildPlan(evil, pNew, other); }, "percorso fuori dal backup");
                Directory.CreateDirectory(Path.Combine(tmp, "backup-vuoto"));
                T.Throws<FileNotFoundException>(delegate { RestoreEngine.BuildPlan(Path.Combine(tmp, "backup-vuoto"), pNew, other); }, "cartella senza manifest");
            });

            T.Run("Ripristina: destinazione dentro il backup bloccata", delegate
            {
                RestorePlan p = RestoreEngine.BuildPlan(o1.BackupDir, pNew, other);
                RestoreItem first = p.Items.Find(delegate (RestoreItem i) { return i.UsesRobocopy; });
                first.Target = Path.Combine(o1.BackupDir, "dati");
                first.Selected = true; first.Available = true;
                List<string> blocks = RestoreEngine.Precheck(p, new List<string>());
                T.True(blocks.Count > 0, "deve bloccare");
            });
        }
    }
}
