using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEngine;

namespace BusGame.Auth
{
    /// <summary>
    /// Local mock implementation of IAuthService supporting passwordless email OTP + magic link.
    /// Persists the session JSON to disk so players remain signed in across app restarts.
    /// </summary>
    public class MockEmailAuthService : IAuthService
    {
        private static readonly Regex EmailRegex = new Regex(
            @"^[^@\s]+@[^@\s]+\.[^@\s]+$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private struct PendingOtp
        {
            public string Email;
            public string Code;
            public string MagicToken;
            public long ExpiresAtUnix;
        }

        private readonly string _sessionPath;
        private readonly Dictionary<string, PendingOtp> _pendingOtps = new Dictionary<string, PendingOtp>(StringComparer.OrdinalIgnoreCase);

        public AuthSession CurrentSession { get; private set; }
        public bool IsAuthenticated => CurrentSession != null && CurrentSession.IsValid();

        public event Action<AuthSession> OnAuthStateChanged;

        public MockEmailAuthService(string customStorageDir = null)
        {
            string baseDir = string.IsNullOrEmpty(customStorageDir)
                ? Path.Combine(Application.persistentDataPath, "Auth")
                : customStorageDir;
            Directory.CreateDirectory(baseDir);
            _sessionPath = Path.Combine(baseDir, "auth_session.json");
        }

        public async Task<AuthSession> RestoreSessionAsync()
        {
            await Task.Yield();
            if (!File.Exists(_sessionPath))
            {
                CurrentSession = null;
                return null;
            }

            try
            {
                string json = File.ReadAllText(_sessionPath, Encoding.UTF8);
                AuthSession restored = JsonUtility.FromJson<AuthSession>(json);
                if (restored != null && restored.IsValid())
                {
                    CurrentSession = restored;
                    OnAuthStateChanged?.Invoke(CurrentSession);
                    return CurrentSession;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MockEmailAuthService] Failed to restore session: {ex.Message}");
            }

            CurrentSession = null;
            return null;
        }

        public async Task<AuthResult> SendOtpAsync(string email)
        {
            await Task.Delay(150); // Simulate network round-trip

            string normalized = (email ?? string.Empty).Trim().ToLowerInvariant();
            if (!EmailRegex.IsMatch(normalized))
            {
                return new AuthResult
                {
                    Success = false,
                    Message = "Please enter a valid email address."
                };
            }

            string code = GenerateNumericOtp(6);
            string magicToken = Guid.NewGuid().ToString("N");
            long expires = DateTimeOffset.UtcNow.AddMinutes(10).ToUnixTimeSeconds();

            _pendingOtps[normalized] = new PendingOtp
            {
                Email = normalized,
                Code = code,
                MagicToken = magicToken,
                ExpiresAtUnix = expires
            };

            Debug.Log($"[MockEmailAuthService] OTP for {normalized}: {code} | Magic Link: busgame://auth?token={magicToken}");

            return new AuthResult
            {
                Success = true,
                Message = $"Verification code sent to {normalized}.",
                DebugOtpCode = code
            };
        }

        public async Task<AuthResult> VerifyOtpAsync(string email, string otpCode)
        {
            await Task.Delay(150);

            string normalized = (email ?? string.Empty).Trim().ToLowerInvariant();
            string trimmedCode = (otpCode ?? string.Empty).Trim();

            if (!_pendingOtps.TryGetValue(normalized, out PendingOtp pending))
            {
                return new AuthResult { Success = false, Message = "No pending code for this email. Request a new code." };
            }

            if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() > pending.ExpiresAtUnix)
            {
                _pendingOtps.Remove(normalized);
                return new AuthResult { Success = false, Message = "Code expired. Please request a new code." };
            }

            if (!string.Equals(pending.Code, trimmedCode, StringComparison.Ordinal))
            {
                return new AuthResult { Success = false, Message = "Invalid verification code." };
            }

            _pendingOtps.Remove(normalized);
            return CreateAndPersistSession(normalized);
        }

        public async Task<AuthResult> VerifyMagicLinkAsync(string magicToken)
        {
            await Task.Delay(100);
            if (string.IsNullOrEmpty(magicToken))
            {
                return new AuthResult { Success = false, Message = "Missing magic link token." };
            }

            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            foreach (var kvp in _pendingOtps)
            {
                if (string.Equals(kvp.Value.MagicToken, magicToken, StringComparison.Ordinal))
                {
                    if (now > kvp.Value.ExpiresAtUnix)
                    {
                        _pendingOtps.Remove(kvp.Key);
                        return new AuthResult { Success = false, Message = "Magic link expired." };
                    }
                    string email = kvp.Value.Email;
                    _pendingOtps.Remove(kvp.Key);
                    return CreateAndPersistSession(email);
                }
            }

            return new AuthResult { Success = false, Message = "Invalid magic link token." };
        }

        public async Task SignOutAsync()
        {
            await Task.Yield();
            CurrentSession = null;
            if (File.Exists(_sessionPath))
            {
                File.Delete(_sessionPath);
            }
            OnAuthStateChanged?.Invoke(null);
        }

        private AuthResult CreateAndPersistSession(string email)
        {
            AuthSession session = new AuthSession
            {
                userId = ComputeStableUserId(email),
                email = email,
                accessToken = Guid.NewGuid().ToString("N"),
                expiresAtUnix = DateTimeOffset.UtcNow.AddDays(30).ToUnixTimeSeconds()
            };

            CurrentSession = session;
            try
            {
                string json = JsonUtility.ToJson(session, true);
                File.WriteAllText(_sessionPath, json, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MockEmailAuthService] Failed to save session: {ex.Message}");
            }

            OnAuthStateChanged?.Invoke(session);
            return new AuthResult
            {
                Success = true,
                Message = "Signed in successfully.",
                Session = session
            };
        }

        private static string GenerateNumericOtp(int length)
        {
            byte[] bytes = new byte[length];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(bytes);
            }
            var sb = new StringBuilder(length);
            for (int i = 0; i < length; i++)
            {
                sb.Append((bytes[i] % 10).ToString());
            }
            return sb.ToString();
        }

        private static string ComputeStableUserId(string email)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(email));
                var sb = new StringBuilder(16);
                for (int i = 0; i < 8; i++)
                {
                    sb.Append(hash[i].ToString("x2"));
                }
                return "usr_" + sb.ToString();
            }
        }
    }
}
