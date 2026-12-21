using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using PM.horizOn.Cloud.Base;
using PM.horizOn.Cloud.Core;
using PM.horizOn.Cloud.Enums;
using PM.horizOn.Cloud.Objects.Network.Requests;
using PM.horizOn.Cloud.Objects.Network.Responses;
using PM.horizOn.Cloud.Transport;

namespace PM.horizOn.Cloud.Manager
{
    /// <summary>
    /// Manager for leaderboard functionality.
    /// Supports score submission, ranking, leaderboard queries, scoring periods and rank rewards.
    /// </summary>
    public class LeaderboardManager : BaseManager<LeaderboardManager>
    {
        private Dictionary<string, List<SimpleLeaderboardEntry>> _leaderboardCache = new Dictionary<string, List<SimpleLeaderboardEntry>>();
        private Dictionary<string, LeaderboardPeriodRange> _periodCache = new Dictionary<string, LeaderboardPeriodRange>();

        /// <summary>
        /// Error code of the last failed leaderboard call: the server <c>code</c> (for example
        /// <c>VALIDATED_SUBMIT_REQUIRED</c> when the board only accepts validated runs, see
        /// <see cref="ValidatedActionsManager"/>, <c>PLAYER_BANNED</c> when the player is banned from the
        /// board, or one of <see cref="LeaderboardErrorCodes"/> for periods and rank rewards),
        /// <c>SESSION_REQUIRED</c> when no player is signed in,
        /// or an HTTP fallback code (see <see cref="ValidatedActionsErrorCodes.FromHttpStatus"/>).
        /// Null after a successful call.
        /// </summary>
        public string LastErrorCode { get; private set; }

        /// <summary>
        /// Scoring period of the standings returned by the last successful <see cref="GetTop"/>,
        /// <see cref="GetAround"/> or <see cref="GetRank"/> (TASK-1168). Null when the board has no schedule.
        /// </summary>
        public LeaderboardPeriodRange LastPeriod { get; private set; }

        private string BuildCacheKey(string boardKey, string action, int value, LeaderboardPeriod period)
        {
            var normalizedBoardKey = string.IsNullOrWhiteSpace(boardKey) ? "default" : boardKey.Trim();
            return $"{normalizedBoardKey}:{action}:{value}:{period}";
        }

        private string ReadErrorCode(long statusCode, string serverCode)
        {
            return !string.IsNullOrEmpty(serverCode) ? serverCode : ValidatedActionsErrorCodes.FromHttpStatus(statusCode);
        }

