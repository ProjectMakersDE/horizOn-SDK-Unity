using System;
using System.Globalization;
using PM.horizOn.Cloud.Helper;

namespace PM.horizOn.Cloud.Objects.Network.Responses
{
    /// <summary>One Steam friend who plays this game, as returned by <c>MatchSteamFriends</c>.</summary>
    [Serializable] public class SteamFriendMatch
    {
        /// <summary>17 digit Steam ID from the request.</summary>
        public string steamId;
        /// <summary>horizOn user ID of that player.</summary>
        public string userId;
        /// <summary>Public name and profile, same projection as Friends.</summary>
        public FriendDisplay display;
        /// <summary>FRIEND, REQUEST_SENT, INCOMING, LIMIT_REACHED, BLOCKED_OR_UNAVAILABLE or NONE.</summary>
        public string state;
    }

    [Serializable] public class SteamFriendMatchResponse
    {
        public SteamFriendMatch[] matches = Array.Empty<SteamFriendMatch>();
        /// <summary>True when the API key creates and accepts Steam friend requests automatically.</summary>
        public bool autoFriends;
        /// <summary>Friends revision after this call. The SDK reloads its friends cache when it changed.</summary>
        public long friendsRevision;
    }

    /// <summary>Result of <c>UserManager.SignInSteam</c> and <c>UserManager.LinkSteam</c>.</summary>
    public class SteamAuthResult
    {
        public bool IsSuccess { get; internal set; }
        /// <summary>Sign in only: true when this call created the user.</summary>
        public bool Created { get; internal set; }
        /// <summary>The verified 17 digit Steam ID of the user.</summary>
        public string SteamId { get; internal set; }
        /// <summary>horizOn user ID of the signed in or linked user.</summary>
        public string UserId { get; internal set; }
        /// <summary>One of <see cref="SteamErrorCodes"/> or another server <c>authStatus</c>. Null on success.</summary>
        public string ErrorCode { get; internal set; }
        public string Error { get; internal set; }
    }

    /// <summary>Result of <c>SteamIntegrationManager.MatchSteamFriends</c>.</summary>
    public class SteamFriendMatchResult
    {
        public bool IsSuccess { get; internal set; }
        public SteamFriendMatchResponse Data { get; internal set; }
        public string ErrorCode { get; internal set; }
        public string Error { get; internal set; }
        /// <summary>Seconds until the next match is allowed when <see cref="ErrorCode"/> is RATE_LIMITED, else 0.</summary>
        public int RetryAfterSeconds { get; internal set; }
    }

    /// <summary>Status values of the Steam calls. Other server codes are passed through unchanged.</summary>
    public static class SteamErrorCodes
    {
        /// <summary>Valve rejected the ticket, or identity or App ID do not match. Also a malformed ticket.</summary>
        public const string InvalidSteamTicket = "INVALID_STEAM_TICKET";
        /// <summary>The API key has Steam disabled or no App ID or publisher key.</summary>
        public const string SteamNotConfigured = "STEAM_NOT_CONFIGURED";
        /// <summary>Require ownership is on and the Steam account does not own the app.</summary>
        public const string SteamNotOwned = "STEAM_NOT_OWNED";
        /// <summary>Valve did not answer in time. Nothing was created. Retry with a fresh ticket.</summary>
        public const string SteamUnavailable = "STEAM_UNAVAILABLE";
        /// <summary>Sign in with createIfMissing false and no user owns this Steam ID.</summary>
        public const string UserNotFound = "USER_NOT_FOUND";
        /// <summary>Link: the user already has this provider.</summary>
        public const string ProviderAlreadySet = "PROVIDER_ALREADY_SET";
        /// <summary>Link: another user of this API key owns this provider account.</summary>
        public const string ProviderAlreadyLinked = "PROVIDER_ALREADY_LINKED";
        /// <summary>Match: the signed in user has no Steam ID. Link Steam first.</summary>
        public const string SteamNotLinked = "STEAM_NOT_LINKED";
        /// <summary>Match: one call per interval (default 600 seconds). See RetryAfterSeconds.</summary>
        public const string RateLimited = "RATE_LIMITED";
        /// <summary>Match: empty list, too many or malformed Steam IDs.</summary>
        public const string InvalidRequest = "INVALID_REQUEST";
        /// <summary>No signed in user with a current session.</summary>
        public const string SessionRequired = "SESSION_REQUIRED";
        /// <summary>The session changed while the request was in flight. The result was dropped.</summary>
        public const string SessionChanged = "SESSION_CHANGED";
        /// <summary>The server has no Steam support, for example a self hosted simpleServer.</summary>
        public const string NotSupported = "NOT_SUPPORTED";
        /// <summary>No HTTP answer (connection error, timeout, not connected).</summary>
        public const string NetworkError = "NETWORK_ERROR";
        /// <summary>HTTP 2xx whose body could not be read.</summary>
        public const string InvalidResponse = "INVALID_RESPONSE";

