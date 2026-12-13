using System;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;

namespace HumbleBookCatalog.Tests.Mocks;

/// <summary>
/// Wraps a fake clock and signals tests whenever an asynchronous delay registers its timer.
/// </summary>
internal sealed class TrackingTimeProvider : TimeProvider
{
    private readonly FakeTimeProvider _inner;
    private readonly Channel<bool> _timerCreations = Channel.CreateUnbounded<bool>();

    public TrackingTimeProvider(DateTimeOffset startTime)
    {
        _inner = new FakeTimeProvider(startTime);
    }

    public override DateTimeOffset GetUtcNow() => _inner.GetUtcNow();

    public override TimeZoneInfo LocalTimeZone => _inner.LocalTimeZone;

    public override long TimestampFrequency => _inner.TimestampFrequency;

    public override long GetTimestamp() => _inner.GetTimestamp();

    public override ITimer CreateTimer(
        TimerCallback callback,
        object? state,
        TimeSpan dueTime,
        TimeSpan period)
    {
        var timer = _inner.CreateTimer(callback, state, dueTime, period);
        _timerCreations.Writer.TryWrite(true);
        return timer;
    }

    /// <summary>
    /// Waits until a delay has registered its timer with the test time provider.
    /// </summary>
    public ValueTask<bool> WaitForTimerAsync() => _timerCreations.Reader.ReadAsync();

    /// <summary>
    /// Advances the underlying fake clock.
    /// </summary>
    public void Advance(TimeSpan amount) => _inner.Advance(amount);
}
