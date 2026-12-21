using System;
using System.Reflection;
using System.Threading.Tasks;
using PM.horizOn.Cloud.Core;
using PM.horizOn.Cloud.Enums;
using PM.horizOn.Cloud.Helper;
using PM.horizOn.Cloud.Manager;
using PM.horizOn.Cloud.Objects.Data;
using PM.horizOn.Cloud.Objects.Network.Requests;
using PM.horizOn.Cloud.Objects.Network.Responses;
using PM.horizOn.Cloud.Service;
using PM.horizOn.Cloud.Transport;
using UnityEngine;

/// <summary>Leaderboard scoring periods and rank rewards (TASK-1168).</summary>
internal static class LeaderboardContractTests
{
    private const string User = "00000000-0000-4000-8000-000000001168";
    private const string Session = "leaderboard-session-1168";

    private static string State(long revision, long gold) =>
        "{\"userId\":\"" + User + "\",\"day\":\"2026-11-30\",\"definitionVersion\":1,\"revision\":" + revision +
        ",\"values\":[{\"key\":\"gold\",\"balance\":" + gold + ",\"earnedToday\":0,\"dailyCap\":null}]," +
        "\"operationWindow\":{\"serverTime\":\"2026-11-30T00:00:0" + revision + "Z\",\"oldestAcceptedAt\":\"2026-10-30T00:00:00Z\"}}";

    private const string Available =
        "{\"status\":\"AVAILABLE\",\"period\":{\"start\":\"2026-11-23T00:00:00Z\",\"end\":\"2026-11-30T00:00:00Z\",\"finalAt\":\"2026-11-30T00:05:00Z\",\"standingsFinal\":true}," +
        "\"rank\":2,\"values\":[{\"key\":\"gold\",\"amount\":9007199254740991}],\"claimableUntil\":\"2026-12-07T00:00:00Z\"}";

    public static async Task Run()
    {
        Endpoints();
        Parsing();
        await ManagerFlows();
        Console.WriteLine("Leaderboard periods (query, NO_PREVIOUS_PERIOD), board schedule, reward status, claim and error code contracts passed.");
    }

    private static void Endpoints()
    {
        Check(LeaderboardTransportContract.TryCreateReadEndpoint("weekly", "top", "userId=u&limit=5", LeaderboardPeriod.Current, out var current, out _)
              && current == "/api/v1/app/leaderboards/weekly/top?userId=u&limit=5", "current period sends no period parameter");
        Check(LeaderboardTransportContract.TryCreateReadEndpoint("season one", "top", "userId=u&limit=5", LeaderboardPeriod.Previous, out var previous, out _)
              && previous == "/api/v1/app/leaderboards/season%20one/top?userId=u&limit=5&period=previous", "previous period query on top");
        Check(LeaderboardTransportContract.TryCreateReadEndpoint("weekly", "rank", "userId=u", LeaderboardPeriod.Previous, out var rank, out _)
              && rank == "/api/v1/app/leaderboards/weekly/rank?userId=u&period=previous", "previous period query on rank");
        Check(LeaderboardTransportContract.TryCreateReadEndpoint("weekly", "around", "userId=u&range=3", LeaderboardPeriod.Previous, out var around, out _)
              && around == "/api/v1/app/leaderboards/weekly/around?userId=u&range=3&period=previous", "previous period query on around");
        Check(LeaderboardTransportContract.TryCreateReadEndpoint(null, "top", "userId=u&limit=5", LeaderboardPeriod.Current, out var legacy, out _)
              && legacy == "/api/v1/app/leaderboard/top?userId=u&limit=5", "V1 path unchanged");
        Check(!LeaderboardTransportContract.TryCreateReadEndpoint(" ", "top", "userId=u", LeaderboardPeriod.Previous, out _, out var boardError)
              && boardError == LeaderboardErrorCodes.BoardKeyRequired, "previous period needs a board key");

        var user = new UserData { UserId = User, AccessToken = Session };
        Check(LeaderboardTransportContract.TryCreateRewardStatusEndpoint(user, Session, "weekly", out var status, out _)
              && status == "/api/v1/app/leaderboards/weekly/reward?userId=" + User, "reward status endpoint");
        Check(LeaderboardTransportContract.TryCreateRewardClaimPlan(user, Session, "weekly", out var plan, out _)
              && plan.Endpoint == "/api/v1/app/leaderboards/weekly/reward/claim" && plan.UseSessionToken && plan.Request.userId == User, "claim plan");
        string body = JsonUtility.ToJson(plan.Request);
        Check(body == "{\"userId\":\"" + User + "\"}", "claim body carries only the user, never rank or amounts");
        Check(LeaderboardTransportContract.TryCreateRewardStatusEndpoint(user, Session, "weekly", out var bonus, out _, true)
              && bonus == "/api/v1/app/leaderboards/weekly/reward?userId=" + User + "&community=true", "community status");
        Check(LeaderboardTransportContract.TryCreateRewardClaimPlan(user, Session, "weekly", out var community, out _, true)
              && community.Endpoint == "/api/v1/app/leaderboards/weekly/reward/claim?community=true"
              && community.UseSessionToken && community.Request.userId == User, "community claim");
        Check(!LeaderboardTransportContract.TryCreateRewardClaimPlan(user, "stale", "weekly", out _, out var sessionError)
              && sessionError == ValidatedActionsErrorCodes.SessionRequired, "claim needs the transport session");
        Check(!LeaderboardTransportContract.TryCreateRewardStatusEndpoint(user, Session, "", out _, out var keyError)
              && keyError == LeaderboardErrorCodes.BoardKeyRequired, "reward needs a board key");
        Check(!ValidatedActionsTransportContract.EndsRun(409, ValidatedActionsErrorCodes.PeriodClosed), "PERIOD_CLOSED keeps the run (ticket not used)");
    }

