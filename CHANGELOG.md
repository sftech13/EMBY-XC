# Changelog

All notable changes to XC2EMBY are listed here, newest first.

---

## v1.1.157
- Fresh installs default the STRM root to `xc2emby-strm` under Emby's program data directory. Existing configured paths (including the old Docker-style default) are retained.
- Locate FFprobe from Emby's media encoder configuration and installation directories before using system locations or PATH. Supports Windows's `ffprobe.exe` and refreshes discovery when the codec cache is cleared.
- Resolve staged orphan paths against the configured library, including absolute destinations outside the main STRM root. Preserve overlapping/unmanaged paths, foreign files, and episodes without matching repeated playback failures or a surviving same-URL replacement.

## v1.1.156
- Fixed a test compilation error on newer C# compilers that blocked the v1.1.155 CI and release builds. The orphan review test now explicitly uses LINQ's non-mutating reverse operation. This release carries forward the v1.1.155 settings and sync improvements without changing plugin behavior.

## v1.1.155
- Standardized Movies, Documentaries, TV Shows and Docu Series tabs around source categories, output folders, sync and maintenance. Category refreshes use the saved provider settings and no longer save the form or rewrite scheduled-task triggers. Temporarily unavailable category IDs stay selected until explicitly removed, and inherited documentary sources and duplicate folder mappings are shown clearly.
- Added explicit All and Selected VOD category scopes without changing legacy behavior. An empty explicit Selected scope skips the sync without writing or deleting files. Stop This Sync cancels only that library's active sync.
- Moved history alongside Dashboard sync status. Grouped staged orphan paths by library and added confirmation of the exact reviewed batch and its count. Stale reviews are rejected; existing ownership, playback-validation and deletion safeguards remain in force.
- Reorganized the main Settings tab around library behavior, file cleanup and schedule, with advanced sync performance, metadata and connection troubleshooting grouped separately. The cleanup summary shows preview/automatic mode and the effective percentage cap. A saved zero threshold now displays and round-trips correctly, while invalid or blank input cannot disable the cap. Clarified the STRM root-only write check, local-copy replacement and folder-naming effects.
- Test Connection now uses the unsaved User-Agent value from the form (including an explicit blank). Added a daily schedule preview for enabled libraries based on the same staggered triggers sent to Emby, including midnight rollover. Existing scheduling, playback and cleanup defaults are unchanged.
- Reorganized the Live TV settings around playback, categories and guide data. Added an effective playback-mode summary, moved alternative playback options to Advanced Playback and maintenance actions to Troubleshooting, and clarified the cache age and M3U grouping labels without changing playback defaults.
- Added explicit All and Selected Live TV categories modes and a Show excluded only filter. Existing choices are preserved, including temporarily unavailable selected IDs. Empty or unmatched Selected filters no longer widen the lineup, including when the native tuner uses its fallback channel fetch.

## v1.1.154
- Stop starting episode playback-validation requests for the current sync after HTTP 429, allowing only requests already in flight to finish. Defer untouched candidates without changing their failure state, report the actual checked/deferred counts, and retry them through later normal syncs. Rate limiting remains inconclusive and never authorizes deletion; existing separate-run 404/410 confirmation, ownership checks and orphan safeguards remain unchanged.
- Added isolated regression tests for a 2,000-candidate rate-limit burst, bounded in-flight work, later-run recovery, cancellation and conservative deletion decisions.

## v1.1.153
- Added recommended Shared MPEG-TS Relay mode, enabled by default while retaining an explicit advanced opt-out. Disable provider-direct capability for shared TS media sources and give server-side FFmpeg Emby's existing local-only LiveStreamFiles endpoint after opening, using the configured loopback API port/base path and opaque stream instance ID. Retain the original provider URL privately for the same deferred, bounded upstream producer; no additional server, API key, disk buffer, forced video encoding or blocking probe is introduced. Configured provider User-Agent is retained for upstream reads. Explicit HLS, codec/caption caches and recording/consumer ownership remain intact.
- Removed playback-start/stop monitoring and its memory stores: ordinary stops can no longer force channel-wide HLS. Recommended shared mode takes precedence over adaptive overrides and remains MPEG-TS. Advanced provider-direct mode retains only confirmed upstream-stall fallback, default off; its channel-wide scope and HLS/403 visibility limitations are documented. Added settings precedence/persistence, loopback URL safety, deferred opening, mixed-consumer one-upstream and UI regression coverage.
- Added a bounded two-second handoff for a full sole-viewer MPEG-TS queue when another response consumer joins. Feed healthy consumers first, retain byte order without replay/skipping, and give the existing queue a fixed drain budget before applying shared-viewer isolation. Joins/leaves do not renew this budget; drainage to half capacity or less permits a future independent handoff. A departing peer restores sole-viewer backpressure rather than evicting the final writer. The 64 MiB per-response cap, single upstream connection, read watchdog and HLS behavior are unchanged.
- Added response-consumer IDs, stream-instance/sink correlation, queued/capacity/peak bytes, oldest queue age, dequeue/write idle time and separate enqueued/dequeued/completed-write counters to handoff/drop/leave diagnostics. Suspect queues get at most one health log per 30 seconds. These identify response writers, not authenticated users/devices; an earlier downstream reader stall is still a separate diagnostic question. Added recovery, bounded expiry, peer departure, rapid topology change, cancellation/disposal, ownership and diagnostic regression tests.
- Shortened atomic NFO temporary filenames to a fixed GUID-based component in the same directory, avoiding NAME_MAX failures when the final filename itself is valid. Destination names, permissions, atomic replacement, concurrency checks and change-only metadata behavior are unchanged. Added near-limit ASCII/UTF-8 write and replacement coverage.
- Recognize Emby's multi-episode NFO format (sibling `episodedetails` blocks) instead of falsely reporting it as malformed. Adopt without rewriting existing files; track provider baselines and fingerprints per episode, merge only a uniquely matching season/episode, and retain other blocks, comments and whitespace verbatim. Legacy ownership journals remain usable; ambiguous identities, malformed XML, DTDs, locks and concurrent saves stay protected. Added regression coverage for multi-block adoption/restarts, isolated updates, legacy state and unsafe inputs.
- Corrected season-map fallback and explicit Season 00/Episode 00 handling across series filenames, metadata, duplicate-path preflight and fingerprints. Existing series receive a selective layout check using their detail caches; unchanged STRMs/NFOs, provider-cache timestamps, movie checkpoints and metadata ownership journals are retained. Only legacy cache entries with ambiguous omitted episode numbers need a fresh detail request. New cache entries explicitly preserve zero.
- Preserve enriched episode NFOs when copying an episode to its corrected path, changing only season/episode identity in the new copy. Superseded same-episode paths remain subject to Cleanup Orphans, deletion thresholds and preview. Deferred corrections are tracked per series so a later fast skip cannot permanently hide old duplicate paths. Preview commits require a surviving, non-staged same-provider replacement or the existing repeated definitive playback-failure safeguard.
- Removed separate failed-item file writers. Retries use the normal Movies/Series pipelines and documentary configuration builders under their existing per-library queues, preserving naming, mappings, genre routing, local filtering, NFO ownership and duplicate-path rules. Failed series bypass warm detail/filename skips individually; retries do not run automatic orphan deletion. Failures are scoped to their library and unavailable, disabled or canceled retry items remain pending.
- Tolerate inconsistent optional provider metadata types and consume malformed structured scalar values safely. Primary media IDs remain strict positive 64-bit values, malformed identity names still fail safely, and incomplete catalogs retain their file/checkpoint protections.
- Added provider/account/path ownership checks for manual, automatic and preview STRM deletion. Mixed-library local files, foreign STRMs, unrelated sidecars, paths outside the root and symbolic links are preserved; broad recursive library deletes are removed. Standalone NFO-only directories without ownership evidence are retained rather than assumed disposable.
- Added release-gating safety tests, seven isolated deletion-protection mutations, and a self-testing delete-call-site guard. CI/releases now compile against official Emby 4.9 and 4.10 SDK packages and load the same shipping DLL against both SDK dependency sets to catch missing interface implementations. No Dispatcharr integration was added.

