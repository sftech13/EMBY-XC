using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using System.Xml;
using Emby.Xtream.Plugin.Client.Models;
using Emby.Xtream.Plugin.Service;

namespace Emby.Xtream.Plugin.Tests
{
    internal static partial class Program
    {
        private static async Task<int> Main(string[] args)
        {
            var tests = new List<(string Name, Func<Task> Run)>
            {
                ("provider connection test uses unsaved User-Agent, supports blank and preserves old callers", ConnectionTestUsesEnteredUserAgentAsync),
                ("provider connection test rejects control characters in User-Agent", ConnectionTestRejectsInvalidUserAgentAsync),
                ("VOD category scope preserves legacy defaults and documentary inheritance", VodScopePreservesLegacyAndInheritanceAsync),
                ("empty explicit VOD selection preserves existing files without fetching", EmptyExplicitVodSelectionSkipsSafelyAsync),
                ("Stop Sync cancels only the requested library when syncs overlap", StopSyncTargetsRequestedLibraryAsync),
                ("pending orphan review is grouped by exact root and tied to the reviewed batch", StagedOrphanReviewMatchesSnapshotAsync),
                ("STRM defaults follow Emby data without moving saved paths", StrmDefaultFollowsEmbyDataAsync),
                ("FFprobe discovery prefers Emby configuration and supports Windows executable names", FfprobeDiscoveryUsesEmbyPathsAsync),
                ("reviewed cleanup resolves separate library roots and checks exact episode identity", OrphanReviewUsesSeparateLibraryRootsAsync),
                ("legacy Live TV filters migrate without broadening existing selections", LegacyLiveCategoriesPreserveSelectionsAsync),
                ("selected Live TV categories never widen when empty or temporarily absent", SelectedLiveCategoriesNeverWidenAsync),
                ("all Live TV categories retains saved picks and adult filtering", AllLiveCategoriesPreserveSavedPicksAsync),
                ("playback HTTP 429 stops the remaining validation batch", Playback429StopsRemainingBatchAsync),
                ("playback service preserves files and deferred state on HTTP 429", Playback429ServicePreservesDeferredStatesAsync),
                ("playback rate limit retains only requests already in flight", Playback429AllowsOnlyExistingInflightAsync),
                ("playback rate-limit breaker resets for a later sync", PlaybackRateLimitIsRunLocalAsync),
                ("playback circuit retains separate-run deletion safeguards", PlaybackOtherFailuresKeepDeletionGuardsAsync),
                ("canceling a playback-validation waiter starts no HTTP request", PlaybackGateCancellationDoesNotStartQueuedWorkAsync),
                ("near-limit ASCII and UTF-8 NFO filenames use short atomic temporary names", NfoTemporaryNamesStayShortAsync),
                ("second response preserves a recovering full single-viewer queue", SharedViewerJoinPreservesRecoveringQueueAsync),
                ("real response subscriptions wake a full queue without expanding its memory cap", LiveResponseSubscriptionHandoffAsync),
                ("handoff expires within a fixed budget and isolates a persistently stalled response", LiveHandoffExpiryIsBoundedAsync),
                ("a departing peer restores sole-viewer backpressure during handoff", LiveHandoffPeerDepartureAsync),
                ("handoff cancellation and disposal release pending chunk ownership", LiveHandoffCancellationAndDisposalAsync),
                ("rapid joins cannot renew the handoff budget until the backlog drains", LiveHandoffBudgetDoesNotRenewAsync),
                ("repeated response handoffs cannot postpone a full older queue's deadline", LiveHandoffChurnCannotExtendAsync),
                ("queue diagnostics distinguish dequeue from completed writes", LiveQueueDiagnosticsTrackDrainAsync),
                ("steady shared overflow remains bounded and drained queues are not failed", LiveSharedOverflowAndDrainRaceAsync),
                ("specials keep season zero, map seasons and explicit episode zero", EpisodeNumberingKeepsSpecialsAsync),
                ("selective layout correction retains caches, enrichment and unchanged paths", SelectiveSpecialsMigrationAsync),
                ("specials migration respects orphan thresholds and preview before removing old paths", SpecialsMigrationHonorsDeletionGuardsAsync),
                ("only legacy caches with omitted episode numbers need a selective refresh", AmbiguousLegacyEpisodeCacheIsRefreshedAsync),
                ("optional malformed metadata is tolerated without weakening media identity", TolerantOptionalProviderMetadataAsync),
                ("retry uses normal series paths and fresh details without clearing other libraries", RetryUsesNormalSeriesWriterAsync),
                ("failed series retries bypass a valid warm detail cache", RetryRefreshesOnlyFailedSeriesAsync),
                ("retry waits for an active sync in the same library pair", RetryWaitsForActiveSyncAsync),
                ("retry handles documentary libraries with normal routing and cache copyback", RetryKeepsDocumentaryRoutingAsync),
                ("failed, disabled and absent retry items remain failed and cancellation propagates", RetryFailureAndCancellationStaySafeAsync),
                ("safety: playback ownership requires exact provider, account and media path", OwnedPlaybackUrlIsStrictAsync),
                ("safety: deletion preserves unrelated content and metadata in mixed folders", OwnedDeletionPreservesForeignFilesAsync),
                ("safety: root boundaries and symbolic links are never deletion authority", OwnedDeletionRejectsEscapesAsync),
                ("safety: automatic orphan cleanup preserves foreign STRMs and standalone NFOs", AutomaticCleanupKeepsForeignFilesAsync),
                ("multi-episode NFO adoption preserves bytes, timestamps and independent fingerprints", NfoMultiEpisodeAdoptionAsync),
                ("multi-episode provider merges preserve exact sibling blocks", NfoMultiEpisodeMergesAreIsolatedAsync),
                ("ambiguous, truncated and unsafe multi-episode NFOs remain protected", NfoMultiEpisodeUnsafeInputsAsync),
                ("multi-episode NFOs preserve legacy baselines, enrichment and locks", NfoMultiEpisodeLegacyAndLocksAsync),
                ("existing enriched NFOs are adopted without changing bytes or timestamps", NfoAdoptionPreservesExistingFilesAsync),
                ("owned NFO fields merge real changes and preserve Emby enrichment", NfoThreeWayMergePreservesEnrichmentAsync),
                ("provider codec updates apply only to unmodified provider stream metadata", NfoOwnedCodecChangesAreNotLostAsync),
                ("atomic NFO commits defer concurrent saves rather than replacing them", NfoCommitPreservesConcurrentSavesAsync),
                ("formatting, ordering and external edits cannot cause NFO churn", NfoExternalChangesNeverCauseChurnAsync),
                ("locked and malformed NFOs are preserved and missing files restored", NfoLocksMalformedAndMissingAsync),
                ("ownership journal corruption and I/O failure preserve enriched NFOs", NfoJournalFailuresAreConservativeAsync),
                ("series metadata changes update one episode without rewriting siblings", SeriesNfoChangesArePerEpisodeAsync),
                ("adopting enriched series NFOs cannot queue an Emby refresh", SeriesNfoAdoptionDoesNotScheduleScanAsync),
                ("series fingerprint includes all emitted episode metadata fields", EpisodeFingerprintCoversWrittenFieldsAsync),
                ("VOD metadata cache survives restart and preserves local checks and canonical STRM ownership", VodCacheSurvivesRestartAndKeepsLocalChecksAsync),
                ("Movies and Documentaries share disk metadata without mixing genre routing", VodCacheIsSharedBetweenMoviesAndDocumentariesAsync),
                ("useful VOD metadata without genre avoids repeated provider requests", UsefulUnknownGenreMetadataIsCachedAsync),
                ("VOD cache validates account, catalog identity and fixed 24-hour freshness", VodCacheIdentityAndFreshnessAsync),
                ("fresh VOD metadata failures preserve known documentary routing and existing files", ExpiredVodMetadataRefreshesAndPreservesRoutingOnFailureAsync),
                ("VOD cache corruption, size limits and disk failures are isolated and safe", InvalidVodCacheAndBudgetAreSafeAsync),
                ("VOD cache population is on demand rather than a full metadata crawl", VodCacheDoesNotEagerlyPopulateKnownCatalogAsync),
                ("changed VOD catalogs and unavailable cache I/O still fetch fresh metadata", VodCatalogChangesAndCacheIoStillUseFreshMetadataAsync),
                ("cached VOD metadata restoration retains the orphan safety threshold", VodCacheRetainsOrphanThresholdAsync),
                ("canceling VOD cache population cannot write files or delete orphans", VodCacheCancellationPreservesFilesAsync),
                ("due weekly checks reuse the existing TV and documentary caches without rewriting them", WeeklyVerificationReusesExistingCacheAsync),
                ("cache reuse never extends the original seven-day verification deadline", CacheHitsNeverExtendVerificationDeadlineAsync),
                ("a successful cold cache population counts as full verification", FullColdRunCountsAsVerificationAsync),
                ("filename-only fast skips cannot renew provider verification", FilenameFastSkipDoesNotRenewVerificationAsync),
                ("incomplete detail coverage leaves the verification checkpoint unchanged", IncompleteCoverageKeepsVerificationCheckpointAsync),
                ("weekly checks fetch only expired entries while retaining fresh data", VerificationFetchesOnlyExpiredEntriesAsync),
                ("movie preparation reports progress without fabricating completed writes", MoviePreparationProgressIsSeparateAsync),
                ("series progress leaves the local-library-scan phase", SeriesPhaseLeavesLocalScanAsync),
                ("fatal catalog failures persist reasons without inventing failed items", FatalSyncFailureHistoryHasReasonAsync),
                ("aborted and incomplete syncs record actionable reasons", AbortedAndIncompleteSyncsHaveReasonsAsync),
                ("failure reasons retain timeout context while redacting secrets", SyncFailureReasonsArePrivateAndReadableAsync),
                ("new reporting preserves legacy history and task progress", ReportingKeepsLegacyHistoryAndProgressAsync),
                ("cached series details reapply local filtering after restart without rewriting NFOs", CachedDetailsReapplyLocalFilterAsync),
                ("cached docu-series details still remove and restore local duplicates", CachedDocuDetailsReapplyLocalFilterAsync),
                ("cached series detail retains orphan thresholds and playback-validation requirements", CachedSeriesOrphanThresholdIsPreservedAsync),
                ("cached duplicate series keep deterministic folder and episode ownership", CachedDuplicateSeriesOwnershipIsStableAsync),
                ("series detail disk cache validates scope, metadata, age, schema and episode IDs", SeriesDiskCacheValidationAsync),
                ("series detail disk cache is bounded and disk failures are nonfatal", SeriesDiskCacheBudgetAsync),
                ("series cache refresh guards force fresh details when required", SeriesCacheRefreshGuardsAsync),
                ("fresh series detail failures invalidate cache and preserve working episodes", FreshSeriesFailuresNeverUseStaleCacheAsync),
                ("complete VOD verifies only missing categories and preserves genre routing", MissingVodCategoriesOnlyAreVerifiedAsync),
                ("supplemental VOD catalogs preserve cross-list ownership and dictionary responses", SupplementalVodOwnershipIsPreservedAsync),
                ("failed missing-category verification preserves files and checkpoints", FailedVodVerificationPreservesEverythingAsync),
                ("missing VOD checks respect configured concurrency and cancellation", MissingVodVerificationConcurrencyAndCancellationAsync),
                ("paired sync waits instead of skipping and reads the finished checkpoint", SyncQueueWaitsInsteadOfSkippingAsync),
                ("canceling a queued sync leaves the active job and execution slot intact", SyncQueueCancellationDoesNotStartWorkAsync),
                ("pre-canceled sync never starts configuration or file work", SyncQueuePreCanceledWorkNeverStartsAsync),
                ("failed or canceled active sync releases its waiting job", SyncQueueFailureReleasesWaitingRunAsync),
                ("movie and series execution queues remain independent", SyncQueuePairsRemainIndependentAsync),
                ("documentary sync waits behind a manual movie sync and generates its files", MovieAndDocumentaryRunsShareQueueAsync),
                ("docu-series sync waits behind TV shows and generates its files", SeriesAndDocuSeriesRunsShareQueueAsync),
                ("queued sync rechecks eligibility and canceled waiters never fetch", QueuedSyncCanBeDisabledBeforeStartingAsync),
                ("empty series detail + HTTP 206 preserves every STRM", EmptyDetailAndWorkingEpisodesPreserveAllAsync),
                ("HTTP 200 media is alive", Http200MediaIsAliveAsync),
                ("HTTP 405 from Range GET is inconclusive", Http405RangeGetIsInconclusiveAsync),
                ("redirect chain retains Range GET and resolves HTTP 206", RedirectChainResolvesMediaAsync),
                ("same 404 on two separate runs qualifies one episode", TwoSeparate404RunsAreRequiredAsync),
                ("definitive failure state survives restart serialization", FailureStateSurvivesSerializationAsync),
                ("404 then 410 does not qualify", DifferentDefinitiveResultsDoNotAccumulateAsync),
                ("non-definitive response breaks failure sequence", InconclusiveResponseBreaksSequenceAsync),
                ("catalog absence is tracked per path across changing catalogs", PerPathCatalogAbsenceIsIndependentAsync),
                ("same stream ID leaves one canonical episode path", CanonicalEpisodePathSupersedesOldNameAsync),
                ("single live viewer backpressures instead of being dropped", SingleViewerBackpressurePreservesSubscriberAsync),
                ("second live viewer exits single-viewer backpressure", SecondViewerEndsSingleViewerBackpressureAsync),
                ("shared live viewer remains bounded when its queue fills", SharedViewerBufferRemainsBoundedAsync),
                ("legacy Emby mixed consumers keep the shared stream alive", LegacyMixedLiveConsumersRemainCountedAsync),
                ("Emby 4.10 first consumer closes without leaking a tuner slot", ModernLiveConsumerClosesCleanlyAsync),
                ("shared relay defaults and policy preserve original codecs and explicit HLS", SharedRelayDefaultsAndPolicyAsync),
                ("ordinary playback stops cannot trigger global transport overrides", SharedRelayFallbackIsConservativeAsync),
                ("shared relay uses configured loopback URLs and rejects unsafe destinations", SharedRelayUrlsAreLocalAsync),
                ("opening shared streams defers HTTP and separates upstream from relay paths", SharedRelayOpenIsDeferredAsync),
                ("native copier and transcoder relay consumer share one provider HTTP request", SharedRelayMixedConsumersUseOneUpstreamAsync),
                ("confirmed upstream stalls activate isolated HLS without client stops", UpstreamStallsActivateIsolatedHlsAsync),
                ("upstream stall fallback ignores idle, disabled and expired evidence", UpstreamStallSafeguardsAsync),
                ("live read watchdog distinguishes stalls from shutdown and unrelated cancellation", ReadStallCancellationIsExplicitAsync),
                ("EPG time shift moves timestamps and clamps to twelve hours", EpgTimeShiftIsAppliedAndClampedAsync),
                ("Live TV probe supplies bitrate and fractional frame rate", LiveTvProbeSuppliesPlaybackMetadataAsync),
                ("Live TV probe exposes embedded captions only when detected", LiveTvProbeExposesEmbeddedCaptionsAsync),
                ("Live TV probe estimates missing MPEG-TS bitrate from packets", LiveTvProbeEstimatesPacketBitRateAsync),
                ("fresh Live TV probe cache avoids repeated background probes", LiveTvProbeCacheRefreshIsThrottledAsync),
                ("cold Live TV tune receives completed probe metadata", ColdLiveTvTuneAwaitsProbeAsync),
                ("cold Live TV probe wait remains bounded", ColdLiveTvProbeWaitIsBoundedAsync),
                ("sanitized logs redact IPv6 addresses", SanitizedLogsRedactIpv6Async),
                ("genre routing separates documentary libraries without dropping unknown VOD", GenreRoutingSeparatesLibrariesAsync),
                ("movie NFO keeps provider metadata and generic codecs", RichMovieNfoUsesProviderMetadataAsync),
                ("episode NFO does not require codec data", EpisodeNfoWithoutCodecAsync),
                ("provider episode detail shape retains metadata and generic codecs", ProviderEpisodeMetadataDeserializesAsync),
                ("NFO metadata changes invalidate series smart skip", NfoMetadataChangesInvalidateSmartSkipAsync),
                ("owned NFO updates remain atomic and clean temporary files", NfoReplacementIsCompleteAsync),
                ("metadata-only series do not create show NFO folders", MetadataOnlySeriesDoesNotCreateShowNfoAsync),
                ("series delta fast path requires every safety guard", SeriesDeltaFastPathRequiresSafeguardsAsync),
                ("series delta fast path performs weekly full verification", SeriesDeltaFastPathExpiresAsync),
                ("series delta fast path rejects ambiguous or incomplete folders", SeriesDeltaFastPathValidatesFoldersAsync),
                ("series category snapshot preserves cross-listed and missing shows", SeriesCategorySnapshotTracksExplicitRemovalAsync),
                ("explicit series category removal is scoped and thresholded", ExplicitSeriesCategoryRemovalIsScopedAsync),
                ("targeted library refresh defers for matching Emby work", TargetedRefreshDefersForMatchingEmbyWorkAsync),
                ("provider catalogs retain large numeric and string IDs without collapsing", ProviderCatalogRetainsLargeIdsAsync),
                ("invalid provider catalogs fail before file writes or orphan cleanup", InvalidProviderCatalogProtectsFilesAsync),
                ("large series and episode IDs survive complete STRM synchronization", LargeProviderIdsSyncEndToEndAsync),
                ("large VOD IDs survive complete STRM synchronization", LargeVodIdsSyncEndToEndAsync),
                ("provider ID persistence remains compatible with old checkpoints", ProviderIdPersistenceIsCompatibleAsync),
                ("invalid episode IDs preserve working existing episodes", InvalidEpisodeIdsPreserveExistingFilesAsync),
                ("complete VOD selection preserves cross-listing and category order", CompleteVodSelectionPreservesMembershipAsync),
                ("complete VOD mode uses one fresh catalog for each sync", CompleteVodFetchIsFreshAsync),
                ("complete VOD mode retains movie and documentary genre separation", CompleteVodGenreRoutingIsPreservedAsync),
                ("complete VOD fallback preserves legacy category behavior", CompleteVodFallbackIsCompatibleAsync),
                ("invalid complete VOD responses preserve files and timestamps", InvalidCompleteVodCatalogProtectsFilesAsync),
                ("complete VOD category ownership preserves custom folder mapping", CompleteVodCustomFoldersArePreservedAsync),
                ("complete VOD setting survives documentary configuration copies", CompleteVodSettingIsCopiedAsync),
                ("canceling a complete VOD fetch never falls through into category requests", CompleteVodCancellationPreservesFilesAsync),
            };

            if (args.Length > 0)
            {
                if (args.Length != 1 || args[0] != "--safety-only") throw new ArgumentException("Unknown test selection");
                tests = tests.Where(test => test.Name.StartsWith("safety:", StringComparison.Ordinal)).ToList();
                if (tests.Count == 0) throw new InvalidOperationException("No safety tests selected");
            }
            foreach (var test in tests)
            {
                try
                {
                    await test.Run().ConfigureAwait(false);
                    Console.WriteLine("PASS " + test.Name);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("FAIL " + test.Name + ": " + ex.Message);
                    return 1;
                }
            }

            Console.WriteLine($"All {tests.Count} regression tests passed.");
            return 0;
        }

