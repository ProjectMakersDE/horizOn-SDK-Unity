using System;
using System.Collections.Generic;
using System.Globalization;
using PM.horizOn.Cloud.Manager;
using PM.horizOn.Cloud.Objects.Network.Responses;
using UnityEngine;
namespace PM.horizOn.Cloud.Helper
{
    /// <summary>
    /// Leaderboard periods and rank rewards (TASK-1168). Optional objects stay null when the server
    /// leaves them out (JsonUtility would create empty ones), integers are read from their original
    /// lexemes and reward amounts must be safe integers.
    /// </summary>
    internal static class LeaderboardJson
    {
        public static AppLeaderboardTopResponse Top(string json)
        {
            var result = JsonUtility.FromJson<AppLeaderboardTopResponse>(json);
            result.period = OptionalRange(JsonFragments.Object(json), "period");
            return result;
        }
        public static AppLeaderboardAroundResponse Around(string json)
        {
            var result = JsonUtility.FromJson<AppLeaderboardAroundResponse>(json);
            result.period = OptionalRange(JsonFragments.Object(json), "period");
            return result;
        }
        public static AppUserRankResponse Rank(string json)
        {
            var result = JsonUtility.FromJson<AppUserRankResponse>(json);
            result.period = OptionalRange(JsonFragments.Object(json), "period");
            return result;
        }
        public static LeaderboardListResponseV2 Boards(string json)
        {
            var root = JsonFragments.Object(json);
            var result = JsonUtility.FromJson<LeaderboardListResponseV2>(json);
            if (result.boards == null || !root.TryGetValue("boards", out var rawBoards) || rawBoards == "null") return result;
            var boards = JsonFragments.Array(rawBoards);
            if (boards.Count != result.boards.Length) throw new FormatException("Leaderboard list invalid");
            for (int i = 0; i < boards.Count; i++)
            {
                var fields = JsonFragments.Object(boards[i]);
                var board = result.boards[i];
                if (string.IsNullOrEmpty(board.scoreMode)) board.scoreMode = "BEST";
                if (!fields.TryGetValue("previousResult", out var previous) || previous == "null") board.previousResult = null;
                board.period = fields.TryGetValue("period", out var raw) && raw != "null" ? Schedule(raw) : null;
            }
            return result;
        }
        public static LeaderboardPeriodInfo Schedule(string json)
        {
            var fields = JsonFragments.Object(json);
            return new LeaderboardPeriodInfo
            {
                type = OptionalString(fields, "type"),
                weekday = OptionalInt(fields, "weekday", 1, 7),
                monthDay = OptionalInt(fields, "monthDay", 0, 28),
                hour = OptionalInt(fields, "hour", 0, 23),
                current = OptionalRange(fields, "current"),
                previous = OptionalRange(fields, "previous"),
                rewards = OptionalTiers(fields, "rewards"),
                previousRewards = OptionalTiers(fields, "previousRewards"),
                nextRewards = OptionalTiers(fields, "nextRewards"),
                tieRule = OptionalString(fields, "tieRule")
            };
        }
        public static LeaderboardRewardStatus RewardStatus(string json)
        {
            var fields = JsonFragments.Object(json);
            string status = OptionalString(fields, "status");
            if (status == null) throw new FormatException("Leaderboard reward status missing");
            return new LeaderboardRewardStatus
            {
                status = status,
                period = OptionalRange(fields, "period"),
                rank = fields.TryGetValue("rank", out var rank) && rank != "null" ? Number(rank, 1, PlayerValuesManager.MaxSafeInteger) : 0,
                values = fields.TryGetValue("values", out var values) && values != "null" ? Amounts(values) : Array.Empty<PlayerValueAmount>(),
                finalAt = OptionalString(fields, "finalAt"),
                claimableUntil = OptionalString(fields, "claimableUntil"),
                claimedAt = OptionalString(fields, "claimedAt")
            };
        }
        public static LeaderboardRewardClaimResponse Claim(string json)
        {
            var fields = JsonFragments.Object(json);
            if (!fields.TryGetValue("reward", out var reward) || reward == "null") throw new FormatException("Leaderboard reward claim status missing");
            if (!fields.TryGetValue("alreadyClaimed", out var already) || (already != "true" && already != "false")) throw new FormatException("Leaderboard reward claim flag invalid");
            if (!fields.TryGetValue("playerValues", out var values) || values == "null") throw new FormatException("Leaderboard reward claim value snapshot missing");
            return new LeaderboardRewardClaimResponse
            {
                reward = RewardStatus(reward),
                alreadyClaimed = already == "true",
                playerValues = PlayerValuesJson.State(values)
            };
        }
        private static LeaderboardPeriodRange OptionalRange(Dictionary<string, string> fields, string name)
        {
            if (!fields.TryGetValue(name, out var raw) || raw == "null") return null;
            var range = JsonFragments.Object(raw);
            if (range.TryGetValue("standingsFinal", out var final) && final != "true" && final != "false" && final != "null") throw new FormatException("Leaderboard period flag invalid");
            return new LeaderboardPeriodRange
            {
                start = OptionalString(range, "start"),
                end = OptionalString(range, "end"),
                finalAt = OptionalString(range, "finalAt"),
                standingsFinal = final == "true"
            };
        }
        private static LeaderboardRewardTier[] OptionalTiers(Dictionary<string, string> fields, string name)
        {
            if (!fields.TryGetValue(name, out var raw) || raw == "null") return Array.Empty<LeaderboardRewardTier>();
            var items = JsonFragments.Array(raw);
            var tiers = new LeaderboardRewardTier[items.Count];
            for (int i = 0; i < items.Count; i++)
            {
                var tier = JsonFragments.Object(items[i]);
                if (!tier.ContainsKey("from") || !tier.ContainsKey("to")) throw new FormatException("Leaderboard reward tier invalid");
                tiers[i] = new LeaderboardRewardTier
                {
                    from = (int)Number(tier["from"], 1, int.MaxValue),
                    to = (int)Number(tier["to"], 1, int.MaxValue),
                    values = tier.TryGetValue("values", out var values) && values != "null" ? Amounts(values) : Array.Empty<PlayerValueAmount>()
                };
            }
            return tiers;
        }
        private static PlayerValueAmount[] Amounts(string raw)
        {
            var items = JsonFragments.Array(raw);
            var amounts = new PlayerValueAmount[items.Count];
            for (int i = 0; i < items.Count; i++)
            {
                var amount = JsonFragments.Object(items[i]);
                if (!amount.ContainsKey("key") || !amount.ContainsKey("amount")) throw new FormatException("Leaderboard reward value invalid");
                amounts[i] = new PlayerValueAmount
                {
                    key = JsonFragments.String(amount["key"]),
                    amount = Number(amount["amount"], -PlayerValuesManager.MaxSafeInteger, PlayerValuesManager.MaxSafeInteger)
                };
            }
            return amounts;
        }
        private static string OptionalString(Dictionary<string, string> fields, string name)
            => fields.TryGetValue(name, out var raw) && raw != "null" ? JsonFragments.String(raw) : null;
        private static int OptionalInt(Dictionary<string, string> fields, string name, int min, int max)
            => fields.TryGetValue(name, out var raw) && raw != "null" ? (int)Number(raw, min, max) : -1;
        private static long Number(string raw, long min, long max)
        {
            if (!long.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) || value < min || value > max)
                throw new FormatException("Leaderboard response contains an unsafe or non-integer number");
            return value;
        }
    }
}
