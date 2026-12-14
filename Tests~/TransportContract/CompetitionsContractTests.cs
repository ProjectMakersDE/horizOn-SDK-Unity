using System;
using PM.horizOn.Cloud.Helper;
using PM.horizOn.Cloud.Objects.Data;
using PM.horizOn.Cloud.Objects.Network.Requests;
using PM.horizOn.Cloud.Objects.Network.Responses;
using PM.horizOn.Cloud.Transport;

/// <summary>
/// Competitions (TASK-1206): sealed target references, start costs, replayed submits, score modes,
/// score reward tiers, daily refill and the public alliance card.
/// </summary>
internal static class CompetitionsContractTests
{
    private const string Session = "session-1206";

    public static void Run()
    {
        StartAndTargetPlans();
        RunAndSubmitDtos();
        Targets();
        Leaderboards();
        PlayerValues();
        GroupCard();
        Console.WriteLine("Competitions target plans, start costs, replay, score modes, score tiers, daily refill and group card contracts passed.");
    }

    private static void StartAndTargetPlans()
    {
        var user = new UserData { UserId = "user-1206", AccessToken = Session };
        Check(ValidatedActionsTransportContract.TryCreateStartRunPlan(user, Session, "pvp", null, " ref-1 ", out var plan, out _)
              && plan.Request.targetRef == "ref-1", "targetRef is trimmed and sent");
        Check(JsonHelper.ToJsonExcludeEmpty(plan.Request) == "{\"userId\":\"user-1206\",\"leaderboardKey\":\"pvp\",\"targetRef\":\"ref-1\"}",
            "start body with targetRef: " + JsonHelper.ToJsonExcludeEmpty(plan.Request));
        Check(ValidatedActionsTransportContract.TryCreateStartRunPlan(user, Session, "pvp", null, "  ", out var blank, out _)
              && JsonHelper.ToJsonExcludeEmpty(blank.Request) == "{\"userId\":\"user-1206\",\"leaderboardKey\":\"pvp\"}", "blank targetRef is left out");
        Check(!ValidatedActionsTransportContract.TryCreateStartRunPlan(user, "stale", "pvp", null, "ref-1", out _, out var sessionError)
              && sessionError == ValidatedActionsErrorCodes.SessionRequired, "targeted start needs the transport session");

        Check(ValidatedActionsTransportContract.TryCreateGetTargetsPlan(user, Session, " pvp weekly ", out var targets, out _)
              && targets.Endpoint == "/api/v1/app/validated-actions/targets?userId=user-1206&leaderboardKey=pvp%20weekly"
              && targets.UseSessionToken, "targets endpoint");
        Check(!ValidatedActionsTransportContract.TryCreateGetTargetsPlan(user, Session, " ", out _, out var boardError)
              && boardError == ValidatedActionsErrorCodes.BoardKeyRequired, "targets need a board key");
        Check(!ValidatedActionsTransportContract.TryCreateGetTargetsPlan(new UserData(), Session, "pvp", out _, out var noUser)
              && noUser == ValidatedActionsErrorCodes.SessionRequired, "targets need a session");
    }

    private static void RunAndSubmitDtos()
    {
        var run = new ValidatedRun { ticket = "t", state = null, costs = null };
        run.Normalize();
        Check(run.state != null && !run.state.HasData && run.costs.Length == 0, "start without state and costs normalizes to empty");

        Check(ValidatedActionsTransportContract.EndsRun(422, ValidatedActionsErrorCodes.ScoreMismatch), "SCORE_MISMATCH uses up the ticket");
        Check(ValidatedActionsErrorCodes.Resolve(422, "TARGET_EXPIRED") == ValidatedActionsErrorCodes.TargetExpired, "start codes pass unchanged");
        foreach (string code in new[] { "INSUFFICIENT_BALANCE", "TARGET_INVALID", "TARGET_EXPIRED", "TARGET_UNAVAILABLE", "TEAM_INVALID", "SCORE_MISMATCH", "EARNED_NOT_ALLOWED" })
            Check(ValidatedActionsErrorCodes.Resolve(422, code) == code, "server code " + code);
    }

    private static void Targets()
    {
        var list = LeaderboardJson.Targets(
            "{\"period\":{\"start\":\"2026-12-14T00:00:00Z\",\"end\":\"2026-12-21T00:00:00Z\"},\"own\":{\"position\":7,\"score\":12}," +
            "\"serverTime\":\"2026-12-14T10:00:00Z\",\"targets\":[" +
            "{\"targetRef\":\"r1\",\"targetUserId\":\"u1\",\"username\":\"Ada\",\"position\":6,\"score\":9007199254740991,\"distance\":1,\"fallback\":false," +
            "\"profile\":{\"avatarId\":\"a\",\"frameId\":\"\",\"badges\":[]}}," +
            "{\"targetRef\":\"r2\",\"targetUserId\":\"u2\",\"username\":\"Bo\",\"distance\":1,\"fallback\":true}]}");
        Check(list.period.end == "2026-12-21T00:00:00Z" && list.own.position == 7 && list.own.score == 12, "own and period");
        Check(list.targets.Length == 2 && list.targets[0].targetRef == "r1" && list.targets[0].score == 9007199254740991 && list.targets[0].distance == 1,
            "exact target numbers");
        Check(list.targets[1].fallback && list.targets[1].position == 0 && list.targets[1].profile != null, "fallback target without entry");
        var empty = LeaderboardJson.Targets("{\"period\":null,\"own\":null,\"serverTime\":\"2026-12-14T10:00:00Z\",\"targets\":[]}");
        Check(empty.own == null && empty.period == null && empty.targets.Length == 0, "player without entry and no targets");
        Refuses(() => LeaderboardJson.Targets("{\"own\":null,\"targets\":[{\"targetUserId\":\"u1\",\"distance\":1}]}"), "target without reference");
        Refuses(() => LeaderboardJson.Targets("{\"own\":null,\"targets\":[{\"targetRef\":\"r\",\"targetUserId\":\"u1\",\"distance\":0}]}"), "distance below 1");
    }

