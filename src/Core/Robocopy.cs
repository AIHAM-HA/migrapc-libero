using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace MigraPC.Core
{
    public sealed class RobocopyOptions
    {
        public string Source;
        public string Dest;
        /// <summary>Se non nullo, si copiano solo questi file (nome esatto o filtro) senza scendere nelle sottocartelle.</summary>
        public string[] Files;
        /// <summary>Con Files nullo: vero = intero albero (/E); falso = solo i file della cartella.</summary>
        public bool Recursive = true;
        /// <summary>Ripristino: i file che esistono gia' non vengono toccati (/XC /XN /XO).</summary>
        public bool Restore;
        /// <summary>Disco FAT/exFAT: tolleranza di 2 secondi sulle date (/FFT).</summary>
        public bool Fft;
        public int Threads = 8;
        public bool ListOnly;
        public bool SkipOffline = true;
        public string LogFile;
        public List<string> ExcludeDirs = new List<string>();
        public List<string> ExcludeFiles = new List<string>();
    }

    public static class RobocopyArgs
    {
        // Opzioni che possono cancellare o spostare file: non devono mai comparire.
        private static readonly string[] Forbidden = { "/MIR", "/PURGE", "/MOV", "/MOVE", "/MOVE+", "/CREATE" };

        public static List<string> Build(RobocopyOptions o)
        {
            if (o == null) throw new ArgumentNullException("o");
            if (string.IsNullOrEmpty(o.Source) || string.IsNullOrEmpty(o.Dest))
                throw new ArgumentException("Origine e destinazione sono obbligatorie.");
            if (Util.IsRoot(o.Source) || Util.IsRoot(o.Dest))
                throw new ArgumentException("Non si copia da o verso la radice di un disco: scegli una cartella.");

            List<string> a = new List<string>();
            a.Add(Util.TrimSlash(o.Source));
            a.Add(Util.TrimSlash(o.Dest));
            if (o.Files != null) foreach (string f in o.Files) a.Add(f);

            if (o.Files == null && o.Recursive) a.Add("/E");
            a.Add("/COPY:DAT");
            a.Add("/DCOPY:T");
            a.Add("/R:2");
            a.Add("/W:2");
            a.Add("/MT:" + Math.Max(1, Math.Min(32, o.Threads)));
            a.Add("/XJ");
            a.Add("/NP");
            a.Add("/BYTES");
            a.Add("/FP");
            a.Add("/NDL");
            if (o.Restore) { a.Add("/XC"); a.Add("/XN"); a.Add("/XO"); }
            if (o.Fft) a.Add("/FFT");
            if (o.SkipOffline) a.Add("/XA:O");
            if (o.ListOnly) a.Add("/L");
            if (o.ExcludeDirs != null && o.ExcludeDirs.Count > 0) { a.Add("/XD"); a.AddRange(o.ExcludeDirs); }
            if (o.ExcludeFiles != null && o.ExcludeFiles.Count > 0) { a.Add("/XF"); a.AddRange(o.ExcludeFiles); }
            if (!string.IsNullOrEmpty(o.LogFile)) a.Add("/UNILOG+:" + o.LogFile);

            AssertSafe(a);
            return a;
        }

        /// <summary>Lancia un'eccezione se nella riga di comando c'e' un'opzione distruttiva.</summary>
        public static void AssertSafe(IList<string> args)
        {
            for (int i = 2; i < args.Count; i++)
            {
                string t = args[i];
                foreach (string f in Forbidden)
                {
                    if (t.Equals(f, StringComparison.OrdinalIgnoreCase) ||
                        t.StartsWith(f + ":", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Opzione robocopy vietata: " + t);
                }
            }
        }

        public static string ToCommandLine(IList<string> args)
        {
            StringBuilder sb = new StringBuilder();
            foreach (string a in args)
            {
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(Quote(a));
            }
            return sb.ToString();
        }

        private static string Quote(string a)
        {
            if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '&', '(', ')', '^', ',', ';', '=' }) < 0) return a;
            // Un argomento che termina con backslash non puo' stare tra virgolette: i percorsi sono gia' stati ripuliti.
            return "\"" + a + "\"";
        }
    }

    public static class RobocopyExit
    {
        // Il codice di uscita e' una maschera di bit: 1 copiati, 2 extra, 4 non corrispondenti, 8 errori di copia, 16 errore grave.
        public static bool IsSuccess(int code) { return code >= 0 && code < 8; }

        public static string Describe(int code)
        {
            if (code < 0 || code > 31) return "Robocopy e' stato interrotto o ha dato un codice non previsto (" + code + ").";
            if (code == 0) return "Nessun file da copiare: era tutto gia' a posto.";
            List<string> p = new List<string>();
            if ((code & 1) != 0) p.Add("file copiati");
            if ((code & 2) != 0) p.Add("file in piu' nella destinazione (lasciati dove sono)");
            if ((code & 4) != 0) p.Add("alcuni elementi non corrispondono (file al posto di cartella o viceversa)");
            if ((code & 8) != 0) p.Add("ERRORE: alcuni file non sono stati copiati");
            if ((code & 16) != 0) p.Add("ERRORE GRAVE: robocopy non e' riuscito a lavorare (percorso, permessi o argomenti)");
            return string.Join("; ", p.ToArray()) + ".";
        }
    }

    public sealed class RobocopyResult
    {
        public int ExitCode = -1;
        public bool Cancelled;
        public string LaunchError;
        public bool SummaryFound;
        public long FilesTotal, FilesCopied, FilesSkipped, FilesMismatch, FilesFailed, FilesExtras;
        public long BytesTotal, BytesCopied, BytesSkipped;
        public long DirsCopied;
        public long ProcessedBytes;
        public int ErrorCount;
        public readonly List<string> Errors = new List<string>();
        public readonly List<string> LastFiles = new List<string>();

        public bool Ok { get { return LaunchError == null && !Cancelled && RobocopyExit.IsSuccess(ExitCode); } }
    }

    /// <summary>Legge man mano il log UTF-16 che robocopy sta scrivendo.</summary>
    public sealed class LogTailer : IDisposable
    {
        private readonly FileStream _fs;
        private bool _bomChecked;
        private int _carry = -1;
        private string _partial = "";

        public LogTailer(string path)
        {
            _fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }

        public List<string> ReadNewLines()
        {
            List<string> lines = new List<string>();
            byte[] buf = new byte[64 * 1024];
            while (true)
            {
                int n = _fs.Read(buf, 0, buf.Length);
                if (n <= 0) break;
                byte[] data;
                if (_carry >= 0)
                {
                    data = new byte[n + 1];
                    data[0] = (byte)_carry;
                    Buffer.BlockCopy(buf, 0, data, 1, n);
                    _carry = -1;
                }
                else
                {
                    data = new byte[n];
                    Buffer.BlockCopy(buf, 0, data, 0, n);
                }
                int start = 0;
                if (!_bomChecked && data.Length >= 2)
                {
                    _bomChecked = true;
                    if (data[0] == 0xFF && data[1] == 0xFE) start = 2;
                }
                int len = data.Length - start;
                if ((len & 1) == 1) { _carry = data[data.Length - 1]; len--; }
                if (len > 0)
                {
                    string text = _partial + Encoding.Unicode.GetString(data, start, len);
                    int idx;
                    int from = 0;
                    while ((idx = text.IndexOf('\n', from)) >= 0)
                    {
                        lines.Add(text.Substring(from, idx - from).TrimEnd('\r'));
                        from = idx + 1;
                    }
                    _partial = text.Substring(from);
                }
            }
            return lines;
        }

        public string FlushPartial()
        {
            string p = _partial;
            _partial = "";
            return p;
        }

        public void Dispose() { _fs.Dispose(); }
    }

    public static class RobocopyLog
    {
        // "<TAB>   Nuovo file<TAB><TAB>   6<TAB>C:\percorso\file" (con /BYTES /FP). L'etichetta cambia con la lingua, la struttura no.
        private static readonly Regex FileLine = new Regex(@"^\t[^\t]+\t+\s*(\d+)\t(.+)$", RegexOptions.Compiled);
        private static readonly Regex ErrorLine = new Regex(@"\b\d+ \(0x[0-9A-Fa-f]{8}\)", RegexOptions.Compiled);
        private static readonly Regex SummaryRow = new Regex(@"^\s*\S[^\r\n:]*:\s+(\d+)\s+(\d+)\s+(\d+)\s+(\d+)\s+(\d+)\s+(\d+)\s*$", RegexOptions.Compiled | RegexOptions.Multiline);

        public static bool TryParseFileLine(string line, out long size, out string path)
        {
            size = 0; path = null;
            Match m = FileLine.Match(line);
            if (!m.Success) return false;
            if (!long.TryParse(m.Groups[1].Value, out size)) return false;
            path = m.Groups[2].Value;
            return true;
        }

        public static bool IsErrorLine(string line) { return ErrorLine.IsMatch(line); }

        /// <summary>Legge le tre righe finali Directory/File/Byte del riepilogo (indipendente dalla lingua).</summary>
        public static bool TryParseSummary(string tailText, RobocopyResult r)
        {
            MatchCollection mc = SummaryRow.Matches(tailText);
            if (mc.Count < 3) return false;
            Match dirs = mc[mc.Count - 3];
            Match files = mc[mc.Count - 2];
            Match bytes = mc[mc.Count - 1];
            r.DirsCopied = long.Parse(dirs.Groups[2].Value);
            r.FilesTotal = long.Parse(files.Groups[1].Value);
            r.FilesCopied = long.Parse(files.Groups[2].Value);
            r.FilesSkipped = long.Parse(files.Groups[3].Value);
            r.FilesMismatch = long.Parse(files.Groups[4].Value);
            r.FilesFailed = long.Parse(files.Groups[5].Value);
            r.FilesExtras = long.Parse(files.Groups[6].Value);
            r.BytesTotal = long.Parse(bytes.Groups[1].Value);
            r.BytesCopied = long.Parse(bytes.Groups[2].Value);
            r.BytesSkipped = long.Parse(bytes.Groups[3].Value);
            return true;
        }
    }

    public static class RobocopyRunner
    {
        public static string ExePath { get { return Util.SystemExe("robocopy.exe"); } }

        public static RobocopyResult Run(RobocopyOptions o, Action<long> onBytes, CancelFlag cancel)
        {
            RobocopyResult res = new RobocopyResult();
            List<string> args;
            try { args = RobocopyArgs.Build(o); }
            catch (Exception ex) { res.LaunchError = ex.Message; return res; }

            if (!Directory.Exists(o.Source)) { res.LaunchError = "Cartella di origine non trovata: " + o.Source; return res; }

            // /UNILOG+ su un file nuovo scrive in ANSI: creiamo noi il file con la BOM UTF-16 cosi' robocopy accoda in Unicode.
            if (!string.IsNullOrEmpty(o.LogFile))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(o.LogFile)));
                if (!File.Exists(o.LogFile)) File.WriteAllBytes(o.LogFile, new byte[] { 0xFF, 0xFE });
            }

            ProcessStartInfo psi = new ProcessStartInfo(ExePath, RobocopyArgs.ToCommandLine(args));
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.WorkingDirectory = Environment.SystemDirectory;

            Process p = new Process();
            p.StartInfo = psi;
            p.OutputDataReceived += delegate { };
            p.ErrorDataReceived += delegate { };
            try { p.Start(); }
            catch (Win32Exception ex) { res.LaunchError = "Impossibile avviare robocopy: " + ex.Message; return res; }
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();

            LogTailer tail = null;
            Queue<string> lastLines = new Queue<string>();
            long processed = 0;
            try
            {
                if (!string.IsNullOrEmpty(o.LogFile)) tail = new LogTailer(o.LogFile);
                while (true)
                {
                    bool exited = p.WaitForExit(200);
                    if (tail != null) processed += Consume(tail.ReadNewLines(), res, lastLines);
                    if (onBytes != null) onBytes(processed);
                    if (exited) break;
                    if (cancel != null && cancel.IsCancelled)
                    {
                        res.Cancelled = true;
                        try { p.Kill(); } catch (InvalidOperationException) { }
                        p.WaitForExit(5000);
                        break;
                    }
                }
                p.WaitForExit();
                if (tail != null)
                {
                    List<string> rest = tail.ReadNewLines();
                    string part = tail.FlushPartial();
                    if (part.Length > 0) rest.Add(part);
                    processed += Consume(rest, res, lastLines);
                    if (onBytes != null) onBytes(processed);
                }
            }
            finally
            {
                if (tail != null) tail.Dispose();
            }
            res.ProcessedBytes = processed;
            res.ExitCode = p.ExitCode;
            p.Dispose();

            if (!res.Cancelled)
            {
                StringBuilder sb = new StringBuilder();
                foreach (string l in lastLines) sb.AppendLine(l);
                res.SummaryFound = RobocopyLog.TryParseSummary(sb.ToString(), res);
            }
            return res;
        }

        private static long Consume(List<string> lines, RobocopyResult res, Queue<string> lastLines)
        {
            long bytes = 0;
            foreach (string line in lines)
            {
                lastLines.Enqueue(line);
                if (lastLines.Count > 60) lastLines.Dequeue();
                long size; string path;
                if (RobocopyLog.TryParseFileLine(line, out size, out path))
                {
                    bytes += size;
                    res.LastFiles.Add(path);
                    if (res.LastFiles.Count > 10) res.LastFiles.RemoveAt(0);
                }
                else if (RobocopyLog.IsErrorLine(line))
                {
                    res.ErrorCount++;
                    Util.Add(res.Errors, line.Trim(), 200);
                }
            }
            return bytes;
        }
    }
}
