using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;
using MigraPC.Core;

namespace MigraPC.UI
{
    /// <summary>
    /// --autotest &lt;file&gt;: crea ogni schermata dentro una finestra mai mostrata, la disegna su una bitmap e scrive l'esito.
    /// Nessuna finestra visibile, nessuna copia, nessun programma esterno.
    /// </summary>
    internal static class AutoTest
    {
        private sealed class FakeNav : INav
        {
            private readonly Settings _s = new Settings();
            public void Go(PageBase page) { }
            public void Home() { }
            public Settings Settings { get { return _s; } }
            public bool Busy { get; set; }
        }

        private static int _ok, _fail;
        private static readonly StringBuilder Out = new StringBuilder();

        private static void Log(string s) { Out.AppendLine(s); }

        private static string _pngDir;

        public static int Run(string file, string pngDir)
        {
            Ui.AutoTest = true;
            _pngDir = pngDir;
            Log("MigraPC Libero " + AppInfo.Version + " - autotest delle schermate");
            Log("Windows " + Environment.OSVersion.Version + ", schermo a " + DpiText() + " DPI");
            FakeNav nav = new FakeNav();
            ReportData sample = SampleReport();
            Manifest sampleManifest = SampleManifest();

            Check("Home", delegate { return new HomePage(nav); }, delegate (PageBase p) { Need(CountButtons(p, "1. SALVA") == 1 && CountButtons(p, "2. RIPRISTINA") == 1 && CountButtons(p, "APRI UN BACKUP") == 1, "mancano i 3 pulsanti"); });
            Check("Salva", delegate { return new SavePage(nav); }, null);
            Check("Ripristina", delegate { return new RestorePage(nav, null); }, null);
            Check("Apri un backup", delegate { return new OpenBackupPage(nav); }, null);
            Check("Apri un backup (con dati)", delegate
            {
                OpenBackupPage p = new OpenBackupPage(nav);
                p.LoadBackupDirect(@"E:\MigraPC\PC_utente_2026-12-10", sampleManifest);
                return p;
            }, null);
            Check("Avanzamento", delegate
            {
                return new RunPage(nav, "Salvataggio in corso", delegate { return sample; });
            }, null);
            Check("Rapporto", delegate { return new ReportPage(nav, sample); }, null);
            Check("Impostazioni", delegate { return new SettingsPage(nav); }, null);

            CheckForm("Anteprima (finestra)", delegate { return new PreviewDialog("Anteprima", "Riga uno\r\nRiga due", "Avvia", true); });
            CheckForm("Finestra principale", delegate { return new MainForm(new Settings()); });
            CheckForm("Finestra principale > Salva", delegate
            {
                MainForm m = new MainForm(new Settings());
                m.Go(new SavePage(m));
                return m;
            });
            CheckForm("Finestra principale > Rapporto", delegate
            {
                MainForm m = new MainForm(new Settings());
                m.Go(new ReportPage(m, sample));
                return m;
            });

            Log("");
            Log("TOTALE: " + _ok + " ok, " + _fail + " falliti");
            try { File.WriteAllText(file, Out.ToString(), new UTF8Encoding(true)); }
            catch (Exception e) { Console.Error.WriteLine("Impossibile scrivere " + file + ": " + e.Message); return 2; }
            return _fail == 0 ? 0 : 1;
        }

        private static string DpiText()
        {
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) return ((int)g.DpiX).ToString();
        }

        private static void Need(bool cond, string msg) { if (!cond) throw new InvalidOperationException(msg); }

        private static void Check(string name, Func<PageBase> make, Action<PageBase> extra)
        {
            Stopwatch sw = Stopwatch.StartNew();
            Form host = null;
            try
            {
                host = NewHost();
                PageBase page = make();
                host.Controls.Add(page);
                page.OnShown();
                if (extra != null) extra(page);
                Render(host, name);
                sw.Stop();
                Pass(name, sw);
            }
            catch (Exception e) { Failed(name, e); }
            finally { if (host != null) host.Dispose(); }
        }

        private static void CheckForm(string name, Func<Form> make)
        {
            Stopwatch sw = Stopwatch.StartNew();
            Form f = null;
            try
            {
                f = make();
                f.ShowInTaskbar = false;
                f.StartPosition = FormStartPosition.Manual;
                f.Location = new Point(-32000, -32000);
                Render(f, name);
                sw.Stop();
                Pass(name, sw);
            }
            catch (Exception e) { Failed(name, e); }
            finally { if (f != null) f.Dispose(); }
        }