## v1.1.152
- Replaced whole-file NFO replacement with per-episode provider fingerprints and persistent metadata-ownership journals outside watched libraries. An unchanged episode skips NFO parsing/writing even when another episode changes; all emitted provider metadata participates in series change detection.
- Adopt existing NFOs without rewriting them on upgrade. Genuine changes use a semantic three-way XML merge: update only still-owned values, preserve Emby/manual edits, IDs, artwork, unknown XML, measured stream details, metadata locks and intentional field removals. Collections are additive; missing provider values do not erase known metadata. Formatting and XML ordering alone never trigger a write.
- Keep ownership state separate from expiring provider caches, scoped by provider/account, destination and series, saved atomically once per active movie/series with a 32 MiB journal limit. Missing/corrupt/unavailable state adopts conservatively; malformed/oversized/wrong-root NFOs are preserved, missing NFOs are still restored, and detected concurrent saves defer the update. State-only changes do not count as library changes or schedule an Emby refresh.
- Added regression coverage for enriched-file adoption, restart reuse, metadata conflicts and locks, unchanged file/journal timestamps, missing-file restoration, journal failure, provider isolation, complete episode fingerprints and changed/new episodes leaving siblings and STRMs untouched in TV/Docu-Series syncs.

## v1.1.151
- Added a shared, on-demand VOD detail cache for Movies and Documentaries. Provider descriptions, IDs, genres and optional codecs persist across restarts, avoiding repeated metadata requests during genre routing and duplicate-path/NFO preparation. Existing ID/genre caches can still satisfy records that do not need a full lookup; this does not launch a full-catalog metadata crawl just to fill the new cache.
- Scoped VOD entries by hashed provider/account and stream ID, with catalog-identity validation and a fixed 24-hour lifetime because VOD `added` is not a dependable metadata-modification timestamp. Reads do not extend freshness. Atomic writes, a 2 MiB entry limit and independent 1 GiB age/size-pruned disk budget keep this separate from the existing series cache and plugin configuration JSON; no media files are cached.
- Reapplied current local-media filtering, deterministic duplicate-path ownership, change-only STRM/NFO writing and orphan thresholds when using cached VOD details. Failed or empty fresh lookups invalidate old full detail instead of renewing it, while known same-title genre routing survives inconclusive refreshes so existing documentaries are not reclassified solely because metadata is unavailable. Cache I/O failures fall back to normal requests; existing connection parallelism and request pacing are retained.
- Added VOD cache hit/fetch/store diagnostics and regression coverage for restart reuse, cross-library sharing, useful missing-genre responses, catalog/account changes, expiry/corruption, codec/NFO restoration, local-media changes, unchanged-file timestamps, failed refreshes, disk bounds, cancellation and orphan-deletion safeguards.
- Fixed a due library-wide verification marker bypassing series-detail entries that had only just been populated. Weekly file/catalog checks now reuse matching, valid per-series entries within their original seven-day lifetime; only expired, changed, missing or invalid entries require fresh detail requests. Existing `series-details-v1` cache files remain compatible and are not migrated, cleared or renewed on a cache hit.
- Count complete successful cold-cache populations toward verification even when the previous weekly marker was not due at run start. Verification checkpoints use the oldest actual detail-fetch time across all catalog records, not the current run's completion time, so repeated reuse and filename-only skips cannot indefinitely extend freshness. Partial detail coverage leaves the checkpoint unchanged.
- Added regression tests for preserving existing TV/Docu-Series cache bytes and timestamps, due weekly checks using recent entries, fixed seven-day expiry, successful cold-run coverage, filename-only skips, incomplete coverage and selective refresh of expired entries.

## v1.1.150
- Fixed the stale **Scanning Emby library** label after local-media lookup. Movies and Documentaries now display **Preparing movie/documentary metadata** with separate per-record preparation counters, followed by **Writing STRM files**. Both dashboard and per-library progress panels use the new counters without inflating completed-file statistics; Emby's scheduled-task percentage reserves progress for classification, preparation and writing. Series processing also leaves the scan label when lookup finishes.
- Persisted actionable, privacy-redacted failure reasons in Sync History, including catalog category IDs, inner timeout/HTTP errors, configuration aborts, cancellation and incomplete-item failures. Failed history rows show expandable details and explain sync-level failures when no individual item failures were recorded. Older history remains readable and explicitly identifies causes that were never recorded. Provider error text is HTML-escaped in the settings UI.
- Added a persistent, disk-backed series-detail cache for Smart Skip. Unchanged catalog records with reliable timestamps can reuse validated episode metadata while the current local-media filter, STRM/NFO checks, and duplicate-folder ownership rules still run. The first sync populates the cache; changed records, missing/unreliable timestamps, corrupt cache data, and periodic full verification fetch fresh details.
- Kept cache entries scoped to the provider/account using hashed keys, with seven-day freshness, atomic writes, a 16 MiB entry limit, and a 2 GiB disk budget enforced by age/size pruning after series runs. Cache I/O failures fall back to normal requests; fresh endpoint errors or empty details invalidate old entries rather than silently using stale metadata. No full episode catalog is retained as another large in-memory cache or added to plugin configuration JSON.
- Improved complete-VOD catalog handling: when category membership is valid but selected categories are absent, retain the represented catalog and fetch only the missing categories. Explicit empty arrays confirm empty categories; malformed/failed verification aborts before file writes, cleanup or checkpoint updates. Ambiguous membership still uses the legacy category-fetch path, and cross-listing/folder priority, genre routing, request parallelism and deletion safeguards are preserved.
- Added cache hit/fetch/store and missing-category diagnostics, plus regression coverage for restart persistence, changing local media, NFO stability, duplicate ownership, orphan thresholds, cache expiry/corruption/account isolation, failed fresh validation, selective VOD supplementation, verification failure, cancellation and bounded concurrency.
- Added backend and dashboard regression tests for preparation counters, phase transitions, weighted task progress, failure persistence/redaction, legacy payloads and safe history rendering. CI and release workflows now test dashboard rendering before publication.