    private static void Parsing()
    {
        var top = LeaderboardJson.Top("{\"entries\":[{\"position\":1,\"username\":\"a\",\"score\":10},{\"position\":1,\"username\":\"b\",\"score\":10},{\"position\":3,\"username\":\"c\",\"score\":5}]," +
                                      "\"period\":{\"start\":\"2026-11-23T00:00:00Z\",\"end\":\"2026-11-30T00:00:00Z\"}}");
        Check(top.entries.Length == 3 && top.entries[1].position == 1 && top.entries[2].position == 3, "shared ranks kept");
        Check(top.period != null && top.period.start == "2026-11-23T00:00:00Z" && top.period.end == "2026-11-30T00:00:00Z", "top period parsed");
        Check(LeaderboardJson.Top("{\"entries\":[]}").period == null, "unscheduled board has no period");
        Check(LeaderboardJson.Around("{\"entries\":[],\"period\":{\"end\":\"2026-12-01T00:00:00Z\"}}").period.start == null, "open start stays null");
        var rank = LeaderboardJson.Rank("{\"position\":4,\"username\":\"me\",\"score\":7,\"period\":{\"start\":\"2026-11-01T00:00:00Z\"}}");
        Check(rank.position == 4 && rank.period.start == "2026-11-01T00:00:00Z" && rank.period.end == null, "rank period parsed");

        var sum = LeaderboardJson.Boards("{\"boards\":[{\"key\":\"weekly\",\"scoreMode\":\"SUM\",\"previousResult\":{\"total\":480000,\"participants\":1001,\"nextValue\":960000}}]}").boards[0];
        Check(sum.scoreMode == "SUM" && sum.previousResult.participants == 1001 && sum.previousResult.nextValue == 960000, "settled SUM result");
        var submitted = JsonUtility.FromJson<ValidatedSubmitResult>("{\"accepted\":true,\"score\":250,\"bestScore\":1050,\"contribution\":40,\"replayed\":true,\"objectChange\":{\"amount\":40,\"value\":0,\"revision\":11,\"reached\":true}}");
        Check(submitted.replayed && submitted.bestScore == 1050 && submitted.contribution == 40
              && submitted.objectChange.reached && submitted.objectChange.revision == 11, "partial contribution receipt");
        var list = LeaderboardJson.Boards("{\"boards\":[{\"key\":\"plain\",\"name\":\"Plain\"},{\"key\":\"weekly\",\"name\":\"Weekly\",\"period\":{\"type\":\"WEEKLY\",\"weekday\":1,\"hour\":0," +
            "\"current\":{\"start\":\"2026-11-30T00:00:00Z\",\"end\":\"2026-12-07T00:00:00Z\"}," +
            "\"previous\":{\"start\":\"2026-11-23T00:00:00Z\",\"end\":\"2026-11-30T00:00:00Z\",\"finalAt\":\"2026-11-30T00:05:00Z\",\"standingsFinal\":false}," +
            "\"rewards\":[{\"from\":1,\"to\":1,\"values\":[{\"key\":\"gold\",\"amount\":500}]},{\"from\":2,\"to\":10,\"values\":[{\"key\":\"gold\",\"amount\":100}]}]," +
            "\"previousRewards\":[{\"from\":1,\"to\":3,\"values\":[{\"key\":\"gems\",\"amount\":5}]}],\"tieRule\":\"SHARED_RANK\"}}],\"totalElements\":2}");
        Check(list.boards.Length == 2 && list.boards[0].period == null, "board without schedule has no period");
        var schedule = list.boards[1].period;
        Check(schedule.type == "WEEKLY" && schedule.weekday == 1 && schedule.hour == 0 && schedule.monthDay == -1 && schedule.tieRule == "SHARED_RANK", "schedule fields");
        Check(schedule.current.end == "2026-12-07T00:00:00Z" && !schedule.previous.standingsFinal && schedule.previous.finalAt == "2026-11-30T00:05:00Z", "current and previous period");
        Check(schedule.rewards.Length == 2 && schedule.rewards[1].from == 2 && schedule.rewards[1].to == 10 && schedule.rewards[0].values[0].amount == 500, "reward tiers");
        Check(schedule.previousRewards[0].values[0].key == "gems" && schedule.nextRewards.Length == 0, "previous and missing next tiers");
        Check(LeaderboardJson.Schedule("{\"type\":\"MONTHLY\",\"monthDay\":0,\"hour\":23,\"tieRule\":\"SHARED_RANK\"}").monthDay == 0, "monthDay 0 means the last day");
        Refuses(() => LeaderboardJson.Schedule("{\"type\":\"WEEKLY\",\"weekday\":8}"), "weekday out of range");

        var status = LeaderboardJson.RewardStatus(Available);
        Check(status.IsAvailable && status.rank == 2 && status.values[0].amount == PlayerValuesManager.MaxSafeInteger, "available reward exact");
        Check(status.period.standingsFinal && status.claimableUntil == "2026-12-07T00:00:00Z" && status.claimedAt == null && status.finalAt == null, "available reward dates");
        var pending = LeaderboardJson.RewardStatus("{\"status\":\"PENDING\",\"rank\":1,\"values\":[{\"key\":\"gold\",\"amount\":10}],\"finalAt\":\"2026-11-30T00:05:00Z\"}");
        Check(pending.status == LeaderboardRewardStatuses.Pending && pending.finalAt == "2026-11-30T00:05:00Z" && pending.period == null, "pending reward");
        var none = LeaderboardJson.RewardStatus("{\"status\":\"NONE\"}");
        Check(none.status == LeaderboardRewardStatuses.None && none.rank == 0 && none.values.Length == 0, "no reward");
        var claimed = LeaderboardJson.RewardStatus("{\"status\":\"CLAIMED\",\"rank\":3,\"values\":[],\"claimedAt\":\"2026-11-30T01:00:00Z\"}");
        Check(claimed.status == LeaderboardRewardStatuses.Claimed && claimed.claimedAt == "2026-11-30T01:00:00Z", "claimed reward");
        foreach (string bad in new[] { "9007199254740992", "1.5", "1e3", "\"10\"" })
            Refuses(() => LeaderboardJson.RewardStatus(Available.Replace("9007199254740991", bad)), "unsafe reward amount " + bad);
        Refuses(() => LeaderboardJson.RewardStatus("{\"rank\":1}"), "status required");

        var claim = LeaderboardJson.Claim("{\"reward\":" + Available.Replace("AVAILABLE", "CLAIMED") + ",\"alreadyClaimed\":false,\"playerValues\":" + State(2, 600) + "}");
        Check(!claim.alreadyClaimed && claim.reward.status == "CLAIMED" && claim.playerValues.values[0].balance == 600, "claim parsed");
        Refuses(() => LeaderboardJson.Claim("{\"reward\":" + Available + ",\"alreadyClaimed\":false}"), "claim needs the balance snapshot");
    }

