using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Emby.Xtream.Plugin.Service
{
    public sealed class PendingOrphanGroup
    {
        public string Library { get; set; }
        public List<string> Paths { get; set; }
    }

    internal static class OrphanReview
    {
        private static (string Library, string Folder)[] GetRoots(PluginConfiguration config) => new[]
        {
            ("Movies", StrmSyncService.GetMovieRootFolderName(config)),
            ("Documentaries", StrmSyncService.GetDocumentaryRootFolderName(config)),
            ("TV Shows", StrmSyncService.GetSeriesRootFolderName(config)),
            ("Docu Series", StrmSyncService.GetDocuSeriesRootFolderName(config)),
        };

        internal static List<PendingOrphanGroup> Group(PluginConfiguration config, IEnumerable<string> paths)
        {
            var root = config.StrmLibraryPath ?? string.Empty;
            var roots = GetRoots(config)
                .Select(entry => (entry.Library, Full: FullPath(root, entry.Folder)))
                .Where(entry => entry.Full != null)
                .Select(entry => (entry.Library, Prefix: entry.Full.TrimEnd(
                    Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar))
                .OrderByDescending(entry => entry.Prefix.Length)
                .ToArray();
            var comparison = Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            return paths.GroupBy(path =>
            {
                var full = FullPath(root, path);
                var library = "Unrecognized library";
                var longest = 0;
                foreach (var entry in roots)
                {
                    if (entry.Prefix.Length < longest) break;
                    if (full == null || !full.StartsWith(entry.Prefix, comparison)) continue;
                    if (longest == entry.Prefix.Length) return "Unrecognized library";
                    longest = entry.Prefix.Length;
                    library = entry.Library;
                }
                return library;
            }).OrderBy(group => group.Key, StringComparer.Ordinal).Select(group => new PendingOrphanGroup
            {
                Library = group.Key,
                Paths = group.OrderBy(path => path, StringComparer.Ordinal).ToList(),
            }).ToList();
        }

        internal static string Token(PluginConfiguration config, IEnumerable<string> paths)
        {
            var snapshot = JsonSerializer.Serialize(new
            {
                config.StrmLibraryPath,
                Roots = GetRoots(config).Select(entry => entry.Folder),
                Paths = paths.OrderBy(path => path, StringComparer.Ordinal),
            });
            using (var sha256 = SHA256.Create())
            {
                return Convert.ToBase64String(sha256.ComputeHash(Encoding.UTF8.GetBytes(snapshot)));
            }
        }

        private static string FullPath(string root, string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            try { return Path.GetFullPath(Path.Combine(root, path)); }
            catch (ArgumentException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (IOException) { return null; }
        }
    }
}
