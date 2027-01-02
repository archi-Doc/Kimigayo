// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace XunitTest;

/// <summary>A clock that the test alone moves: who waits on it waits until the test lets that time pass.</summary>
internal sealed class TestTime : TimeProvider
{
    private readonly Lock gate = new();
    private readonly List<Alarm> alarms = [];
    private readonly List<(TimeSpan Due, TaskCompletionSource Set)> awaited = [];
    private DateTimeOffset now = new(2000, 1, 1, 12, 0, 0, TimeSpan.Zero); // No file that a test writes is of this time by itself.

    /// <inheritdoc/>
    public override DateTimeOffset GetUtcNow()
    {
        lock (this.gate)
        {
            return this.now;
        }
    }

    /// <inheritdoc/>
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var alarm = new Alarm(this, () => callback(state));
        alarm.Change(dueTime, period);
        return alarm;
    }

    /// <summary>Waits until somebody waits for a time, and lets it pass. Who waits for a shorter one is then called, too.</summary>
    /// <param name="due">The time.</param>
    /// <returns>The passing; behind it everybody was called.</returns>
    public async Task Pass(TimeSpan due)
    {
        await this.Awaited(due);
        Alarm[] over;
        lock (this.gate)
        {
            this.now += due;
            over = [.. this.alarms.Where(x => x.At <= this.now)];
            this.alarms.RemoveAll(over.Contains);
        }

        Array.ForEach(over, static x => x.Ring());
    }

    /// <summary>Waits until somebody waits for a time.</summary>
    /// <param name="due">The time.</param>
    /// <returns>The wait.</returns>
    public Task Awaited(TimeSpan due)
    {
        lock (this.gate)
        {
            if (this.alarms.Exists(x => x.Due == due))
            {
                return Task.CompletedTask;
            }

            var set = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            this.awaited.Add((due, set));
            return set.Task.WaitAsync(LspTestClient.Patience);
        }
    }

    private sealed class Alarm(TestTime time, Action ring) : ITimer
    {
        public TimeSpan Due { get; private set; }

        public DateTimeOffset At { get; private set; }

        public void Ring() => ring();

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (time.gate)
            {
                time.alarms.Remove(this);
                if (dueTime != Timeout.InfiniteTimeSpan)
                {
                    (this.Due, this.At) = (dueTime, time.now + dueTime);
                    time.alarms.Add(this);
                    time.awaited.FindAll(x => x.Due == dueTime).ForEach(static x => x.Set.SetResult());
                    time.awaited.RemoveAll(x => x.Due == dueTime);
                }
            }

            return true;
        }

        public void Dispose() => this.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

        public ValueTask DisposeAsync()
        {
            this.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
