using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;
using MigraPC.Core;

namespace MigraPC.UI
{
    /// <summary>Corpo del rapporto (riassunto + tabella + avvisi). Usato dalla pagina Rapporto e dalla pagina Apri un backup.</summary>
    internal sealed class ReportView : UserControl
    {
        private readonly Label _head = Ui.Lbl("", Ui.Big);
        private readonly Label _info = Ui.Lbl("", Ui.Normal);
        private readonly ListView _table;
        private readonly TextBox _notes = Ui.ReadOnlyBox(false);

        public ReportView()
        {
            Dock = DockStyle.Fill;
            Font = Ui.Normal;
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill; t.ColumnCount = 1; t.RowCount = 4;
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
            _table = Ui.Table("Voce", "Esito", "Previsti", "Copiati", "Gia' presenti", "Errori", "Note");
            int[] w = { 230, 90, 150, 80, 110, 70, 300 };
            for (int i = 0; i < w.Length; i++) _table.Columns[i].Width = w[i];
            t.Controls.Add(_head, 0, 0);
            t.Controls.Add(_info, 0, 1);
            t.Controls.Add(_table, 0, 2);
            t.Controls.Add(_notes, 0, 3);
            Controls.Add(t);
        }

        public void Set(ReportData r)
        {
            _head.Text = r.Title + ": " + r.Status.ToUpperInvariant();
            _head.ForeColor = Ui.StatusColor(r.Status);
            _info.Text = "PC " + r.Pc + "  -  utente " + r.User + "  -  " + r.Date.ToString("dd/MM/yyyy HH:mm") +
                         (string.IsNullOrEmpty(r.BackupDir) ? "" : "\r\nBackup: " + r.BackupDir);
            _table.Items.Clear();
            foreach (ReportRow w in r.Rows)
            {
                ListViewItem li = new ListViewItem(w.Label);
                li.SubItems.Add(w.Status);
                li.SubItems.Add(w.Files + " file / " + Util.FormatBytes(w.Bytes));
                li.SubItems.Add(w.Copied.ToString());
                li.SubItems.Add(w.Skipped.ToString());
                li.SubItems.Add(w.Failed.ToString());
                li.SubItems.Add(w.Note ?? "");
                li.ForeColor = Ui.StatusColor(w.Status);
                _table.Items.Add(li);
            }
            StringBuilder sb = new StringBuilder();
            if (!string.IsNullOrEmpty(r.VerifyLine)) sb.AppendLine(r.VerifyLine);
            if (r.Errors.Count > 0) { sb.AppendLine(); sb.AppendLine("ERRORI"); foreach (string e in r.Errors) sb.AppendLine("  " + e); }
            if (r.Warnings.Count > 0) { sb.AppendLine(); sb.AppendLine("AVVISI"); foreach (string e in r.Warnings) sb.AppendLine("  - " + e); }
            sb.AppendLine();
            sb.AppendLine(ReportData.NotCopiedNote);
            _notes.Text = sb.ToString();
            _notes.Select(0, 0);
        }
    }

    internal sealed class ReportPage : PageBase
    {
        private readonly ReportData _report;

        public ReportPage(INav nav, ReportData report) : base(nav)
        {
            _report = report;
            ReportView v = new ReportView();
            v.Set(report);
            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill; t.ColumnCount = 1; t.RowCount = 2;
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.Controls.Add(v, 0, 0);
            FlowLayoutPanel f = new FlowLayoutPanel();
            f.AutoSize = true; f.Dock = DockStyle.Fill; f.FlowDirection = FlowDirection.RightToLeft;
            f.Controls.Add(Ui.Btn("Torna alla home", true, delegate { Nav.Home(); }));
            f.Controls.Add(Ui.Btn("Apri il rapporto", false, delegate { Ui.OpenPath(_report.HtmlPath); }));
            f.Controls.Add(Ui.Btn("Apri la cartella del backup", false, delegate { Ui.OpenPath(_report.BackupDir); }));
            t.Controls.Add(f, 0, 1);
            Controls.Add(t);
        }

        public override string PageTitle { get { return _report.Mode + " terminato"; } }
    }

