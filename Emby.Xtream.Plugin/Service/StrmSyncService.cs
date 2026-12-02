using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Emby.Xtream.Plugin.Client.Models;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Model.Logging;
using IProviderManager = MediaBrowser.Controller.Providers.IProviderManager;
using MetadataRefreshOptions = MediaBrowser.Controller.Providers.MetadataRefreshOptions;
using STJ = System.Text.Json;

namespace Emby.Xtream.Plugin.Service
{
    public class SyncProgress
    {
        public volatile string Phase = string.Empty;
        public int Total;
        public int Completed;
        public int Skipped;
        public int Failed;
        public int Added;
        public int Changed;
        public int NfoChanged;
        public int NfoAdded;
        public int NfoUpdated;
        public int NfoDeleted;
        public int MetadataDirectoriesDeleted;
        public int Deleted;
        public int Superseded;
        public int Prepared;
        public int PreparationTotal;
        public volatile bool IsPreparing;
        public volatile bool IsRunning;
        public volatile string FailureReason = string.Empty;

        /// <summary>Set when sync exits early (e.g. invalid folder configuration).</summary>
        public volatile string AbortReason = string.Empty;
    }

    public class SyncHistoryEntry
    {
        public DateTime StartTime { get; set; }
        public DateTime EndTime { get; set; }
        public bool Success { get; set; }
        public string FailureReason { get; set; } = string.Empty;
        public int MoviesTotal { get; set; }
        public int MoviesCompleted { get; set; }
        public int MoviesAdded { get; set; }
        public int MoviesSkipped { get; set; }
        public int MoviesFailed { get; set; }
        public int MoviesDeleted { get; set; }
        public int SeriesTotal { get; set; }
        public int SeriesCompleted { get; set; }
        public int SeriesAdded { get; set; }
        public int SeriesSkipped { get; set; }
        public int SeriesFailed { get; set; }
        public int SeriesDeleted { get; set; }
        public int EpisodeTotal { get; set; }
        public int EpisodeAdded { get; set; }
        public int EpisodeSkipped { get; set; }
        public int EpisodeFailed { get; set; }
        public int EpisodeDeleted { get; set; }
        public int EpisodeSuperseded { get; set; }
        public bool WasMovieSync { get; set; }
        public bool WasDocumentarySync { get; set; }
        public bool WasSeriesSync { get; set; }
        public bool WasDocuSeriesSync { get; set; }
        public List<string> AddedMovieTitles { get; set; } = new List<string>();
        public List<string> AddedSeriesTitles { get; set; } = new List<string>();
    }

    public class FailedSyncItem
    {
        public string ItemType { get; set; }   // "Movie" | "Series"
        public string ContentType { get; set; } // Movies | Documentaries | Series | DocuSeries
        public long StreamId { get; set; }
        public string Name { get; set; }
        public int? CategoryId { get; set; }
        public string TmdbId { get; set; }
        public string ContainerExtension { get; set; }
        public string ErrorMessage { get; set; }
        public DateTime FailedAt { get; set; } = DateTime.UtcNow;
    }

    internal sealed class MovieSyncCandidate
    {
        public VodStreamInfo Movie { get; set; }
        public string CleanedName { get; set; }
        public string FolderName { get; set; }
        public string MovieDirectory { get; set; }
        public string StrmPath { get; set; }
        public string StreamUrl { get; set; }
        public string TmdbId { get; set; }
        public VodDetailInfo Detail { get; set; }
        public bool IsLocallyFiltered { get; set; }
    }

    internal sealed class VodDetailInfo
    {
        public VodDetailInfo() { }
        public string Name { get; set; }
        public string TmdbId { get; set; }
        public string ImdbId { get; set; }
        public string Genre { get; set; }
        public string Plot { get; set; }
        public string Cast { get; set; }
        public string Director { get; set; }
        public string ReleaseDate { get; set; }
        public string Duration { get; set; }
        public int? DurationSecs { get; set; }
        public string Rating { get; set; }
        public string ImageUrl { get; set; }
        public string BackdropUrl { get; set; }
        public string Trailer { get; set; }
        public EpisodeMediaInfo MediaInfo { get; set; }
    }

    internal sealed class VodGenreCacheEntry
    {
        public string Name { get; set; }
        public string Genre { get; set; }
    }

    internal sealed class SeriesCategoryPathState
    {
        public long SeriesId { get; set; }
        public int CategoryId { get; set; }
        public string RelativeDirectory { get; set; } = string.Empty;
    }

    internal sealed class SeriesCategorySnapshot
    {
        public long[] PendingLayoutSeriesIds { get; set; } = new long[0];
        public int[] SelectedCategoryIds { get; set; } = new int[0];
        public Dictionary<string, SeriesCategoryPathState> Series { get; set; } =
            new Dictionary<string, SeriesCategoryPathState>();
    }

    internal sealed class ExplicitCategoryRemovalPlan
    {
        public HashSet<int> RemovedCategoryIds { get; } = new HashSet<int>();
        public HashSet<int> BlockedCategoryIds { get; } = new HashSet<int>();
        public List<string> CandidatePaths { get; } = new List<string>();
    }

    internal sealed class RequestStartPacer
    {
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private readonly TimeSpan _minimumInterval;
        private DateTime _nextStartUtc = DateTime.MinValue;

        public RequestStartPacer(TimeSpan minimumInterval)
        {
            _minimumInterval = minimumInterval;
        }

        public async Task WaitAsync(CancellationToken cancellationToken)
        {
            TimeSpan delay;
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var now = DateTime.UtcNow;
                var start = _nextStartUtc > now ? _nextStartUtc : now;
                delay = start - now;
                _nextStartUtc = start + _minimumInterval;
            }
            finally
            {
                _gate.Release();
            }

