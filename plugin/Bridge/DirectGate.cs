using System;
using System.Net;
using System.Security.Cryptography;
namespace RevitMcpBridge;
internal sealed class DirectGate
{

    private readonly object sync = new();
    private long deadline;
    private byte[] key;

    internal void Arm(long now) { lock(sync) { key = null; deadline = now + 90000; } }
    internal void Reset() { lock(sync) { deadline = 0; key = null; } }
    internal string State { get { lock(sync) return key != null ? "paired" : deadline > Environment.TickCount64 ? "waiting for agent" : "not paired"; } }
    internal string Claim(long now) {
        lock(sync) {
            if (deadline == 0 || now >= deadline || key != null) return null;
            deadline = 0;
            key = RandomNumberGenerator.GetBytes(32);
            return Convert.ToHexString(key);
        }
    }
    internal bool Valid(string value) {
        if (value == null || value.Length != 64) return false;
        lock(sync) {
            try { return key != null && CryptographicOperations.FixedTimeEquals(key, Convert.FromHexString(value)); }
            catch (FormatException) { return false; }
        }
    }
}
