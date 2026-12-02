using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Emby.Xtream.Plugin.Service;

namespace Emby.Xtream.Plugin.Tests
{
    internal static partial class Program
    {
        private static Task VodScopePreservesLegacyAndInheritanceAsync()
        {
            var config = new PluginConfiguration();
            Assert(StrmSyncService.TryResolveVodCategoryScope(config, out var ids) && ids.Length == 0,
                "a legacy empty list must still use the complete catalog");
            config.SelectedVodCategoryIds = new[] { 6 };
            Assert(StrmSyncService.TryResolveVodCategoryScope(config, out ids) && ids.SequenceEqual(new[] { 6 }),
                "legacy selected categories must not broaden");
            config.VodCategoryMode = "all";
            Assert(StrmSyncService.TryResolveVodCategoryScope(config, out ids) && ids.Length == 0 &&
                config.SelectedVodCategoryIds.SequenceEqual(new[] { 6 }), "All should ignore but remember the choices");
            config.VodCategoryMode = "selected";
            config.SelectedVodCategoryIds = Array.Empty<int>();
            config.DocumentaryCategoryMode = "selected";
            config.SelectedDocumentaryCategoryIds = new[] { 8 };
            config.DocumentaryFolderMode = "custom";
            config.DocumentaryFolderMappings = "Hiking=8";
            config.EnableGenreBasedLibraryRouting = true;
            var documentaries = SyncDocumentariesTask.BuildDocumentaryConfig(config);
            Assert(!StrmSyncService.TryResolveVodCategoryScope(documentaries, out _) &&
                documentaries.MovieFolderMode == "custom" && documentaries.MovieFolderMappings == "Hiking=8",
                "genre-routed documentaries should inherit the empty selected scope, not the Movies output settings");
            config.EnableGenreBasedLibraryRouting = false;
            documentaries = SyncDocumentariesTask.BuildDocumentaryConfig(config);
            Assert(StrmSyncService.TryResolveVodCategoryScope(documentaries, out ids) && ids.SequenceEqual(new[] { 8 }),
                "documentaries should use their own mode and IDs without genre routing");
            return Task.CompletedTask;
        }

        private static async Task EmptyExplicitVodSelectionSkipsSafelyAsync()
        {
            var root = Path.Combine(Path.GetTempPath(), "xc2emby-empty-vod-" + Guid.NewGuid().ToString("N"));
            var config = new PluginConfiguration
            {
                BaseUrl = "http://provider.invalid", Username = "user", Password = "password",
                StrmLibraryPath = root, SyncMovies = true, VodCategoryMode = "selected",
                CleanupOrphans = true, EnableOrphanPreview = true, OrphanSafetyThreshold = 0,
            };
            var path = Path.Combine(root, "Movies", "Existing.strm");
            const string url = "http://provider.invalid/movie/user/password/7.mp4";
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, url);
            try
            {
                var handler = new QueueHandler();
                using var client = new HttpClient(handler);
                var service = new StrmSyncService(CreateSilentLogger(), client);
                await service.SyncMoviesAsync(config, CancellationToken.None);
                Assert(handler.Requests.Count == 0 && File.ReadAllText(path) == url &&
                    string.IsNullOrEmpty(config.PendingOrphansJson) && service.MovieProgress.Phase == "Configuration needed",
                    "skip before network/file work, even with orphan cleanup enabled and the cap disabled");
            }
            finally { Directory.Delete(root, recursive: true); }
        }

        private static Task StopSyncTargetsRequestedLibraryAsync()
        {
            var service = new StrmSyncService(CreateSilentLogger());
            var movies = service.BeginSyncCancellation("Movies", CancellationToken.None);
            var series = service.BeginSyncCancellation("Series", CancellationToken.None);
            try
            {
                Assert(!service.StopActiveSync() && !service.StopActiveSync("DocuSeries"),
                    "an ambiguous or inactive stop must leave both jobs alone");
                Assert(!movies.IsCancellationRequested && !series.IsCancellationRequested, "neither job should be canceled");
                Assert(service.StopActiveSync("series") && !movies.IsCancellationRequested && series.IsCancellationRequested,
                    "the requested library alone receives cancellation");
                Assert(!service.StopActiveSync("Series"), "duplicate stop should not report another cancellation");
            }
            finally { service.EndSyncCancellation("Series", series); }

            try
            {
                Assert(service.StopActiveSync() && movies.IsCancellationRequested,
                    "a legacy unscoped stop works when exactly one job remains");
            }
            finally { service.EndSyncCancellation("Movies", movies); }
            Assert(!service.StopActiveSync("Movies"), "completed jobs are no longer registered");
            return Task.CompletedTask;
        }

        private static Task StagedOrphanReviewMatchesSnapshotAsync()
        {
            var root = Path.Combine(Path.GetTempPath(), "orphan-review");
            var config = new PluginConfiguration
            {
                StrmLibraryPath = root,
                MovieRootFolderName = "Cinema",
                DocumentaryRootFolderName = Path.Combine(root, "Cinema", "Documentaries"),
                SeriesRootFolderName = "TV Shows",
            };
            var movie = Path.Combine("Cinema", "Film.strm");
            var doc = Path.Combine("Cinema", "Documentaries", "Doc.strm");
            var tv = Path.Combine("TV Shows", "Episode.strm");
            var other = Path.Combine("CinemaBackup", "Other.strm");
            var paths = new[] { movie, doc, tv, other };
            var grouped = OrphanReview.Group(config, paths).ToDictionary(group => group.Library, group => group.Paths.Single());
            Assert(grouped["Movies"] == movie && grouped["Documentaries"] == doc &&
                grouped["TV Shows"] == tv && grouped["Unrecognized library"] == other,
                "use exact folder boundaries and the most specific root");
            var token = OrphanReview.Token(config, paths);
            Assert(token == OrphanReview.Token(config, Enumerable.Reverse(paths)),
                "path ordering must not invalidate the same review");
            Assert(token != OrphanReview.Token(config, new[] { movie, doc, tv, "different.strm" }),
                "a same-count change in membership requires a new review");
            config.MovieRootFolderName = "Different Cinema";
            Assert(token != OrphanReview.Token(config, paths), "a destination change requires a new review");
            return Task.CompletedTask;
        }
    }
}
