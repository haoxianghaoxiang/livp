using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace LiveAlbum.Core
{
    public static class PathEx
    {
        private const string Prefix = @"\\?\";
        private const string UncPrefix = @"\\?\UNC\";

        /// <summary>
        /// Adds the \\?\ prefix so paths beyond MAX_PATH work. Local and UNC paths
        /// are handled; already-prefixed paths pass through untouched.
        /// </summary>
        public static string ToExtended(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;

            if (path.StartsWith(Prefix, StringComparison.Ordinal)) return path;

            string full = Path.GetFullPath(path);
            if (full.StartsWith(@"\\", StringComparison.Ordinal))
            {
                // \\server\share\... becomes \\?\UNC\server\share\...
                return UncPrefix + full.Substring(2);
            }
            return Prefix + full;
        }

        /// <summary>Strips the extended prefix, for display in the UI.</summary>
        public static string ToDisplay(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            if (path.StartsWith(UncPrefix, StringComparison.OrdinalIgnoreCase))
                return @"\\" + path.Substring(UncPrefix.Length);
            if (path.StartsWith(Prefix, StringComparison.Ordinal))
                return path.Substring(Prefix.Length);
            return path;
        }

        /// <summary>Stable cache folder name: MD5 of the lower-cased full path.</summary>
        public static string IdFor(string path)
        {
            string key = Path.GetFullPath(path).ToLowerInvariant();
            using var md5 = MD5.Create();
            byte[] hash = md5.ComputeHash(Encoding.UTF8.GetBytes(key));
            var sb = new StringBuilder(hash.Length * 2);
            foreach (byte b in hash) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        /// <summary>
        /// File URI for MediaElement. The extended (\?\) form is not a legal URI,
        /// so media sources use the plain full path; cache paths are always short.
        /// </summary>
        public static Uri ToMediaUri(string path)
        {
            return new Uri(Path.GetFullPath(ToDisplay(path)), UriKind.Absolute);
        }

        public static bool SamePath(string a, string b)
        {
            return string.Equals(
                Path.GetFullPath(a),
                Path.GetFullPath(b),
                StringComparison.OrdinalIgnoreCase);
        }
    }
}