using System;

namespace PM.horizOn.Cloud.Objects.Network.Responses
{
    /// <summary>
    /// Simple leaderboard entry.
    /// </summary>
    [Serializable]
    public class SimpleLeaderboardEntry
    {
        public long position;
        public string username;
        public long score;

        /// <summary>
        /// Visible profile of the player (avatar, frame, badges). Never null; check
        /// <see cref="HorizonPlayerProfile.HasAvatar"/> and treat unknown IDs as "not set".
        /// </summary>
        public HorizonPlayerProfile profile = new HorizonPlayerProfile();
    }

    /// <summary>
    /// Response object for submitting a score.
    /// </summary>
    [Serializable]
    public class SubmitScoreResponse
    {
        // API returns empty body on success (200 OK)
    }

    /// <summary>
    /// Response containing top leaderboard entries.
    /// </summary>
    [Serializable]
    public class AppLeaderboardTopResponse
    {
        public SimpleLeaderboardEntry[] entries;

        /// <summary>
        /// Scoring period these standings belong to (TASK-1168). Null for a board that never had a
        /// schedule and on servers without periods.
        /// </summary>
        public LeaderboardPeriodRange period;
    }

    /// <summary>
    /// Response containing user rank information.
    /// </summary>
    [Serializable]
    public class AppUserRankResponse
    {
        public long position;
        public string username;
        public long score;

        /// <summary>
        /// Visible profile of the player (avatar, frame, badges). Never null; check
        /// <see cref="HorizonPlayerProfile.HasAvatar"/> and treat unknown IDs as "not set".
        /// </summary>
        public HorizonPlayerProfile profile = new HorizonPlayerProfile();

        /// <summary>
        /// Scoring period these standings belong to (TASK-1168). Null for a board that never had a
        /// schedule and on servers without periods.
        /// </summary>
        public LeaderboardPeriodRange period;
    }

    /// <summary>
    /// Response containing leaderboard entries around user.
    /// </summary>
    [Serializable]
    public class AppLeaderboardAroundResponse
    {
        public SimpleLeaderboardEntry[] entries;

        /// <summary>
        /// Scoring period these standings belong to (TASK-1168). Null for a board that never had a
        /// schedule and on servers without periods.
        /// </summary>
        public LeaderboardPeriodRange period;
    }

    /// <summary>
    /// Leaderboard board metadata for multi-board leaderboards.
    /// </summary>
    [Serializable]
    public class LeaderboardBoardResponse
    {
        public string id;
        public string apiKeyId;
        public string key;
        public string name;
        public string sortOrder;
        public bool isActive;
        public long scoreCount;

        /// <summary>
        /// True when the board only accepts validated runs (<c>ValidatedActionsManager.SubmitValidated</c>).
        /// A plain <c>SubmitScore</c> to it fails with <c>VALIDATED_SUBMIT_REQUIRED</c>.
        /// </summary>
        public bool validatedOnly;

        /// <summary>
        /// How validated runs count (TASK-1206): <c>BEST</c> keeps the best score, <c>SUM</c> adds every
        /// accepted score of the period. Null on servers without score modes, which means BEST.
        /// </summary>
        public string scoreMode;

        /// <summary>True when the board adds scores (<c>scoreMode</c> is SUM).</summary>
        public bool IsSumMode => scoreMode == LeaderboardScoreModes.Sum;

        public string createdAt;
        public string updatedAt;

        /// <summary>
        /// Scoring schedule, current and previous period and reward tiers (TASK-1168).
        /// Null when the board never had a schedule.
        /// </summary>
        public LeaderboardPeriodInfo period;
    }

    /// <summary>
    /// Response containing available leaderboard boards.
    /// </summary>
    [Serializable]
    public class LeaderboardListResponseV2
    {
        public LeaderboardBoardResponse[] boards;
        public long totalElements;
    }

    /// <summary>
    /// Start and end of a scoring period as ISO-8601 UTC instants (TASK-1168).
    /// A null <see cref="start"/> means since the schedule began, a null <see cref="end"/> no end.
    /// </summary>
    [Serializable]
    public class LeaderboardPeriodRange
    {
        public string start;
        public string end;

