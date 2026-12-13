using PM.horizOn.Cloud.Core;
using PM.horizOn.Cloud.Enums;
using PM.horizOn.Cloud.Helper;
using PM.horizOn.Cloud.Manager;
using PM.horizOn.Cloud.Objects.Data;
using PM.horizOn.Cloud.Objects.Network.Requests;
using PM.horizOn.Cloud.Objects.Network.Responses;
using PM.horizOn.Cloud.Service;
using UnityEngine;

/// <summary>Steam Integration (TASK-1199): status mapping, ticket rule, match and achievement DTOs, sign in and link.</summary>
internal static class SteamContractTests
{
    private const string Ticket = "14000000A1B2c3d4";
    private const string UserId = "00000000-0000-4000-8000-000000001199";

    public static async Task Run()
    {
        StatusMapping();
        MatchAndAchievementJson();
        await SignInAndLink();
        Console.WriteLine("Steam sign in, link, status mapping, friend match and achievement Steam name contracts passed.");
    }

    private static void StatusMapping()
    {
        Check(SteamErrorCodes.ResolveAuth(401, null, "{\"authStatus\":\"INVALID_STEAM_TICKET\",\"message\":\"x\"}") == "INVALID_STEAM_TICKET", "authStatus of the body wins");
        Check(SteamErrorCodes.ResolveAuth(503, null, "{\"authStatus\":\"STEAM_UNAVAILABLE\"}") == "STEAM_UNAVAILABLE", "503 status kept");
        Check(SteamErrorCodes.ResolveAuth(409, null, "{\"authStatus\":\"PROVIDER_ALREADY_LINKED\"}") == "PROVIDER_ALREADY_LINKED", "link conflict status kept");
        // simpleServer answers, horizOn-simpleServer UserManagementController.php and index.php, checked 2026-12-13.
        Check(SteamErrorCodes.ResolveAuth(400, "BAD_REQUEST", "{\"error\":true,\"message\":\"Only ANONYMOUS signin is supported\",\"code\":\"BAD_REQUEST\"}") == "NOT_SUPPORTED", "simpleServer sign in");
        Check(SteamErrorCodes.ResolveAuth(404, "NOT_FOUND", "{\"error\":true,\"code\":\"NOT_FOUND\"}") == "NOT_SUPPORTED", "simpleServer has no link route");
        Check(SteamErrorCodes.ResolveAuth(501, "NOT_SUPPORTED", null) == "NOT_SUPPORTED", "explicit NOT_SUPPORTED passes through");
        Check(SteamErrorCodes.ResolveAuth(400, null, "{\"status\":400,\"error\":\"Validation Failed\"}") == "HTTP_400", "cloud validation error stays an HTTP code");
        Check(SteamErrorCodes.ResolveAuth(0, null, null) == "NETWORK_ERROR", "no answer");
        Check(SteamErrorCodes.ResolveMatch(404, null) == "NOT_SUPPORTED" && SteamErrorCodes.ResolveMatch(404, "NOT_FOUND") == "NOT_SUPPORTED", "missing match route");
        Check(SteamErrorCodes.ResolveMatch(400, "STEAM_NOT_LINKED") == "STEAM_NOT_LINKED" && SteamErrorCodes.ResolveMatch(429, "RATE_LIMITED") == "RATE_LIMITED", "match codes pass through");
        Check(SteamErrorCodes.RetryAfter("{\"code\":\"RATE_LIMITED\",\"retryAfterSeconds\":412}", "600") == 412, "retryAfterSeconds of the body");
        Check(SteamErrorCodes.RetryAfter(null, " 600 ") == 600 && SteamErrorCodes.RetryAfter("{}", null) == 0, "Retry-After header fallback");
        Check(UserManager.IsSteamTicket(Ticket) && UserManager.IsSteamTicket(new string('a', 4096)), "hex tickets up to 4096 chars");
        Check(!UserManager.IsSteamTicket(null) && !UserManager.IsSteamTicket("") && !UserManager.IsSteamTicket(new string('a', 4097)) && !UserManager.IsSteamTicket("14 00") && !UserManager.IsSteamTicket("xyz"), "malformed tickets refused");
        Check(HorizonSteam.TicketIdentity == "horizon", "ticket identity");
    }