            if (delay > TimeSpan.Zero)
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        }
    }

    public class StrmSyncService
    {
        private sealed class NonRetryableProviderHttpException : HttpRequestException
        {
            public NonRetryableProviderHttpException(
                string operation,
                int statusCode,
                string reasonPhrase)
                : base(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} failed: HTTP {1}{2}",
                    operation,
                    statusCode,
                    string.IsNullOrWhiteSpace(reasonPhrase)
                        ? string.Empty
                        : " (" + reasonPhrase + ")"))
            {
            }
        }

        internal enum StrmWriteResult
        {
            Unchanged,
            Added,
            Changed,
        }

        [Flags]
        internal enum StreamUrlChangeKind
        {
            None = 0,
            Endpoint = 1,
            Credentials = 2,
            StreamId = 4,
            Extension = 8,
            Other = 16,
        }

        internal sealed class StreamUrlChangeStats
        {
            public int Total;
            public int Endpoint;
            public int Credentials;
            public int StreamId;
            public int Extension;
            public int Other;

            public void Record(string currentUrl, string intendedUrl)
            {
                var kind = ClassifyStreamUrlChange(currentUrl, intendedUrl);
                Interlocked.Increment(ref Total);
                if ((kind & StreamUrlChangeKind.Endpoint) != 0) Interlocked.Increment(ref Endpoint);
                if ((kind & StreamUrlChangeKind.Credentials) != 0) Interlocked.Increment(ref Credentials);
                if ((kind & StreamUrlChangeKind.StreamId) != 0) Interlocked.Increment(ref StreamId);
                if ((kind & StreamUrlChangeKind.Extension) != 0) Interlocked.Increment(ref Extension);
                if ((kind & StreamUrlChangeKind.Other) != 0) Interlocked.Increment(ref Other);
            }
        }

        private sealed class StreamUrlParts
        {
            public Uri Uri { get; set; }
            public string Prefix { get; set; }
            public string Kind { get; set; }
            public string Username { get; set; }
            public string Password { get; set; }
            public string StreamId { get; set; }
            public string Extension { get; set; }
        }

        private sealed class SeriesPathOwnershipPlan
        {
            public Dictionary<long, SeriesDetailInfo> PrefetchedDetails { get; } =
                new Dictionary<long, SeriesDetailInfo>();

            public Dictionary<string, long> EpisodeOwners { get; } =
                new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

            public Dictionary<string, long> FolderOwners { get; } =
                new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

            public int DuplicateFolderCount { get; set; }
            public int CompetingPathCount { get; set; }
        }

        private sealed class SeriesFolderCandidate
        {
            public SeriesInfo Series { get; set; }
            public string SeriesName { get; set; }
            public string SeriesDirectory { get; set; }
        }

        private sealed class PlaybackValidationCandidate
        {
            public string FullPath { get; set; }
            public string RelativePath { get; set; }
            public string PlaybackUrl { get; set; }
            public long EpisodeId { get; set; }
            public string Source { get; set; }
        }

        private sealed class PersistentCatalogObservation
        {
            public string Fingerprint { get; set; } = string.Empty;
            public int ConsecutiveCompleteRuns { get; set; }
            public DateTime LastObservedUtc { get; set; }
        }

        private static readonly STJ.JsonSerializerOptions JsonOptions = new STJ.JsonSerializerOptions
        {
            NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString,
            PropertyNameCaseInsensitive = true,
            Converters = { new ProviderMetadataStringConverter(), new FlexibleNullableInt32Converter() },
        };

        private static readonly Regex InvalidFileCharsRegex = new Regex(
            @"[<>:""/\\|?*\x00-\x1F]",
            RegexOptions.Compiled);

        private static readonly Regex YearInTitleRegex = new Regex(
            @"\((\d{4})\)\s*$",
            RegexOptions.Compiled);

        private const int MaxHistoryEntries = 10;
        private static readonly HttpClient SharedHttpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        private static readonly object _sharedClientHeaderLock = new object();
        private static readonly TimeSpan[] ProviderRetryDelays =
        {
            TimeSpan.FromSeconds(2),
            TimeSpan.FromSeconds(5),
            TimeSpan.FromSeconds(10),
        };
        private const int MaxEpisodePlaybackValidationsPerSync = 2000;

        // Increment when naming logic changes so existing installs force a full re-sync on next run.
        internal const int CurrentStrmNamingVersion = 1;
        // Recheck paths once without clearing caches or global sync watermarks.
        private const int CurrentSeriesFastPathAlgorithmVersion = 4;

        private static void ApplyUserAgentToSharedClient()
        {
            var ua = Plugin.InstanceOrNull?.Configuration?.HttpUserAgent;
            lock (_sharedClientHeaderLock)
            {
                SharedHttpClient.DefaultRequestHeaders.Remove("User-Agent");
                if (!string.IsNullOrEmpty(ua))
                    SharedHttpClient.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", ua);
            }
        }

        private async Task<string> GetProviderStringWithRetryAsync(
            string url,
            string operation,
            CancellationToken cancellationToken)
        {
            Exception lastError = null;

            for (var attempt = 0; attempt <= ProviderRetryDelays.Length; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    using (var request = new HttpRequestMessage(HttpMethod.Get, url))
                    using (var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false))
                    {
                        var statusCode = (int)response.StatusCode;
                        var retryableStatus =
                            statusCode == 408 ||
                            statusCode == 429 ||
                            statusCode >= 500;
                        if (retryableStatus && attempt < ProviderRetryDelays.Length)
                        {
                            _logger.Warn(
                                "{0} returned HTTP {1}; retry {2}/{3} in {4} seconds",
                                operation,
                                statusCode,
                                attempt + 1,
                                ProviderRetryDelays.Length,
                                (int)ProviderRetryDelays[attempt].TotalSeconds);
                            await Task.Delay(ProviderRetryDelays[attempt], cancellationToken).ConfigureAwait(false);
                            continue;
                        }

                        if (!response.IsSuccessStatusCode)
                        {
                            if (retryableStatus)
                            {
                                throw new HttpRequestException(string.Format(
                                    CultureInfo.InvariantCulture,
                                    "{0} failed after transient retries: HTTP {1}{2}",
                                    operation,
                                    statusCode,
                                    string.IsNullOrWhiteSpace(response.ReasonPhrase)
                                        ? string.Empty
                                        : " (" + response.ReasonPhrase + ")"));
                            }

                            // Ordinary 4xx responses are provider data decisions,
                            // not connection failures. Return them immediately so a
                            // stale 404 does not consume the 2/5/10-second backoff.
                            throw new NonRetryableProviderHttpException(
                                operation,
                                statusCode,
                                response.ReasonPhrase);
                        }

                        return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (NonRetryableProviderHttpException ex)
                {
                    throw new HttpRequestException(ex.Message, ex);
                }
                catch (Exception ex) when (
                    attempt < ProviderRetryDelays.Length &&
                    (ex is HttpRequestException || ex is TaskCanceledException))
                {
                    lastError = ex;
                    _logger.Warn(
                        "{0} failed transiently: {1}; retry {2}/{3} in {4} seconds",
                        operation,
                        ex.Message,
                        attempt + 1,
                        ProviderRetryDelays.Length,
                        (int)ProviderRetryDelays[attempt].TotalSeconds);
                    await Task.Delay(ProviderRetryDelays[attempt], cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    lastError = ex;
                    break;
                }
            }

            throw new HttpRequestException(
                operation + " failed: " + (lastError?.Message ?? "provider request failed"),
                lastError);
        }

        private static int ProtectExistingSeriesFiles(
            string strmLibraryPath,
            string subFolder,
            string seriesName,
            HashSet<string> validPaths,
            ConcurrentBag<string> detailFailurePaths = null)
        {
            var parent = Path.Combine(strmLibraryPath, subFolder);
            if (!Directory.Exists(parent)) return 0;

            var protectedCount = 0;
            foreach (var seriesDirectory in Directory.GetDirectories(parent, seriesName + "*", SearchOption.TopDirectoryOnly))
            {
                var folderName = Path.GetFileName(seriesDirectory);
                if (!string.Equals(folderName, seriesName, StringComparison.OrdinalIgnoreCase) &&
                    !folderName.StartsWith(seriesName + " [", StringComparison.OrdinalIgnoreCase))
                    continue;

                foreach (var strmPath in Directory.GetFiles(seriesDirectory, "*.strm", SearchOption.AllDirectories))
                {
                    lock (validPaths)
                    {
                        if (validPaths.Add(strmPath))
                            protectedCount++;
                    }
                    detailFailurePaths?.Add(strmPath);
                }
            }
            return protectedCount;
        }

        private readonly ILogger _logger;
        private readonly TmdbLookupService _tmdbLookupService;
        private readonly HttpClient _httpClient;
        private readonly SeriesDetailDiskCache _seriesDetailCache;
        private readonly VodDetailDiskCache _vodDetailCache;
        private readonly string _nfoOwnershipRoot;

        private sealed class VodDetailFetchContext
        {
            public int Hits;
            public int Fetches;
            public int Stored;
        }
        internal Func<ILogger, string, LocalMediaFilter> LocalMediaFilterFactory { get; set; } = LocalMediaFilter.Build;

        private sealed class SeriesDetailFetchContext
        {
            public bool AllowCacheReuse;
            public int Hits;
            public int Requests;
            public int Stored;
            public HashSet<long> ForceFreshIds;
            private readonly ConcurrentDictionary<long, long> _verifiedSeries = new ConcurrentDictionary<long, long>();

            public void RecordVerification(long seriesId, long fetchedUtcTicks)
            {
                _verifiedSeries.AddOrUpdate(seriesId, fetchedUtcTicks, (id, previous) => Math.Min(previous, fetchedUtcTicks));
            }

            public long GetCompleteVerificationTicks(List<SeriesInfo> series)
            {
                if (series.Count == 0) return 0;
                var oldest = long.MaxValue;
                foreach (var item in series)
                {
                    long fetched;
                    if (!_verifiedSeries.TryGetValue(item.SeriesId, out fetched) || fetched <= 0) return 0;
                    oldest = Math.Min(oldest, fetched);
                }
                return oldest;
            }
        }
        private readonly RequestStartPacer _providerDetailRequestPacer =
            new RequestStartPacer(TimeSpan.FromMilliseconds(250));
        private List<SyncHistoryEntry> _syncHistory;
        private readonly object _historyLock = new object();
        private readonly List<FailedSyncItem> _failedItems = new List<FailedSyncItem>();
        private readonly object _failedItemsLock = new object();
        private readonly SyncRunQueue _movieSyncQueue = new SyncRunQueue();
        private readonly SyncRunQueue _seriesSyncQueue = new SyncRunQueue();
        private readonly SyncRunQueue _retrySyncQueue = new SyncRunQueue();
        private readonly object _activeSyncLock = new object();
        private readonly Dictionary<string, CancellationTokenSource> _activeSyncCancellations =
            new Dictionary<string, CancellationTokenSource>(StringComparer.OrdinalIgnoreCase);
        private readonly object _libraryScanLock = new object();
        private Timer _libraryScanTimer;
        private bool _libraryScanPending;
        private bool _targetedLibraryRefreshRunning;
        private readonly HashSet<string> _pendingLibraryRefreshPaths =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly object _catalogObservationLock = new object();
        private readonly Dictionary<string, CatalogObservation> _catalogObservations =
            new Dictionary<string, CatalogObservation>(StringComparer.OrdinalIgnoreCase);

        // Automatic content tasks are normally staggered by 30 minutes. A quiet
        // period combines the complete sequence into one Emby library scan.
        private static readonly TimeSpan LibraryScanQuietPeriod = TimeSpan.FromMinutes(90);
        private static readonly TimeSpan ActiveSyncScanRetryDelay = TimeSpan.FromMinutes(15);
        private static readonly TimeSpan ExternalNfoWriteQuietPeriod = TimeSpan.FromMinutes(15);
        internal static readonly TimeSpan SeriesFullVerificationInterval = TimeSpan.FromDays(7);
        private const double LargeOrphanRatio = 0.20;

        private sealed class CatalogObservation
        {
            public string Fingerprint;
            public int ConsecutiveCompleteRuns;
        }

        private SyncProgress _movieProgress = new SyncProgress();
        private SyncProgress _documentariesProgress = new SyncProgress();
        private SyncProgress _docuSeriesProgress = new SyncProgress();
        private SyncProgress _seriesProgress = new SyncProgress();
        private SyncProgress _episodeProgress = new SyncProgress();
        private SyncProgress _retryProgress = new SyncProgress();

        private static void ReportTaskProgress(SyncProgress syncProgress, IProgress<double> taskProgress)
        {
            if (taskProgress == null) return;
            taskProgress.Report(SyncReporting.GetTaskPercent(syncProgress));
        }

        private int ObserveCompleteCatalog(string contentRoot, IEnumerable<string> catalogKeys)
        {
            var ordered = catalogKeys
                .Where(k => !string.IsNullOrEmpty(k))
                .OrderBy(k => k, StringComparer.Ordinal)
                .ToArray();
            string fingerprint;
            using (var sha = SHA256.Create())
            {
                var bytes = Encoding.UTF8.GetBytes(string.Join("\n", ordered));
                fingerprint = Convert.ToBase64String(sha.ComputeHash(bytes));
            }

            lock (_catalogObservationLock)
            {
                CatalogObservation observation;
                if (!_catalogObservations.TryGetValue(contentRoot, out observation) ||
                    !string.Equals(observation.Fingerprint, fingerprint, StringComparison.Ordinal))
                {
                    observation = new CatalogObservation
                    {
                        Fingerprint = fingerprint,
                        ConsecutiveCompleteRuns = 1,
                    };
                    _catalogObservations[contentRoot] = observation;
                }
                else
                {
                    observation.ConsecutiveCompleteRuns++;
                }

                _logger.Info(
                    "Complete catalog observation for {0}: {1} consecutive identical run(s)",
                    contentRoot,
                    observation.ConsecutiveCompleteRuns);
                return observation.ConsecutiveCompleteRuns;
            }
        }

        private int ObserveCompleteSeriesCatalog(
            PluginConfiguration config,
            IEnumerable<long> seriesIds,
            bool isDocuSeries)
        {
            var ordered = seriesIds
                .Distinct()
                .OrderBy(id => id)
                .Select(id => id.ToString(CultureInfo.InvariantCulture))
                .ToArray();
            string fingerprint;
            using (var sha = SHA256.Create())
            {
                fingerprint = Convert.ToBase64String(
                    sha.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n", ordered))));
            }

            // DocuSeries uses a temporary series-shaped configuration whose generic
            // Series* fields are copied back to the DocuSeries* fields by its task/API.
            var json = config.SeriesCatalogObservationJson;
            PersistentCatalogObservation observation = null;
            if (!string.IsNullOrWhiteSpace(json))
            {
                try
                {
                    observation = STJ.JsonSerializer.Deserialize<PersistentCatalogObservation>(json, JsonOptions);
                }
                catch
                {
                    observation = null;
                }
            }

            if (observation == null ||
                !string.Equals(observation.Fingerprint, fingerprint, StringComparison.Ordinal))
            {
                observation = new PersistentCatalogObservation
                {
                    Fingerprint = fingerprint,
                    ConsecutiveCompleteRuns = 1,
                    LastObservedUtc = DateTime.UtcNow,
                };
            }
            else
            {
                observation.ConsecutiveCompleteRuns++;
                observation.LastObservedUtc = DateTime.UtcNow;
            }

            var serialized = STJ.JsonSerializer.Serialize(observation, JsonOptions);
            config.SeriesCatalogObservationJson = serialized;

            _logger.Info(
                "[catalog endpoint] Complete {0} catalog snapshot: {1} records, {2} consecutive identical run(s)",
                isDocuSeries ? "DocuSeries" : "TV Shows",
                ordered.Length,
                observation.ConsecutiveCompleteRuns);
            return observation.ConsecutiveCompleteRuns;
        }

        internal static string NormalizeStreamUrl(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;

            var normalized = value.Trim().TrimStart('\uFEFF');
            Uri uri;
            if (!Uri.TryCreate(normalized, UriKind.Absolute, out uri))
                return normalized;

            var builder = new UriBuilder(uri)
            {
                Scheme = uri.Scheme.ToLowerInvariant(),
                Host = uri.Host.ToLowerInvariant(),
            };
            if ((builder.Scheme == Uri.UriSchemeHttp && builder.Port == 80) ||
                (builder.Scheme == Uri.UriSchemeHttps && builder.Port == 443))
                builder.Port = -1;

            return builder.Uri.AbsoluteUri;
        }

        private static bool TryParseStreamUrl(string value, out StreamUrlParts parts)
        {
            parts = null;
            Uri uri;
            if (!Uri.TryCreate(value?.Trim().TrimStart('\uFEFF'), UriKind.Absolute, out uri))
                return false;

            var segments = uri.AbsolutePath
                .Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(Uri.UnescapeDataString)
                .ToArray();
            var kindIndex = Array.FindLastIndex(
                segments,
                segment => string.Equals(segment, "series", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(segment, "movie", StringComparison.OrdinalIgnoreCase));
            if (kindIndex < 0 || segments.Length < kindIndex + 4)
                return false;

            var streamFile = segments[segments.Length - 1];
            var extensionIndex = streamFile.LastIndexOf('.');
            parts = new StreamUrlParts
            {
                Uri = uri,
                Prefix = string.Join("/", segments.Take(kindIndex)),
                Kind = segments[kindIndex],
                Username = segments[kindIndex + 1],
                Password = segments[kindIndex + 2],
                StreamId = extensionIndex > 0 ? streamFile.Substring(0, extensionIndex) : streamFile,
                Extension = extensionIndex > 0 ? streamFile.Substring(extensionIndex + 1) : string.Empty,
            };
            return true;
        }

        internal static StreamUrlChangeKind ClassifyStreamUrlChange(string currentUrl, string intendedUrl)
        {
            if (string.Equals(
                NormalizeStreamUrl(currentUrl),
                NormalizeStreamUrl(intendedUrl),
                StringComparison.Ordinal))
                return StreamUrlChangeKind.None;

            StreamUrlParts current;
            StreamUrlParts intended;
            if (!TryParseStreamUrl(currentUrl, out current) ||
                !TryParseStreamUrl(intendedUrl, out intended))
                return StreamUrlChangeKind.Other;

            var result = StreamUrlChangeKind.None;
            if (!string.Equals(current.Uri.Scheme, intended.Uri.Scheme, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(current.Uri.Host, intended.Uri.Host, StringComparison.OrdinalIgnoreCase) ||
                current.Uri.Port != intended.Uri.Port)
                result |= StreamUrlChangeKind.Endpoint;
            if (!string.Equals(current.Username, intended.Username, StringComparison.Ordinal) ||
                !string.Equals(current.Password, intended.Password, StringComparison.Ordinal))
                result |= StreamUrlChangeKind.Credentials;
            if (!string.Equals(current.StreamId, intended.StreamId, StringComparison.Ordinal))
                result |= StreamUrlChangeKind.StreamId;
            if (!string.Equals(current.Extension, intended.Extension, StringComparison.OrdinalIgnoreCase))
                result |= StreamUrlChangeKind.Extension;
            if (!string.Equals(current.Prefix, intended.Prefix, StringComparison.Ordinal) ||
                !string.Equals(current.Kind, intended.Kind, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(current.Uri.Query, intended.Uri.Query, StringComparison.Ordinal) ||
                !string.Equals(current.Uri.Fragment, intended.Uri.Fragment, StringComparison.Ordinal))
                result |= StreamUrlChangeKind.Other;

            return result == StreamUrlChangeKind.None ? StreamUrlChangeKind.Other : result;
        }

        internal static StrmWriteResult WriteStrmIfChanged(
            string path,
            string intendedUrl,
            StreamUrlChangeStats changeStats = null)
        {
            if (File.Exists(path))
            {
                var currentUrl = File.ReadAllText(path);
                if (string.Equals(
                    NormalizeStreamUrl(currentUrl),
                    NormalizeStreamUrl(intendedUrl),
                    StringComparison.Ordinal))
                    return StrmWriteResult.Unchanged;

                changeStats?.Record(currentUrl, intendedUrl);
                File.WriteAllText(path, intendedUrl);
                return StrmWriteResult.Changed;
            }

            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(path, intendedUrl);
            return StrmWriteResult.Added;
        }

        private static bool IsExistingStrmUrlCurrent(string path, string intendedUrl)
        {
            if (!File.Exists(path)) return false;
            try
            {
                return string.Equals(
                    NormalizeStreamUrl(File.ReadAllText(path)),
                    NormalizeStreamUrl(intendedUrl),
                    StringComparison.Ordinal);
            }
            catch
            {
                return false;
            }
        }

        private void LogStreamUrlChangeSummary(string contentType, StreamUrlChangeStats stats)
        {
            if (stats == null || Volatile.Read(ref stats.Total) == 0) return;

            _logger.Info(
                "{0} STRM URL changes (privacy-safe; categories may overlap): total={1}, endpoint={2}, credentials={3}, stream-id={4}, extension={5}, other={6}",
                contentType,
                Volatile.Read(ref stats.Total),
                Volatile.Read(ref stats.Endpoint),
                Volatile.Read(ref stats.Credentials),
                Volatile.Read(ref stats.StreamId),
                Volatile.Read(ref stats.Extension),
                Volatile.Read(ref stats.Other));
        }

        private void CompleteSyncAndCoalesceLibraryScan(
            string contentType,
            string changedLibraryPath,
            params SyncProgress[] progressItems)
        {
            var changed = progressItems != null && progressItems.Any(p => p != null &&
                (Volatile.Read(ref p.Added) > 0 ||
                 Volatile.Read(ref p.Changed) > 0 ||
                 Volatile.Read(ref p.NfoChanged) > 0 ||
                 Volatile.Read(ref p.MetadataDirectoriesDeleted) > 0 ||
                 Volatile.Read(ref p.Deleted) > 0));

            lock (_libraryScanLock)
            {
                if (changed)
                {
                    _libraryScanPending = true;
                    if (!string.IsNullOrWhiteSpace(changedLibraryPath))
                        _pendingLibraryRefreshPaths.Add(Path.GetFullPath(changedLibraryPath));
                    _logger.Info(
                        "{0} sync changed files; a targeted Emby refresh is pending after a {1}-minute sync quiet period",
                        contentType,
                        (int)LibraryScanQuietPeriod.TotalMinutes);
                }

                // An unchanged task still advances the automatic sequence, so it
                // postpones a pending scan until that task has also completed.
                if (!_libraryScanPending) return;

                if (_libraryScanTimer == null)
                    _libraryScanTimer = new Timer(FlushCoalescedLibraryScan, null, Timeout.Infinite, Timeout.Infinite);

                _libraryScanTimer.Change(LibraryScanQuietPeriod, Timeout.InfiniteTimeSpan);
            }
        }

        private static void RecordNfoWrite(SyncProgress progress, bool existedBefore)
        {
            if (progress == null) return;
            Interlocked.Increment(ref progress.NfoChanged);
            if (existedBefore)
                Interlocked.Increment(ref progress.NfoUpdated);
            else
                Interlocked.Increment(ref progress.NfoAdded);
        }

        private static void RecordMetadataCleanup(
            SyncProgress progress,
            MetadataCleanupResult cleanup)
        {
            if (progress == null || cleanup == null) return;
            if (cleanup.NfoFilesRemoved > 0)
            {
                Interlocked.Add(ref progress.NfoChanged, cleanup.NfoFilesRemoved);
                Interlocked.Add(ref progress.NfoDeleted, cleanup.NfoFilesRemoved);
            }
            if (cleanup.DirectoriesRemoved > 0)
                Interlocked.Add(ref progress.MetadataDirectoriesDeleted, cleanup.DirectoriesRemoved);
        }

        private void LogNfoChangeSummary(string contentType, params SyncProgress[] progressItems)
        {
            if (progressItems == null) return;
            var added = progressItems.Where(p => p != null).Sum(p => Volatile.Read(ref p.NfoAdded));
            var updated = progressItems.Where(p => p != null).Sum(p => Volatile.Read(ref p.NfoUpdated));
            var deleted = progressItems.Where(p => p != null).Sum(p => Volatile.Read(ref p.NfoDeleted));
            var directoriesDeleted = progressItems
                .Where(p => p != null)
                .Sum(p => Volatile.Read(ref p.MetadataDirectoriesDeleted));
            if (added == 0 && updated == 0 && deleted == 0 && directoriesDeleted == 0) return;

            _logger.Info(
                "{0} metadata changes: {1} NFO added, {2} updated, {3} deleted; {4} metadata-only/empty directories deleted",
                contentType,
                added,
                updated,
                deleted,
                directoriesDeleted);
        }

        private void FlushCoalescedLibraryScan(object state)
        {
            lock (_libraryScanLock)
            {
                if (!_libraryScanPending) return;

                if (_targetedLibraryRefreshRunning ||
                    _movieProgress.IsRunning ||
                    _documentariesProgress.IsRunning ||
                    _seriesProgress.IsRunning ||
                    _docuSeriesProgress.IsRunning ||
                    _retryProgress.IsRunning)
                {
                    _logger.Info(
                        "Targeted Emby refresh remains pending because an XC2EMBY sync or refresh is still running; checking again in {0} minutes",
                        (int)ActiveSyncScanRetryDelay.TotalMinutes);
                    _libraryScanTimer.Change(ActiveSyncScanRetryDelay, Timeout.InfiniteTimeSpan);
                    return;
                }

                try
                {
                    var host = Plugin.InstanceOrNull?.ApplicationHost;
                    var libraryManager = host?.Resolve<MediaBrowser.Controller.Library.ILibraryManager>();
                    if (libraryManager == null)
                    {
                        _logger.Warn("XC2EMBY changed files, but ILibraryManager was unavailable; the targeted refresh remains pending");
                        _libraryScanTimer.Change(ActiveSyncScanRetryDelay, Timeout.InfiniteTimeSpan);
                        return;
                    }

                    if (libraryManager.IsScanRunning)
                    {
                        _logger.Info(
                            "Targeted Emby refresh is waiting for the active library scan; checking again in {0} minutes",
                            (int)ActiveSyncScanRetryDelay.TotalMinutes);
                        _libraryScanTimer.Change(ActiveSyncScanRetryDelay, Timeout.InfiniteTimeSpan);
                        return;
                    }

                    var refreshPaths = _pendingLibraryRefreshPaths.ToArray();
                    if (refreshPaths.Length == 0)
                    {
                        _libraryScanPending = false;
                        return;
                    }

                    string refreshBlockReason;
                    if (TryGetEmbyRefreshBlockReason(host, libraryManager, refreshPaths, out refreshBlockReason))
                    {
                        _logger.Info(
                            "Targeted Emby refresh remains pending because {0}; checking again in {1} minutes",
                            refreshBlockReason,
                            (int)ActiveSyncScanRetryDelay.TotalMinutes);
                        _libraryScanTimer.Change(ActiveSyncScanRetryDelay, Timeout.InfiniteTimeSpan);
                        return;
                    }

                    _pendingLibraryRefreshPaths.Clear();
                    _libraryScanPending = false;
                    _targetedLibraryRefreshRunning = true;
                    _logger.Info(
                        "XC2EMBY sync sequence is quiet; starting targeted Emby refresh for {0} changed library root(s): {1}",
                        refreshPaths.Length,
                        string.Join(", ", refreshPaths.Select(Path.GetFileName)));

                    _ = Task.Run(() => RunTargetedLibraryRefreshAsync(libraryManager, refreshPaths));
                }
                catch (Exception ex)
                {
                    _logger.Warn("The targeted Emby refresh could not be started and remains pending: {0}", ex.Message);
                    _libraryScanTimer.Change(ActiveSyncScanRetryDelay, Timeout.InfiniteTimeSpan);
                }
            }
        }

        private bool TryGetEmbyRefreshBlockReason(
            MediaBrowser.Common.IApplicationHost host,
            MediaBrowser.Controller.Library.ILibraryManager libraryManager,
            string[] refreshPaths,
            out string reason)
        {
            reason = null;
            var targetFolders = refreshPaths
                .Select(path => libraryManager.FindByPath(path, true) as Folder)
                .Where(folder => folder != null)
                .ToArray();

            try
            {
                var providerManager = host.Resolve<IProviderManager>();
                if (providerManager != null)
                {
                    var targetIds = new HashSet<long>(targetFolders.Select(folder => folder.InternalId));
                    var activeTargetIds = targetFolders
                        .Where(folder => providerManager.GetRefreshProgress(folder.InternalId).HasValue)
                        .Select(folder => folder.InternalId)
                        .ToArray();
                    var queuedTargetIds = new List<long>();

                    foreach (var queued in providerManager.GetRefreshQueue() ?? new List<Tuple<long, MetadataRefreshOptions>>())
                    {
                        if (targetIds.Contains(queued.Item1))
                        {
                            queuedTargetIds.Add(queued.Item1);
                            continue;
                        }

                        var queuedItem = libraryManager.GetItemById(queued.Item1);
                        if (queuedItem != null && refreshPaths.Any(path => IsSameOrChildPath(path, queuedItem.Path)))
                            queuedTargetIds.Add(queued.Item1);
                    }

                    if (ShouldDeferTargetedLibraryRefresh(
                        libraryManager.IsScanRunning,
                        targetIds,
                        activeTargetIds,
                        queuedTargetIds))
                    {
                        reason = activeTargetIds.Length > 0
                            ? "Emby is already refreshing the same library root"
                            : "Emby has a refresh queued for the same library root";
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                // Emby versions differ in how per-folder work is exposed. Recent
                // NFO activity below remains a conservative fallback.
                _logger.Debug("Could not inspect Emby's per-library refresh queue: {0}", ex.Message);
            }

            var cutoffUtc = DateTime.UtcNow.Subtract(ExternalNfoWriteQuietPeriod);
            foreach (var path in refreshPaths)
            {
                string recentNfo;
                if (TryFindRecentNfoWrite(path, cutoffUtc, out recentNfo))
                {
                    reason = string.Format(
                        CultureInfo.InvariantCulture,
                        "recent NFO activity was detected under {0}",
                        Path.GetFileName(path));
                    return true;
                }
            }

            return false;
        }

        internal static bool ShouldDeferTargetedLibraryRefresh(
            bool globalScanRunning,
            IEnumerable<long> targetFolderIds,
            IEnumerable<long> activeTargetIds,
            IEnumerable<long> queuedTargetIds)
        {
            if (globalScanRunning) return true;
            var targets = new HashSet<long>(targetFolderIds ?? Enumerable.Empty<long>());
            return (activeTargetIds ?? Enumerable.Empty<long>()).Any(targets.Contains) ||
                   (queuedTargetIds ?? Enumerable.Empty<long>()).Any();
        }

        private static bool TryFindRecentNfoWrite(string rootPath, DateTime cutoffUtc, out string recentNfo)
        {
            recentNfo = null;
            if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath)) return false;

            try
            {
                foreach (var path in Directory.EnumerateFiles(rootPath, "*.nfo", SearchOption.AllDirectories))
                {
                    if (File.GetLastWriteTimeUtc(path) < cutoffUtc) continue;
                    recentNfo = path;
                    return true;
                }
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }

            return false;
        }

        private static bool IsSameOrChildPath(string rootPath, string candidatePath)
        {
            if (string.IsNullOrWhiteSpace(rootPath) || string.IsNullOrWhiteSpace(candidatePath)) return false;
            var root = Path.GetFullPath(rootPath)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var candidate = Path.GetFullPath(candidatePath)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(root, candidate, StringComparison.OrdinalIgnoreCase)) return true;
            return candidate.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                   candidate.StartsWith(root + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        private async Task RunTargetedLibraryRefreshAsync(
            MediaBrowser.Controller.Library.ILibraryManager libraryManager,
            string[] refreshPaths)
        {
            var failedPaths = new List<string>();
            try
            {
                foreach (var path in refreshPaths)
                {
                    try
                    {
                        var folder = libraryManager.FindByPath(path, true) as Folder;
                        if (folder == null)
                        {
                            failedPaths.Add(path);
                            _logger.Warn("Targeted Emby refresh could not find a configured library folder for {0}", path);
                            continue;
                        }

                        var options = new MetadataRefreshOptions(BaseItem.FileSystem)
                        {
                            EnableRemoteContentProbe = false,
                            EnableSubtitleDownloading = false,
                            EnableThumbnailImageExtraction = false,
                        };

                        await folder.ValidateChildren(
                            new Progress<double>(),
                            CancellationToken.None,
                            options,
                            true).ConfigureAwait(false);
                        _logger.Info("Targeted Emby refresh completed for {0}", path);
                    }
                    catch (Exception ex)
                    {
                        failedPaths.Add(path);
                        _logger.Warn("Targeted Emby refresh failed for {0}: {1}", path, ex.Message);
                    }
                }
            }
            finally
            {
                lock (_libraryScanLock)
                {
                    _targetedLibraryRefreshRunning = false;
                    foreach (var failedPath in failedPaths)
                        _pendingLibraryRefreshPaths.Add(failedPath);

                    if (failedPaths.Count > 0)
                    {
                        _libraryScanPending = true;
                        _libraryScanTimer.Change(ActiveSyncScanRetryDelay, Timeout.InfiniteTimeSpan);
                    }
                    else if (_libraryScanPending || _pendingLibraryRefreshPaths.Count > 0)
                    {
                        _libraryScanPending = true;
                        _libraryScanTimer.Change(LibraryScanQuietPeriod, Timeout.InfiniteTimeSpan);
                    }
                }
            }
        }

        public StrmSyncService(ILogger logger, HttpClient httpClient = null, string seriesDetailCachePath = null, string vodDetailCachePath = null, string nfoOwnershipPath = null)
        {
            _logger = logger;
            _tmdbLookupService = new TmdbLookupService(logger);
            _httpClient = httpClient ?? SharedHttpClient;
            _nfoOwnershipRoot = nfoOwnershipPath;
            if (!string.IsNullOrWhiteSpace(seriesDetailCachePath))
                _seriesDetailCache = new SeriesDetailDiskCache(seriesDetailCachePath);
            if (!string.IsNullOrWhiteSpace(vodDetailCachePath))
                _vodDetailCache = new VodDetailDiskCache(vodDetailCachePath);
        }

        private NfoOwnershipState OpenNfoOwnership(PluginConfiguration config, string folder, string itemScope)
            => new NfoOwnershipState(_nfoOwnershipRoot, folder,
                STJ.JsonSerializer.Serialize(new[] { config.BaseUrl, config.Username, config.Password, itemScope }),
                message => _logger.Warn("{0}", message));

        /// <summary>
        /// Computes a stable hash of a series' episode URLs for change detection.
        /// The hash covers episode ID + extension for each episode, sorted by season+episode
        /// to be order-independent of the JSON layout.
        /// </summary>
        internal static string ComputeSeriesEpisodeHash(Dictionary<string, List<EpisodeInfo>> episodes)
        {
            var sb = new StringBuilder();
            foreach (var seasonEntry in episodes.OrderBy(e => e.Key))
            {
                foreach (var ep in seasonEntry.Value.OrderBy(e => e.Season).ThenBy(e => e.EpisodeNum))
                {
                    sb.Append(ep.Id);
                    sb.Append('.');
                    sb.Append(ep.ContainerExtension ?? "mp4");
                    sb.Append(':').Append(EpisodeNumbering.Season(seasonEntry.Key, ep));
                    sb.Append(':').Append(EpisodeNumbering.Number(ep));
                    sb.Append('|');
                }
            }

            using (var sha = SHA256.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
                return BitConverter.ToString(bytes).Replace("-", string.Empty).ToLowerInvariant();
            }
        }

        /// <summary>
        /// Combines the provider episode identity with the connection settings that are
        /// embedded in each STRM. Only the SHA-256 result is persisted; credentials are
        /// never written to diagnostics or stored separately.
        /// </summary>
        internal static string ComputeSeriesSyncFingerprint(
            Dictionary<string, List<EpisodeInfo>> episodes,
            PluginConfiguration config)
        {
            var episodeHash = ComputeSeriesEpisodeHash(episodes);
            var metadataHash = config?.EnableNfoFiles == true
                ? ComputeSeriesNfoMetadataHash(episodes)
                : string.Empty;
            var baseUrl = NormalizeStreamUrl(config?.BaseUrl ?? string.Empty);
            var username = config?.Username ?? string.Empty;
            var password = config?.Password ?? string.Empty;
            var value = string.Format(
                CultureInfo.InvariantCulture,
                "{0}:{1}|{2}:{3}|{4}:{5}|{6}:{7}|{8}:{9}",
                episodeHash.Length, episodeHash,
                baseUrl.Length, baseUrl,
                username.Length, username,
                password.Length, password,
                metadataHash.Length, metadataHash);

            using (var sha = SHA256.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(value));
                return BitConverter.ToString(bytes).Replace("-", string.Empty).ToLowerInvariant();
            }
        }

        /// <summary>
        /// Fingerprints every setting that can change the destination path, STRM URL,
        /// local filtering, or required NFO output. Credentials are represented only by
        /// the final SHA-256 value and are never persisted or logged in plain text.
        /// </summary>
        internal static string ComputeSeriesFastPathSettingsHash(PluginConfiguration config)
        {
            var sb = new StringBuilder();
            AppendFingerprintValue(sb, NormalizeStreamUrl(config?.BaseUrl ?? string.Empty));
            AppendFingerprintValue(sb, config?.Username);
            AppendFingerprintValue(sb, config?.Password);
            AppendFingerprintValue(sb, config?.SeriesRootFolderName);
            AppendFingerprintValue(sb, config?.SeriesFolderMode);
            AppendFingerprintValue(sb, config?.SeriesFolderMappings);
            AppendFingerprintValue(sb, config?.EnableContentNameCleaning == true ? "1" : "0");
            AppendFingerprintValue(sb, config?.ContentRemoveTerms);
            AppendFingerprintValue(sb, config?.EnableSeriesIdFolderNaming == true ? "1" : "0");
            AppendFingerprintValue(sb, config?.EnableSeriesMetadataLookup == true ? "1" : "0");
            AppendFingerprintValue(sb, config?.TvdbFolderIdOverrides);
            AppendFingerprintValue(sb, config?.EnableGenreBasedLibraryRouting == true ? "1" : "0");
            AppendFingerprintValue(sb, config?.EnableNfoFiles == true ? "1" : "0");
            AppendFingerprintValue(sb, config?.EnableLocalMediaFilter == true ? "1" : "0");
            AppendFingerprintValue(
                sb,
                config == null
                    ? string.Empty
                    : config.StrmNamingVersion.ToString(CultureInfo.InvariantCulture));
            AppendFingerprintValue(
                sb,
                CurrentSeriesFastPathAlgorithmVersion.ToString(CultureInfo.InvariantCulture));
            AppendFingerprintValue(
                sb,
                config?.SelectedSeriesCategoryIds == null
                    ? string.Empty
                    : string.Join(",", config.SelectedSeriesCategoryIds.OrderBy(id => id)));

            using (var sha = SHA256.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
                return BitConverter.ToString(bytes).Replace("-", string.Empty).ToLowerInvariant();
            }
        }

        internal static bool IsSeriesFullVerificationDue(long lastVerificationUtcTicks, DateTime utcNow)
        {
            if (lastVerificationUtcTicks <= 0) return true;
            try
            {
                var lastVerificationUtc = new DateTime(lastVerificationUtcTicks, DateTimeKind.Utc);
                if (lastVerificationUtc > utcNow) return true;
                return utcNow - lastVerificationUtc >= SeriesFullVerificationInterval;
            }
            catch (ArgumentOutOfRangeException)
            {
                return true;
            }
        }

        internal static bool CanUseSeriesDeltaFastPath(
            bool smartSkipEnabled,
            long lastCatalogTimestamp,
            long seriesTimestamp,
            bool hasEpisodeCheckpoint,
            bool settingsMatch,
            bool fullVerificationDue,
            int existingStrmCount,
            bool requiredNfosPresent)
        {
            return smartSkipEnabled &&
                   lastCatalogTimestamp > 0 &&
                   seriesTimestamp > 0 &&
                   seriesTimestamp <= lastCatalogTimestamp &&
                   hasEpisodeCheckpoint &&
                   settingsMatch &&
                   !fullVerificationDue &&
                   existingStrmCount > 0 &&
                   requiredNfosPresent;
        }

        internal static string[] FindExistingSeriesFilesForFastPath(
            string strmLibraryPath,
            string subFolder,
            string seriesName)
        {
            var parent = Path.Combine(strmLibraryPath, subFolder);
            if (!Directory.Exists(parent)) return new string[0];

            try
            {
                var matchingDirectories = Directory.GetDirectories(
                        parent,
                        seriesName + "*",
                        SearchOption.TopDirectoryOnly)
                    .Where(path =>
                    {
                        var folderName = Path.GetFileName(path);
                        return string.Equals(folderName, seriesName, StringComparison.OrdinalIgnoreCase) ||
                               folderName.StartsWith(seriesName + " [", StringComparison.OrdinalIgnoreCase);
                    })
                    .ToArray();

                // Multiple matching folders are ambiguous (for example separate TMDB
                // records with the same title). Let the normal detail path resolve them.
                if (matchingDirectories.Length != 1) return new string[0];
                return Directory.GetFiles(matchingDirectories[0], "*.strm", SearchOption.AllDirectories);
            }
            catch (IOException)
            {
                return new string[0];
            }
            catch (UnauthorizedAccessException)
            {
                return new string[0];
            }
        }

        internal static bool RequiredSeriesNfosPresent(string[] strmPaths, bool nfoEnabled)
        {
            if (!nfoEnabled) return true;
            if (strmPaths == null || strmPaths.Length == 0) return false;
            var seasonDirectory = Path.GetDirectoryName(strmPaths[0]);
            var seriesDirectory = string.IsNullOrWhiteSpace(seasonDirectory)
                ? null
                : Directory.GetParent(seasonDirectory)?.FullName;
            return !string.IsNullOrWhiteSpace(seriesDirectory) &&
                   File.Exists(Path.Combine(seriesDirectory, "tvshow.nfo")) &&
                   strmPaths.All(path => File.Exists(Path.ChangeExtension(path, ".nfo")));
        }

        internal static bool ExistingSeriesStrmMatchesSettings(
            string strmPath,
            PluginConfiguration config)
        {
            if (string.IsNullOrWhiteSpace(strmPath) || config == null) return false;
            try
            {
                var currentUrl = File.ReadAllText(strmPath);
                StreamUrlParts current;
                if (!TryParseStreamUrl(currentUrl, out current) ||
                    !string.Equals(current.Kind, "series", StringComparison.OrdinalIgnoreCase))
                    return false;

                var intendedUrl = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}/series/{1}/{2}/{3}.{4}",
                    config.BaseUrl,
                    config.Username,
                    config.Password,
                    current.StreamId,
                    current.Extension);
                return ClassifyStreamUrlChange(currentUrl, intendedUrl) == StreamUrlChangeKind.None;
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static string ComputeSeriesNfoMetadataHash(
            Dictionary<string, List<EpisodeInfo>> episodes)
        {
            var sb = new StringBuilder();
            foreach (var seasonEntry in episodes.OrderBy(entry => entry.Key))
            {
                foreach (var episode in seasonEntry.Value
                    .OrderBy(value => value.Season)
                    .ThenBy(value => value.EpisodeNum))
                {
                    AppendFingerprintValue(sb, episode.Id.ToString(CultureInfo.InvariantCulture));
                    AppendFingerprintValue(sb, NfoWriter.EpisodeMetadataFingerprint(
                        episode.Title, EpisodeNumbering.Season(seasonEntry.Key, episode),
                        EpisodeNumbering.Number(episode), episode));
                }
            }

            using (var sha = SHA256.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
                return BitConverter.ToString(bytes).Replace("-", string.Empty).ToLowerInvariant();
            }
        }

        private static void AppendFingerprintValue(StringBuilder sb, string value)
        {
            value = value ?? string.Empty;
            sb.Append(value.Length).Append(':').Append(value).Append('|');
        }

        /// <summary>
        /// Computes a stable hash of the channel list for change detection.
        /// </summary>
        internal static string ComputeChannelListHash(List<LiveStreamInfo> channels)
        {
            var sorted = channels.OrderBy(c => c.StreamId);
            var sb = new StringBuilder();
            foreach (var c in sorted)
            {
                sb.Append(c.StreamId);
                sb.Append(':');
                sb.Append(c.Name ?? string.Empty);
                sb.Append(':');
                sb.Append(c.EpgChannelId ?? string.Empty);
                sb.Append(':');
                sb.Append(c.CategoryId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty);
                sb.Append('|');
            }

            using (var sha = SHA256.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
                return BitConverter.ToString(bytes).Replace("-", string.Empty).ToLowerInvariant();
            }
        }

        internal static Dictionary<string, string> DeserializeEpisodeHashes(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return new Dictionary<string, string>();
            try
            {
                return STJ.JsonSerializer.Deserialize<Dictionary<string, string>>(json)
                       ?? new Dictionary<string, string>();
            }
            catch
            {
                return new Dictionary<string, string>();
            }
        }

        internal static string SerializeEpisodeHashes(ConcurrentDictionary<string, string> hashes)
        {
            if (hashes == null || hashes.IsEmpty)
                return string.Empty;
            return STJ.JsonSerializer.Serialize(hashes);
        }
        internal static SeriesCategorySnapshot DeserializeSeriesCategorySnapshot(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return new SeriesCategorySnapshot();

            try
            {
                var snapshot = STJ.JsonSerializer.Deserialize<SeriesCategorySnapshot>(json, JsonOptions)
                               ?? new SeriesCategorySnapshot();
                snapshot.SelectedCategoryIds = snapshot.SelectedCategoryIds ?? new int[0];
                snapshot.Series = snapshot.Series ??
                    new Dictionary<string, SeriesCategoryPathState>();
                return snapshot;
            }
            catch
            {
                return new SeriesCategorySnapshot();
            }
        }

        internal static string SerializeSeriesCategorySnapshot(SeriesCategorySnapshot snapshot)
        {
            if (snapshot == null) return string.Empty;
            return STJ.JsonSerializer.Serialize(snapshot, JsonOptions);
        }

        internal static SeriesCategorySnapshot UpdateSeriesCategorySnapshot(
            SeriesCategorySnapshot previous,
            IEnumerable<int> currentSelectedCategoryIds,
            IDictionary<string, SeriesCategoryPathState> currentAssignments,
            IEnumerable<int> handledRemovedCategoryIds)
        {
            previous = previous ?? new SeriesCategorySnapshot();
            var handled = new HashSet<int>(
                handledRemovedCategoryIds ?? Enumerable.Empty<int>());
            var current = currentAssignments ??
                new Dictionary<string, SeriesCategoryPathState>();
            var nextSeries = new Dictionary<string, SeriesCategoryPathState>();

            foreach (var item in previous.Series ??
                new Dictionary<string, SeriesCategoryPathState>())
            {
                var state = item.Value;
                if (state == null) continue;
                if (handled.Contains(state.CategoryId) && !current.ContainsKey(item.Key))
                    continue;
                nextSeries[item.Key] = new SeriesCategoryPathState
                {
                    SeriesId = state.SeriesId,
                    CategoryId = state.CategoryId,
                    RelativeDirectory = state.RelativeDirectory ?? string.Empty,
                };
            }

            foreach (var item in current)
            {
                var state = item.Value;
                if (state == null) continue;
                nextSeries[item.Key] = new SeriesCategoryPathState
                {
                    SeriesId = state.SeriesId,
                    CategoryId = state.CategoryId,
                    RelativeDirectory = state.RelativeDirectory ?? string.Empty,
                };
            }

            var selected = new HashSet<int>(
                previous.SelectedCategoryIds ?? new int[0]);
            selected.UnionWith(currentSelectedCategoryIds ?? Enumerable.Empty<int>());
            selected.ExceptWith(handled);

            return new SeriesCategorySnapshot
            {
                SelectedCategoryIds = selected.OrderBy(id => id).ToArray(),
                Series = nextSeries,
            };
        }


        internal static ConcurrentDictionary<string, string> DeserializeMovieTmdbCache(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                var values = STJ.JsonSerializer.Deserialize<Dictionary<string, string>>(json)
                             ?? new Dictionary<string, string>();
                return new ConcurrentDictionary<string, string>(values, StringComparer.OrdinalIgnoreCase);
            }
            catch
            {
                return new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }
        }

        internal static string SerializeMovieTmdbCache(ConcurrentDictionary<string, string> cache)
        {
            if (cache == null || cache.IsEmpty)
                return string.Empty;

            return STJ.JsonSerializer.Serialize(cache);
        }

        internal static ConcurrentDictionary<string, VodGenreCacheEntry> DeserializeVodGenreCache(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return new ConcurrentDictionary<string, VodGenreCacheEntry>(StringComparer.OrdinalIgnoreCase);

            try
            {
                var values = STJ.JsonSerializer.Deserialize<Dictionary<string, VodGenreCacheEntry>>(json)
                             ?? new Dictionary<string, VodGenreCacheEntry>();
                return new ConcurrentDictionary<string, VodGenreCacheEntry>(values, StringComparer.OrdinalIgnoreCase);
            }
            catch
            {
                return new ConcurrentDictionary<string, VodGenreCacheEntry>(StringComparer.OrdinalIgnoreCase);
            }
        }

        internal static string SerializeVodGenreCache(ConcurrentDictionary<string, VodGenreCacheEntry> cache)
        {
            if (cache == null || cache.IsEmpty)
                return string.Empty;

            return STJ.JsonSerializer.Serialize(cache);
        }

        internal static bool IsDocumentaryMovieGenre(string genre)
        {
            return !string.IsNullOrWhiteSpace(genre) &&
                   genre.IndexOf("Documentary", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        internal static bool IsDocuSeriesGenre(string genre)
        {
            return !string.IsNullOrWhiteSpace(genre) &&
                   (genre.IndexOf("Documentary", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    genre.IndexOf("Reality", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        internal static bool ShouldIncludeVodForGenreRouting(string genre, bool isDocumentaries)
        {
            var isDocumentary = IsDocumentaryMovieGenre(genre);
            return isDocumentaries ? isDocumentary : !isDocumentary;
        }

        internal static string GetMovieRootFolderName(PluginConfiguration config)
        {
            var value = config?.MovieRootFolderName;
            if (string.IsNullOrWhiteSpace(value)) return "Movies";
            value = value.Trim();
            return Path.IsPathRooted(value) ? value : SanitizeFileName(value);
        }

        internal static string GetSeriesRootFolderName(PluginConfiguration config)
        {
            var value = config?.SeriesRootFolderName;
            if (string.IsNullOrWhiteSpace(value)) return "TV Shows";
            value = value.Trim();
            return Path.IsPathRooted(value) ? value : SanitizeFileName(value);
        }

        internal static string GetDocumentaryRootFolderName(PluginConfiguration config)
        {
            var value = config?.DocumentaryRootFolderName;
            if (string.IsNullOrWhiteSpace(value)) return "Documentaries";
            value = value.Trim();
            return Path.IsPathRooted(value) ? value : SanitizeFileName(value);
        }

        internal static string GetDocuSeriesRootFolderName(PluginConfiguration config)
        {
            var value = config?.DocuSeriesRootFolderName;
            if (string.IsNullOrWhiteSpace(value)) return "Docu Series";
            value = value.Trim();
            return Path.IsPathRooted(value) ? value : SanitizeFileName(value);
        }

        public SyncProgress MovieProgress        => _movieProgress;
        public SyncProgress DocumentariesProgress => _documentariesProgress;
        public SyncProgress DocuSeriesProgress   => _docuSeriesProgress;
        public SyncProgress SeriesProgress       => _seriesProgress;
        public SyncProgress RetryProgress        => _retryProgress;
        public bool IsAnySyncRunning =>
            _movieProgress.IsRunning ||
            _documentariesProgress.IsRunning ||
            _seriesProgress.IsRunning ||
            _docuSeriesProgress.IsRunning ||
            _retryProgress.IsRunning;

        public bool StopActiveSync(string library = null)
        {
            lock (_activeSyncLock)
            {
                // Older callers omit the library. Never guess when two jobs overlap.
                if (string.IsNullOrWhiteSpace(library))
                {
                    if (_activeSyncCancellations.Count != 1) return false;
                    library = _activeSyncCancellations.Keys.First();
                }
                if (!_activeSyncCancellations.TryGetValue(library, out var active) || active.IsCancellationRequested)
                    return false;

                active.Cancel();
                return true;
            }
        }

        internal CancellationTokenSource BeginSyncCancellation(string library, CancellationToken cancellationToken)
        {
            var syncCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            lock (_activeSyncLock)
            {
                _activeSyncCancellations[library] = syncCancellation;
            }

            return syncCancellation;
        }

        internal void EndSyncCancellation(string library, CancellationTokenSource syncCancellation)
        {
            lock (_activeSyncLock)
            {
                if (_activeSyncCancellations.TryGetValue(library, out var active) && ReferenceEquals(active, syncCancellation))
                    _activeSyncCancellations.Remove(library);
            }

            syncCancellation.Dispose();
        }

        public IReadOnlyList<FailedSyncItem> FailedItems
        {
            get { lock (_failedItemsLock) { return _failedItems.ToList(); } }
        }

        public void ClearFailedItems()
        {
            lock (_failedItemsLock)
            {
                _failedItems.Clear();
            }
        }

        // Lazy-loaded from PluginConfiguration.SyncHistoryJson so history survives restarts.
        // Must be called inside _historyLock.
        private List<SyncHistoryEntry> GetOrLoadHistory()
        {
            if (_syncHistory != null) return _syncHistory;

            _syncHistory = new List<SyncHistoryEntry>();
            try
            {
                var json = Plugin.InstanceOrNull?.Configuration?.SyncHistoryJson;
                if (!string.IsNullOrWhiteSpace(json))
                {
                    var loaded = STJ.JsonSerializer.Deserialize<List<SyncHistoryEntry>>(json, JsonOptions);
                    if (loaded != null) _syncHistory.AddRange(loaded);
                }
            }
            catch (Exception ex)
            {
                _logger.Debug("Failed to load sync history from config: {0}", ex.Message);
            }

            return _syncHistory;
        }

        public List<SyncHistoryEntry> GetSyncHistory()
        {
            lock (_historyLock)
            {
                return new List<SyncHistoryEntry>(GetOrLoadHistory());
            }
        }

        public void ClearSyncHistory()
        {
            lock (_historyLock)
            {
                GetOrLoadHistory().Clear();
            }

            try
            {
                Plugin.Instance.Configuration.SyncHistoryJson = string.Empty;
                Plugin.Instance.SaveConfiguration();
            }
            catch (Exception ex)
            {
                _logger.Debug("Failed to clear sync history: {0}", ex.Message);
            }
        }

        /// <summary>
        /// Checks whether the stored STRM naming version is current. If not, resets sync timestamps
        /// so the next run performs a full re-sync and regenerates files with corrected names.
        /// Returns true when a version upgrade was applied (timestamps were reset), false otherwise.
        /// </summary>
        internal bool CheckAndUpgradeNamingVersion(PluginConfiguration config, Action saveConfig)
        {
            if (config.StrmNamingVersion >= CurrentStrmNamingVersion)
                return false;

            _logger.Info("STRM naming version upgraded ({0} → {1}); resetting sync timestamps for full re-sync",
                config.StrmNamingVersion, CurrentStrmNamingVersion);

            config.StrmNamingVersion = CurrentStrmNamingVersion;
            config.LastMovieSyncTimestamp = 0;
            config.LastDocumentarySyncTimestamp = 0;
            config.LastSeriesSyncTimestamp = 0;
            config.LastDocuSeriesSyncTimestamp = 0;
            config.SeriesEpisodeHashesJson = string.Empty;
            config.DocuSeriesEpisodeHashesJson = string.Empty;
            config.SeriesCategorySnapshotJson = string.Empty;
            config.DocuSeriesCategorySnapshotJson = string.Empty;
            config.SeriesFastPathSettingsHash = string.Empty;
            config.DocuSeriesFastPathSettingsHash = string.Empty;
            config.LastSeriesFullVerificationUtcTicks = 0;
            config.LastDocuSeriesFullVerificationUtcTicks = 0;
            config.SeriesPlaybackValidationJson = string.Empty;
            config.DocuSeriesPlaybackValidationJson = string.Empty;
            config.SeriesCatalogObservationJson = string.Empty;
            config.DocuSeriesCatalogObservationJson = string.Empty;
            saveConfig?.Invoke();
            return true;
        }

        public Task SyncMoviesAsync(PluginConfiguration config, CancellationToken cancellationToken, Action saveConfig = null, IProgress<double> taskProgress = null, bool isDocumentaries = false)
        {
            return SyncMoviesWhenReadyAsync(() => config, cancellationToken, saveConfig, taskProgress, isDocumentaries);
        }

        internal Task SyncMoviesWhenReadyAsync(Func<PluginConfiguration> getConfig, CancellationToken cancellationToken, Action saveConfig = null, IProgress<double> taskProgress = null, bool isDocumentaries = false, Action onCompleted = null)
        {
            var name = isDocumentaries ? "Documentaries" : "Movies";
            return _movieSyncQueue.RunAsync(async () =>
            {
                var config = getConfig();
                if (config != null)
                {
                    await SyncMoviesCoreAsync(config, cancellationToken, saveConfig, taskProgress, isDocumentaries).ConfigureAwait(false);
                    onCompleted?.Invoke();
                }
            }, cancellationToken,
                () => _logger.Info("{0} sync queued; waiting for the active movie/documentary sync to finish (not skipped).", name),
                () => _logger.Info("{0} sync wait finished; preparing the run configuration.", name));
        }

        private async Task SyncMoviesCoreAsync(PluginConfiguration config, CancellationToken cancellationToken, Action saveConfig, IProgress<double> taskProgress, bool isDocumentaries, HashSet<long> retryIds = null, HashSet<long> retrySeen = null)
        {
            ApplyUserAgentToSharedClient();
            var mp = new SyncProgress { IsRunning = true, Phase = "Starting movie sync" };
            if (isDocumentaries) _documentariesProgress = mp; else _movieProgress = mp;
            lock (_failedItemsLock) { _failedItems.RemoveAll(i => FailedContentType(i) == (isDocumentaries ? "Documentaries" : "Movies")); }
            var movieSyncStart = DateTime.UtcNow;
            var movieSyncSuccess = true;
            var addedMovieTitles = new List<string>();
            var library = isDocumentaries ? "Documentaries" : "Movies";
            var syncCancellation = BeginSyncCancellation(library, cancellationToken);
            cancellationToken = syncCancellation.Token;

            try
            {
                var folderMappings = FolderMappingParser.Parse(config.MovieFolderMappings);
                if (string.Equals(config.MovieFolderMode, "custom", StringComparison.OrdinalIgnoreCase) &&
                    folderMappings.Count == 0)
                {
                    movieSyncSuccess = false;
                    mp.AbortReason =
                        "Multiple Folders mode is on but no categories are assigned to any folder. " +
                        "Click + Add Folder, name it, use Refresh Categories, tick the VOD categories for that folder, then save plugin settings. " +
                        "Or switch back to Single Folder to use the flat category list.";
                    mp.Phase = "Configuration needed";
                    _logger.Warn("Movie sync aborted: {0}", mp.AbortReason);
                    return;
                }

                if (!TryResolveVodCategoryScope(config, out var sourceCategoryIds))
                {
                    movieSyncSuccess = false;
                    mp.AbortReason = "VOD sync skipped: select at least one source category or explicitly choose All categories.";
                    mp.Phase = "Configuration needed";
                    _logger.Warn("{0}", mp.AbortReason);
                    return;
                }

                EnsureStrmLibraryPath(config.StrmLibraryPath);
                CheckAndUpgradeNamingVersion(config, saveConfig);
                var categoryNames = new Dictionary<int, string>();

                // Fetch category names if needed for folder organization
                if (!string.Equals(config.MovieFolderMode, "single", StringComparison.OrdinalIgnoreCase))
                {
                    mp.Phase = "Fetching VOD categories";
                    var categories = await FetchCategoriesAsync("get_vod_categories", config, cancellationToken).ConfigureAwait(false);
                    foreach (var cat in categories)
                    {
                        categoryNames[cat.CategoryId] = cat.CategoryName;
                    }
                }

                mp.Phase = "Fetching VOD streams";
                var allStreams = await FetchVodStreamsAsync(sourceCategoryIds, config, cancellationToken).ConfigureAwait(false);

                var movieTmdbCache = DeserializeMovieTmdbCache(config.MovieTmdbCacheJson);
                var vodGenreCache = DeserializeVodGenreCache(config.VodGenreCacheJson);
                var fetchedVodDetails = new ConcurrentDictionary<long, VodDetailInfo>();
                var vodDetailFetch = new VodDetailFetchContext();
                if (config.EnableGenreBasedLibraryRouting)
                {
                    mp.Phase = "Classifying VOD genres";
                    allStreams = await FilterVodStreamsByGenreAsync(
                        allStreams,
                        isDocumentaries,
                        config,
                        movieTmdbCache,
                        vodGenreCache,
                        fetchedVodDetails,
                        vodDetailFetch,
                        saveConfig,
                        mp,
                        taskProgress,
                        cancellationToken).ConfigureAwait(false);
                }

                // Delta sync: split into new (not yet synced) and existing
                var lastMovieTs = config.LastMovieSyncTimestamp;
                retrySeen?.UnionWith(allStreams.Select(item => item.StreamId));
                var newStreams = lastMovieTs > 0
                    ? allStreams.Where(m => m.Added > lastMovieTs).ToList()
                    : allStreams;
                var existingStreams = lastMovieTs > 0
                    ? allStreams.Where(m => m.Added <= lastMovieTs).ToList()
                    : new List<VodStreamInfo>();

                _logger.Info("Delta movie sync: {0} new, {1} existing (since timestamp {2})",
                    newStreams.Count, existingStreams.Count, lastMovieTs);

                mp.Total = allStreams.Count;
                mp.Phase = "Writing STRM files";

                // Log TMDB statistics
                if (config.EnableTmdbFolderNaming)
                {
                    var withTmdb = allStreams.Count(m => IsValidTmdbId(m.TmdbId));
                    var without = allStreams.Count - withTmdb;
                    var pct = allStreams.Count > 0 ? (int)(100.0 * withTmdb / allStreams.Count) : 0;
                    _logger.Info("TMDB IDs available: {0}/{1} movies ({2}%){3}",
                        withTmdb, allStreams.Count, pct,
                        config.EnableTmdbFallbackLookup
                            ? string.Format(CultureInfo.InvariantCulture, " — TMDB fallback lookup enabled for {0} movies without IDs", without)
                            : string.Empty);
                }

                _logger.Info("Starting movie STRM sync for {0} streams", allStreams.Count);

                LocalMediaFilter localFilter = null;
                if (config.EnableLocalMediaFilter)
                {
                    mp.Phase = "Scanning Emby library";
                    localFilter = LocalMediaFilterFactory(_logger, config.StrmLibraryPath);
                }

                mp.PreparationTotal = allStreams.Count;
                mp.Prepared = 0;
                mp.IsPreparing = true;
                mp.Phase = isDocumentaries ? "Preparing documentary metadata" : "Preparing movie metadata";
                ReportTaskProgress(mp, taskProgress);

                var enrichMovieTmdbIds = config.EnableLocalMediaFilter ||
                                         config.EnableTmdbFolderNaming ||
                                         config.EnableNfoFiles;
                var movieTmdbCacheChanged = 0;
                var movieTmdbCacheUnsavedAdds = 0;
                var movieTmdbCacheSaveLock = new object();
                if (enrichMovieTmdbIds)
                {
                    var listIds = allStreams.Count(m => IsValidTmdbId(m.TmdbId));
                    var cachedIds = allStreams.Count(m => movieTmdbCache.ContainsKey(m.StreamId.ToString(CultureInfo.InvariantCulture)));
                    _logger.Info("Movie TMDB detail cache: {0}/{1} cached, {2}/{1} present in VOD list",
                        cachedIds, allStreams.Count, listIds);
                }

                var writtenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var locallyFilteredPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var preparedMovies = new ConcurrentBag<MovieSyncCandidate>();

                var urlChangeStats = new StreamUrlChangeStats();
                var moviesRoot = Path.Combine(config.StrmLibraryPath, GetMovieRootFolderName(config));
                var semaphore = new SemaphoreSlim(config.SyncParallelism);

                // Resolve names, provider IDs, target paths, and local-media matches
                // before writing anything. Several Xtream records can resolve to the
                // same filesystem path. A two-phase pass lets a local-media match
                // suppress the entire path and prevents those records racing to
                // rewrite the same STRM with different stream IDs.
                var prepareTasks = allStreams.Select(async movie =>
                {
                    await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
                    try
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var cleanedName = config.EnableContentNameCleaning
                            ? ContentNameCleaner.CleanContentName(movie.Name, config.ContentRemoveTerms)
                            : movie.Name;
                        var movieName = SanitizeFileName(cleanedName);
                        if (string.IsNullOrWhiteSpace(movieName))
                        {
                            Interlocked.Increment(ref mp.Failed);
                            Interlocked.Increment(ref mp.Completed);
                            ReportTaskProgress(mp, taskProgress);
                            return;
                        }

                        VodDetailInfo vodDetail = null;
                        fetchedVodDetails.TryGetValue(movie.StreamId, out vodDetail);
                        var providerTmdbId = IsValidTmdbId(movie.TmdbId) ? movie.TmdbId.Trim() : null;
                        string providerImdbId = null;
                        if (string.IsNullOrEmpty(providerTmdbId) && enrichMovieTmdbIds)
                        {
                            var cacheKey = movie.StreamId.ToString(CultureInfo.InvariantCulture);
                            string cachedTmdbId;
                            if (movieTmdbCache.TryGetValue(cacheKey, out cachedTmdbId) && IsValidTmdbId(cachedTmdbId))
                            {
                                providerTmdbId = cachedTmdbId.Trim();
                            }
                            else
                            {
                                if (vodDetail == null)
                                {
                                    vodDetail = await GetVodDetailForSyncAsync(movie, config, vodDetailFetch, cancellationToken).ConfigureAwait(false);
                                    if (vodDetail != null)
                                        fetchedVodDetails[movie.StreamId] = vodDetail;
                                }
                                providerTmdbId = vodDetail?.TmdbId;
                                providerImdbId = vodDetail?.ImdbId;
                                if (IsValidTmdbId(providerTmdbId))
                                {
                                    movieTmdbCache[cacheKey] = providerTmdbId.Trim();
                                    Interlocked.Exchange(ref movieTmdbCacheChanged, 1);
                                    if (Interlocked.Increment(ref movieTmdbCacheUnsavedAdds) >= 500)
                                    {
                                        lock (movieTmdbCacheSaveLock)
                                        {
                                            if (Volatile.Read(ref movieTmdbCacheUnsavedAdds) >= 500)
                                            {
                                                config.MovieTmdbCacheJson = SerializeMovieTmdbCache(movieTmdbCache);
                                                saveConfig?.Invoke();
                                                Interlocked.Exchange(ref movieTmdbCacheUnsavedAdds, 0);
                                                _logger.Info("Movie TMDB detail cache checkpoint: {0} entries", movieTmdbCache.Count);
                                            }
                                        }
                                    }
                                }
                            }
                        }

                        // Determine TMDB ID for folder naming
                        string tmdbId = null;
                        if (config.EnableTmdbFolderNaming)
                        {
                            if (IsValidTmdbId(providerTmdbId))
                            {
                                tmdbId = providerTmdbId.Trim();
                            }
                            else if (config.EnableTmdbFallbackLookup)
                            {
                                var yearMatch2 = YearInTitleRegex.Match(cleanedName);
                                int? yearForLookup = null;
                                if (yearMatch2.Success)
                                {
                                    int y;
                                    if (int.TryParse(yearMatch2.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out y))
                                    {
                                        yearForLookup = y;
                                    }
                                }

                                try
                                {
                                    tmdbId = await _tmdbLookupService.LookupTmdbIdAsync(cleanedName, yearForLookup, cancellationToken).ConfigureAwait(false);
                                }
                                catch (Exception ex)
                                {
                                    _logger.Debug("TMDB fallback error for '{0}': {1}", cleanedName, ex.Message);
                                }
                            }
                        }

                        var folderName = BuildMovieFolderName(cleanedName, tmdbId);
                        if (string.IsNullOrWhiteSpace(folderName))
                        {
                            Interlocked.Increment(ref mp.Failed);
                            Interlocked.Increment(ref mp.Completed);
                            ReportTaskProgress(mp, taskProgress);
                            return;
                        }

                        var subFolder = BuildContentFolderPath(
                            config.MovieFolderMode, movie.CategoryId, categoryNames, folderMappings, GetMovieRootFolderName(config));

                        if (subFolder == null)
                        {
                            Interlocked.Increment(ref mp.Skipped);
                            Interlocked.Increment(ref mp.Completed);
                            ReportTaskProgress(mp, taskProgress);
                            return;
                        }

                        var movieDir = Path.Combine(config.StrmLibraryPath, subFolder, folderName);
                        var strmPath = Path.Combine(movieDir, folderName + ".strm");

                        var ext = !string.IsNullOrEmpty(movie.ContainerExtension)
                            ? movie.ContainerExtension
                            : "mp4";

                        var streamUrl = string.Format(
                            CultureInfo.InvariantCulture,
                            "{0}/movie/{1}/{2}/{3}.{4}",
                            config.BaseUrl, config.Username, config.Password, movie.StreamId, ext);

                        var nfoPath = Path.Combine(movieDir, folderName + ".nfo");
                        var needsNfoDetail = config.EnableNfoFiles &&
                            (!File.Exists(nfoPath) ||
                             !File.Exists(strmPath) ||
                             !IsExistingStrmUrlCurrent(strmPath, streamUrl));
                        if (needsNfoDetail && vodDetail == null)
                        {
                            vodDetail = await GetVodDetailForSyncAsync(movie, config, vodDetailFetch, cancellationToken).ConfigureAwait(false);
                            if (vodDetail != null)
                            {
                                fetchedVodDetails[movie.StreamId] = vodDetail;
                                if (IsValidTmdbId(vodDetail.TmdbId))
                                {
                                    providerTmdbId = vodDetail.TmdbId.Trim();
                                    movieTmdbCache[movie.StreamId.ToString(CultureInfo.InvariantCulture)] = providerTmdbId;
                                    Interlocked.Exchange(ref movieTmdbCacheChanged, 1);
                                }
                                if (!string.IsNullOrWhiteSpace(vodDetail.ImdbId))
                                    providerImdbId = vodDetail.ImdbId;
                            }
                        }

                        if (vodDetail == null)
                        {
                            vodDetail = new VodDetailInfo
                            {
                                Name = cleanedName,
                                TmdbId = providerTmdbId,
                                ImdbId = providerImdbId,
                            };
                        }
                        else
                        {
                            if (!IsValidTmdbId(vodDetail.TmdbId)) vodDetail.TmdbId = providerTmdbId;
                            if (string.IsNullOrWhiteSpace(vodDetail.ImdbId)) vodDetail.ImdbId = providerImdbId;
                        }

                        preparedMovies.Add(new MovieSyncCandidate
                        {
                            Movie = movie,
                            CleanedName = cleanedName,
                            FolderName = folderName,
                            MovieDirectory = movieDir,
                            StrmPath = strmPath,
                            StreamUrl = streamUrl,
                            TmdbId = providerTmdbId,
                            Detail = vodDetail,
                            IsLocallyFiltered =
                                localFilter != null &&
                                localFilter.ContainsMovie(providerTmdbId, providerImdbId, cleanedName),
                        });
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        _logger.Error("Failed to write STRM for movie '{0}': [{1}] {2}", movie.Name, ex.GetType().Name, ex.Message);
                        lock (_failedItemsLock)
                        {
                            _failedItems.Add(new FailedSyncItem
                            {
                                ItemType = "Movie",
                                ContentType = isDocumentaries ? "Documentaries" : "Movies",
                                StreamId = movie.StreamId,
                                Name = movie.Name,
                                CategoryId = movie.CategoryId,
                                TmdbId = IsValidTmdbId(movie.TmdbId) ? movie.TmdbId : null,
                                ContainerExtension = movie.ContainerExtension,
                                ErrorMessage = ex.Message
                            });
                        }
                        Interlocked.Increment(ref mp.Failed);
                        Interlocked.Increment(ref mp.Completed);
                        ReportTaskProgress(mp, taskProgress);
                    }
                    finally
                    {
                        Interlocked.Increment(ref mp.Prepared);
                        semaphore.Release();
                        ReportTaskProgress(mp, taskProgress);
                    }
                });

                await Task.WhenAll(prepareTasks).ConfigureAwait(false);

                mp.IsPreparing = false;
                mp.Phase = "Writing STRM files";
                ReportTaskProgress(mp, taskProgress);

                var pathGroups = preparedMovies
                    .GroupBy(m => m.StrmPath, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                var duplicatePathRecords = pathGroups.Sum(g => Math.Max(0, g.Count() - 1));
                if (duplicatePathRecords > 0)
                {
                    _logger.Info(
                        "Movie path deduplication: collapsed {0} duplicate provider record(s) across {1} target path(s)",
                        duplicatePathRecords,
                        pathGroups.Count(g => g.Count() > 1));
                }

                int filterDeletedMovies = 0;
                var writeTasks = pathGroups.Select(async group =>
                {
                    await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
                    try
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var candidates = group
                            .OrderBy(m => m.Movie.StreamId)
                            .ToList();

                        // If any provider record for this path matches local media,
                        // suppress every record for the path. This avoids one record
                        // deleting the STRM while another recreates it in the same run.
                        var filteredCandidate = candidates.FirstOrDefault(m => m.IsLocallyFiltered);
                        if (filteredCandidate != null)
                        {
                            lock (locallyFilteredPaths)
                            {
                                locallyFilteredPaths.Add(filteredCandidate.StrmPath);
                            }

                            var strmRemoved = false;
                            if (File.Exists(filteredCandidate.StrmPath))
                            {
                                try
                                {
                                    if (!OwnedContentFiles.DeleteStrm(filteredCandidate.StrmPath, moviesRoot, config))
                                    {
                                        lock (writtenPaths) writtenPaths.Add(filteredCandidate.StrmPath);
                                        Interlocked.Add(ref mp.Skipped, candidates.Count);
                                        Interlocked.Add(ref mp.Completed, candidates.Count);
                                        return;
                                    }
                                    strmRemoved = true;
                                    Interlocked.Increment(ref filterDeletedMovies);
                                    _logger.Info(
                                        "Local media filter: removed duplicate STRM for '{0}' — local file now in library",
                                        filteredCandidate.CleanedName);
                                }
                                catch (Exception delEx)
                                {
                                    _logger.Warn(
                                        "Local media filter: could not remove STRM for '{0}': {1}",
                                        filteredCandidate.CleanedName,
                                        delEx.Message);
                                }
                            }

                            // Remove generated metadata after a successful STRM
                            // deletion, or when a previous run already removed the
                            // STRM but left metadata behind.
                            if (strmRemoved || !File.Exists(filteredCandidate.StrmPath))
                            {
                                try
                                {
                                    DeleteMatchingNfo(filteredCandidate.StrmPath);
                                    PruneOrphanDirectories(
                                        Path.GetDirectoryName(filteredCandidate.StrmPath),
                                        moviesRoot);
                                }
                                catch (Exception metadataEx)
                                {
                                    _logger.Warn(
                                        "Local media filter: could not remove generated metadata for '{0}': {1}",
                                        filteredCandidate.CleanedName,
                                        metadataEx.Message);
                                }
                            }

                            _logger.Debug(
                                "Local media filter: skipping movie path '{0}' ({1} provider record(s))",
                                filteredCandidate.CleanedName,
                                candidates.Count);
                            Interlocked.Add(ref mp.Skipped, candidates.Count);
                            Interlocked.Add(ref mp.Completed, candidates.Count);
                            ReportTaskProgress(mp, taskProgress);
                            return;
                        }

                        // Prefer the provider record already stored in the STRM. If
                        // none matches, use the lowest stream ID for deterministic
                        // ownership so duplicate catalog entries cannot oscillate.
                        var owner = candidates[0];
                        if (File.Exists(owner.StrmPath))
                        {
                            try
                            {
                                var currentUrl = File.ReadAllText(owner.StrmPath);
                                var existingOwner = candidates.FirstOrDefault(m =>
                                    string.Equals(
                                        NormalizeStreamUrl(currentUrl),
                                        NormalizeStreamUrl(m.StreamUrl),
                                        StringComparison.OrdinalIgnoreCase));
                                if (existingOwner != null)
                                    owner = existingOwner;
                            }
                            catch (Exception ex)
                            {
                                _logger.Debug(
                                    "Could not inspect existing duplicate movie path '{0}': {1}",
                                    owner.StrmPath,
                                    ex.Message);
                            }
                        }

                        if (candidates.Count > 1)
                            Interlocked.Add(ref mp.Skipped, candidates.Count - 1);

                        var strmResult = WriteStrmIfChanged(owner.StrmPath, owner.StreamUrl, urlChangeStats);
                        if (strmResult == StrmWriteResult.Added)
                            Interlocked.Increment(ref mp.Added);
                        else if (strmResult == StrmWriteResult.Changed)
                            Interlocked.Increment(ref mp.Changed);
                        else
                            Interlocked.Increment(ref mp.Skipped);
                        lock (writtenPaths) { writtenPaths.Add(owner.StrmPath); }

                        if (strmResult == StrmWriteResult.Added)
                        {
                            lock (addedMovieTitles)
                            {
                                if (addedMovieTitles.Count < 20)
                                    addedMovieTitles.Add(owner.CleanedName);
                            }
                        }

                        var nfoPath = Path.Combine(
                            owner.MovieDirectory,
                            owner.FolderName + ".nfo");
                        if (config.EnableNfoFiles &&
                            (strmResult != StrmWriteResult.Unchanged || !File.Exists(nfoPath)))
                        {
                            var yearMatch = YearInTitleRegex.Match(owner.CleanedName);
                            int? nfoYear = null;
                            if (yearMatch.Success)
                            {
                                int y;
                                if (int.TryParse(
                                    yearMatch.Groups[1].Value,
                                    NumberStyles.None,
                                    CultureInfo.InvariantCulture,
                                    out y))
                                    nfoYear = y;
                            }

                            try
                            {
                                var nfoExisted = File.Exists(nfoPath);
                                using (var ownership = OpenNfoOwnership(config, owner.MovieDirectory, "movie"))
                                if (NfoWriter.WriteMovieNfo(
                                    nfoPath,
                                    owner.CleanedName,
                                    owner.Detail ?? new VodDetailInfo { TmdbId = owner.TmdbId },
                                    nfoYear, ownership))
                                    RecordNfoWrite(mp, nfoExisted);
                            }
                            catch (Exception ex)
                            {
                                _logger.Debug(
                                    "NFO write failed for '{0}': {1}",
                                    owner.Movie.Name,
                                    ex.Message);
                            }
                        }

                        Interlocked.Add(ref mp.Completed, candidates.Count);
                        ReportTaskProgress(mp, taskProgress);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        var failedCandidate = group.First();
                        _logger.Error(
                            "Failed to write STRM for movie path '{0}': [{1}] {2}",
                            failedCandidate.CleanedName,
                            ex.GetType().Name,
                            ex.Message);
                        lock (_failedItemsLock)
                        {
                            _failedItems.Add(new FailedSyncItem
                            {
                                ItemType = "Movie",
                                ContentType = isDocumentaries ? "Documentaries" : "Movies",
                                StreamId = failedCandidate.Movie.StreamId,
                                Name = failedCandidate.Movie.Name,
                                CategoryId = failedCandidate.Movie.CategoryId,
                                TmdbId = IsValidTmdbId(failedCandidate.Movie.TmdbId)
                                    ? failedCandidate.Movie.TmdbId
                                    : null,
                                ContainerExtension = failedCandidate.Movie.ContainerExtension,
                                ErrorMessage = ex.Message,
                            });
                        }
                        var groupCount = group.Count();
                        if (groupCount > 1)
                            Interlocked.Add(ref mp.Skipped, groupCount - 1);
                        Interlocked.Increment(ref mp.Failed);
                        Interlocked.Add(ref mp.Completed, groupCount);
                        ReportTaskProgress(mp, taskProgress);
                    }
                    finally
                    {
                        semaphore.Release();
                    }
                });

                await Task.WhenAll(writeTasks).ConfigureAwait(false);

                _logger.Info("VOD detail cache ({0}): {1} disk cache hits, {2} fresh detail fetches, {3} entries stored",
                    isDocumentaries ? "Documentaries" : "Movies", vodDetailFetch.Hits, vodDetailFetch.Fetches, vodDetailFetch.Stored);
                if (_vodDetailCache != null)
                {
                    var trimmed = _vodDetailCache.Trim(DateTime.UtcNow, cancellationToken);
                    if (trimmed > 0) _logger.Info("VOD detail cache: pruned {0} expired or excess files", trimmed);
                }

                var movieProviderComplete = Volatile.Read(ref mp.Failed) == 0;
                if (!movieProviderComplete)
                {
                    movieSyncSuccess = false;
                    mp.Phase = "Incomplete provider data";
                    mp.FailureReason = string.Format(CultureInfo.InvariantCulture,
                        "Movie sync incomplete: {0} item(s) failed. See Failed Items for details.", mp.Failed);
                    _logger.Warn(
                        "Movie sync is incomplete because {0} item(s) failed; orphan cleanup and sync timestamp updates are blocked",
                        mp.Failed);
                }

                if (Volatile.Read(ref movieTmdbCacheChanged) != 0)
                {
                    lock (movieTmdbCacheSaveLock)
                    {
                        config.MovieTmdbCacheJson = SerializeMovieTmdbCache(movieTmdbCache);
                        saveConfig?.Invoke();
                        Interlocked.Exchange(ref movieTmdbCacheUnsavedAdds, 0);
                    }
                    _logger.Info("Movie TMDB detail cache updated: {0} entries", movieTmdbCache.Count);
                }

                // Cleanup orphans
                cancellationToken.ThrowIfCancellationRequested();
                var stableCatalogRuns = movieProviderComplete
                    ? ObserveCompleteCatalog(
                        moviesRoot,
                        allStreams.Select(m =>
                            m.StreamId.ToString(CultureInfo.InvariantCulture) + "." +
                            (m.ContainerExtension ?? "mp4")))
                    : 0;
                if (config.CleanupOrphans && movieProviderComplete && retryIds == null)
                {
                    mp.Phase = "Cleaning up orphaned files";
                    var orphans = CollectOrphans(
                        moviesRoot,
                        config,
                        writtenPaths,
                        config.OrphanSafetyThreshold,
                        stableCatalogRuns,
                        locallyFilteredPaths);
                    if (config.EnableOrphanPreview && orphans.Count > 0)
                    {
                        StagePendingOrphans(config, orphans);
                        _logger.Info("{0} orphaned file(s) staged for review", orphans.Count);
                    }
                    else
                    {
                        mp.Deleted = DeleteOrphans(orphans, moviesRoot, config);
                    }

                    var metadataCleanup = PruneMetadataOnlyDirectories(
                        moviesRoot,
                        cancellationToken);
                    RecordMetadataCleanup(mp, metadataCleanup);
                }
                mp.Deleted += filterDeletedMovies;

                // Persist the highest Added timestamp seen so next sync can delta from here
                cancellationToken.ThrowIfCancellationRequested();
                if (movieProviderComplete && allStreams.Count > 0)
                {
                    var maxAdded = allStreams.Max(m => m.Added);
                    if (maxAdded > config.LastMovieSyncTimestamp)
                    {
                        config.LastMovieSyncTimestamp = (long)(maxAdded ?? 0);
                        saveConfig?.Invoke();
                    }
                }

                LogStreamUrlChangeSummary(isDocumentaries ? "Documentary" : "Movie", urlChangeStats);
                LogNfoChangeSummary(isDocumentaries ? "Documentary" : "Movie", mp);
                _logger.Info("Movie STRM sync completed: {0} added, {1} changed, {2} skipped, {3} deleted, {4} failed",
                    mp.Added, mp.Changed, mp.Skipped, mp.Deleted, mp.Failed);
                CompleteSyncAndCoalesceLibraryScan(
                    isDocumentaries ? "Documentary" : "Movie",
                    moviesRoot,
                    mp);
            }
            catch (OperationCanceledException)
            {
                _logger.Info("Movie STRM sync stopped by user request.");
                mp.Phase = "Stopped";
                mp.FailureReason = "Sync canceled by user request or task cancellation/time limit.";
                movieSyncSuccess = false;
                throw;
            }
            catch (Exception ex)
            {
                _logger.Error("Movie sync failed: {0}", ex.Message);
                mp.FailureReason = SyncReporting.DescribeFailure(ex, mp.Phase, config);
                mp.Phase = "Failed";
                movieSyncSuccess = false;
                throw;
            }
            finally
            {
                mp.IsRunning = false;
                mp.IsPreparing = false;
                if (string.IsNullOrEmpty(mp.AbortReason) && movieSyncSuccess)
                {
                    mp.Phase = "Complete";
                }

                AddHistoryEntry(new SyncHistoryEntry
                {
                    StartTime = movieSyncStart,
                    EndTime = DateTime.UtcNow,
                    Success = movieSyncSuccess,
                    FailureReason = movieSyncSuccess ? string.Empty : SyncReporting.GetFailureReason(mp, config),
                    WasMovieSync = !isDocumentaries,
                    WasDocumentarySync = isDocumentaries,
                    MoviesTotal = mp.Total,
                    MoviesCompleted = mp.Completed,
                    MoviesAdded = mp.Added,
                    MoviesSkipped = mp.Skipped,
                    MoviesFailed = mp.Failed,
                    MoviesDeleted = mp.Deleted,
                    AddedMovieTitles = addedMovieTitles,
                });
                EndSyncCancellation(library, syncCancellation);
            }
        }

        public Task SyncSeriesAsync(PluginConfiguration config, CancellationToken cancellationToken, Action saveConfig = null, IProgress<double> taskProgress = null, bool isDocuSeries = false)
        {
            return SyncSeriesWhenReadyAsync(() => config, cancellationToken, saveConfig, taskProgress, isDocuSeries);
        }

        internal Task SyncSeriesWhenReadyAsync(Func<PluginConfiguration> getConfig, CancellationToken cancellationToken, Action saveConfig = null, IProgress<double> taskProgress = null, bool isDocuSeries = false, Action onCompleted = null)
        {
            var name = isDocuSeries ? "Docu-Series" : "TV Shows";
            return _seriesSyncQueue.RunAsync(async () =>
            {
                var config = getConfig();
                if (config != null)
                {
                    await SyncSeriesCoreAsync(config, cancellationToken, saveConfig, taskProgress, isDocuSeries).ConfigureAwait(false);
                    onCompleted?.Invoke();
                }
            }, cancellationToken,
                () => _logger.Info("{0} sync queued; waiting for the active TV show/docu-series sync to finish (not skipped).", name),
                () => _logger.Info("{0} sync wait finished; preparing the run configuration.", name));
        }

        private async Task SyncSeriesCoreAsync(PluginConfiguration config, CancellationToken cancellationToken, Action saveConfig, IProgress<double> taskProgress, bool isDocuSeries, HashSet<long> retryIds = null, HashSet<long> retrySeen = null)
        {
            ApplyUserAgentToSharedClient();
            CheckAndUpgradeNamingVersion(config, saveConfig);
            var sp = new SyncProgress { IsRunning = true, Phase = "Starting series sync" };
            var ep = new SyncProgress { IsRunning = true };
            if (isDocuSeries) { _docuSeriesProgress = sp; } else { _seriesProgress = sp; }
            _episodeProgress = ep;
            lock (_failedItemsLock) { _failedItems.RemoveAll(i => FailedContentType(i) == (isDocuSeries ? "DocuSeries" : "Series")); }
            var seriesSyncStart = DateTime.UtcNow;
            var seriesSyncSuccess = true;
            var addedSeriesTitles = new List<string>();
            var library = isDocuSeries ? "DocuSeries" : "Series";
            var syncCancellation = BeginSyncCancellation(library, cancellationToken);
            cancellationToken = syncCancellation.Token;

            try
            {
                EnsureStrmLibraryPath(config.StrmLibraryPath);

                var folderMappings = FolderMappingParser.Parse(config.SeriesFolderMappings);
                if (string.Equals(config.SeriesFolderMode, "custom", StringComparison.OrdinalIgnoreCase) &&
                    folderMappings.Count == 0)
                {
                    seriesSyncSuccess = false;
                    sp.AbortReason =
                        "Multiple Folders mode is on but no categories are assigned to any folder. " +
                        "Click + Add Folder, name it, use Refresh Categories, tick the series categories for that folder, then save plugin settings. " +
                        "Or switch back to Single Folder to use the flat category list.";
                    sp.Phase = "Configuration needed";
                    _logger.Warn("Series sync aborted: {0}", sp.AbortReason);
                    return;
                }

                if (config.SelectedSeriesCategoryIds == null || config.SelectedSeriesCategoryIds.Length == 0)
                {
                    // FetchSeriesListAsync intentionally treats an empty array as an
                    // unfiltered catalog for internal discovery callers. A user-initiated
                    // TV/DocuSeries sync must instead fail closed so clearing every category
                    // cannot download and write the provider's complete series catalog.
                    seriesSyncSuccess = false;
                    sp.AbortReason = (isDocuSeries ? "DocuSeries" : "Series") +
                        " sync skipped: select at least one category.";
                    sp.Phase = "Configuration needed";
                    _logger.Warn(sp.AbortReason);
                    return;
                }

                var categoryNames = new Dictionary<int, string>();

                if (!string.Equals(config.SeriesFolderMode, "single", StringComparison.OrdinalIgnoreCase))
                {
                    sp.Phase = "Fetching series categories";
                    var categories = await FetchSeriesCategoriesWithFallbackAsync(config, cancellationToken).ConfigureAwait(false);
                    foreach (var cat in categories)
                    {
                        categoryNames[cat.CategoryId] = cat.CategoryName;
                    }
                }

                // Parse TVDb overrides once before the loop
                var tvdbOverrides = (config.EnableSeriesIdFolderNaming || config.EnableNfoFiles)
                    ? ParseTvdbOverrides(config.TvdbFolderIdOverrides)
                    : null;

                sp.Phase = "Fetching series list";
                var allSeries = await FetchSeriesListAsync(config.SelectedSeriesCategoryIds, config, cancellationToken).ConfigureAwait(false);

                if (config.EnableGenreBasedLibraryRouting)
                {
                    var sourceCount = allSeries.Count;
                    var documentaryCount = allSeries.Count(series => IsDocuSeriesGenre(series.Genre));
                    allSeries = allSeries
                        .Where(series => IsDocuSeriesGenre(series.Genre) == isDocuSeries)
                        .ToList();
                    _logger.Info(
                        "Genre routing selected {0}/{1} series for {2}; Documentary/Reality={3}, main TV={4}",
                        allSeries.Count,
                        sourceCount,
                        isDocuSeries ? "DocuSeries" : "TV Shows",
                        documentaryCount,
                        sourceCount - documentaryCount);
                }

                var detailFetch = new SeriesDetailFetchContext
                {
                    ForceFreshIds = retryIds,
                    // A library-wide verification deadline must not discard useful
                    // detail fetched recently. The disk entry independently enforces
                    // matching metadata/account and its original seven-day lifetime.
                    AllowCacheReuse = config.SmartSkipExisting,
                };

                // When metadata-ID folder naming is disabled, separate provider records can
                retrySeen?.UnionWith(allSeries.Select(item => item.SeriesId));
                // resolve to the same series folder. Resolve ownership before the parallel
                // writer starts so duplicate mirrors cannot race and alternate STRM URLs.
                var pathOwnership = new SeriesPathOwnershipPlan();
                if (!config.EnableSeriesIdFolderNaming)
                {
                    sp.Phase = "Resolving duplicate series paths";
                    pathOwnership = await BuildSeriesPathOwnershipPlanAsync(
                        allSeries,
                        config,
                        categoryNames,
                        folderMappings,
                        detailFetch,
                        cancellationToken).ConfigureAwait(false);
                }

                // Delta sync: split into changed and unchanged using LastModified timestamp
                var lastSeriesTs = config.LastSeriesSyncTimestamp;
                long maxSeriesTs = lastSeriesTs;

                sp.Total = allSeries.Count;
                sp.Phase = "Writing STRM files";

                int deltaNew = 0, deltaExisting = 0;
                if (lastSeriesTs > 0)
                {
                    foreach (var s in allSeries)
                    {
                        long lm;
                        if (long.TryParse(s.LastModified, NumberStyles.None, CultureInfo.InvariantCulture, out lm) && lm > lastSeriesTs)
                            deltaNew++;
                        else
                            deltaExisting++;
                    }
                    _logger.Info("Delta series sync: {0} changed, {1} unchanged (since timestamp {2})",
                        deltaNew, deltaExisting, lastSeriesTs);
                }
                else
                {
                    _logger.Info("Starting series STRM sync for {0} series", allSeries.Count);
                }

                LocalMediaFilter localSeriesFilter = null;
                if (config.EnableLocalMediaFilter)
                {
                    sp.Phase = "Scanning Emby library";
                    localSeriesFilter = LocalMediaFilterFactory(_logger, config.StrmLibraryPath);
                }
                sp.Phase = "Processing series metadata and STRM files";

                var writtenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var currentEpisodePathsById =
                    new ConcurrentDictionary<long, ConcurrentDictionary<string, byte>>();
                var locallyFilteredPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var detailFailurePaths = new ConcurrentBag<string>();
                var categorySnapshot = DeserializeSeriesCategorySnapshot(
                    config.SeriesCategorySnapshotJson);
                var pendingLayouts = new HashSet<long>(categorySnapshot.PendingLayoutSeriesIds ?? new long[0]);
                var layoutChecksCompleted = new ConcurrentDictionary<long, byte>();
                var legacyLayoutPaths = new ConcurrentDictionary<long, ConcurrentBag<string>>();
                var currentSelectedCategoryIds = new HashSet<int>(
                    config.SelectedSeriesCategoryIds ?? new int[0]);
                var currentSeriesIds = new HashSet<long>(
                    allSeries.Select(series => series.SeriesId));
                var removedCategoryIds = new HashSet<int>(
                    (categorySnapshot.SelectedCategoryIds ?? new int[0])
                        .Where(id => !currentSelectedCategoryIds.Contains(id)));
                var currentCategoryAssignments =
                    new ConcurrentDictionary<string, SeriesCategoryPathState>(
                        StringComparer.Ordinal);
                var handledRemovedCategoryIds = new HashSet<int>();

                var playbackValidationRunId = Guid.NewGuid().ToString("N");
                var semaphore = new SemaphoreSlim(config.SyncParallelism);
                int filterDeletedEpisodes = 0;

                // Each saved value combines episode IDs/extensions with a hash of the
                // connection settings embedded in STRM URLs. Smart Skip therefore remains
                // safe across provider and configuration changes without persisting secrets.
                var storedHashes = DeserializeEpisodeHashes(config.SeriesEpisodeHashesJson);
                var updatedHashes = new ConcurrentDictionary<string, string>(storedHashes);
                var fastPathSettingsHash = ComputeSeriesFastPathSettingsHash(config);
                // An absent/older settings fingerprint cannot establish that the
                // existing files use the corrected layout. Verify via cached details.
                var fastPathSettingsMatch =
                    string.Equals(
                        config.SeriesFastPathSettingsHash,
                        fastPathSettingsHash,
                        StringComparison.Ordinal);
                var fullVerificationDue =
                    IsSeriesFullVerificationDue(config.LastSeriesFullVerificationUtcTicks, DateTime.UtcNow);
                var forceFullVerification = !fastPathSettingsMatch || fullVerificationDue;
                var urlChangeStats = new StreamUrlChangeStats();
                int deltaFastSkippedSeries = 0;
                int deltaFastSkippedEpisodes = 0;
                int smartSkippedSeries = 0;
                int smartSkippedEpisodes = 0;
                int noFolderSkippedCount = 0;
                int providerErrorSkippedCount = 0;
                int protectedDetailFailureCount = 0;
                int unsafeProcessingFailureCount = 0;
                int duplicatePathSkippedCount = 0;

                if (forceFullVerification)
                {
                    _logger.Info(
                        "Series delta fast path is disabled for this run: {0}",
                        !fastPathSettingsMatch
                            ? "sync settings changed or have not been checkpointed"
                            : "the seven-day file/catalog verification is due; fresh detail-cache entries remain eligible");
                }

                var tasks = allSeries.Select(async series =>
                {
                    await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
                    NfoOwnershipState ownership = null;
                    try
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var cleanedName = config.EnableContentNameCleaning
                            ? ContentNameCleaner.CleanContentName(series.Name, config.ContentRemoveTerms)
                            : series.Name;
                        var seriesName = SanitizeFileName(cleanedName);
                        if (string.IsNullOrWhiteSpace(seriesName))
                        {
                            Interlocked.Increment(ref unsafeProcessingFailureCount);
                            Interlocked.Increment(ref sp.Failed);
                            Interlocked.Increment(ref sp.Completed);
                            ReportTaskProgress(sp, taskProgress);
                            return;
                        }

                        var subFolder = BuildContentFolderPath(
                            config.SeriesFolderMode, series.CategoryId, categoryNames, folderMappings, GetSeriesRootFolderName(config));

                        if (subFolder == null)
                        {
                            Interlocked.Increment(ref noFolderSkippedCount);
                            Interlocked.Increment(ref sp.Skipped);
                            Interlocked.Increment(ref sp.Completed);
                            ReportTaskProgress(sp, taskProgress);
                            return;
                        }

                        var epHashKey = series.SeriesId.ToString(CultureInfo.InvariantCulture);
                        var forceRetry = retryIds?.Contains(series.SeriesId) == true;
                        string storedEpHash;
                        var hasEpisodeCheckpoint = storedHashes.TryGetValue(epHashKey, out storedEpHash);
                        long seriesLm = 0;
                        long.TryParse(
                            series.LastModified,
                            NumberStyles.None,
                            CultureInfo.InvariantCulture,
                            out seriesLm);
                        var providerSeriesChanged = lastSeriesTs <= 0 || seriesLm > lastSeriesTs;
                        if (seriesLm > 0)
                        {
                            lock (_historyLock)
                            {
                                if (seriesLm > maxSeriesTs) maxSeriesTs = seriesLm;
                            }
                        }

                        string[] existingFastPathFiles = new string[0];
                        if (!forceRetry && !pendingLayouts.Contains(series.SeriesId) && config.SmartSkipExisting &&
                            !config.EnableLocalMediaFilter &&
                            lastSeriesTs > 0 &&
                            seriesLm > 0 &&
                            seriesLm <= lastSeriesTs &&
                            hasEpisodeCheckpoint &&
                            fastPathSettingsMatch &&
                            !fullVerificationDue)
                        {
                            existingFastPathFiles = FindExistingSeriesFilesForFastPath(
                                config.StrmLibraryPath,
                                subFolder,
                                seriesName);
                        }
                        var effectiveFastPathSettingsMatch = fastPathSettingsMatch;

                        var requiredNfosPresent = RequiredSeriesNfosPresent(
                            existingFastPathFiles,
                            config.EnableNfoFiles);
                        if (CanUseSeriesDeltaFastPath(
                            !forceRetry && !pendingLayouts.Contains(series.SeriesId) && config.SmartSkipExisting && !config.EnableLocalMediaFilter,
                            lastSeriesTs,
                            seriesLm,
                            hasEpisodeCheckpoint,
                            effectiveFastPathSettingsMatch,
                            fullVerificationDue,
                            existingFastPathFiles.Length,
                            requiredNfosPresent))
                        {
                            lock (writtenPaths)
                            {
                                foreach (var path in existingFastPathFiles)
                                {
                                    writtenPaths.Add(path);
                                    RegisterCurrentEpisodePathFromFile(
                                        currentEpisodePathsById,
                                        path);
                                }
                            }
                            var seasonDirectory = Path.GetDirectoryName(existingFastPathFiles[0]);
                            var fastSeriesDirectory = string.IsNullOrWhiteSpace(seasonDirectory)
                                ? null
                                : Directory.GetParent(seasonDirectory)?.FullName;
                            RecordSeriesCategoryAssignment(
                                currentCategoryAssignments,
                                series,
                                config.StrmLibraryPath,
                                fastSeriesDirectory);
                            Interlocked.Increment(ref deltaFastSkippedSeries);
                            Interlocked.Add(ref deltaFastSkippedEpisodes, existingFastPathFiles.Length);
                            Interlocked.Add(ref ep.Total, existingFastPathFiles.Length);
                            Interlocked.Add(ref ep.Skipped, existingFastPathFiles.Length);
                            Interlocked.Increment(ref sp.Completed);
                            ReportTaskProgress(sp, taskProgress);
                            return;
                        }

                        // Fetch series detail (needed for episodes + TMDB ID)
                        SeriesDetailInfo detail;
                        try
                        {
                            if (!pathOwnership.PrefetchedDetails.TryGetValue(series.SeriesId, out detail))
                            {
                                detail = await GetSeriesDetailForSyncAsync(series, config, detailFetch, cancellationToken).ConfigureAwait(false);
                            }
                        }
                        catch (Exception ex)
                        {
                            // HTTP 4xx from the provider means the series has no episodes or
                            // doesn't exist on the server (e.g. 454 "no content"). Skip quietly
                            // rather than counting as a failure, since this is a provider data
                            // issue and not something retrying will fix.
                            var httpEx = ex as System.Net.Http.HttpRequestException;
                            var msg = ex.Message;
                            bool isClientError = httpEx != null && (
                                msg.Contains(" 4") ||   // catches "4xx" in the status description
                                msg.Contains(": 4"));   // "success: 4xx" format
                            var isNotFound = isClientError && msg.Contains("404");
                            if (isNotFound)
                            {
                                var protectedCount = ProtectExistingSeriesFiles(
                                    config.StrmLibraryPath,
                                    subFolder,
                                    seriesName,
                                    writtenPaths,
                                    detailFailurePaths);
                                _logger.Warn(
                                    "[series-detail endpoint] Series '{0}' (id={1}) is listed by the provider but get_series_info returned 404; " +
                                    "protected {2} existing episode file(s) and skipped this stale catalog entry",
                                    series.Name,
                                    series.SeriesId,
                                    protectedCount);
                                Interlocked.Increment(ref providerErrorSkippedCount);
                                Interlocked.Increment(ref sp.Skipped);
                                Interlocked.Increment(ref sp.Completed);
                                ReportTaskProgress(sp, taskProgress);
                                return;
                            }
                            if (isClientError)
                            {
                                var protectedCount = ProtectExistingSeriesFiles(
                                    config.StrmLibraryPath,
                                    subFolder,
                                    seriesName,
                                    writtenPaths,
                                    detailFailurePaths);
                                _logger.Warn(
                                    "[series-detail endpoint] Series '{0}' (id={1}) metadata could not be loaded: provider returned {2}; protected {3} existing episode file(s)",
                                    series.Name,
                                    series.SeriesId,
                                    msg,
                                    protectedCount);
                                Interlocked.Increment(ref providerErrorSkippedCount);
                            }
                            else
                            {
                                var protectedCount = ProtectExistingSeriesFiles(
                                    config.StrmLibraryPath,
                                    subFolder,
                                    seriesName,
                                    writtenPaths,
                                    detailFailurePaths);
                                _logger.Error(
                                    "[series-detail endpoint] Failed to fetch metadata for series '{0}' (id={1}): [{2}] {3}; protected {4} existing episode file(s)",
                                    series.Name,
                                    series.SeriesId,
                                    ex.GetType().Name,
                                    msg,
                                    protectedCount);
                            }
                            lock (_failedItemsLock)
                            {
                                _failedItems.Add(new FailedSyncItem
                                {
                                    ItemType = "Series",
                                    ContentType = isDocuSeries ? "DocuSeries" : "Series",
                                    StreamId = series.SeriesId,
                                    Name = series.Name,
                                    CategoryId = series.CategoryId,
                                    ErrorMessage = msg
                                });
                            }
                            Interlocked.Increment(ref protectedDetailFailureCount);
                            Interlocked.Increment(ref sp.Failed);
                            Interlocked.Increment(ref sp.Completed);
                            ReportTaskProgress(sp, taskProgress);
                            return;
                        }

                        if (detail == null || detail.Episodes == null || detail.Episodes.Count == 0)
                        {
                            var protectedCount = ProtectExistingSeriesFiles(
                                config.StrmLibraryPath,
                                subFolder,
                                seriesName,
                                writtenPaths,
                                detailFailurePaths);
                            _logger.Warn(
                                "[series-detail endpoint] Series '{0}' (id={1}) returned empty episode metadata; protected {2} existing episode file(s) and skipped this empty detail response",
                                series.Name,
                                series.SeriesId,
                                protectedCount);
                            Interlocked.Increment(ref providerErrorSkippedCount);
                            Interlocked.Increment(ref sp.Skipped);
                            Interlocked.Increment(ref sp.Completed);
                            ReportTaskProgress(sp, taskProgress);
                            return;
                        }

                        // Build series folder name with metadata ID
                        var folderName = seriesName;
                        var providerTmdbId = detail.Info != null
                            ? FirstNonEmpty(detail.Info.TmdbId, detail.Info.TmdbIdAlt)
                            : null;
                        if (!IsValidTmdbId(providerTmdbId))
                            providerTmdbId = FirstNonEmpty(series.TmdbId, series.TmdbIdAlt);
                        int? autoTvdbId = null;
                        int overrideTvdbId = 0;
                        var hasTvdbOverride = tvdbOverrides != null &&
                            tvdbOverrides.TryGetValue(seriesName, out overrideTvdbId);
                        if (config.EnableSeriesMetadataLookup &&
                            !hasTvdbOverride &&
                            !IsValidTmdbId(providerTmdbId) &&
                            (config.EnableSeriesIdFolderNaming || config.EnableNfoFiles))
                        {
                            var yearMatch = YearInTitleRegex.Match(cleanedName);
                            int? yearForLookup = null;
                            if (yearMatch.Success)
                            {
                                int y;
                                if (int.TryParse(yearMatch.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out y))
                                    yearForLookup = y;
                            }

                            try
                            {
                                autoTvdbId = await _tmdbLookupService.LookupSeriesTvdbIdAsync(
                                    cleanedName,
                                    yearForLookup,
                                    cancellationToken).ConfigureAwait(false);
                            }
                            catch (Exception ex)
                            {
                                _logger.Debug("TVDb lookup error for '{0}': {1}", cleanedName, ex.Message);
                            }
                        }

                        if (config.EnableSeriesIdFolderNaming)
                        {
                            folderName = BuildSeriesFolderName(seriesName, providerTmdbId, autoTvdbId, tvdbOverrides);
                        }

                        var seriesDir = Path.Combine(config.StrmLibraryPath, subFolder, folderName);
                        if (config.EnableNfoFiles)
                            ownership = OpenNfoOwnership(config, seriesDir, "series:" + series.SeriesId.ToString(CultureInfo.InvariantCulture));
                        var isNewSeries = !Directory.Exists(seriesDir);
                        var hasMaterializedEpisode = false;

                        var currentEpHash = ComputeSeriesSyncFingerprint(detail.Episodes, config);
                        var canSmartSkip = !forceRetry && config.SmartSkipExisting &&
                            hasEpisodeCheckpoint &&
                            string.Equals(storedEpHash, currentEpHash, StringComparison.Ordinal);
                        if (canSmartSkip)
                            Interlocked.Increment(ref smartSkippedSeries);

                        foreach (var seasonEntry in detail.Episodes)
                        {
                            foreach (var episode in seasonEntry.Value)
                            {
                                cancellationToken.ThrowIfCancellationRequested();
                                var seasonNum = EpisodeNumbering.Season(seasonEntry.Key, episode);
                                var episodeNum = EpisodeNumbering.Number(episode);
                                var seasonFolder = string.Format(CultureInfo.InvariantCulture, "Season {0:D2}", seasonNum);
                                var seasonDir = Path.Combine(seriesDir, seasonFolder);

                                // Some providers embed the series name + episode code in the title
                                // (e.g. "EN - American Gigolo - S01E01", "Yago - S01E33 - Episode 33").
                                // Strip the duplicate portion so the filename doesn't read
                                // "Show - S01E01 - EN - Show - S01E01".
                                var rawEpisodeTitle = StripEpisodeTitleDuplicate(
                                    episode.Title, seriesName, seasonNum, episodeNum);
                                var fileName = BuildEpisodeStrmFileName(seriesName, episode, seasonEntry.Key);

                                var strmPath = Path.Combine(seasonDir, fileName);

                                if (localSeriesFilter != null &&
                                    localSeriesFilter.ContainsEpisode(providerTmdbId ?? series.TmdbId, cleanedName, seasonNum, episodeNum))
                                {
                                    if (File.Exists(strmPath))
                                    {
                                        try
                                        {
                                            if (!OwnedContentFiles.DeleteStrm(strmPath, Path.Combine(config.StrmLibraryPath, GetSeriesRootFolderName(config)), config))
                                            {
                                                lock (writtenPaths) writtenPaths.Add(strmPath);
                                                continue;
                                            }
                                            var strmDir = Path.GetDirectoryName(strmPath);
                                            if (!string.IsNullOrEmpty(strmDir) && Directory.Exists(strmDir) &&
                                                Directory.GetFileSystemEntries(strmDir).Length == 0)
                                                Directory.Delete(strmDir);
                                            Interlocked.Increment(ref filterDeletedEpisodes);
                                            _logger.Info("Local media filter: removed duplicate STRM for '{0}' S{1:D2}E{2:D2} — local file now in library",
                                                cleanedName, seasonNum, episodeNum);
                                        }
                                        catch (Exception delEx)
                                        {
                                            _logger.Warn("Local media filter: could not remove STRM for '{0}' S{1:D2}E{2:D2}: {2}",
                                                cleanedName, seasonNum, episodeNum, delEx.Message);
                                            lock (locallyFilteredPaths) { locallyFilteredPaths.Add(strmPath); }
                                        }
                                    }
                                    _logger.Debug("Local media filter: skipping episode '{0}' S{1:D2}E{2:D2} (already in library)",
                                        cleanedName, seasonNum, episodeNum);
                                    Interlocked.Increment(ref ep.Total);
                                    Interlocked.Increment(ref ep.Skipped);
                                    continue;
                                }

                                var ext = !string.IsNullOrEmpty(episode.ContainerExtension)
                                    ? episode.ContainerExtension
                                    : "mp4";
                                long pathOwnerId;
                                if (pathOwnership.EpisodeOwners.TryGetValue(strmPath, out pathOwnerId) &&
                                    pathOwnerId != series.SeriesId)
                                {
                                    // The preferred mirror owns this exact destination. Count
                                    // the provider item as handled and protect the shared path
                                    // from orphan cleanup without allowing a competing rewrite.
                                    lock (writtenPaths)
                                    {
                                        writtenPaths.Add(strmPath);
                                    }
                                    Interlocked.Increment(ref duplicatePathSkippedCount);
                                    Interlocked.Increment(ref ep.Total);
                                    Interlocked.Increment(ref ep.Skipped);
                                    continue;
                                }

                                var streamUrl = string.Format(
                                    CultureInfo.InvariantCulture,
                                    "{0}/series/{1}/{2}/{3}.{4}",
                                    config.BaseUrl, config.Username, config.Password, episode.Id, ext);

                                StrmWriteResult strmResult;
                                if (canSmartSkip && File.Exists(strmPath))
                                {
                                    // The episode identity/extension and connection settings
                                    // are unchanged, and the expected path still exists.
                                    strmResult = StrmWriteResult.Unchanged;
                                    Interlocked.Increment(ref smartSkippedEpisodes);
                                }
                                else
                                {
                                    strmResult = WriteStrmIfChanged(strmPath, streamUrl, urlChangeStats);
                                }
                                if (strmResult == StrmWriteResult.Added)
                                {
                                    Interlocked.Increment(ref ep.Added);
                                }
                                else if (strmResult == StrmWriteResult.Changed)
                                {
                                    Interlocked.Increment(ref ep.Changed);
                                }
                                else
                                    Interlocked.Increment(ref ep.Skipped);

                                // A provider series becomes library content only when at
                                // least one episode STRM actually exists. Without this
                                // guard, an all-locally-filtered series creates only a
                                // tvshow.nfo, cleanup removes it, and every no-op sync
                                // incorrectly schedules another Emby library refresh.
                                hasMaterializedEpisode = true;

                                var nfoPath = Path.ChangeExtension(strmPath, ".nfo");
                                var legacySeason = episode.Season > 0 ? episode.Season : 1;
                                var legacyNumber = episode.EpisodeNum > 0 ? episode.EpisodeNum : 1;
                                if (legacySeason != seasonNum || legacyNumber != episodeNum)
                                {
                                    var legacyPath = Path.Combine(seriesDir,
                                        string.Format(CultureInfo.InvariantCulture, "Season {0:D2}", legacySeason),
                                        BuildEpisodeStrmFileName(seriesName, episode, legacySeason, legacyNumber));
                                    if (IsExistingStrmUrlCurrent(legacyPath, streamUrl))
                                    {
                                        legacyLayoutPaths.GetOrAdd(series.SeriesId, id => new ConcurrentBag<string>()).Add(legacyPath);
                                        if (config.EnableNfoFiles && !File.Exists(nfoPath) &&
                                            NfoWriter.CopyForEpisodeLayoutChange(Path.ChangeExtension(legacyPath, ".nfo"), nfoPath, seasonNum, episodeNum))
                                            RecordNfoWrite(ep, false);
                                    }
                                }
                                if (config.EnableNfoFiles &&
                                    (strmResult != StrmWriteResult.Unchanged ||
                                     !canSmartSkip ||
                                     !File.Exists(nfoPath)))
                                {
                                    try
                                    {
                                        var nfoExisted = File.Exists(nfoPath);
                                        if (NfoWriter.WriteEpisodeNfo(nfoPath, rawEpisodeTitle, seasonNum, episodeNum, episode, ownership))
                                            RecordNfoWrite(ep, nfoExisted);
                                    }
                                    catch (Exception ex) { _logger.Warn("WriteEpisodeNfo failed for '{0}': {1}", nfoPath, ex.Message); }
                                }

                                Interlocked.Increment(ref ep.Total);

                                lock (writtenPaths)
                                {
                                    writtenPaths.Add(strmPath);
                                }
                                RegisterCurrentEpisodePath(
                                    currentEpisodePathsById,
                                    episode.Id,
                                    strmPath);
                            }
                        }

                        long folderOwnerId;
                        var ownsSeriesFolder =
                            !pathOwnership.FolderOwners.TryGetValue(seriesDir, out folderOwnerId) ||
                            folderOwnerId == series.SeriesId;
                        var showNfoPath = Path.Combine(seriesDir, "tvshow.nfo");
                        if (ShouldWriteShowNfo(
                            config.EnableNfoFiles,
                            ownsSeriesFolder,
                            hasMaterializedEpisode,
                            canSmartSkip,
                            providerSeriesChanged,
                            File.Exists(showNfoPath)))
                        {
                            var tvdbIdMatch = Regex.Match(folderName, @"\[tvdbid=(\d+)\]");
                            var tmdbIdMatch = Regex.Match(folderName, @"\[tmdbid=(\d+)\]");
                            var showTvdbId = tvdbIdMatch.Success ? tvdbIdMatch.Groups[1].Value : null;
                            var showTmdbId = tmdbIdMatch.Success ? tmdbIdMatch.Groups[1].Value : null;
                            if (string.IsNullOrWhiteSpace(showTvdbId) && hasTvdbOverride)
                                showTvdbId = overrideTvdbId.ToString(CultureInfo.InvariantCulture);
                            if (string.IsNullOrWhiteSpace(showTvdbId) && autoTvdbId.HasValue)
                                showTvdbId = autoTvdbId.Value.ToString(CultureInfo.InvariantCulture);
                            if (string.IsNullOrWhiteSpace(showTmdbId)) showTmdbId = providerTmdbId;
                            try
                            {
                                var nfoExisted = File.Exists(showNfoPath);
                                if (NfoWriter.WriteShowNfo(
                                    showNfoPath,
                                    seriesName,
                                    detail?.Info ?? series,
                                    showTvdbId,
                                    showTmdbId, ownership))
                                    RecordNfoWrite(sp, nfoExisted);
                            }
                            catch (Exception ex) { _logger.Debug("Show NFO write failed for '{0}': {1}", seriesName, ex.Message); }
                        }

                        if (isNewSeries && hasMaterializedEpisode && ownsSeriesFolder)
                        {
                            Interlocked.Increment(ref sp.Added);
                            lock (addedSeriesTitles)
                            {
                                if (addedSeriesTitles.Count < 20) addedSeriesTitles.Add(cleanedName);
                            }
                        }

                        // Commit the Smart Skip checkpoint only after every episode in
                        // this series completed successfully. A later file-processing
                        // exception must leave the previous fingerprint in place so the
                        // next run performs a full verification.
                        RecordSeriesCategoryAssignment(
                            currentCategoryAssignments,
                            series,
                            config.StrmLibraryPath,
                            seriesDir);

                        updatedHashes[epHashKey] = currentEpHash;
                        layoutChecksCompleted[series.SeriesId] = 0;
                        Interlocked.Increment(ref sp.Completed);
                        ReportTaskProgress(sp, taskProgress);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        Interlocked.Increment(ref unsafeProcessingFailureCount);
                        _logger.Error("Failed to write STRM for series '{0}' (id={1}): [{2}] {3}", series.Name, series.SeriesId, ex.GetType().Name, ex.Message);
                        lock (_failedItemsLock)
                        {
                            _failedItems.Add(new FailedSyncItem
                            {
                                ItemType = "Series",
                                ContentType = isDocuSeries ? "DocuSeries" : "Series",
                                StreamId = series.SeriesId,
                                Name = series.Name,
                                CategoryId = series.CategoryId,
                                ErrorMessage = ex.Message
                            });
                        }
                        Interlocked.Increment(ref sp.Failed);
                        Interlocked.Increment(ref sp.Completed);
                        ReportTaskProgress(sp, taskProgress);
                    }
                    finally
                    {
                        ownership?.Dispose();
                        semaphore.Release();
                    }
                });

                await Task.WhenAll(tasks).ConfigureAwait(false);

                _logger.Info("Series detail cache: {0} hits, {1} fresh detail fetches, {2} entries stored; enabled local-media filtering is reapplied to cached episodes",
                    detailFetch.Hits, detailFetch.Requests, detailFetch.Stored);
                if (_seriesDetailCache != null)
                {
                    var trimmed = _seriesDetailCache.Trim(DateTime.UtcNow, cancellationToken);
                    if (trimmed > 0) _logger.Info("Series detail cache: pruned {0} expired or excess cache files", trimmed);
                }

                var protectedDetailFailures = Volatile.Read(ref protectedDetailFailureCount);
                var unsafeProcessingFailures = Volatile.Read(ref unsafeProcessingFailureCount);
                var seriesFullyValidated =
                    protectedDetailFailures == 0 &&
                    unsafeProcessingFailures == 0 &&
                    Volatile.Read(ref sp.Failed) == 0;
                var cleanupSafe = unsafeProcessingFailures == 0;
                if (!seriesFullyValidated)
                {
                    seriesSyncSuccess = false;
                    sp.Phase = "Incomplete provider data";
                    sp.FailureReason = string.Format(CultureInfo.InvariantCulture,
                        "Series sync incomplete: {0} detail request(s) and {1} processing operation(s) failed. See Failed Items for details.",
                        protectedDetailFailures, unsafeProcessingFailures);
                    if (cleanupSafe)
                    {
                        _logger.Warn(
                            "Series sync is incomplete because {0} series detail request(s) failed; " +
                            "their existing files are protected, cleanup may continue for the rest of the fetched catalog, " +
                            "and the catalog timestamp remains blocked",
                            protectedDetailFailures);
                    }
                    else
                    {
                        _logger.Warn(
                            "Series sync is incomplete because {0} unsafe processing failure(s) occurred; " +
                            "orphan cleanup and the catalog timestamp are blocked",
                            unsafeProcessingFailures);
                    }
                }

                // Cleanup orphans
                cancellationToken.ThrowIfCancellationRequested();
                var showsRoot = Path.Combine(config.StrmLibraryPath, GetSeriesRootFolderName(config));
                var stableCatalogRuns = cleanupSafe
                    ? ObserveCompleteSeriesCatalog(
                        config,
                        allSeries.Select(series => series.SeriesId),
                        isDocuSeries)
                    : 0;
                if (config.CleanupOrphans && cleanupSafe && retryIds == null)
                {
                    sp.Phase = "Cleaning up orphaned files";
                    if (removedCategoryIds.Count > 0)
                    {
                        var explicitPlan = BuildExplicitCategoryRemovalPlan(
                            config.StrmLibraryPath,
                            showsRoot,
                            categorySnapshot,
                            currentSelectedCategoryIds,
                            currentSeriesIds,
                            currentCategoryAssignments,
                            writtenPaths,
                            locallyFilteredPaths);
                        var removableCategoryIds = new HashSet<int>(
                            explicitPlan.RemovedCategoryIds);
                        removableCategoryIds.ExceptWith(explicitPlan.BlockedCategoryIds);

                        if (explicitPlan.BlockedCategoryIds.Count > 0)
                        {
                            _logger.Warn(
                                "Explicit series category cleanup deferred for {0} categor{1}: a saved directory is shared with selected or unresolved content",
                                explicitPlan.BlockedCategoryIds.Count,
                                explicitPlan.BlockedCategoryIds.Count == 1 ? "y" : "ies");
                        }

                        var existingCount = Directory.Exists(showsRoot)
                            ? Directory.GetFiles(showsRoot, "*.strm", SearchOption.AllDirectories).Length
                            : 0;
                        var withinThreshold = IsExplicitCategoryRemovalWithinSafetyThreshold(
                            explicitPlan.CandidatePaths.Count,
                            existingCount,
                            config.OrphanSafetyThreshold);
                        if (!withinThreshold)
                        {
                            _logger.Warn(
                                "Explicit series category cleanup skipped: {0}/{1} ({2:P0}) exceeds safety threshold {3:P0}",
                                explicitPlan.CandidatePaths.Count,
                                existingCount,
                                existingCount > 0
                                    ? (double)explicitPlan.CandidatePaths.Count / existingCount
                                    : 0,
                                config.OrphanSafetyThreshold);
                            lock (writtenPaths)
                            {
                                foreach (var path in explicitPlan.CandidatePaths)
                                    writtenPaths.Add(path);
                            }
                        }
                        else if (config.EnableOrphanPreview &&
                                 explicitPlan.CandidatePaths.Count > 0)
                        {
                            StagePendingOrphans(config, explicitPlan.CandidatePaths);
                            lock (writtenPaths)
                            {
                                foreach (var path in explicitPlan.CandidatePaths)
                                    writtenPaths.Add(path);
                            }
                            handledRemovedCategoryIds.UnionWith(removableCategoryIds);
                            _logger.Info(
                                "{0} episode file(s) from {1} explicitly removed series categor{2} staged for review",
                                explicitPlan.CandidatePaths.Count,
                                removableCategoryIds.Count,
                                removableCategoryIds.Count == 1 ? "y" : "ies");
                        }
                        else
                        {
                            var deleted = DeleteOrphans(
                                explicitPlan.CandidatePaths,
                                showsRoot, config);
                            sp.Deleted += deleted;
                            ep.Deleted += deleted;
                            if (deleted == explicitPlan.CandidatePaths.Count)
                            {
                                handledRemovedCategoryIds.UnionWith(removableCategoryIds);
                                _logger.Info(
                                    "Explicit series category cleanup completed for {0} categor{1}: {2} episode file(s) removed",
                                    removableCategoryIds.Count,
                                    removableCategoryIds.Count == 1 ? "y" : "ies",
                                    deleted);
                            }
                            else
                            {
                                lock (writtenPaths)
                                {
                                    foreach (var path in explicitPlan.CandidatePaths)
                                    {
                                        if (File.Exists(path))
                                            writtenPaths.Add(path);
                                    }
                                }
                                _logger.Warn(
                                    "Explicit series category cleanup remains pending because {0} of {1} episode file(s) could not be removed",
                                    explicitPlan.CandidatePaths.Count - deleted,
                                    explicitPlan.CandidatePaths.Count);
                            }
                        }
                    }

                    var catalogOrphans = CollectOrphans(
                        showsRoot,
                        config,
                        writtenPaths,
                        config.OrphanSafetyThreshold,
                        stableCatalogRuns,
                        locallyFilteredPaths);

                    // A title-enrichment rename can create a new canonical path while
                    // leaving the old filename behind. Matching provider stream IDs
                    // prove these paths point at the same episode, so remove only the
                    // non-current path without spending playback-validation requests.
                    var supersededPaths = FindSupersededEpisodePaths(
                        catalogOrphans,
                        currentEpisodePathsById);
                    if (supersededPaths.Count > 0)
                    {
                        var supersededDeleted = 0;
                        if (config.EnableOrphanPreview)
                        {
                            StagePendingOrphans(config, supersededPaths);
                            lock (writtenPaths) foreach (var path in supersededPaths) writtenPaths.Add(path);
                            _logger.Info("{0} superseded episode path(s) staged for preview; no files deleted", supersededPaths.Count);
                        }
                        else
                            supersededDeleted = DeleteOrphans(supersededPaths, showsRoot, config);
                        sp.Deleted += supersededDeleted;
                        ep.Deleted += supersededDeleted;
                        sp.Superseded += supersededDeleted;
                        ep.Superseded += supersededDeleted;
                        _logger.Info(
                            "Series canonical-path cleanup removed {0} superseded STRM path(s) whose provider stream ID now has one current path",
                            supersededDeleted);

                        catalogOrphans = catalogOrphans
                            .Where(path => File.Exists(path) && !writtenPaths.Contains(path))
                            .ToList();
                    }

                    // Catalog absence and series-detail failure only create pending
                    // candidates. The actual episode URL is the sole dead/alive signal.
                    var confirmedDead = await ValidateStaleEpisodePathsAsync(
                        config,
                        showsRoot,
                        detailFailurePaths,
                        catalogOrphans,
                        writtenPaths,
                        playbackValidationRunId,
                        cancellationToken).ConfigureAwait(false);
                    lock (writtenPaths)
                    {
                        foreach (var path in confirmedDead)
                            writtenPaths.Remove(path);
                    }

                    // Re-run the unchanged orphan threshold after detail-failure paths
                    // have individually qualified. Only repeated 404/410 results pass.
                    var orphans = CollectOrphans(
                            showsRoot,
                            config,
                            writtenPaths,
                            config.OrphanSafetyThreshold,
                            stableCatalogRuns,
                            locallyFilteredPaths)
                        .Where(path => confirmedDead.Contains(path))
                        .ToList();
                    if (config.EnableOrphanPreview && orphans.Count > 0)
                    {
                        StagePendingOrphans(config, orphans);
                        _logger.Info("{0} playback-confirmed orphaned episode file(s) staged for review", orphans.Count);
                    }
                    else
                    {
                        var deleted = DeleteOrphans(orphans, showsRoot, config);
                        sp.Deleted += deleted;
                        ep.Deleted += deleted;
                    }

                    var metadataCleanup = PruneMetadataOnlyDirectories(
                        showsRoot,
                        cancellationToken);
                    RecordMetadataCleanup(sp, metadataCleanup);
                }
                ep.Deleted += filterDeletedEpisodes;

                if (cleanupSafe)
                {
                    var nextCategorySnapshot = UpdateSeriesCategorySnapshot(
                        categorySnapshot,
                        currentSelectedCategoryIds,
                        currentCategoryAssignments,
                        handledRemovedCategoryIds);
                    nextCategorySnapshot.PendingLayoutSeriesIds = pendingLayouts
                        .Where(id => currentSeriesIds.Contains(id) && !layoutChecksCompleted.ContainsKey(id))
                        .Concat(legacyLayoutPaths.Where(pair => pair.Value.Any(File.Exists)).Select(pair => pair.Key))
                        .Distinct().OrderBy(id => id).ToArray();
                    config.SeriesCategorySnapshotJson =
                        SerializeSeriesCategorySnapshot(nextCategorySnapshot);

                }
                // Persist the highest LastModified timestamp seen
                cancellationToken.ThrowIfCancellationRequested();
                if (seriesFullyValidated && maxSeriesTs > config.LastSeriesSyncTimestamp)
                {
                    config.LastSeriesSyncTimestamp = maxSeriesTs;
                    saveConfig?.Invoke();
                }

                // Persist successful per-series fingerprints even when another provider
                // record failed. Failed records retain their previous fingerprints and
                // will be fully checked on their next successful response.
                if (seriesFullyValidated)
                {
                    config.SeriesFastPathSettingsHash = fastPathSettingsHash;
                    var verifiedUtcTicks = detailFetch.GetCompleteVerificationTicks(allSeries);
                    if (verifiedUtcTicks > 0)
                    {
                        // Anchor to the oldest actual detail fetch, not this run's
                        // completion. Repeated cache hits must never postpone expiry.
                        config.LastSeriesFullVerificationUtcTicks = verifiedUtcTicks;
                        _logger.Info("Series verification checkpoint: all {0} records covered; oldest detail fetch {1:O}",
                            allSeries.Count, new DateTime(verifiedUtcTicks, DateTimeKind.Utc));
                    }
                    else if (fullVerificationDue)
                    {
                        _logger.Info("Series verification checkpoint unchanged: not every catalog record had usable validated detail; fresh cached records remain reusable");
                    }
                }
                config.SeriesEpisodeHashesJson = SerializeEpisodeHashes(updatedHashes);
                saveConfig?.Invoke();

                if (noFolderSkippedCount > 0)
                    _logger.Warn("Series skip: {0} series had no matching folder mapping (check Series Folder Mode settings)", noFolderSkippedCount);
                if (providerErrorSkippedCount > 0)
                    _logger.Warn(
                        "Series provider skips: {0} stale 404 or empty-detail record(s) were protected",
                        providerErrorSkippedCount);
                if (Volatile.Read(ref deltaFastSkippedSeries) > 0)
                    _logger.Info(
                        "Series delta fast path: {0} unchanged series bypassed get_series_info; protected {1} existing STRM file(s)",
                        Volatile.Read(ref deltaFastSkippedSeries),
                        Volatile.Read(ref deltaFastSkippedEpisodes));
                if (Volatile.Read(ref smartSkippedSeries) > 0)
                    _logger.Info(
                        "Series Smart Skip: {0} series fingerprints unchanged; skipped reading {1} existing STRM file(s)",
                        Volatile.Read(ref smartSkippedSeries),
                        Volatile.Read(ref smartSkippedEpisodes));
                if (Volatile.Read(ref duplicatePathSkippedCount) > 0)
                    _logger.Info(
                        "Series duplicate-path protection: skipped {0} competing episode write(s) across {1} duplicate folder(s); {2} shared path(s) had deterministic owners",
                        Volatile.Read(ref duplicatePathSkippedCount),
                        pathOwnership.DuplicateFolderCount,
                        pathOwnership.CompetingPathCount);
                ep.Failed = sp.Failed;
                LogStreamUrlChangeSummary(isDocuSeries ? "DocuSeries" : "Series", urlChangeStats);
                LogNfoChangeSummary(isDocuSeries ? "DocuSeries" : "Series", sp, ep);
                _logger.Info("Series STRM sync completed: {0} episodes added, {1} changed, {2} skipped, {3} deleted ({4} superseded path(s)), {5} failed",
                    ep.Added, ep.Changed, ep.Skipped, ep.Deleted, ep.Superseded, sp.Failed);
                CompleteSyncAndCoalesceLibraryScan(
                    isDocuSeries ? "DocuSeries" : "Series",
                    showsRoot,
                    sp,
                    ep);
            }
            catch (OperationCanceledException)
            {
                _logger.Info("Series STRM sync stopped by user request.");
                sp.Phase = "Stopped";
                sp.FailureReason = "Sync canceled by user request or task cancellation/time limit.";
                seriesSyncSuccess = false;
                throw;
            }
            catch (Exception ex)
            {
                _logger.Error("Series sync failed: {0}", ex.Message);
                sp.FailureReason = SyncReporting.DescribeFailure(ex, sp.Phase, config);
                sp.Phase = "Failed";
                seriesSyncSuccess = false;
                throw;
            }
            finally
            {
                sp.IsRunning = false;
                if (string.IsNullOrEmpty(sp.AbortReason) && seriesSyncSuccess)
                {
                    sp.Phase = "Complete";
                }

                AddHistoryEntry(new SyncHistoryEntry
                {
                    StartTime = seriesSyncStart,
                    EndTime = DateTime.UtcNow,
                    Success = seriesSyncSuccess,
                    FailureReason = seriesSyncSuccess ? string.Empty : SyncReporting.GetFailureReason(sp, config),
                    WasSeriesSync = !isDocuSeries,
                    WasDocuSeriesSync = isDocuSeries,
                    SeriesTotal = sp.Total,
                    SeriesCompleted = sp.Completed,
                    SeriesAdded = sp.Added,
                    SeriesSkipped = sp.Skipped,
                    SeriesFailed = sp.Failed,
                    SeriesDeleted = sp.Deleted,
                    EpisodeTotal = ep.Total,
                    EpisodeAdded = ep.Added,
                    EpisodeSkipped = ep.Skipped,
                    EpisodeFailed = sp.Failed,
                    EpisodeDeleted = ep.Deleted,
                    EpisodeSuperseded = ep.Superseded,
                    AddedSeriesTitles = addedSeriesTitles,
                });
                EndSyncCancellation(library, syncCancellation);
            }
        }

        private void EnsureStrmLibraryPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new InvalidOperationException("STRM Library Path is not configured. Set it in the plugin settings.");
            }

            try
            {
                Directory.CreateDirectory(path);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    string.Format("Cannot create STRM Library Path '{0}': {1}. Check the path is valid and Emby has write permission.", path, ex.Message), ex);
            }
        }

        private static string FailedContentType(FailedSyncItem item)
            => string.IsNullOrWhiteSpace(item.ContentType) ? (item.ItemType == "Series" ? "Series" : "Movies") : item.ContentType;

        public Task RetryFailedAsync(CancellationToken cancellationToken)
            => RetryFailedWhenReadyAsync(() => Plugin.Instance.Configuration, () => Plugin.Instance.SaveConfiguration(), cancellationToken);

        internal Task RetryFailedAsync(PluginConfiguration config, CancellationToken cancellationToken, Action saveConfig = null)
            => RetryFailedWhenReadyAsync(() => config, saveConfig, cancellationToken);

        private Task RetryFailedWhenReadyAsync(Func<PluginConfiguration> getConfig, Action saveConfig, CancellationToken cancellationToken)
            => _retrySyncQueue.RunAsync(async () =>
            {
                List<FailedSyncItem> items;
                lock (_failedItemsLock) items = _failedItems.ToList();
                _retryProgress = new SyncProgress { IsRunning = true, Phase = "Retrying through normal sync", Total = items.Count };
                try
                {
                    foreach (var group in items.GroupBy(FailedContentType))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var type = group.Key;
                        var movie = type == "Movies" || type == "Documentaries";
                        var documentary = type == "Documentaries" || type == "DocuSeries";
                        var queue = movie ? _movieSyncQueue : _seriesSyncQueue;
                        await queue.RunAsync(async () =>
                        {
                            var source = getConfig();
                            var enabled = source != null && (type == "Movies" ? source.SyncMovies :
                                type == "Documentaries" ? source.SyncDocumentaries :
                                type == "Series" ? source.SyncSeries : type == "DocuSeries" && source.SyncDocuSeries);
                            List<FailedSyncItem> original;
                            lock (_failedItemsLock)
                                original = group.Concat(_failedItems.Where(item => FailedContentType(item) == type))
                                    .GroupBy(item => item.StreamId).Select(itemsById => itemsById.Last()).ToList();
                            _retryProgress.Total += original.Count - group.Count();
                            var seen = new HashSet<long>();
                            var completed = false;
                            try
                            {
                                if (!enabled) return; // Keep failed items for disabled libraries.
                                var config = !documentary ? source : movie
                                    ? SyncDocumentariesTask.BuildDocumentaryConfig(source)
                                    : SyncDocuSeriesTask.BuildDocuSeriesConfig(source);
                                var ids = new HashSet<long>(original.Select(item => item.StreamId));
                                Action save = () =>
                                {
                                    if (documentary)
                                    {
                                        if (movie)
                                        {
                                            source.LastDocumentarySyncTimestamp = config.LastMovieSyncTimestamp;
                                            source.MovieTmdbCacheJson = config.MovieTmdbCacheJson;
                                            source.VodGenreCacheJson = config.VodGenreCacheJson;
                                        }
                                        else
                                        {
                                            source.LastDocuSeriesSyncTimestamp = config.LastSeriesSyncTimestamp;
                                            source.DocuSeriesEpisodeHashesJson = config.SeriesEpisodeHashesJson;
                                            source.DocuSeriesCategorySnapshotJson = config.SeriesCategorySnapshotJson;
                                            source.DocuSeriesFastPathSettingsHash = config.SeriesFastPathSettingsHash;
                                            source.LastDocuSeriesFullVerificationUtcTicks = config.LastSeriesFullVerificationUtcTicks;
                                            source.DocuSeriesPlaybackValidationJson = config.SeriesPlaybackValidationJson;
                                            source.DocuSeriesCatalogObservationJson = config.SeriesCatalogObservationJson;
                                        }
                                    }
                                    saveConfig?.Invoke();
                                };
                                // Use the actual full sync pipeline for naming, genre routing,
                                // local filtering, canonical ownership and NFOs. A retry is not
                                // permission to run automatic orphan deletion.
                                if (movie)
                                    await SyncMoviesCoreAsync(config, cancellationToken, save, null, documentary, ids, seen).ConfigureAwait(false);
                                else
                                    await SyncSeriesCoreAsync(config, cancellationToken, save, null, documentary, ids, seen).ConfigureAwait(false);
                                save();
                                var progress = movie ? (documentary ? _documentariesProgress : _movieProgress) :
                                    (documentary ? _docuSeriesProgress : _seriesProgress);
                                completed = progress.Phase == "Complete" && string.IsNullOrEmpty(progress.FailureReason) && string.IsNullOrEmpty(progress.AbortReason);
                            }
                            finally
                            {
                                lock (_failedItemsLock)
                                {
                                    foreach (var item in original)
                                    {
                                        var failed = !completed || !seen.Contains(item.StreamId) ||
                                            _failedItems.Any(current => FailedContentType(current) == type && current.StreamId == item.StreamId);
                                        if (failed)
                                        {
                                            if (!_failedItems.Any(current => FailedContentType(current) == type && current.StreamId == item.StreamId))
                                                _failedItems.Add(item);
                                            _retryProgress.Failed++;
                                        }
                                        _retryProgress.Completed++;
                                    }
                                }
                            }
                        }, cancellationToken).ConfigureAwait(false);
                    }
                }
                finally
                {
                    _retryProgress.IsRunning = false;
                    _retryProgress.Phase = cancellationToken.IsCancellationRequested ? "Retry canceled" : "Retry complete";
                }
            }, cancellationToken);

        private void AddHistoryEntry(SyncHistoryEntry entry)
        {
            string historyJson;
            lock (_historyLock)
            {
                var history = GetOrLoadHistory();
                history.Insert(0, entry);
                while (history.Count > MaxHistoryEntries)
                {
                    history.RemoveAt(history.Count - 1);
                }
                historyJson = STJ.JsonSerializer.Serialize(_syncHistory, JsonOptions);
            }

            try
            {
                Plugin.Instance.Configuration.SyncHistoryJson = historyJson;
                Plugin.Instance.SaveConfiguration();
            }
            catch (Exception ex)
            {
                _logger.Debug("Failed to persist sync history: {0}", ex.Message);
            }
        }

        internal static string BuildMovieFolderName(string cleanedName, string tmdbId)
        {
            var sanitized = SanitizeFileName(cleanedName);
            if (string.IsNullOrWhiteSpace(sanitized))
            {
                return string.Empty;
            }

            if (IsValidTmdbId(tmdbId))
            {
                return sanitized + " [tmdbid=" + tmdbId.Trim() + "]";
            }

            return sanitized;
        }

        private static bool IsValidTmdbId(string tmdbId)
        {
            if (string.IsNullOrWhiteSpace(tmdbId))
            {
                return false;
            }

            int id;
            return int.TryParse(tmdbId, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0;
        }

        internal static Dictionary<string, int> ParseTvdbOverrides(string config)
        {
            var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(config))
            {
                return result;
            }

            var lines = config.Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines)
            {
                var trimmed = line.Trim();
                if (string.IsNullOrEmpty(trimmed))
                {
                    continue;
                }

                var eqIdx = trimmed.IndexOf('=');
                if (eqIdx <= 0)
                {
                    continue;
                }

                var folderName = trimmed.Substring(0, eqIdx).Trim();
                var idStr = trimmed.Substring(eqIdx + 1).Trim();

                int tvdbId;
                if (!string.IsNullOrEmpty(folderName) &&
                    int.TryParse(idStr, NumberStyles.None, CultureInfo.InvariantCulture, out tvdbId) &&
                    tvdbId > 0)
                {
                    result[folderName] = tvdbId;
                }
            }

            return result;
        }

        internal static string BuildSeriesFolderName(
            string sanitizedName, string tmdbId,
            int? autoTvdbId, Dictionary<string, int> tvdbOverrides)
        {
            if (string.IsNullOrWhiteSpace(sanitizedName))
            {
                return string.Empty;
            }

            // Priority 1: manual TVDb override
            int overrideId;
            if (tvdbOverrides != null && tvdbOverrides.TryGetValue(sanitizedName, out overrideId))
            {
                return sanitizedName + " [tvdbid=" + overrideId.ToString(CultureInfo.InvariantCulture) + "]";
            }

            // Priority 2: Xtream provider TMDB ID
            if (IsValidTmdbId(tmdbId))
            {
                return sanitizedName + " [tmdbid=" + tmdbId.Trim() + "]";
            }

            // Priority 3: auto TVDb lookup
            if (autoTvdbId.HasValue && autoTvdbId.Value > 0)
            {
                return sanitizedName + " [tvdbid=" + autoTvdbId.Value.ToString(CultureInfo.InvariantCulture) + "]";
            }

            // Priority 4: no ID
            return sanitizedName;
        }

        /// <summary>
        /// Strips provider-embedded series name + episode code prefixes from an episode title.
        /// Handles two patterns:
        ///   1. "{CleanedSeriesName} - SxxExx" at start/anywhere (full name match)
        ///   2. "AnyPrefix - SxxExx - ..." where SxxExx matches the exact season/episode numbers
        /// Returns the human-readable remainder, or empty string if the title was only a prefix.
        /// </summary>
        internal static string StripEpisodeTitleDuplicate(string episodeTitle, string seriesName, int seasonNum, int episodeNum)
        {
            var result = episodeTitle?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(result))
                return result;

            // Pass 1: strip "{seriesName} - SxxExx" pattern (handles clean name match including year)
            if (!string.IsNullOrEmpty(seriesName))
            {
                result = Regex.Replace(
                    result,
                    @"[\s\-]*" + Regex.Escape(seriesName) + @"[\s\-]*S\d+E\d+[\s\-]*",
                    string.Empty,
                    RegexOptions.IgnoreCase).Trim('-', ' ');
            }

            // Pass 2: if the exact episode code still appears (e.g. provider used a short series
            // name without the year), strip everything up to and including that code.
            // "Yago - S01E33 - Episode 33" → "Episode 33"
            var episodeCode = string.Format(CultureInfo.InvariantCulture, "S{0:D2}E{1:D2}", seasonNum, episodeNum);
            var codeIdx = result.IndexOf(episodeCode, StringComparison.OrdinalIgnoreCase);
            if (codeIdx >= 0)
            {
                result = result.Substring(codeIdx + episodeCode.Length).Trim('-', ' ');
            }

            return result;
        }

        internal static string SanitizeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return string.Empty;
            }

            var result = InvalidFileCharsRegex.Replace(name, string.Empty);
            // Remove leading/trailing dots and spaces (invalid on Windows)
            result = result.Trim('.', ' ');
            // Collapse multiple spaces
            result = Regex.Replace(result, @"\s{2,}", " ");
            return result;
        }

        internal static bool TryResolveVodCategoryScope(PluginConfiguration config, out int[] ids)
        {
            if (string.Equals(config.VodCategoryMode, "all", StringComparison.OrdinalIgnoreCase))
            {
                ids = Array.Empty<int>();
                return true;
            }

            ids = config.SelectedVodCategoryIds ?? Array.Empty<int>();
            // Empty legacy selections meant all VOD. An explicit empty selection must not broaden the sync.
            return ids.Length > 0 || !string.Equals(config.VodCategoryMode, "selected", StringComparison.OrdinalIgnoreCase);
        }

        private static string BuildContentFolderPath(
            string folderMode,
            int? categoryId,
            Dictionary<int, string> categoryNames,
            Dictionary<int, string> folderMappings,
            string rootFolder)
        {
            if (string.Equals(folderMode, "single", StringComparison.OrdinalIgnoreCase))
            {
                return rootFolder;
            }

            if (string.Equals(folderMode, "custom", StringComparison.OrdinalIgnoreCase) && categoryId.HasValue)
            {
                string mappedFolder;
                if (folderMappings.TryGetValue(categoryId.Value, out mappedFolder))
                {
                    return Path.Combine(rootFolder, SanitizeFileName(mappedFolder));
                }
                return null;
            }

            if (string.Equals(folderMode, "multiple", StringComparison.OrdinalIgnoreCase) && categoryId.HasValue)
            {
                string categoryName;
                if (categoryNames.TryGetValue(categoryId.Value, out categoryName) &&
                    !string.IsNullOrWhiteSpace(categoryName))
                {
                    return Path.Combine(rootFolder, SanitizeFileName(categoryName));
                }
                return null;
            }

            return rootFolder;
        }

        private async Task<List<Category>> FetchCategoriesAsync(string action, PluginConfiguration config, CancellationToken cancellationToken)
        {
            var url = string.Format(
                CultureInfo.InvariantCulture,
                "{0}/player_api.php?username={1}&password={2}&action={3}",
                config.BaseUrl, Uri.EscapeDataString(config.Username ?? string.Empty), Uri.EscapeDataString(config.Password ?? string.Empty), action);

            var json = await GetProviderStringWithRetryAsync(
                url, action, cancellationToken).ConfigureAwait(false);
            return XtreamResponseParser.DeserializeCategories(json, JsonOptions);
        }

        private async Task<List<Category>> FetchSeriesCategoriesWithFallbackAsync(
            PluginConfiguration config, CancellationToken cancellationToken)
        {
            var categories = await FetchCategoriesAsync("get_series_categories", config, cancellationToken).ConfigureAwait(false);
            if (categories.Count > 0)
            {
                return categories;
            }

            // Fallback: derive categories from series list
            _logger.Info("get_series_categories returned empty, deriving from series list");
            var seriesList = await FetchSeriesListAsync(null, config, cancellationToken).ConfigureAwait(false);
            return seriesList
                .Where(s => s.CategoryId.HasValue)
                .GroupBy(s => s.CategoryId.Value)
                .Select(g => new Category
                {
                    CategoryId = g.Key,
                    CategoryName = g.FirstOrDefault(s => !string.IsNullOrEmpty(s.CategoryName))?.CategoryName
                        ?? "Category " + g.Key,
                })
                .OrderBy(c => c.CategoryName)
                .ToList();
        }

        private async Task<List<VodStreamInfo>> FetchVodStreamsAsync(
            int[] categoryIds, PluginConfiguration config, CancellationToken cancellationToken)
        {
            if (config.PreferCompleteVodCatalog)
            {
                var url = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}/player_api.php?username={1}&password={2}&action=get_vod_streams",
                    config.BaseUrl, Uri.EscapeDataString(config.Username ?? string.Empty), Uri.EscapeDataString(config.Password ?? string.Empty));
                string completeJson = null;
                var watch = Stopwatch.StartNew();
                try
                {
                    completeJson = await GetProviderStringWithRetryAsync(
                        url, "Complete VOD catalog", cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (HttpRequestException)
                {
                    _logger.Warn("Complete VOD catalog request was unavailable; falling back to category requests with existing safeguards");
                }

                if (completeJson != null)
                {
                    // Parse/ID failures intentionally propagate: never treat an
                    // invalid response as an authoritative empty selection.
                    var complete = XtreamResponseParser.DeserializeVodList(completeJson, JsonOptions);
                    List<VodStreamInfo> selected;
                    int[] missingCategories;
                    string fallbackReason;
                    if (CompleteVodCatalogFilter.TrySelectWithMissingCategories(complete, categoryIds, out selected, out missingCategories, out fallbackReason))
                    {
                        if (missingCategories.Length > 0)
                        {
                            _logger.Info("Complete VOD catalog: verifying only {0} absent selected category(s) ({1}); retaining represented categories from the fresh snapshot",
                                missingCategories.Length, string.Join(",", missingCategories.Take(25)));
                            // A successful explicit empty response confirms an empty
                            // category. Failure/invalid data aborts this entire sync,
                            // before genre routing, file writes or orphan cleanup.
                            var supplemental = await FetchVodCategoriesAsync(missingCategories, config, cancellationToken, verifyMissing: true).ConfigureAwait(false);
                            var ranks = categoryIds.Distinct().Select((id, rank) => new { id, rank }).ToDictionary(x => x.id, x => x.rank);
                            selected = selected.Concat(supplemental)
                                .OrderBy(item => ranks[item.CategoryId.Value])
                                .GroupBy(item => item.StreamId).Select(group => group.First()).ToList();
                        }
                        _logger.Info("Complete VOD catalog: {0} records loaded; {1} selected after category filtering and {2} missing-category checks; total catalog time {3} ms",
                            complete.Count, selected.Count, missingCategories.Length, watch.ElapsedMilliseconds);
                        return selected;
                    }
                    _logger.Warn("Complete VOD catalog fallback: {0}; using category requests with existing safeguards", fallbackReason);
                }
            }

            var allStreams = new List<VodStreamInfo>();

            if (categoryIds == null || categoryIds.Length == 0)
            {
                // Fetch all VOD streams
                var url = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}/player_api.php?username={1}&password={2}&action=get_vod_streams",
                    config.BaseUrl, Uri.EscapeDataString(config.Username ?? string.Empty), Uri.EscapeDataString(config.Password ?? string.Empty));

                var json = await GetProviderStringWithRetryAsync(
                    url, "VOD catalog", cancellationToken).ConfigureAwait(false);
                allStreams = XtreamResponseParser.DeserializeVodList(json, JsonOptions);
            }
            else
            {
                allStreams = await FetchVodCategoriesAsync(categoryIds, config, cancellationToken).ConfigureAwait(false);
            }

            return allStreams;
        }

        private async Task<List<VodStreamInfo>> FetchVodCategoriesAsync(
            int[] categoryIds, PluginConfiguration config, CancellationToken cancellationToken, bool verifyMissing = false)
        {
            using (var semaphore = new SemaphoreSlim(Math.Max(1, config.SyncParallelism)))
            {
                var tasks = categoryIds.Distinct().Select(async catId =>
                {
                    await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
                    try
                    {
                        var url = string.Format(
                            CultureInfo.InvariantCulture,
                            "{0}/player_api.php?username={1}&password={2}&action=get_vod_streams&category_id={3}",
                            config.BaseUrl, Uri.EscapeDataString(config.Username ?? string.Empty), Uri.EscapeDataString(config.Password ?? string.Empty), catId);

                        var json = await GetProviderStringWithRetryAsync(
                            url,
                            "VOD category " + catId.ToString(CultureInfo.InvariantCulture),
                            cancellationToken).ConfigureAwait(false);
                        // Empty objects/null/error envelopes are not confirmation
                        // that an omitted selected category has no movies.
                        var streams = XtreamResponseParser.DeserializeVodList(json, JsonOptions);
                        if (verifyMissing && streams.Count == 0 && !json.TrimStart().StartsWith("[", StringComparison.Ordinal))
                            throw new InvalidOperationException("Empty-category verification did not return an explicit catalog array.");

                        // Override category_id to match the requested category.
                        // The Xtream API can return cross-listed movies whose primary
                        // category_id differs from the category we queried. Without
                        // this, custom folder mapping skips them as unmapped.
                        foreach (var s in streams)
                        {
                            s.CategoryId = catId;
                        }

                        return streams;
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        throw new InvalidOperationException(
                            "VOD category " + catId.ToString(CultureInfo.InvariantCulture) +
                            " could not be loaded; sync aborted to preserve the existing library",
                            ex);
                    }
                    finally
                    {
                        semaphore.Release();
                    }
                });

                var results = await Task.WhenAll(tasks).ConfigureAwait(false);
                // Deduplicate by StreamId (first occurrence wins, keeping its assigned category)
                return results.SelectMany(result => result).GroupBy(s => s.StreamId).Select(g => g.First()).ToList();
            }
        }

        private async Task<List<VodStreamInfo>> FilterVodStreamsByGenreAsync(
            List<VodStreamInfo> streams,
            bool isDocumentaries,
            PluginConfiguration config,
            ConcurrentDictionary<string, string> movieTmdbCache,
            ConcurrentDictionary<string, VodGenreCacheEntry> genreCache,
            ConcurrentDictionary<long, VodDetailInfo> fetchedDetails,
            VodDetailFetchContext detailFetch,
            Action saveConfig,
            SyncProgress progress,
            IProgress<double> taskProgress,
            CancellationToken cancellationToken)
        {
            var resolvedGenres = new ConcurrentDictionary<long, string>();
            // SyncParallelism remains the concurrency ceiling. get_vod_info is also
            // commonly subject to a request-rate limit, which is separate from concurrent
            // connection count, so request starts are gently spaced across all workers.
            var semaphore = new SemaphoreSlim(Math.Max(1, config.SyncParallelism));
            var saveLock = new object();
            var unsavedEntries = 0;
            var cacheChanged = 0;
            var lookupFailures = 0;

            void ResolveDetail(VodStreamInfo stream, VodDetailInfo detail)
            {
                var key = stream.StreamId.ToString(CultureInfo.InvariantCulture);
                VodGenreCacheEntry previous;
                var knownGenre = genreCache.TryGetValue(key, out previous) && previous != null &&
                    string.Equals(previous.Name ?? string.Empty, stream.Name ?? string.Empty, StringComparison.Ordinal) &&
                    !string.IsNullOrWhiteSpace(previous.Genre) ? previous.Genre : null;
                var genre = string.IsNullOrWhiteSpace(detail?.Genre) ? knownGenre : detail.Genre.Trim();
                if (string.IsNullOrWhiteSpace(genre)) Interlocked.Increment(ref lookupFailures);
                else resolvedGenres[stream.StreamId] = genre;

                var changed = false;
                if (!string.IsNullOrWhiteSpace(detail?.Genre) &&
                    (previous == null || previous.Name != stream.Name || previous.Genre != genre))
                {
                    genreCache[key] = new VodGenreCacheEntry { Name = stream.Name ?? string.Empty, Genre = genre };
                    changed = true;
                }
                if (IsValidTmdbId(detail?.TmdbId))
                {
                    string oldId;
                    if (!movieTmdbCache.TryGetValue(key, out oldId) || oldId != detail.TmdbId.Trim())
                    {
                        movieTmdbCache[key] = detail.TmdbId.Trim();
                        changed = true;
                    }
                }
                if (!changed) return;
                Interlocked.Exchange(ref cacheChanged, 1);
                if (Interlocked.Increment(ref unsavedEntries) >= 500)
                {
                    lock (saveLock)
                    {
                        if (Volatile.Read(ref unsavedEntries) >= 500)
                        {
                            config.VodGenreCacheJson = SerializeVodGenreCache(genreCache);
                            config.MovieTmdbCacheJson = SerializeMovieTmdbCache(movieTmdbCache);
                            saveConfig?.Invoke();
                            Interlocked.Exchange(ref unsavedEntries, 0);
                            _logger.Info("VOD genre cache checkpoint: {0} entries", genreCache.Count);
                        }
                    }
                }
            }

            progress.Total = streams.Count;
            progress.Completed = 0;
            progress.Skipped = 0;
            progress.Failed = 0;
            ReportTaskProgress(progress, taskProgress);

            var tasks = streams.Select(async stream =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                VodDetailInfo cachedDetail;
                if (TryReadVodDetail(stream, config, detailFetch, out cachedDetail))
                {
                    // Only extract routing/ID data here. Do not retain a complete
                    // disk cache in the per-run dictionary. Preparation can re-read
                    // the selected entries if NFO/local-media work needs them.
                    ResolveDetail(stream, cachedDetail);
                    Interlocked.Increment(ref progress.Completed);
                    ReportTaskProgress(progress, taskProgress);
                    return;
                }
                var refreshStoredDetail = _vodDetailCache != null && _vodDetailCache.HasEntry(config, stream.StreamId);
                var cacheKey = stream.StreamId.ToString(CultureInfo.InvariantCulture);
                VodGenreCacheEntry cached;
                if (!refreshStoredDetail && genreCache.TryGetValue(cacheKey, out cached) &&
                    cached != null &&
                    string.Equals(cached.Name ?? string.Empty, stream.Name ?? string.Empty, StringComparison.Ordinal) &&
                    !string.IsNullOrWhiteSpace(cached.Genre))
                {
                    resolvedGenres[stream.StreamId] = cached.Genre;
                    Interlocked.Increment(ref progress.Completed);
                    ReportTaskProgress(progress, taskProgress);
                    return;
                }

                await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var detail = await GetVodDetailForSyncAsync(stream, config, detailFetch, cancellationToken).ConfigureAwait(false);
                    if (detail != null)
                        fetchedDetails[stream.StreamId] = detail;
                    // A failed/partial detail lookup cannot reclassify a known
                    // documentary as unknown and orphan its existing library files.
                    ResolveDetail(stream, detail);
                }
                finally
                {
                    semaphore.Release();
                    Interlocked.Increment(ref progress.Completed);
                    ReportTaskProgress(progress, taskProgress);
                }
            });

            await Task.WhenAll(tasks).ConfigureAwait(false);

            if (Volatile.Read(ref cacheChanged) != 0)
            {
                lock (saveLock)
                {
                    config.VodGenreCacheJson = SerializeVodGenreCache(genreCache);
                    config.MovieTmdbCacheJson = SerializeMovieTmdbCache(movieTmdbCache);
                    saveConfig?.Invoke();
                }
            }

            var filtered = streams.Where(stream =>
            {
                string genre;
                resolvedGenres.TryGetValue(stream.StreamId, out genre);
                return ShouldIncludeVodForGenreRouting(genre, isDocumentaries);
            }).ToList();

            var documentaryCount = streams.Count(stream =>
            {
                string genre;
                return resolvedGenres.TryGetValue(stream.StreamId, out genre) &&
                       IsDocumentaryMovieGenre(genre);
            });
            _logger.Info(
                "Genre routing selected {0}/{1} VOD items for {2}; documentaries={3}, unknown genre={4}, cached genres={5}",
                filtered.Count,
                streams.Count,
                isDocumentaries ? "Documentaries" : "Movies",
                documentaryCount,
                lookupFailures,
                genreCache.Count);

            // The next phase reports writes against the routed subset rather than the
            // source catalog used by classification.
            progress.Total = filtered.Count;
            progress.Completed = 0;
            progress.Skipped = 0;
            progress.Failed = 0;

            return filtered;
        }

        private bool TryReadVodDetail(VodStreamInfo stream, PluginConfiguration config, VodDetailFetchContext context, out VodDetailInfo detail)
        {
            detail = null;
            if (!config.SmartSkipExisting || _vodDetailCache == null ||
                !_vodDetailCache.TryRead(config, stream, DateTime.UtcNow, out detail)) return false;
            Interlocked.Increment(ref context.Hits);
            return true;
        }

        private async Task<VodDetailInfo> GetVodDetailForSyncAsync(
            VodStreamInfo stream, PluginConfiguration config, VodDetailFetchContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            VodDetailInfo detail;
            if (TryReadVodDetail(stream, config, context, out detail)) return detail;
            Interlocked.Increment(ref context.Fetches);
            try
            {
                detail = await FetchVodDetailAsync(stream.StreamId, config, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (_vodDetailCache != null && _vodDetailCache.TryWrite(config, stream, detail, DateTime.UtcNow))
                    Interlocked.Increment(ref context.Stored);
                else
                    _vodDetailCache?.Invalidate(config, stream.StreamId);
                return detail;
            }
            catch
            {
                _vodDetailCache?.Invalidate(config, stream.StreamId);
                throw;
            }
        }

        private async Task<VodDetailInfo> FetchVodDetailAsync(
            long streamId, PluginConfiguration config, CancellationToken cancellationToken)
        {
            try
            {
                await _providerDetailRequestPacer.WaitAsync(cancellationToken).ConfigureAwait(false);
                var url = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}/player_api.php?username={1}&password={2}&action=get_vod_info&vod_id={3}",
                    config.BaseUrl,
                    Uri.EscapeDataString(config.Username ?? string.Empty),
                    Uri.EscapeDataString(config.Password ?? string.Empty),
                    streamId);

                var json = await GetProviderStringWithRetryAsync(
                    url,
                    "VOD detail " + streamId.ToString(CultureInfo.InvariantCulture),
                    cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();

                var detail = new VodDetailInfo();

                using (var doc = STJ.JsonDocument.Parse(json))
                {
                    STJ.JsonElement info;
                    if (!doc.RootElement.TryGetProperty("info", out info) ||
                        info.ValueKind != STJ.JsonValueKind.Object)
                    {
                        return null;
                    }

                    STJ.JsonElement imdbVal;
                    foreach (var imdbKey in new[] { "imdb_id", "imdb_code", "imdb" })
                    {
                        if (info.TryGetProperty(imdbKey, out imdbVal))
                        {
                            var raw = imdbVal.ValueKind == STJ.JsonValueKind.String
                                ? imdbVal.GetString()
                                : imdbVal.ToString();
                            if (!string.IsNullOrWhiteSpace(raw) && raw.StartsWith("tt", StringComparison.OrdinalIgnoreCase))
                            {
                                detail.ImdbId = raw.Trim();
                                break;
                            }
                        }
                    }

                    foreach (var key in new[] { "tmdb_id", "tmdb", "tmdbid" })
                    {
                        STJ.JsonElement value;
                        if (!info.TryGetProperty(key, out value))
                            continue;

                        var id = value.ValueKind == STJ.JsonValueKind.String
                            ? value.GetString()
                            : value.ToString();

                        if (IsValidTmdbId(id))
                        {
                            detail.TmdbId = id.Trim();
                            break;
                        }
                    }

                    STJ.JsonElement genreValue;
                    if (info.TryGetProperty("genre", out genreValue))
                    {
                        if (genreValue.ValueKind == STJ.JsonValueKind.String)
                        {
                            detail.Genre = genreValue.GetString();
                        }
                        else if (genreValue.ValueKind == STJ.JsonValueKind.Array)
                        {
                            detail.Genre = string.Join(", ", genreValue.EnumerateArray()
                                .Where(value => value.ValueKind == STJ.JsonValueKind.String)
                                .Select(value => value.GetString())
                                .Where(value => !string.IsNullOrWhiteSpace(value)));
                        }
                    }

                    detail.Name = ReadJsonText(info, "name", "title");
                    detail.Plot = ReadJsonText(info, "plot", "description");
                    detail.Cast = ReadJsonText(info, "cast", "actors");
                    detail.Director = ReadJsonText(info, "director");
                    detail.ReleaseDate = ReadJsonText(info, "releasedate", "releaseDate", "release_date", "premiered");
                    detail.Duration = ReadJsonText(info, "duration");
                    detail.DurationSecs = ReadJsonNullableInt(info, "duration_secs", "duration_seconds");
                    detail.Rating = ReadJsonText(info, "rating");
                    detail.ImageUrl = ReadJsonText(info, "movie_image", "cover", "stream_icon");
                    detail.BackdropUrl = ReadJsonFirstText(info, "backdrop_path", "backdrop");
                    detail.Trailer = ReadJsonText(info, "youtube_trailer", "trailer");
                    try
                    {
                        detail.MediaInfo = STJ.JsonSerializer.Deserialize<EpisodeMediaInfo>(
                            info.GetRawText(),
                            JsonOptions);
                    }
                    catch
                    {
                        // Descriptive metadata is still useful when a provider's
                        // optional codec shape cannot be deserialized.
                    }
                }

                return detail;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.Debug("VOD detail lookup failed for stream {0}: {1}", streamId, ex.Message);
            }

            return null;
        }

        private static string ReadJsonText(STJ.JsonElement element, params string[] names)
        {
            foreach (var name in names)
            {
                STJ.JsonElement value;
                if (!element.TryGetProperty(name, out value) ||
                    (value.ValueKind != STJ.JsonValueKind.String && value.ValueKind != STJ.JsonValueKind.Number))
                    continue;
                var text = value.ValueKind == STJ.JsonValueKind.String
                    ? value.GetString()
                    : value.ToString();
                if (!string.IsNullOrWhiteSpace(text)) return text.Trim();
            }
            return null;
        }

        private static string ReadJsonFirstText(STJ.JsonElement element, params string[] names)
        {
            foreach (var name in names)
            {
                STJ.JsonElement value;
                if (!element.TryGetProperty(name, out value)) continue;
                if (value.ValueKind == STJ.JsonValueKind.Array)
                {
                    foreach (var item in value.EnumerateArray())
                    {
                        if (item.ValueKind != STJ.JsonValueKind.String && item.ValueKind != STJ.JsonValueKind.Number) continue;
                        var text = item.ValueKind == STJ.JsonValueKind.String
                            ? item.GetString()
                            : item.ToString();
                        if (!string.IsNullOrWhiteSpace(text)) return text.Trim();
                    }
                }
                else
                {
                    if (value.ValueKind != STJ.JsonValueKind.String && value.ValueKind != STJ.JsonValueKind.Number) continue;
                    var text = value.ValueKind == STJ.JsonValueKind.String
                        ? value.GetString()
                        : value.ToString();
                    if (!string.IsNullOrWhiteSpace(text)) return text.Trim();
                }
            }
            return null;
        }

        private static int? ReadJsonNullableInt(STJ.JsonElement element, params string[] names)
        {
            var text = ReadJsonText(element, names);
            int value;
            return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value)
                ? (int?)value
                : null;
        }

        private static string FirstNonEmpty(params string[] values)
            => values?.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

        // ── Populate Episode Media Streams ───────────────────────────────────────

        /// <summary>
        /// Queries Emby's library for all STRM episodes with no MediaStreams rows,
        /// fetches real per-episode codec info from the XC API, and writes it directly
        /// to Emby's MediaStreams2 table via IItemRepository. Once populated Emby skips
        /// ffprobe entirely at playback time.
        /// </summary>
        internal async Task PopulateEpisodeMediaStreamsAsync(
            PluginConfiguration config,
            IProgress<double> progress,
            CancellationToken cancellationToken)
        {
            var host = Plugin.Instance?.ApplicationHost;
            if (host == null) { _logger.Warn("PopulateMediaStreams: ApplicationHost unavailable"); return; }

            var libraryManager = host.Resolve<MediaBrowser.Controller.Library.ILibraryManager>();
            var itemRepo = host.Resolve<MediaBrowser.Controller.Persistence.IItemRepository>();
            if (libraryManager == null || itemRepo == null)
            {
                _logger.Warn("PopulateMediaStreams: required library services unavailable");
                return;
            }

            var strmRoot = string.IsNullOrWhiteSpace(config.StrmLibraryPath) ? null :
                config.StrmLibraryPath.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.IsNullOrEmpty(strmRoot))
            {
                _logger.Warn("PopulateMediaStreams: STRM library path not configured");
                return;
            }

            _logger.Info("PopulateMediaStreams: scanning library for unprobed STRM episodes...");
            progress?.Report(1);

            // Build index: XC stream ID → Emby item (only episodes with no MediaStreams rows)
            var episodes = libraryManager.GetItemList(new MediaBrowser.Controller.Entities.InternalItemsQuery
            {
                IncludeItemTypes = new[] { "Episode" },
                Recursive = true,
            });

            var streamIdIndex = new Dictionary<long, MediaBrowser.Controller.Entities.BaseItem>();
            int alreadyPopulated = 0;

            foreach (var item in episodes)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (string.IsNullOrEmpty(item.Path)) continue;
                var normPath = item.Path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (!normPath.StartsWith(strmRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                    !normPath.StartsWith(strmRoot + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(normPath, strmRoot, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.Equals(Path.GetExtension(item.Path), ".strm", StringComparison.OrdinalIgnoreCase)) continue;

                // Skip only when both Width and RunTimeTicks are populated
                if (item.Width > 0 && item.RunTimeTicks.HasValue && item.RunTimeTicks.Value > 0)
                { alreadyPopulated++; continue; }

                if (!File.Exists(item.Path)) continue;
                string strmContent;
                try { strmContent = File.ReadAllText(item.Path).Trim(); }
                catch { continue; }

                var streamId = ParseSeriesStreamId(strmContent);
                if (streamId > 0 && !streamIdIndex.ContainsKey(streamId))
                    streamIdIndex[streamId] = item;
            }

            _logger.Info("PopulateMediaStreams: {0} already have streams, {1} need population",
                alreadyPopulated, streamIdIndex.Count);

            if (streamIdIndex.Count == 0) { progress?.Report(100); return; }

            // Fetch all series from XC (no category filter = all)
            List<SeriesInfo> allSeries;
            try
            {
                allSeries = await FetchSeriesListAsync(new int[0], config, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.Error("PopulateMediaStreams: failed to fetch series list — {0}", ex.Message);
                return;
            }

            _logger.Info("PopulateMediaStreams: processing {0} series to match {1} episodes",
                allSeries.Count, streamIdIndex.Count);

            int populated = 0, processed = 0, total = Math.Max(1, allSeries.Count);
            var parallelism = Math.Max(1, Math.Min(config.SyncParallelism, 5));
            var sem = new SemaphoreSlim(parallelism, parallelism);

            var tasks = allSeries.Select(async series =>
            {
                await sem.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    SeriesDetailInfo detail;
                    try { detail = await FetchSeriesDetailAsync(series.SeriesId, config, cancellationToken).ConfigureAwait(false); }
                    catch { return; }

                    if (detail?.Episodes == null) return;

                    foreach (var seasonEps in detail.Episodes.Values)
                    {
                        if (seasonEps == null) continue;
                        foreach (var ep in seasonEps)
                        {
                            if (ep == null) continue;
                            MediaBrowser.Controller.Entities.BaseItem item;
                            if (!streamIdIndex.TryGetValue(ep.Id, out item)) continue;
                            if (ep.Info == null) continue;

                            var streams = BuildMediaStreams(ep.Info);
                            if (streams.Count == 0) continue;

                            try
                            {
                                itemRepo.SaveMediaStreams(item.InternalId, streams, cancellationToken);

                                var mediaWidth = ep.Info.Video?.Width ?? ep.Info.Width;
                                var mediaHeight = ep.Info.Video?.Height ?? ep.Info.Height;
                                if (mediaWidth > 0) item.Width = mediaWidth.Value;
                                if (mediaHeight > 0) item.Height = mediaHeight.Value;
                                if (!string.IsNullOrEmpty(ep.ContainerExtension))
                                    item.Container = ep.ContainerExtension;
                                if (ep.Info.DurationSecs.HasValue && ep.Info.DurationSecs.Value > 0)
                                    item.RunTimeTicks = (long)ep.Info.DurationSecs.Value * TimeSpan.TicksPerSecond;

                                itemRepo.SaveItem(item, cancellationToken);
                                Interlocked.Increment(ref populated);
                            }
                            catch (Exception ex)
                            {
                                _logger.Warn("PopulateMediaStreams: failed for '{0}': {1}", item.Path, ex.Message);
                            }
                        }
                    }
                }
                finally
                {
                    var p = Interlocked.Increment(ref processed);
                    progress?.Report(1 + p * 98.0 / total);
                    sem.Release();
                }
            }).ToList();

            await Task.WhenAll(tasks).ConfigureAwait(false);
            sem.Dispose();

            _logger.Info("PopulateMediaStreams: complete — {0}/{1} episodes populated from XC API",
                populated, streamIdIndex.Count);
            progress?.Report(100);
        }

        private static long ParseSeriesStreamId(string strmContent)
        {
            var m = Regex.Match(strmContent,
                @"/series/[^/]+/[^/]+/(\d+)\.", RegexOptions.IgnoreCase);
            if (!m.Success) return 0;
            long id;
            return long.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out id) ? id : 0;
        }

        private static List<MediaBrowser.Model.Entities.MediaStream> BuildMediaStreams(EpisodeMediaInfo info)
        {
            var streams = new List<MediaBrowser.Model.Entities.MediaStream>();
            int idx = 0;
            var videoCodec = FirstNonEmpty(info?.Video?.CodecName, info?.VideoCodec, info?.VideoCodecName);
            var audioCodec = FirstNonEmpty(info?.Audio?.CodecName, info?.AudioCodec, info?.AudioCodecName);

            if (!string.IsNullOrEmpty(videoCodec))
            {
                var fps = ParseFrameRateValue(FirstNonEmpty(
                    info.Video?.RFrameRate,
                    info.RFrameRate,
                    info.FrameRate));
                int? videoBitRate = info.Bitrate;
                if (!string.IsNullOrWhiteSpace(info.Video?.BitRate))
                {
                    int parsed;
                    if (int.TryParse(info.Video.BitRate, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                        videoBitRate = parsed;
                }
                streams.Add(new MediaBrowser.Model.Entities.MediaStream
                {
                    Type         = MediaBrowser.Model.Entities.MediaStreamType.Video,
                    Index        = idx++,
                    Codec        = videoCodec,
                    Width        = info.Video?.Width ?? info.Width,
                    Height       = info.Video?.Height ?? info.Height,
                    BitRate      = videoBitRate,
                    AverageFrameRate = fps > 0 ? (float?)fps : null,
                    RealFrameRate    = fps > 0 ? (float?)fps : null,
                    IsDefault    = true,
                    IsForced     = false,
                    IsExternal   = false,
                });
            }

            if (!string.IsNullOrEmpty(audioCodec))
            {
                string lang = null;
                if (info.Audio?.Tags != null) info.Audio.Tags.TryGetValue("language", out lang);

                int? sampleRate = null;
                var sampleRateText = FirstNonEmpty(info.Audio?.SampleRate, info.SampleRate);
                if (!string.IsNullOrEmpty(sampleRateText))
                {
                    int sr;
                    if (int.TryParse(sampleRateText, NumberStyles.None, CultureInfo.InvariantCulture, out sr))
                        sampleRate = sr;
                }

                int? bitRate = null;
                var audioBitRateText = FirstNonEmpty(info.Audio?.BitRate, info.AudioBitRate);
                if (!string.IsNullOrEmpty(audioBitRateText))
                {
                    int br;
                    if (int.TryParse(audioBitRateText, NumberStyles.None, CultureInfo.InvariantCulture, out br))
                        bitRate = br;
                }

                streams.Add(new MediaBrowser.Model.Entities.MediaStream
                {
                    Type       = MediaBrowser.Model.Entities.MediaStreamType.Audio,
                    Index      = idx++,
                    Codec      = audioCodec,
                    Channels   = info.Audio?.Channels ?? info.Channels,
                    SampleRate = sampleRate,
                    BitRate    = bitRate,
                    Language   = lang,
                    IsDefault  = true,
                    IsForced   = false,
                    IsExternal = false,
                });
            }

            return streams;
        }

        private static double ParseFrameRateValue(string rFrameRate)
        {
            if (string.IsNullOrEmpty(rFrameRate)) return 0;
            var slash = rFrameRate.IndexOf('/');
            if (slash > 0)
            {
                double num, den;
                if (double.TryParse(rFrameRate.Substring(0, slash), NumberStyles.Any, CultureInfo.InvariantCulture, out num) &&
                    double.TryParse(rFrameRate.Substring(slash + 1), NumberStyles.Any, CultureInfo.InvariantCulture, out den) &&
                    den != 0)
                    return num / den;
            }
            double fps;
            return double.TryParse(rFrameRate, NumberStyles.Any, CultureInfo.InvariantCulture, out fps) ? fps : 0;
        }

        private async Task<SeriesPathOwnershipPlan> BuildSeriesPathOwnershipPlanAsync(
            List<SeriesInfo> allSeries,
            PluginConfiguration config,
            Dictionary<int, string> categoryNames,
            Dictionary<int, string> folderMappings,
            SeriesDetailFetchContext detailFetch,
            CancellationToken cancellationToken)
        {
            var plan = new SeriesPathOwnershipPlan();
            var candidates = new List<SeriesFolderCandidate>();

            foreach (var series in allSeries)
            {
                var cleanedName = config.EnableContentNameCleaning
                    ? ContentNameCleaner.CleanContentName(series.Name, config.ContentRemoveTerms)
                    : series.Name;
                var seriesName = SanitizeFileName(cleanedName);
                if (string.IsNullOrWhiteSpace(seriesName)) continue;

                var subFolder = BuildContentFolderPath(
                    config.SeriesFolderMode,
                    series.CategoryId,
                    categoryNames,
                    folderMappings,
                    GetSeriesRootFolderName(config));
                if (subFolder == null) continue;

                candidates.Add(new SeriesFolderCandidate
                {
                    Series = series,
                    SeriesName = seriesName,
                    SeriesDirectory = Path.Combine(config.StrmLibraryPath, subFolder, seriesName),
                });
            }

            var duplicateGroups = candidates
                .GroupBy(c => c.SeriesDirectory, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Select(c => c.Series.SeriesId).Distinct().Count() > 1)
                .ToList();
            if (duplicateGroups.Count == 0) return plan;

            plan.DuplicateFolderCount = duplicateGroups.Count;
            var duplicateCandidates = duplicateGroups.SelectMany(g => g)
                .GroupBy(c => c.Series.SeriesId)
                .Select(g => g.First())
                .ToList();
            var fetchedDetails = new ConcurrentDictionary<long, SeriesDetailInfo>();
            var fetchSemaphore = new SemaphoreSlim(Math.Max(1, config.SyncParallelism));
            var fetchTasks = duplicateCandidates.Select(async candidate =>
            {
                await fetchSemaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    var detail = await GetSeriesDetailForSyncAsync(
                        candidate.Series,
                        config,
                        detailFetch,
                        cancellationToken).ConfigureAwait(false);
                    if (detail != null && detail.Episodes != null && detail.Episodes.Count > 0)
                        fetchedDetails[candidate.Series.SeriesId] = detail;
                }
                catch (Exception ex)
                {
                    _logger.Warn(
                        "Duplicate-path preflight could not inspect series '{0}' (id={1}): {2}; normal provider error handling will retry it",
                        candidate.Series.Name,
                        candidate.Series.SeriesId,
                        ex.Message);
                }
                finally
                {
                    fetchSemaphore.Release();
                }
            });
            await Task.WhenAll(fetchTasks).ConfigureAwait(false);
            fetchSemaphore.Dispose();

            foreach (var item in fetchedDetails)
                plan.PrefetchedDetails[item.Key] = item.Value;

            foreach (var group in duplicateGroups)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var resolved = group
                    .Where(c => fetchedDetails.ContainsKey(c.Series.SeriesId))
                    .ToList();
                if (resolved.Count != group.Count())
                {
                    _logger.Warn(
                        "Duplicate series folder '{0}' could not be fully resolved because one or more detail requests failed; no ownership rule was applied",
                        group.Key);
                    continue;
                }

                var pathsBySeries = new Dictionary<long, HashSet<string>>();
                foreach (var candidate in resolved)
                {
                    var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var detail = fetchedDetails[candidate.Series.SeriesId];
                    foreach (var seasonEntry in detail.Episodes)
                    {
                        foreach (var episode in seasonEntry.Value)
                        {
                            var seasonNum = EpisodeNumbering.Season(seasonEntry.Key, episode);
                            var seasonFolder = string.Format(
                                CultureInfo.InvariantCulture,
                                "Season {0:D2}",
                                seasonNum);
                            paths.Add(Path.Combine(
                                candidate.SeriesDirectory,
                                seasonFolder,
                                BuildEpisodeStrmFileName(candidate.SeriesName, episode, seasonEntry.Key)));
                        }
                    }
                    pathsBySeries[candidate.Series.SeriesId] = paths;
                }

                var rank = resolved
                    .OrderByDescending(c => pathsBySeries[c.Series.SeriesId].Count)
                    .ThenByDescending(c => ParseProviderTimestamp(c.Series.LastModified))
                    .ThenBy(c => c.Series.SeriesId)
                    .Select((candidate, index) => new { candidate.Series.SeriesId, Index = index })
                    .ToDictionary(x => x.SeriesId, x => x.Index);
                plan.FolderOwners[group.Key] = rank.OrderBy(x => x.Value).First().Key;

                var pathCandidates = new Dictionary<string, List<long>>(StringComparer.OrdinalIgnoreCase);
                foreach (var pair in pathsBySeries)
                {
                    foreach (var path in pair.Value)
                    {
                        List<long> owners;
                        if (!pathCandidates.TryGetValue(path, out owners))
                        {
                            owners = new List<long>();
                            pathCandidates[path] = owners;
                        }
                        owners.Add(pair.Key);
                    }
                }

                foreach (var collision in pathCandidates.Where(p => p.Value.Count > 1))
                {
                    plan.EpisodeOwners[collision.Key] = collision.Value
                        .OrderBy(id => rank[id])
                        .First();
                    plan.CompetingPathCount++;
                }
            }

            _logger.Info(
                "Series duplicate-path preflight: {0} duplicate folder(s), {1} competing episode path(s); ownership is deterministic by completeness, freshness, then series ID",
                plan.DuplicateFolderCount,
                plan.CompetingPathCount);
            return plan;
        }

        private static long ParseProviderTimestamp(string value)
        {
            long result;
            return long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result)
                ? result
                : 0;
        }

        private static string BuildEpisodeStrmFileName(string seriesName, EpisodeInfo episode, string seasonMapKey)
        {
            var seasonNum = EpisodeNumbering.Season(seasonMapKey, episode);
            var episodeNum = EpisodeNumbering.Number(episode);
            return BuildEpisodeStrmFileName(seriesName, episode, seasonNum, episodeNum);
        }

        private static string BuildEpisodeStrmFileName(string seriesName, EpisodeInfo episode, int seasonNum, int episodeNum)
        {
            var rawEpisodeTitle = StripEpisodeTitleDuplicate(
                episode.Title,
                seriesName,
                seasonNum,
                episodeNum);
            var episodeTitle = !string.IsNullOrWhiteSpace(rawEpisodeTitle)
                ? " - " + SanitizeFileName(rawEpisodeTitle)
                : string.Empty;
            var fileNameBase = string.Format(
                CultureInfo.InvariantCulture,
                "{0} - S{1:D2}E{2:D2}{3}",
                seriesName,
                seasonNum,
                episodeNum,
                episodeTitle);
            if (fileNameBase.Length > 240)
                fileNameBase = fileNameBase.Substring(0, 240);
            return fileNameBase + ".strm";
        }

        private async Task<List<SeriesInfo>> FetchSeriesListAsync(
            int[] categoryIds, PluginConfiguration config, CancellationToken cancellationToken)
        {
            var allSeries = new List<SeriesInfo>();

            if (categoryIds == null || categoryIds.Length == 0)
            {
                var url = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}/player_api.php?username={1}&password={2}&action=get_series",
                    config.BaseUrl, Uri.EscapeDataString(config.Username ?? string.Empty), Uri.EscapeDataString(config.Password ?? string.Empty));

                var json = await GetProviderStringWithRetryAsync(
                    url, "[catalog endpoint] series catalog", cancellationToken).ConfigureAwait(false);
                allSeries = XtreamResponseParser.DeserializeSeriesList(json, JsonOptions);
            }
            else
            {
                var semaphore = new SemaphoreSlim(config.SyncParallelism);
                var tasks = categoryIds.Select(async catId =>
                {
                    await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
                    try
                    {
                        var url = string.Format(
                            CultureInfo.InvariantCulture,
                            "{0}/player_api.php?username={1}&password={2}&action=get_series&category_id={3}",
                            config.BaseUrl, Uri.EscapeDataString(config.Username ?? string.Empty), Uri.EscapeDataString(config.Password ?? string.Empty), catId);

                        var json = await GetProviderStringWithRetryAsync(
                            url,
                            "[catalog endpoint] series category " + catId.ToString(CultureInfo.InvariantCulture),
                            cancellationToken).ConfigureAwait(false);
                        var series = XtreamResponseParser.DeserializeSeriesList(json, JsonOptions);

                        // Override category_id to match the requested category (same
                        // cross-listing issue as VOD streams — see FetchVodStreamsAsync).
                        foreach (var s in series)
                        {
                            s.CategoryId = catId;
                        }

                        return series;
                    }
                    catch (Exception ex)
                    {
                        throw new InvalidOperationException(
                            "Series category " + catId.ToString(CultureInfo.InvariantCulture) +
                            " could not be loaded; sync aborted to preserve the existing library",
                            ex);
                    }
                    finally
                    {
                        semaphore.Release();
                    }
                });

                var results = await Task.WhenAll(tasks).ConfigureAwait(false);
                foreach (var result in results)
                {
                    allSeries.AddRange(result);
                }

                allSeries = allSeries.GroupBy(s => s.SeriesId).Select(g => g.First()).ToList();
            }

            return allSeries;
        }

        private async Task<SeriesDetailInfo> GetSeriesDetailForSyncAsync(
            SeriesInfo series, PluginConfiguration config, SeriesDetailFetchContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SeriesDetailInfo detail;
            long fetchedUtcTicks;
            if (context.AllowCacheReuse && context.ForceFreshIds?.Contains(series.SeriesId) != true && _seriesDetailCache != null &&
                _seriesDetailCache.TryRead(config, series, DateTime.UtcNow, out detail, out fetchedUtcTicks))
            {
                Interlocked.Increment(ref context.Hits);
                context.RecordVerification(series.SeriesId, fetchedUtcTicks);
                return detail;
            }
            Interlocked.Increment(ref context.Requests);
            try
            {
                detail = await FetchSeriesDetailAsync(series.SeriesId, config, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                var fetchedAt = DateTime.UtcNow;
                if (detail?.Episodes == null || !detail.Episodes.Values.Any(season => season != null && season.Count > 0))
                    _seriesDetailCache?.Invalidate(config, series.SeriesId);
                else
                {
                    context.RecordVerification(series.SeriesId, fetchedAt.Ticks);
                    if (_seriesDetailCache != null && _seriesDetailCache.TryWrite(config, series, detail, fetchedAt))
                        Interlocked.Increment(ref context.Stored);
                    else
                        _seriesDetailCache?.Invalidate(config, series.SeriesId);
                }
                return detail;
            }
            catch
            {
                // Never hide a fresh 404, empty response or transport failure by
                // falling back to an older cached response. Existing-file protection
                // remains the responsibility of the normal sync error handling.
                _seriesDetailCache?.Invalidate(config, series.SeriesId);
                throw;
            }
        }

        private async Task<SeriesDetailInfo> FetchSeriesDetailAsync(
            long seriesId, PluginConfiguration config, CancellationToken cancellationToken)
        {
            await _providerDetailRequestPacer.WaitAsync(cancellationToken).ConfigureAwait(false);
            var url = string.Format(
                CultureInfo.InvariantCulture,
                "{0}/player_api.php?username={1}&password={2}&action=get_series_info&series_id={3}",
                config.BaseUrl, Uri.EscapeDataString(config.Username ?? string.Empty), Uri.EscapeDataString(config.Password ?? string.Empty), seriesId);

            var json = await GetProviderStringWithRetryAsync(
                url,
                "[series-detail endpoint] series " + seriesId.ToString(CultureInfo.InvariantCulture),
                cancellationToken).ConfigureAwait(false);
            // Some providers return [] or false/null when a series has no detail.
            // Treat anything that isn't a JSON object as empty rather than throwing.
            var trimmed = json == null ? string.Empty : json.TrimStart();
            if (trimmed.Length == 0 || trimmed[0] != '{')
                return null;
            var detail = STJ.JsonSerializer.Deserialize<SeriesDetailInfo>(json, JsonOptions);
            XtreamResponseParser.ValidateEpisodeIds(detail);
            return detail;
        }

        private async Task<HashSet<string>> ValidateStaleEpisodePathsAsync(
            PluginConfiguration config,
            string contentRoot,
            IEnumerable<string> detailFailurePaths,
            IEnumerable<string> catalogOrphanPaths,
            HashSet<string> writtenPaths,
            string syncRunId,
            CancellationToken cancellationToken)
        {
            Dictionary<string, EpisodePlaybackValidationState> states;
            try
            {
                states = string.IsNullOrWhiteSpace(config.SeriesPlaybackValidationJson)
                    ? new Dictionary<string, EpisodePlaybackValidationState>(StringComparer.OrdinalIgnoreCase)
                    : STJ.JsonSerializer.Deserialize<Dictionary<string, EpisodePlaybackValidationState>>(
                        config.SeriesPlaybackValidationJson,
                        JsonOptions) ?? new Dictionary<string, EpisodePlaybackValidationState>(StringComparer.OrdinalIgnoreCase);
                states = new Dictionary<string, EpisodePlaybackValidationState>(states, StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                _logger.Warn("[playback validation] Could not read saved episode state; starting clean: {0}", ex.Message);
                states = new Dictionary<string, EpisodePlaybackValidationState>(StringComparer.OrdinalIgnoreCase);
            }

            var now = DateTime.UtcNow;
            var detailSet = new HashSet<string>(
                detailFailurePaths ?? Enumerable.Empty<string>(),
                StringComparer.OrdinalIgnoreCase);
            var catalogSet = new HashSet<string>(
                catalogOrphanPaths ?? Enumerable.Empty<string>(),
                StringComparer.OrdinalIgnoreCase);

            // A catalog-present episode breaks both pending-orphan and definitive
            // playback-failure sequences, unless its series detail is currently stale.
            foreach (var entry in states.ToList())
            {
                var fullPath = Path.Combine(contentRoot, entry.Key);
                if (!File.Exists(fullPath))
                {
                    states.Remove(entry.Key);
                    continue;
                }

                if (writtenPaths.Contains(fullPath) && !detailSet.Contains(fullPath))
                {
                    entry.Value.ConsecutiveCatalogAbsences = 0;
                    entry.Value.FirstCatalogAbsentUtc = null;
                    entry.Value.LastCatalogAbsentUtc = null;
                    entry.Value.LastCatalogRunId = syncRunId;
                    entry.Value.LastResult = "CatalogPresent";
                    entry.Value.LastStatusCode = null;
                    entry.Value.ConsecutiveDefinitiveFailures = 0;
                    entry.Value.FirstDefinitiveFailureUtc = null;
                    entry.Value.LastDefinitiveFailureUtc = null;
                }
            }

            var candidates = new Dictionary<string, PlaybackValidationCandidate>(StringComparer.OrdinalIgnoreCase);
            foreach (var fullPath in detailSet)
            {
                var candidate = CreatePlaybackValidationCandidate(contentRoot, fullPath, "series-detail endpoint");
                candidates[candidate.RelativePath] = candidate;
                GetOrCreateValidationState(states, candidate, now);
            }

            foreach (var fullPath in catalogSet)
            {
                var candidate = CreatePlaybackValidationCandidate(contentRoot, fullPath, "catalog endpoint");
                var state = GetOrCreateValidationState(states, candidate, now);
                if (EpisodePlaybackValidator.ObserveCatalogAbsence(
                    state,
                    syncRunId,
                    now))
                    candidates[candidate.RelativePath] = candidate;
            }

            var orderedCandidates = candidates.Values
                .OrderBy(candidate =>
                {
                    EpisodePlaybackValidationState state;
                    return states.TryGetValue(candidate.RelativePath, out state)
                        ? state.LastCheckedUtc
                        : default(DateTime);
                })
                .ThenBy(candidate => candidate.RelativePath, StringComparer.OrdinalIgnoreCase)
                .Take(MaxEpisodePlaybackValidationsPerSync)
                .ToList();

            var deferredCount = candidates.Count - orderedCandidates.Count;
            if (deferredCount > 0)
            {
                _logger.Warn(
                    "[playback validation] Deferred {0} pending episode check(s) to later syncs; capped at {1} per run to protect provider connections",
                    deferredCount,
                    MaxEpisodePlaybackValidationsPerSync);
            }

            // Materialize state before parallel HTTP work; Dictionary writes are
            // intentionally kept on this single thread.
            foreach (var candidate in orderedCandidates)
                GetOrCreateValidationState(states, candidate, now);

            var confirmedDead = new ConcurrentBag<string>();
            var alive = 0;
            var firstDefinitive = 0;
            var inconclusive = 0;
            var parallelism = Math.Max(
                1,
                Math.Min(2, Math.Min(
                    Math.Max(1, config.SyncParallelism),
                    Math.Max(1, config.TunerCount))));
            var validator = new EpisodePlaybackValidator(_httpClient, config.HttpUserAgent);
            int checkedCount;
            using (var gate = new EpisodePlaybackValidationGate(parallelism))
            {
                var tasks = orderedCandidates.Select(async candidate =>
                {
                    var result = await gate.ValidateAsync(
                        () => validator.ValidateAsync(candidate.PlaybackUrl, cancellationToken),
                        cancellationToken).ConfigureAwait(false);
                    // Deferred checks are not failures, observations or deletion
                    // authority. Leave their existing validation state untouched.
                    if (result == null) return;
                    var state = states[candidate.RelativePath];
                    var deleteAllowed = EpisodePlaybackValidator.ApplyResult(
                        state,
                        result,
                        syncRunId,
                        DateTime.UtcNow);

                    if (result.Kind == EpisodePlaybackResultKind.Alive)
                    {
                        Interlocked.Increment(ref alive);
                        _logger.Debug(
                            "[playback URL] Episode {0} queued by {1} is alive ({2}, {3}, {4} bytes); preserving '{5}'",
                            candidate.EpisodeId,
                            candidate.Source,
                            result.StatusCode,
                            result.ContentType,
                            result.BytesRead,
                            candidate.RelativePath);
                    }
                    else if (result.IsDefinitiveDead && deleteAllowed)
                    {
                        confirmedDead.Add(candidate.FullPath);
                        _logger.Warn(
                            "[playback URL] Episode {0} queued by {1} returned the same definitive HTTP {2} on {3} separate sync runs; '{4}' is eligible for orphan safeguards",
                            candidate.EpisodeId,
                            candidate.Source,
                            result.StatusCode,
                            state.ConsecutiveDefinitiveFailures,
                            candidate.RelativePath);
                    }
                    else if (result.IsDefinitiveDead)
                    {
                        Interlocked.Increment(ref firstDefinitive);
                        _logger.Warn(
                            "[playback URL] Episode {0} queued by {1} returned definitive HTTP {2} once; preserving '{3}' until a separate sync repeats the same result",
                            candidate.EpisodeId,
                            candidate.Source,
                            result.StatusCode,
                            candidate.RelativePath);
                    }
                    else
                    {
                        Interlocked.Increment(ref inconclusive);
                        _logger.Warn(
                            "[playback URL] Episode {0} queued by {1} was inconclusive ({2}); preserving '{3}'",
                            candidate.EpisodeId,
                            candidate.Source,
                            result.Detail,
                            candidate.RelativePath);
                    }
                });
                await Task.WhenAll(tasks).ConfigureAwait(false);
                checkedCount = gate.CheckedCount;
                if (gate.IsRateLimited)
                {
                    _logger.Warn(
                        "[playback validation] Provider returned HTTP 429; stopped new playback checks for this run. Checked {0}; deferred {1} remaining URL(s) without changing their playback-failure state. Rate limiting is not proof of a dead stream.",
                        checkedCount,
                        orderedCandidates.Count - checkedCount);
                }
            }

            config.SeriesPlaybackValidationJson = STJ.JsonSerializer.Serialize(states, JsonOptions);
            _logger.Info(
                "[playback validation] Checked {0} episode URL(s) at parallelism {1}: {2} alive, {3} first definitive failure(s), {4} inconclusive, {5} eligible after repeated 404/410",
                checkedCount,
                parallelism,
                Volatile.Read(ref alive),
                Volatile.Read(ref firstDefinitive),
                Volatile.Read(ref inconclusive),
                confirmedDead.Count);
            return new HashSet<string>(confirmedDead, StringComparer.OrdinalIgnoreCase);
        }

        private static EpisodePlaybackValidationState GetOrCreateValidationState(
            Dictionary<string, EpisodePlaybackValidationState> states,
            PlaybackValidationCandidate candidate,
            DateTime now)
        {
            EpisodePlaybackValidationState state;
            if (!states.TryGetValue(candidate.RelativePath, out state))
            {
                state = new EpisodePlaybackValidationState
                {
                    EpisodeId = candidate.EpisodeId,
                    RelativePath = candidate.RelativePath,
                    FirstSeenUtc = now,
                };
                states[candidate.RelativePath] = state;
            }
            else
            {
                state.EpisodeId = candidate.EpisodeId;
                state.RelativePath = candidate.RelativePath;
            }
            return state;
        }

        private static PlaybackValidationCandidate CreatePlaybackValidationCandidate(
            string contentRoot,
            string fullPath,
            string source)
        {
            var relativePath = GetRelativePath(contentRoot, fullPath);
            var playbackUrl = string.Empty;
            long episodeId = 0;
            try
            {
                playbackUrl = File.Exists(fullPath) ? File.ReadAllText(fullPath).Trim() : string.Empty;
                StreamUrlParts parts;
                if (TryParseStreamUrl(playbackUrl, out parts) &&
                    string.Equals(parts.Kind, "series", StringComparison.OrdinalIgnoreCase))
                {
                    long.TryParse(parts.StreamId, NumberStyles.None, CultureInfo.InvariantCulture, out episodeId);
                }
            }
            catch
            {
                playbackUrl = string.Empty;
            }

            return new PlaybackValidationCandidate
            {
                FullPath = fullPath,
                RelativePath = relativePath,
                PlaybackUrl = playbackUrl,
                EpisodeId = episodeId,
                Source = source,
            };
        }

        private static void RegisterCurrentEpisodePath(
            ConcurrentDictionary<long, ConcurrentDictionary<string, byte>> currentPathsByEpisodeId,
            long episodeId,
            string fullPath)
        {
            if (currentPathsByEpisodeId == null || episodeId <= 0 || string.IsNullOrWhiteSpace(fullPath))
                return;

            var paths = currentPathsByEpisodeId.GetOrAdd(
                episodeId,
                _ => new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase));
            paths[fullPath] = 0;
        }

        private static void RegisterCurrentEpisodePathFromFile(
            ConcurrentDictionary<long, ConcurrentDictionary<string, byte>> currentPathsByEpisodeId,
            string fullPath)
        {
            long episodeId;
            if (TryReadEpisodeStreamId(fullPath, out episodeId))
                RegisterCurrentEpisodePath(currentPathsByEpisodeId, episodeId, fullPath);
        }

        internal static List<string> FindSupersededEpisodePaths(
            IEnumerable<string> orphanPaths,
            ConcurrentDictionary<long, ConcurrentDictionary<string, byte>> currentPathsByEpisodeId)
        {
            var result = new List<string>();
            if (orphanPaths == null || currentPathsByEpisodeId == null)
                return result;

            foreach (var orphanPath in orphanPaths)
            {
                long episodeId;
                ConcurrentDictionary<string, byte> currentPaths;
                if (!TryReadEpisodeStreamId(orphanPath, out episodeId) ||
                    !currentPathsByEpisodeId.TryGetValue(episodeId, out currentPaths) ||
                    currentPaths.Count != 1)
                    continue;

                var canonicalPath = currentPaths.Keys.FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(canonicalPath) &&
                    File.Exists(canonicalPath) &&
                    !string.Equals(orphanPath, canonicalPath, StringComparison.OrdinalIgnoreCase))
                    result.Add(orphanPath);
            }

            return result;
        }

        private static bool TryReadEpisodeStreamId(string fullPath, out long episodeId)
        {
            episodeId = 0;
            try
            {
                if (!File.Exists(fullPath)) return false;
                StreamUrlParts parts;
                return TryParseStreamUrl(File.ReadAllText(fullPath), out parts) &&
                    string.Equals(parts.Kind, "series", StringComparison.OrdinalIgnoreCase) &&
                    long.TryParse(
                        parts.StreamId,
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out episodeId) &&
                    episodeId > 0;
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static string GetRelativePath(string rootPath, string fullPath)
        {
            var root = Path.GetFullPath(rootPath)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var full = Path.GetFullPath(fullPath);
            var prefix = root + Path.DirectorySeparatorChar;
            return full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                ? full.Substring(prefix.Length)
                : full;
        }
        private static void RecordSeriesCategoryAssignment(
            ConcurrentDictionary<string, SeriesCategoryPathState> assignments,
            SeriesInfo series,
            string strmLibraryPath,
            string seriesDirectory)
        {
            if (assignments == null ||
                series == null ||
                !series.CategoryId.HasValue ||
                string.IsNullOrWhiteSpace(seriesDirectory))
                return;

            var key = series.SeriesId.ToString(CultureInfo.InvariantCulture);
            assignments[key] = new SeriesCategoryPathState
            {
                SeriesId = series.SeriesId,
                CategoryId = series.CategoryId.Value,
                RelativeDirectory = GetRelativePath(strmLibraryPath, seriesDirectory),
            };
        }


        internal static ExplicitCategoryRemovalPlan BuildExplicitCategoryRemovalPlan(
            string strmLibraryPath,
            string seriesRootPath,
            SeriesCategorySnapshot snapshot,
            IEnumerable<int> currentSelectedCategoryIds,
            IEnumerable<long> currentSeriesIds,
            IDictionary<string, SeriesCategoryPathState> currentAssignments,
            HashSet<string> writtenPaths,
            HashSet<string> locallyFilteredPaths)
        {
            var plan = new ExplicitCategoryRemovalPlan();
            snapshot = snapshot ?? new SeriesCategorySnapshot();
            var currentCategories = new HashSet<int>(
                currentSelectedCategoryIds ?? Enumerable.Empty<int>());
            var currentIds = new HashSet<long>(
                currentSeriesIds ?? Enumerable.Empty<long>());
            foreach (var categoryId in snapshot.SelectedCategoryIds ?? new int[0])
            {
                if (!currentCategories.Contains(categoryId))
                    plan.RemovedCategoryIds.Add(categoryId);
            }
            if (plan.RemovedCategoryIds.Count == 0) return plan;

            var libraryRoot = Path.GetFullPath(strmLibraryPath)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var seriesRoot = Path.GetFullPath(seriesRootPath)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var seriesPrefix = seriesRoot + Path.DirectorySeparatorChar;
            var preservedDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var state in (snapshot.Series ??
                new Dictionary<string, SeriesCategoryPathState>()).Values)
            {
                if (state == null || string.IsNullOrWhiteSpace(state.RelativeDirectory))
                    continue;
                if (!plan.RemovedCategoryIds.Contains(state.CategoryId) ||
                    currentIds.Contains(state.SeriesId))
                {
                    string directory;
                    if (TryResolveSeriesSnapshotDirectory(
                        libraryRoot, seriesRoot, seriesPrefix, state.RelativeDirectory, out directory))
                        preservedDirectories.Add(directory);
                }
            }

            foreach (var state in (currentAssignments ??
                new Dictionary<string, SeriesCategoryPathState>()).Values)
            {
                if (state == null || string.IsNullOrWhiteSpace(state.RelativeDirectory))
                    continue;
                string directory;
                if (TryResolveSeriesSnapshotDirectory(
                    libraryRoot, seriesRoot, seriesPrefix, state.RelativeDirectory, out directory))
                    preservedDirectories.Add(directory);
            }

            var candidatesByCategory = new Dictionary<int, HashSet<string>>();
            foreach (var state in (snapshot.Series ??
                new Dictionary<string, SeriesCategoryPathState>()).Values)
            {
                if (state == null ||
                    !plan.RemovedCategoryIds.Contains(state.CategoryId) ||
                    currentIds.Contains(state.SeriesId))
                    continue;

                string directory;
                if (!TryResolveSeriesSnapshotDirectory(
                    libraryRoot, seriesRoot, seriesPrefix, state.RelativeDirectory, out directory))
                {
                    plan.BlockedCategoryIds.Add(state.CategoryId);
                    continue;
                }

                if (preservedDirectories.Contains(directory))
                {
                    plan.BlockedCategoryIds.Add(state.CategoryId);
                    continue;
                }

                if (!Directory.Exists(directory)) continue;
                HashSet<string> categoryCandidates;
                if (!candidatesByCategory.TryGetValue(state.CategoryId, out categoryCandidates))
                {
                    categoryCandidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    candidatesByCategory[state.CategoryId] = categoryCandidates;
                }

                try
                {
                    foreach (var path in Directory.GetFiles(directory, "*.strm", SearchOption.AllDirectories))
                    {
                        if ((writtenPaths == null || !writtenPaths.Contains(path)) &&
                            (locallyFilteredPaths == null || !locallyFilteredPaths.Contains(path)))
                            categoryCandidates.Add(path);
                    }
                }
                catch (IOException)
                {
                    plan.BlockedCategoryIds.Add(state.CategoryId);
                }
                catch (UnauthorizedAccessException)
                {
                    plan.BlockedCategoryIds.Add(state.CategoryId);
                }
            }

            var uniquePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in candidatesByCategory)
            {
                uniquePaths.UnionWith(item.Value);
            }
            plan.CandidatePaths.AddRange(
                uniquePaths.OrderBy(path => path, StringComparer.OrdinalIgnoreCase));
            return plan;
        }

        private static bool TryResolveSeriesSnapshotDirectory(
            string libraryRoot,
            string seriesRoot,
            string seriesPrefix,
            string relativeDirectory,
            out string directory)
        {
            directory = null;
            if (string.IsNullOrWhiteSpace(relativeDirectory) ||
                Path.IsPathRooted(relativeDirectory))
                return false;

            try
            {
                var full = Path.GetFullPath(Path.Combine(libraryRoot, relativeDirectory))
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (!string.Equals(full, seriesRoot, StringComparison.OrdinalIgnoreCase) &&
                    !full.StartsWith(seriesPrefix, StringComparison.OrdinalIgnoreCase))
                    return false;
                directory = full;
                return true;
            }
            catch
            {
                return false;
            }
        }

        internal static bool IsExplicitCategoryRemovalWithinSafetyThreshold(
            int candidateCount,
            int existingCount,
            double safetyThreshold)
        {
            if (candidateCount <= 0 || existingCount <= 10 || safetyThreshold <= 0)
                return true;
            return (double)candidateCount / existingCount <= safetyThreshold;
        }

        // Collects orphaned STRM paths under rootPath respecting the safety threshold.
        // Returns empty list if safety threshold blocks cleanup.
        private List<string> CollectOrphans(
            string rootPath,
            PluginConfiguration config,
            HashSet<string> validPaths,
            double safetyThreshold,
            int consecutiveCompleteCatalogRuns,
            HashSet<string> locallyFilteredPaths = null)
        {
            if (!Directory.Exists(rootPath)) return new List<string>();

            var existingStrms = Directory.GetFiles(rootPath, "*.strm", SearchOption.AllDirectories);
            var orphans = new List<string>();
            foreach (var s in existingStrms)
            {
                if (!validPaths.Contains(s) && (locallyFilteredPaths == null || !locallyFilteredPaths.Contains(s)) &&
                    OwnedContentFiles.IsOwnedStrm(s, rootPath, config))
                    orphans.Add(s);
            }

            if (orphans.Count > 0)
            {
                var thresholdTotal = existingStrms.Count(s =>
                    locallyFilteredPaths == null || !locallyFilteredPaths.Contains(s));
                if (thresholdTotal > 10)
                {
                    double ratio = (double)orphans.Count / thresholdTotal;
                    if (safetyThreshold > 0 && ratio > safetyThreshold)
                    {
                        _logger.Warn(
                            "Orphan cleanup skipped: {0}/{1} ({2:P0}) exceeds safety threshold {3:P0}",
                            orphans.Count, thresholdTotal, ratio, safetyThreshold);
                        return new List<string>();
                    }

                    if (ratio > LargeOrphanRatio && consecutiveCompleteCatalogRuns < 2)
                    {
                        _logger.Warn(
                            "Large orphan cleanup skipped: {0}/{1} ({2:P0}) requires two consecutive identical complete catalogs; observed {3}",
                            orphans.Count,
                            thresholdTotal,
                            ratio,
                            consecutiveCompleteCatalogRuns);
                        return new List<string>();
                    }
                }
            }
            return orphans;
        }

        private int DeleteOrphans(IEnumerable<string> orphanPaths, string rootPath, PluginConfiguration config)
        {
            var removed = 0;
            foreach (var strmFile in orphanPaths)
            {
                try
                {
                    if (!OwnedContentFiles.DeleteStrm(strmFile, rootPath, config)) continue;
                    removed++;
                    PruneOrphanDirectories(Path.GetDirectoryName(strmFile), rootPath);
                }
                catch (Exception ex)
                {
                    _logger.Debug("Failed to delete orphan '{0}': {1}", strmFile, ex.Message);
                }
            }
            if (removed > 0)
                _logger.Info("Removed {0} orphaned STRM files from {1}", removed, rootPath);
            return removed;
        }

        private static void DeleteMatchingNfo(string strmPath)
        {
            var nfoPath = Path.ChangeExtension(strmPath, ".nfo");
            if (File.Exists(nfoPath))
                File.Delete(nfoPath);
        }

        private static void PruneOrphanDirectories(string startDirectory, string rootPath)
        {
            var root = Path.GetFullPath(rootPath)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var directory = startDirectory;

            while (!string.IsNullOrEmpty(directory) &&
                   !string.Equals(
                       Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                       root,
                       StringComparison.OrdinalIgnoreCase) &&
                   Directory.Exists(directory))
            {
                var entries = Directory.GetFileSystemEntries(directory);
                var containsSubdirectory = entries.Any(Directory.Exists);
                var containsNonNfoFile = entries.Any(path =>
                    File.Exists(path) &&
                    !string.Equals(Path.GetExtension(path), ".nfo", StringComparison.OrdinalIgnoreCase));

                // Preserve directories that still contain media, artwork, or child
                // seasons. If only generated NFO metadata remains, remove it.
                if (containsSubdirectory || containsNonNfoFile)
                    break;

                foreach (var nfoPath in entries.Where(File.Exists))
                {
                    if (!string.Equals(Path.GetFileName(nfoPath), "tvshow.nfo", StringComparison.OrdinalIgnoreCase)) return;
                    if (!OwnedContentFiles.IsSafePath(nfoPath, rootPath)) return;
                }
                foreach (var nfoPath in entries.Where(File.Exists)) File.Delete(nfoPath);

                Directory.Delete(directory);
                directory = Path.GetDirectoryName(directory);
            }
        }

        internal static bool ShouldWriteShowNfo(
            bool enableNfoFiles,
            bool ownsSeriesFolder,
            bool hasMaterializedEpisode,
            bool canSmartSkip,
            bool providerSeriesChanged,
            bool nfoExists)
            => enableNfoFiles &&
               ownsSeriesFolder &&
               hasMaterializedEpisode &&
               (!canSmartSkip || providerSeriesChanged || !nfoExists);

        private sealed class MetadataCleanupResult
        {
            public int DirectoriesRemoved;
            public int NfoFilesRemoved;
        }

        private MetadataCleanupResult PruneMetadataOnlyDirectories(
            string rootPath,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
                return new MetadataCleanupResult();

            var root = Path.GetFullPath(rootPath)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var rootPrefix = root + Path.DirectorySeparatorChar;
            var directories = new List<string>();
            var pending = new Stack<string>();
            pending.Push(root);

            // Discover directories without following symbolic links/reparse points.
            // Every candidate must remain below the configured content root.
            while (pending.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var parent = pending.Pop();
                string[] children;
                try
                {
                    children = Directory.GetDirectories(parent);
                }
                catch (Exception ex)
                {
                    _logger.Debug(
                        "Metadata cleanup could not enumerate '{0}': {1}",
                        parent,
                        ex.Message);
                    continue;
                }

                foreach (var child in children)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var fullChild = Path.GetFullPath(child)
                        .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (!fullChild.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        _logger.Warn(
                            "Metadata cleanup skipped path outside content root: {0}",
                            fullChild);
                        continue;
                    }

                    try
                    {
                        if ((File.GetAttributes(fullChild) & FileAttributes.ReparsePoint) != 0)
                        {
                            _logger.Debug(
                                "Metadata cleanup skipped symbolic link/reparse point '{0}'",
                                fullChild);
                            continue;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.Debug(
                            "Metadata cleanup could not inspect '{0}': {1}",
                            fullChild,
                            ex.Message);
                        continue;
                    }

                    directories.Add(fullChild);
                    pending.Push(fullChild);
                }
            }

            var removedDirectories = 0;
            var removedNfoFiles = 0;
            foreach (var directory in directories.OrderByDescending(path => path.Length))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    if (!Directory.Exists(directory))
                        continue;

                    var entries = Directory.GetFileSystemEntries(directory);
                    var containsAnythingExceptNfo = false;
                    foreach (var path in entries)
                    {
                        if (!File.Exists(path) ||
                            !string.Equals(
                                Path.GetExtension(path),
                                ".nfo",
                                StringComparison.OrdinalIgnoreCase) ||
                            (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                        {
                            containsAnythingExceptNfo = true;
                            break;
                        }
                    }
                    if (containsAnythingExceptNfo)
                        continue;
                    // No associated owned STRM exists to establish provenance.
                    // Keep standalone NFOs; only genuinely empty folders qualify.
                    if (entries.Length != 0) continue;

                    Directory.Delete(directory);
                    removedDirectories++;
                }
                catch (Exception ex)
                {
                    _logger.Debug(
                        "Metadata cleanup could not remove '{0}': {1}",
                        directory,
                        ex.Message);
                }
            }

            if (removedDirectories > 0)
            {
                _logger.Info(
                    "Metadata cleanup removed {0} empty director{1} and {2} associated NFO file(s) from {3}; unproven standalone NFOs are preserved",
                    removedDirectories,
                    removedDirectories == 1 ? "y" : "ies",
                    removedNfoFiles,
                    root);
            }

            return new MetadataCleanupResult
            {
                DirectoriesRemoved = removedDirectories,
                NfoFilesRemoved = removedNfoFiles,
            };
        }

        // Stages orphan full paths as relative paths in PendingOrphansJson.
        // Appends to any existing staged orphans (across multiple content-type syncs).
        private static void StagePendingOrphans(PluginConfiguration config, IEnumerable<string> fullPaths)
        {
            var existing = new List<string>();
            if (!string.IsNullOrEmpty(config.PendingOrphansJson))
            {
                try { existing = STJ.JsonSerializer.Deserialize<List<string>>(config.PendingOrphansJson, JsonOptions) ?? new List<string>(); }
                catch { existing = new List<string>(); }
            }
            var root = (config.StrmLibraryPath ?? string.Empty)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var set = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
            foreach (var full in fullPaths)
            {
                var rel = !string.IsNullOrEmpty(root) && full.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                    ? full.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    : full;
                set.Add(rel);
            }
            config.PendingOrphansJson = STJ.JsonSerializer.Serialize(new List<string>(set), JsonOptions);
        }

        public List<string> GetPendingOrphans()
        {
            var config = Plugin.InstanceOrNull?.Configuration;
            if (config == null || string.IsNullOrEmpty(config.PendingOrphansJson))
                return new List<string>();
            try { return STJ.JsonSerializer.Deserialize<List<string>>(config.PendingOrphansJson, JsonOptions) ?? new List<string>(); }
            catch { return new List<string>(); }
        }

        public int CommitPendingOrphans(string reviewToken = null)
        {
            var config = Plugin.InstanceOrNull?.Configuration;
            if (config == null) return 0;
            var paths = GetPendingOrphans();
            if (!string.IsNullOrEmpty(reviewToken) &&
                (IsAnySyncRunning || !string.Equals(reviewToken, OrphanReview.Token(config, paths), StringComparison.Ordinal)))
                return -1;
            var root = (config.StrmLibraryPath ?? string.Empty)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var removed = 0;
            var retained = new List<string>();
            var removedPaths = new List<string>();
            foreach (var rel in paths)
            {
                var full = string.IsNullOrEmpty(root)
                    ? rel
                    : Path.Combine(root, rel.TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (!File.Exists(full)) { continue; }
                if (IsSeriesPendingPath(config, rel) && !HasRepeatedDefinitivePlaybackFailure(config, rel) &&
                    !HasCanonicalReplacement(full, root, config, paths))
                {
                    retained.Add(rel);
                    _logger.Warn(
                        "[playback validation] Staged series episode '{0}' was preserved because it lacks two matching definitive 404/410 playback results",
                        rel);
                    continue;
                }
                try
                {
                    if (!OwnedContentFiles.DeleteStrm(full, root, config))
                    {
                        retained.Add(rel);
                        continue;
                    }
                    removed++;
                    removedPaths.Add(rel);

                    // Staged paths are relative to the common STRM root. Stop
                    // pruning at the content root (Movies, TV Shows, etc.).
                    var relative = rel.TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    var firstSeparator = relative.IndexOfAny(new[]
                    {
                        Path.DirectorySeparatorChar,
                        Path.AltDirectorySeparatorChar,
                    });
                    var contentRootName = firstSeparator >= 0
                        ? relative.Substring(0, firstSeparator)
                        : relative;
                    var contentRoot = string.IsNullOrEmpty(root)
                        ? root
                        : Path.Combine(root, contentRootName);
                    PruneOrphanDirectories(Path.GetDirectoryName(full), contentRoot);
                }
                catch (Exception ex)
                {
                    _logger.Debug("Failed to commit orphan deletion '{0}': {1}", full, ex.Message);
                }
            }
            config.PendingOrphansJson = retained.Count == 0
                ? string.Empty
                : STJ.JsonSerializer.Serialize(retained, JsonOptions);
            Plugin.Instance.SaveConfiguration();
            _logger.Info(
                "Committed deletion of {0} staged orphan(s); retained {1} series episode(s) pending definitive playback validation",
                removed,
                retained.Count);
            if (removed > 0)
                PatchHistoryWithOrphanDeletes(config, removedPaths);
            return removed;
        }

        internal static bool HasCanonicalReplacement(string full, string root, PluginConfiguration config, IEnumerable<string> pendingRelativePaths)
        {
            if (!OwnedContentFiles.IsOwnedStrm(full, root, config)) return false;
            try
            {
                var season = Path.GetDirectoryName(full);
                if (!Regex.IsMatch(Path.GetFileName(season), @"^Season \d+$")) return false;
                var series = Path.GetDirectoryName(season);
                if (!OwnedContentFiles.IsSafePath(series, root)) return false;
                var pending = new HashSet<string>((pendingRelativePaths ?? new string[0])
                    .Select(path => Path.GetFullPath(Path.Combine(root, path))), StringComparer.OrdinalIgnoreCase);
                var url = File.ReadAllText(full);
                return OwnedContentFiles.EnumerateFiles(series, root).Any(path =>
                    !string.Equals(path, full, StringComparison.OrdinalIgnoreCase) && !pending.Contains(path) &&
                    OwnedContentFiles.IsOwnedStrm(path, root, config) && IsExistingStrmUrlCurrent(path, url));
            }
            catch { return false; }
        }

        private static bool IsSeriesPendingPath(PluginConfiguration config, string relativePath)
        {
            var normalized = (relativePath ?? string.Empty).TrimStart('/', '\\');
            var seriesRoot = (GetSeriesRootFolderName(config) ?? string.Empty).Trim('/', '\\');
            var docuRoot = (GetDocuSeriesRootFolderName(config) ?? string.Empty).Trim('/', '\\');
            return StartsWithRoot(normalized, seriesRoot) || StartsWithRoot(normalized, docuRoot);
        }

        private static bool HasRepeatedDefinitivePlaybackFailure(
            PluginConfiguration config,
            string relativePath)
        {
            var normalized = (relativePath ?? string.Empty).TrimStart('/', '\\');
            var seriesRoot = (GetSeriesRootFolderName(config) ?? string.Empty).Trim('/', '\\');
            var docuRoot = (GetDocuSeriesRootFolderName(config) ?? string.Empty).Trim('/', '\\');
            var isDocu = StartsWithRoot(normalized, docuRoot);
            var contentRoot = isDocu ? docuRoot : seriesRoot;
            var statePath = normalized.Substring(contentRoot.Length).TrimStart('/', '\\');
            var json = isDocu
                ? config.DocuSeriesPlaybackValidationJson
                : config.SeriesPlaybackValidationJson;
            if (string.IsNullOrWhiteSpace(json)) return false;

            try
            {
                var states = STJ.JsonSerializer.Deserialize<Dictionary<string, EpisodePlaybackValidationState>>(
                    json,
                    JsonOptions);
                EpisodePlaybackValidationState state;
                return states != null &&
                    states.TryGetValue(statePath, out state) &&
                    state.ConsecutiveDefinitiveFailures >= 2 &&
                    (string.Equals(state.LastResult, EpisodePlaybackResultKind.Definitive404.ToString(), StringComparison.Ordinal) ||
                     string.Equals(state.LastResult, EpisodePlaybackResultKind.Definitive410.ToString(), StringComparison.Ordinal));
            }
            catch
            {
                return false;
            }
        }

        internal static bool IsExplicitCategoryRemovalPendingPath(
            PluginConfiguration config,
            string relativePath)
        {
            if (config == null || string.IsNullOrWhiteSpace(relativePath))
                return false;

            var normalized = NormalizeRelativePath(relativePath);
            var docuRoot = NormalizeRelativePath(GetDocuSeriesRootFolderName(config));
            var isDocu = StartsWithNormalizedRoot(normalized, docuRoot);
            var snapshotJson = isDocu
                ? config.DocuSeriesCategorySnapshotJson
                : config.SeriesCategorySnapshotJson;
            var snapshot = DeserializeSeriesCategorySnapshot(snapshotJson);
            var selected = new HashSet<int>(config.SelectedSeriesCategoryIds ?? new int[0]);

            foreach (var state in snapshot.Series.Values)
            {
                if (state == null ||
                    selected.Contains(state.CategoryId) ||
                    string.IsNullOrWhiteSpace(state.RelativeDirectory))
                    continue;

                var directory = NormalizeRelativePath(state.RelativeDirectory);
                if (StartsWithNormalizedRoot(normalized, directory))
                    return true;
            }

            return false;
        }

        private static string NormalizeRelativePath(string path)
        {
            return (path ?? string.Empty)
                .Replace('\\', '/')
                .Trim('/');
        }

        private static bool StartsWithNormalizedRoot(string relativePath, string rootName)
        {
            if (string.IsNullOrEmpty(rootName)) return false;
            return string.Equals(relativePath, rootName, StringComparison.OrdinalIgnoreCase) ||
                   relativePath.StartsWith(rootName + "/", StringComparison.OrdinalIgnoreCase);
        }

        private static bool StartsWithRoot(string relativePath, string rootName)
        {
            if (string.IsNullOrEmpty(rootName)) return false;
            if (string.Equals(relativePath, rootName, StringComparison.OrdinalIgnoreCase)) return true;
            return relativePath.StartsWith(rootName + "/", StringComparison.OrdinalIgnoreCase) ||
                   relativePath.StartsWith(rootName + "\\", StringComparison.OrdinalIgnoreCase);
        }

        private void PatchHistoryWithOrphanDeletes(PluginConfiguration config, List<string> deletedPaths)
        {
            int moviesDeleted = 0, docsDeleted = 0, seriesDeleted = 0, docuDeleted = 0;
            var movieRoot  = (config.MovieRootFolderName       ?? string.Empty).Trim().TrimEnd('/', '\\');
            var docRoot    = (config.DocumentaryRootFolderName ?? string.Empty).Trim().TrimEnd('/', '\\');
            var seriesRoot = (config.SeriesRootFolderName      ?? string.Empty).Trim().TrimEnd('/', '\\');
            var docuRoot   = (config.DocuSeriesRootFolderName  ?? string.Empty).Trim().TrimEnd('/', '\\');
            var sep        = Path.DirectorySeparatorChar.ToString();

            foreach (var rel in deletedPaths)
            {
                var norm = rel.TrimStart('/', '\\');
                if (!string.IsNullOrEmpty(movieRoot)  && norm.StartsWith(movieRoot  + sep, StringComparison.OrdinalIgnoreCase)) { moviesDeleted++; continue; }
                if (!string.IsNullOrEmpty(docRoot)    && norm.StartsWith(docRoot    + sep, StringComparison.OrdinalIgnoreCase)) { docsDeleted++;   continue; }
                if (!string.IsNullOrEmpty(seriesRoot) && norm.StartsWith(seriesRoot + sep, StringComparison.OrdinalIgnoreCase)) { seriesDeleted++; continue; }
                if (!string.IsNullOrEmpty(docuRoot)   && norm.StartsWith(docuRoot   + sep, StringComparison.OrdinalIgnoreCase)) { docuDeleted++; }
            }

            if (moviesDeleted == 0 && docsDeleted == 0 && seriesDeleted == 0 && docuDeleted == 0)
                return;

            string newJson;
            lock (_historyLock)
            {
                var history = GetOrLoadHistory();
                bool needMovies = moviesDeleted > 0, needDocs = docsDeleted > 0,
                     needSeries = seriesDeleted > 0, needDocu  = docuDeleted  > 0;

                foreach (var entry in history)
                {
                    if (needMovies && entry.WasMovieSync)        { entry.MoviesDeleted  += moviesDeleted; needMovies = false; }
                    if (needDocs   && entry.WasDocumentarySync)  { entry.MoviesDeleted  += docsDeleted;   needDocs   = false; }
                    if (needSeries && entry.WasSeriesSync)       { entry.EpisodeDeleted += seriesDeleted; needSeries = false; }
                    if (needDocu   && entry.WasDocuSeriesSync)   { entry.EpisodeDeleted += docuDeleted;   needDocu   = false; }
                    if (!needMovies && !needDocs && !needSeries && !needDocu) break;
                }

                newJson = STJ.JsonSerializer.Serialize(_syncHistory, JsonOptions);
            }

            try
            {
                Plugin.Instance.Configuration.SyncHistoryJson = newJson;
                Plugin.Instance.SaveConfiguration();
            }
            catch (Exception ex)
            {
                _logger.Debug("Failed to persist orphan delete counts to history: {0}", ex.Message);
            }
        }

        public void ClearPendingOrphans()
        {
            var config = Plugin.InstanceOrNull?.Configuration;
            if (config == null) return;
            config.PendingOrphansJson = string.Empty;
            Plugin.Instance.SaveConfiguration();
        }
    }
}
