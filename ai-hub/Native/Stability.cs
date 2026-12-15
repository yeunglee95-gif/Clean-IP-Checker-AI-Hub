using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;

namespace AIHub
{
    // Passive, per-user history. This advisory never initiates a network check.
    internal static class Stability
    {
        const int Capacity = 2048;
        const int Version = 1;
        const int DigestSize = 32;
        const long Window = 48 * TimeSpan.TicksPerHour;
        const long Interval = 5 * TimeSpan.TicksPerMinute;

        sealed class Sample
        {
            public long Time;
            public byte[] Digest;
        }

        internal static void Check(GateResult r)
        {
            IPAddress address;
            if (!r.AdapterOk || !r.RouteOk || !IPAddress.TryParse(r.Ip, out address) ||
                address.AddressFamily != AddressFamily.InterNetwork || address.ToString() != r.Ip)
            {
                r.Details.Set("stability", "unknown", "No verified tunnel sample.");
                return;
            }
            try
            {
                // Multiple app windows can finish their checks at the same time.
                using (var mutex = new Mutex(false, @"Local\AIHub.ExitHistory.v1"))
                {
                    try { if (!mutex.WaitOne(1000)) throw new IOException(); }
                    catch (AbandonedMutexException) { /* This thread now owns the mutex. */ }
                    try { Record(r, address); }
                    finally { mutex.ReleaseMutex(); }
                }
            }
            catch (Exception)
            {
                r.Details.Set("stability", "unknown", "Local exit history unavailable.");
            }
        }

        static void Record(GateResult r, IPAddress address)
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "stability.dat");
            long now = DateTime.UtcNow.Ticks;
            byte[] key = new byte[DigestSize];
            var samples = new List<Sample>();
            bool changed = false;
            if (File.Exists(path))
            {
                var file = new FileInfo(path);
                if (file.Length > 128 * 1024 || (file.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException();
                byte[] plain = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
                using (var input = new BinaryReader(new MemoryStream(plain)))
                {
                    if (input.ReadInt32() != Version) throw new InvalidDataException();
                    key = input.ReadBytes(DigestSize);
                    int count = input.ReadInt32();
                    if (count < 1 || count > Capacity) throw new InvalidDataException();
                    long previous = 0;
                    for (int i = 0; i < count; i++)
                    {
                        var s = new Sample { Time = input.ReadInt64(), Digest = input.ReadBytes(DigestSize) };
                        if (s.Time < previous || s.Time > now || s.Digest.Length != DigestSize)
                            throw new InvalidDataException();
                        previous = s.Time;
                        if (s.Time > now - Window) samples.Add(s);
                        else changed = true;
                    }
                    if (input.BaseStream.Position != input.BaseStream.Length) throw new InvalidDataException();
                }
            }
            if (samples.Count == 0)
                using (var random = RandomNumberGenerator.Create()) random.GetBytes(key);

            byte[] digest;
            using (var mac = new HMACSHA256(key)) digest = mac.ComputeHash(address.GetAddressBytes());
            // Capture an exit change immediately, even during a burst of rechecks.
            Sample last = samples.LastOrDefault();
            if (last == null || now - last.Time >= Interval || !last.Digest.SequenceEqual(digest))
            {
                if (samples.Count == Capacity) samples.RemoveAt(0);
                samples.Add(new Sample { Time = now, Digest = digest });
                changed = true;
            }
            if (changed) Save(path, key, samples);

            int distinct = samples.Select(s => Convert.ToBase64String(s.Digest)).Distinct().Count();
            if (samples.Count == 1)
                r.Details.Set("stability", "info", "First tunnel sample recorded. Stability is assessed as samples accumulate over 48 hours.");
            else
                r.Details.Set("stability", distinct > 2 ? "warn" : "pass",
                    distinct + (distinct == 1 ? " exit in " : " exits in ") + samples.Count + " samples over 48 hours.");
        }

        static void Save(string path, byte[] key, List<Sample> samples)
        {
            byte[] encrypted;
            using (var buffer = new MemoryStream())
            using (var output = new BinaryWriter(buffer))
            {
                output.Write(Version);
                output.Write(key);
                output.Write(samples.Count);
                foreach (var s in samples) { output.Write(s.Time); output.Write(s.Digest); }
                output.Flush();
                encrypted = ProtectedData.Protect(buffer.ToArray(), null, DataProtectionScope.CurrentUser);
            }
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            bool created = false;
            try
            {
                using (var file = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    created = true;
                    file.Write(encrypted, 0, encrypted.Length);
                    file.Flush(true);
                }
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
                created = false;
            }
            finally { if (created) File.Delete(tmp); }
        }
    }
}
