using System;
using UnityEngine;
using PM.horizOn.Cloud.Core;
using PM.horizOn.Cloud.Enums;
using PM.horizOn.Cloud.Manager;
using PM.horizOn.Cloud.Objects.Network.Responses;

namespace PM.horizOn.Cloud.Examples.Features
{
    /// <summary>
    /// Minimal example: Leaderboards.
    ///
    /// What it does: connects, signs in anonymously, submits a score, then reads the
    /// top entries and the current player rank. With a scheduled board key set, it also reads
    /// the previous period's top entries and claims the player's rank reward when available.
    /// Setup: import the SDK, set your API key via Window > horizOn > Config Importer,
    /// then attach this script to an empty GameObject and press Play.
    /// Expected Debug.Log output: "Score submitted: <n>", a list of top entries,
    /// and "Your rank: <position>".
    ///
    /// Reference: docs/wiki/sdks/features/leaderboards.md
    /// </summary>
    public class LeaderboardExample : MonoBehaviour
    {
        [Tooltip("Optional key of a board with a weekly or monthly schedule (scoring periods and rank rewards).")]
        [SerializeField] private string periodBoardKey = "";

        private async void Start()
        {
            try
            {
                HorizonApp.Initialize();

                var server = new HorizonServer();
                if (!await server.Connect())
                {
                    Debug.LogError("[LeaderboardExample] Could not connect to horizOn");
                    return;
                }

                // Leaderboard calls require a signed in user.
                if (!await UserManager.Instance.SignUpAnonymous("Player1"))
                {
                    Debug.LogError("[LeaderboardExample] Anonymous sign up failed");
                    return;
                }

                long score = UnityEngine.Random.Range(100, 10000);
                bool submitted = await LeaderboardManager.Instance.SubmitScore(score);
                if (submitted)
                {
                    Debug.Log($"[LeaderboardExample] Score submitted: {score}");
                }

                var top = await LeaderboardManager.Instance.GetTop(5);
                if (top != null)
                {
                    foreach (var entry in top)
                    {
                        Debug.Log($"[LeaderboardExample] {entry.position}. {entry.username}: {entry.score}");
                    }
                }

                var rank = await LeaderboardManager.Instance.GetRank();
                if (rank != null)
                {
                    Debug.Log($"[LeaderboardExample] Your rank: {rank.position} (score {rank.score})");
                }

                if (!string.IsNullOrEmpty(periodBoardKey))
                {
                    await ShowPeriodsAndClaimReward(periodBoardKey);
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[LeaderboardExample] Unexpected error: {e.Message}");
            }
        }

        private static async System.Threading.Tasks.Task ShowPeriodsAndClaimReward(string boardKey)
        {
            var leaderboards = LeaderboardManager.Instance;

            var last = await leaderboards.GetTop(5, boardKey: boardKey, period: LeaderboardPeriod.Previous);
            if (last != null)
            {
                Debug.Log($"[LeaderboardExample] Previous period ({leaderboards.LastPeriod?.start} to {leaderboards.LastPeriod?.end}): {last.Count} entries");
            }
            else if (leaderboards.LastErrorCode == LeaderboardErrorCodes.NoPreviousPeriod)
            {
                Debug.Log("[LeaderboardExample] The board has no previous period yet");
            }

            await ClaimIfAvailable(leaderboards, boardKey, community: false);
            await ClaimIfAvailable(leaderboards, boardKey, community: true);
        }

        // Rank and contribution rewards are independent. A player outside the top list can still qualify.
        private static async System.Threading.Tasks.Task ClaimIfAvailable(LeaderboardManager leaderboards, string boardKey, bool community)
        {
            var reward = await leaderboards.GetReward(boardKey, community);
            if (!reward.IsSuccess)
            {
                Debug.LogWarning($"[LeaderboardExample] Reward status failed: {reward.ErrorCode}");
                return;
            }

            Debug.Log($"[LeaderboardExample] Reward status {reward.Data.status}, community {community}");
            if (!reward.Data.IsAvailable) return;

            // Only the board key is sent: the server derives rank and amounts. Safe to retry.
            var claim = await leaderboards.ClaimReward(boardKey, community);
            if (claim.IsSuccess)
            {
                foreach (var value in claim.Data.reward.values)
                {
                    Debug.Log($"[LeaderboardExample] Reward {value.key}: +{value.amount}{(claim.Data.alreadyClaimed ? " (already claimed)" : "")}");
                }
            }
            else
            {
                Debug.LogWarning($"[LeaderboardExample] Claim failed: {claim.ErrorCode}");
            }
        }
    }
}
