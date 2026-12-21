using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Tapeloop
{
    // One-time 6-digit codes shown on the PC; paired phones keep a random token in an HttpOnly cookie.
    // Only SHA-256 hashes of tokens are stored on disk.
    static class Pairing
    {
        public const int MaxAttempts = 5;
        static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(5);
        static readonly object Gate = new object();
        static readonly RandomNumberGenerator Rng = RandomNumberGenerator.Create();
        static HashSet<string> tokenHashes = new HashSet<string>();
        static string code;
        static DateTime codeExpires;
        static int attemptsLeft;

        static string StoreFile { get { return Path.Combine(Program.DataDir, "devices.txt"); } }

        public static void Load()
        {
            try
            {
                if (File.Exists(StoreFile))
                    tokenHashes = new HashSet<string>(File.ReadAllLines(StoreFile).Where(l => l.Length == 64));
            }
            catch (Exception e) { Log.Write("Loading devices failed: " + e.Message); }
        }

        public static int DeviceCount { get { lock (Gate) return tokenHashes.Count; } }

        public static string NewCode(out DateTime expires)
        {
            lock (Gate)
            {
                code = RandomDigits(6);
                codeExpires = DateTime.UtcNow + CodeLifetime;
                attemptsLeft = MaxAttempts;
                expires = codeExpires;
                return code;
            }
        }

        // Returns a new device token, or null. A code works once and dies after MaxAttempts wrong guesses.
        public static string TryPair(string guess)
        {
            lock (Gate)
            {
                if (code == null || DateTime.UtcNow > codeExpires || attemptsLeft <= 0) return null;
                if (!FixedTimeEquals(guess ?? "", code))
                {
                    if (--attemptsLeft <= 0) code = null;
                    return null;
                }
                code = null;
                var token = Base64Url(RandomBytes(32));
                tokenHashes.Add(Hash(token));
                Save();
                return token;
            }
        }

        public static bool IsPaired(string token)
        {
            if (string.IsNullOrEmpty(token) || token.Length > 100) return false;
            lock (Gate) return tokenHashes.Contains(Hash(token));
        }

        public static void Forget(string token)
        {
            lock (Gate)
                if (tokenHashes.Remove(Hash(token))) Save();
        }

        public static void ForgetAll()
        {
            lock (Gate)
            {
                tokenHashes.Clear();
                code = null;
                Save();
            }
        }

        static void Save()
        {
            try
            {
                Directory.CreateDirectory(Program.DataDir);
                File.WriteAllLines(StoreFile, tokenHashes.ToArray());
            }
            catch (Exception e) { Log.Write("Saving devices failed: " + e.Message); }
        }

        static byte[] RandomBytes(int n)
        {
            var b = new byte[n];
            Rng.GetBytes(b);
            return b;
        }

        public static string RandomDigits(int n)
        {
            var sb = new StringBuilder();
            while (sb.Length < n)
            {
                var b = RandomBytes(1)[0];
                if (b < 250) sb.Append((char)('0' + b % 10)); // rejection sampling: no modulo bias
            }
            return sb.ToString();
        }

        static string Hash(string token)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(token))).Replace("-", "").ToLowerInvariant();
        }

        static string Base64Url(byte[] b)
        {
            return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        static bool FixedTimeEquals(string a, string b)
        {
            var diff = a.Length ^ b.Length;
            for (var i = 0; i < b.Length; i++) diff |= (i < a.Length ? a[i] : 0) ^ b[i];
            return diff == 0;
        }
    }
}