        private static Task MetadataOnlySeriesDoesNotCreateShowNfoAsync()
        {
            Assert(!StrmSyncService.ShouldWriteShowNfo(true, true, false, true, false, false),
                "NFO writing must remain off when every provider episode was filtered or absent");
            Assert(!StrmSyncService.ShouldWriteShowNfo(true, false, true, false, true, false),
                "a duplicate provider record must not write the owner folder's show NFO");
            Assert(!StrmSyncService.ShouldWriteShowNfo(false, true, true, false, true, false),
                "the NFO setting must still be respected");
            Assert(StrmSyncService.ShouldWriteShowNfo(true, true, true, false, true, false),
                "an owned series with a materialized STRM must write its show NFO");
            Assert(!StrmSyncService.ShouldWriteShowNfo(true, true, true, true, false, true),
                "an unchanged provider record must preserve its existing show NFO");
            Assert(StrmSyncService.ShouldWriteShowNfo(true, true, true, true, true, true),
                "changed provider metadata must update an existing show NFO");
            Assert(StrmSyncService.ShouldWriteShowNfo(true, true, true, true, false, false),
                "a missing show NFO must be created even when Smart Skip applies");
            return Task.CompletedTask;
        }


        private static Task UpstreamStallsActivateIsolatedHlsAsync()
        {
            var manager = AdaptiveHlsFallbackManager.Instance;
            manager.ResetForTests();
            var config = new PluginConfiguration
            {
                LiveTvOutputFormat = "ts", EnableAdaptiveHlsFallback = true,
                EnableSharedLiveTvRelay = false,
                AdaptiveHlsOverrideMinutes = 60,
            };
            var now = new DateTime(2026, 10, 19, 16, 0, 0, DateTimeKind.Utc);
            Assert(!manager.RecordUpstreamReadStall("xtream_live_42", 1, config, null, now),
                "a single stall must not switch transport");
            Assert(!manager.RecordUpstreamReadStall("xtream_live_43", 1, config, null, now),
                "another channel must not share stall evidence");
            Assert(!manager.RecordUpstreamReadStall("xtream_live_42", 2, config, null, now.AddSeconds(20)),
                "two stalls are still below the threshold");
            Assert(manager.RecordUpstreamReadStall("xtream_live_42", 1, config, null, now.AddSeconds(40)),
                "three confirmed stalls with active viewers must activate HLS without client stops");
            bool adaptive;
            Assert(manager.GetEffectiveOutputFormat(42, config, null, now.AddMinutes(1), out adaptive) == "m3u8" && adaptive,
                "the stalled channel's next tune must use HLS");
            Assert(manager.GetEffectiveOutputFormat(43, config, null, now.AddMinutes(1), out adaptive) == "ts" && !adaptive,
                "other channels must retain MPEG-TS");
            Assert(!manager.RecordUpstreamReadStall("xtream_live_42", 1, config, null, now.AddMinutes(10)),
                "an already active override must not be repeatedly extended by the old TS session");
            Assert(manager.GetEffectiveOutputFormat(42, config, null, now.AddMinutes(61), out adaptive) == "ts" && !adaptive,
                "the override must expire at its original configured deadline");
            manager.ResetForTests();
            return Task.CompletedTask;
        }

