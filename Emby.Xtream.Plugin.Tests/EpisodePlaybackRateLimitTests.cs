using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Emby.Xtream.Plugin.Service;

namespace Emby.Xtream.Plugin.Tests
{
    internal static partial class Program
    {
        private static async Task Playback429ServicePreservesDeferredStatesAsync()
        {
            var root = CreateCompleteVodTestRoot();
            try
            {
                var paths = new List<string>();
                var states = new Dictionary<string, EpisodePlaybackValidationState>();
                var timestamp = DateTime.UtcNow.AddDays(-1);
                for (var i = 1; i <= 20; i++)
                {
                    var relative = i.ToString("D3") + ".strm";
                    var path = Path.Combine(root, relative);
                    File.WriteAllText(path, "https://provider.invalid/series/user/password/" + i + ".mkv");
                    paths.Add(path);
                    states[relative] = new EpisodePlaybackValidationState
                    {
                        EpisodeId = i, RelativePath = relative, LastResult = "Definitive404",
                        LastStatusCode = 404, ConsecutiveDefinitiveFailures = 1,
                        FirstSeenUtc = timestamp, LastCheckedUtc = timestamp,
                        FirstDefinitiveFailureUtc = timestamp, LastDefinitiveFailureUtc = timestamp,
                        LastValidationRunId = "old-run",
                    };
                }
                var config = new PluginConfiguration
                {
                    SeriesPlaybackValidationJson = JsonSerializer.Serialize(states),
                    SyncParallelism = 2, TunerCount = 5,
                };
                var handler = new QueueHandler(new HttpResponseMessage((HttpStatusCode)429));
                var service = new StrmSyncService(CreateSilentLogger(), new HttpClient(handler));
                var method = typeof(StrmSyncService).GetMethod("ValidateStaleEpisodePathsAsync",
                    BindingFlags.NonPublic | BindingFlags.Instance);
                var task = (Task<HashSet<string>>)method.Invoke(service, new object[]
                {
                    config, root, paths, Array.Empty<string>(), new HashSet<string>(), "new-run", CancellationToken.None,
                });
                var dead = await task;
                var saved = JsonSerializer.Deserialize<Dictionary<string, EpisodePlaybackValidationState>>(config.SeriesPlaybackValidationJson);
                Assert(handler.Requests.Count == 1 && dead.Count == 0 && paths.All(File.Exists),
                    "the real service must stop at 429 without deleting or qualifying any path");
                Assert(saved["001.strm"].LastStatusCode == 429 && saved["001.strm"].ConsecutiveDefinitiveFailures == 0,
                    "the checked rate-limited path must reset its old definitive-failure sequence");
                foreach (var entry in states.Where(kv => kv.Key != "001.strm"))
                    Assert(JsonSerializer.Serialize(entry.Value) == JsonSerializer.Serialize(saved[entry.Key]),
                        "every deferred path's persisted state must remain unchanged");
            }
            finally { Directory.Delete(root, true); }
        }

        private static EpisodePlaybackResult RateResult(int status) => new EpisodePlaybackResult
        {
            StatusCode = status,
            Kind = status == 404 ? EpisodePlaybackResultKind.Definitive404
                : status == 206 ? EpisodePlaybackResultKind.Alive : EpisodePlaybackResultKind.Inconclusive,
        };

        private static async Task Playback429StopsRemainingBatchAsync()
        {
            using var gate = new EpisodePlaybackValidationGate(2);
            var calls = 0;
            var results = await Task.WhenAll(Enumerable.Range(0, 2000).Select(_ => gate.ValidateAsync(() =>
            {
                Interlocked.Increment(ref calls);
                return Task.FromResult(RateResult(429));
            }, CancellationToken.None)));
            Assert(calls == 1 && gate.CheckedCount == 1 && gate.IsRateLimited,
                "one immediate 429 must prevent 1999 further provider requests");
            Assert(results.Count(r => r == null) == 1999,
                "deferred paths must have no synthetic result or failure observation");
            var state = new EpisodePlaybackValidationState();
            Assert(!EpisodePlaybackValidator.ApplyResult(state, results[0], "run-a", DateTime.UtcNow)
                && state.ConsecutiveDefinitiveFailures == 0, "429 must never qualify deletion");
        }

        private static async Task Playback429AllowsOnlyExistingInflightAsync()
        {
            using var gate = new EpisodePlaybackValidationGate(2);
            var first = QueueSignal();
            var second = QueueSignal();
            var calls = 0;
            var jobs = Enumerable.Range(0, 100).Select(_ => gate.ValidateAsync(async () =>
            {
                var call = Interlocked.Increment(ref calls);
                if (call == 1) { await first.Task; return RateResult(429); }
                await second.Task;
                return RateResult(206);
            }, CancellationToken.None)).ToArray();
            Assert(calls == 2, "configured concurrency must bound initial requests");
            first.SetResult(true);
            await jobs[0];
            second.SetResult(true);
            var results = await Task.WhenAll(jobs);
            Assert(calls == 2 && gate.CheckedCount == 2, "queued requests must not start after the 429");
            Assert(results.Count(r => r?.Kind == EpisodePlaybackResultKind.Alive) == 1,
                "the already in-flight successful response must still be processed");
        }

        private static async Task PlaybackRateLimitIsRunLocalAsync()
        {
            using (var gate = new EpisodePlaybackValidationGate(1))
                await gate.ValidateAsync(() => Task.FromResult(RateResult(429)), CancellationToken.None);
            using (var gate = new EpisodePlaybackValidationGate(1))
            {
                var result = await gate.ValidateAsync(() => Task.FromResult(RateResult(206)), CancellationToken.None);
                Assert(result.Kind == EpisodePlaybackResultKind.Alive && !gate.IsRateLimited,
                    "a later sync must be able to recheck preserved candidates normally");
            }
        }

        private static async Task PlaybackOtherFailuresKeepDeletionGuardsAsync()
        {
            using var gate = new EpisodePlaybackValidationGate(1);
            var state = new EpisodePlaybackValidationState();
            foreach (var status in new[] { 404, 403, 503, 404, 404 })
            {
                var result = await gate.ValidateAsync(() => Task.FromResult(RateResult(status)), CancellationToken.None);
                var allowed = EpisodePlaybackValidator.ApplyResult(state, result, "run-" + gate.CheckedCount, DateTime.UtcNow);
                Assert(allowed == (gate.CheckedCount == 5),
                    "authorization/server errors must break the matching-dead-response sequence");
            }
            Assert(gate.CheckedCount == 5 && !gate.IsRateLimited, "non-429 outcomes must not open the circuit");
        }

        private static async Task PlaybackGateCancellationDoesNotStartQueuedWorkAsync()
        {
            using var gate = new EpisodePlaybackValidationGate(1);
            using var cancel = new CancellationTokenSource();
            var release = QueueSignal();
            var active = gate.ValidateAsync(async () => { await release.Task; return RateResult(206); }, CancellationToken.None);
            var calls = 0;
            var queued = gate.ValidateAsync(() => { calls++; return Task.FromResult(RateResult(404)); }, cancel.Token);
            cancel.Cancel();
            try { await queued; throw new InvalidOperationException("Expected cancellation"); }
            catch (OperationCanceledException) { }
            release.SetResult(true);
            await active;
            Assert(calls == 0 && gate.CheckedCount == 1, "a canceled waiter must not issue HTTP or count a result");
        }
    }
}
