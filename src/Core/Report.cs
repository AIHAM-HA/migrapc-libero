using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;

namespace MigraPC.Core
{
    public sealed class ReportRow
    {
        public string Label, Where, Status, Note;
        public long Files, Bytes, Copied, Skipped, Failed;
    }

    public sealed class ReportData
    {
        public string Title, Mode, Pc, User, Status, VerifyLine, BackupDir, HtmlPath;
        public DateTime Date;
        public readonly List<ReportRow> Rows = new List<ReportRow>();
        public readonly List<string> Warnings = new List<string>();
        public readonly List<string> Errors = new List<string>();

        public const string NotCopiedNote =
            "MigraPC copia solo i DATI. Non copia programmi, registro di Windows, servizi, password (browser, Wi-Fi, Outlook) ne' licenze.";

        public static ReportData FromManifest(Manifest m, string backupDir)
        {
            ReportData r = new ReportData();
            r.Title = "Rapporto di salvataggio";
            r.Mode = "Salvataggio";
            r.Pc = m.PcName; r.User = m.UserName; r.Status = m.Status; r.Date = m.Created; r.BackupDir = backupDir;
            foreach (ManifestEntry e in m.Entries)
            {
                ReportRow w = new ReportRow();
                w.Label = e.Label; w.Where = e.SourcePath; w.Status = e.Status; w.Note = e.Note;
                w.Files = e.Files; w.Bytes = e.Bytes; w.Copied = e.Copied; w.Skipped = e.Skipped; w.Failed = e.Failed;
                r.Rows.Add(w);
            }
            r.Warnings.AddRange(m.Warnings);
            r.Errors.AddRange(m.Errors);
            if (m.VerifyMode == "nessuna") r.VerifyLine = "Verifica SHA-256: non eseguita.";
            else
                r.VerifyLine = "Verifica SHA-256 (" + m.VerifyMode + "): " + m.VerifyChecked + " file controllati, " + m.VerifyDifferent + " diversi." +
                               (m.VerifyProblems.Count > 0 ? " Vedi i dettagli negli avvisi." : "");
            foreach (string p in m.VerifyProblems) r.Warnings.Add(p);
            return r;
        }
    }

    public static class ReportWriter
    {
        public static string Text(ReportData r)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(AppInfo.Name + " " + AppInfo.Version + " - " + r.Title);
            sb.AppendLine(new string('=', 60));
            sb.AppendLine("Data:      " + r.Date.ToString("dd/MM/yyyy HH:mm"));
            sb.AppendLine("PC:        " + r.Pc);
            sb.AppendLine("Utente:    " + r.User);
            sb.AppendLine("Esito:     " + r.Status);
            if (!string.IsNullOrEmpty(r.BackupDir)) sb.AppendLine("Backup:    " + r.BackupDir);
            sb.AppendLine();
            sb.AppendLine("Voci");
            sb.AppendLine(new string('-', 60));
            foreach (ReportRow w in r.Rows)
            {
                sb.AppendLine(w.Label + " [" + w.Status + "]");
                if (!string.IsNullOrEmpty(w.Where)) sb.AppendLine("   percorso: " + w.Where);
                sb.AppendLine("   previsti: " + w.Files + " file, " + Util.FormatBytes(w.Bytes) +
                              " | copiati: " + w.Copied + " | gia' presenti/saltati: " + w.Skipped + " | errori: " + w.Failed);
                if (!string.IsNullOrEmpty(w.Note)) sb.AppendLine("   nota: " + w.Note);
            }
            if (!string.IsNullOrEmpty(r.VerifyLine)) { sb.AppendLine(); sb.AppendLine(r.VerifyLine); }
            if (r.Warnings.Count > 0)
            {
                sb.AppendLine(); sb.AppendLine("Avvisi"); sb.AppendLine(new string('-', 60));
                foreach (string s in r.Warnings) sb.AppendLine("- " + s);
            }
            if (r.Errors.Count > 0)
            {
                sb.AppendLine(); sb.AppendLine("Errori"); sb.AppendLine(new string('-', 60));
                foreach (string s in r.Errors) sb.AppendLine("- " + s);
            }
            sb.AppendLine();
            sb.AppendLine(ReportData.NotCopiedNote);
            return sb.ToString();
        }

        public static string Html(ReportData r)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("<!DOCTYPE html><html lang=\"it\"><head><meta charset=\"utf-8\"><title>" + H(r.Title) + "</title>");
            sb.AppendLine("<style>body{font-family:Segoe UI,Arial,sans-serif;margin:2em;color:#222}table{border-collapse:collapse;width:100%}" +
                          "td,th{border:1px solid #ccc;padding:6px 8px;text-align:left}th{background:#eef}.err{color:#a00}.warn{color:#850}</style></head><body>");
            sb.AppendLine("<h1>" + H(AppInfo.Name) + " - " + H(r.Title) + "</h1>");
            sb.AppendLine("<p>Data: " + H(r.Date.ToString("dd/MM/yyyy HH:mm")) + "<br>PC: " + H(r.Pc) + "<br>Utente: " + H(r.User) +
                          "<br>Esito: <b>" + H(r.Status) + "</b>" +
                          (string.IsNullOrEmpty(r.BackupDir) ? "" : "<br>Backup: " + H(r.BackupDir)) + "</p>");
            sb.AppendLine("<table><tr><th>Voce</th><th>Esito</th><th>Previsti</th><th>Copiati</th><th>Gia' presenti</th><th>Errori</th><th>Note</th></tr>");
            foreach (ReportRow w in r.Rows)
                sb.AppendLine("<tr><td>" + H(w.Label) + "<br><small>" + H(w.Where) + "</small></td><td>" + H(w.Status) + "</td><td>" + w.Files + " file<br>" +
                              H(Util.FormatBytes(w.Bytes)) + "</td><td>" + w.Copied + "</td><td>" + w.Skipped + "</td><td>" + w.Failed + "</td><td>" + H(w.Note) + "</td></tr>");
            sb.AppendLine("</table>");
            if (!string.IsNullOrEmpty(r.VerifyLine)) sb.AppendLine("<p>" + H(r.VerifyLine) + "</p>");
            if (r.Warnings.Count > 0) { sb.AppendLine("<h2>Avvisi</h2><ul class=\"warn\">"); foreach (string s in r.Warnings) sb.AppendLine("<li>" + H(s) + "</li>"); sb.AppendLine("</ul>"); }
            if (r.Errors.Count > 0) { sb.AppendLine("<h2>Errori</h2><ul class=\"err\">"); foreach (string s in r.Errors) sb.AppendLine("<li>" + H(s) + "</li>"); sb.AppendLine("</ul>"); }
            sb.AppendLine("<p><i>" + H(ReportData.NotCopiedNote) + "</i></p></body></html>");
            return sb.ToString();
        }

        private static string H(string s) { return WebUtility.HtmlEncode(s ?? ""); }

        public static void Write(ReportData r, string folder, string baseName)
        {
            File.WriteAllText(Path.Combine(folder, baseName + ".txt"), Text(r), new UTF8Encoding(true));
            File.WriteAllText(Path.Combine(folder, baseName + ".html"), Html(r), new UTF8Encoding(false));
            r.HtmlPath = Path.Combine(folder, baseName + ".html");
        }
    }
}
