using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using MigraPC.Core;

namespace MigraPC.UI
{
    internal sealed class RunContext
    {
        public Action<ProgressInfo> Progress;
        public Action<string> Log;
        public CancelFlag Cancel;
    }

    /// <summary>Pagina di avanzamento: barra, tempo rimasto, log leggibile e pulsante Annulla.</summary>
    internal sealed class RunPage : PageBase
    {
        private readonly string _title;
        private readonly Func<RunContext, ReportData> _job;
        private readonly Label _stage = Ui.Lbl("Preparazione...", Ui.Big);
        private readonly Label _detail = Ui.Lbl("", Ui.Normal);
        private readonly ProgressBar _bar = new ProgressBar();
        private readonly TextBox _log = Ui.ReadOnlyBox(true);
        private readonly Button _cancelBtn;
        private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer();
        private readonly ConcurrentQueue<string> _lines = new ConcurrentQueue<string>();
        private readonly CancelFlag _cancel = new CancelFlag();
        private readonly Stopwatch _clock = new Stopwatch();
        private volatile ProgressInfo _last;
        private volatile bool _running;
        private int _logChars;

        public RunPage(INav nav, string title, Func<RunContext, ReportData> job) : base(nav)
        {
            _title = title;
            _job = job;
            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill; t.ColumnCount = 1; t.RowCount = 5;
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            t.Controls.Add(_stage, 0, 0);
            _bar.Dock = DockStyle.Fill; _bar.Height = 28; _bar.Minimum = 0; _bar.Maximum = 1000; _bar.Style = ProgressBarStyle.Marquee;
            _bar.MarqueeAnimationSpeed = 30; _bar.Margin = new Padding(0, 6, 0, 6);
            _bar.AccessibleName = "Avanzamento";
            t.Controls.Add(_bar, 0, 1);
            t.Controls.Add(_detail, 0, 2);
            t.Controls.Add(_log, 0, 3);
            FlowLayoutPanel f = new FlowLayoutPanel();
            f.AutoSize = true; f.Dock = DockStyle.Fill; f.FlowDirection = FlowDirection.RightToLeft;
            _cancelBtn = Ui.Btn("Annulla", false, OnCancel);
            f.Controls.Add(_cancelBtn);
            t.Controls.Add(f, 0, 4);
            Controls.Add(t);
            _timer.Interval = 250;
            _timer.Tick += delegate { Refresh2(); };
        }

        public override string PageTitle { get { return _title; } }

        public override bool CanLeave() { return !_running; }

        public override void OnShown()
        {
            if (Ui.AutoTest) return;
            Nav.Busy = true;
            _running = true;
            _clock.Start();
            _timer.Start();
            RunContext c = new RunContext();
            c.Cancel = _cancel;
            c.Progress = delegate (ProgressInfo p) { _last = p; };
            c.Log = delegate (string s) { _lines.Enqueue(DateTime.Now.ToString("HH:mm:ss") + "  " + s); };
            ReportData report = null;
            Ui.Bg(this, delegate { report = _job(c); }, delegate (Exception e)
            {
                _running = false;
                _timer.Stop();
                Refresh2();
                Nav.Busy = false;
                if (IsDisposed) return;
                if (e != null)
                {
                    _stage.Text = "Non e' stato possibile continuare";
                    _stage.ForeColor = Ui.Bad;
                    _bar.Style = ProgressBarStyle.Continuous; _bar.Value = 0;
                    _detail.Text = e.Message;
                    _cancelBtn.Text = "Torna alla home";
                    _cancelBtn.Click -= OnCancel;
                    _cancelBtn.Click += delegate { Nav.Home(); };
                    return;
                }
                Nav.Go(new ReportPage(Nav, report));
            });
        }

        private void OnCancel(object sender, EventArgs e)
        {
            if (!_running) return;
            if (!Ui.Ask(this, "Vuoi fermare la copia?\nI file gia' copiati restano dove sono; l'ultimo file in corso potrebbe essere incompleto.")) return;
            _cancel.Cancel();
            _cancelBtn.Enabled = false;
            _stage.Text = "Sto fermando la copia...";
        }

        private void Refresh2()
        {
            string line;
            StringBuilder sb = new StringBuilder();
            while (_lines.TryDequeue(out line)) sb.AppendLine(line);
            if (sb.Length > 0)
            {
                if (_logChars > 200000) { _log.Clear(); _logChars = 0; }
                _log.AppendText(sb.ToString());
                _logChars += sb.Length;
            }
            ProgressInfo p = _last;
            if (p == null || _cancel.IsCancelled) return;
            _stage.Text = p.Stage.Length > 90 ? p.Stage.Substring(0, 87) + "..." : p.Stage;
            if (p.TotalBytes > 0)
            {
                if (_bar.Style != ProgressBarStyle.Continuous) _bar.Style = ProgressBarStyle.Continuous;
                double frac = Math.Min(1.0, (double)p.DoneBytes / p.TotalBytes);
                _bar.Value = (int)(frac * 1000);
                string d = Util.FormatBytes(p.DoneBytes) + " di " + Util.FormatBytes(p.TotalBytes) + " (" + (int)(frac * 100) + "%)";
                if (p.ItemCount > 0) d += "   -   voce " + p.ItemIndex + " di " + p.ItemCount;
                double secs = _clock.Elapsed.TotalSeconds;
                if (secs > 5 && p.DoneBytes > 0)
                {
                    double speed = p.DoneBytes / secs;
                    d += "   -   " + Util.FormatBytes((long)speed) + "/s   -   rimane " + Util.FormatDuration((p.TotalBytes - p.DoneBytes) / speed);
                }
                _detail.Text = d;
            }
            else if (_bar.Style != ProgressBarStyle.Marquee) _bar.Style = ProgressBarStyle.Marquee;
        }
    }
}