        /// <summary>When the standings of this period become final (previous period and rewards only, else null).</summary>
        public string finalAt;

        /// <summary>True once the standings of this period are final (previous period and rewards only).</summary>
        public bool standingsFinal;
    }

    /// <summary>
    /// Scoring schedule of a board as listed by <c>ListBoards</c> (TASK-1168).
    /// </summary>
    [Serializable]
    public class LeaderboardPeriodInfo
    {
        /// <summary><c>CONTINUOUS</c>, <c>WEEKLY</c> or <c>MONTHLY</c>.</summary>
        public string type;

        /// <summary>Weekday the period rolls over, 1 (Monday) to 7, or -1 when not set.</summary>
        public int weekday = -1;

        /// <summary>Day of month the period rolls over, 1 to 28, 0 for the last day, or -1 when not set.</summary>
        public int monthDay = -1;

        /// <summary>Hour (UTC) the period rolls over, 0 to 23, or -1 when not set.</summary>
        public int hour = -1;

        /// <summary>The running period, or null.</summary>
        public LeaderboardPeriodRange current;

        /// <summary>The period that ended last, or null. <c>standingsFinal</c> says whether its rewards can be claimed.</summary>
        public LeaderboardPeriodRange previous;

        /// <summary>Reward tiers of the running period. Never null.</summary>
        public LeaderboardRewardTier[] rewards = Array.Empty<LeaderboardRewardTier>();

        /// <summary>Reward tiers the previous period pays out. Never null.</summary>
        public LeaderboardRewardTier[] previousRewards = Array.Empty<LeaderboardRewardTier>();

        /// <summary>Reward tiers that apply from the next period on. Never null.</summary>
        public LeaderboardRewardTier[] nextRewards = Array.Empty<LeaderboardRewardTier>();

        /// <summary>How equal scores rank: <c>SHARED_RANK</c> (1, 1, 3).</summary>
        public string tieRule;
    }

    /// <summary>
    /// Player values paid to the ranks <see cref="from"/> to <see cref="to"/> (both inclusive).
    /// </summary>
    [Serializable]
    public class LeaderboardRewardTier
    {
        public int from;
        public int to;
        public PlayerValueAmount[] values = Array.Empty<PlayerValueAmount>();
    }

    /// <summary>
    /// Values of <see cref="LeaderboardBoardResponse.scoreMode"/> (TASK-1206).
    /// </summary>
    public static class LeaderboardScoreModes
    {
        /// <summary>The player's best score counts (default).</summary>
        public const string Best = "BEST";

        /// <summary>Every accepted validated score of the period is added.</summary>
        public const string Sum = "SUM";
    }

    /// <summary>
    /// Values of <see cref="LeaderboardRewardStatus.basis"/> (TASK-1206).
    /// </summary>
    public static class LeaderboardRewardBases
    {
        /// <summary>The reward comes from the rank tiers only.</summary>
        public const string Rank = "RANK";

        /// <summary>The reward comes from the score tiers only.</summary>
        public const string Score = "SCORE";

        /// <summary>Rank and score tier rewards were added into one reward.</summary>
        public const string Both = "BOTH";
    }

    /// <summary>
    /// Values of <see cref="LeaderboardRewardStatus.status"/>.
    /// </summary>
    public static class LeaderboardRewardStatuses
    {
        /// <summary>No reward: no previous period, no tier for the rank, or the claim window has passed.</summary>
        public const string None = "NONE";

        /// <summary>The player has a rank, but the standings are not final yet (see <c>finalAt</c>).</summary>
        public const string Pending = "PENDING";

        /// <summary>Ready to claim until <c>claimableUntil</c>.</summary>
        public const string Available = "AVAILABLE";

        /// <summary>Already claimed at <c>claimedAt</c>.</summary>
        public const string Claimed = "CLAIMED";
    }