    private static void MatchAndAchievementJson()
    {
        const string display = "{\"name\":\"Ana\",\"profile\":{\"avatarId\":\"a1\",\"frameId\":null,\"badges\":[]}}";
        string match = "{\"matches\":[{\"steamId\":\"76561198000000001\",\"userId\":\"" + UserId + "\",\"display\":" + display + ",\"state\":\"FRIEND\"}],\"autoFriends\":true,\"friendsRevision\":12}";
        var parsed = FriendsJson.SteamMatch(match);
        Check(parsed.matches.Length == 1 && parsed.matches[0].steamId == "76561198000000001" && parsed.matches[0].state == "FRIEND"
            && parsed.matches[0].display.name == "Ana" && parsed.matches[0].display.profile.frameId == null && parsed.autoFriends && parsed.friendsRevision == 12, "match parsed");
        foreach (string invalid in new[] { match.Replace("FRIEND", "BEST_FRIEND"), match.Replace("76561198000000001", "7656119800000001"), match.Replace("\"autoFriends\":true", "\"autoFriends\":1") })
        { bool refused = false; try { FriendsJson.SteamMatch(invalid); } catch (FormatException) { refused = true; } Check(refused, "invalid match refused"); }

        string definition = "{\"key\":\"first_win\",\"name\":\"First\",\"description\":\"\",\"imageUrl\":null,\"steamApiName\":\"ACH_WIN_ONE\",\"hidden\":false,\"active\":true,\"mode\":\"manual\",\"condition\":null,\"rewards\":{\"values\":[]}}";
        string plain = definition.Replace("\"steamApiName\":\"ACH_WIN_ONE\",", "").Replace("first_win", "plain");
        string complete = "{\"key\":\"first_win\",\"unlockedAt\":null,\"rewardState\":\"complete\",\"inboxEntryId\":null,\"pendingReward\":null}";
        string snapshot = "{\"userId\":\"" + UserId + "\",\"revision\":2,\"definitionVersion\":\"" + new string('b', 64) + "\",\"definitions\":[" + definition + "," + plain + "],\"progress\":[" + complete + "],\"limits\":{\"maxDefinitions\":20,\"maxLifetimeKeys\":500},\"serverTime\":\"2026-12-13T00:00:00Z\"}";
        var achievements = AchievementsJson.Snapshot(snapshot);
        Check(achievements.definitions[0].steamApiName == "ACH_WIN_ONE" && achievements.definitions[1].steamApiName == null, "steamApiName nullable");
        bool badName = false; try { AchievementsJson.Snapshot(snapshot.Replace("ACH_WIN_ONE", "ACH-WIN")); } catch (FormatException) { badName = true; }
        Check(badName, "steamApiName pattern enforced");

        string unlock = "{\"achievements\":" + snapshot + ",\"newlyUnlocked\":[\"first_win\"],\"newlyUnlockedSteamApiNames\":[\"ACH_WIN_ONE\"],\"replayed\":false,\"deliveryResults\":[]}";
        var unlocked = AchievementsJson.Clone(AchievementsJson.Unlock(unlock));
        Check(unlocked.newlyUnlocked[0] == "first_win" && unlocked.newlyUnlockedSteamApiNames.Length == 1 && unlocked.newlyUnlockedSteamApiNames[0] == "ACH_WIN_ONE", "Steam names next to unchanged keys");
        Check(AchievementsJson.Unlock(unlock.Replace(",\"newlyUnlockedSteamApiNames\":[\"ACH_WIN_ONE\"]", "")).newlyUnlockedSteamApiNames.Length == 0, "older server omits Steam names");
        bool tooMany = false; try { AchievementsJson.Unlock(unlock.Replace("[\"ACH_WIN_ONE\"]", "[\"ACH_WIN_ONE\",\"ACH_TWO\"]")); } catch (FormatException) { tooMany = true; }
        Check(tooMany, "no more Steam names than newly unlocked keys");
        Check(new AchievementUnlockResult().NewlyUnlockedSteamApiNames.Count == 0, "failed unlock exposes an empty list");
    }