        /// <summary>
        /// Submit a score to a leaderboard.
        /// Score is only updated if it's higher than the previous best.
        /// </summary>
        /// <param name="score">Score value</param>
        /// <param name="metadata">Deprecated and ignored. The server never stored score metadata, so the
        /// SDK does not send it. Kept only for source compatibility; it will be removed in the next
        /// major version. Pass the board key as a named argument: <c>SubmitScore(score, boardKey: "weekly")</c>.</param>
        /// <param name="boardKey">Optional board key for multi-board leaderboards</param>
        /// <returns>True if submission succeeded, false otherwise (then <see cref="LastErrorCode"/> is set;
        /// <c>VALIDATED_SUBMIT_REQUIRED</c> means the board only accepts validated runs, <c>PLAYER_BANNED</c> that the
        /// player is banned from the board; neither is retried)</returns>
        public async Task<bool> SubmitScore(long score, string metadata = null, string boardKey = null)
        {
            if (!string.IsNullOrEmpty(metadata))
            {
                HorizonApp.Log.Warning("SubmitScore: the metadata parameter is deprecated and ignored, it is not sent to the server");
            }

            var user = PM.horizOn.Cloud.Manager.UserManager.Instance.CurrentUser;
            if (!LeaderboardTransportContract.TryCreateSubmitPlan(
                    user,
                    HorizonApp.Network.GetSessionToken(),
                    score,
                    boardKey,
                    out var plan))
            {
                LastErrorCode = ValidatedActionsErrorCodes.SessionRequired;
                HorizonApp.Log.Error("User must be signed in to submit score");
                return false;
            }

            var response = await HorizonApp.Network.PostAsync<SubmitScoreResponse>(
                plan.Endpoint,
                plan.Request,
                useSessionToken: plan.UseSessionToken
            );

            if (response.IsSuccess)
            {
                LastErrorCode = null;
                HorizonApp.Log.Info($"Score submitted: {score}");
                HorizonApp.Events.Publish(EventKeys.LeaderboardDataChanged, score);

                // Invalidate cache
                _leaderboardCache.Clear();
                _periodCache.Clear();

                return true;
            }
            else
            {
                LastErrorCode = !string.IsNullOrEmpty(response.ErrorCode)
                    ? response.ErrorCode
                    : ValidatedActionsErrorCodes.FromHttpStatus(response.StatusCode);
                if (LastErrorCode == ValidatedActionsErrorCodes.ValidatedSubmitRequired)
                {
                    HorizonApp.Log.Error("Score submission refused: this board only accepts validated runs (use ValidatedActionsManager.SubmitValidated)");
                }
                else if (LastErrorCode == ValidatedActionsErrorCodes.PlayerBanned)
                {
                    HorizonApp.Log.Error("Score submission refused: the player is banned from this leaderboard");
                }
                else
                {
                    HorizonApp.Log.Error($"Score submission failed ({LastErrorCode}): {response.Error}");
                }
                return false;
            }
        }

        /// <summary>
        /// Get top entries from the leaderboard.
        /// </summary>
        /// <param name="limit">Number of entries to retrieve (max 100)</param>
        /// <param name="useCache">Whether to use cached data if available</param>
        /// <param name="boardKey">Optional board key for multi-board leaderboards</param>
        /// <param name="period">Scoring period (TASK-1168). <see cref="LeaderboardPeriod.Previous"/> needs a board key;
        /// a board without a previous period fails with <c>NO_PREVIOUS_PERIOD</c>.</param>
        /// <returns>List of leaderboard entries, or null if failed (then <see cref="LastErrorCode"/> is set)</returns>
        public async Task<List<SimpleLeaderboardEntry>> GetTop(int limit = 10, bool useCache = true, string boardKey = null,
            LeaderboardPeriod period = LeaderboardPeriod.Current)
        {
            if (!PM.horizOn.Cloud.Manager.UserManager.Instance.IsSignedIn)
            {
                HorizonApp.Log.Error("User must be signed in to get leaderboard");
                return null;
            }

            if (limit > 100)
            {
                HorizonApp.Log.Warning("Limit capped at 100 entries");
                limit = 100;
            }

            string userId = PM.horizOn.Cloud.Manager.UserManager.Instance.CurrentUser.UserId;
            if (!LeaderboardTransportContract.TryCreateReadEndpoint(
                    boardKey, "top", $"userId={Uri.EscapeDataString(userId)}&limit={limit}", period,
                    out string endpoint, out string localError))
            {
                LastErrorCode = localError;
                HorizonApp.Log.Error("The previous period needs a board key");
                return null;
            }

            // Check cache
            string cacheKey = BuildCacheKey(boardKey, "top", limit, period);
            if (useCache && _leaderboardCache.ContainsKey(cacheKey))
            {
                HorizonApp.Events.Publish(EventKeys.CacheHit, cacheKey);
                LastPeriod = _periodCache.TryGetValue(cacheKey, out var cachedPeriod) ? cachedPeriod : null;
                return new List<SimpleLeaderboardEntry>(_leaderboardCache[cacheKey]);
            }

            var response = await HorizonApp.Network.GetAsync<AppLeaderboardTopResponse>(
                endpoint,
                useSessionToken: false
            );

            if (response.IsSuccess && response.Data != null && response.Data.entries != null)
            {
                var entries = new List<SimpleLeaderboardEntry>(response.Data.entries);

                // Cache the results
                _leaderboardCache[cacheKey] = entries;
                _periodCache[cacheKey] = response.Data.period;
                LastPeriod = response.Data.period;
                LastErrorCode = null;

                HorizonApp.Log.Info($"Loaded top {entries.Count} entries");
                HorizonApp.Events.Publish(EventKeys.LeaderboardDataLoaded, entries);

                return entries;
            }
            else
            {
                LastErrorCode = response.IsSuccess ? ValidatedActionsErrorCodes.InvalidResponse : ReadErrorCode(response.StatusCode, response.ErrorCode);
                HorizonApp.Log.Error($"Failed to get top leaderboard entries ({LastErrorCode}): {response.Error}");
                return null;
            }
        }

