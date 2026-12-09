using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;
using MigraPC.Core;

namespace MigraPC.UI
{
    internal sealed class SavePage : PageBase
    {
        private readonly ComboBox _user = new ComboBox();
        private readonly ListView _list;
        private readonly Label _status = Ui.Lbl("", Ui.Normal);
        private readonly TextBox _dest = new TextBox();
        private readonly Label _disk = Ui.Lbl("Scegli dove salvare il backup (meglio un disco esterno con formato NTFS).", Ui.Normal);
        private readonly Label _summary = Ui.Lbl("", Ui.Bold);
        private readonly TextBox _warn = Ui.ReadOnlyBox(false);
        private readonly CheckBox _wifi = new CheckBox();
        private readonly ComboBox _verify = new ComboBox();
        private readonly Button _go, _add, _remove, _rescan, _browse;
        private readonly List<ProfileInfo> _profiles;
        private SavePlan _plan;
        private bool _filling;
        private bool _busy;
        private DiskVerdict _verdict;

        public SavePage(INav nav) : base(nav)
        {
            _profiles = Profiles.List(Profiles.UsersRoot(), KnownFolders.CurrentProfilePath());

            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.ColumnCount = 1;
            t.RowCount = 8;
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 60));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 40));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // 0: utente
            FlowLayoutPanel r0 = Row();
            r0.Controls.Add(Ui.Lbl("Utente da salvare:", Ui.Bold));
            _user.DropDownStyle = ComboBoxStyle.DropDownList;
            _user.Width = 260;
            foreach (ProfileInfo p in _profiles) _user.Items.Add(p);
            _user.AccessibleName = "Utente da salvare";
            _user.SelectedIndexChanged += delegate { if (!_busy) StartScan(); };
            r0.Controls.Add(_user);
            _rescan = Ui.Btn("Ricontrolla", false, delegate { StartScan(); });
            r0.Controls.Add(_rescan);
            r0.Controls.Add(_status);
            t.Controls.Add(r0, 0, 0);

            // 1: elenco
            _list = Ui.Table("Cosa salvare", "File", "Dimensione", "Note");
            _list.CheckBoxes = true;
            _list.Columns[0].Width = 300; _list.Columns[1].Width = 90; _list.Columns[2].Width = 110; _list.Columns[3].Width = 380;
            _list.ItemCheck += OnItemCheck;
            _list.ItemChecked += delegate { if (!_filling) UpdateSummary(); };
            t.Controls.Add(_list, 0, 1);

            // 2: cartelle extra
            FlowLayoutPanel r2 = Row();
            _add = Ui.Btn("Aggiungi una cartella...", false, OnAddFolder);
            _remove = Ui.Btn("Togli la cartella aggiunta", false, OnRemoveFolder);
            r2.Controls.Add(_add); r2.Controls.Add(_remove);
            t.Controls.Add(r2, 0, 2);

            // 3: destinazione
            FlowLayoutPanel r3 = Row();
            r3.Controls.Add(Ui.Lbl("Salva su:", Ui.Bold));
            _dest.ReadOnly = true; _dest.Width = 520; _dest.AccessibleName = "Destinazione del backup";
            r3.Controls.Add(_dest);
            _browse = Ui.Btn("Scegli disco o cartella...", false, OnBrowse);
            r3.Controls.Add(_browse);
            t.Controls.Add(r3, 0, 3);

            // 4: opzioni
            FlowLayoutPanel r4 = Row();
            _wifi.Text = "Salva anche i nomi delle reti Wi-Fi (le password NON vengono copiate)";
            _wifi.AutoSize = true; _wifi.Checked = nav.Settings.IncludeWifi;
            _wifi.CheckedChanged += delegate { if (_plan != null) _plan.IncludeWifi = _wifi.Checked; };
            r4.Controls.Add(_wifi);
            r4.Controls.Add(Ui.Lbl("   Verifica SHA-256:", Ui.Normal));
            _verify.DropDownStyle = ComboBoxStyle.DropDownList;
            _verify.Items.AddRange(new object[] { "Nessuna", "A campione (consigliata)", "Completa (lenta)" });
            _verify.SelectedIndex = (int)nav.Settings.Verify;
            _verify.Width = 210; _verify.AccessibleName = "Verifica dei file copiati";
            _verify.SelectedIndexChanged += delegate { if (_plan != null) _plan.Verify = (VerifyMode)_verify.SelectedIndex; };
            r4.Controls.Add(_verify);
            t.Controls.Add(r4, 0, 4);

            // 5: riepilogo + disco
            FlowLayoutPanel r5 = new FlowLayoutPanel();
            r5.FlowDirection = FlowDirection.TopDown; r5.AutoSize = true; r5.WrapContents = false; r5.Dock = DockStyle.Fill;
            r5.Controls.Add(_summary);
            r5.Controls.Add(_disk);
            _disk.MaximumSize = new Size(960, 0);
            t.Controls.Add(r5, 0, 5);

            // 6: avvisi
            t.Controls.Add(_warn, 0, 6);

            // 7: pulsanti
            FlowLayoutPanel r7 = Row();
            r7.FlowDirection = FlowDirection.RightToLeft;
            _go = Ui.Btn("Anteprima e avvio...", true, OnGo);
            _go.Enabled = false;
            r7.Controls.Add(_go);
            r7.Controls.Add(Ui.Btn("Indietro", false, delegate { Nav.Home(); }));
            t.Controls.Add(r7, 0, 7);

            Controls.Add(t);
        }

        public override string PageTitle { get { return "Salva i dati (PC vecchio -> disco esterno)"; } }

        public override void OnShown()
        {
            if (Ui.AutoTest) return;
            if (_user.Items.Count > 0) _user.SelectedIndex = 0;   // avvia la scansione
            else _status.Text = "Nessun profilo utente trovato.";
        }

        public override bool CanLeave()
        {
            if (_busy && !Ui.AutoTest) { Ui.Error(this, "Aspetta che finisca il controllo delle cartelle."); return false; }
            return true;
        }

        private static FlowLayoutPanel Row()
        {
            FlowLayoutPanel f = new FlowLayoutPanel();
            f.AutoSize = true; f.Dock = DockStyle.Fill; f.WrapContents = true; f.Margin = new Padding(0, 4, 0, 4);
            return f;
        }

        private ProfileInfo SelectedProfile { get { return _user.SelectedItem as ProfileInfo; } }

        private void SetBusy(bool busy, string text)
        {
            _busy = busy;
            _status.Text = text;
            _user.Enabled = !busy; _rescan.Enabled = !busy; _add.Enabled = !busy; _remove.Enabled = !busy; _browse.Enabled = !busy;
            _list.Enabled = !busy;
            UpdateGo();
        }

        private void StartScan()
        {
            ProfileInfo p = SelectedProfile;
            if (p == null || _busy) return;
            SetBusy(true, "Sto controllando le cartelle (puo' volerci un po')...");
            SavePlan built = null;
            string dest = _dest.Text;
            Settings s = Nav.Settings;
            Ui.Bg(this, delegate { built = SavePlanBuilder.Build(p, KnownFolders.CurrentProfilePath(), s, null, null); }, delegate (Exception e)
            {
                if (IsDisposed) return;
                SetBusy(false, "");
                if (e != null) { Ui.Error(this, "Controllo non riuscito: " + e.Message); return; }
                _plan = built;
                _plan.DestBase = dest;
                _plan.IncludeWifi = _wifi.Checked;
                _plan.Verify = (VerifyMode)_verify.SelectedIndex;
                FillList();
            });
        }

        private void FillList()
        {
            _filling = true;
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (SaveItem it in _plan.Items)
            {
                ListViewItem li = new ListViewItem(it.Label);
                li.SubItems.Add(it.Available ? it.Files.ToString() : "-");
                li.SubItems.Add(it.Available ? Util.FormatBytes(it.Bytes) : "-");
                li.SubItems.Add(it.Note);
                li.Tag = it;
                li.Checked = it.Selected && it.Available;
                if (!it.Available || (it.Files == 0 && it.Kind != EntryKind.Bookmarks)) li.ForeColor = SystemColors.GrayText;
                _list.Items.Add(li);
            }
            _list.EndUpdate();
            _filling = false;
            UpdateSummary();
        }

        private void OnItemCheck(object sender, ItemCheckEventArgs e)
        {
            if (_filling) return;
            SaveItem it = _list.Items[e.Index].Tag as SaveItem;
            if (it == null) return;
            if (!it.Available && e.NewValue == CheckState.Checked) { e.NewValue = CheckState.Unchecked; return; }
            it.Selected = e.NewValue == CheckState.Checked;
        }

        private void UpdateSummary()
        {
            if (_plan == null) return;
            foreach (ListViewItem li in _list.Items)
            {
                SaveItem it = li.Tag as SaveItem;
                if (it != null) it.Selected = li.Checked && it.Available;
            }
            int n = _plan.SelectedItems().Count;
            _summary.Text = n + " voci scelte  -  " + _plan.TotalFiles() + " file  -  " + Util.FormatBytes(_plan.TotalBytes()) +
                            "  -  tempo stimato " + Util.FormatDuration(_plan.EstimateSeconds());

            _verdict = null;
            List<string> lines = new List<string>(_plan.Warnings);
            if (!string.IsNullOrEmpty(_dest.Text) && _plan.SelectedItems().Count > 0)
            {
                _plan.DestBase = _dest.Text;
                DiskInfo d = DiskCheck.Query(_dest.Text);
                if (!d.Ok) { _disk.Text = d.Error; _disk.ForeColor = Ui.Bad; }
                else
                {
                    _verdict = DiskCheck.Evaluate(d.Format, d.FreeBytes, _plan.TotalBytes(), _plan.MaxFile());
                    _disk.Text = "Disco " + d.Root + "  formato " + d.Format + "  -  liberi " + Util.FormatBytes(d.FreeBytes) + " su " + Util.FormatBytes(d.TotalBytes);
                    _disk.ForeColor = _verdict.Allowed ? SystemColors.ControlText : Ui.Bad;
                    foreach (string b in _verdict.Blocks) lines.Add("BLOCCO: " + b);
                    foreach (string w in _verdict.Warnings) lines.Add(w);
                }
            }
            _warn.Text = string.Join("\r\n", lines.ToArray());
            UpdateGo();
        }

        private void UpdateGo()
        {
            bool ok = !_busy && _plan != null && _plan.SelectedItems().Count > 0 && !string.IsNullOrEmpty(_dest.Text) &&
                      _verdict != null && _verdict.Allowed;
            _go.Enabled = ok;
        }

        private void OnBrowse(object sender, EventArgs e)
        {
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = "Scegli il disco esterno (o una cartella) dove salvare il backup. MigraPC creera' dentro la cartella \"MigraPC\".";
                d.ShowNewFolderButton = true;
                if (d.ShowDialog(this) != DialogResult.OK) return;
                _dest.Text = d.SelectedPath;
                UpdateSummary();
            }
        }

        private void OnAddFolder(object sender, EventArgs e)
        {
            if (_plan == null) return;
            string path;
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = "Scegli una cartella in piu' da salvare.";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                path = d.SelectedPath;
            }

            SetBusy(true, "Misuro la cartella...");
            SavePlan plan = _plan;
            Ui.Bg(this, delegate { SavePlanBuilder.ScanExtraFolder(plan, path, null); }, delegate (Exception ex)
            {
                if (IsDisposed) return;
                SetBusy(false, "");
                if (ex != null) { Ui.Error(this, ex.Message); return; }
                FillList();
            });
        }

        private void OnRemoveFolder(object sender, EventArgs e)
        {
            if (_plan == null || _list.SelectedItems.Count == 0) return;
            SaveItem it = _list.SelectedItems[0].Tag as SaveItem;
            if (it == null || !it.Key.StartsWith("Extra", StringComparison.Ordinal))
            {
                Ui.Error(this, "Si possono togliere solo le cartelle aggiunte da te. Per le altre basta togliere la spunta.");
                return;
            }
            _plan.Items.Remove(it);
            FillList();
        }

        private string BuildPreview()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Ecco cosa fara' MigraPC. Per ora non e' stato copiato nulla.");
            sb.AppendLine();
            sb.AppendLine("Utente:        " + _plan.Profile.Name + "  (" + _plan.Profile.Path + ")");
            sb.AppendLine("Destinazione:  " + _plan.DestBase + "\\MigraPC\\" + Environment.MachineName + "_" + _plan.Profile.Name + "_<data>");
            sb.AppendLine();
            sb.AppendLine("Si copiano:");
            foreach (SaveItem it in _plan.SelectedItems())
                sb.AppendLine("  - " + it.Label + ": " + it.Files + " file, " + Util.FormatBytes(it.Bytes) + (it.Note.Length > 0 ? "  (" + it.Note + ")" : ""));
            if (_plan.IncludeWifi) sb.AppendLine("  - Reti Wi-Fi (senza password)");
            sb.AppendLine();
            sb.AppendLine("Totale:        " + _plan.TotalFiles() + " file, " + Util.FormatBytes(_plan.TotalBytes()));
            sb.AppendLine("Tempo stimato: " + Util.FormatDuration(_plan.EstimateSeconds()) + "  (e' solo una stima: dipende dal disco)");
            sb.AppendLine("Verifica:      " + new[] { "nessuna", "a campione", "completa" }[(int)_plan.Verify]);
            sb.AppendLine();
            sb.AppendLine("Garanzie: i file originali non vengono ne' spostati ne' cancellati; il backup va in una cartella nuova (niente viene sovrascritto).");
            if (_plan.Warnings.Count > 0 || (_verdict != null && _verdict.Warnings.Count > 0))
            {
                sb.AppendLine();
                sb.AppendLine("Avvisi:");
                foreach (string w in _plan.Warnings) sb.AppendLine("  ! " + w);
                if (_verdict != null) foreach (string w in _verdict.Warnings) sb.AppendLine("  ! " + w);
            }
            return sb.ToString();
        }

        private void OnGo(object sender, EventArgs e)
        {
            if (_plan == null) return;
            UpdateSummary();
            if (!_go.Enabled) return;
            using (PreviewDialog dlg = new PreviewDialog("Anteprima del salvataggio", BuildPreview(), "Avvia la copia", true))
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
            SavePlan plan = _plan;
            Nav.Go(new RunPage(Nav, "Salvataggio in corso", delegate (RunContext c)
            {
                SaveOutcome o = BackupEngine.Save(plan, c.Progress, c.Log, c.Cancel);
                return o.Report;
            }));
        }
    }
}
