using System;
using MediaBrowser.Model.Plugins;

namespace Emby.Xtream.Plugin
{
    public class PluginConfiguration : BasePluginConfiguration
    {
        // Xtream connection
        public string BaseUrl { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
        public string HttpUserAgent { get; set; } = string.Empty;

        // Live TV
        public bool EnableLiveTv { get; set; } = true;
        public string LiveTvOutputFormat { get; set; } = "ts";
        public bool EnableLiveTvDirectPlay { get; set; } = true;
        public bool EnableSharedLiveTvRelay { get; set; } = true;
        public bool EnableAdaptiveHlsFallback { get; set; }
        public int AdaptiveHlsOverrideMinutes { get; set; } = 60;
        public bool ClearLiveTvLogoCacheOnRefresh { get; set; }
        public int TunerCount { get; set; } = 1;

        // Per-channel codec cache: JSON dict (streamId → {VideoCodec, AudioCodec})
        // Populated automatically by background ffprobe on first tune; used to skip
        // Emby's own probe on subsequent tunes (same effect as TiviMate's codec cache).
        public string StreamCodecCacheJson { get; set; } = string.Empty;

        // EPG / Guide Data
        public EpgSourceMode EpgSource { get; set; } = EpgSourceMode.XtreamServer;
        public string CustomEpgUrl { get; set; } = string.Empty;
        public int CacheDurationMinutes { get; set; } = 360;
        public int EpgDaysToFetch { get; set; } = 2;
        public double EpgTimeShiftHours { get; set; }

        // Category filtering
        // Empty on legacy installs: infer All or Selected from the saved IDs.
        public string LiveCategoryMode { get; set; } = string.Empty;
        public int[] SelectedLiveCategoryIds { get; set; } = new int[0];
        public bool IncludeAdultChannels { get; set; }
        public bool IncludeGroupTitleInM3U { get; set; } = true;
        // Categories in this list are excluded from the guide tag filter.
        // All categories are included by default; add names here to permanently exclude.
        public string[] ExcludedLiveCategories { get; set; } = new string[0];

        // Channel name cleaning
        public string ChannelRemoveTerms { get; set; } = string.Empty;
        public bool EnableChannelNameCleaning { get; set; } = true;

        // VOD Movies
        public bool SyncMovies { get; set; }
        public string StrmLibraryPath { get; set; } = string.Empty;

        // Resolve from the host at startup, not from the application's current working directory.
        internal bool ApplyDefaultStrmLibraryPath(string programDataPath)
        {
            if (!string.IsNullOrWhiteSpace(StrmLibraryPath) ||
                string.IsNullOrWhiteSpace(programDataPath) || !System.IO.Path.IsPathRooted(programDataPath))
                return false;

            StrmLibraryPath = System.IO.Path.Combine(programDataPath, "xc2emby-strm");
            return true;
        }
        public string MovieRootFolderName { get; set; } = "Movies";
        public string VodCategoryMode { get; set; } = string.Empty;
        public int[] SelectedVodCategoryIds { get; set; } = new int[0];
        public string MovieFolderMode { get; set; } = "single";
        public string MovieFolderMappings { get; set; } = string.Empty;

        // Documentary Movies
        public bool SyncDocumentaries { get; set; }
        public string DocumentaryRootFolderName { get; set; } = "Documentaries";
        public string DocumentaryCategoryMode { get; set; } = string.Empty;
        public int[] SelectedDocumentaryCategoryIds { get; set; } = new int[0];
        public string DocumentaryFolderMode { get; set; } = "single";
        public string DocumentaryFolderMappings { get; set; } = string.Empty;

        // When enabled, Movies/Documentaries share the movie category selection and
        // TV Shows/DocuSeries share the series category selection. Provider genres
        // decide which output library receives each item.
        public bool EnableGenreBasedLibraryRouting { get; set; }

        // Opt-in for providers whose complete VOD response is faster than their
        // category-specific endpoints. Category membership is validated locally.
        public bool PreferCompleteVodCatalog { get; set; }

        // Persistent stream_id -> genre cache populated from get_vod_info. The main
        // VOD list commonly omits genre, so this avoids re-querying every title.
        public string VodGenreCacheJson { get; set; } = string.Empty;

        // Series / TV Shows
        public bool SyncSeries { get; set; }
        public string SeriesRootFolderName { get; set; } = "TV Shows";
        public int[] SelectedSeriesCategoryIds { get; set; } = new int[0];
        public string SeriesFolderMode { get; set; } = "single";
        public string SeriesFolderMappings { get; set; } = string.Empty;

        // Documentary Series
        public bool SyncDocuSeries { get; set; }
        public string DocuSeriesRootFolderName { get; set; } = "Docu Series";
        public int[] SelectedDocuSeriesCategoryIds { get; set; } = new int[0];
        public string DocuSeriesFolderMode { get; set; } = "single";
        public string DocuSeriesFolderMappings { get; set; } = string.Empty;

        // Content name cleaning
        public bool EnableContentNameCleaning { get; set; }
        public string ContentRemoveTerms { get; set; } = string.Empty;

        // TMDB folder naming
        public bool EnableTmdbFolderNaming { get; set; }
        public bool EnableTmdbFallbackLookup { get; set; }
        public string MovieTmdbCacheJson { get; set; } = string.Empty;

        // Series metadata matching
        public bool EnableSeriesIdFolderNaming { get; set; }
        public bool EnableSeriesMetadataLookup { get; set; }
        public string TvdbFolderIdOverrides { get; set; } = string.Empty;

        // NFO sidecar files
        public bool EnableNfoFiles { get; set; }

        // Cached categories (JSON arrays, populated on refresh)
        public string CachedVodCategories { get; set; } = string.Empty;
        public string CachedSeriesCategories { get; set; } = string.Empty;
        public string CachedLiveCategories { get; set; } = string.Empty;

        // Selected live category IDs that vanished from the provider's category list
        // on the most recent refresh (JSON array of OrphanedLiveCategory), with a
        // same-name match in the fresh list suggested as the likely replacement.
        public string OrphanedLiveCategories { get; set; } = string.Empty;

        // Update tracking
        public string LastInstalledVersion { get; set; } = string.Empty;
        public bool UseBetaChannel { get; set; }

        // Sync settings
        public bool SmartSkipExisting { get; set; } = true;
        public bool EnableLocalMediaFilter { get; set; }
        public int SyncParallelism { get; set; } = 3;
        public bool CleanupOrphans { get; set; }

        /// <summary>Fraction of existing STRMs that can be deleted in one cleanup pass. 0 = disabled.</summary>
        public double OrphanSafetyThreshold { get; set; } = 0.20;

        /// <summary>When true, orphans are staged for review instead of deleted automatically.</summary>
        public bool EnableOrphanPreview { get; set; }

        /// <summary>JSON array of paths staged for orphan deletion, relative to the STRM root where possible.</summary>
        public string PendingOrphansJson { get; set; } = string.Empty;

        // Auto-sync schedule
        public bool   AutoSyncEnabled       { get; set; }
        public string AutoSyncMode          { get; set; } = "interval"; // "interval" | "daily"
        public int    AutoSyncIntervalHours { get; set; } = 24;
        public string AutoSyncDailyTime     { get; set; } = "03:00";    // HH:mm server local time

        // Sync state (persisted across restarts)
        public string LastChannelListHash { get; set; } = string.Empty;
        public long LastMovieSyncTimestamp { get; set; }
        public long LastDocumentarySyncTimestamp { get; set; }
        public long LastSeriesSyncTimestamp { get; set; }
        public long LastDocuSeriesSyncTimestamp { get; set; }
        public int StrmNamingVersion { get; set; }  // default 0; bumped when naming logic changes to force re-sync
        public string SyncHistoryJson { get; set; } = string.Empty;

        /// <summary>
        /// JSON dictionary mapping series_id → SHA256 fingerprint of episode IDs,
        /// extensions, and connection settings embedded in generated STRM URLs.
        /// Used to safely skip per-episode file reads when the intended files are unchanged.
        /// </summary>
        public string SeriesEpisodeHashesJson { get; set; } = string.Empty;
        public string DocuSeriesEpisodeHashesJson { get; set; } = string.Empty;

        public string SeriesCategorySnapshotJson { get; set; } = string.Empty;
        public string DocuSeriesCategorySnapshotJson { get; set; } = string.Empty;
        /// <summary>
        /// Privacy-safe fingerprints of the settings that affect generated series
        /// paths, STRM URLs, filtering, and NFO output. They allow unchanged catalog
        /// records to bypass get_series_info without overlooking configuration changes.
        /// </summary>
        public string SeriesFastPathSettingsHash { get; set; } = string.Empty;
        public string DocuSeriesFastPathSettingsHash { get; set; } = string.Empty;

        /// <summary>
        /// UTC ticks for the last complete series-detail verification. Delta syncs
        /// periodically bypass their fast path so stale provider timestamps cannot
        /// hide episode changes indefinitely.
        /// </summary>
        public long LastSeriesFullVerificationUtcTicks { get; set; }
        public long LastDocuSeriesFullVerificationUtcTicks { get; set; }

        /// <summary>
        /// Privacy-safe per-episode playback validation state. Playback URLs and
        /// credentials are never persisted; TV and documentary series are isolated.
        /// </summary>
        public string SeriesPlaybackValidationJson { get; set; } = string.Empty;
        public string DocuSeriesPlaybackValidationJson { get; set; } = string.Empty;

        /// <summary>
        /// Persistent fingerprints for complete series catalog snapshots. These
        /// make the multiple-snapshot orphan guard survive an Emby restart.
        /// </summary>
        public string SeriesCatalogObservationJson { get; set; } = string.Empty;
        public string DocuSeriesCatalogObservationJson { get; set; } = string.Empty;
    }

    public enum EpgSourceMode
    {
        XtreamServer = 0,
        CustomUrl    = 1,
        Disabled     = 2,
    }
}
