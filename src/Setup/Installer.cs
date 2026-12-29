using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace Locus.Setup
{
    /// <summary>
    /// Puts Locus in a folder, the Start menu and the list of installed apps, and takes it out again.
    /// Tasks and settings are somewhere else, and stay as they are.
    /// </summary>
    public sealed class Installer
    {
        private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Locus";
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const int WM_CLOSE = 0x10;

        private readonly string folder;
        private readonly string shortcut;
        private readonly RegistryKey root;

        public Installer(string folder, string startMenu, RegistryKey root)
        {
            this.folder = folder;
            this.root = root;
            shortcut = Path.Combine(startMenu, "Locus.lnk");
        }

        /// <summary>For all users, because only administrators can change files in Program Files.</summary>
        public static Installer ForThisComputer()
        {
            return new Installer(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Locus"),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), Registry.LocalMachine);
        }

        public string Folder { get { return folder; } }
        public string AppPath { get { return Path.Combine(folder, "Locus.exe"); } }

        /// <summary>A copy of the setup program. Started from here, it uninstalls.</summary>
        public string UninstallerPath { get { return Path.Combine(folder, "Uninstall.exe"); } }

        public bool IsInstalled { get { return File.Exists(AppPath); } }

        /// <summary>Installs Locus, or updates it. Close it first.</summary>
        public void Install(Stream app, string setupFile)
        {
            Directory.CreateDirectory(folder);
            Retry(() =>
            {
                app.Position = 0;
                using (var file = File.Create(AppPath)) app.CopyTo(file);
            });
            Retry(() => File.Copy(setupFile, UninstallerPath, true));

            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            var link = shell.CreateShortcut(shortcut);
            link.TargetPath = AppPath;
            link.WorkingDirectory = folder;
            link.Save();

            using (var key = root.CreateSubKey(UninstallKey))
            {
                key.SetValue("DisplayName", "Locus");
                key.SetValue("DisplayVersion", FileVersionInfo.GetVersionInfo(AppPath).FileVersion ?? "");
                key.SetValue("DisplayIcon", AppPath);
                key.SetValue("InstallLocation", folder);
                key.SetValue("UninstallString", "\"" + UninstallerPath + "\"");
                key.SetValue("EstimatedSize", (int)((new FileInfo(AppPath).Length + new FileInfo(UninstallerPath).Length) / 1024));
                key.SetValue("NoModify", 1);
                key.SetValue("NoRepair", 1);
            }
        }

        /// <summary>Removes everything except the running uninstaller. <see cref="DeleteUninstaller"/> does the rest.</summary>
        public void Uninstall()
        {
            Retry(() => File.Delete(AppPath)); // First: when this fails, Locus stays in the list of apps to try again.
            File.Delete(shortcut);
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey, true))
            {
                var command = key == null ? null : key.GetValue("Locus") as string;
                if (command != null && command.StartsWith("\"" + AppPath + "\"", StringComparison.OrdinalIgnoreCase)) key.DeleteValue("Locus");
            }
            root.DeleteSubKeyTree(UninstallKey, false);
        }

        /// <summary>A program can't delete itself, so Windows does it a moment after this one ends. Other files in the folder stay.</summary>
        public void DeleteUninstaller()
        {
            var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
            Process.Start(new ProcessStartInfo(Path.Combine(system, "cmd.exe"),
                "/d /c ping -n 3 127.0.0.1 >nul & del /q \"" + UninstallerPath + "\" & rd \"" + folder + "\"")
            {
                WorkingDirectory = system, UseShellExecute = false, CreateNoWindow = true
            }).Dispose();
        }

        /// <summary>Asks the installed Locus to quit, which also saves open changes. Returns false when it keeps running.</summary>
        public bool CloseApp()
        {
            foreach (var process in Process.GetProcessesByName("Locus"))
                using (process)
                {
                    if (!IsInstalledApp(process)) continue;
                    AskToQuit(process.Id);
                    if (!process.WaitForExit(10000)) return false;
                }
            return true;
        }

        private bool IsInstalledApp(Process process)
        {
            try { return string.Equals(process.MainModule.FileName, AppPath, StringComparison.OrdinalIgnoreCase); }
            catch (InvalidOperationException) { return false; } // It just ended.
            catch (System.ComponentModel.Win32Exception) { return false; }
        }

        /// <summary>The window with this name is there even when Locus is only in the tray. See Background.cs.</summary>
        private static void AskToQuit(int processId)
        {
            for (var window = IntPtr.Zero; (window = FindWindowEx(IntPtr.Zero, window, null, "Locus background")) != IntPtr.Zero;)
            {
                int owner;
                GetWindowThreadProcessId(window, out owner);
                if (owner == processId) PostMessage(window, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            }
        }

        /// <summary>Windows and antivirus tools can hold a program for a moment after it ends.</summary>
        private static void Retry(Action action)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    action();
                    return;
                }
                catch (Exception e)
                {
                    if (attempt == 5 || !(e is IOException || e is UnauthorizedAccessException)) throw;
                    Thread.Sleep(100 * attempt);
                }
            }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string type, string name);

        [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(IntPtr window, out int processId);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    }
}
