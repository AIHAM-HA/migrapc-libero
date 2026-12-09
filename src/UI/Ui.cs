using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using MigraPC.Core;

namespace MigraPC.UI
{
    /// <summary>Cio' che le pagine chiedono alla finestra principale.</summary>
    internal interface INav
    {
        void Go(PageBase page);
        void Home();
        Settings Settings { get; }
        bool Busy { get; set; }
    }

    internal abstract class PageBase : UserControl
    {
        protected readonly INav Nav;

        protected PageBase(INav nav)
        {
            Nav = nav;
            Dock = DockStyle.Fill;
            Font = Ui.Normal;
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Padding = new Padding(16);
        }

        public virtual string PageTitle { get { return ""; } }
        public virtual void OnShown() { }
        public virtual bool CanLeave() { return true; }
    }

    internal static class Ui
    {
        public static bool AutoTest;     // durante --autotest niente scansioni, niente programmi esterni

        public static readonly Font Normal = new Font("Segoe UI", 10.5f);
        public static readonly Font Bold = new Font("Segoe UI", 10.5f, FontStyle.Bold);
        public static readonly Font Big = new Font("Segoe UI", 15f, FontStyle.Bold);
        public static readonly Font Huge = new Font("Segoe UI", 22f, FontStyle.Bold);
        public static readonly Font Small = new Font("Segoe UI", 9.5f);
        public static readonly Color Accent = Color.FromArgb(0, 95, 184);
        public static readonly Color Good = Color.FromArgb(16, 124, 16);
        public static readonly Color Warn = Color.FromArgb(157, 93, 0);
        public static readonly Color Bad = Color.FromArgb(196, 43, 28);

        public static Button Btn(string text, bool primary, EventHandler click)
        {
            Button b = new Button();
            b.Text = text;
            b.AutoSize = true;
            b.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            b.MinimumSize = new Size(120, 40);
            b.Padding = new Padding(12, 4, 12, 4);
            b.Margin = new Padding(0, 0, 8, 0);
            b.FlatStyle = FlatStyle.System;
            b.UseVisualStyleBackColor = true;
            b.Font = primary ? Bold : Normal;
            if (primary)
            {
                b.FlatStyle = FlatStyle.Flat;
                b.BackColor = Accent;
                b.ForeColor = Color.White;
                b.FlatAppearance.BorderSize = 0;
                b.EnabledChanged += delegate
                {
                    b.BackColor = b.Enabled ? Accent : SystemColors.ControlLight;
                    b.ForeColor = b.Enabled ? Color.White : SystemColors.GrayText;
                };
            }
            if (click != null) b.Click += click;
            return b;
        }

        public static Label Lbl(string text, Font font)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.Font = font ?? Normal;
            l.Margin = new Padding(0, 4, 0, 4);
            return l;
        }

        public static Label Wrap(string text, int widthChars)
        {
            Label l = Lbl(text, Normal);
            l.MaximumSize = new Size(widthChars * 9, 0);
            return l;
        }

        public static void Post(Control c, Action a)
        {
            if (c == null || c.IsDisposed) return;
            try
            {
                if (c.IsHandleCreated && c.InvokeRequired) c.BeginInvoke(a);
                else if (!c.InvokeRequired) a();
            }
            catch (InvalidOperationException) { }
        }

        /// <summary>Esegue un lavoro in un thread secondario e chiama done (nel thread dell'interfaccia) alla fine.</summary>
        public static void Bg(Control owner, Action work, Action<Exception> done)
        {
            Thread t = new Thread(delegate ()
            {
                Exception err = null;
                try { work(); } catch (Exception e) { err = e; }
                Post(owner, delegate { done(err); });
            });
            t.IsBackground = true;
            t.Start();
        }

        public static void OpenPath(string path)
        {
            if (AutoTest || string.IsNullOrEmpty(path)) return;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(path);
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch (Exception e) { MessageBox.Show("Impossibile aprire " + path + "\n" + e.Message, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        public static void Error(IWin32Window owner, string text)
        {
            if (AutoTest) return;
            MessageBox.Show(owner, text, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        public static bool Ask(IWin32Window owner, string text)
        {
            if (AutoTest) return true;
            return MessageBox.Show(owner, text, AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        }

        public static TextBox ReadOnlyBox(bool mono)
        {
            TextBox t = new TextBox();
            t.Multiline = true;
            t.ReadOnly = true;
            t.ScrollBars = ScrollBars.Vertical;
            t.BackColor = SystemColors.Window;
            t.Font = mono ? new Font("Consolas", 9.5f) : Small;
            t.Dock = DockStyle.Fill;
            return t;
        }

        public static ListView Table(params string[] columns)
        {
            ListView lv = new ListView();
            lv.View = View.Details;
            lv.FullRowSelect = true;
            lv.GridLines = true;
            lv.HideSelection = false;
            lv.Dock = DockStyle.Fill;
            lv.Font = Normal;
            lv.Margin = new Padding(0, 4, 0, 4);
            foreach (string c in columns) lv.Columns.Add(c, 100);
            return lv;
        }

        public static string StatusColorText(string status) { return status; }

        public static Color StatusColor(string status)
        {
            if (status == BackupStatus.Done || status == "ok") return Good;
            if (status == BackupStatus.Cancelled || status == "annullato" || status == "saltato") return Warn;
            return Bad;
        }
    }

    /// <summary>Finestra di anteprima: mostra cosa succedera' e chiede conferma.</summary>
    internal sealed class PreviewDialog : Form
    {
        public PreviewDialog(string title, string text, string okText, bool canProceed)
        {
            Text = title;
            Font = Ui.Normal;
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = false;
            MaximizeBox = true;
            Size = new Size(820, 600);
            MinimumSize = new Size(560, 420);

            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill; t.ColumnCount = 1; t.RowCount = 2; t.Padding = new Padding(14);
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            TextBox box = Ui.ReadOnlyBox(false);
            box.Font = Ui.Normal;
            box.Text = text;
            box.Select(0, 0);
            t.Controls.Add(box, 0, 0);
            FlowLayoutPanel f = new FlowLayoutPanel();
            f.AutoSize = true; f.Dock = DockStyle.Fill; f.FlowDirection = FlowDirection.RightToLeft;
            Button cancel = Ui.Btn("Indietro", false, null);
            cancel.DialogResult = DialogResult.Cancel;
            Button ok = Ui.Btn(okText, true, null);
            ok.DialogResult = DialogResult.OK;
            ok.Enabled = canProceed;
            f.Controls.Add(cancel);
            f.Controls.Add(ok);
            t.Controls.Add(f, 0, 1);
            Controls.Add(t);
            AcceptButton = canProceed ? ok : cancel;
            CancelButton = cancel;
        }
    }
}