        private static Form NewHost()
        {
            Form h = new Form();
            h.ShowInTaskbar = false;
            h.FormBorderStyle = FormBorderStyle.None;
            h.StartPosition = FormStartPosition.Manual;
            h.Location = new Point(-32000, -32000);
            h.ClientSize = new Size(1040, 640);
            h.Font = Ui.Normal;
            return h;
        }

        /// <summary>Forza la creazione dei controlli, il layout e il disegno su una bitmap (la finestra non viene mai mostrata).</summary>
        private static void Render(Form f, string name)
        {
            IntPtr h = f.Handle;          // crea la finestra senza mostrarla
            ForceHandles(f);              // senza Show() i controlli figli non avrebbero la finestra: la creiamo a mano
            Need(h != IntPtr.Zero, "finestra non creata");
            f.PerformLayout();
            Need(f.ClientSize.Width > 100 && f.ClientSize.Height > 100, "finestra troppo piccola");
            using (Bitmap bmp = new Bitmap(f.Width, f.Height))
            {
                f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                HashSet<int> colors = new HashSet<int>();
                for (int y = 0; y < bmp.Height; y += 3)
                    for (int x = 0; x < bmp.Width; x += 3) colors.Add(bmp.GetPixel(x, y).ToArgb());
                Need(colors.Count > 3, "la schermata e' vuota");
                if (_pngDir != null) { Directory.CreateDirectory(_pngDir); bmp.Save(Path.Combine(_pngDir, name.Replace(" ", "_").Replace(">", "").Replace("(", "").Replace(")", "") + ".png")); }
            }
            List<string> problems = new List<string>();
            CheckLayout(f, problems);
            if (problems.Count > 0) throw new InvalidOperationException(string.Join("; ", problems.ToArray()));
        }

        private static void ForceHandles(Control root)
        {
            foreach (Control c in root.Controls)
            {
                IntPtr unused = c.Handle;
                if (unused == IntPtr.Zero) throw new InvalidOperationException("controllo senza finestra: " + c.GetType().Name);
                ForceHandles(c);
            }
        }

        private static void CheckLayout(Control root, List<string> problems)
        {
            foreach (Control c in root.Controls)
            {
                Button b = c as Button;
                if (b != null && b.Text.IndexOf('\n') < 0)
                {
                    int need = TextRenderer.MeasureText(b.Text, b.Font).Width + 10;
                    if (need > b.Width) problems.Add("testo tagliato nel pulsante \"" + b.Text + "\" (" + need + " > " + b.Width + ")");
                }
                if (c.Parent != null && !(c.Parent is TableLayoutPanel) && (b != null) && c.Right > c.Parent.ClientSize.Width + 2)
                    problems.Add("pulsante fuori dalla finestra: \"" + b.Text + "\"");
                CheckLayout(c, problems);
            }
        }

        private static int CountButtons(Control root, string startsWith)
        {
            int n = 0;
            foreach (Control c in root.Controls)
            {
                if (c is Button && c.Text.StartsWith(startsWith, StringComparison.Ordinal)) n++;
                n += CountButtons(c, startsWith);
            }
            return n;
        }

        private static void Pass(string name, Stopwatch sw) { _ok++; Log("OK    " + name + "  (" + sw.ElapsedMilliseconds + " ms)"); }

        private static void Failed(string name, Exception e) { _fail++; Log("FAIL  " + name + "  -> " + e.GetType().Name + ": " + e.Message); }

        private static Manifest SampleManifest()
        {
            Manifest m = new Manifest();
            m.AppVersion = AppInfo.Version; m.Created = DateTime.Now; m.PcName = "PC-VECCHIO"; m.UserName = "mario"; m.Status = BackupStatus.Done;
            ManifestEntry e = new ManifestEntry();
            e.Key = "Desktop"; e.Label = "Desktop"; e.Kind = EntryKind.Folder; e.SourcePath = @"C:\Users\mario\Desktop"; e.SubDir = @"dati\Desktop";
            e.Files = 120; e.Bytes = 3L << 30; e.Copied = 120; e.Status = "ok";
            m.Entries.Add(e);
            m.Warnings.Add("Esempio di avviso");
            return m;
        }

        private static ReportData SampleReport()
        {
            ReportData r = ReportData.FromManifest(SampleManifest(), @"E:\MigraPC\PC-VECCHIO_mario_2026-12-10");
            r.Errors.Add("Esempio di errore");
            return r;
        }
    }
}
