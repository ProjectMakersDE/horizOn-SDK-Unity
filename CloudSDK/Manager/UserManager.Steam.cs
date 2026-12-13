using System.Threading.Tasks;
using PM.horizOn.Cloud.Core;
using PM.horizOn.Cloud.Enums;
using PM.horizOn.Cloud.Objects.Network.Requests;
using PM.horizOn.Cloud.Objects.Network.Responses;

namespace PM.horizOn.Cloud.Manager
{
    /// <summary>
    /// Steam sign in and linking. The game creates the ticket with its own Steam library
    /// (<c>SteamUser.GetAuthTicketForWebApi(HorizonSteam.TicketIdentity)</c>) and passes its bytes as hex.
    /// Every call sends exactly one request: a ticket is never reused, so request a fresh one per call.
    /// </summary>
    public partial class UserManager
    {
        private const string SignInEndpoint = "/api/v1/app/user-management/signin";
        private const string LinkEndpoint = "/api/v1/app/user-management/link";
        private const int MaxSteamTicketLength = 4096;

        /// <summary>
        /// Sign in with a Steam Web API ticket. By default a missing user is created in the same call
        /// (<see cref="SteamAuthResult.Created"/>). Failures carry INVALID_STEAM_TICKET, STEAM_NOT_CONFIGURED,
        /// STEAM_NOT_OWNED, STEAM_UNAVAILABLE, USER_NOT_FOUND (createIfMissing false), NOT_SUPPORTED
        /// (simpleServer) or another server status. Events: UserSignInRequested, UserSignInSuccess, UserSignInFailed.
        /// </summary>
        /// <param name="ticketHex">Ticket bytes as hex, 1 to 4096 characters</param>
        /// <param name="displayName">Initial display name, used only when the user is created</param>
        /// <param name="createIfMissing">Create the user when no user owns this Steam ID</param>
        public async Task<SteamAuthResult> SignInSteam(string ticketHex, string displayName = null, bool createIfMissing = true)
        {
            if (!IsSteamTicket(ticketHex))
                return SteamFailure(EventKeys.UserSignInFailed, SteamErrorCodes.InvalidSteamTicket, "Steam sign in");

            var request = new SignInRequest
            {
                type = nameof(AuthType.STEAM),
                steamTicket = ticketHex,
                createIfMissing = createIfMissing,
                displayName = displayName
            };
            HorizonApp.Events.Publish(EventKeys.UserSignInRequested, request);

            var response = await HorizonApp.Network.PostOnceAsync<AuthResponse>(SignInEndpoint, request);
            AuthResponse data = response.Data;
            _lastAuthStatus = data?.authStatus ?? SteamErrorCodes.AuthStatusOf(response.ErrorBody);

            if (response.IsSuccess && data != null && data.authStatus == "AUTHENTICATED" && !string.IsNullOrEmpty(data.userId))
            {
                UpdateCurrentUser(data, null, nameof(AuthType.STEAM));
                CacheSession();

                HorizonApp.Log.Info($"User signed in with Steam: {data.userId} (created: {data.created})");
                HorizonApp.Events.Publish(EventKeys.UserSignInSuccess, _currentUser);

                return new SteamAuthResult { IsSuccess = true, Created = data.created, SteamId = data.steamId, UserId = data.userId };
            }

            string code = response.IsSuccess
                ? data?.authStatus ?? SteamErrorCodes.InvalidResponse
                : SteamErrorCodes.ResolveAuth(response.StatusCode, response.ErrorCode, response.ErrorBody);
            return SteamFailure(EventKeys.UserSignInFailed, code, "Steam sign in", response.Error);
        }

        /// <summary>
        /// Link Steam to the signed-in account with the same user ID. A guest becomes a Steam account,
        /// a non guest keeps its sign in method and gains Steam. Failures carry PROVIDER_ALREADY_SET,
        /// PROVIDER_ALREADY_LINKED, the Steam statuses of <see cref="SignInSteam"/>, SESSION_REQUIRED or
        /// NOT_SUPPORTED. Events: UserLinkRequested, UserLinkSuccess, UserLinkFailed.
        /// </summary>
        /// <param name="ticketHex">Fresh ticket bytes as hex, 1 to 4096 characters</param>
        public async Task<SteamAuthResult> LinkSteam(string ticketHex)
        {
            if (!IsSteamTicket(ticketHex))
                return SteamFailure(EventKeys.UserLinkFailed, SteamErrorCodes.InvalidSteamTicket, "Steam link");

            return await LinkAccountCore(new LinkAccountRequest
            {
                type = nameof(AuthType.STEAM),
                steamTicket = ticketHex
            }, true);
        }

        /// <summary>A ticket is 1 to 4096 hex characters, the server rule of the sign in request.</summary>
        internal static bool IsSteamTicket(string ticketHex)
        {
            if (string.IsNullOrEmpty(ticketHex) || ticketHex.Length > MaxSteamTicketLength) return false;
            foreach (char c in ticketHex)
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'))) return false;
            return true;
        }

        private static string NullIfEmpty(string value) => string.IsNullOrEmpty(value) ? null : value;

        private static SteamAuthResult SteamFailure(EventKeys failedEvent, string code, string action, string error = null)
        {
            HorizonApp.Log.Error($"{action} failed: {code}");
            HorizonApp.Events.Publish(failedEvent, code);
            return new SteamAuthResult { ErrorCode = code, Error = error ?? code };
        }
    }
}
