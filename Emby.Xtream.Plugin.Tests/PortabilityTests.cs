using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Emby.Xtream.Plugin.Service;

namespace Emby.Xtream.Plugin.Tests
{
    internal static partial class Program
    {
        private static Task StrmDefaultFollowsEmbyDataAsync()
        {
            var data = Path.Combine(Path.GetTempPath(), "emby-data-" + Guid.NewGuid().ToString("N"));
            var config = new PluginConfiguration();
            Assert(!config.ApplyDefaultStrmLibraryPath("relative-data"), "must not create a working-directory based root");
            Assert(config.ApplyDefaultStrmLibraryPath(data) &&
                config.StrmLibraryPath == Path.Combine(data, "xc2emby-strm") && !Directory.Exists(data),
                "fresh defaults use Emby data, without creating folders");
            config.StrmLibraryPath = "/config/xtream";
            Assert(!config.ApplyDefaultStrmLibraryPath(data) && config.StrmLibraryPath == "/config/xtream",
                "an existing Docker root is deliberate, not a marker to migrate");
            var custom = Path.Combine(data, "my media", "STRMs");
            config.StrmLibraryPath = custom;
            Assert(!config.ApplyDefaultStrmLibraryPath(data) && config.StrmLibraryPath == custom,
                "a custom root must stay exactly as saved");
            return Task.CompletedTask;
        }

        private static Task FfprobeDiscoveryUsesEmbyPathsAsync()
        {
            var root = Path.Combine(Path.GetTempPath(), "xc2emby-probe-" + Guid.NewGuid().ToString("N"));
            try
            {
                var encoderDir = Directory.CreateDirectory(Path.Combine(root, "Custom FFmpeg")).FullName;
                var systemDir = Directory.CreateDirectory(Path.Combine(root, "system")).FullName;
                var bin = Directory.CreateDirectory(Path.Combine(root, "bin")).FullName;
                var configured = Path.Combine(root, "bundled-probe.exe");
                var encoder = Path.Combine(encoderDir, "ffmpeg.exe");
                var sibling = Path.Combine(encoderDir, "ffprobe.exe");
                var packaged = Path.Combine(bin, "ffprobe.exe");
                foreach (var file in new[] { configured, encoder, sibling, packaged }) File.WriteAllText(file, "");
                Assert(StreamProbeService.FindInstalledFfprobe(configured, encoder, systemDir, "ffprobe.exe") == configured,
                    "use Emby's exact configured executable before guessing");
                File.Delete(configured);
                Assert(StreamProbeService.FindInstalledFfprobe(configured, encoder, systemDir, "ffprobe.exe") == sibling,
                    "discover ffprobe.exe beside a custom encoder, including installation paths with spaces");
                File.Delete(sibling);
                Assert(StreamProbeService.FindInstalledFfprobe(null, "ffmpeg.exe", systemDir, "ffprobe.exe") == packaged,
                    "look in the server's sibling bin directory without needing PATH");
                File.Delete(packaged);
                Assert(StreamProbeService.FindInstalledFfprobe(null, encoder, systemDir, "ffprobe.exe") == null,
                    "a missing configured/bundled executable leaves the PATH fallback available");

                var unixSibling = Path.Combine(encoderDir, "ffprobe");
                File.WriteAllText(unixSibling, "");
                Assert(StreamProbeService.FindInstalledFfprobe(null, Path.Combine(encoderDir, "ffmpeg"), systemDir, "ffprobe") == unixSibling,
                    "POSIX discovery should also prefer the configured encoder's directory");
            }
            finally { Directory.Delete(root, true); }
            return Task.CompletedTask;
        }