        /// <summary>
        /// Get the current user's rank in the leaderboard.
        /// </summary>
        /// <param name="boardKey">Optional board key for multi-board leaderboards</param>
        /// <param name="period">Scoring period (TASK-1168), see <see cref="GetTop"/>.</param>
        /// <returns>Rank response (with its <c>period</c>), or null if failed (then <see cref="LastErrorCode"/> is set)</returns>
        public async Task<AppUserRankResponse> GetRank(string boardKey = null, LeaderboardPeriod period = LeaderboardPeriod.Current)
        {
            if (!PM.horizOn.Cloud.Manager.UserManager.Instance.IsSignedIn)
            {
                HorizonApp.Log.Error("User must be signed in to get rank");
                return null;
            }

            string userId = PM.horizOn.Cloud.Manager.UserManager.Instance.CurrentUser.UserId;
            if (!LeaderboardTransportContract.TryCreateReadEndpoint(
                    boardKey, "rank", $"userId={Uri.EscapeDataString(userId)}", period,
                    out string endpoint, out string localError))
            {
                LastErrorCode = localError;
                HorizonApp.Log.Error("The previous period needs a board key");
                return null;
            }

            var response = await HorizonApp.Network.GetAsync<AppUserRankResponse>(
                endpoint,
                useSessionToken: false
            );

            if (response.IsSuccess && response.Data != null)
            {
                LastPeriod = response.Data.period;
                LastErrorCode = null;
                HorizonApp.Log.Info($"User rank: {response.Data.position} (Score: {response.Data.score})");
                return response.Data;
            }
            else
            {
                LastErrorCode = response.IsSuccess ? ValidatedActionsErrorCodes.InvalidResponse : ReadErrorCode(response.StatusCode, response.ErrorCode);
                HorizonApp.Log.Error($"Failed to get rank ({LastErrorCode}): {response.Error}");
                return null;
            }
        }

