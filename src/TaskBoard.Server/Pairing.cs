using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TaskBoard.Server;

/// <param name="LastSync">When it last brought its changes. Null for one that has not since version 1.3.1.</param>
public sealed record Device(string Name, string TokenHash, DateTimeOffset Created, DateTimeOffset LastSeen, DateTimeOffset? LastSync = null);

/// <summary>Pairing codes and paired phones. Only token hashes are stored.</summary>
public sealed class Pairing
{
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    private const int AttemptsPerMinute = 10;
    private readonly object _gate = new();
    private readonly string _path;
    private readonly TimeProvider _time;
    private readonly List<Device> _devices;
    private readonly Queue<DateTimeOffset> _attempts = new();
    private string? _code;
    private DateTimeOffset _expires;
    private int _wrong;

    public Pairing(string devicesPath, TimeProvider? time = null)
    {
        _path = devicesPath;
        _time = time ?? TimeProvider.System;
        _devices = Load(_path);
    }

    /// <summary>A damaged list is set aside, so the app still starts and phones pair again.</summary>
    private static List<Device> Load(string path)
    {
        if (!File.Exists(path)) return new();
        try { return JsonSerializer.Deserialize<List<Device>>(File.ReadAllText(path)) ?? new(); }
        catch (JsonException)
        {
            File.Move(path, path + ".corrupt", true);
            return new();
        }
    }

    /// <summary>False once the code is used, expired or cancelled.</summary>
    public bool HasCode { get { lock (_gate) return _code is not null && _time.GetUtcNow() <= _expires; } }

    public bool IsPaired(string tokenHash)
    {
        lock (_gate) return _devices.Exists(d => d.TokenHash == tokenHash);
    }

    public IReadOnlyList<Device> Devices { get { lock (_gate) return _devices.ToList(); } }

    /// <summary>A new one-time code, shown as XXXXX-XXXXX, valid for 5 minutes.</summary>
    public string NewCode()
    {
        lock (_gate)
        {
            _code = RandomNumberGenerator.GetString(Alphabet, 10);
            _expires = _time.GetUtcNow().AddMinutes(5);
            _wrong = 0;
            return $"{_code[..5]}-{_code[5..]}";
        }
    }

    /// <summary>Status 200 with a token, 401 for a bad code, or 429.</summary>
    public (int Status, string? Token) Pair(string code, string name)
    {
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            while (_attempts.Count > 0 && now - _attempts.Peek() > TimeSpan.FromMinutes(1)) _attempts.Dequeue();
            if (_attempts.Count >= AttemptsPerMinute) return (429, null);
            _attempts.Enqueue(now);

            if (_code is null || now > _expires) return (401, null);
            if (code.Replace("-", "").Trim().ToUpperInvariant() != _code)
            {
                if (++_wrong >= 5) _code = null;
                return (401, null);
            }
            _code = null;
            string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            _devices.Add(new(name.Length > 60 ? name[..60] : name, Hash(token), now, now));
            Save();
            return (200, token);
        }
    }

    /// <summary>The device for a token, or null. Updates its last-seen time.</summary>
    public Device? Find(string token)
    {
        byte[] hash = Encoding.ASCII.GetBytes(Hash(token));
        lock (_gate)
        {
            int i = _devices.FindIndex(d =>
                CryptographicOperations.FixedTimeEquals(hash, Encoding.ASCII.GetBytes(d.TokenHash)));
            if (i < 0) return null;
            _devices[i] = _devices[i] with { LastSeen = _time.GetUtcNow() };
            // Failing to record the last-seen time must not refuse the request
            try { Save(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return _devices[i];
        }
    }

    /// <summary>Notes that the changes of this phone have been merged.</summary>
    public void Synced(string tokenHash)
    {
        lock (_gate)
        {
            int i = _devices.FindIndex(d => d.TokenHash == tokenHash);
            if (i < 0) return;
            _devices[i] = _devices[i] with { LastSync = _time.GetUtcNow() };
            // The sync itself succeeded, so this must not refuse it
            try { Save(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    public void Revoke(string tokenHash)
    {
        lock (_gate) { _devices.RemoveAll(d => d.TokenHash == tokenHash); Save(); }
    }

    private static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private void Save()
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(_path))!);
        File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(_devices));
        File.Move(_path + ".tmp", _path, true);
    }
}