        private static Task UpstreamStallSafeguardsAsync()
        {
            var manager = AdaptiveHlsFallbackManager.Instance;
            manager.ResetForTests();
            var config = new PluginConfiguration
            {
                LiveTvOutputFormat = "ts", EnableAdaptiveHlsFallback = true,
                EnableSharedLiveTvRelay = false,
                AdaptiveHlsOverrideMinutes = 60,
            };
            var now = new DateTime(2026, 10, 19, 17, 0, 0, DateTimeKind.Utc);
            for (var i = 0; i < 4; i++)
            {
                Assert(!manager.RecordUpstreamReadStall("xtream_live_42", 0, config, null, now),
                    "no-viewer stalls must never count");
                Assert(!manager.RecordUpstreamReadStall("xtream_live_42_adaptive_hls", 1, config, null, now),
                    "HLS sessions must not contribute TS stall evidence");
            }
            config.EnableAdaptiveHlsFallback = false;
            for (var i = 0; i < 3; i++) manager.RecordUpstreamReadStall("xtream_live_42", 1, config, null, now);
            config.EnableAdaptiveHlsFallback = true;
            Assert(!manager.RecordUpstreamReadStall("xtream_live_42", 1, config, null, now),
                "disabled evidence must not accumulate");
            Assert(!manager.RecordUpstreamReadStall("xtream_live_42", 1, config, null, now.AddMinutes(6)),
                "old evidence must expire after five minutes");
            Assert(!manager.RecordUpstreamReadStall("xtream_live_42", 1, config, null, now.AddMinutes(7)),
                "two recent events must not reuse an expired event");
            bool adaptive;
            Assert(manager.GetEffectiveOutputFormat(42, config, null, now.AddMinutes(7), out adaptive) == "ts" && !adaptive,
                "ignored and expired stalls must leave TS unchanged");
            manager.ResetForTests();
            config.LiveTvOutputFormat = "m3u8";
            for (var i = 0; i < 3; i++) Assert(!manager.RecordUpstreamReadStall("xtream_live_42", 1, config, null, now),
                "a global HLS configuration must never trigger a TS fallback");
            manager.ResetForTests();
            return Task.CompletedTask;
        }

        private static async Task ReadStallCancellationIsExplicitAsync()
        {
            using (var parent = new CancellationTokenSource())
            using (var read = CancellationTokenSource.CreateLinkedTokenSource(parent.Token))
            using (var stream = new StallingReadStream(false))
            {
                try
                {
                    await XtreamLiveStream.ReadUpstreamAsync(stream, new byte[16], read, parent.Token,
                        TimeSpan.FromMilliseconds(40));
                    throw new InvalidOperationException("a wedged source must time out");
                }
                catch (XtreamLiveStream.UpstreamReadStallException ex)
                {
                    Assert(ex.Message.Contains("reason=read-stall idleMs=") && ex.Message.Contains("timeoutMs=40"),
                        "confirmed watchdog failures must carry timing and an unambiguous classification");
                }
            }
            using (var parent = new CancellationTokenSource())
            using (var read = CancellationTokenSource.CreateLinkedTokenSource(parent.Token))
            using (var stream = new StallingReadStream(false))
            {
                parent.CancelAfter(30);
                try
                {
                    await XtreamLiveStream.ReadUpstreamAsync(stream, new byte[16], read, parent.Token,
                        TimeSpan.FromSeconds(2));
                    throw new InvalidOperationException("shutdown must cancel the read");
                }
                catch (OperationCanceledException) { }
            }
            using (var parent = new CancellationTokenSource())
            using (var read = CancellationTokenSource.CreateLinkedTokenSource(parent.Token))
            using (var stream = new StallingReadStream(true))
            {
                try
                {
                    await XtreamLiveStream.ReadUpstreamAsync(stream, new byte[16], read, parent.Token,
                        TimeSpan.FromSeconds(2));
                    throw new InvalidOperationException("the injected cancellation must propagate");
                }
                catch (OperationCanceledException) { }
            }
            using (var parent = new CancellationTokenSource())
            using (var read = CancellationTokenSource.CreateLinkedTokenSource(parent.Token))
            using (var stream = new MemoryStream(new byte[] { 1, 2, 3 }))
            {
                Assert(await XtreamLiveStream.ReadUpstreamAsync(stream, new byte[16], read, parent.Token,
                    TimeSpan.FromMilliseconds(30)) == 3, "normal source bytes must pass through");
                await Task.Delay(60);
                Assert(!read.IsCancellationRequested, "the watchdog must be disarmed between reads and during backpressure");
                Assert(await XtreamLiveStream.ReadUpstreamAsync(stream, new byte[16], read, parent.Token,
                    TimeSpan.FromMilliseconds(30)) == 0, "EOF must remain a separate failure classification");
            }
        }

        private sealed class StallingReadStream : Stream
        {
            private readonly bool _unrelatedCancellation;
            internal StallingReadStream(bool unrelatedCancellation) { _unrelatedCancellation = unrelatedCancellation; }
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token)
            {
                if (_unrelatedCancellation) throw new OperationCanceledException("unrelated cancellation");
                await Task.Delay(Timeout.Infinite, token);
                return 0;
            }
        }

        private static Task PerPathCatalogAbsenceIsIndependentAsync()
        {
            var state = new EpisodePlaybackValidationState
            {
                EpisodeId = 42,
                RelativePath = "Show/Season 01/Show - S01E01.strm",
            };
            var firstObserved = DateTime.UtcNow;

            Assert(!EpisodePlaybackValidator.ObserveCatalogAbsence(
                    state, "catalog-a", firstObserved),
                "one completed sync absence must preserve the path");
            Assert(!EpisodePlaybackValidator.ObserveCatalogAbsence(
                    state, "catalog-a", firstObserved.AddSeconds(1)),
                "the same sync must not count the path absent twice");
            Assert(EpisodePlaybackValidator.ObserveCatalogAbsence(
                    state, "catalog-b-with-unrelated-changes", firstObserved.AddDays(1)),
                "a second sync absence must qualify independently of the whole-catalog fingerprint");
            Assert(state.ConsecutiveCatalogAbsences == 2,
                "exactly two separate sync absences must be recorded");
            return Task.CompletedTask;
        }

        private static Task CanonicalEpisodePathSupersedesOldNameAsync()
        {
            var root = Path.Combine(Path.GetTempPath(), "xc2emby-canonical-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var oldPath = Path.Combine(root, "Show - S01E01.strm");
                var canonicalPath = Path.Combine(root, "Show - S01E01 - Pilot.strm");
                var alternateCurrentPath = Path.Combine(root, "Mirror - S01E01 - Pilot.strm");
                const string streamUrl = "https://provider.invalid/series/user/pass/42001.mkv";
                File.WriteAllText(oldPath, streamUrl);
                File.WriteAllText(canonicalPath, streamUrl);

                var currentPaths = new ConcurrentDictionary<long, ConcurrentDictionary<string, byte>>();
                var oneCurrentPath = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
                oneCurrentPath[canonicalPath] = 0;
                currentPaths[42001] = oneCurrentPath;

                var superseded = StrmSyncService.FindSupersededEpisodePaths(
                    new[] { oldPath },
                    currentPaths);
                Assert(superseded.SequenceEqual(new[] { oldPath }),
                    "the old filename with the same stream ID must be superseded");

                File.WriteAllText(alternateCurrentPath, streamUrl);
                currentPaths[42001][alternateCurrentPath] = 0;
                superseded = StrmSyncService.FindSupersededEpisodePaths(
                    new[] { oldPath },
                    currentPaths);
                Assert(superseded.Count == 0,
                    "ambiguous multiple current paths must preserve the older path");
            }
            finally
            {
                Directory.Delete(root, true);
            }

            return Task.CompletedTask;
        }