        /// <summary>
        /// Get leaderboard entries around the current user's position.
        /// </summary>
        /// <param name="range">Number of entries before and after the user (default 10)</param>
        /// <param name="useCache">Whether to use cached data if available</param>
        /// <param name="boardKey">Optional board key for multi-board leaderboards</param>
        /// <param name="period">Scoring period (TASK-1168), see <see cref="GetTop"/>.</param>
        /// <returns>List of leaderboard entries, or null if failed (then <see cref="LastErrorCode"/> is set)</returns>
        public async Task<List<SimpleLeaderboardEntry>> GetAround(int range = 10, bool useCache = true, string boardKey = null,
            LeaderboardPeriod period = LeaderboardPeriod.Current)
        {
            if (!PM.horizOn.Cloud.Manager.UserManager.Instance.IsSignedIn)
            {
                HorizonApp.Log.Error("User must be signed in to get leaderboard");
                return null;
            }

            string userId = PM.horizOn.Cloud.Manager.UserManager.Instance.CurrentUser.UserId;
            if (!LeaderboardTransportContract.TryCreateReadEndpoint(
                    boardKey, "around", $"userId={Uri.EscapeDataString(userId)}&range={range}", period,
                    out string endpoint, out string localError))
            {
                LastErrorCode = localError;
                HorizonApp.Log.Error("The previous period needs a board key");
                return null;
            }

            // Check cache
            string cacheKey = BuildCacheKey(boardKey, "around", range, period);
            if (useCache && _leaderboardCache.ContainsKey(cacheKey))
            {
                HorizonApp.Events.Publish(EventKeys.CacheHit, cacheKey);
                LastPeriod = _periodCache.TryGetValue(cacheKey, out var cachedPeriod) ? cachedPeriod : null;
                return new List<SimpleLeaderboardEntry>(_leaderboardCache[cacheKey]);
            }

            var response = await HorizonApp.Network.GetAsync<AppLeaderboardAroundResponse>(
                endpoint,
                useSessionToken: false
            );

            if (response.IsSuccess && response.Data != null && response.Data.entries != null)
            {
                var entries = new List<SimpleLeaderboardEntry>(response.Data.entries);

                // Cache the results
                _leaderboardCache[cacheKey] = entries;
                _periodCache[cacheKey] = response.Data.period;
                LastPeriod = response.Data.period;
                LastErrorCode = null;

                HorizonApp.Log.Info($"Loaded {entries.Count} entries around user");
                HorizonApp.Events.Publish(EventKeys.LeaderboardDataLoaded, entries);

                return entries;
            }
            else
            {
                LastErrorCode = response.IsSuccess ? ValidatedActionsErrorCodes.InvalidResponse : ReadErrorCode(response.StatusCode, response.ErrorCode);
                HorizonApp.Log.Error($"Failed to get leaderboard entries around user ({LastErrorCode}): {response.Error}");
                return null;
            }
        }

        /// <summary>
        /// List all active leaderboard boards for this app. A board with a scoring schedule carries
        /// its <c>period</c> (type, roll over, current and previous period, reward tiers).
        /// </summary>
        /// <returns>List of leaderboard boards, or null if failed</returns>
        public async Task<List<LeaderboardBoardResponse>> ListBoards()
        {
            var response = await HorizonApp.Network.GetAsync<LeaderboardListResponseV2>(
                "/api/v1/app/leaderboards",
                useSessionToken: false
            );

            if (response.IsSuccess && response.Data != null && response.Data.boards != null)
            {
                return new List<LeaderboardBoardResponse>(response.Data.boards);
            }

            HorizonApp.Log.Error($"Failed to list leaderboard boards: {response.Error}");
            return null;
        }

        /// <summary>
        /// Rank reward of the previous period for the signed-in player (TASK-1168).
        /// Check <see cref="LeaderboardRewardStatus.status"/>: only <c>AVAILABLE</c> can be claimed.
        /// </summary>
        /// <param name="boardKey">Board key (required)</param>
        public Task<LeaderboardRewardResult> GetReward(string boardKey) => GetReward(boardKey, false);

        /// <summary>Set community to true for the separate contributor bonus after a successful period.</summary>
        public async Task<LeaderboardRewardResult> GetReward(string boardKey, bool community)
        {
            var user = PM.horizOn.Cloud.Manager.UserManager.Instance.CurrentUser;
            if (!LeaderboardTransportContract.TryCreateRewardStatusEndpoint(
                    user, HorizonApp.Network.GetSessionToken(), boardKey, out string endpoint, out string localError, community))
            {
                LastErrorCode = localError;
                HorizonApp.Log.Error($"Leaderboard reward not requested ({localError})");
                return new LeaderboardRewardResult { ErrorCode = localError, Error = localError };
            }

            var response = await HorizonApp.Network.GetAsync<LeaderboardRewardStatus>(endpoint, useSessionToken: true);
            if (response.IsSuccess && response.Data != null)
            {
                LastErrorCode = null;
                return new LeaderboardRewardResult { IsSuccess = true, Data = response.Data };
            }

            LastErrorCode = response.IsSuccess ? ValidatedActionsErrorCodes.InvalidResponse : ReadErrorCode(response.StatusCode, response.ErrorCode);
            HorizonApp.Log.Error($"Failed to get leaderboard reward ({LastErrorCode}): {response.Error}");
            return new LeaderboardRewardResult { ErrorCode = LastErrorCode, Error = response.Error ?? LastErrorCode };
        }

