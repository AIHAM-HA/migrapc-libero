using System;
using System.Drawing;
using System.Windows.Forms;
using MigraPC.Core;

namespace MigraPC.UI
{
    internal sealed class MainForm : Form, INav
    {
        private readonly Panel _host = new Panel();
        private readonly Label _title = new Label();
        private readonly Label _sub = new Label();
        private readonly Button _home;
        private readonly Button _settingsBtn;
        private PageBase _current;
        private readonly Settings _settings;
        private bool _busy;

        public MainForm(Settings settings)
        {
            _settings = settings;
            Text = AppInfo.Name + " " + AppInfo.Version;
            Font = Ui.Normal;
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(1040, 720);
            MinimumSize = new Size(880, 620);
            try { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }

            Panel header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = 72;
            header.BackColor = Ui.Accent;
            header.Padding = new Padding(16, 8, 16, 8);

            _title.Text = AppInfo.Name;
            _title.Font = new Font("Segoe UI", 17f, FontStyle.Bold);
            _title.ForeColor = Color.White;
            _title.AutoSize = true;
            _title.Location = new Point(16, 6);
            _sub.Font = Ui.Small;
            _sub.ForeColor = Color.White;
            _sub.AutoSize = true;
            _sub.Location = new Point(18, 42);

            FlowLayoutPanel right = new FlowLayoutPanel();
            right.Dock = DockStyle.Right;
            right.AutoSize = true;
            right.FlowDirection = FlowDirection.LeftToRight;
            right.WrapContents = false;
            right.Padding = new Padding(0, 8, 0, 0);
            _home = Ui.Btn("Home", false, delegate { Home(); });
            _settingsBtn = Ui.Btn("Impostazioni", false, delegate { GoChecked(new SettingsPage(this)); });
            right.Controls.Add(_home);
            right.Controls.Add(_settingsBtn);

            header.Controls.Add(right);
            header.Controls.Add(_title);
            header.Controls.Add(_sub);

            _host.Dock = DockStyle.Fill;
            Controls.Add(_host);
            Controls.Add(header);

            Go(new HomePage(this));
        }

        public Settings Settings { get { return _settings; } }

        public bool Busy
        {
            get { return _busy; }
            set { _busy = value; _home.Enabled = !value; _settingsBtn.Enabled = !value; }
        }

        public void Home() { GoChecked(new HomePage(this)); }

        private void GoChecked(PageBase p)
        {
            if (_current != null && !_current.CanLeave()) { p.Dispose(); return; }
            Go(p);
        }

        public void Go(PageBase page)
        {
            PageBase old = _current;
            _current = page;
            _host.SuspendLayout();
            _host.Controls.Add(page);
            page.BringToFront();
            _host.ResumeLayout(true);
            _sub.Text = page.PageTitle;
            if (old != null) { _host.Controls.Remove(old); old.Dispose(); }
            page.OnShown();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_busy)
            {
                if (!Ui.Ask(this, "Sta ancora lavorando. Se chiudi adesso la copia si ferma a meta'.\nVuoi davvero chiudere?"))
                {
                    e.Cancel = true;
                    return;
                }
            }
            base.OnFormClosing(e);
        }
    }

    internal sealed class HomePage : PageBase
    {
        public HomePage(INav nav) : base(nav)
        {
            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.ColumnCount = 1;
            t.RowCount = 2;
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            FlowLayoutPanel col = new FlowLayoutPanel();
            col.FlowDirection = FlowDirection.TopDown;
            col.WrapContents = false;
            col.AutoSize = true;
            col.Anchor = AnchorStyles.None;

            col.Controls.Add(Big("1. SALVA", "Copia i dati di un utente di questo PC su un disco esterno.", delegate { Nav.Go(new SavePage(Nav)); }));
            col.Controls.Add(Big("2. RIPRISTINA", "Copia i dati dal disco esterno su questo PC, senza sovrascrivere nulla.", delegate { Nav.Go(new RestorePage(Nav, null)); }));
            col.Controls.Add(Big("APRI UN BACKUP", "Guarda cosa contiene un backup e leggi il suo rapporto.", delegate { Nav.Go(new OpenBackupPage(Nav)); }));
            t.Controls.Add(col, 0, 0);

            Label note = Ui.Wrap("MigraPC copia solo i DATI (Desktop, Documenti, Immagini, Musica, Video, Download, preferiti dei browser, posta di Outlook). " +
                                 "Non copia programmi, registro di Windows, servizi ne' password. Non usa Internet.", 100);
            note.Anchor = AnchorStyles.None;
            note.TextAlign = ContentAlignment.MiddleCenter;
            note.Font = Ui.Small;
            t.Controls.Add(note, 0, 1);
            Controls.Add(t);
        }

        private static Button Big(string title, string desc, EventHandler click)
        {
            Button b = new Button();
            b.Text = title + "\r\n" + desc;
            b.Font = new Font("Segoe UI", 13f, FontStyle.Bold);
            b.Size = new Size(720, 110);
            b.Margin = new Padding(0, 10, 0, 10);
            b.TextAlign = ContentAlignment.MiddleLeft;
            b.Padding = new Padding(20, 6, 20, 6);
            b.UseVisualStyleBackColor = true;
            b.Click += click;
            b.AccessibleName = title;
            return b;
        }

        public override string PageTitle { get { return "Scegli cosa vuoi fare"; } }
    }
}
