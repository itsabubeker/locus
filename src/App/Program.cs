using System;
using System.IO;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using Locus.Core;
using Microsoft.Win32;

[assembly: AssemblyTitle("Locus")]
[assembly: AssemblyProduct("Locus")]
[assembly: AssemblyVersion("0.1.0.0")]
// Without this, .NET runs the app with .NET 4.0 behaviour, including blurry scaling between monitors.
[assembly: TargetFramework(".NETFramework,Version=v4.8")]

namespace Locus.App
{
    static class Program
    {
        /// <summary>Options for development: --data FOLDER and --theme light|dark.</summary>
        [STAThread]
        static int Main(string[] args)
        {
            var folder = Path.GetFullPath(Option(args, "--data") ?? Store.DefaultFolder);

            // Two copies would overwrite each other's tasks, so a second start only opens the first one's board.
            bool isFirst;
            var openSignal = new EventWaitHandle(false, EventResetMode.AutoReset,
                @"Local\Locus:" + folder.ToLowerInvariant().Replace('\\', '/'), out isFirst);
            if (!isFirst)
            {
                Native.AllowSetForegroundWindow(-1);
                openSignal.Set();
                return 0;
            }

            // Needs less memory than GPU rendering and opens the first window faster.
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var theme = Option(args, "--theme") ?? (SystemUsesLightTheme() ? "light" : "dark");
            app.Resources.MergedDictionaries.Add((ResourceDictionary)LoadXaml(theme == "light" ? "Light.xaml" : "Dark.xaml"));
            app.Resources.MergedDictionaries.Add((ResourceDictionary)LoadXaml("Styles.xaml"));
            app.Resources.MergedDictionaries.Add((ResourceDictionary)LoadXaml("Logo.xaml"));

            var store = new Store(folder);
            LoadResult loaded;
            try
            {
                loaded = store.Load();
            }
            catch (Exception e)
            {
                if (!IsFileProblem(e) && !(e is NotSupportedException)) throw;
                MessageBox.Show("Locus couldn't open your tasks.\n\n" + e.Message, "Locus");
                return 1;
            }

            if (loaded.DamagedFile != null)
                MessageBox.Show(
                    "Your task file was damaged. " + (loaded.FromBackup
                        ? "Locus opened the last backup instead."
                        : "There was no usable backup, so Locus started empty.")
                    + "\n\nThe damaged file is here:\n" + loaded.DamagedFile, "Locus");

            var workspace = new Workspace(loaded.Document);
            workspace.Changed += (s, e) => Save(store, workspace);

            Window board = null;
            Action openBoard = () =>
            {
                if (board == null)
                {
                    // Closing the board leaves Locus running in the tray.
                    board = MainWindow.Create(workspace);
                    board.Closed += (s, e) => board = null;
                    board.Show();
                }
                if (board.WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(board);
                board.Activate();
            };

            var capture = new CaptureWindow(workspace);
            using (new Background(openBoard, capture.Toggle, app.Shutdown))
            {
                ThreadPool.RegisterWaitForSingleObject(openSignal,
                    (state, timedOut) => app.Dispatcher.BeginInvoke(openBoard), null, Timeout.Infinite, false);
                openBoard();
                return app.Run();
            }
        }

        private static void Save(Store store, Workspace workspace)
        {
            try { store.Save(workspace.Document); }
            catch (Exception e)
            {
                if (!IsFileProblem(e)) throw;
                MessageBox.Show(
                    "Locus couldn't save your last change. It will try again with your next change, "
                    + "so keep Locus open until then.\n\n" + e.Message, "Locus");
            }
        }

        private static bool IsFileProblem(Exception e)
        {
            return e is IOException || e is UnauthorizedAccessException;
        }

        /// <summary>Loads a XAML file that the build script embedded in the exe.</summary>
        internal static object LoadXaml(string name)
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                return XamlReader.Load(stream);
        }

        private static string Option(string[] args, string name)
        {
            var index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }

        private static bool SystemUsesLightTheme()
        {
            const string key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
            return !0.Equals(Registry.GetValue(key, "AppsUseLightTheme", 1));
        }
    }
}
