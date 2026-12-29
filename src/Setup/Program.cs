using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;
using System.Windows;

[assembly: AssemblyTitle("Locus Setup")]
[assembly: AssemblyProduct("Locus")]
[assembly: AssemblyVersion("0.1.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8")]

namespace Locus.Setup
{
    static class Program
    {
        [STAThread]
        static int Main()
        {
            var installer = Installer.ForThisComputer();
            var self = Assembly.GetExecutingAssembly().Location;
            try
            {
                return string.Equals(self, installer.UninstallerPath, StringComparison.OrdinalIgnoreCase)
                    ? Uninstall(installer) : Install(installer, self);
            }
            catch (Exception e)
            {
                if (!(e is IOException || e is UnauthorizedAccessException || e is SecurityException || e is COMException)) throw;
                MessageBox.Show("Setup couldn't finish.\n\n" + e.Message, "Locus Setup", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
        }

        private static int Install(Installer installer, string self)
        {
            var isUpdate = installer.IsInstalled;
            var question = isUpdate ? "Update Locus? It closes for a moment if it is open. Your tasks and settings stay."
                : "Install Locus?\n\nIt goes in " + installer.Folder + " and the Start menu.";
            if (!Confirm(question) || !Close(installer)) return 1;

            using (var app = Assembly.GetExecutingAssembly().GetManifestResourceStream("Locus.exe")) installer.Install(app, self);

            if (MessageBox.Show((isUpdate ? "Locus is updated." : "Locus is installed. You can find it in the Start menu.") + "\n\nOpen it now?",
                "Locus Setup", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return 0;
            // Explorer starts it as the normal user. From here it would run as administrator.
            var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            using (Process.Start(explorer, "\"" + installer.AppPath + "\"")) { }
            return 0;
        }

        private static int Uninstall(Installer installer)
        {
            if (!Confirm("Uninstall Locus?\n\nYour tasks and settings stay on this computer.") || !Close(installer)) return 1;
            installer.Uninstall();
            MessageBox.Show("Locus is uninstalled.\n\nYour tasks are still in %APPDATA%\\Locus. Delete that folder if you don't need them any more.", "Locus Setup");
            installer.DeleteUninstaller();
            return 0;
        }

        private static bool Confirm(string question)
        {
            return MessageBox.Show(question, "Locus Setup", MessageBoxButton.OKCancel) == MessageBoxResult.OK;
        }

        private static bool Close(Installer installer)
        {
            if (installer.CloseApp()) return true;
            MessageBox.Show("Locus is still running. Right-click its icon next to the clock, choose Quit, and start this again.", "Locus Setup");
            return false;
        }
    }
}
