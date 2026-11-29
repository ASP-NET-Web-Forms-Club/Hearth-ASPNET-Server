using System;
using System.ServiceProcess;
using System.Windows.Forms;
using HearthPortableWebServer.Manager.Services;
using HearthPortableWebServer.Manager.UI;

namespace HearthPortableWebServer.Manager
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (args != null && args.Length > 0)
            {
                string first = args[0].ToLowerInvariant();
                if (first == "--service" || first == "-service")
                {
                    ServiceBase.Run(new ManagerService());
                    return 0;
                }
                if (ManagerCli.IsCliInvocation(args))
                {
                    return ManagerCli.Execute(args);
                }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
            return 0;
        }
    }
}
