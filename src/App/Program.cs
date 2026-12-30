using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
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
        /// <summary>File types that can run code but that Windows doesn't list as dangerous.</summary>
        private static readonly string[] MoreProgramTypes = { ".py", ".pyw", ".jar", ".application", ".settingcontent-ms" };

        /// <summary>Options for development: --data FOLDER and --theme light|dark. Windows starts Locus with --tray.</summary>
        [STAThread]
        static int Main(string[] args)
        {
            var folder = Path.GetFullPath(Option(args, "--data") ?? Store.DefaultFolder);

            // Two copies would overwrite each other's tasks, so a second start only opens the first one's board.
            bool isFirst;
            var openSignal = new EventWaitHandle(false, EventResetMode.AutoReset,
                @"Local\Locus:" + folder.ToLowerInvariant().Replace('\\', '/').TrimEnd('/'), out isFirst);
            if (!isFirst)
            {
                Native.AllowSetForegroundWindow(-1);
                openSignal.Set();
                return 0;
            }

            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources.MergedDictionaries.Add((ResourceDictionary)LoadXaml("Styles.xaml"));
            app.DispatcherUnhandledException += OnUnhandledException;

            var store = new Store(folder);
            LoadResult loaded;
            Preferences preferences;
            TimeLog log;
            try
            {
                preferences = new Preferences(folder, Option(args, "--theme"));
                preferences.ApplyTheme();
                loaded = store.Load();
                log = new TimeLog(store);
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
                        ? "Locus opened the newest good backup instead, so your last changes can be missing."
                        : "There was no usable backup, so Locus started empty.")
                    + "\n\nThe damaged file is here:\n" + loaded.DamagedFile, "Locus");

            var workspace = new Workspace(loaded.Document);
            var images = new ImageStore(folder);
            try { store.DeleteUnusedImages(); }
            catch (Exception e) { if (!IsFileProblem(e)) throw; } // Only a clean-up. The next start tries again.
            workspace.Changed += (s, e) => Save(store, workspace);
            var tracker = new Tracker(log, workspace);
            var alarmClock = new AlarmClock(preferences);

            // The board needs the GPU to scroll smoothly. In the tray, going without it saves memory.
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            MainWindow board = null;
            Action openBoard = () =>
            {
                if (board == null)
                {
                    // Closing the board leaves Locus running in the tray.
                    RenderOptions.ProcessRenderMode = RenderMode.Default;
                    board = new MainWindow(workspace, preferences, images, tracker, alarmClock);
                    board.Window.Closed += (s, e) =>
                    {
                        board = null;
                        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
                        app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(FreeMemory));
                    };
                    board.Window.Show();
                }
                if (board.Window.WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(board.Window);
                board.Window.Activate();
            };

            var capture = new CaptureWindow(workspace, images);
            Action openCountdown = () => { openBoard(); board.ShowCountdown(); };
            using (store)
            using (var background = new Background(openBoard, capture.Toggle, app.Shutdown, preferences, tracker))
            using (var widget = new TaskbarWidget(tracker, alarmClock, workspace, preferences, background.OpenMenu)
            {
                OpenCountdown = openCountdown,
                OpenHistory = openRunning => { openBoard(); board.ShowHistory(openRunning); }
            })
            using (new IdleQuestion(tracker, preferences))
            using (alarmClock)
            using (new AlarmMessage(alarmClock))
            {
                background.OpenCountdown = openCountdown;
                background.TaskbarCreated = widget.Reopen;
                ThreadPool.RegisterWaitForSingleObject(openSignal,
                    (state, timedOut) => app.Dispatcher.BeginInvoke(openBoard), null, Timeout.Infinite, false);
                SystemEvents.UserPreferenceChanged += (s, e) =>
                {
                    if (e.Category == UserPreferenceCategory.General) app.Dispatcher.BeginInvoke(new Action(preferences.ApplyTheme));
                };
                if (!args.Contains(Preferences.TrayOption)) openBoard();
                alarmClock.Resume();
                var result = app.Run();
                tracker.Quit();
                return result;
            }
        }

        private static bool isShowingProblem;

        /// <summary>The time is read from the database whenever it is shown. When another program keeps it busy, Locus goes on.</summary>
        private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            if (!(e.Exception is DatabaseException)) return;
            e.Handled = true;
            if (isShowingProblem) return; // One message is enough.
            isShowingProblem = true;
            MessageBox.Show("Locus couldn't read your time.\n\n" + e.Exception.Message, "Locus");
            isShowingProblem = false;
        }

        /// <summary>Locus may sit in the tray for hours, so give back what the board used right away.</summary>
        private static void FreeMemory()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers(); // Pictures and fonts are released here.
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect();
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

        internal static bool IsFileProblem(Exception e)
        {
            return e is IOException || e is UnauthorizedAccessException;
        }

        /// <summary>Opens a web address, folder or file with the app that Windows uses for it. Asks before it runs a program.</summary>
        internal static void OpenOutside(string target)
        {
            var isWeb = target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || target.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            if (!isWeb && !Directory.Exists(target))
            {
                // Without this check, Windows would look for a program with almost the same name.
                if (!File.Exists(target))
                {
                    MessageBox.Show("Locus couldn't find this.\n\n" + target, "Locus");
                    return;
                }
                if (CanRunCode(target) && MessageBox.Show("This file can run a program. Open it only if you trust it.\n\n" + target,
                    "Locus", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
            }
            try { using (Process.Start(target)) { } }
            catch (Exception e)
            {
                if (!(e is Win32Exception) && !IsFileProblem(e)) throw;
                MessageBox.Show("Windows couldn't open this.\n\n" + target + "\n\n" + e.Message, "Locus");
            }
        }

        internal static bool CanRunCode(string file)
        {
            var name = file.Substring(file.LastIndexOfAny(new[] { '/', '\\' }) + 1).TrimEnd(' ', '.'); // Windows ignores these at the end.
            var dot = name.LastIndexOf('.');
            if (dot < 0) return true; // Windows may add ".exe" by itself.
            var type = name.Substring(dot).ToLowerInvariant();
            return MoreProgramTypes.Contains(type) || Native.AssocIsDangerous(type);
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
    }
}