        private static Task SeriesDeltaFastPathRequiresSafeguardsAsync()
        {
            Assert(StrmSyncService.CanUseSeriesDeltaFastPath(
                    true, 200, 200, true, true, false, 12, true),
                "an unchanged checkpointed series with existing files must use the fast path");
            Assert(!StrmSyncService.CanUseSeriesDeltaFastPath(
                    false, 200, 200, true, true, false, 12, true),
                "Smart Skip must remain the user-facing fast-path switch");
            Assert(!StrmSyncService.CanUseSeriesDeltaFastPath(
                    true, 200, 201, true, true, false, 12, true),
                "a changed provider timestamp must fetch series detail");
            Assert(!StrmSyncService.CanUseSeriesDeltaFastPath(
                    true, 200, 200, false, true, false, 12, true),
                "a series without a successful episode checkpoint must fetch detail");
            Assert(!StrmSyncService.CanUseSeriesDeltaFastPath(
                    true, 200, 200, true, false, false, 12, true),
                "changed generation settings must force a complete detail pass");
            Assert(!StrmSyncService.CanUseSeriesDeltaFastPath(
                    true, 200, 200, true, true, true, 12, true),
                "an overdue full verification must bypass the fast path");
            Assert(!StrmSyncService.CanUseSeriesDeltaFastPath(
                    true, 200, 200, true, true, false, 0, true),
                "missing STRMs must fetch detail so they can be recreated");
            Assert(!StrmSyncService.CanUseSeriesDeltaFastPath(
                    true, 200, 200, true, true, false, 12, false),
                "missing required NFOs must fetch detail so they can be created");
            return Task.CompletedTask;
        }

        private static Task SeriesDeltaFastPathExpiresAsync()
        {
            var now = new DateTime(2026, 9, 29, 12, 0, 0, DateTimeKind.Utc);
            Assert(StrmSyncService.IsSeriesFullVerificationDue(0, now),
                "a missing full-verification checkpoint must force a full pass");
            Assert(!StrmSyncService.IsSeriesFullVerificationDue(now.AddDays(-6).Ticks, now),
                "a recent complete verification must allow delta sync");
            Assert(StrmSyncService.IsSeriesFullVerificationDue(now.AddDays(-7).Ticks, now),
                "seven days must force another complete verification");
            Assert(StrmSyncService.IsSeriesFullVerificationDue(now.AddMinutes(1).Ticks, now),
                "a future checkpoint must be treated as invalid");
            return Task.CompletedTask;
        }

