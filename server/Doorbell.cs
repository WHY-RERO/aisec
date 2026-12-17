using System;
using System.Linq;
using System.Collections.Generic;

namespace AiSec;

public sealed class Doorbell(TimeProvider clock)
{
    public static readonly TimeSpan MessageLifetime = TimeSpan.FromMinutes(2);
    public const int MaxQueued = 8;
    public const int MaxBells = 10_000;
    private readonly Dictionary<string, Bell> bells = new();
    private long lastSweep = clock.GetTimestamp();
    private static readonly TimeSpan Retention = TimeSpan.FromDays(1);

    private sealed class Bell
    {
        public readonly List<(long At, string Message)> Queue = new();
        public long? Seen;
        public long LastActivity;
    }

    public enum Result { Stored, Full, Invalid }

    public Result Ring(string room, string message)
    {
        if (!PairingMailbox.IsRoom(room) || message.Length is 0 or > PairingMailbox.MaxMessage || message.Contains('\n'))
            return Result.Invalid;
        lock (bells)
        {
            var bell = GetRoom(room);
            if (bell == null) return Result.Full;
            Expire(bell);
            if (bell.Queue.Count >= MaxQueued) return Result.Full;
            bell.Queue.Add((clock.GetTimestamp(), message));
            return Result.Stored;
        }
    }

    public IReadOnlyList<string> Drain(string room)
    {
        if (!PairingMailbox.IsRoom(room)) return [];
        lock (bells)
        {
            var bell = GetRoom(room);
            if (bell == null) return [];
            Expire(bell);
            bell.Seen = clock.GetTimestamp();
            var messages = bell.Queue.ConvertAll(m => m.Message);
            bell.Queue.Clear();
            return messages;
        }
    }

    public TimeSpan? SinceSeen(string room)
    {
        lock (bells)
            return bells.TryGetValue(room, out var bell) && bell.Seen is { } seen && clock.GetElapsedTime(seen) < Retention
                ? clock.GetElapsedTime(seen) : null;
    }

    private Bell GetRoom(string room)
    {
        var now = clock.GetTimestamp();
        if (clock.GetElapsedTime(lastSweep, now) >= TimeSpan.FromMinutes(1))
        {
            foreach (var expired in bells.Where(entry => clock.GetElapsedTime(entry.Value.LastActivity, now) >= Retention)
                         .Select(entry => entry.Key).ToArray()) bells.Remove(expired);
            lastSweep = now;
        }
        if (!bells.TryGetValue(room, out var bell))
        {
            if (bells.Count >= MaxBells) return null;
            bells.Add(room, bell = new Bell());
        }
        bell.LastActivity = now;
        return bell;
    }

    private void Expire(Bell bell) => bell.Queue.RemoveAll(m => clock.GetElapsedTime(m.At) >= MessageLifetime);
}
