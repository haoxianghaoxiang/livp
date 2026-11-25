using System;
using System.IO;
using System.Text;

namespace LiveAlbum.Core
{
    /// <summary>
    /// Append-only log at %LOCALAPPDATA%\LiveAlbum\logs\app.log.
    /// Privacy rule: never write the full photo path — only the file name.
    /// Logging can be switched off from settings and takes effect immediately.
    /// </summary>
    public sealed class Logger
    {
        private static readonly object Gate = new object();
        private static Logger? _current;

        private readonly string _path;

        private Logger(string path)
        {
            _path = path;
        }

        public static Logger Current => _current ??= new Logger(DefaultPath());

        public static void Initialize(string path, bool enabled)
        {
            _current = new Logger(path);
            _current.Enabled = enabled;
        }

        public bool Enabled { get; set; } = true;

        public static string DefaultPath()
            => Path.Combine(AppPaths.DataFolder, "logs", "app.log");

        public void Info(string message) => Write("INFO", message);
        public void Warn(string message) => Write("WARN", message);

        public void Error(string message, Exception? ex = null)
        {
            Write("ERROR", ex == null ? message : message + " | " + ex.GetType().Name + ": " + ex.Message);
        }

        private void Write(string level, string message)
        {
            if (!Enabled) return;

            try
            {
                lock (Gate)
                {
                    string? dir = Path.GetDirectoryName(_path);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                    // Keep the log bounded: rotate at 4MB.
                    var fi = new FileInfo(_path);
                    if (fi.Exists && fi.Length > 4 * 1024 * 1024)
                    {
                        if (File.Exists(_path + ".1")) File.Delete(_path + ".1");
                        File.Move(_path, _path + ".1");
                    }

                    string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")
                                  + " [" + level + "] " + message + "\r\n";
                    File.AppendAllText(_path, line, new UTF8Encoding(false));
                }
            }
            catch
            {
                // A failing log must never take the app down.
            }
        }

        /// <summary>Logs a path safely: only the file name, never the folder.</summary>
        public static string SafeName(string path)
        {
            try { return Path.GetFileName(path); }
            catch { return "(invalid path)"; }
        }
    }

    /// <summary>Fixed application folders. Cache and config never live next to the photos.</summary>
    public static class AppPaths
    {
        public static string DataFolder =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LiveAlbum");

        public static string ConfigFile => Path.Combine(DataFolder, "config.ini");
        public static string LogFolder => Path.Combine(DataFolder, "logs");
        public static string CacheFolder => Path.Combine(DataFolder, "cache");

        public static string CacheFolderFor(string id) => Path.Combine(CacheFolder, id);
        public static string WorkFolderFor(string id) => Path.Combine(CacheFolder, id, "work");

        public static void EnsureFolders()
        {
            Directory.CreateDirectory(DataFolder);
            Directory.CreateDirectory(LogFolder);
            Directory.CreateDirectory(CacheFolder);
        }

        /// <summary>Folder holding the running exe, used to find ffmpeg.exe.</summary>
        public static string AppFolder =>
            Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location)
            ?? AppDomain.CurrentDomain.BaseDirectory;
    }
}