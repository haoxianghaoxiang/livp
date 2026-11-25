using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace LiveAlbum.Core
{
    /// <summary>
    /// Minimal INI reader/writer. Hand-rolled on purpose: XmlSerializer builds a
    /// temporary assembly on first use, which shows up in the startup budget.
    /// </summary>
    public static class IniFile
    {
        public static Dictionary<string, string> Load(string path)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(PathEx.ToExtended(path))) return map;

            try
            {
                foreach (string raw in File.ReadAllLines(PathEx.ToExtended(path), Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;

                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;

                    string key = line.Substring(0, eq).Trim();
                    string value = line.Substring(eq + 1).Trim();
                    if (key.Length > 0) map[key] = value;
                }
            }
            catch (IOException)
            {
                // A damaged config falls back to defaults; never block startup.
            }
            catch (UnauthorizedAccessException)
            {
            }

            return map;
        }

        public static void Save(string path, IEnumerable<KeyValuePair<string, string>> values)
        {
            string extended = PathEx.ToExtended(path);
            string? dir = Path.GetDirectoryName(extended);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            var sb = new StringBuilder();
            foreach (var pair in values)
            {
                string value = pair.Value ?? string.Empty;
                // Keep it one line; the reader has no continuation support.
                value = value.Replace("\r", string.Empty).Replace("\n", string.Empty);
                sb.Append(pair.Key).Append('=').Append(value).Append("\r\n");
            }

            string tmp = extended + ".tmp";
            File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
            AtomicFile.Replace(tmp, extended);
        }

        public static string Get(this Dictionary<string, string> map, string key, string fallback)
            => map.TryGetValue(key, out string? v) && v.Length > 0 ? v : fallback;

        public static bool GetBool(this Dictionary<string, string> map, string key, bool fallback)
            => map.TryGetValue(key, out string? v) ? v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase) : fallback;

        public static int GetInt(this Dictionary<string, string> map, string key, int fallback)
            => map.TryGetValue(key, out string? v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : fallback;

        public static long GetLong(this Dictionary<string, string> map, string key, long fallback)
            => map.TryGetValue(key, out string? v) && long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out long n) ? n : fallback;

        public static double GetDouble(this Dictionary<string, string> map, string key, double fallback)
            => map.TryGetValue(key, out string? v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : fallback;

        public static T GetEnum<T>(this Dictionary<string, string> map, string key, T fallback)
            where T : struct
        {
            if (!map.TryGetValue(key, out string? v)) return fallback;
            return Enum.TryParse(v, ignoreCase: true, out T parsed) ? parsed : fallback;
        }

        public static string EnumText<T>(T value) where T : struct => value.ToString().ToLowerInvariant();
    }

    /// <summary>Write to a temp file and swap it in, so a crash never leaves a half file.</summary>
    public static class AtomicFile
    {
        public static void Replace(string tempPath, string targetPath)
        {
            if (File.Exists(PathEx.ToExtended(targetPath)))
            {
                // File.Replace keeps a backup and is atomic on NTFS. It throws when
                // the target is open in another process (an Explorer thumbnail
                // handler, another instance); fall back to a plain overwrite.
                try
                {
                    File.Replace(PathEx.ToExtended(tempPath), PathEx.ToExtended(targetPath), null);
                }
                catch (IOException)
                {
                    File.Delete(PathEx.ToExtended(targetPath));
                    File.Move(PathEx.ToExtended(tempPath), PathEx.ToExtended(targetPath));
                }
                catch (UnauthorizedAccessException)
                {
                    File.Delete(PathEx.ToExtended(targetPath));
                    File.Move(PathEx.ToExtended(tempPath), PathEx.ToExtended(targetPath));
                }
            }
            else
            {
                File.Move(PathEx.ToExtended(tempPath), PathEx.ToExtended(targetPath));
            }
        }

        public static void WriteBytes(string targetPath, Action<Stream> writer)
        {
            string extended = PathEx.ToExtended(targetPath);
            string? dir = Path.GetDirectoryName(extended);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            string tmp = extended + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 81920))
            {
                writer(fs);
            }
            Replace(tmp, extended);
        }
    }
}