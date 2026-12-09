using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using MigraPC.Core;

namespace MigraPC.UI
{
    internal sealed class SettingsPage : PageBase
    {
        private readonly TextBox _dirs = new TextBox();
        private readonly TextBox _files = new TextBox();
        private readonly NumericUpDown _threads = new NumericUpDown();
        private readonly NumericUpDown _speed = new NumericUpDown();
        private readonly ComboBox _verify = new ComboBox();
        private readonly CheckBox _cloud = new CheckBox();
        private readonly CheckBox _wifi = new CheckBox();

        public SettingsPage(INav nav) : base(nav)
        {
            Settings s = nav.Settings;
            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill; t.ColumnCount = 2; t.RowCount = 8;
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 300));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 30));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 30));
            for (int i = 0; i < 5; i++) t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 40));

            t.Controls.Add(Ui.Wrap("Cartelle da NON copiare (una per riga, solo il nome; * e ? ammessi)", 30), 0, 0);
            Setup(_dirs, s.ExcludeDirs, "Cartelle escluse");
            t.Controls.Add(_dirs, 1, 0);
            t.Controls.Add(Ui.Wrap("File da NON copiare (una riga per nome, es. *.tmp)", 30), 0, 1);
            Setup(_files, s.ExcludeFiles, "File esclusi");
            t.Controls.Add(_files, 1, 1);

            t.Controls.Add(Ui.Lbl("Copie in parallelo (thread)", Ui.Normal), 0, 2);
            _threads.Minimum = 1; _threads.Maximum = 32; _threads.Value = s.Threads; _threads.Width = 80; _threads.AccessibleName = "Thread";
            t.Controls.Add(Wrap2(_threads, "  8 va bene per SSD e rete; per un disco USB meccanico prova 2-4."), 1, 2);

            t.Controls.Add(Ui.Lbl("Verifica SHA-256 predefinita", Ui.Normal), 0, 3);
            _verify.DropDownStyle = ComboBoxStyle.DropDownList; _verify.Width = 220; _verify.AccessibleName = "Verifica predefinita";
            _verify.Items.AddRange(new object[] { "Nessuna", "A campione", "Completa" });
            _verify.SelectedIndex = (int)s.Verify;
            t.Controls.Add(_verify, 1, 3);

            t.Controls.Add(Ui.Lbl("Velocita' per la stima (MB/s)", Ui.Normal), 0, 4);
            _speed.Minimum = 1; _speed.Maximum = 5000; _speed.Value = s.SpeedMBs; _speed.Width = 90; _speed.AccessibleName = "Velocita' stimata";
            t.Controls.Add(Wrap2(_speed, "  serve solo per il tempo mostrato nell'anteprima."), 1, 4);

            _cloud.Text = "Non copiare i file OneDrive che sono solo online (non vengono scaricati)";
            _cloud.AutoSize = true; _cloud.Checked = s.SkipCloudOnly;
            t.Controls.Add(_cloud, 0, 5); t.SetColumnSpan(_cloud, 2);
            _wifi.Text = "Salva sempre le reti Wi-Fi (senza password)";
            _wifi.AutoSize = true; _wifi.Checked = s.IncludeWifi;
            t.Controls.Add(_wifi, 0, 6); t.SetColumnSpan(_wifi, 2);

            FlowLayoutPanel f = new FlowLayoutPanel();
            f.AutoSize = true; f.Dock = DockStyle.Fill; f.FlowDirection = FlowDirection.RightToLeft;
            f.Controls.Add(Ui.Btn("Salva", true, OnSave));
            f.Controls.Add(Ui.Btn("Annulla", false, delegate { Nav.Home(); }));
            t.Controls.Add(f, 0, 7); t.SetColumnSpan(f, 2);
            Controls.Add(t);
        }

        public override string PageTitle { get { return "Impostazioni"; } }

        private static void Setup(TextBox box, List<string> values, string name)
        {
            box.Multiline = true; box.ScrollBars = ScrollBars.Vertical; box.Dock = DockStyle.Fill; box.AcceptsReturn = true;
            box.Text = string.Join("\r\n", values.ToArray());
            box.AccessibleName = name;
        }

        private static Control Wrap2(Control c, string hint)
        {
            FlowLayoutPanel f = new FlowLayoutPanel();
            f.AutoSize = true; f.Controls.Add(c); f.Controls.Add(Ui.Lbl(hint, Ui.Small));
            return f;
        }

        private static List<string> Lines(string text)
        {
            List<string> r = new List<string>();
            foreach (string l in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)) r.Add(l.Trim());
            return r;
        }

        private void OnSave(object sender, EventArgs e)
        {
            Settings s = Nav.Settings;
            s.ExcludeDirs = Lines(_dirs.Text);
            s.ExcludeFiles = Lines(_files.Text);
            s.Threads = (int)_threads.Value;
            s.SpeedMBs = (int)_speed.Value;
            s.Verify = (VerifyMode)_verify.SelectedIndex;
            s.SkipCloudOnly = _cloud.Checked;
            s.IncludeWifi = _wifi.Checked;
            s.Normalize();
            try { s.Save(Settings.DefaultPath()); }
            catch (Exception ex)
            {
                Ui.Error(this, "Non riesco a salvare il file delle impostazioni (" + ex.Message + ").\nLe impostazioni valgono finche' il programma resta aperto.");
            }
            Nav.Home();
        }
    }
}
