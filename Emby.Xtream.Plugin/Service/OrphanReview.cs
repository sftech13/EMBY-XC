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
        internal static readonly StringComparer PathComparer = Path.DirectorySeparatorChar == '\\'
            ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        private static readonly StringComparison PathComparison = Path.DirectorySeparatorChar == '\\'
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        internal sealed class Location
        {
            internal string Library { get; set; }
            internal string Root { get; set; }
            internal string FullPath { get; set; }
        }

        private static (string Library, string Folder)[] GetRoots(PluginConfiguration config) => new[]
        {
            ("Movies", StrmSyncService.GetMovieRootFolderName(config)),
            ("Documentaries", StrmSyncService.GetDocumentaryRootFolderName(config)),
            ("TV Shows", StrmSyncService.GetSeriesRootFolderName(config)),
            ("Docu Series", StrmSyncService.GetDocuSeriesRootFolderName(config)),
        };

        internal static List<PendingOrphanGroup> Group(PluginConfiguration config, IEnumerable<string> paths)
        {
            return paths.GroupBy(path => Resolve(config, path, forDeletion: false)?.Library ?? "Unrecognized library")
                .OrderBy(group => group.Key, StringComparer.Ordinal).Select(group => new PendingOrphanGroup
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

        internal static Location Resolve(PluginConfiguration config, string path, bool forDeletion)
        {
            var fullPath = ResolveFullPath(config.StrmLibraryPath, path);
            if (fullPath == null) return null;
            Location location = null;
            var matchedLength = -1;
            foreach (var entry in GetRoots(config))
            {
                var root = ResolveFullPath(config.StrmLibraryPath, entry.Folder);
                if (root == null || !IsUnderRoot(fullPath, root)) continue;
                var length = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Length;
                // Display the most specific library; never delete when two libraries claim the path.
                if (forDeletion && matchedLength >= 0) return null;
                if (length < matchedLength) continue;
                if (length == matchedLength)
                {
                    location = null;
                    continue;
                }
                matchedLength = length;
                location = new Location { Library = entry.Library, Root = root, FullPath = fullPath };
            }
            return location;
        }

        internal static string ResolveFullPath(string root, string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            try
            {
                if (Path.IsPathRooted(path)) return Path.GetFullPath(path);
                if (string.IsNullOrWhiteSpace(root) || !Path.IsPathRooted(root)) return null;
                var full = Path.GetFullPath(Path.Combine(root, path));
                return IsUnderRoot(full, Path.GetFullPath(root)) ? full : null;
            }
            catch (ArgumentException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (IOException) { return null; }
        }

        private static bool IsUnderRoot(string path, string root) =>
            path.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                Path.DirectorySeparatorChar, PathComparison);
    }
}