## v1.1.149
- Fixed scheduled Documentaries and Docu-Series syncs being silently skipped when Movies or TV Shows runs past its scheduled offset. Each related library pair now shares a cancellation-aware execution slot; a waiting scheduled task remains active and runs after the paired sync releases it instead of being reported complete without syncing.
- Read queued jobs' settings and documentary metadata/checkpoint copies after the wait, and recheck auto-sync, library enable flags, and provider health before starting. Public/manual syncs use the same per-pair protection, and failed-item retries retain their series-sync exclusion. Movie and series pairs remain independent; configured parallelism, Live TV, genre routing, schedules, and deletion safeguards are unchanged.
- Added regression coverage for waiting instead of skipping, fresh checkpoint reads, queued cancellation, failed/canceled predecessor recovery, independent pairs, real documentary/Docu-Series file generation after a manual paired sync, and disabled queued work avoiding provider requests and false history entries.

## v1.1.148
- Added optional **Prefer Complete VOD Catalog** under **Settings → Sync Behavior**. Movies and Documentaries can fetch one fresh `get_vod_streams` response without `category_id`, avoiding slow category-specific catalog generation on servers such as IPTVBoss. The option defaults off and is preserved by manual/scheduled documentary configuration and settings migration.
- Added conservative local category filtering using numeric/string `category_ids` membership arrays. Unchecked categories remain excluded, cross-listed records retain the first selected category's folder ownership, and duplicate stream IDs are resolved using that same priority before existing genre routing runs.
- Providers with unavailable complete-catalog endpoints, ambiguous membership, contradictory primary categories, or selected categories absent from the full response fall back to the existing per-category fetch path. Empty, malformed, and invalid-ID complete responses abort before file changes or cleanup; failed fallback requests also preserve the library.
- Kept each complete catalog scoped to its current sync instead of retaining another large cache. Added count/timing diagnostics without provider URLs or credentials, plus regression coverage for fresh requests, genre separation, custom folder mapping, fallback behavior, invalid-response protection, cancellation, and configuration propagation. Existing orphan thresholds, TLS validation, playback behavior, and series synchronization are unchanged.

## v1.1.147
- Fixed TV Shows and DocuSeries catalogs collapsing when provider series IDs exceed 2,147,483,647. Series, episode, and VOD movie IDs now retain their full positive 64-bit values through catalog parsing, detail requests, generated STRM URLs, duplicate-path ownership, failed-item retries, metadata population, and persistent orphan-validation/checkpoint state.
- Replaced silent media-ID conversion to zero with protective validation. Missing, zero, negative, malformed, or out-of-range IDs and malformed catalog responses now fail before deduplication, catalog snapshot updates, file generation, or orphan cleanup. Invalid episode identifiers protect the affected series through the existing detail-failure handling.
- Preserved compatibility with existing numeric checkpoint records and refreshed the series fast-path settings fingerprint so the first upgraded TV/DocuSeries run verifies detail metadata before establishing its new checkpoint. Existing deletion thresholds and repeated playback-404/410 safeguards remain in force.
- Added regression coverage for the observed 26,899-record catalog collapse, numeric/string IDs through the signed 64-bit limit, end-to-end series/episode/movie STRM generation, large-ID superseded-path matching, restart persistence, and invalid catalogs preserving files and timestamps even with cleanup enabled.

## v1.1.146
- Classified the Live TV fan-out reader's 15-second watchdog separately from shutdown, client disconnects, and unrelated cancellations. Confirmed stalls now include `reason=read-stall`, elapsed read time, timeout, and active-viewer count without adding requests or tune-time delays.
- Extended optional Adaptive HLS Fallback to activate after three confirmed upstream read stalls on one channel within five minutes, even when the client never ends its playback session. The affected channel uses HLS on its next tune for the configured override duration; current viewers are not forcibly restarted and other channels keep their configured format.
- Added optional Linux monitoring companions that forward only confirmed, actively watched read stalls to the existing transport-health signal. Generic cancellations and no-viewer stalls remain ignored; HTTP 404s remain a separate lineup-recovery signal. Existing multi-channel VPN-rotation thresholds are unchanged.
- Added a lock-aware BOSS recovery queue: it waits behind the normal refresh, rechecks fresh 404s after acquiring the same lock, and skips redundant work already covered by a successful cache refresh. The queue never removes or bypasses a running refresh's lock. Site integration is documented under `contrib/monitoring`; no provider credentials or site-specific refresh script are distributed.
- Added regression coverage for watchdog cancellation classification, disarming during backpressure, per-channel stall evidence and expiry, monitoring classification, held-lock deferral, post-refresh rechecks, and continuous lock ownership. Release builds now run the plugin and optional monitoring regression suites before publishing.

## v1.1.145
- Added non-blocking embedded-caption discovery for Live TV. XC2EMBY's existing codec probe now requests FFprobe's `closed_captions` field and exposes detected EIA-608/CEA-708 data to Emby as a selectable `VideoSideData` caption stream without forcing transcoding or adding another tune-time probe.
- Existing codec-probe cache entries are enriched once in the background, while caption-negative results are cached normally so subsequent tunes retain the current fast-start behavior.
- Added regression coverage for caption-positive and caption-negative channels, FFprobe field selection, Emby's index-100 side-data convention, and legacy probe-cache refresh behavior.
- Cleaned the source layout by removing unused direct Emby 4.10 assembly copies and an IDE-generated project cache. The regression-test project remains source-only, and release packaging remains limited to `XC2EMBY.Plugin.dll`.

## v1.1.144
- Added an optional **Adaptive HLS Fallback** for Live TV. When the same device ends the same channel twice after 45 seconds but before 30 minutes, XC2EMBY temporarily changes only that provider stream from MPEG-TS to HLS; every other channel keeps the configured global format.
- Adaptive overrides default to 60 minutes, are configurable from 5 minutes to 24 hours, expire back to MPEG-TS automatically, and remain in memory only so an Emby restart clears them.
- Adaptive HLS uses a distinct media-source ID so Emby cannot silently reuse an older MPEG-TS live stream. Provider HLS manifests bypass the continuous MPEG-TS fan-out copier and are consumed directly by Emby or the client.
- Added device/channel isolation, minimum session-length filtering, automatic-expiry logging, and regression coverage for activation, isolation, suffix parsing, and expiry.

