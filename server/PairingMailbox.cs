using System;
using System.Collections.Concurrent;
using System.Linq;

namespace AiSec;

public sealed class PairingMailbox(TimeProvider clock)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(3);
    public const int MaxRooms = 10_000;
    public const int MaxMessage = 16 * 1024;
    private readonly ConcurrentDictionary<string, Room> rooms = new();

    private sealed class Room(long created)
    {
        public readonly long Created = created;
        public readonly ConcurrentDictionary<string, string> Slots = new();
    }

    public enum Result { Stored, Exists, Full, Invalid }

    public static bool IsRoom(string room) => room.Length == 32 && room.All(c => char.IsAsciiHexDigitUpper(c) || char.IsAsciiDigit(c));

    public static bool IsSlot(string slot) => slot is "response" or "accept";

    public Result Write(string room, string slot, string message)
    {
        if (!IsRoom(room) || !IsSlot(slot) || message.Length is 0 or > MaxMessage) return Result.Invalid;
        Sweep();
        if (!rooms.TryGetValue(room, out var entry))
        {
            if (rooms.Count >= MaxRooms) return Result.Full;
            entry = rooms.GetOrAdd(room, _ => new Room(clock.GetTimestamp()));
        }
        if (Expired(entry)) return Result.Invalid;
        return entry.Slots.TryAdd(slot, message) ? Result.Stored : Result.Exists;
    }

    public string Read(string room, string slot)
    {
        if (!rooms.TryGetValue(room, out var entry)) return null;
        if (Expired(entry)) { rooms.TryRemove(room, out _); return null; }
        if (!entry.Slots.TryGetValue(slot, out var message)) return null;
        if (slot == "accept") rooms.TryRemove(room, out _);
        return message;
    }

    public int Count => rooms.Count;

    private bool Expired(Room entry) => clock.GetElapsedTime(entry.Created) >= Lifetime;

    private void Sweep()
    {
        foreach (var (key, entry) in rooms)
            if (Expired(entry)) rooms.TryRemove(key, out _);
    }
}