    internal sealed class OpenBackupPage : PageBase
    {
        private readonly TextBox _folder = new TextBox();
        private readonly ComboBox _found = new ComboBox();
        private readonly ReportView _view = new ReportView();
        private readonly Label _msg = Ui.Lbl("Scegli la cartella del disco esterno: MigraPC trova i backup da solo.", Ui.Normal);
        private readonly Button _restore, _openFolder, _openReport;
        private ReportData _report;
        private string _backupDir;

        public OpenBackupPage(INav nav) : base(nav)
        {
            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill; t.ColumnCount = 1; t.RowCount = 4;
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            FlowLayoutPanel r0 = new FlowLayoutPanel();
            r0.AutoSize = true; r0.Dock = DockStyle.Fill;
            r0.Controls.Add(Ui.Lbl("Cartella:", Ui.Bold));
            _folder.Width = 520; _folder.ReadOnly = true; _folder.AccessibleName = "Cartella dei backup";
            r0.Controls.Add(_folder);
            r0.Controls.Add(Ui.Btn("Scegli...", false, OnBrowse));
            t.Controls.Add(r0, 0, 0);

            FlowLayoutPanel r1 = new FlowLayoutPanel();
            r1.AutoSize = true; r1.Dock = DockStyle.Fill;
            r1.Controls.Add(Ui.Lbl("Backup trovati:", Ui.Bold));
            _found.DropDownStyle = ComboBoxStyle.DropDownList; _found.Width = 620; _found.AccessibleName = "Backup trovati";
            _found.SelectedIndexChanged += delegate { ShowSelected(); };
            r1.Controls.Add(_found);
            r1.Controls.Add(_msg);
            t.Controls.Add(r1, 0, 1);

            t.Controls.Add(_view, 0, 2);

            FlowLayoutPanel f = new FlowLayoutPanel();
            f.AutoSize = true; f.Dock = DockStyle.Fill; f.FlowDirection = FlowDirection.RightToLeft;
            _restore = Ui.Btn("Ripristina da questo backup", true, delegate { Nav.Go(new RestorePage(Nav, _backupDir)); });
            _openFolder = Ui.Btn("Apri la cartella", false, delegate { Ui.OpenPath(_backupDir); });
            _openReport = Ui.Btn("Apri il rapporto", false, delegate { Ui.OpenPath(Path.Combine(_backupDir, "rapporto.html")); });
            f.Controls.Add(_restore);
            f.Controls.Add(_openReport);
            f.Controls.Add(_openFolder);
            f.Controls.Add(Ui.Btn("Indietro", false, delegate { Nav.Home(); }));
            t.Controls.Add(f, 0, 3);
            Controls.Add(t);
            SetButtons(false);
        }

        public override string PageTitle { get { return "Apri un backup"; } }

        private void SetButtons(bool on) { _restore.Enabled = on; _openFolder.Enabled = on; _openReport.Enabled = on; }

        private void OnBrowse(object sender, EventArgs e)
        {
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = "Scegli il disco o la cartella dove hai salvato il backup.";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                LoadFolder(d.SelectedPath);
            }
        }

        public void LoadFolder(string folder)
        {
            _folder.Text = folder;
            _found.Items.Clear();
            List<FoundBackup> list = BackupFinder.Find(folder);
            foreach (FoundBackup f in list) _found.Items.Add(f);
            if (list.Count == 0) { _msg.Text = "Nessun backup di MigraPC in questa cartella."; SetButtons(false); return; }
            _msg.Text = list.Count + " trovati";
            _found.SelectedIndex = 0;
        }

        private void ShowSelected()
        {
            FoundBackup f = _found.SelectedItem as FoundBackup;
            if (f == null) return;
            try
            {
                Manifest m = Manifest.Load(f.Path);
                _backupDir = f.Path;
                _report = ReportData.FromManifest(m, f.Path);
                _view.Set(_report);
                SetButtons(true);
                _openReport.Enabled = File.Exists(Path.Combine(f.Path, "rapporto.html"));
            }
            catch (Exception e) { SetButtons(false); Ui.Error(this, "Questo backup non si puo' leggere: " + e.Message); }
        }

        public void LoadBackupDirect(string backupDir, Manifest m)
        {
            _backupDir = backupDir;
            _report = ReportData.FromManifest(m, backupDir);
            _view.Set(_report);
            SetButtons(true);
        }
    }
}
