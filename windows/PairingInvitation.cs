using System;
using System.Security.Cryptography;

namespace AiSec;

internal sealed class PairingInvitation(TimeProvider clock)
{
    internal static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);
    private byte[] secret;
    private long started;

    public TimeSpan Remaining
    {
        get
        {
            if (secret == null) return TimeSpan.Zero;
            var left = Lifetime - clock.GetElapsedTime(started);
            if (left > TimeSpan.Zero) return left;
            Cancel();
            return TimeSpan.Zero;
        }
    }

    public string Issue()
    {
        Cancel();
        secret = RandomNumberGenerator.GetBytes(16);
        started = clock.GetTimestamp();
        return Convert.ToHexString(secret);
    }

    public void Cancel()
    {
        if (secret != null) CryptographicOperations.ZeroMemory(secret);
        secret = null;
    }

    public bool TryConsume(string code)
    {
        if (Remaining == TimeSpan.Zero || code?.Length != 32) return false;
        Span<byte> supplied = stackalloc byte[16];
        try
        {
            if (Convert.FromHexString(code, supplied, out _, out _) != System.Buffers.OperationStatus.Done ||
                !CryptographicOperations.FixedTimeEquals(secret, supplied)) return false;
            Cancel();
            return true;
        }
        finally { CryptographicOperations.ZeroMemory(supplied); }
    }
}