    private static void Leaderboards()
    {
        var boards = LeaderboardJson.Boards("{\"boards\":[{\"key\":\"titan\",\"scoreMode\":\"SUM\"},{\"key\":\"plain\"}],\"totalElements\":2}");
        Check(boards.boards[0].IsSumMode && boards.boards[1].scoreMode == null && !boards.boards[1].IsSumMode, "score mode");

        var both = LeaderboardJson.RewardStatus("{\"status\":\"AVAILABLE\",\"rank\":4,\"values\":[{\"key\":\"crystals\",\"amount\":7}],\"basis\":\"BOTH\",\"scoreTier\":1}");
        Check(both.basis == LeaderboardRewardBases.Both && both.scoreTier == 1, "score tier reward");
        var rankOnly = LeaderboardJson.RewardStatus("{\"status\":\"AVAILABLE\",\"rank\":4,\"values\":[],\"basis\":\"RANK\",\"scoreTier\":null}");
        Check(rankOnly.basis == LeaderboardRewardBases.Rank && rankOnly.scoreTier == -1, "rank reward without score tier");
        var legacy = LeaderboardJson.RewardStatus("{\"status\":\"NONE\"}");
        Check(legacy.basis == null && legacy.scoreTier == -1, "older servers");
        Refuses(() => LeaderboardJson.RewardStatus("{\"status\":\"AVAILABLE\",\"scoreTier\":-2}"), "negative score tier");
    }

    private static void PlayerValues()
    {
        var offers = PlayerValuesJson.Offers("{\"definitionVersion\":1,\"serverTime\":\"2026-12-14T00:00:00Z\",\"definitions\":[" +
            "{\"key\":\"pvp_ticket\",\"balance\":5,\"earnedToday\":0,\"dailyCap\":0,\"dailyRefillTo\":5}," +
            "{\"key\":\"gold\",\"balance\":0,\"earnedToday\":0,\"dailyCap\":null,\"dailyRefillTo\":null}," +
            "{\"key\":\"food\",\"balance\":0,\"earnedToday\":0,\"dailyCap\":null}],\"offers\":[]}");
        Check(offers.definitions[0].dailyRefillTo == 5 && offers.definitions[0].HasDailyRefill, "daily refill target");
        Check(offers.definitions[1].dailyRefillTo == -1 && offers.definitions[2].dailyRefillTo == -1, "no refill reads -1");
        Check(PlayerValuesJson.Clone(offers).definitions[0].dailyRefillTo == 5, "copy keeps the refill target");
        Refuses(() => PlayerValuesJson.Offers("{\"definitionVersion\":1,\"serverTime\":\"x\",\"definitions\":[{\"key\":\"t\",\"balance\":0,\"earnedToday\":0,\"dailyCap\":null,\"dailyRefillTo\":1.5}],\"offers\":[]}"),
            "non-integer refill target");
    }

    private static void GroupCard()
    {
        const string id = "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa";
        string Card(string joinMode, string action) =>
            "{\"group\":{\"groupId\":\"" + id + "\",\"name\":\"Seagull\",\"description\":\"\",\"joinMode\":\"" + joinMode + "\",\"memberCount\":20," +
            "\"maxMembers\":20,\"isMember\":false,\"hasPendingRequest\":true,\"action\":\"" + action + "\"}}";
        var card = GroupsJson.GroupOf(Card("request", "none")).group;
        Check(card.groupId == id && card.joinMode == "request" && card.memberCount == 20 && card.maxMembers == 20 && card.hasPendingRequest && card.action == "none",
            "public group card");
        Check(GroupsJson.GroupOf("{\"group\":null}").group == null, "player without group");
        var copy = GroupsJson.Clone(GroupsJson.GroupOf(Card("open", "join")));
        Check(copy.group.action == "join" && copy.group.name == "Seagull", "card copy");
        Refuses(() => GroupsJson.GroupOf(Card("open", "kick")), "unknown action");
        Refuses(() => GroupsJson.GroupOf(Card("secret", "none")), "unknown join mode");
        Refuses(() => GroupsJson.GroupOf("{}"), "missing group field");
    }

    private static void Refuses(Action action, string name)
    {
        try { action(); }
        catch (Exception e) when (e is FormatException || e is System.Collections.Generic.KeyNotFoundException || e is System.Text.Json.JsonException) { return; }
        throw new Exception("Competitions contract accepted: " + name);
    }

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("Competitions contract: " + name);
    }
}