## v1.1.143
- Fixed daily TV Shows and DocuSeries filename churn when a provider adds or changes an episode title. After writing the one current path, XC2EMBY now removes an older alternate path only when both files contain the same provider episode stream ID; matching NFO sidecars and newly empty folders are cleaned through the existing safe path.
- Replaced the ineffective whole-catalog identity gate for ordinary episode orphans with persistent per-path absence tracking. A path must be absent from two separate successful sync runs before playback validation begins, even when unrelated provider catalog records change between runs.
- Retained the conservative playback safeguard: a genuine provider removal is deleted only after the same definitive HTTP 404 or 410 is returned on two separate sync runs. Alive, unauthorized, rate-limited, server-error, timeout, TLS, and other inconclusive responses continue to preserve the file.
- Increased the bounded playback-validation batch to 2,000 paths while retaining connection-aware parallelism of at most two requests, allowing large provider catalogs to retire stale records without exceeding a five-connection account limit.
- Added sync-history reporting for superseded paths and regression coverage for canonical path cleanup, ambiguous current paths, and per-path absence tracking across changing catalogs.

## v1.1.142
- Fixed TV Shows and DocuSeries STRMs remaining on disk after their category was deliberately unchecked. The plugin now persists independent category-ownership snapshots and treats an explicit user deselection separately from a provider catalog or metadata failure.
- Explicit category cleanup deletes only directories uniquely owned by the removed category. Series still present in a selected category, cross-listed/shared directories, locally filtered files, and unresolved ownership remain protected.
- Category-driven removal continues to honor **Clean Orphans**, orphan preview, and the configured deletion safety threshold. Approved preview items from an explicitly removed category no longer require two playback 404/410 results, while ordinary provider orphans retain that safeguard.
- Matching generated NFO files and newly empty directories are pruned through the existing safe cleanup path. The first upgraded sync establishes ownership; categories removed before upgrading can be reselected for one baseline sync and then unchecked.
- Added regression coverage for ownership persistence, cross-listed and temporarily missing series, path-containment safety, deletion thresholds, and explicit-category orphan preview.

## v1.1.141
- Fixed the TV Shows and DocuSeries sync performance regression reported in issue #6. Safely unchanged series now bypass the paced `get_series_info` request instead of waiting 250 ms for every provider record before Smart Skip can apply.
- The delta fast path requires an existing successful episode fingerprint, an unchanged provider timestamp, matching generation settings, one unambiguous existing series folder, and every required NFO sidecar. New, changed, missing, ambiguous, or incomplete series continue through the normal detail and repair path.
- Existing v1.1.139/v1.1.140 checkpoints are adopted on the first upgraded run only after a representative STRM confirms the current endpoint and credentials. TV Shows and DocuSeries keep independent persistent checkpoints.
- Fast-skipped episode paths remain protected from orphan cleanup. A full series-detail verification is forced every seven days so inaccurate provider timestamps cannot hide upstream episode changes indefinitely.
- Added regression coverage for every delta safety guard, connection-setting changes, missing STRMs/NFOs, ambiguous folders, and the weekly verification boundary.

## v1.1.140
- Unified **Refresh Channel & EPG Cache**, dashboard/configuration refreshes, logo refreshes, and the scheduled Live TV refresh around Emby's built-in `RefreshGuide` task—the same operation Emby's manual **Refresh Guide** button runs.
- A plugin refresh now invalidates XC2EMBY's channel/EPG caches, makes its in-memory channel lineup cold, optionally clears configured channel logos, and lets one Emby task synchronously fetch the fresh XC channel list and XMLTV guide before reconciling the database.
- Removed the previous tuner-save/background-follow-up sequence that could cancel the first guide job and start a second overlapping refresh. Active stream objects remain independent, and Emby's persistent channel data stays available until the fresh task replaces it.

## v1.1.139
- Fixed unchanged TV Shows and DocuSeries syncs creating `tvshow.nfo` files for provider series with no materialized STRM episodes, then deleting those metadata-only folders during cleanup and incorrectly scheduling another targeted Emby refresh.
- Existing show NFOs are now preserved when Smart Skip confirms both the provider series and its episodes are unchanged. Missing NFOs and genuine provider metadata changes are still written, preventing XC2EMBY and Emby from repeatedly overwriting the same files.
- A series is now counted as added only after an episode STRM is materialized, and sync logs separately report NFO additions, updates, deletions, and metadata-only directory cleanup for clearer refresh diagnostics.
- Added regression coverage for metadata-only series, duplicate folder ownership, unchanged existing NFO preservation, genuine metadata updates, and missing-NFO backfill behavior.

## v1.1.138
- NFO sidecars are now written to a same-directory temporary file and atomically replaced, so Emby cannot observe a partially written XC2EMBY XML document during concurrent metadata activity.
- Delayed targeted library refreshes now inspect Emby's active per-library refresh state and queued metadata work before starting. Matching work is postponed and retried instead of overlapping a manual refresh of the same library.
- Added a recent-NFO-activity fallback for Emby versions that do not fully expose per-library refresh state, plus regression coverage for complete NFO replacement and matching-refresh deferral.

## v1.1.137
- Reworked **Write NFO Metadata Files** into a provider-backed movie, show, and episode metadata writer. Movie TMDB IDs and descriptive metadata are now retained independently of metadata-ID folder naming, while series and episode NFOs include the provider's title, plot, dates, runtime, rating, genres, cast, artwork, trailer, and available external IDs.
- Missing NFO sidecars are backfilled even when the matching STRM URL is unchanged. Existing NFOs are compared before writing, preserving modification times when their generated content is identical and preventing unnecessary Emby refresh churn.
- Added generic optional codec handling for both nested and flattened Xtream response shapes. Video/audio codec, resolution, frame rate, bitrate, channel, sample-rate, language, and duration fields are included as Kodi `streamdetails` when supplied, but missing codec data no longer prevents the descriptive NFO from being created.
- Series Smart Skip fingerprints now include NFO-relevant provider metadata when NFO writing is enabled, so real metadata changes update sidecars while unchanged series remain fast.
- Applied the shared request-start pacer to VOD and series detail calls, including NFO backfills and media-stream population, preventing high parallelism from producing provider HTTP 429 bursts.

## v1.1.136
- VOD genre discovery once again honors **Sync Parallelism** as its maximum concurrent-operation count. A separate shared start-rate pacer spaces `get_vod_info` requests across those workers, preserving useful concurrency for slow responses without turning it into a provider rate-limit burst.
- Clarified the Sync Parallelism setting to distinguish concurrent operations from automatic pacing applied to rate-limited VOD genre requests.

## v1.1.135
- The first VOD classification pass now reports real item progress instead of `0 / 0`.
- VOD detail discovery now uses one queue paced below ten initial requests per second, preventing local XC servers from returning bursts of HTTP 429 responses while retaining every 500-item persistent cache checkpoint.