        private static Task OrphanReviewUsesSeparateLibraryRootsAsync()
        {
            var root = Path.Combine(Path.GetTempPath(), "xc2emby-orphans-" + Guid.NewGuid().ToString("N"));
            var config = new PluginConfiguration
            {
                BaseUrl = "https://provider.invalid",
                Username = "user",
                Password = "password",
                StrmLibraryPath = Path.Combine(root, "STRMs"),
                DocumentaryRootFolderName = Path.Combine(root, "Other disk", "Docs"),
                SeriesRootFolderName = Path.Combine(root, "Other disk", "Shows"),
                DocuSeriesRootFolderName = Path.Combine(root, "Other disk", "Docu Series")
            };
            string Write(string directory, string name, string url)
            {
                Directory.CreateDirectory(directory);
                var full = Path.Combine(directory, name + ".strm");
                File.WriteAllText(full, url);
                return full;
            }

            try
            {
                const string ownedMovie = "https://provider.invalid/movie/user/password/7.mp4";
                const string ownedSeries = "https://provider.invalid/series/user/password/";
                var legacy = Write(Path.Combine(config.StrmLibraryPath, "Movies"), "Legacy", ownedMovie);
                var documentary = Write(Path.Combine(config.DocumentaryRootFolderName, "Title"), "Doc", ownedMovie);
                var confirmedFolder = Path.Combine(config.SeriesRootFolderName, "Show", "Season 01");
                var confirmed = Write(confirmedFolder, "Repeated404", ownedSeries + "8.mkv");
                var changedId = Write(confirmedFolder, "DifferentID", ownedSeries + "99.mkv");
                var unconfirmed = Write(confirmedFolder, "NoSecondResult", ownedSeries + "10.mkv");
                var wrongLibraryState = Write(Path.Combine(config.DocuSeriesRootFolderName, "Show", "Season 01"),
                    "Repeated404", ownedSeries + "8.mkv");
                var foreign = Write(config.DocumentaryRootFolderName, "Foreign", "https://elsewhere.invalid/movie/user/password/7.mp4");
                var outside = Write(config.DocumentaryRootFolderName + "-Lookalike", "Outside", ownedMovie);
                var seriesInMovieFolder = Write(Path.Combine(config.StrmLibraryPath, "Movies"), "Series", ownedSeries + "11.mkv");
                var local = Path.Combine(config.DocumentaryRootFolderName, "local.mp4");
                File.WriteAllText(local, "local content");
                var traversal = Path.Combine("..", "Other disk", "Docs", "Title", "Doc.strm");

                config.SeriesPlaybackValidationJson = JsonSerializer.Serialize(new Dictionary<string, EpisodePlaybackValidationState>
                {
                    [Path.GetRelativePath(config.SeriesRootFolderName, confirmed)] = new EpisodePlaybackValidationState
                    { EpisodeId = 8, LastResult = "Definitive404", ConsecutiveDefinitiveFailures = 2 },
                    [Path.GetRelativePath(config.SeriesRootFolderName, changedId)] = new EpisodePlaybackValidationState
                    { EpisodeId = 9, LastResult = "Definitive410", ConsecutiveDefinitiveFailures = 2 },
                    [Path.GetRelativePath(config.SeriesRootFolderName, unconfirmed)] = new EpisodePlaybackValidationState
                    { EpisodeId = 10, LastResult = "Definitive404", ConsecutiveDefinitiveFailures = 1 }
                });
                var pending = new[] { Path.GetRelativePath(config.StrmLibraryPath, legacy), documentary,
                    confirmed, changedId, unconfirmed, wrongLibraryState, foreign, outside, seriesInMovieFolder, traversal };
                var service = new StrmSyncService(CreateSilentLogger());
                var removed = service.ApplyReviewedOrphans(config, pending, out var retained);
                Assert(removed.SequenceEqual(new[] { "Movies", "Documentaries", "TV Shows" }),
                    "only the legacy movie, external documentary, and confirmed external episode should be deleted");
                Assert(!File.Exists(legacy) && !File.Exists(documentary) && !File.Exists(confirmed) &&
                    Directory.Exists(config.DocumentaryRootFolderName), "remove exact files, not library roots");
                Assert(retained.Count == 7 && new[] { changedId, unconfirmed, wrongLibraryState, foreign, outside,
                    seriesInMovieFolder, local }.All(File.Exists), "keep unconfirmed, changed-ID, unrelated, and non-owned files");
                Assert(retained.Contains(traversal), "legacy relative paths cannot be used to escape their original root");

                config.MovieRootFolderName = config.DocumentaryRootFolderName;
                var overlapping = Write(config.DocumentaryRootFolderName, "Overlapping", ownedMovie);
                Assert(service.ApplyReviewedOrphans(config, new[] { overlapping }, out retained).Count == 0 &&
                    retained.Single() == overlapping && File.Exists(overlapping), "ambiguous library roots cannot authorize deletion");
            }
            finally { Directory.Delete(root, true); }
            return Task.CompletedTask;
        }
    }
}
