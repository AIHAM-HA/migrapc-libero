using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;
using MigraPC.Core;

namespace MigraPC.UI
{
    internal sealed class RestorePage : PageBase
    {
        private readonly TextBox _folder = new TextBox();
        private readonly ComboBox _found = new ComboBox();
        private readonly ComboBox _user = new ComboBox();
        private readonly ListView _list;
        private readonly TextBox _warn = Ui.ReadOnlyBox(false);
        private readonly Label _msg = Ui.Lbl("Scegli il disco esterno dove hai salvato il backup.", Ui.Normal);
        private readonly Label _summary = Ui.Lbl("", Ui.Bold);
        private readonly Button _go, _change, _check;
        private readonly List<ProfileInfo> _profiles;
        private RestorePlan _plan;
        private bool _filling;
        private bool _busy;
        private readonly string _initial;

        public RestorePage(INav nav, string initialBackupDir) : base(nav)
        {
            _initial = initialBackupDir;
            _profiles = Profiles.List(Profiles.UsersRoot(), KnownFolders.CurrentProfilePath());

            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill; t.ColumnCount = 1; t.RowCount = 7;
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 62));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 38));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            FlowLayoutPanel r0 = Row();
            r0.Controls.Add(Ui.Lbl("Backup:", Ui.Bold));
            _folder.Width = 360; _folder.ReadOnly = true; _folder.AccessibleName = "Cartella del backup";
            r0.Controls.Add(_folder);
            r0.Controls.Add(Ui.Btn("Scegli...", false, OnBrowse));
            _found.DropDownStyle = ComboBoxStyle.DropDownList; _found.Width = 420; _found.AccessibleName = "Backup trovati";
            _found.SelectedIndexChanged += delegate { BuildPlan(); };
            r0.Controls.Add(_found);
            t.Controls.Add(r0, 0, 0);

            FlowLayoutPanel r1 = Row();
            r1.Controls.Add(Ui.Lbl("Ripristina sull'utente:", Ui.Bold));
            _user.DropDownStyle = ComboBoxStyle.DropDownList; _user.Width = 260; _user.AccessibleName = "Utente di destinazione";
            foreach (ProfileInfo p in _profiles) _user.Items.Add(p);
            _user.SelectedIndexChanged += delegate { BuildPlan(); };
            r1.Controls.Add(_user);
            r1.Controls.Add(_msg);
            t.Controls.Add(r1, 0, 1);

            _list = Ui.Table("Cosa", "Dove finisce sul PC", "File", "Dimensione", "Controllo");
            _list.CheckBoxes = true;
            int[] w = { 230, 380, 80, 110, 220 };
            for (int i = 0; i < w.Length; i++) _list.Columns[i].Width = w[i];
            _list.ItemChecked += delegate { if (!_filling) UpdateSummary(); };
            _list.DoubleClick += delegate { OnChange(null, EventArgs.Empty); };
            t.Controls.Add(_list, 0, 2);

            FlowLayoutPanel r3 = Row();
            _change = Ui.Btn("Cambia destinazione...", false, OnChange);
            _check = Ui.Btn("Controlla cosa verra' copiato", false, delegate { StartDryRun(null); });
            r3.Controls.Add(_change); r3.Controls.Add(_check);
            t.Controls.Add(r3, 0, 3);
            t.Controls.Add(_summary, 0, 4);
            t.Controls.Add(_warn, 0, 5);

            FlowLayoutPanel r6 = Row();
            r6.FlowDirection = FlowDirection.RightToLeft;
            _go = Ui.Btn("Anteprima e avvio...", true, OnGo);
            _go.Enabled = false;
            r6.Controls.Add(_go);
            r6.Controls.Add(Ui.Btn("Indietro", false, delegate { Nav.Home(); }));
            t.Controls.Add(r6, 0, 6);
            Controls.Add(t);
        }

        public override string PageTitle { get { return "Ripristina i dati (disco esterno -> questo PC)"; } }

        public override bool CanLeave()
        {
            if (_busy && !Ui.AutoTest) { Ui.Error(this, "Aspetta che finisca il controllo."); return false; }
            return true;
        }

        public override void OnShown()
        {
            if (Ui.AutoTest) return;
            if (_user.Items.Count > 0 && _user.SelectedIndex < 0) _user.SelectedIndex = 0;
            if (!string.IsNullOrEmpty(_initial))
            {
                string parent = System.IO.Path.GetDirectoryName(_initial);
                _folder.Text = _initial;
                _found.Items.Clear();
                foreach (FoundBackup f in BackupFinder.Find(_initial)) _found.Items.Add(f);
                if (_found.Items.Count > 0) _found.SelectedIndex = 0;
                else if (parent != null) _msg.Text = "Backup non leggibile.";
            }
        }

        private static FlowLayoutPanel Row()
        {
            FlowLayoutPanel f = new FlowLayoutPanel();
            f.AutoSize = true; f.Dock = DockStyle.Fill; f.WrapContents = true; f.Margin = new Padding(0, 4, 0, 4);
            return f;
        }

        private void OnBrowse(object sender, EventArgs e)
        {
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = "Scegli il disco esterno (o la cartella del backup).";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                _folder.Text = d.SelectedPath;
                _found.Items.Clear();
                List<FoundBackup> list = BackupFinder.Find(d.SelectedPath);
                foreach (FoundBackup f in list) _found.Items.Add(f);
                if (list.Count == 0) { _msg.Text = "Nessun backup di MigraPC qui."; _plan = null; _list.Items.Clear(); UpdateSummary(); return; }
                _msg.Text = list.Count + " backup trovati";
                _found.SelectedIndex = 0;
            }
        }

        private void BuildPlan()
        {
            FoundBackup f = _found.SelectedItem as FoundBackup;
            ProfileInfo p = _user.SelectedItem as ProfileInfo;
            if (f == null || p == null) return;
            try
            {
                _plan = RestoreEngine.BuildPlan(f.Path, p, KnownFolders.CurrentProfilePath());
            }
            catch (Exception e)
            {
                _plan = null; _list.Items.Clear(); UpdateSummary();
                Ui.Error(this, "Questo backup non si puo' usare: " + e.Message);
                return;
            }
            Fill();
        }

        private void Fill()
        {
            _filling = true;
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (RestoreItem it in _plan.Items)
            {
                ListViewItem li = new ListViewItem(it.Entry.Label);
                li.SubItems.Add(string.IsNullOrEmpty(it.Target) ? "(reti Wi-Fi: aggiunte a Windows)" : it.Target);
                li.SubItems.Add(it.Entry.Files.ToString());
                li.SubItems.Add(Util.FormatBytes(it.Entry.Bytes));
                li.SubItems.Add(DryText(it));
                li.Tag = it;
                li.Checked = it.Selected && it.Available;
                if (!it.Available) li.ForeColor = SystemColors.GrayText;
                _list.Items.Add(li);
            }
            _list.EndUpdate();
            _filling = false;
            UpdateSummary();
        }

        private static string DryText(RestoreItem it)
        {
            if (!it.Available) return it.Note;
            if (it.DryCopy >= 0) return "da copiare " + it.DryCopy + ", gia' presenti " + it.DrySkip;
            return it.Note;
        }

        private void UpdateSummary()
        {
            if (_plan == null) { _summary.Text = ""; _warn.Text = ""; _go.Enabled = false; return; }
            foreach (ListViewItem li in _list.Items)
            {
                RestoreItem it = li.Tag as RestoreItem;
                if (it != null) it.Selected = li.Checked && it.Available;
            }
            _summary.Text = _plan.SelectedItems().Count + " voci scelte  -  fino a " + _plan.TotalFiles() + " file, " + Util.FormatBytes(_plan.TotalBytes());
            List<string> lines = new List<string>(_plan.Warnings);
            List<string> w = new List<string>();
            List<string> blocks = RestoreEngine.Precheck(_plan, w);
            foreach (string b in blocks) lines.Add("BLOCCO: " + b);
            lines.AddRange(w);
            _warn.Text = string.Join("\r\n", lines.ToArray());
            _go.Enabled = !_busy && _plan.SelectedItems().Count > 0 && blocks.Count == 0;
        }

        private void OnChange(object sender, EventArgs e)
        {
            if (_plan == null || _list.SelectedItems.Count == 0) return;
            RestoreItem it = _list.SelectedItems[0].Tag as RestoreItem;
            if (it == null || !it.UsesRobocopy && it.Entry.Kind != EntryKind.Bookmarks) return;
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = "Dove vuoi mettere \"" + it.Entry.Label + "\"?";
                if (!string.IsNullOrEmpty(it.Target) && System.IO.Directory.Exists(it.Target)) d.SelectedPath = it.Target;
                if (d.ShowDialog(this) != DialogResult.OK) return;
                it.Target = d.SelectedPath;
                it.DryCopy = -1; it.DrySkip = -1;
                _list.SelectedItems[0].SubItems[1].Text = it.Target;
                _list.SelectedItems[0].SubItems[4].Text = "";
                UpdateSummary();
            }
        }

        private void StartDryRun(Action then)
        {
            if (_plan == null || _busy) return;
            _busy = true; _go.Enabled = false; _check.Enabled = false; _list.Enabled = false;
            _msg.Text = "Controllo cosa c'e' gia' sul PC (non si copia nulla)...";
            RestorePlan plan = _plan;
            Settings s = Nav.Settings;
            Ui.Bg(this, delegate { RestoreEngine.DryRun(plan, s, null, null); }, delegate (Exception e)
            {
                if (IsDisposed) return;
                _busy = false; _check.Enabled = true; _list.Enabled = true; _msg.Text = "";
                if (e != null) { Ui.Error(this, "Controllo non riuscito: " + e.Message); return; }
                foreach (ListViewItem li in _list.Items)
                {
                    RestoreItem it = li.Tag as RestoreItem;
                    if (it != null) li.SubItems[4].Text = DryText(it);
                }
                UpdateSummary();
                if (then != null) then();
            });
        }

        private string BuildPreview()
        {
            StringBuilder sb = new StringBuilder();
            Manifest m = _plan.Manifest;
            sb.AppendLine("Ecco cosa fara' MigraPC. Per ora non e' stato copiato nulla.");
            sb.AppendLine();
            sb.AppendLine("Backup:        " + _plan.BackupDir + "  (da " + m.PcName + ", utente " + m.UserName + ", " + m.Created.ToString("dd/MM/yyyy") + ")");
            sb.AppendLine("Utente nuovo:  " + _plan.Target.Name);
            sb.AppendLine();
            sb.AppendLine("Si copiano:");
            long copy = 0, skip = 0;
            foreach (RestoreItem it in _plan.SelectedItems())
            {
                string d = it.DryCopy >= 0 ? "  -> da copiare " + it.DryCopy + ", gia' presenti " + it.DrySkip : "";
                sb.AppendLine("  - " + it.Entry.Label + "  ->  " + (string.IsNullOrEmpty(it.Target) ? "Wi-Fi di Windows" : it.Target) + d);
                if (it.DryCopy >= 0) { copy += it.DryCopy; skip += it.DrySkip; }
            }
            sb.AppendLine();
            sb.AppendLine("Totale:        fino a " + _plan.TotalFiles() + " file, " + Util.FormatBytes(_plan.TotalBytes()));
            if (copy + skip > 0) sb.AppendLine("Gia' presenti: " + skip + " file restano come sono; " + copy + " file nuovi verranno copiati.");
            double secs = _plan.TotalBytes() / (Math.Max(1, Nav.Settings.SpeedMBs) * 1024.0 * 1024.0) + _plan.TotalFiles() * 0.004;
            sb.AppendLine("Tempo stimato: " + Util.FormatDuration(secs) + "  (e' solo una stima)");
            sb.AppendLine();
            sb.AppendLine("Garanzie: i file che esistono gia' sul PC NON vengono sovrascritti e nulla viene cancellato.");
            List<string> w = new List<string>();
            RestoreEngine.Precheck(_plan, w);
            if (_plan.Warnings.Count + w.Count > 0)
            {
                sb.AppendLine(); sb.AppendLine("Avvisi:");
                foreach (string s in _plan.Warnings) sb.AppendLine("  ! " + s);
                foreach (string s in w) sb.AppendLine("  ! " + s);
            }
            return sb.ToString();
        }

        private void OnGo(object sender, EventArgs e)
        {
            if (_plan == null) return;
            bool needDry = _plan.SelectedItems().Exists(delegate (RestoreItem i) { return i.UsesRobocopy && i.DryCopy < 0; });
            if (needDry) { StartDryRun(delegate { OnGo(null, EventArgs.Empty); }); return; }
            using (PreviewDialog dlg = new PreviewDialog("Anteprima del ripristino", BuildPreview(), "Avvia il ripristino", true))
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
            RestorePlan plan = _plan;
            Settings s = Nav.Settings;
            Nav.Go(new RunPage(Nav, "Ripristino in corso", delegate (RunContext c)
            {
                return RestoreEngine.Run(plan, s, KnownFolders.CurrentProfilePath(), c.Progress, c.Log, c.Cancel);
            }));
        }
    }
}