## v1.1.134
- Added opt-in genre-based library routing for providers that expose service/source categories instead of dedicated documentary categories. Movies and Documentaries can now share the Movies category selection, while TV Shows and DocuSeries share the TV selection without duplicating titles.
- VOD titles whose `get_vod_info` genre contains `Documentary` are routed to Documentaries. The persistent, title-validated genre cache is checkpointed during large first runs. Failed or missing genre metadata safely falls back to Movies instead of dropping content.
- Series whose catalog genre contains `Documentary` or `Reality` are routed to DocuSeries; all other or missing genres remain in TV Shows. Existing category-based behavior remains unchanged until **Split Documentary Libraries by Genre** is enabled.

## v1.1.133
- Fixed Live TV tuner slots leaking after upgrading to Emby 4.10. Emby's new consumer API registers the initial viewer explicitly, so XC2EMBY now starts 4.10 streams at zero consumers while retaining the legacy initial count required by Emby 4.8/4.9. Stopping the final viewer once again closes the stream instead of eventually reaching a false simultaneous-stream limit.

## v1.1.132
- Extended diagnostic-log IPv6 sanitization to Emby's unbracketed `Response <status> to <address>` entries while preserving the response status, timing, and log timestamp.

## v1.1.131
- Fixed first-tune failures for uncached HEVC/EAC3 Live TV channels and oversized first-tune H.264 remux targets. The initial media-source request now waits up to five seconds for the single shared codec/bitrate probe, while cached tunes remain immediate and a slow probe continues safely in the background after the bounded wait.
- Sanitized diagnostic exports now redact bracketed IPv6 URL hosts, unbracketed Emby source/client/remote IPv6 fields, and scoped link-local addresses while preserving timestamps and version numbers.

## v1.1.130
- Playback validation now identifies its 1 KB Range GET as a media request, using the configured HTTP user-agent or a VLC-compatible fallback when unset. This prevents providers that reject anonymous .NET requests with HTTP 405 from obscuring working episode streams; HTTP 200/206 media remains alive, while HTTP 405 remains safely inconclusive.
- Fixed shared Live TV ending for a Windows/web remux shortly after an Android direct-play client stopped. New streams now count their original Emby consumer, so mixed direct/remux playback reaches two consumers and stopping either client leaves the shared upstream active for the other.

## v1.1.129
- Expanded the non-blocking Live TV codec probe cache to persist observed source bitrate and frame rate. Cached metadata is still returned immediately for fast tuning, active channels refresh at most once per day in the background, and Emby now receives the video/audio bitrate and frame-rate fields needed to avoid oversized 200 Mbps 4K transcodes when the source rate is lower.

## v1.1.128
- Added an **EPG Time Shift** control under Live TV → EPG / Guide Data. Programme start/end times can be moved from −12 to +12 hours in 30-minute steps; guide source windows are adjusted inversely so boundary programmes are retained, and saving automatically refreshes guide data.
- Fixed high-bitrate 4K Live TV viewers being disconnected when Android temporarily paused its response writer during startup. A sole viewer now applies natural TCP backpressure to the upstream stream instead of being dropped, while shared streams retain slow-viewer isolation with a larger bounded 64 MiB transient queue per viewer.
- Series-detail failures are now explicitly separated from episode playback health. A 404, empty response, authentication/rate-limit/server error, timeout, or TLS failure from `get_series_info` protects existing STRMs instead of treating their media URLs as dead.
- Stale series episodes and catalog orphans are validated individually with a 1 KB HTTP Range GET at low, connection-limit-aware parallelism. HTTP 200/206 media data preserves the episode; only the same definitive playback HTTP 404 or 410 on two separate sync runs can make that one STRM eligible for deletion.
- Playback validation follows up to five provider or proxy redirects and reapplies the Range header on every hop, so redirected HTTP 200/206 media responses are correctly recognized as alive.
- Added persistent per-episode validation and complete-catalog observation state, restart-safe pending-orphan handling, endpoint-specific diagnostics, preview-commit protection, and offline regression tests for empty series detail with working HTTP 206 episode streams.

## v1.1.127
- Reissued the completed v1.1.126 guide reliability, duplicate XMLTV mapping, and temporary-category selection fixes under a new version so servers running an earlier locally built `1.1.126` assembly can reliably detect and install the final public build.

## v1.1.126
- Fixed local and other duplicate Live TV channels losing guide data after the streaming XMLTV parser was introduced. The selected-channel filter now retains programmes for provider-generated numeric duplicate IDs such as `CBSKCBS.us2`, and duplicate mapping no longer prefers an empty suffixed listing over a populated base listing.
- Guide refreshes now retain and serve the last known-good XMLTV snapshot when the provider is temporarily unavailable, reject successful-but-empty feeds, retry failures after five minutes instead of the full cache TTL, and fail closed when no snapshot exists so Emby cannot erase valid guide rows after a transient 503.
- Live TV category selections are now retained when a provider temporarily removes a category from its list. Saving while it is absent no longer drops its selected ID, so it is automatically included when it returns; categories deliberately left unchecked remain excluded.

## v1.1.125
- Reworked proxied Live TV into one upstream connection with bounded per-viewer fan-out buffers, so viewers of the same channel share one provider slot without a slow or disconnected client blocking the others. Added upstream-stall reconnect handling and close/handoff race protection.
- Replaced the retained XMLTV `XDocument`, XML node index, and duplicate parsed cache with one forward-only streaming snapshot. Only selected channels and the configured guide window are kept; a real 116,974-program feed now parses with about 197 MB peak memory in an isolated test.
- Large generated `epg.xml` strings are no longer cached when they exceed 16 MB, preventing another full guide copy from remaining pinned for the cache TTL.
- Replaced XC2EMBY's delayed global Emby library scan with coalesced recursive refreshes limited to the Movies, Documentaries, TV Shows, and DocuSeries roots that actually changed. Unrelated local libraries are no longer scanned after a STRM sync.

## v1.1.124
- TV Shows and DocuSeries sync now fail closed when no categories are selected instead of treating an empty selection as an unfiltered full-catalog request.
- Hardened Xtream JSON parsing for providers that inconsistently encode series, episode, VOD, Live TV, and EPG numeric values as either strings or numbers.
- Added a continuous-integration workflow that compile-checks every push to `main` and every pull request.

## v1.1.123
- Added deterministic episode-path ownership for duplicate series records when metadata-ID folder naming is disabled. Mirrored provider entries can no longer race and alternate the stream ID stored in the same STRM file.
- Duplicate resolution prefers the record with the most complete episode-path set, then the newest provider timestamp, then the lowest series ID. Only competing episode paths are suppressed, so unique episodes from either record remain available.
- Duplicate-series detail responses fetched during ownership preflight are reused by the main sync, avoiding duplicate API requests.

## v1.1.122
- Series-detail SSL, timeout, and other provider failures now protect every existing STRM for only the affected series while allowing orphan cleanup to continue for the rest of a successfully fetched XC series catalog. Main catalog failures, filesystem/write failures, and invalid target paths still block all cleanup.
- Per-series Smart Skip fingerprints are now committed only after every episode in that series finishes processing successfully, ensuring a partial file-processing failure forces full verification on the next run.