    private static async Task SignInAndLink()
    {
        PlayerPrefs.DeleteAll();
        var transport = new NetworkService();
        HorizonApp.Network = transport;
        var manager = new UserManager();
        manager.Init();

        object sent = null;
        transport.Respond = (endpoint, request) =>
        {
            sent = request;
            return NetworkResponse<AuthResponse>.Success(new AuthResponse
            { userId = UserId, username = "Ana", accessToken = "steam-session", authStatus = "AUTHENTICATED", steamId = "76561198000000001", created = true });
        };
        var signIn = await manager.SignInSteam(Ticket, "Ana");
        var signInRequest = (SignInRequest)sent;
        Check(signIn.IsSuccess && signIn.Created && signIn.SteamId == "76561198000000001" && signIn.UserId == UserId, "sign in result");
        Check(signInRequest.type == "STEAM" && signInRequest.steamTicket == Ticket && signInRequest.createIfMissing == true && signInRequest.displayName == "Ana", "sign in request");
        Check(JsonHelper.ToJsonExcludeEmpty(new SignInRequest { type = "EMAIL", email = "a@b.c", password = "p" }).IndexOf("createIfMissing", StringComparison.Ordinal) < 0, "other types send no createIfMissing");
        Check(manager.CurrentUser.AuthType == "STEAM" && manager.CurrentUser.SteamId == "76561198000000001" && transport.SessionToken == "steam-session", "Steam user stored");

        int requests = transport.RequestCount;
        Check((await manager.SignInSteam("not hex")).ErrorCode == "INVALID_STEAM_TICKET" && transport.RequestCount == requests, "malformed ticket sends nothing");

        transport.Respond = (endpoint, request) => NetworkResponse<AuthResponse>.Failure("Valve timeout", 503, null, "{\"authStatus\":\"STEAM_UNAVAILABLE\",\"message\":\"Valve timeout\"}");
        var unavailable = await manager.SignInSteam(Ticket);
        Check(!unavailable.IsSuccess && unavailable.ErrorCode == "STEAM_UNAVAILABLE" && transport.RequestCount == requests + 1, "one attempt, STEAM_UNAVAILABLE");

        // Non guest (Steam user) adds email: no guest-only guard, sign in method and cached guest token stay.
        PlayerPrefs.SetString("horizOn_AnonymousToken", "older-guest-token");
        transport.Respond = (endpoint, request) =>
        {
            sent = request;
            return NetworkResponse<AuthResponse>.Success(new AuthResponse { userId = UserId, email = "ana@example.com", isVerified = false, authStatus = "USER_NOT_VERIFIED" });
        };
        Check(await manager.LinkEmail("ana@example.com", "Secret-1199"), "non guest can link email");
        Check(((LinkAccountRequest)sent).type == "EMAIL" && manager.CurrentUser.AuthType == "STEAM" && manager.CurrentUser.Email == "ana@example.com"
            && manager.CurrentUser.SteamId == "76561198000000001", "non guest keeps sign in method");
        Check(PlayerPrefs.GetString("horizOn_AnonymousToken") == "older-guest-token", "non guest link keeps another guest's token");

        transport.Respond = (endpoint, request) => NetworkResponse<AuthResponse>.Failure("already set", 409, null, "{\"authStatus\":\"PROVIDER_ALREADY_SET\",\"message\":\"already set\"}");
        var already = await manager.LinkSteam(Ticket);
        Check(!already.IsSuccess && already.ErrorCode == "PROVIDER_ALREADY_SET", "PROVIDER_ALREADY_SET");

        // Guest links Steam: becomes a Steam account with the same user ID.
        transport.Respond = (endpoint, request) => NetworkResponse<AuthResponse>.Success(new AuthResponse
        { userId = UserId, username = "Guest", accessToken = "guest-session", authStatus = "AUTHENTICATED", isAnonymous = true, anonymousToken = "guest-token" });
        Check(await manager.SignInAnonymous("guest-token") && manager.CurrentUser.IsAnonymous, "guest signed in");
        transport.Respond = (endpoint, request) =>
        {
            sent = request;
            return NetworkResponse<AuthResponse>.Success(new AuthResponse { userId = UserId, authStatus = "AUTHENTICATED", steamId = "76561198000000002" });
        };
        var linked = await manager.LinkSteam(Ticket);
        var linkRequest = (LinkAccountRequest)sent;
        Check(linked.IsSuccess && linked.SteamId == "76561198000000002" && linkRequest.type == "STEAM" && linkRequest.steamTicket == Ticket
            && linkRequest.userId == UserId && linkRequest.sessionToken == "guest-session", "guest link request");
        Check(manager.CurrentUser.AuthType == "STEAM" && !manager.CurrentUser.IsAnonymous && !PlayerPrefs.HasKey("horizOn_AnonymousToken"), "guest became Steam user");

        manager.SignOut(false);
        Check((await manager.LinkSteam(Ticket)).ErrorCode == "SESSION_REQUIRED", "link needs a session");
        PlayerPrefs.DeleteAll();
    }

    private static void Check(bool condition, string message) { if (!condition) throw new Exception("Steam contract: " + message); }
}
