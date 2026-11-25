using System;
using System.Windows;
using System.Windows.Threading;
using LiveAlbum.Core;
using LiveAlbum.Interop;
using LiveAlbum.UI;

namespace LiveAlbum
{
    public sealed class App : Application
    {
        private SingleInstance? _instance;
        private SettingsStore? _store;
        private AppSettings? _settings;
        private MainWindow? _window;

        /// <summary>Command line after the exe name: folder, .livp, --folder, --verbose.</summary>
        public static string[] StartupArgs = Array.Empty<string>();

        [STAThread]
        public static void Main(string[] args)
        {
            StartupArgs = args ?? Array.Empty<string>();

            var app = new App();
            app.InitializeComponent();
            app.Run();
        }

        private void InitializeComponent()
        {
            Startup += OnStartup;
            Exit += OnExit;
        }

        private void OnStartup(object sender, StartupEventArgs e)
        {
            DispatcherUnhandledException += OnDispatcherException;
            AppDomain.CurrentDomain.UnhandledException += OnDomainException;

            _instance = SingleInstance.Acquire();

            AppPaths.EnsureFolders();
            _store = new SettingsStore(AppPaths.ConfigFile);
            _settings = _store.Load();
            Logger.Initialize(Logger.DefaultPath(), _settings.LoggingEnabled);
            Logger.Current.Info("启动");

            string? cliFolder = null;
            string? cliFile = null;
            ParseArgs(StartupArgs, out cliFolder, out cliFile);

            if (!_instance.IsPrimary)
            {
                // Hand the path over to the running copy and leave.
                string forward = cliFile ?? cliFolder ?? string.Empty;
                SingleInstance.TryForward(forward);
                Shutdown(0);
                return;
            }

            ThemeManager.Apply(_settings.Theme);
            ThemeManager.StartWatching();
            ScrollBarTheme.Install();

            _instance.StartListening();
            _instance.ArgumentReceived += OnForwardedArgument;

            _window = new MainWindow(_store, _settings)
            {
                InitialFolder = cliFolder,
                InitialFile = cliFile,
            };
            _window.Show();

            if (_settings.WindowMaximized) _window.WindowState = WindowState.Maximized;

            AppPathsExtensions.TryCleanup();
        }

        private static void ParseArgs(string[] args, out string? folder, out string? file)
        {
            folder = null;
            file = null;

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (arg.StartsWith("--", StringComparison.Ordinal))
                {
                    if (arg == "--folder" && i + 1 < args.Length) folder = args[++i];
                    // --verbose only raises log verbosity, handled inside Logger.
                    continue;
                }

                if (System.IO.Directory.Exists(PathEx.ToExtended(arg))) folder = arg;
                else if (System.IO.File.Exists(PathEx.ToExtended(arg))) file = arg;
            }
        }

        private void OnForwardedArgument(string argument)
        {
            if (_window == null || string.IsNullOrEmpty(argument)) return;

            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_window.WindowState == WindowState.Minimized)
                    _window.WindowState = WindowState.Normal;

                _window.Activate();
                _window.Topmost = true;
                _window.Topmost = false;

                if (System.IO.Directory.Exists(PathEx.ToExtended(argument)))
                {
                    // A bare folder switches the library.
                    typeof(MainWindow)
                        .GetMethod("OnFolderSelected", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                        ?.Invoke(_window, new object?[] { argument });
                }
                else
                {
                    _window.OpenFile(argument);
                }
            }));
        }

        private void OnDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            Logger.Current.Error("界面线程异常", e.Exception);
            // Keep going: a single bad file must not close the app.
            e.Handled = true;
        }

        private void OnDomainException(object? sender, UnhandledExceptionEventArgs e)
        {
            Logger.Current.Error("未处理异常", e.ExceptionObject as Exception);
        }

        private void OnExit(object sender, ExitEventArgs e)
        {
            ThemeManager.StopWatching();
            _instance?.Dispose();
            Logger.Current.Info("退出");
        }
    }

    public static class AppPathsExtensions
    {
        /// <summary>Startup hygiene: stale temp files and abandoned work folders.</summary>
        public static void TryCleanup()
        {
            try
            {
                CacheStore.Default.CleanupStale();
            }
            catch (Exception ex)
            {
                Logger.Current.Warn("缓存清理失败: " + ex.Message);
            }
        }
    }
}