    /// <summary>
    /// Rank reward of the previous period for the signed-in player (TASK-1168).
    /// </summary>
    [Serializable]
    public class LeaderboardRewardStatus
    {
        /// <summary>One of <see cref="LeaderboardRewardStatuses"/>.</summary>
        public string status;

        /// <summary>The previous period the reward belongs to, or null.</summary>
        public LeaderboardPeriodRange period;

        /// <summary>The player's final rank in that period, or 0 when unknown.</summary>
        public long rank;

        /// <summary>Player values the rank earns. Never null.</summary>
        public PlayerValueAmount[] values = Array.Empty<PlayerValueAmount>();

        /// <summary>PENDING: when the standings become final.</summary>
        public string finalAt;

        /// <summary>AVAILABLE: last moment to claim (the end of the following period).</summary>
        public string claimableUntil;

        /// <summary>CLAIMED: when the reward was claimed.</summary>
        public string claimedAt;

        /// <summary>
        /// What the reward is based on (TASK-1206): one of <see cref="LeaderboardRewardBases"/>. Null on
        /// servers without score tiers and when there is no reward.
        /// </summary>
        public string basis;

        /// <summary>
        /// Index of the highest score tier the player reached (TASK-1206), or -1 when no score tier
        /// applies (JSON null or absent).
        /// </summary>
        public int scoreTier = -1;

        public bool IsAvailable => status == LeaderboardRewardStatuses.Available;
    }

    /// <summary>
    /// Answer of a rank reward claim. A repeat claim answers <see cref="alreadyClaimed"/> true and credits nothing.
    /// </summary>
    [Serializable]
    public class LeaderboardRewardClaimResponse
    {
        public LeaderboardRewardStatus reward;
        public bool alreadyClaimed;

        /// <summary>The player's balances after the claim (also adopted by <c>PlayerValuesManager.CurrentState</c>).</summary>
        public PlayerValuesState playerValues;

        /// <summary>
        /// True when <c>PlayerValuesManager.CurrentState</c> adopted <see cref="playerValues"/>. False when
        /// the local player values changed while the claim was in flight (other user, newer state): the
        /// reward is still credited, reload the player values. Set by the SDK, not sent by the server.
        /// </summary>
        [System.NonSerialized] public bool playerValuesApplied;
    }

    public class LeaderboardRewardResult
    {
        public bool IsSuccess { get; internal set; }
        public LeaderboardRewardStatus Data { get; internal set; }
        public string ErrorCode { get; internal set; }
        public string Error { get; internal set; }
    }

    public class LeaderboardRewardClaimResult
    {
        public bool IsSuccess { get; internal set; }
        public LeaderboardRewardClaimResponse Data { get; internal set; }
        public string ErrorCode { get; internal set; }
        public string Error { get; internal set; }
    }

    /// <summary>
    /// Stable error codes of leaderboard periods and rank rewards (TASK-1168). Read them from
    /// <c>LeaderboardManager.Instance.LastErrorCode</c> or the result's <c>ErrorCode</c>.
    /// </summary>
    public static class LeaderboardErrorCodes
    {
        /// <summary><c>period=previous</c> on a board without a previous period (404).</summary>
        public const string NoPreviousPeriod = "NO_PREVIOUS_PERIOD";

        /// <summary>Claim without a reward for the player in the previous period (404). Final.</summary>
        public const string NoReward = "NO_REWARD";

        /// <summary>Claim before the standings are final (409). Try again after <c>finalAt</c>.</summary>
        public const string RewardNotFinal = "REWARD_NOT_FINAL";

        /// <summary>A parallel claim of the same reward (409). Retrying is safe.</summary>
        public const string RewardConflict = "REWARD_CONFLICT";

        /// <summary>A validated run whose period standings are already final (409). Not retried.</summary>
        public const string PeriodClosed = "PERIOD_CLOSED";

        /// <summary>Local: a previous period or reward call without a board key (no request was sent).</summary>
        public const string BoardKeyRequired = "BOARD_KEY_REQUIRED";
    }
}
