using System;
using System.Threading;
using System.Threading.Tasks;

namespace Emby.Xtream.Plugin.Service
{
    /// <summary>
    /// A run-local circuit breaker: once any playback check receives HTTP 429,
    /// do not start further checks in this batch. Already active requests finish
    /// normally. A deferred path has no result and must not update its state.
    /// </summary>
    internal sealed class EpisodePlaybackValidationGate : IDisposable
    {
        private readonly SemaphoreSlim _gate;
        private int _rateLimited;
        private int _checkedCount;

        public EpisodePlaybackValidationGate(int parallelism)
        {
            if (parallelism < 1) throw new ArgumentOutOfRangeException(nameof(parallelism));
            _gate = new SemaphoreSlim(parallelism, parallelism);
        }

        public bool IsRateLimited => Volatile.Read(ref _rateLimited) != 0;
        public int CheckedCount => Volatile.Read(ref _checkedCount);

        public async Task<EpisodePlaybackResult> ValidateAsync(
            Func<Task<EpisodePlaybackResult>> validate,
            CancellationToken cancellationToken)
        {
            if (validate == null) throw new ArgumentNullException(nameof(validate));
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (IsRateLimited) return null;
                var result = await validate().ConfigureAwait(false);
                if (result == null) throw new InvalidOperationException("Playback validator returned no result");
                if (result.StatusCode == 429)
                    Interlocked.Exchange(ref _rateLimited, 1);
                Interlocked.Increment(ref _checkedCount);
                return result;
            }
            finally
            {
                _gate.Release();
            }
        }

        public void Dispose() => _gate.Dispose();
    }
}
