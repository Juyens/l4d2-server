using System;
using System.Net;
using System.Threading;
using System.Windows.Forms;

namespace L4D2Launcher
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string id = "L4D2Launcher_" + Paths.Root.ToLowerInvariant().Replace('\\', '_');
            bool isFirst;
            using (new Mutex(true, id, out isFirst))
            {
                if (!isFirst)
                {
                    MessageBox.Show("The launcher is already open.", "L4D2 Server");
                    return;
                }
                bool autoStart = Array.IndexOf(args, "--start") >= 0;
                Application.Run(new MainForm(autoStart));
            }
        }
    }
}
