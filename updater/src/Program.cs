using System;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("Juna Updater")]
[assembly: System.Reflection.AssemblyProduct("Juna Updater")]
[assembly: System.Reflection.AssemblyDescription("Backs up, updates and restores the firmware of a Yuna module")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]

namespace JunaUpdater
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length == 2 && args[0] == "--install-driver")      // started by the program itself, with permission
            {
                try { Usb.InstallDriver(args[1]); return 0; }
                catch (Exception e) { MessageBox.Show(e.Message, "Juna Updater", MessageBoxButtons.OK, MessageBoxIcon.Error); return 1; }
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (!Environment.Is64BitProcess) { MessageBox.Show("Juna Updater needs a 64-bit version of Windows 10 or 11.", "Juna Updater"); return 1; }
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e) { MessageBox.Show("Something unexpected went wrong: " + e.Exception.Message, "Juna Updater", MessageBoxButtons.OK, MessageBoxIcon.Error); };
            bool first;
            using (var only = new Mutex(true, "Local\\JunaUpdater", out first))
            {
                if (!first) { MessageBox.Show("Juna Updater is already open.", "Juna Updater"); return 0; }
                Application.Run(new MainForm());
            }
            return 0;
        }
    }
}