## v1.1.121
- Added privacy-safe STRM URL change diagnostics that report aggregate endpoint, credential, stream-ID, extension, and other change counts without logging URLs or secrets.
- Restored **Smart Skip Existing** for series using per-series SHA-256 fingerprints covering episode IDs/extensions and the connection settings embedded in STRM URLs. Expected files are still checked for existence, local-media filtering still runs, and any provider or connection change falls back to a full content comparison.
- Successful per-series Smart Skip checkpoints are now retained when unrelated provider records fail, while orphan cleanup and the global catalog timestamp remain blocked for safety.

## v1.1.120
- Fixed **Refresh Channel & EPG Cache** starting redundant, overlapping Emby guide rebuilds. The tuner rescan now owns the refresh sequence instead of also launching two explicit guide refresh paths, reducing each cache invalidation from three guide jobs to the required two-stage stale/fresh channel rescan and avoiding unnecessary memory pressure on large guides.

## v1.1.119
- Fixed provider health checks disposing XC2EMBY's shared 10-second HTTP client after their first request. Repeated health checks, category requests, and scheduled-sync reachability gates now continue using the shared client instead of failing with `ObjectDisposedException`.

## v1.1.118
- Provider health checks now defer while any movie, documentary, TV-show, DocuSeries, or failed-item retry sync is active. Deferred checks preserve the last known status and failure count instead of reporting false outages when the local Xtream server is busy serving synchronization requests.
- Provider HTTP retry handling now retries only HTTP 408/429/5xx responses and genuine timeout/connection/SSL failures. Ordinary 4xx responses such as stale series-detail 404s return immediately instead of consuming the 2/5/10-second transient backoff.

## v1.1.117
- Successful movie, documentary, TV-show, and DocuSeries orphan cleanup now performs a safe bottom-up metadata sweep. Empty directories and directories containing only generated NFO files are removed, including historical leftovers whose STRM was deleted by an older plugin version.
- Metadata cleanup remains inside the configured content root, skips symbolic links/reparse points, and preserves any directory containing a STRM, artwork, media, or another live subdirectory.

## v1.1.116
- Movie sync now resolves and groups provider records by their final STRM path before writing. Local-media matches suppress the entire path, preventing another cross-listed/duplicate record from recreating a filtered STRM during the same run.
- Duplicate movie paths now have one stable owner. The existing stream URL is preserved when it still belongs to a current provider record; otherwise the lowest stream ID wins deterministically, eliminating repeated URL rewrites caused by parallel records racing for one file.
- Local-media movie removal now deletes the matching generated NFO and prunes metadata-only directories using the same safe content-root boundary as orphan cleanup.

## v1.1.115
- Treats series records that return a successful but empty/no-episode detail payload like stale 404 records: existing episode STRMs are protected and the record is reported as a protected skip instead of permanently failing every sync.

## v1.1.114
- Treats series-list entries whose detail endpoint consistently returns HTTP 404 as stale provider records: existing episode STRMs are explicitly protected from orphan cleanup and the record is reported as a protected skip. Transient SSL/connection/429/5xx failures still mark the run incomplete and block cleanup.
- Provider request errors no longer misleadingly say "after transient retries" for non-retryable HTTP responses such as 404.

## v1.1.113
- Orphan cleanup now removes the matching movie or episode NFO with each deleted STRM, removes generated `tvshow.nfo` metadata after the final episode is gone, and prunes empty season/title directories without crossing the configured content root. Staged-orphan commits use the same cleanup behavior.
- Added transient provider retries with 2/5/10-second backoff for HTTP 429/5xx, timeouts, connection failures, and temporary SSL failures.
- Category fetches now fail closed instead of turning a failed category into an empty catalog. Incomplete movie/series runs block orphan cleanup and do not advance sync timestamps or episode hashes.
- Any unresolved series-detail failure now preserves the existing library by blocking cleanup for the entire content run, marks Sync History as failed, and reports the actual failed-series count.
- Large orphan sets above 20% require two consecutive identical complete provider catalogs before deletion, in addition to the configured percentage threshold.
- Provider health checks now validate the enabled VOD and series category endpoints after authentication.
- Fixed VOD Sync History totals becoming negative after large orphan cleanups; orphan deletions are no longer subtracted from the provider catalog total.

## v1.1.112
- Coalesced STRM sync refreshes: Movies, Documentaries, TV Shows, DocuSeries, and retry operations no longer queue an immediate global Emby scan independently. File changes now set one pending scan, sync completions reset a 90-minute quiet window, and the scan waits until no XC2EMBY sync is running.

## v1.1.111
- Fixed Auto-Sync saves leaving XC2EMBY's Emby scheduled-task triggers empty: the settings page now handles both direct-array and wrapped Emby scheduled-task responses, waits for all four STRM-sync schedules to persist before completing or reloading, and reports malformed responses, missing tasks, or failed trigger updates.
- Limited Auto-Sync schedule updates to Movies, Documentaries, TV Shows, and DocuSeries so saving plugin settings cannot overwrite unrelated XC2EMBY health, guide-refresh, or manual-task triggers.

## v1.1.110
- Removed the experimental same-channel session isolation setting after Emby 4.9 testing showed that it either invalidated playback source negotiation or continued sharing the original stream. Shared-stream behavior is restored unchanged.
- Added HDR range detection to the live-stream codec probe: SMPTE ST 2084/PQ is reported as HDR and ARIB STD-B67 is reported as HLG. Clear the codec probe cache once to refresh existing channel metadata.

## v1.1.109
- Added an opt-in **Isolate Same-Channel Playback Sessions** setting. Shared mode remains the default to minimize provider connections; isolated mode gives each playback a unique Emby media-source identity so stopping one device cannot close another device watching the same channel.
- Preserved the playback-offer media-source ID through Emby's live-stream opening handoff while keeping provider URLs, channel lookup, codec probing, and codec caching keyed by the original numeric Xtream stream ID.
- Added playback-mode and media-source identity logging for diagnosing shared versus isolated session behavior without logging provider credentials.

## v1.1.108
- Centralized STRM writes across Movies, Documentaries, TV Shows, DocuSeries, and retry operations: existing URLs are normalized and compared before writing, so unchanged files retain their timestamps and do not trigger Emby filesystem activity.
- Removed timestamp/hash-only series fast paths that could leave stale URLs after a provider extension, base URL, or credential change; episode hashes remain persisted as catalog delta state.
- NFO generation and patching now runs only for newly added or changed STRM items and reports whether it actually changed a sidecar.
- Added separate changed-file tracking and queue exactly one Emby library scan after a successful content sync changes the filesystem; unchanged syncs do not request a scan.