    private static async Task ManagerFlows()
    {
        var previousNetwork = HorizonApp.Network;
        var network = new NetworkService(); HorizonApp.Network = network;
        network.SetActiveHost("http://leaderboard.invalid"); network.ApiKey = "leaderboard-project";
        PlayerPrefs.DeleteKey("horizOn_UserSession");
        var auth = new UserManager(); auth.Init(); network.SetSessionToken(Session);
        typeof(UserManager).GetField("_currentUser", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(auth, new UserData { UserId = User, AccessToken = Session });
        var values = new PlayerValuesManager(); values.Init();
        var manager = new LeaderboardManager(); manager.Init();

        string url = null; object sent = null; bool session = false;
        void Answer(object response) => network.Respond = (u, b) => { url = u; sent = b; session = network.LastUseSessionToken; return response; };

        // Period query and NO_PREVIOUS_PERIOD.
        Answer(NetworkResponse<AppLeaderboardTopResponse>.Success(LeaderboardJson.Top("{\"entries\":[{\"position\":1,\"username\":\"a\",\"score\":3}],\"period\":{\"start\":\"2026-11-30T00:00:00Z\"}}")));
        var currentTop = await manager.GetTop(5, boardKey: "weekly");
        Check(currentTop.Count == 1 && url == "/api/v1/app/leaderboards/weekly/top?userId=" + User + "&limit=5" && !session, "current top sends no period");
        Check(manager.LastPeriod.start == "2026-11-30T00:00:00Z" && manager.LastErrorCode == null, "last period after top");
        Answer(NetworkResponse<AppLeaderboardTopResponse>.Success(LeaderboardJson.Top("{\"entries\":[],\"period\":{\"start\":\"2026-11-23T00:00:00Z\",\"end\":\"2026-11-30T00:00:00Z\"}}")));
        await manager.GetTop(5, boardKey: "weekly", period: LeaderboardPeriod.Previous);
        Check(url.EndsWith("&limit=5&period=previous", StringComparison.Ordinal) && manager.LastPeriod.end == "2026-11-30T00:00:00Z", "previous top is cached apart from current");
        url = null;
        await manager.GetTop(5, boardKey: "weekly");
        Check(url == null && manager.LastPeriod.start == "2026-11-30T00:00:00Z", "cache hit restores its own period");

        Answer(NetworkResponse<AppUserRankResponse>.Failure("No previous period", 404, LeaderboardErrorCodes.NoPreviousPeriod));
        Check(await manager.GetRank("fresh", LeaderboardPeriod.Previous) == null && manager.LastErrorCode == LeaderboardErrorCodes.NoPreviousPeriod
              && url == "/api/v1/app/leaderboards/fresh/rank?userId=" + User + "&period=previous", "previous rank 404 NO_PREVIOUS_PERIOD");
        Answer(NetworkResponse<AppLeaderboardAroundResponse>.Failure("No previous period", 404, LeaderboardErrorCodes.NoPreviousPeriod));
        Check(await manager.GetAround(2, boardKey: "fresh", period: LeaderboardPeriod.Previous) == null && manager.LastErrorCode == LeaderboardErrorCodes.NoPreviousPeriod
              && url.EndsWith("&range=2&period=previous", StringComparison.Ordinal), "previous around 404 NO_PREVIOUS_PERIOD");
        int before = network.RequestCount;
        Check(await manager.GetTop(5, period: LeaderboardPeriod.Previous) == null && manager.LastErrorCode == LeaderboardErrorCodes.BoardKeyRequired
              && network.RequestCount == before, "previous period without board key is local");

        // Reward status.
        Answer(NetworkResponse<LeaderboardRewardStatus>.Success(LeaderboardJson.RewardStatus(Available)));
        var reward = await manager.GetReward("weekly");
        Check(reward.IsSuccess && reward.Data.IsAvailable && reward.Data.rank == 2 && session
              && url == "/api/v1/app/leaderboards/weekly/reward?userId=" + User, "reward status with session");

        Answer(NetworkResponse<LeaderboardRewardStatus>.Success(LeaderboardJson.RewardStatus(Available.Replace("\"rank\":2", "\"rank\":null"))));
        var bonus = await manager.GetReward("weekly", community: true);
        Check(bonus.IsSuccess && bonus.Data.IsAvailable && bonus.Data.rank == 0 && session
              && url.EndsWith("&community=true", StringComparison.Ordinal), "rankless bonus with session");

        // Claim success adopts the balance snapshot.
        string claimedReward = Available.Replace("AVAILABLE", "CLAIMED").Replace("\"claimableUntil\":\"2026-12-07T00:00:00Z\"", "\"claimedAt\":\"2026-11-30T01:00:00Z\"");
        Answer(NetworkResponse<LeaderboardRewardClaimResponse>.Success(LeaderboardJson.Claim("{\"reward\":" + claimedReward + ",\"alreadyClaimed\":false,\"playerValues\":" + State(2, 600) + "}")));
        var claim = await manager.ClaimReward("weekly");
        Check(claim.IsSuccess && !claim.Data.alreadyClaimed && claim.Data.reward.claimedAt == "2026-11-30T01:00:00Z" && session, "claim success");
        Check(url == "/api/v1/app/leaderboards/weekly/reward/claim" && sent is LeaderboardRewardClaimRequest request && request.userId == User, "claim sends only the user");
        Check(values.CurrentState.revision == 2 && values.CurrentState.values[0].balance == 600 && claim.Data.playerValues.values[0].balance == 600, "claim updates player values state");
        Check(claim.Data.playerValuesApplied, "claim reports adopted player values");

        // Repeat claim.
        Answer(NetworkResponse<LeaderboardRewardClaimResponse>.Success(LeaderboardJson.Claim("{\"reward\":" + claimedReward + ",\"alreadyClaimed\":true,\"playerValues\":" + State(3, 600) + "}")));
        var repeat = await manager.ClaimReward("weekly");
        Check(repeat.IsSuccess && repeat.Data.alreadyClaimed && values.CurrentState.values[0].balance == 600 && values.CurrentState.revision == 3, "repeat claim answers alreadyClaimed");

        // A stale snapshot never moves the balance back.
        Answer(NetworkResponse<LeaderboardRewardClaimResponse>.Success(LeaderboardJson.Claim("{\"reward\":" + claimedReward + ",\"alreadyClaimed\":true,\"playerValues\":" + State(1, 100) + "}")));
        var stale = await manager.ClaimReward("weekly");
        Check(stale.IsSuccess && !stale.Data.playerValuesApplied && values.CurrentState.values[0].balance == 600, "stale claim snapshot is not adopted, claim still succeeds");

        // Error codes.
        foreach (var (status, code) in new[] { (404L, LeaderboardErrorCodes.NoReward), (409L, LeaderboardErrorCodes.RewardNotFinal), (409L, LeaderboardErrorCodes.RewardConflict) })
        {
            Answer(NetworkResponse<LeaderboardRewardClaimResponse>.Failure(code, status, code));
            var failed = await manager.ClaimReward("weekly");
            Check(!failed.IsSuccess && failed.ErrorCode == code && manager.LastErrorCode == code, "claim error " + code);
        }
        Answer(NetworkResponse<LeaderboardRewardClaimResponse>.Failure("Rate limit exceeded (HTTP 429). Try again later.", 429));
        var limited = await manager.ClaimReward("weekly");
        Check(!limited.IsSuccess && limited.ErrorCode == ValidatedActionsErrorCodes.RateLimited, "codefree 429 surfaces RATE_LIMITED after the transport retries");
        Check(!NetworkServiceRateLimit.IsFeatureLimit(null), "codefree 429 stays on the automatic retry path");

        before = network.RequestCount;
        network.SetSessionToken("other-session");
        var noSession = await manager.ClaimReward("weekly");
        Check(!noSession.IsSuccess && noSession.ErrorCode == ValidatedActionsErrorCodes.SessionRequired && network.RequestCount == before, "claim without matching session is local");
        network.SetSessionToken(Session);
        HorizonApp.Network = previousNetwork;
    }

    private static class NetworkServiceRateLimit
    {
        public static bool IsFeatureLimit(string code) => RateLimitRetryPolicy.IsFeatureLimit(code);
    }

    private static void Refuses(Action action, string name)
    {
        bool refused = false;
        try { action(); } catch (FormatException) { refused = true; }
        Check(refused, name);
    }

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException("Leaderboard contract failed: " + name);
    }
}
