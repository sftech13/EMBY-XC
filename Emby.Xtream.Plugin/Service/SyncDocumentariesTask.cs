using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Tasks;

namespace Emby.Xtream.Plugin.Service
{
    public class SyncDocumentariesTask : IScheduledTask
    {
        private readonly ILogger _logger;

        public SyncDocumentariesTask(ILogManager logManager)
            => _logger = logManager.GetLogger("XtreamTuner.SyncDocumentariesTask");

        public string Name        => "XC2EMBY - Sync Documentaries";
        public string Description => "Sync documentary movie STRM files from your Xtream server.";
        public string Category    => "XC2EMBY";
        public string Key         => "XtreamTunerSyncDocumentaries";

        public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
        {
            yield return new TaskTriggerInfo
            {
                Type = TaskTriggerInfo.TriggerDaily,
                TimeOfDayTicks = TimeSpan.FromHours(3.5).Ticks
            };
        }

        public async Task Execute(CancellationToken cancellationToken, IProgress<double> progress)
        {
            if (GetConfigurationForRun() == null) return;

            PluginConfiguration config = null;
            PluginConfiguration docConfig = null;
            Action saveConfig = () =>
            {
                config.LastDocumentarySyncTimestamp = docConfig.LastMovieSyncTimestamp;
                config.StrmNamingVersion = docConfig.StrmNamingVersion;
                config.MovieTmdbCacheJson = docConfig.MovieTmdbCacheJson;
                config.VodGenreCacheJson = docConfig.VodGenreCacheJson;
                Plugin.Instance.SaveConfiguration();
            };
            progress.Report(0);
            await Plugin.Instance.StrmSyncService.SyncMoviesWhenReadyAsync(
                () =>
                {
                    config = GetConfigurationForRun();
                    docConfig = config == null ? null : BuildDocumentaryConfig(config);
                    return docConfig;
                },
                cancellationToken,
                saveConfig,
                progress,
                isDocumentaries: true,
                onCompleted: saveConfig).ConfigureAwait(false);

            if (docConfig == null) return;
            progress.Report(100);
        }

        private PluginConfiguration GetConfigurationForRun()
        {
            var config = Plugin.Instance.Configuration;
            if (!config.AutoSyncEnabled)
            {
                _logger.Info("Automatic sync disabled — skipping scheduled documentary sync.");
                return null;
            }
            if (!config.SyncDocumentaries)
            {
                _logger.Info("Documentary sync disabled - skipping.");
                return null;
            }

            var health = Plugin.Instance.ProviderHealth;
            var lastChecked = health.LastChecked;
            if (lastChecked.HasValue &&
                (DateTime.UtcNow - lastChecked.Value).TotalMinutes < 15 &&
                !health.IsReachable)
            {
                _logger.Warn("Skipping scheduled documentary sync — provider is unreachable (last error: {0}). Will retry at next scheduled time.", health.LastError ?? "unknown");
                return null;
            }
            return config;
        }

        internal static PluginConfiguration BuildDocumentaryConfig(PluginConfiguration source)
        {
            return new PluginConfiguration
            {
                BaseUrl = source.BaseUrl,
                Username = source.Username,
                Password = source.Password,
                HttpUserAgent = source.HttpUserAgent,
                StrmLibraryPath = source.StrmLibraryPath,
                SyncMovies = source.SyncDocumentaries,
                MovieRootFolderName = source.DocumentaryRootFolderName,
                VodCategoryMode = source.EnableGenreBasedLibraryRouting ? source.VodCategoryMode : source.DocumentaryCategoryMode,
                SelectedVodCategoryIds = source.EnableGenreBasedLibraryRouting
                    ? source.SelectedVodCategoryIds ?? new int[0]
                    : source.SelectedDocumentaryCategoryIds ?? new int[0],
                MovieFolderMode = source.DocumentaryFolderMode,
                MovieFolderMappings = source.DocumentaryFolderMappings,
                EnableContentNameCleaning = source.EnableContentNameCleaning,
                ContentRemoveTerms = source.ContentRemoveTerms,
                EnableTmdbFolderNaming = source.EnableTmdbFolderNaming,
                EnableTmdbFallbackLookup = source.EnableTmdbFallbackLookup,
                MovieTmdbCacheJson = source.MovieTmdbCacheJson,
                EnableGenreBasedLibraryRouting = source.EnableGenreBasedLibraryRouting,
                PreferCompleteVodCatalog = source.PreferCompleteVodCatalog,
                VodGenreCacheJson = source.VodGenreCacheJson,
                EnableNfoFiles = source.EnableNfoFiles,
                SmartSkipExisting = source.SmartSkipExisting,
                EnableLocalMediaFilter = source.EnableLocalMediaFilter,
                SyncParallelism = source.SyncParallelism,
                CleanupOrphans = source.CleanupOrphans,
                OrphanSafetyThreshold = source.OrphanSafetyThreshold,
                EnableOrphanPreview = source.EnableOrphanPreview,
                PendingOrphansJson = source.PendingOrphansJson,
                CachedVodCategories = source.CachedVodCategories,
                LastMovieSyncTimestamp = source.LastDocumentarySyncTimestamp,
                StrmNamingVersion = source.StrmNamingVersion,
            };
        }
    }
}
