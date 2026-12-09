using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Xml;
using System.Xml.Linq;

namespace MigraPC.Core
{
    public static class Processes
    {
        public static bool IsRunning(params string[] names)
        {
            try
            {
                foreach (string n in names)
                {
                    Process[] ps = Process.GetProcessesByName(n);
                    bool any = ps.Length > 0;
                    foreach (Process p in ps) p.Dispose();
                    if (any) return true;
                }
            }
            catch (Exception) { }
            return false;
        }

        public static bool OutlookRunning() { return IsRunning("OUTLOOK"); }
    }

    public static class OutlookFinder
    {
        /// <summary>File PST in Documenti\File di Outlook (o Outlook Files) e in AppData\Local\Microsoft\Outlook.</summary>
        public static List<string> FindPst(string profilePath, string documentsPath)
        {
            List<string> r = new List<string>();
            List<string> dirs = new List<string>();
            if (!string.IsNullOrEmpty(documentsPath))
            {
                dirs.Add(Path.Combine(documentsPath, "File di Outlook"));
                dirs.Add(Path.Combine(documentsPath, "Outlook Files"));
            }
            dirs.Add(Path.Combine(profilePath, @"AppData\Local\Microsoft\Outlook"));
            foreach (string d in dirs)
            {
                try
                {
                    if (!Directory.Exists(d)) continue;
                    foreach (string f in Directory.GetFiles(d, "*.pst"))
                        if (f.EndsWith(".pst", StringComparison.OrdinalIgnoreCase) && !r.Contains(f)) r.Add(f);
                }
                catch (Exception) { }
            }
            return r;
        }

        public static string SignaturesDir(string profilePath)
        {
            return Path.Combine(profilePath, @"AppData\Roaming\Microsoft\Signatures");
        }
    }

    public sealed class BookmarkSource
    {
        public string Browser;      // Chrome, Edge, Firefox
        public string ProfileName;  // Default, Profile 1, nome profilo Firefox
        public string FilePath;
        public bool IsFirefox;
        public string DestName { get { return Util.SafeName(Browser + "_" + ProfileName); } }
    }

    public static class BrowserFinder
    {
        public static List<BookmarkSource> Find(string profilePath)
        {
            List<BookmarkSource> r = new List<BookmarkSource>();
            AddChromium(r, "Chrome", Path.Combine(profilePath, @"AppData\Local\Google\Chrome\User Data"));
            AddChromium(r, "Edge", Path.Combine(profilePath, @"AppData\Local\Microsoft\Edge\User Data"));
            string ff = Path.Combine(profilePath, @"AppData\Roaming\Mozilla\Firefox\Profiles");
            try
            {
                if (Directory.Exists(ff))
                    foreach (string d in Directory.GetDirectories(ff))
                    {
                        string db = Path.Combine(d, "places.sqlite");
                        if (File.Exists(db))
                        {
                            BookmarkSource s = new BookmarkSource();
                            s.Browser = "Firefox"; s.ProfileName = Path.GetFileName(d); s.FilePath = db; s.IsFirefox = true;
                            r.Add(s);
                        }
                    }
            }
            catch (Exception) { }
            return r;
        }

        private static void AddChromium(List<BookmarkSource> r, string browser, string userData)
        {
            try
            {
                if (!Directory.Exists(userData)) return;
                foreach (string d in Directory.GetDirectories(userData))
                {
                    string name = Path.GetFileName(d);
                    if (name != "Default" && !name.StartsWith("Profile ", StringComparison.Ordinal)) continue;
                    string bm = Path.Combine(d, "Bookmarks");
                    if (!File.Exists(bm)) continue;
                    BookmarkSource s = new BookmarkSource();
                    s.Browser = browser; s.ProfileName = name; s.FilePath = bm;
                    r.Add(s);
                }
            }
            catch (Exception) { }
        }

        public static bool BrowserRunning(BookmarkSource s)
        {
            if (s.Browser == "Firefox") return Processes.IsRunning("firefox");
            if (s.Browser == "Edge") return Processes.IsRunning("msedge");
            return Processes.IsRunning("chrome");
        }
    }