        private static Task SeriesDeltaFastPathValidatesFoldersAsync()
        {
            var root = Path.Combine(Path.GetTempPath(), "xc2emby-delta-" + Guid.NewGuid().ToString("N"));
            var show = Path.Combine(root, "TV Shows", "Example Show");
            var season = Path.Combine(show, "Season 01");
            try
            {
                Directory.CreateDirectory(season);
                var first = Path.Combine(season, "Example Show - S01E01.strm");
                var second = Path.Combine(season, "Example Show - S01E02.strm");
                File.WriteAllText(first, "https://provider.invalid/series/u/p/1.mkv");
                File.WriteAllText(second, "https://provider.invalid/series/u/p/2.mkv");

                var paths = StrmSyncService.FindExistingSeriesFilesForFastPath(
                    root, "TV Shows", "Example Show");
                Assert(paths.Length == 2, "one unambiguous folder must expose all existing STRMs");
                Assert(StrmSyncService.RequiredSeriesNfosPresent(paths, false),
                    "NFO files must not be required when NFO writing is disabled");
                Assert(!StrmSyncService.RequiredSeriesNfosPresent(paths, true),
                    "missing NFO files must prevent the fast path");

                File.WriteAllText(Path.Combine(show, "tvshow.nfo"), "<tvshow />");
                File.WriteAllText(Path.ChangeExtension(first, ".nfo"), "<episodedetails />");
                File.WriteAllText(Path.ChangeExtension(second, ".nfo"), "<episodedetails />");
                Assert(StrmSyncService.RequiredSeriesNfosPresent(paths, true),
                    "complete show and episode NFOs must permit the fast path");

                var config = new Emby.Xtream.Plugin.PluginConfiguration
                {
                    BaseUrl = "https://provider.invalid",
                    Username = "u",
                    Password = "p",
                };
                Assert(StrmSyncService.ExistingSeriesStrmMatchesSettings(first, config),
                    "legacy checkpoints may be adopted when an existing STRM matches current connection settings");
                config.Password = "changed";
                Assert(!StrmSyncService.ExistingSeriesStrmMatchesSettings(first, config),
                    "legacy checkpoints must be rejected after connection settings change");

                Directory.CreateDirectory(Path.Combine(root, "TV Shows", "Example Show [tmdbid=1]"));
                Assert(StrmSyncService.FindExistingSeriesFilesForFastPath(
                        root, "TV Shows", "Example Show").Length == 0,
                    "multiple matching folders must fall back to normal detail resolution");
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
            return Task.CompletedTask;
        }

        private static Task SeriesCategorySnapshotTracksExplicitRemovalAsync()
        {
            var previous = new SeriesCategorySnapshot
            {
                SelectedCategoryIds = new[] { 1, 2 },
                Series = new Dictionary<string, SeriesCategoryPathState>
                {
                    ["101"] = new SeriesCategoryPathState
                    {
                        SeriesId = 101,
                        CategoryId = 1,
                        RelativeDirectory = Path.Combine("TV Shows", "Cross Listed"),
                    },
                    ["102"] = new SeriesCategoryPathState
                    {
                        SeriesId = 102,
                        CategoryId = 1,
                        RelativeDirectory = Path.Combine("TV Shows", "Removed"),
                    },
                    ["202"] = new SeriesCategoryPathState
                    {
                        SeriesId = 202,
                        CategoryId = 2,
                        RelativeDirectory = Path.Combine("TV Shows", "Temporarily Missing"),
                    },
                },
            };
            var current = new Dictionary<string, SeriesCategoryPathState>
            {
                ["101"] = new SeriesCategoryPathState
                {
                    SeriesId = 101,
                    CategoryId = 2,
                    RelativeDirectory = Path.Combine("TV Shows", "Cross Listed"),
                },
            };

            var next = StrmSyncService.UpdateSeriesCategorySnapshot(
                previous,
                new[] { 2 },
                current,
                new[] { 1 });
            Assert(next.SelectedCategoryIds.SequenceEqual(new[] { 2 }),
                "a handled deselection must leave only currently selected categories");
            Assert(next.Series["101"].CategoryId == 2,
                "a cross-listed series must move to its still-selected category");
            Assert(!next.Series.ContainsKey("102"),
                "a handled removed-category-only series must leave the snapshot");
            Assert(next.Series.ContainsKey("202"),
                "a temporarily missing series in a selected category must remain protected");

            var roundTrip = StrmSyncService.DeserializeSeriesCategorySnapshot(
                StrmSyncService.SerializeSeriesCategorySnapshot(next));
            Assert(roundTrip.Series.Count == next.Series.Count &&
                   roundTrip.SelectedCategoryIds.SequenceEqual(next.SelectedCategoryIds),
                "category ownership must survive persistent serialization");
            return Task.CompletedTask;
        }

        private static Task ExplicitSeriesCategoryRemovalIsScopedAsync()
        {
            var root = Path.Combine(Path.GetTempPath(), "xc2emby-category-" + Guid.NewGuid().ToString("N"));
            var showsRoot = Path.Combine(root, "TV Shows");
            try
            {
                var removedSeason = Path.Combine(showsRoot, "Removed Show", "Season 01");
                var selectedSeason = Path.Combine(showsRoot, "Selected Show", "Season 01");
                var sharedSeason = Path.Combine(showsRoot, "Shared Show", "Season 01");
                Directory.CreateDirectory(removedSeason);
                Directory.CreateDirectory(selectedSeason);
                Directory.CreateDirectory(sharedSeason);

                var removedOne = Path.Combine(removedSeason, "Removed Show - S01E01.strm");
                var removedTwo = Path.Combine(removedSeason, "Removed Show - S01E02.strm");
                var selected = Path.Combine(selectedSeason, "Selected Show - S01E01.strm");
                var shared = Path.Combine(sharedSeason, "Shared Show - S01E01.strm");
                File.WriteAllText(removedOne, "removed-1");
                File.WriteAllText(removedTwo, "removed-2");
                File.WriteAllText(selected, "selected");
                File.WriteAllText(shared, "shared");

                var snapshot = new SeriesCategorySnapshot
                {
                    SelectedCategoryIds = new[] { 1, 2 },
                    Series = new Dictionary<string, SeriesCategoryPathState>
                    {
                        ["101"] = new SeriesCategoryPathState
                        {
                            SeriesId = 101,
                            CategoryId = 1,
                            RelativeDirectory = Path.Combine("TV Shows", "Removed Show"),
                        },
                        ["102"] = new SeriesCategoryPathState
                        {
                            SeriesId = 102,
                            CategoryId = 1,
                            RelativeDirectory = Path.Combine("TV Shows", "Shared Show"),
                        },
                        ["103"] = new SeriesCategoryPathState
                        {
                            SeriesId = 103,
                            CategoryId = 1,
                            RelativeDirectory = Path.Combine("..", "outside"),
                        },
                        ["202"] = new SeriesCategoryPathState
                        {
                            SeriesId = 202,
                            CategoryId = 2,
                            RelativeDirectory = Path.Combine("TV Shows", "Selected Show"),
                        },
                        ["203"] = new SeriesCategoryPathState
                        {
                            SeriesId = 203,
                            CategoryId = 2,
                            RelativeDirectory = Path.Combine("TV Shows", "Shared Show"),
                        },
                    },
                };
                var currentAssignments = new Dictionary<string, SeriesCategoryPathState>
                {
                    ["202"] = snapshot.Series["202"],
                    ["203"] = snapshot.Series["203"],
                };
                var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    selected,
                    shared,
                };

                var plan = StrmSyncService.BuildExplicitCategoryRemovalPlan(
                    root,
                    showsRoot,
                    snapshot,
                    new[] { 2 },
                    new long[] { 202, 203 },
                    currentAssignments,
                    written,
                    new HashSet<string>(StringComparer.OrdinalIgnoreCase));

                Assert(plan.RemovedCategoryIds.SetEquals(new[] { 1 }),
                    "only the deliberately unchecked category must enter explicit cleanup");
                Assert(plan.CandidatePaths.Count == 2 &&
                       plan.CandidatePaths.Contains(removedOne) &&
                       plan.CandidatePaths.Contains(removedTwo),
                    "only files owned by the removed category's unique directory may be deleted");
                Assert(!plan.CandidatePaths.Contains(selected) &&
                       !plan.CandidatePaths.Contains(shared),
                    "selected and shared directories must remain protected");
                Assert(plan.BlockedCategoryIds.Contains(1),
                    "shared or out-of-root ownership must keep the category checkpoint pending");
                Assert(StrmSyncService.IsExplicitCategoryRemovalWithinSafetyThreshold(2, 20, 0.20),
                    "a removal below the configured threshold must proceed");
                Assert(!StrmSyncService.IsExplicitCategoryRemovalWithinSafetyThreshold(5, 20, 0.20),
                    "a removal above the configured threshold must remain blocked");
                Assert(StrmSyncService.IsExplicitCategoryRemovalWithinSafetyThreshold(20, 20, 0),
                    "a zero threshold must retain the existing disabled-threshold behavior");

                var config = new PluginConfiguration
                {
                    SeriesRootFolderName = "TV Shows",
                    DocuSeriesRootFolderName = "Docu Series",
                    SelectedSeriesCategoryIds = new[] { 2 },
                    SeriesCategorySnapshotJson =
                        StrmSyncService.SerializeSeriesCategorySnapshot(snapshot),
                };
                var removedRelative = Path.Combine(
                    "TV Shows", "Removed Show", "Season 01", "Removed Show - S01E01.strm");
                var selectedRelative = Path.Combine(
                    "TV Shows", "Selected Show", "Season 01", "Selected Show - S01E01.strm");
                Assert(StrmSyncService.IsExplicitCategoryRemovalPendingPath(config, removedRelative),
                    "preview commit must recognize an episode from a deliberately unchecked category");
                Assert(!StrmSyncService.IsExplicitCategoryRemovalPendingPath(config, selectedRelative),
                    "preview commit must not bypass playback safeguards for a selected category");
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
            return Task.CompletedTask;
        }


        private static async Task EmptyDetailAndWorkingEpisodesPreserveAllAsync()
        {
            // This is the stale-detail scenario: get_series_info returned empty, so
            // every existing episode must be decided from its own playback URL.
            object emptySeriesDetail = null;
            Assert(emptySeriesDetail == null, "test precondition: detail response is empty");

            var handler = new QueueHandler(
                Enumerable.Range(0, 4).Select(_ => MediaResponse(HttpStatusCode.PartialContent)).ToArray());
            var validator = new EpisodePlaybackValidator(new HttpClient(handler));
            var states = Enumerable.Range(1, 4)
                .Select(id => new EpisodePlaybackValidationState { EpisodeId = id })
                .ToArray();

            for (var i = 0; i < states.Length; i++)
            {
                var result = await validator.ValidateAsync(
                    "https://provider.invalid/series/u/p/" + (i + 1) + ".mkv",
                    CancellationToken.None).ConfigureAwait(false);
                var mayDelete = EpisodePlaybackValidator.ApplyResult(
                    states[i],
                    result,
                    "sync-run-1",
                    DateTime.UtcNow);
                Assert(result.Kind == EpisodePlaybackResultKind.Alive, "HTTP 206 media must be alive");
                Assert(!mayDelete, "working episode must be preserved");
                Assert(states[i].ConsecutiveDefinitiveFailures == 0, "alive episode must have zero failures");
            }

            Assert(handler.Requests.Count == states.Length, "every existing episode must be tested individually");
            Assert(handler.Requests.All(request =>
                request.Method == HttpMethod.Get &&
                request.Headers.Range?.Ranges.Single().From == 0 &&
                request.Headers.Range?.Ranges.Single().To == EpisodePlaybackValidator.RangeBytes - 1 &&
                request.Headers.UserAgent.ToString() == EpisodePlaybackValidator.DefaultMediaUserAgent),
                "validation must use a VLC-compatible 1 KB Range GET, never HEAD");
        }

        private static Task GenreRoutingSeparatesLibrariesAsync()
        {
            Assert(StrmSyncService.ShouldIncludeVodForGenreRouting("Documentary, History", true),
                "documentary VOD must enter Documentaries");
            Assert(!StrmSyncService.ShouldIncludeVodForGenreRouting("Documentary, History", false),
                "documentary VOD must not be duplicated in Movies");
            Assert(StrmSyncService.ShouldIncludeVodForGenreRouting("Drama", false),
                "ordinary VOD must remain in Movies");
            Assert(!StrmSyncService.ShouldIncludeVodForGenreRouting("Drama", true),
                "ordinary VOD must not enter Documentaries");
            Assert(StrmSyncService.ShouldIncludeVodForGenreRouting(null, false),
                "missing VOD genre must safely fall back to Movies");
            Assert(!StrmSyncService.ShouldIncludeVodForGenreRouting(null, true),
                "missing VOD genre must not create a documentary duplicate");
            Assert(StrmSyncService.IsDocuSeriesGenre("Reality-TV"),
                "Reality series must enter DocuSeries");
            Assert(StrmSyncService.IsDocuSeriesGenre("Crime, Documentary"),
                "Documentary series must enter DocuSeries");
            Assert(!StrmSyncService.IsDocuSeriesGenre("Drama, Comedy"),
                "ordinary series must remain in TV Shows");
            return Task.CompletedTask;
        }

        private static Task RichMovieNfoUsesProviderMetadataAsync()
        {
            var directory = Path.Combine(Path.GetTempPath(), "xc2emby-nfo-" + Guid.NewGuid().ToString("N"));
            var path = Path.Combine(directory, "Alien (1979).nfo");
            try
            {
                var detail = new VodDetailInfo
                {
                    Name = "Provider title that should not replace the cleaned title",
                    TmdbId = "348",
                    Genre = "Horror, Science Fiction",
                    Plot = "A test plot & escaped value.",
                    Cast = "Sigourney Weaver, Tom Skerritt",
                    Director = "Ridley Scott",
                    ReleaseDate = "1979-05-25",
                    DurationSecs = 7020,
                    Rating = "8.17",
                    MediaInfo = new EpisodeMediaInfo
                    {
                        VideoCodec = "hevc",
                        AudioCodec = "eac3",
                        Resolution = "3840x2160",
                        FrameRate = "60000/1001",
                        Channels = 6,
                    },
                };

                Assert(NfoWriter.WriteMovieNfo(path, "Alien (1979)", detail, 1979),
                    "a missing movie NFO must be created");
                var content = File.ReadAllText(path);
                Assert(content.Contains("<title>Alien (1979)</title>"),
                    "the cleaned library title must win over the raw provider title");
                Assert(content.Contains("<uniqueid type=\"tmdb\" default=\"true\">348</uniqueid>"),
                    "provider TMDB ID must be written independently of folder naming");
                Assert(content.Contains("A test plot &amp; escaped value."),
                    "provider plot must be XML escaped");
                Assert(content.Contains("<codec>hevc</codec>") &&
                       content.Contains("<codec>eac3</codec>") &&
                       content.Contains("<width>3840</width>"),
                    "generic flat codec fields must become Kodi streamdetails");
                Assert(!NfoWriter.WriteMovieNfo(path, "Alien (1979)", detail, 1979),
                    "an identical NFO must not be rewritten");
            }
            finally
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
            return Task.CompletedTask;
        }

        private static Task EpisodeNfoWithoutCodecAsync()
        {
            var directory = Path.Combine(Path.GetTempPath(), "xc2emby-episode-nfo-" + Guid.NewGuid().ToString("N"));
            var path = Path.Combine(directory, "Show - S01E01.nfo");
            try
            {
                var episode = new EpisodeInfo
                {
                    Title = "Pilot",
                    Season = 1,
                    EpisodeNum = 1,
                    Info = new EpisodeMediaInfo
                    {
                        Plot = "The series begins.",
                        ReleaseDate = "2026-09-23",
                        DurationSecs = 3060,
                        Rating = "7.5",
                    },
                };
                Assert(NfoWriter.WriteEpisodeNfo(path, "Pilot", 1, 1, episode),
                    "descriptive episode metadata must create an NFO without codecs");
                var content = File.ReadAllText(path);
                Assert(content.Contains("<aired>2026-09-23</aired>"), "episode air date must be written");
                Assert(content.Contains("<plot>The series begins.</plot>"), "episode plot must be written");
                Assert(content.Contains("<runtime>51</runtime>"), "episode runtime must be written in minutes");
                Assert(!content.Contains("<streamdetails>"),
                    "missing optional codec data must omit only streamdetails");
            }
            finally
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
            return Task.CompletedTask;
        }

        private static Task NfoMetadataChangesInvalidateSmartSkipAsync()
        {
            var episodes = new Dictionary<string, List<EpisodeInfo>>
            {
                ["1"] = new List<EpisodeInfo>
                {
                    new EpisodeInfo
                    {
                        Id = 101,
                        Season = 1,
                        EpisodeNum = 1,
                        ContainerExtension = "mkv",
                        Info = new EpisodeMediaInfo { Plot = "Original plot" },
                    },
                },
            };
            var withNfo = new PluginConfiguration { EnableNfoFiles = true };
            var withoutNfo = new PluginConfiguration { EnableNfoFiles = false };
            var nfoBefore = StrmSyncService.ComputeSeriesSyncFingerprint(episodes, withNfo);
            var strmBefore = StrmSyncService.ComputeSeriesSyncFingerprint(episodes, withoutNfo);
            episodes["1"][0].Info.Plot = "Updated plot";
            var nfoAfter = StrmSyncService.ComputeSeriesSyncFingerprint(episodes, withNfo);
            var strmAfter = StrmSyncService.ComputeSeriesSyncFingerprint(episodes, withoutNfo);
            Assert(nfoBefore != nfoAfter, "NFO-enabled sync must notice provider metadata changes");
            Assert(strmBefore == strmAfter, "metadata-only changes must not invalidate STRM-only smart skip");
            return Task.CompletedTask;
        }

        private static Task NfoReplacementIsCompleteAsync()
        {
            var directory = Path.Combine(Path.GetTempPath(), "xc2emby-atomic-nfo-" + Guid.NewGuid().ToString("N"));
            var path = Path.Combine(directory, "Movie.nfo");
            try
            {
                using (var ownership = new NfoOwnershipState(Path.Combine(directory, "State"), directory, "test"))
                {
                    Assert(NfoWriter.WriteMovieNfo(
                        path,
                        "First title",
                        new VodDetailInfo { Plot = "First plot" },
                        1955, ownership),
                        "the first NFO must be created");
                    Assert(NfoWriter.WriteMovieNfo(
                        path,
                        "Replacement title",
                        new VodDetailInfo { Plot = "Replacement plot" },
                        1956, ownership),
                        "changed owned metadata must update the prior file");

                    var document = new XmlDocument();
                    document.Load(path);
                    Assert(document.DocumentElement?.Name == "movie", "the replacement must remain one complete XML document");
                    Assert(document.SelectSingleNode("/movie/title")?.InnerText == "Replacement title",
                        "the final path must contain the updated owned title");
                    Assert(!Directory.EnumerateFiles(directory, "*.xc2emby-*.tmp").Any(),
                        "atomic NFO writes must not leave temporary files behind");
                }
            }
            finally
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
            return Task.CompletedTask;
        }

        private static Task TargetedRefreshDefersForMatchingEmbyWorkAsync()
        {
            var targets = new long[] { 10, 20 };
            Assert(StrmSyncService.ShouldDeferTargetedLibraryRefresh(true, targets, Array.Empty<long>(), Array.Empty<long>()),
                "a global Emby scan must postpone the targeted refresh");
            Assert(StrmSyncService.ShouldDeferTargetedLibraryRefresh(false, targets, new long[] { 20 }, Array.Empty<long>()),
                "an active refresh of the same library must postpone the targeted refresh");
            Assert(StrmSyncService.ShouldDeferTargetedLibraryRefresh(false, targets, Array.Empty<long>(), new long[] { 99 }),
                "a queued child refresh already mapped to the target must postpone the targeted refresh");
            Assert(!StrmSyncService.ShouldDeferTargetedLibraryRefresh(false, targets, new long[] { 30 }, Array.Empty<long>()),
                "unrelated Emby refresh work must not block the target library");
            return Task.CompletedTask;
        }

        private static Task ProviderEpisodeMetadataDeserializesAsync()
        {
            const string json = @"{
              ""episodes"": {
                ""1"": [{
                  ""id"": ""5001"", ""episode_num"": 1, ""season"": 1,
                  ""title"": ""Pilot"", ""container_extension"": ""mkv"",
                  ""info"": {
                    ""plot"": ""Provider plot"", ""releaseDate"": ""2026-09-23"",
                    ""duration"": ""00:51:00"", ""duration_secs"": ""3060"",
                    ""rating"": 7.5, ""movie_image"": ""https://images.invalid/episode.jpg"",
                    ""video_codec"": ""hevc"", ""audio_codec"": ""eac3"",
                    ""resolution"": ""3840x2160"", ""channels"": ""6""
                  }
                }]
              },
              ""info"": {""name"": ""Test Show"", ""releaseDate"": ""2026-09-23""}
            }";
            var options = new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString,
            };
            var detail = JsonSerializer.Deserialize<SeriesDetailInfo>(json, options);
            var episode = detail.Episodes["1"][0];
            Assert(episode.Info.Plot == "Provider plot", "provider episode plot must survive deserialization");
            Assert(episode.Info.ReleaseDate == "2026-09-23", "provider episode date must survive deserialization");
            Assert(episode.Info.DurationSecs == 3060, "string duration_secs must deserialize flexibly");
            Assert(episode.Info.VideoCodec == "hevc" && episode.Info.AudioCodec == "eac3",
                "generic flat codec aliases must survive deserialization");
            Assert(episode.Info.Width == null && episode.Info.Resolution == "3840x2160",
                "generic resolution must remain available for NFO parsing");
            return Task.CompletedTask;
        }

        private static async Task Http200MediaIsAliveAsync()
        {
            var validator = new EpisodePlaybackValidator(new HttpClient(
                new QueueHandler(MediaResponse(HttpStatusCode.OK))));
            var result = await validator.ValidateAsync(
                "https://provider.invalid/series/u/p/1.mkv",
                CancellationToken.None).ConfigureAwait(false);
            Assert(result.Kind == EpisodePlaybackResultKind.Alive, "HTTP 200 media data must be alive");
        }

        private static async Task Http405RangeGetIsInconclusiveAsync()
        {
            var handler = new QueueHandler(new HttpResponseMessage(HttpStatusCode.MethodNotAllowed));
            var validator = new EpisodePlaybackValidator(new HttpClient(handler));
            var result = await validator.ValidateAsync(
                "https://provider.invalid/series/u/p/1.mkv",
                CancellationToken.None).ConfigureAwait(false);

            Assert(result.Kind == EpisodePlaybackResultKind.Inconclusive,
                "HTTP 405 must preserve the episode as inconclusive");
            Assert(result.StatusCode == 405, "HTTP 405 must be recorded for diagnostics");
            Assert(handler.Requests.Single().Method == HttpMethod.Get,
                "HTTP 405 must have resulted from a GET, not a HEAD request");
            Assert(handler.Requests.Single().Headers.Range?.Ranges.Single().From == 0 &&
                handler.Requests.Single().Headers.Range?.Ranges.Single().To == EpisodePlaybackValidator.RangeBytes - 1,
                "the HTTP 405 request must still be a bounded 1 KB Range GET");
        }

        private static async Task RedirectChainResolvesMediaAsync()
        {
            var firstRedirect = new HttpResponseMessage(HttpStatusCode.Found);
            firstRedirect.Headers.Location = new Uri("/proxy/episode", UriKind.Relative);
            var secondRedirect = new HttpResponseMessage(HttpStatusCode.TemporaryRedirect);
            secondRedirect.Headers.Location = new Uri("https://media.invalid/object/episode.mkv");
            var handler = new QueueHandler(
                firstRedirect,
                secondRedirect,
                MediaResponse(HttpStatusCode.PartialContent));
            var validator = new EpisodePlaybackValidator(new HttpClient(handler));

            var result = await validator.ValidateAsync(
                "https://provider.invalid/series/u/p/1.mkv",
                CancellationToken.None).ConfigureAwait(false);

            Assert(result.Kind == EpisodePlaybackResultKind.Alive,
                "302/307 chain ending in HTTP 206 media must be alive");
            Assert(handler.Requests.Count == 3, "all redirect hops must be followed");
            Assert(handler.Requests.All(request =>
                request.Method == HttpMethod.Get &&
                request.Headers.Range?.Ranges.Single().From == 0 &&
                request.Headers.Range?.Ranges.Single().To == EpisodePlaybackValidator.RangeBytes - 1),
                "the 1 KB Range GET must be reapplied at every redirect hop");
        }

        private static async Task TwoSeparate404RunsAreRequiredAsync()
        {
            var validator = new EpisodePlaybackValidator(new HttpClient(new QueueHandler(
                new HttpResponseMessage(HttpStatusCode.NotFound),
                new HttpResponseMessage(HttpStatusCode.NotFound))));
            var state = new EpisodePlaybackValidationState { EpisodeId = 7 };

            var first = await validator.ValidateAsync("https://provider.invalid/series/u/p/7.mkv", CancellationToken.None);
            Assert(!EpisodePlaybackValidator.ApplyResult(state, first, "run-a", DateTime.UtcNow),
                "first definitive 404 must preserve the episode");
            Assert(!EpisodePlaybackValidator.ApplyResult(state, first, "run-a", DateTime.UtcNow),
                "duplicate check in one run must not increment the count");

            var second = await validator.ValidateAsync("https://provider.invalid/series/u/p/7.mkv", CancellationToken.None);
            Assert(EpisodePlaybackValidator.ApplyResult(state, second, "run-b", DateTime.UtcNow.AddMinutes(1)),
                "matching 404 on a separate run should qualify only this episode");
            Assert(state.ConsecutiveDefinitiveFailures == 2, "two separate matching failures must be persisted");
        }

        private static async Task DifferentDefinitiveResultsDoNotAccumulateAsync()
        {
            var validator = new EpisodePlaybackValidator(new HttpClient(new QueueHandler(
                new HttpResponseMessage(HttpStatusCode.NotFound),
                new HttpResponseMessage(HttpStatusCode.Gone))));
            var state = new EpisodePlaybackValidationState { EpisodeId = 8 };
            var first = await validator.ValidateAsync("https://provider.invalid/series/u/p/8.mkv", CancellationToken.None);
            EpisodePlaybackValidator.ApplyResult(state, first, "run-a", DateTime.UtcNow);
            var second = await validator.ValidateAsync("https://provider.invalid/series/u/p/8.mkv", CancellationToken.None);
            Assert(!EpisodePlaybackValidator.ApplyResult(state, second, "run-b", DateTime.UtcNow.AddMinutes(1)),
                "404 followed by 410 is not the same definitive result");
            Assert(state.ConsecutiveDefinitiveFailures == 1, "changed status must restart the sequence");
        }

        private static async Task FailureStateSurvivesSerializationAsync()
        {
            var validator = new EpisodePlaybackValidator(new HttpClient(new QueueHandler(
                new HttpResponseMessage(HttpStatusCode.NotFound),
                new HttpResponseMessage(HttpStatusCode.NotFound))));
            var state = new EpisodePlaybackValidationState
            {
                EpisodeId = 10,
                RelativePath = "Show/Season 01/episode.strm",
            };
            var first = await validator.ValidateAsync("https://provider.invalid/series/u/p/10.mkv", CancellationToken.None);
            EpisodePlaybackValidator.ApplyResult(state, first, "before-restart", DateTime.UtcNow);

            var persistedJson = JsonSerializer.Serialize(state);
            state = JsonSerializer.Deserialize<EpisodePlaybackValidationState>(persistedJson);
            var second = await validator.ValidateAsync("https://provider.invalid/series/u/p/10.mkv", CancellationToken.None);
            Assert(EpisodePlaybackValidator.ApplyResult(state, second, "after-restart", DateTime.UtcNow.AddMinutes(1)),
                "the second matching result after restart must see the persisted first failure");
            Assert(state.FirstDefinitiveFailureUtc.HasValue && state.LastDefinitiveFailureUtc.HasValue,
                "definitive failure timestamps must be persisted");
        }

        private static async Task InconclusiveResponseBreaksSequenceAsync()
        {
            var validator = new EpisodePlaybackValidator(new HttpClient(new QueueHandler(
                new HttpResponseMessage(HttpStatusCode.NotFound),
                new HttpResponseMessage(HttpStatusCode.Forbidden),
                new HttpResponseMessage(HttpStatusCode.NotFound))));
            var state = new EpisodePlaybackValidationState { EpisodeId = 9 };
            var first = await validator.ValidateAsync("https://provider.invalid/series/u/p/9.mkv", CancellationToken.None);
            EpisodePlaybackValidator.ApplyResult(state, first, "run-a", DateTime.UtcNow);
            var forbidden = await validator.ValidateAsync("https://provider.invalid/series/u/p/9.mkv", CancellationToken.None);
            EpisodePlaybackValidator.ApplyResult(state, forbidden, "run-b", DateTime.UtcNow.AddMinutes(1));
            Assert(state.ConsecutiveDefinitiveFailures == 0, "401/403/429/5xx and transport errors must preserve/reset");
            var final = await validator.ValidateAsync("https://provider.invalid/series/u/p/9.mkv", CancellationToken.None);
            Assert(!EpisodePlaybackValidator.ApplyResult(state, final, "run-c", DateTime.UtcNow.AddMinutes(2)),
                "a later 404 starts over at one");
        }

        private static async Task SingleViewerBackpressurePreservesSubscriberAsync()
        {
            const int chunkBytes = 64 * 1024;
            var subscriber = new XtreamLiveStream.FanoutSubscriber(1, chunkBytes);
            var first = CreateLiveChunk(chunkBytes);
            Assert(subscriber.TryEnqueue(first), "first live chunk should fill the test queue");
            first.Release();

            var second = CreateLiveChunk(chunkBytes);
            var enqueue = subscriber.EnqueueWithBackpressureAsync(
                second,
                () => true,
                CancellationToken.None);
            await Task.Delay(50).ConfigureAwait(false);
            Assert(!enqueue.IsCompleted, "a full single-viewer queue should apply backpressure, not complete/drop it");

            var consumedFirst = await subscriber.DequeueAsync(CancellationToken.None).ConfigureAwait(false);
            consumedFirst.Release();
            var completed = await Task.WhenAny(enqueue, Task.Delay(1000)).ConfigureAwait(false);
            Assert(completed == enqueue && await enqueue.ConfigureAwait(false),
                "dequeueing space should resume the upstream producer");
            second.Release();

            var consumedSecond = await subscriber.DequeueAsync(CancellationToken.None).ConfigureAwait(false);
            consumedSecond.Release();
            subscriber.Complete(null, true);
        }

        private static Task SharedViewerBufferRemainsBoundedAsync()
        {
            const int chunkBytes = 64 * 1024;
            var subscriber = new XtreamLiveStream.FanoutSubscriber(2, chunkBytes);
            var first = CreateLiveChunk(chunkBytes);
            Assert(subscriber.TryEnqueue(first), "first shared-viewer chunk should fill the test queue");
            first.Release();

            var overflow = CreateLiveChunk(1);
            Assert(!subscriber.TryEnqueue(overflow),
                "a shared viewer must still be isolated when its bounded queue is exhausted");
            overflow.Release();
            subscriber.Complete(null, true);
            return Task.CompletedTask;
        }

        private static async Task SecondViewerEndsSingleViewerBackpressureAsync()
        {
            const int chunkBytes = 64 * 1024;
            var subscriber = new XtreamLiveStream.FanoutSubscriber(3, chunkBytes);
            var first = CreateLiveChunk(chunkBytes);
            Assert(subscriber.TryEnqueue(first), "first chunk should fill the topology-change queue");
            first.Release();

            var viewerCount = 1;
            var second = CreateLiveChunk(chunkBytes);
            var enqueue = subscriber.EnqueueWithBackpressureAsync(
                second,
                () => Volatile.Read(ref viewerCount) == 1,
                CancellationToken.None);
            await Task.Delay(50).ConfigureAwait(false);
            Volatile.Write(ref viewerCount, 2);

            var completed = await Task.WhenAny(enqueue, Task.Delay(1000)).ConfigureAwait(false);
            Assert(completed == enqueue && !await enqueue.ConfigureAwait(false),
                "a newly shared stream must leave single-viewer backpressure and re-evaluate viewers");
            second.Release();
            subscriber.Complete(null, true);
        }

        private static XtreamLiveStream.SharedChunk CreateLiveChunk(int count)
        {
            return new XtreamLiveStream.SharedChunk(ArrayPool<byte>.Shared.Rent(count))
            {
                Count = count,
            };
        }

        private static Task LegacyMixedLiveConsumersRemainCountedAsync()
        {
            using (var httpClient = new HttpClient())
            using (var stream = new XtreamLiveStream(
                new MediaBrowser.Model.Dto.MediaSourceInfo { Id = "xtream_live_test" },
                "test-tuner",
                httpClient))
            {
                Assert(stream.ConsumerCount == 1,
                    "a newly opened ILiveStream must count its original consumer");

                // Emby 4.8/4.9 shares a remux by updating the property directly.
                stream.ConsumerCount++;
                Assert(stream.ConsumerCount == 2,
                    "a direct client plus a remux client must count as two consumers");
                stream.ConsumerCount--;
                Assert(stream.ConsumerCount == 1,
                    "stopping one mixed client must leave the other consumer active");

            }

            return Task.CompletedTask;
        }

        private static Task ModernLiveConsumerClosesCleanlyAsync()
        {
            using (var httpClient = new HttpClient())
            using (var stream = new XtreamLiveStream(
                new MediaBrowser.Model.Dto.MediaSourceInfo { Id = "xtream_live_modern_test" },
                "test-tuner",
                httpClient,
                typeof(ModernLiveStreamContract)))
            {
                Assert(stream.ConsumerCount == 0,
                    "Emby 4.10 streams must wait for the initial AddConsumer call");

                stream.AddConsumer("first-client");
                Assert(stream.ConsumerCount == 1,
                    "the first Emby 4.10 consumer must be counted exactly once");
                stream.AddConsumer("second-client");
                Assert(stream.ConsumerCount == 2,
                    "a shared second viewer must keep both consumers active");
                stream.RemoveConsumer("first-client");
                Assert(stream.ConsumerCount == 1,
                    "removing one shared viewer must retain the other");
                stream.RemoveConsumer("second-client");
                Assert(stream.ConsumerCount == 0,
                    "the final Emby 4.10 removal must release the tuner slot");
            }

            return Task.CompletedTask;
        }

        private interface ModernLiveStreamContract
        {
            void AddConsumer(string id);
        }

        private static Task EpgTimeShiftIsAppliedAndClampedAsync()
        {
            var source = new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero);
            var shiftedLater = XtreamListingsProvider.ShiftEpgTimestamp(
                source.ToUnixTimeSeconds(),
                1.5);
            var shiftedEarlier = XtreamListingsProvider.ShiftEpgTimestamp(
                source.ToUnixTimeSeconds(),
                -1);

            Assert(shiftedLater == source.AddMinutes(90), "+1.5 must move guide data ninety minutes later");
            Assert(shiftedEarlier == source.AddHours(-1), "-1 must move guide data one hour earlier");
            Assert(XtreamListingsProvider.GetEpgSourceBoundary(source, 1) == source.AddHours(-1),
                "a +1 displayed shift must retain source programmes from one hour earlier");
            Assert(XtreamListingsProvider.GetEpgSourceBoundary(source, -1) == source.AddHours(1),
                "a -1 displayed shift must retain source programmes from one hour later");
            Assert(XtreamListingsProvider.ClampEpgTimeShiftHours(99) == 12,
                "positive EPG shift must clamp at +12 hours");
            Assert(XtreamListingsProvider.ClampEpgTimeShiftHours(-99) == -12,
                "negative EPG shift must clamp at -12 hours");
            Assert(XtreamListingsProvider.ClampEpgTimeShiftHours(double.NaN) == 0,
                "invalid EPG shift must fail safely to zero");
            return Task.CompletedTask;
        }

        private static Task LiveTvProbeSuppliesPlaybackMetadataAsync()
        {
            const string json = @"{
              ""streams"": [
                {""codec_type"":""video"",""codec_name"":""hevc"",""width"":3840,""height"":2160,
                 ""avg_frame_rate"":""60000/1001"",""r_frame_rate"":""60000/1001"",""bit_rate"":""48000000""},
                {""codec_type"":""audio"",""codec_name"":""ac3"",""channels"":6,""bit_rate"":""448000"",
                 ""tags"":{""language"":""eng""}}
              ],
              ""format"":{""bit_rate"":""48448000""}
            }";

            var info = StreamProbeService.ParseOutput(json);
            Assert(info != null, "probe JSON must produce cached metadata");
            Assert(info.VideoBitRate == 48_000_000, "declared video bitrate must be preserved");
            Assert(info.AudioBitRate == 448_000, "declared audio bitrate must be preserved");
            Assert(info.ContainerBitRate == 48_448_000, "container bitrate must be preserved");
            Assert(Math.Abs(info.AverageFrameRate - 59.94006f) < 0.001f,
                "60000/1001 must be parsed as 59.94 fps");

            var streams = XtreamTunerHost.BuildMediaStreamsFromCache(info);
            var video = streams.Single(stream => stream.Type == MediaBrowser.Model.Entities.MediaStreamType.Video);
            var audio = streams.Single(stream => stream.Type == MediaBrowser.Model.Entities.MediaStreamType.Audio);
            Assert(video.BitRate == 48_000_000, "Emby video stream must receive probe bitrate");
            Assert(video.AverageFrameRate.HasValue && Math.Abs(video.AverageFrameRate.Value - 59.94006f) < 0.001f,
                "Emby video stream must receive average frame rate");
            Assert(audio.BitRate == 448_000, "Emby audio stream must receive probe bitrate");
            return Task.CompletedTask;
        }

        private static Task LiveTvProbeEstimatesPacketBitRateAsync()
        {
            // 18.75 MB observed across the fixed three-second sample = 50 Mbps.
            const string json = @"{
              ""streams"": [
                {""codec_type"":""video"",""codec_name"":""hevc"",""width"":3840,""height"":2160,
                 ""avg_frame_rate"":""60/1""},
                {""codec_type"":""audio"",""codec_name"":""ac3"",""channels"":6}
              ],
              ""format"":{},
              ""packets"":[{""size"":""6000000""},{""size"":""6000000""},{""size"":""6750000""}]
            }";

            var info = StreamProbeService.ParseOutput(json);
            Assert(info.ContainerBitRate == 50_000_000,
                "packet sample must supply missing live MPEG-TS container bitrate");
            Assert(info.VideoBitRate == 50_000_000,
                "missing video bitrate must conservatively inherit observed source rate");
            return Task.CompletedTask;
        }

        private static Task LiveTvProbeExposesEmbeddedCaptionsAsync()
        {
            Assert(StreamProbeService.ProbeStreamEntries
                    .Split(',')
                    .Contains("closed_captions"),
                "the actual ffprobe field selection must request closed_captions");

            const string captionedJson = @"{
              ""streams"": [
                {""codec_type"":""video"",""codec_name"":""h264"",""closed_captions"":1},
                {""codec_type"":""audio"",""codec_name"":""aac"",""channels"":2}
              ]
            }";
            const string uncaptionedJson = @"{
              ""streams"": [
                {""codec_type"":""video"",""codec_name"":""h264"",""closed_captions"":0},
                {""codec_type"":""audio"",""codec_name"":""aac"",""channels"":2}
              ]
            }";

            var captioned = StreamProbeService.ParseOutput(captionedJson);
            Assert(captioned.HasClosedCaptions == true,
                "ffprobe closed_captions=1 must be retained in the codec cache");
            var streams = XtreamTunerHost.BuildMediaStreamsFromCache(captioned);
            var subtitle = streams.Single(stream =>
                stream.Type == MediaBrowser.Model.Entities.MediaStreamType.Subtitle);
            Assert(subtitle.Codec == "eia_608" && subtitle.Index == 100,
                "captions must use Emby's index-100 VideoSideData convention");
            Assert(subtitle.DeliveryMethod == MediaBrowser.Model.Dlna.SubtitleDeliveryMethod.VideoSideData,
                "caption delivery must be marked as VideoSideData");
            Assert(!subtitle.IsDefault && !subtitle.IsForced,
                "detected captions must remain user-selectable rather than forced");

            var uncaptioned = StreamProbeService.ParseOutput(uncaptionedJson);
            Assert(uncaptioned.HasClosedCaptions == false,
                "ffprobe closed_captions=0 must be cached as a completed negative probe");
            Assert(!XtreamTunerHost.BuildMediaStreamsFromCache(uncaptioned)
                    .Any(stream => stream.Type == MediaBrowser.Model.Entities.MediaStreamType.Subtitle),
                "caption-negative channels must not expose a phantom CC option");
            return Task.CompletedTask;
        }

        private static Task LiveTvProbeCacheRefreshIsThrottledAsync()
        {
            var now = new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero);
            var fresh = new StreamCodecInfo
            {
                ProbeVersion = StreamProbeService.CurrentProbeVersion,
                CachedAt = now.AddHours(-1).ToUnixTimeSeconds(),
                HasClosedCaptions = false,
            };
            var old = new StreamCodecInfo
            {
                ProbeVersion = StreamProbeService.CurrentProbeVersion,
                CachedAt = now.AddDays(-2).ToUnixTimeSeconds(),
                HasClosedCaptions = false,
            };
            var legacy = new StreamCodecInfo { CachedAt = now.AddMinutes(-1).ToUnixTimeSeconds() };
            var captionUnknown = new StreamCodecInfo
            {
                ProbeVersion = StreamProbeService.CurrentProbeVersion,
                CachedAt = now.AddMinutes(-1).ToUnixTimeSeconds(),
            };

            Assert(!StreamProbeService.NeedsBackgroundRefresh(fresh, now),
                "a fresh cache entry must not start another provider probe");
            Assert(StreamProbeService.NeedsBackgroundRefresh(old, now),
                "an actively used older entry should refresh asynchronously");
            Assert(StreamProbeService.NeedsBackgroundRefresh(legacy, now),
                "a fresh legacy codec-only entry must be enriched once in the background");
            Assert(StreamProbeService.NeedsBackgroundRefresh(captionUnknown, now),
                "a pre-caption cache entry must be enriched asynchronously");
            return Task.CompletedTask;
        }

        private static async Task ColdLiveTvTuneAwaitsProbeAsync()
        {
            var expected = new StreamCodecInfo
            {
                VideoCodec = "hevc",
                AudioCodec = "eac3",
                ContainerBitRate = 6_030_000,
            };
            var completion = new TaskCompletionSource<StreamCodecInfo>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            _ = Task.Run(async () =>
            {
                await Task.Delay(20).ConfigureAwait(false);
                completion.TrySetResult(expected);
            });

            var actual = await StreamProbeService.AwaitProbeAsync(
                completion.Task,
                TimeSpan.FromSeconds(1),
                CancellationToken.None).ConfigureAwait(false);

            Assert(ReferenceEquals(actual, expected),
                "the first media-source request must receive probe metadata completed within the wait");
            Assert(actual.VideoCodec == "hevc" && actual.AudioCodec == "eac3",
                "the first tune must see actual HEVC/EAC3 instead of fallback H.264/AC3");
        }

        private static async Task ColdLiveTvProbeWaitIsBoundedAsync()
        {
            var neverCompletes = new TaskCompletionSource<StreamCodecInfo>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var stopwatch = Stopwatch.StartNew();
            var actual = await StreamProbeService.AwaitProbeAsync(
                neverCompletes.Task,
                TimeSpan.FromMilliseconds(50),
                CancellationToken.None).ConfigureAwait(false);

            Assert(actual == null, "a probe that exceeds the first-tune wait must fall back safely");
            Assert(stopwatch.Elapsed < TimeSpan.FromSeconds(2),
                "the first-tune probe wait must never become an unbounded playback delay");
        }

        private static Task SanitizedLogsRedactIpv6Async()
        {
            const string ipv6 = "2001:db8:85a3::8a2e:370:7334";
            var line = "2026-09-02 20:38:10.790 Info XtreamTunerApi: http://[" + ipv6 +
                "]:8096/emby/XC2EMBY/ValidateStrmPath. Source Ip: " + ipv6 +
                ", Version=4.9.5.0";
            var sanitized = LogSanitizer.SanitizeLine(line, string.Empty, string.Empty);

            Assert(!sanitized.Contains(ipv6), "sanitized exports must not retain an IPv6 address");
            Assert(sanitized.Contains("http://[<ip-redacted>]:8096"),
                "bracketed IPv6 URL hosts must be redacted without damaging the port");
            Assert(sanitized.Contains("Source Ip: <ip-redacted>"),
                "unbracketed Emby Source Ip values must be redacted");
            Assert(sanitized.Contains("Version=4.9.5.0"),
                "IPv6 sanitization must not damage version or timestamp text");

            var scoped = LogSanitizer.SanitizeLine(
                "Source Ip: fe80::1234%eth0, request accepted",
                string.Empty,
                string.Empty);
            Assert(!scoped.Contains("fe80::1234"),
                "scoped link-local IPv6 addresses must also be redacted");

            var responseLine = "2026-09-08 07:15:30.125 Info XtreamTunerApi: http/1.1 Response 200 to " +
                ipv6 + ". Time: 1ms. POST http://[" + ipv6 + "]:8096/emby";
            var responseSanitized = LogSanitizer.SanitizeLine(
                responseLine,
                string.Empty,
                string.Empty);
            Assert(!responseSanitized.Contains(ipv6),
                "Emby response logs must not retain an unbracketed IPv6 client address");
            Assert(responseSanitized.Contains("Response 200 to <ip-redacted>. Time: 1ms"),
                "unbracketed Response status client addresses must be redacted in place");
            Assert(responseSanitized.Contains("2026-09-08 07:15:30.125"),
                "response IPv6 sanitization must preserve timestamps");
            return Task.CompletedTask;
        }

        private static HttpResponseMessage MediaResponse(HttpStatusCode statusCode)
        {
            var response = new HttpResponseMessage(statusCode)
            {
                Content = new ByteArrayContent(Enumerable.Repeat((byte)0x47, EpisodePlaybackValidator.RangeBytes).ToArray()),
            };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("video/x-matroska");
            return response;
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private sealed class QueueHandler : HttpMessageHandler
        {
            private readonly Queue<HttpResponseMessage> _responses;
            public List<HttpRequestMessage> Requests { get; } = new List<HttpRequestMessage>();

            public QueueHandler(params HttpResponseMessage[] responses)
            {
                _responses = new Queue<HttpResponseMessage>(responses);
            }

            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                var copy = new HttpRequestMessage(request.Method, request.RequestUri);
                if (request.Headers.Range != null)
                    copy.Headers.Range = new RangeHeaderValue(
                        request.Headers.Range.Ranges.Single().From,
                        request.Headers.Range.Ranges.Single().To);
                foreach (var userAgent in request.Headers.UserAgent)
                    copy.Headers.UserAgent.Add(userAgent);
                Requests.Add(copy);
                return Task.FromResult(_responses.Dequeue());
            }
        }
    }
}
