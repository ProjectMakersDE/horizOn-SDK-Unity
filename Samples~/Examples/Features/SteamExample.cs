// Compiles only with the scripting define STEAMWORKS_NET (Project Settings > Player > Scripting Define
// Symbols) after Steamworks.NET is installed. The horizOn SDK itself has no Steamworks dependency.
#if STEAMWORKS_NET
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Steamworks;
using UnityEngine;

namespace PM.horizOn.Cloud.Examples.Features
{
    // Inside the namespace block, these usings win over the global SteamManager MonoBehaviour that
    // Steamworks.NET's sample adds to many projects.
    using PM.horizOn.Cloud.Core;
    using PM.horizOn.Cloud.Manager;

    /// <summary>
    /// Minimal example: Steam Link with Steamworks.NET.
    ///
    /// What it does: signs in with a Steam Web API ticket (creates the player on first start), matches the
    /// Steam friends who play, unlocks an achievement and sets its Steam twin, then backfills all unlocked
    /// achievements to Steam.
    /// Setup: configure Steam on the API key in the horizOn dashboard (App ID, publisher key), install
    /// Steamworks.NET, add the define STEAMWORKS_NET, initialize Steamworks in your game (for example with
    /// Steamworks.NET's SteamManager, which also pumps SteamAPI.RunCallbacks) and attach this script.
    /// Facepunch.Steamworks works the same way: <c>await SteamUser.GetAuthTicketForWebApi("horizon")</c>
    /// returns the ticket bytes, <c>SteamFriends.GetFriends()</c> the friends.
    /// Expected Debug.Log output: the Steam sign in, the matched friends and the Steam names that were set.
    ///
    /// Reference: docs/wiki/sdks/features/auth.md
    /// </summary>
    public class SteamExample : MonoBehaviour
    {
        [SerializeField] private string achievementKey = "first_win";

        private async void Start()
        {
            try
            {
                HorizonApp.Initialize();
                if (!await new HorizonServer().Connect())
                {
                    Debug.LogError("[SteamExample] Could not connect to horizOn");
                    return;
                }

                // 1. Login: a fresh ticket for every call, created for the identity "horizon".
                string ticketHex = await SteamTickets.GetWebApiTicketHex(HorizonSteam.TicketIdentity);
                var login = await UserManager.Instance.SignInSteam(ticketHex, SteamFriends.GetPersonaName());
                if (!login.IsSuccess)
                {
                    // INVALID_STEAM_TICKET, STEAM_NOT_CONFIGURED, STEAM_NOT_OWNED, STEAM_UNAVAILABLE, NOT_SUPPORTED, ...
                    Debug.LogError($"[SteamExample] Steam sign in failed: {login.ErrorCode}");
                    return;
                }
                Debug.Log($"[SteamExample] Signed in {login.UserId} (Steam {login.SteamId}, created: {login.Created})");
                string userId = UserManager.Instance.CurrentUser.UserId;

                // An existing guest or email player links Steam instead of signing in:
                // var linked = await UserManager.Instance.LinkSteam(await SteamTickets.GetWebApiTicketHex(HorizonSteam.TicketIdentity));

                // 2. Friends, once per session (the server allows one match every 10 minutes).
                var matches = await SteamManager.Instance.MatchSteamFriends(SteamFriendList.Immediate());
                if (matches.IsSuccess)
                    foreach (var match in matches.Data.matches)
                        Debug.Log($"[SteamExample] Steam friend {match.display?.name} plays: {match.state}");
                else
                    Debug.LogWarning($"[SteamExample] Friend match: {matches.ErrorCode} (retry after {matches.RetryAfterSeconds} s)");

                // 3. Achievements: horizOn unlocks, the game sets the Steam achievement.
                var unlock = await AchievementsManager.Instance.Unlock(userId, achievementKey);
                foreach (var name in unlock.NewlyUnlockedSteamApiNames)
                {
                    SteamUserStats.SetAchievement(name);
                    Debug.Log($"[SteamExample] Set Steam achievement {name}");
                }
                SteamUserStats.StoreStats();

                // 4. Backfill after linking Steam to an older account: every unlocked achievement with a Steam name.
                var state = await AchievementsManager.Instance.GetAchievements(userId);
                if (state.IsSuccess)
                {
                    foreach (var name in AchievementsManager.Instance.GetUnlockedSteamApiNames())
                        SteamUserStats.SetAchievement(name);
                    SteamUserStats.StoreStats();
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[SteamExample] Unexpected error: {e.Message}");
            }
        }
    }

    /// <summary>Example helper, not part of the SDK: a Web API ticket as hex.</summary>
    public static class SteamTickets
    {
        /// <summary>Requests a ticket and completes when Steam delivers it through the callback.</summary>
        public static Task<string> GetWebApiTicketHex(string identity)
        {
            var completion = new TaskCompletionSource<string>();
            HAuthTicket handle = HAuthTicket.Invalid;
            Callback<GetTicketForWebApiResponse_t> callback = null;
            // Callbacks run inside SteamAPI.RunCallbacks on the main thread, after the handle is assigned.
            callback = Callback<GetTicketForWebApiResponse_t>.Create(response =>
            {
                if (response.m_hAuthTicket != handle) return;
                callback.Dispose();
                if (response.m_eResult != EResult.k_EResultOK)
                    completion.TrySetException(new InvalidOperationException("Steam ticket failed: " + response.m_eResult));
                else
                    completion.TrySetResult(BitConverter.ToString(response.m_rgubTicket, 0, response.m_cubTicket).Replace("-", string.Empty));
            });
            handle = SteamUser.GetAuthTicketForWebApi(identity);
            return completion.Task;
        }
    }

    /// <summary>Example helper, not part of the SDK: the Steam IDs of the player's Steam friends.</summary>
    public static class SteamFriendList
    {
        /// <summary>Regular friends (k_EFriendFlagImmediate) as 17 digit strings.</summary>
        public static List<string> Immediate()
        {
            int count = SteamFriends.GetFriendCount(EFriendFlags.k_EFriendFlagImmediate);
            var ids = new List<string>(Math.Max(count, 0));
            for (int i = 0; i < count; i++)
                ids.Add(SteamFriends.GetFriendByIndex(i, EFriendFlags.k_EFriendFlagImmediate).m_SteamID.ToString(CultureInfo.InvariantCulture));
            return ids;
        }
    }
}
#endif
