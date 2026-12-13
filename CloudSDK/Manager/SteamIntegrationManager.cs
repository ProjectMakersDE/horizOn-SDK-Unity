using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using PM.horizOn.Cloud.Base;
using PM.horizOn.Cloud.Core;
using PM.horizOn.Cloud.Helper;
using PM.horizOn.Cloud.Objects.Network.Responses;

namespace PM.horizOn.Cloud.Manager
{
    /// <summary>
    /// Steam friends who play this game. The game reads its Steam friend list with its own Steam library
    /// and passes the 17 digit Steam IDs. Steam sign in and linking are on <see cref="UserManager"/>.
    /// Named SteamIntegrationManager so it never clashes with the global <c>SteamManager</c> MonoBehaviour of
    /// Steamworks.NET's sample.
    /// </summary>
    public class SteamIntegrationManager : BaseManager<SteamIntegrationManager>
    {
        private const string MatchEndpoint = "/api/v1/app/steam/friends/match";
        private readonly SemaphoreSlim _requests = new SemaphoreSlim(1, 1);

        /// <summary>Code of the last failed call, null after a success.</summary>
        public string LastErrorCode { get; private set; }

        /// <summary>
        /// Match Steam friends against the players of this game, once per session. The server allows one call
        /// per user every 600 seconds (RATE_LIMITED with RetryAfterSeconds) and up to 2000 IDs (default limits).
        /// With auto friends on, the call also creates or accepts Steam friend requests. When the returned
        /// friendsRevision differs from the cached friends snapshot, the friends cache is reloaded.
        /// Failures: STEAM_NOT_LINKED, INVALID_REQUEST, SESSION_REQUIRED, RATE_LIMITED, NOT_SUPPORTED (simpleServer).
        /// </summary>
        /// <param name="steamIds">17 digit Steam IDs, duplicates are removed</param>
        public async Task<SteamFriendMatchResult> MatchSteamFriends(IEnumerable<string> steamIds)
        {
            var user = UserManager.Instance.CurrentUser;
            string token = HorizonApp.Network.GetSessionToken();
            if (user == null || !user.IsValid() || string.IsNullOrEmpty(token) || user.AccessToken != token)
                return Failure(SteamErrorCodes.SessionRequired);
            if (!TryCollect(steamIds, out var ids, out var ordered)) return Failure(SteamErrorCodes.InvalidRequest);

            // User and session generation are both taken before queueing: a call that waits behind another
            // one must not adopt a session that replaced the one it was made for.
            string userId = user.UserId;
            long generation = HorizonApp.Network.ContextGeneration;
            await _requests.WaitAsync();
            try
            {
                if (generation != HorizonApp.Network.ContextGeneration || UserManager.Instance.CurrentUser?.UserId != userId)
                    return Failure(SteamErrorCodes.SessionChanged);
                // One attempt: a lost answer of a committed match must not spend the next rate limit window.
                var response = await HorizonApp.Network.PostOnceAsync<SteamFriendMatchResponse>(
                    MatchEndpoint, new MatchRequest { userId = userId, steamIds = ordered.ToArray() }, true);
                if (generation != HorizonApp.Network.ContextGeneration) return Failure(SteamErrorCodes.SessionChanged);
                if (!response.IsSuccess)
                {
                    string code = SteamErrorCodes.ResolveMatch(response.StatusCode, response.ErrorCode);
                    int retryAfter = code == SteamErrorCodes.RateLimited
                        ? SteamErrorCodes.RetryAfter(response.ErrorBody, response.GetHeader("Retry-After")) : 0;
                    return Failure(code, response.Error, retryAfter);
                }
                var data = response.Data;
                if (data == null || data.matches == null || !OnlyRequested(data.matches, ids)) return Failure(SteamErrorCodes.InvalidResponse);

                await RefreshFriendsIfChanged(userId, data.friendsRevision);
                if (generation != HorizonApp.Network.ContextGeneration || UserManager.Instance.CurrentUser?.UserId != userId)
                    return Failure(SteamErrorCodes.SessionChanged);
                LastErrorCode = null;
                return new SteamFriendMatchResult { IsSuccess = true, Data = data };
            }
            finally { _requests.Release(); }
        }

        private static async Task RefreshFriendsIfChanged(string userId, long friendsRevision)
        {
            var cached = FriendsManager.Instance.CurrentFriends;
            if (cached == null || cached.revision == friendsRevision) return;
            var refreshed = await FriendsManager.Instance.GetFriends(userId);
            if (!refreshed.IsSuccess) HorizonApp.Log.Warning($"Friends refresh after Steam match failed: {refreshed.ErrorCode}");
        }

        private static bool TryCollect(IEnumerable<string> steamIds, out HashSet<string> ids, out List<string> ordered)
        {
            ids = new HashSet<string>(StringComparer.Ordinal);
            ordered = new List<string>();
            if (steamIds == null) return false;
            foreach (string id in steamIds)
            {
                if (!FriendsJson.IsSteamId(id)) return false;
                if (ids.Add(id)) ordered.Add(id);
            }
            return ordered.Count > 0;
        }

        private static bool OnlyRequested(SteamFriendMatch[] matches, HashSet<string> requested)
        {
            foreach (var match in matches)
                if (match == null || !requested.Contains(match.steamId)) return false;
            return true;
        }

        private SteamFriendMatchResult Failure(string code, string error = null, int retryAfterSeconds = 0)
        {
            LastErrorCode = code;
            HorizonApp.Log.Error($"Steam friend match failed: {code}");
            return new SteamFriendMatchResult { ErrorCode = code, Error = error ?? code, RetryAfterSeconds = retryAfterSeconds };
        }

        [Serializable] private sealed class MatchRequest { public string userId; public string[] steamIds; }
    }
}