## v1.1.107
- Double the provider-reported connection limit when deriving XC2EMBY tuner capacity, leaving room for brief channel-change overlap.
- Prevent live-stream consumer counts from becoming negative during duplicate removals, which could leave stale tuner registrations until restart.

## v1.1.106
- Fixed plugin failing to load on Emby 4.9.x after v1.1.104 switched to direct 4.10.0.17 DLL references: compiling against `MediaBrowser.Controller 4.10.0.17` with `Private=false` hard-bakes that exact version into the plugin manifest — Emby's binding redirects only satisfy old→new (4.8→4.9), not new→old (4.10→4.9), so the plugin failed at assembly load time on 4.9. Reverted csproj to the `mediabrowser.server.core 4.8.0.80` NuGet package so the compiled manifest references `4.8.x`, which is satisfied by both 4.9 and 4.10 via standard binding redirects. Changed `AddConsumer`/`RemoveConsumer` from explicit interface implementations (which required 4.10 DLLs to compile) to `public virtual` methods — virtual methods live in the vtable and the .NET 8 CLR finds them via name+signature fallback when resolving new interface slots on 4.10, while on 4.9 (where `ILiveStream` has no `AddConsumer` slot) they are harmless extra virtual methods

## v1.1.105
- Added provider health gate to all four scheduled sync tasks: if the health monitor marked the provider unreachable within the last 15 minutes, the sync is skipped with a warning instead of firing thousands of API requests against a down server
- Added orphan-cleanup guard in series sync: if more than 40% of series returned HTTP errors from the provider during a run (e.g. 429 rate-limit flood during an outage), orphan cleanup is skipped for that run — prevents the "empty writtenPaths during degraded sync → entire library flagged orphaned" scenario; cleanup resumes automatically on the next successful run

## v1.1.104
- Fixed `TypeLoadException` on Emby 4.10 (second attempt): v1.1.103 added `AddConsumer`/`RemoveConsumer` as plain public methods, but the C# compiler does not emit `.override` (MethodImpl) entries for plain public methods — it only does so for explicit or virtual interface implementations. Switched to explicit interface implementation (`void ILiveStream.AddConsumer(string id)`), which forces the required MethodImpl table entry. Also replaced the 4.8 NuGet SDK reference with direct references to the Emby 4.10.0.17 DLLs (`libs/emby410/`) so the compiler has the correct interface definition to generate against; bumped `System.Memory` to 4.6.3 to match the 4.10 DLL's dependency

## v1.1.103
- Fixed `TypeLoadException` on Emby 4.10: `ILiveStream` gained `AddConsumer(string id)` and `RemoveConsumer(string id)` in 4.10.0.x and changed `ConsumerCount` to read-only; `XtreamLiveStream` now implements both methods (backed by an interlocked counter) so the plugin loads on 4.10 while remaining compatible with 4.8/4.9

## v1.1.102
- Added orphaned-category detection for Live TV categories: when a provider renumbers a category's ID (e.g. Peacock 24 → 102), the old ID silently vanishes from future category lists while staying selected. "Refresh Categories" now diffs the previous and fresh category lists, flags any selected ID that disappeared, and — when a category with the same name reappears under a new ID — suggests it as the replacement with a one-click "Use ... instead" button on the config page
- Fixed deserializing `CachedLiveCategories` into the wrong DTO: `Category` carries Xtream-API snake_case `JsonPropertyName` attributes (`category_id`/`category_name`) that don't match the cache's plain `CategoryId`/`CategoryName` shape, silently zeroing every entry; added a dedicated `CachedCategoryEntry` DTO for the cache format

## v1.1.101
- Fixed `ProviderHealthMonitor` disposing the shared `HttpClient` — `using` wrapper removed; static shared instance must never be disposed
- Fixed `XtreamLiveStream.Dispose()` calling `_httpClient?.Dispose()` — every stream stop was destroying the shared client for all subsequent API calls
- Added `ReachabilityChanged` event to `ProviderHealthMonitor`; fires only on reachable ↔ unreachable state transitions, never on repeated same-state checks
- Added `BroadcastProviderStatusAsync` in `Plugin.cs`: sends a popup to all active Emby sessions when the provider goes down or recovers
- Added `GET /XC2EMBY/TestNotification` admin endpoint for manually triggering a test notification
- Added `TriggerEmbyGuideRefresh()`: after a cache refresh, runs Emby's native `RefreshGuide` scheduled task to fully reconcile channel additions and removals in Emby's database

## v1.1.98
- Added live provider health monitoring: `ProviderHealthMonitor` + `ProviderHealthTask` (5-minute scheduled check), startup check 15 seconds after Emby starts, live status dot in the plugin header polled every 2 minutes
- Session broadcast notifications on provider state transitions: "Service Disruption" / "Service Restored" popups sent to all active Emby sessions; fires only on reachable→unreachable and unreachable→reachable transitions
- Admin test endpoint: `GET /XC2EMBY/TestNotification?api_key=<key>` to verify notifications work
- Health status dot uses fixed semantic colors (green/red) instead of inheriting the Emby theme accent color
- Test Connection enriched with provider account status, expiry date, and max connections; Max Streams field removed from UI and auto-populated from provider on test
- Dashboard: all enabled content types always shown regardless of sync history; Last Sync block shows only change stats (Added/Skipped/Deleted/Failed); fixed series title list showing incorrect "…and N more" count
- Fixed guide refresh triggering on every settings save due to `EpgSourceMode` enum string/int mismatch
- UI: "Xtream Connection" section renamed to "Provider"; tab bar padding reduced to prevent cutoff on 7-tab layout; EPG source option renamed to "Provider (built-in)"

## v1.1.81
- Settings UI: Library Paths fields now show relative folder names when the path is under `StrmLibraryPath`, making config display cleaner

## v1.1.80
- Fixed token redaction ordering so longer tokens are matched before shorter prefixes
- Demoted migration warning log to Info level

## v1.1.79
- Sanitized log download now redacts Emby auth tokens (API keys, access tokens) from exported logs

## v1.1.78
- Fixed sanitized log export encoding: output is ASCII-only with non-ASCII characters stripped to prevent encoding errors in log viewers

## v1.1.77
- Fixed sanitized log UTF-8 encoding issue
- Fixed version number strings being false-positively redacted as credentials

## v1.1.76
- Sanitized log export now produces a human-readable format with clear section headers and line wrapping

## v1.1.75
- Removed Delete All buttons from the Danger Zone UI section to prevent accidental mass deletion

## v1.1.74
- When local media filter matches a STRM file, the duplicate STRM is now deleted from disk rather than left as an orphan

## v1.1.73
- Merged channel and EPG caches for more consistent refresh behavior
- Fixed button centering in Quick Actions
- Fixed orphan count not being recorded in commit history correctly

## v1.1.70
- Fixed skip condition that missed episodes with missing `RunTimeTicks` — those episodes were incorrectly treated as complete

## v1.1.69
- Populated `RunTimeTicks` on episode `MediaSourceInfo` to prevent Emby from marking episodes as played prematurely

