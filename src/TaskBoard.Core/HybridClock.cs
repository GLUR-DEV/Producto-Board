using System.Globalization;

namespace TaskBoard.Core;

/// <summary>Issues stamps "wallMs-counter-device" that compare as ordinal strings.</summary>
public sealed class HybridClock
{
    private readonly object _gate = new();
    private readonly string _device;
    private readonly TimeProvider _time;
    private long _wall;
    private int _counter;
    private TimeSpan _offset;

    public HybridClock(string deviceId, TimeProvider? time = null)
    {
        if (deviceId.Length != 8) throw new ArgumentException("Device id must be 8 characters.", nameof(deviceId));
        _device = deviceId.ToLowerInvariant();
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Phone only: correct a wrong local clock using the server time from a sync.</summary>
    public void CorrectTo(DateTimeOffset serverUtc)
    {
        lock (_gate) _offset = serverUtc - _time.GetUtcNow();
    }

    /// <summary>The time now, as the PC has it.</summary>
    public DateTimeOffset Now { get { lock (_gate) return _time.GetUtcNow() + _offset; } }

    public string Next()
    {
        lock (_gate)
        {
            long now = (_time.GetUtcNow() + _offset).ToUnixTimeMilliseconds();
            if (now > _wall) { _wall = now; _counter = 0; }
            else if (++_counter > 0xFFFF) { _wall++; _counter = 0; }
            return $"{_wall:x12}-{_counter:x4}-{_device}";
        }
    }

    /// <summary>Raise the high-water mark from a loaded or received stamp.</summary>
    public void Observe(string? stamp)
    {
        if (stamp is not { Length: 26 }) return;
        if (!long.TryParse(stamp.AsSpan(0, 12), NumberStyles.HexNumber, null, out long wall)) return;
        if (!int.TryParse(stamp.AsSpan(13, 4), NumberStyles.HexNumber, null, out int counter)) return;
        lock (_gate)
        {
            if (wall > _wall || (wall == _wall && counter > _counter)) { _wall = wall; _counter = counter; }
        }
    }
}