    /// <summary>Trasforma il file Bookmarks di Chrome/Edge in un HTML importabile da qualsiasi browser.</summary>
    public static class BookmarkHtml
    {
        public static string FromChromiumJson(string json)
        {
            JavaScriptSerializer js = new JavaScriptSerializer();
            js.MaxJsonLength = int.MaxValue;
            js.RecursionLimit = 200;
            Dictionary<string, object> root = js.Deserialize<Dictionary<string, object>>(json);
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("<!DOCTYPE NETSCAPE-Bookmark-file-1>");
            sb.AppendLine("<META HTTP-EQUIV=\"Content-Type\" CONTENT=\"text/html; charset=UTF-8\">");
            sb.AppendLine("<TITLE>Bookmarks</TITLE>");
            sb.AppendLine("<H1>Bookmarks</H1>");
            sb.AppendLine("<DL><p>");
            object ro;
            Dictionary<string, object> roots = null;
            if (root != null && root.TryGetValue("roots", out ro)) roots = ro as Dictionary<string, object>;
            if (roots != null)
            {
                foreach (string key in new[] { "bookmark_bar", "other", "synced" })
                {
                    object n;
                    if (roots.TryGetValue(key, out n))
                    {
                        Dictionary<string, object> node = n as Dictionary<string, object>;
                        if (node != null) WriteNode(sb, node, 1, true);
                    }
                }
            }
            sb.AppendLine("</DL><p>");
            return sb.ToString();
        }

        private static void WriteNode(StringBuilder sb, Dictionary<string, object> node, int depth, bool forceFolder)
        {
            string pad = new string(' ', depth * 4);
            string type = Get(node, "type");
            string name = WebUtility.HtmlEncode(Get(node, "name"));
            if (type == "url" && !forceFolder)
            {
                sb.AppendLine(pad + "<DT><A HREF=\"" + WebUtility.HtmlEncode(Get(node, "url")) + "\">" + name + "</A>");
                return;
            }
            object co;
            IEnumerable children = node.TryGetValue("children", out co) ? co as IEnumerable : null;
            sb.AppendLine(pad + "<DT><H3>" + name + "</H3>");
            sb.AppendLine(pad + "<DL><p>");
            if (children != null)
                foreach (object c in children)
                {
                    Dictionary<string, object> cn = c as Dictionary<string, object>;
                    if (cn != null) WriteNode(sb, cn, depth + 1, false);
                }
            sb.AppendLine(pad + "</DL><p>");
        }

        private static string Get(Dictionary<string, object> d, string k)
        {
            object o;
            return d.TryGetValue(k, out o) && o != null ? Convert.ToString(o) : "";
        }
    }

    public sealed class ToolResult
    {
        public int ExitCode = -1;
        public string Output = "";
        public string Error;
        public bool Ok { get { return Error == null && ExitCode == 0; } }
    }

    public static class Wifi
    {
        private static ToolResult RunNetsh(string args)
        {
            ToolResult r = new ToolResult();
            ProcessStartInfo psi = new ProcessStartInfo(Util.SystemExe("netsh.exe"), args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = false;
            psi.StandardOutputEncoding = Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
            try
            {
                using (Process p = Process.Start(psi))
                {
                    r.Output = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(60000)) { try { p.Kill(); } catch (Exception) { } r.Error = "netsh non risponde."; return r; }
                    r.ExitCode = p.ExitCode;
                }
            }
            catch (Exception e) { r.Error = e.Message; }
            return r;
        }

        /// <summary>Esporta i profili Wi-Fi SENZA password (niente key=clear).</summary>
        public static ToolResult Export(string folder)
        {
            Directory.CreateDirectory(folder);
            return RunNetsh("wlan export profile folder=\"" + Util.TrimSlash(folder) + "\"");
        }

        public static List<string> ListProfileNames()
        {
            List<string> names = new List<string>();
            ToolResult r = RunNetsh("wlan show profiles");
            if (r.Output == null) return names;
            foreach (string line in r.Output.Split('\n'))
            {
                int i = line.IndexOf(':');
                if (i > 0 && i + 1 < line.Length)
                {
                    string n = line.Substring(i + 1).Trim();
                    if (n.Length > 0) names.Add(n);
                }
            }
            return names;
        }

        public static string ProfileNameFromXml(string xmlPath)
        {
            XmlReaderSettings s = new XmlReaderSettings();
            s.DtdProcessing = DtdProcessing.Prohibit;
            s.XmlResolver = null;
            using (XmlReader xr = XmlReader.Create(xmlPath, s))
            {
                XDocument doc = XDocument.Load(xr);
                foreach (XElement e in doc.Descendants())
                    if (e.Name.LocalName == "name") return e.Value;
            }
            return null;
        }

        /// <summary>Aggiunge un profilo solo per l'utente corrente. Il chiamante evita i profili gia' presenti.</summary>
        public static ToolResult Add(string xmlPath)
        {
            return RunNetsh("wlan add profile filename=\"" + xmlPath + "\" user=current");
        }
    }
}