        /// <summary>
        /// Status of a failed sign in or link. Order: the <c>authStatus</c> of the body, then
        /// NOT_SUPPORTED for a simpleServer, then the body <c>code</c>, then the HTTP status.
        /// The simpleServer answers every non ANONYMOUS sign in with 400 <c>BAD_REQUEST</c> and has no
        /// link route (404 <c>NOT_FOUND</c>), see horizOn-simpleServer
        /// src/UserManagement/UserManagementController.php and index.php, checked 2026-12-13.
        /// horizOn Cloud answers these endpoints with an <c>authStatus</c>, and its validation errors carry no code.
        /// </summary>
        public static string ResolveAuth(long httpStatus, string serverCode, string errorBody)
        {
            string authStatus = AuthStatusOf(errorBody);
            if (!string.IsNullOrEmpty(authStatus)) return authStatus;
            if (IsUnsupported(httpStatus, serverCode) || (httpStatus == 400 && serverCode == "BAD_REQUEST")) return NotSupported;
            return string.IsNullOrEmpty(serverCode) ? FromHttpStatus(httpStatus) : serverCode;
        }

        /// <summary>
        /// Code of a failed friend match: NOT_SUPPORTED when the route does not exist (404 without a code
        /// or with the simpleServer's generic NOT_FOUND), else the body <c>code</c>, else the HTTP status.
        /// </summary>
        public static string ResolveMatch(long httpStatus, string serverCode)
        {
            if (IsUnsupported(httpStatus, serverCode)) return NotSupported;
            return string.IsNullOrEmpty(serverCode) ? FromHttpStatus(httpStatus) : serverCode;
        }

        /// <summary>Seconds from the body field <c>retryAfterSeconds</c>, else from the Retry-After header, else 0.</summary>
        public static int RetryAfter(string errorBody, string retryAfterHeader)
        {
            if (!TryParseSeconds(Field(errorBody, "retryAfterSeconds", false), out long seconds)
                && !TryParseSeconds(retryAfterHeader?.Trim(), out seconds)) return 0;
            return seconds > int.MaxValue ? int.MaxValue : (int)seconds;
        }

        /// <summary>The <c>authStatus</c> of a JSON error body, or null.</summary>
        internal static string AuthStatusOf(string errorBody) => Field(errorBody, "authStatus", true);

        /// <summary>The <c>error</c> text of a legacy 409 body <c>{"error":"..."}</c>, or null.</summary>
        internal static string ErrorTextOf(string errorBody)
        {
            string text = Field(errorBody, "error", true);
            return string.IsNullOrEmpty(text) ? null : text;
        }

        private static bool TryParseSeconds(string raw, out long seconds) =>
            long.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out seconds);

        private static bool IsUnsupported(long httpStatus, string serverCode) =>
            serverCode == NotSupported || httpStatus == 501 || (httpStatus == 404 && (string.IsNullOrEmpty(serverCode) || serverCode == "NOT_FOUND"));

        private static string FromHttpStatus(long httpStatus) =>
            httpStatus <= 0 ? NetworkError : httpStatus == 401 ? SessionRequired : httpStatus == 429 ? RateLimited
            : httpStatus == 503 ? SteamUnavailable : "HTTP_" + httpStatus.ToString(CultureInfo.InvariantCulture);

        private static string Field(string json, string name, bool isText)
        {
            if (string.IsNullOrEmpty(json) || !json.TrimStart().StartsWith("{", StringComparison.Ordinal)) return null;
            try
            {
                var fields = JsonFragments.Object(json);
                if (!fields.TryGetValue(name, out string raw) || raw == "null") return null;
                return isText ? JsonFragments.String(raw) : raw;
            }
            catch (FormatException) { return null; }
        }
    }
}