## v1.1.68
- Fixed `MissingMethodException` in `PopulateMediaStreams` on Emby 4.9

## v1.1.67
- Added "Populate Episode Media Streams" scheduled task to backfill stream details (codec, resolution, audio) for existing STRM episodes without reprobing

## v1.1.66
- Fixed crash when XC API returns non-object values in episode `info`, `audio`, or `video` fields — fields are now defensively parsed

## v1.1.65
- Episode `.nfo` sidecar files now include `<streamdetails>` from the XC API (codec, resolution, audio codec, channels, language), preventing Emby from launching ffprobe probe storms against STRM episode files

## v1.1.64
- Live channels with no cached codec data now return default `H264`/`AC3` stream stubs so Emby's OSD shows something rather than nothing on first tune

## v1.1.63
- Removed confirmed dead code: `XmltvParser.Parse`, `LocalMediaFilter` series path stub, `SeasonInfo` class, `config.js escapeHtml` stub

## v1.1.62
- Removed additional confirmed dead code after audit pass

## v1.1.61
- Consolidated XMLTV fetch: a single download is now shared between the guide provider and the `/epg.xml` endpoint, eliminating redundant provider requests

## v1.1.60
- Live TV category fetch now falls back to `CachedLiveCategories` when `GetLiveCategoriesAsync` throws, preventing the category UI from showing empty on transient errors

## v1.1.59
- Fixed logo cleanup scanning 0 channels due to an incorrect channel collection being iterated

## v1.1.58
- Fixed channel logo cache not being persisted to disk after `DeleteImage` calls — logos were re-downloaded on every Emby restart

## v1.1.57
- Fixed EPG cache not being invalidated when a forced refresh was requested

## v1.1.56
- Added `RefreshLiveTvTask` scheduled task (every 4 hours): invalidates the channel cache, triggers channel rescan, and refreshes the EPG — equivalent to clicking Refresh Cache manually

## v1.1.55
- Fixed channel group tags never appearing in the Emby guide filter — `group-title` values were not being written to the M3U output

## v1.1.54
- Fixed `Refresh Cache` deadlock caused by `ValidateOptions` being called on the same thread — overrode `ValidateOptions` to break the lock

## v1.1.53
- Fixed `Channel Cache Duration` config field having an incorrect `min` attribute in the config UI

## v1.1.52
- Fixed a CAS (compare-and-swap) race condition in the channel cache refresh path
- Fixed fresh data not propagating to callers after a background cache refresh completed

## v1.1.51
- Fixed guide going blank during a cache refresh when active streams were in progress — old data is now served until the refresh completes

## v1.1.50
- Fixed Live TV showing 0 channels on cold start — added a timeout to the XMLTV fetch during initial channel cache build so a slow EPG source doesn't block channel registration

## v1.1.49
- Fixed XMLTV timezone parsing when the offset has no space before it (e.g., `+0000` directly after the time value)

## v1.1.48
- Fixed guide going black during active streams when the EPG cache expired
- Config page UX fixes: validation messages, field state management

## v1.1.47
- Addressed remaining P1/P2/P3 audit items: null guards, thread safety, resource cleanup, edge-case handling

## v1.1.46
- Mobile: tab bar is now horizontally scrollable instead of wrapping/overflowing on small screens
- Responsive layout fixes for narrow viewports

## v1.1.45
- Fixed critical regression: shared `HttpClient` instances were being disposed by callers, causing all subsequent HTTP requests to fail with `ObjectDisposedException`

## v1.1.44
- Full audit remediation pass: bug fixes, safety improvements, dead code removal, thread safety across multiple files

## v1.1.43
- Fixed dashboard progress bar not appearing for Documentaries and Docu Series sync types

## v1.1.42
- Fixed `Refresh Categories` button accidentally triggering an EPG/guide refresh

## v1.1.41
- All `XC2EMBY` API endpoints now require admin authentication (`[Authenticated(Roles = "Admin")]`)

## v1.1.40
- Auto-sync scheduled task triggers are now staggered per content type (Movies, Documentaries, TV Shows, Docu Series) to prevent concurrent runs at startup

## v1.1.39
- Orphan cleanup now shows a preview of items to be deleted before committing
- Title matching for local media filter and orphan detection is now year-aware to distinguish remakes from originals

## v1.1.38
- Last Sync dashboard stats broken down by content type: Movies, Documentaries, TV Shows, Docu Series — each shows its own Added/Skipped/Deleted/Failed counts

## v1.1.37
- Added selective STRM delete UI: delete per content type without deleting everything
- Cross-disabled duplicate categories between Movies/Docs and Series/DocuSeries
- Fixed 4K colon in channel name cleaning stripping incorrectly
- Added IMDB ID matching to local media filter

## v1.1.36
- Categories selected for Movies/Documentaries are now automatically disabled in Series/DocuSeries selectors (and vice versa) to prevent the same category syncing to two places

## v1.1.35
- Fixed channel name quality prefix cleaner not stripping when the separator is a colon (e.g., `UK:`)

## v1.1.33
- Fixed local media filter missing matches when library items use Radarr/Sonarr path-style ID tags (`[tmdbid=...]`, `[tvdbid=...]`)
- Fixed local media filter missing IMDB ID matches

## v1.1.32
- Fixed "Other Showings" in the Emby guide linking programs across unrelated channels — each program now gets a channel-scoped `ShowId`

## v1.1.31
- Fixed stream sharing: stopping one viewer's stream no longer drops other users watching the same channel

## v1.1.30
- Fixed channel rescan scope — rescan now correctly targets only the XC2EMBY tuner host
- Fixed EPG channel name fallback not applying when the XMLTV `display-name` was missing

## v1.1.29
- Refresh Cache button now triggers both a tuner channel rescan and an EPG/guide refresh (previously only did one or the other)

## v1.1.28
- Channel cache TTL is now controlled by the `M3U Cache (minutes)` setting rather than being hardcoded

## v1.1.25 – v1.1.27
- Guide data passthrough improvements: sub-title, categories, production year, content rating, icons, live/new/repeat/premiere flags, season/episode numbers
- Codec detection background probing and OSD display
- Various stability and UI fixes

## v1.1.24
- Release

## v1.1.23
- Release

## v1.1.21
- Release

## v1.1.20
- Release

## v1.1.19
- Release

## v1.1.18
- Release

## v1.1.17
- Release

## v1.1.15 – v1.1.16
- Fixed STRM delete logic
- Added matching logic to local media filter; STRM files are not written when a local media match is found

## v1.1.14
- Release

## v1.1.12 – v1.1.13
- Fixed local media filter year matching for same-title remakes

## v1.1.11
- Release

## v1.1.10
- Release

## v1.1.0
- Initial public release: Live TV tuner, VOD movie sync, TV show sync, documentary and docu series support, auto-sync, guide data, codec detection, dashboard
