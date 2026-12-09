using System;
using System.Windows.Forms;
using MigraPC.Core;
using MigraPC.UI;

namespace MigraPC
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (args.Length >= 1 && string.Equals(args[0], "--autotest", StringComparison.OrdinalIgnoreCase))
            {
                string file = args.Length >= 2 ? args[1] : "autotest.txt";
                string png = args.Length >= 4 && args[2] == "--png" ? args[3] : null;
                return AutoTest.Run(file, png);
            }

            Application.ThreadException += delegate (object s, System.Threading.ThreadExceptionEventArgs e)
            {
                MessageBox.Show("Errore imprevisto: " + e.Exception.Message + "\n\nI file gia' copiati non sono stati toccati.", AppInfo.Name,
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            };
            Settings settings = Settings.Load(Settings.DefaultPath());
            Application.Run(new MainForm(settings));
            return 0;
        }
    }
}