        /// <summary>
        /// Claim the rank reward of the previous period for the signed-in player (TASK-1168). The
        /// server derives rank and amounts; only the player is sent. Safe to retry: a repeat claim
        /// answers <see cref="LeaderboardRewardClaimResponse.alreadyClaimed"/> and credits nothing.
        /// On success <see cref="PlayerValuesManager.CurrentState"/> holds the returned balances.
        /// Failure codes: <c>NO_REWARD</c>, <c>REWARD_NOT_FINAL</c>, <c>REWARD_CONFLICT</c> (retry is fine),
        /// <c>RATE_LIMITED</c> after the SDK's own 429 retries, <c>SESSION_REQUIRED</c>, <c>BOARD_KEY_REQUIRED</c>.
        /// </summary>
        /// <param name="boardKey">Board key (required)</param>
        public Task<LeaderboardRewardClaimResult> ClaimReward(string boardKey) => ClaimReward(boardKey, false);

        /// <summary>Set community to true for the separate contributor bonus after a successful period.</summary>
        public async Task<LeaderboardRewardClaimResult> ClaimReward(string boardKey, bool community)
        {
            var user = PM.horizOn.Cloud.Manager.UserManager.Instance.CurrentUser;
            if (!LeaderboardTransportContract.TryCreateRewardClaimPlan(
                    user, HorizonApp.Network.GetSessionToken(), boardKey, out var plan, out string localError, community))
            {
                LastErrorCode = localError;
                HorizonApp.Log.Error($"Leaderboard reward not claimed ({localError})");
                return new LeaderboardRewardClaimResult { ErrorCode = localError, Error = localError };
            }

            string userId = user.UserId;
            var values = PlayerValuesManager.Instance;
            long valuesEpoch = values.CacheEpoch;
            var response = await HorizonApp.Network.PostAsync<LeaderboardRewardClaimResponse>(
                plan.Endpoint,
                plan.Request,
                useSessionToken: plan.UseSessionToken
            );

            if (!response.IsSuccess)
            {
                LastErrorCode = ReadErrorCode(response.StatusCode, response.ErrorCode);
                HorizonApp.Log.Error($"Leaderboard reward claim failed ({LastErrorCode}): {response.Error}");
                return new LeaderboardRewardClaimResult { ErrorCode = LastErrorCode, Error = response.Error ?? LastErrorCode };
            }

            var data = response.Data;
            if (data == null || data.reward == null || data.playerValues == null)
            {
                LastErrorCode = ValidatedActionsErrorCodes.InvalidResponse;
                return new LeaderboardRewardClaimResult { ErrorCode = LastErrorCode, Error = LastErrorCode };
            }

            // The server credited the reward, so the claim is a success either way. Adopt the complete
            // balance snapshot like an Inbox claim; a session or cache change in flight wins, and then
            // playerValuesApplied tells the game to reload its player values.
            data.playerValuesApplied = values.CacheEpoch == valuesEpoch && values.AcceptServerState(userId, data.playerValues);
            if (data.playerValuesApplied)
                data.playerValues = values.CurrentState;
            else
                HorizonApp.Log.Warning("Leaderboard reward claimed, but the local player values were not updated (reload them)");
            LastErrorCode = null;
            HorizonApp.Log.Info(data.alreadyClaimed
                ? $"Leaderboard reward already claimed (rank {data.reward.rank})"
                : $"Leaderboard reward claimed (rank {data.reward.rank})");
            return new LeaderboardRewardClaimResult { IsSuccess = true, Data = data };
        }

        /// <summary>
        /// Clear the leaderboard cache.
        /// </summary>
        public void ClearCache()
        {
            _leaderboardCache.Clear();
            _periodCache.Clear();
            HorizonApp.Log.Info("Leaderboard cache cleared");
            HorizonApp.Events.Publish(EventKeys.CacheCleared, "Leaderboard");
        }
    }
}
