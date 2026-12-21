using System;
using System.Collections.Generic;
using PM.horizOn.Cloud.Enums;
using PM.horizOn.Cloud.Objects.Data;
using PM.horizOn.Cloud.Objects.Network.Requests;
using PM.horizOn.Cloud.Objects.Network.Responses;

namespace PM.horizOn.Cloud.Transport
{
    internal sealed class LeaderboardSubmitPlan
    {
        internal string Endpoint { get; }
        internal SubmitScoreRequest Request { get; }
        internal bool UseSessionToken => true;

        internal LeaderboardSubmitPlan(string endpoint, SubmitScoreRequest request)
        {
            Endpoint = endpoint;
            Request = request;
        }
    }

    /// <summary>
    /// POST /api/v1/app/leaderboards/{boardKey}/reward/claim for the signed-in player.
    /// </summary>
    internal sealed class LeaderboardRewardClaimPlan
    {
        internal string Endpoint { get; }
        internal LeaderboardRewardClaimRequest Request { get; }
        internal bool UseSessionToken => true;

        internal LeaderboardRewardClaimPlan(string endpoint, LeaderboardRewardClaimRequest request)
        {
            Endpoint = endpoint;
            Request = request;
        }
    }

    internal static class LeaderboardTransportContract
    {
        internal const string PreviousPeriodQuery = "period=previous";

        /// <summary>
        /// Endpoint of a top, rank or around read. <paramref name="query"/> holds the call's own
        /// parameters (without leading separator). <see cref="LeaderboardPeriod.Current"/> sends no
        /// period, so servers without periods see the request they know. The previous period exists
        /// only on board key paths: without a board key it fails with BOARD_KEY_REQUIRED (no request).
        /// </summary>
        internal static bool TryCreateReadEndpoint(
            string boardKey,
            string action,
            string query,
            LeaderboardPeriod period,
            out string endpoint,
            out string errorCode)
        {
            endpoint = null;
            errorCode = null;
            string normalizedBoardKey = NormalizeBoardKey(boardKey);
            if (period == LeaderboardPeriod.Previous && normalizedBoardKey == null)
            {
                errorCode = LeaderboardErrorCodes.BoardKeyRequired;
                return false;
            }

            string path = normalizedBoardKey == null
                ? $"/api/v1/app/leaderboard/{action}"
                : $"{BoardPath(normalizedBoardKey)}/{action}";
            string fullQuery = period == LeaderboardPeriod.Previous
                ? (string.IsNullOrEmpty(query) ? PreviousPeriodQuery : query + "&" + PreviousPeriodQuery)
                : query;
            endpoint = string.IsNullOrEmpty(fullQuery) ? path : path + "?" + fullQuery;
            return true;
        }

        /// <summary>
        /// GET endpoint of the reward status for the signed-in player. Needs a board key and the
        /// session the transport sends (otherwise BOARD_KEY_REQUIRED or SESSION_REQUIRED, no request).
        /// </summary>
        internal static bool TryCreateRewardStatusEndpoint(
            UserData user,
            string transportSessionToken,
            string boardKey,
            out string endpoint,
            out string errorCode,
            bool community = false)
        {
            endpoint = null;
            if (!TryCheckRewardCall(user, transportSessionToken, boardKey, out string normalizedBoardKey, out errorCode))
            {
                return false;
            }

            endpoint = $"{BoardPath(normalizedBoardKey)}/reward?userId={Uri.EscapeDataString(user.UserId)}" + (community ? "&community=true" : "");
            return true;
        }

        /// <summary>
        /// Claim plan for the signed-in player. The body carries only the user ID, never a rank or amounts.
        /// </summary>
        internal static bool TryCreateRewardClaimPlan(
            UserData user,
            string transportSessionToken,
            string boardKey,
            out LeaderboardRewardClaimPlan plan,
            out string errorCode,
            bool community = false)
        {
            plan = null;
            if (!TryCheckRewardCall(user, transportSessionToken, boardKey, out string normalizedBoardKey, out errorCode))
            {
                return false;
            }

            plan = new LeaderboardRewardClaimPlan(
                $"{BoardPath(normalizedBoardKey)}/reward/claim" + (community ? "?community=true" : ""),
                new LeaderboardRewardClaimRequest { userId = user.UserId });
            return true;
        }

        private static bool TryCheckRewardCall(
            UserData user,
            string transportSessionToken,
            string boardKey,
            out string normalizedBoardKey,
            out string errorCode)
        {
            normalizedBoardKey = NormalizeBoardKey(boardKey);
            errorCode = null;
            if (!HasMatchingSession(user, transportSessionToken))
            {
                errorCode = ValidatedActionsErrorCodes.SessionRequired;
                return false;
            }
            if (normalizedBoardKey == null)
            {
                errorCode = LeaderboardErrorCodes.BoardKeyRequired;
                return false;
            }
            return true;
        }

        private static bool HasMatchingSession(UserData user, string transportSessionToken)
        {
            return user != null && !string.IsNullOrEmpty(user.UserId) && !string.IsNullOrEmpty(user.AccessToken)
                && !string.IsNullOrEmpty(transportSessionToken)
                && string.Equals(user.AccessToken, transportSessionToken, StringComparison.Ordinal);
        }

        private static string NormalizeBoardKey(string boardKey)
        {
            return string.IsNullOrWhiteSpace(boardKey) ? null : boardKey.Trim();
        }

        private static string BoardPath(string normalizedBoardKey)
        {
            return $"/api/v1/app/leaderboards/{Uri.EscapeDataString(normalizedBoardKey)}";
        }

        internal static bool TryCreateSubmitPlan(
            UserData user,
            string transportSessionToken,
            long score,
            string boardKey,
            out LeaderboardSubmitPlan plan)
        {
            plan = null;
            if (user == null || string.IsNullOrEmpty(user.UserId) || string.IsNullOrEmpty(user.AccessToken))
            {
                return false;
            }
            if (string.IsNullOrEmpty(transportSessionToken) ||
                !string.Equals(user.AccessToken, transportSessionToken, StringComparison.Ordinal))
            {
                return false;
            }

            string normalizedBoardKey = string.IsNullOrWhiteSpace(boardKey) ? null : boardKey.Trim();
            string endpoint = normalizedBoardKey == null
                ? "/api/v1/app/leaderboard/submit"
                : $"/api/v1/app/leaderboards/{Uri.EscapeDataString(normalizedBoardKey)}/submit";
            plan = new LeaderboardSubmitPlan(
                endpoint,
                new SubmitScoreRequest
                {
                    userId = user.UserId,
                    score = score,
                    leaderboardKey = normalizedBoardKey
                });
            return true;
        }
    }

    internal static class HorizonRequestHeaders
    {
        internal static IReadOnlyDictionary<string, string> Create(
            string projectKey,
            string sessionToken,
            bool useSessionToken)
        {
            var headers = new Dictionary<string, string>
            {
                ["X-API-Key"] = projectKey ?? string.Empty
            };
            if (useSessionToken && !string.IsNullOrEmpty(sessionToken))
            {
                headers["Authorization"] = $"Bearer {sessionToken}";
            }
            return headers;
        }
    }
}
