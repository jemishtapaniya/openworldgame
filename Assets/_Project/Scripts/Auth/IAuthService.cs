using System;
using System.Threading.Tasks;

namespace BusGame.Auth
{
    [Serializable]
    public class AuthSession
    {
        public string userId;
        public string email;
        public string accessToken;
        public long expiresAtUnix;

        public bool IsValid()
        {
            if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(email) || string.IsNullOrEmpty(accessToken))
                return false;
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            return expiresAtUnix > now;
        }
    }

    public class AuthResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }
        public AuthSession Session { get; set; }
        /// <summary>
        /// Populated only by local mock providers so QA/developers can test OTP without an email server.
        /// Production providers (Firebase/Supabase) leave this null.
        /// </summary>
        public string DebugOtpCode { get; set; }
    }

    /// <summary>
    /// Backend-agnostic email-only (passwordless) authentication interface.
    /// Swap MockEmailAuthService with FirebaseAuthService or SupabaseAuthService via ServiceLocator.
    /// </summary>
    public interface IAuthService
    {
        AuthSession CurrentSession { get; }
        bool IsAuthenticated { get; }

        event Action<AuthSession> OnAuthStateChanged;

        /// <summary>
        /// Restores a previously saved session from secure/local storage if still valid.
        /// </summary>
        Task<AuthSession> RestoreSessionAsync();

        /// <summary>
        /// Sends a 6-digit OTP (or magic link) to the specified email address.
        /// </summary>
        Task<AuthResult> SendOtpAsync(string email);

        /// <summary>
        /// Verifies the OTP entered by the user and establishes a persistent session.
        /// </summary>
        Task<AuthResult> VerifyOtpAsync(string email, string otpCode);

        /// <summary>
        /// Verifies a deep-link magic token and establishes a persistent session.
        /// </summary>
        Task<AuthResult> VerifyMagicLinkAsync(string magicToken);

        /// <summary>
        /// Clears the active session from memory and disk.
        /// </summary>
        Task SignOutAsync();
    }
}
