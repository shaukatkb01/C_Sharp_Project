using Microsoft.Extensions.Options;

namespace SupplyBranchWeb.Services.AI
{
    /// <summary>
    /// In-memory per-user chat limiter. It stops a single account from burning the shared free-tier
    /// quota: at most N messages per rolling minute and M messages per UTC day. State is per app
    /// instance and resets on restart (the Free F1 plan has a single instance).
    /// </summary>
    public sealed class AiChatRateLimiter
    {
        private readonly IOptionsMonitor<AiOptions> _options;
        private readonly object _gate = new();
        private readonly Dictionary<string, Bucket> _buckets = new(StringComparer.OrdinalIgnoreCase);

        public AiChatRateLimiter(IOptionsMonitor<AiOptions> options)
        {
            _options = options;
        }

        public static int ClampPerMinute(int value) => Math.Clamp(value, 1, 60);

        public static int ClampPerDay(int value) => Math.Clamp(value, 1, 500);

        public AiChatLimitResult TryConsume(string userName)
        {
            string key = string.IsNullOrWhiteSpace(userName) ? "(anonymous)" : userName.Trim();
            DateTime now = DateTime.UtcNow;
            AiChatOptions chat = _options.CurrentValue.Chat ?? new AiChatOptions();
            int perMinute = ClampPerMinute(chat.MaxMessagesPerMinute);
            int perDay = ClampPerDay(chat.MaxMessagesPerDay);

            lock (_gate)
            {
                if (_buckets.Count > 2000)
                    PruneOldBuckets(now);

                if (!_buckets.TryGetValue(key, out Bucket? bucket))
                {
                    bucket = new Bucket();
                    _buckets[key] = bucket;
                }

                while (bucket.Recent.Count > 0 && now - bucket.Recent.Peek() >= TimeSpan.FromMinutes(1))
                    bucket.Recent.Dequeue();

                if (bucket.DayUtc != now.Date)
                {
                    bucket.DayUtc = now.Date;
                    bucket.DayCount = 0;
                }

                if (bucket.Recent.Count >= perMinute)
                {
                    TimeSpan wait = TimeSpan.FromMinutes(1) - (now - bucket.Recent.Peek());
                    int seconds = Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds));
                    return AiChatLimitResult.Limited("minute", perMinute, perDay, seconds, Math.Max(0, perDay - bucket.DayCount));
                }

                if (bucket.DayCount >= perDay)
                {
                    DateTime nextDay = now.Date.AddDays(1);
                    int seconds = Math.Max(1, (int)Math.Ceiling((nextDay - now).TotalSeconds));
                    return AiChatLimitResult.Limited("day", perMinute, perDay, seconds, 0);
                }

                bucket.Recent.Enqueue(now);
                bucket.DayCount++;
                return AiChatLimitResult.Allowed(perMinute, perDay, perDay - bucket.DayCount);
            }
        }

        private void PruneOldBuckets(DateTime now)
        {
            var stale = _buckets
                .Where(pair => pair.Value.DayUtc < now.Date && pair.Value.Recent.Count == 0)
                .Select(pair => pair.Key)
                .ToList();

            foreach (string staleKey in stale)
                _buckets.Remove(staleKey);
        }

        private sealed class Bucket
        {
            public Queue<DateTime> Recent { get; } = new();

            public DateTime DayUtc { get; set; }

            public int DayCount { get; set; }
        }
    }

    public sealed class AiChatLimitResult
    {
        public bool IsAllowed { get; init; }

        /// <summary>"minute" or "day" when IsAllowed is false.</summary>
        public string? Period { get; init; }

        public int LimitPerMinute { get; init; }

        public int LimitPerDay { get; init; }

        public int RetryAfterSeconds { get; init; }

        public int RemainingToday { get; init; }

        public static AiChatLimitResult Allowed(int perMinute, int perDay, int remainingToday) => new()
        {
            IsAllowed = true,
            LimitPerMinute = perMinute,
            LimitPerDay = perDay,
            RemainingToday = Math.Max(0, remainingToday)
        };

        public static AiChatLimitResult Limited(string period, int perMinute, int perDay, int retryAfterSeconds, int remainingToday) => new()
        {
            IsAllowed = false,
            Period = period,
            LimitPerMinute = perMinute,
            LimitPerDay = perDay,
            RetryAfterSeconds = Math.Max(1, retryAfterSeconds),
            RemainingToday = Math.Max(0, remainingToday)
        };
    }
}
