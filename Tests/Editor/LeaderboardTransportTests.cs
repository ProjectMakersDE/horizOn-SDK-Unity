using System;
using System.IO;
using System.Net;
using System.Reflection;
using System.Threading.Tasks;
using NUnit.Framework;
using PM.horizOn.Cloud.Core;
using PM.horizOn.Cloud.Enums;
using PM.horizOn.Cloud.Manager;
using PM.horizOn.Cloud.Objects.Data;
using PM.horizOn.Cloud.Objects.Network.Requests;
using PM.horizOn.Cloud.Objects.Network.Responses;
using PM.horizOn.Cloud.Service;
using UnityEngine;

namespace PM.horizOn.Cloud.Tests
{
    [Category("Transport")]
    public class LeaderboardTransportTests
    {
        private const string Host = "http://127.0.0.1:18721";
        private HttpListener _listener;

        [SetUp]
        public void SetUp()
        {
            PlayerPrefs.DeleteKey("horizOn_UserSession");
            PlayerPrefs.DeleteKey("horizOn_AnonymousToken");
            NetworkService.ResetInstance();
            LogService.ResetInstance();
            EventService.ResetInstance();

            var config = ScriptableObject.CreateInstance<HorizonConfig>();
            config.SetApiKey("project-key-720");
            config.SetHosts(new[] { Host });

            NetworkService.Instance.Initialize(config);
            NetworkService.Instance.SetActiveHost(Host);
            NetworkService.Instance.SetSessionToken("session-token-720");
            LogService.Instance.EnableUnityLogging = false;
            LogService.Instance.EnableEventPublishing = false;

            SetCurrentUser(new UserData
            {
                UserId = "user-720",
                AccessToken = "session-token-720"
            });

            _listener = new HttpListener();
            _listener.Prefixes.Add(Host + "/");
            _listener.Start();
        }

        [TearDown]
        public void TearDown()
        {
            _listener?.Close();
            foreach (var gameObject in UnityEngine.Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None))
            {
                if (gameObject.name == "[UserManager]" || gameObject.name == "[LeaderboardManager]" || gameObject.name == "[PlayerValuesManager]")
                {
                    UnityEngine.Object.DestroyImmediate(gameObject);
                }
            }
            PlayerPrefs.DeleteKey("horizOn_UserSession");
            PlayerPrefs.DeleteKey("horizOn_AnonymousToken");
        }

        [Test]
        public async Task SubmitScore_SendsSignedRequest_AndRejectsMissingSessionBeforeTransport()
        {
            Task<HttpListenerContext> signedRequest = _listener.GetContextAsync();
            Task<bool> submission = LeaderboardManager.Instance.SubmitScore(4242, boardKey: "season one");

            HttpListenerContext context = await WithTimeout(signedRequest, TimeSpan.FromSeconds(5));
            string body;
            using (var reader = new StreamReader(context.Request.InputStream))
            {
                body = await reader.ReadToEndAsync();
            }

            Assert.That(context.Request.HttpMethod, Is.EqualTo("POST"));
            Assert.That(context.Request.RawUrl, Is.EqualTo("/api/v1/app/leaderboards/season%20one/submit"));
            Assert.That(context.Request.Headers["X-API-Key"], Is.EqualTo("project-key-720"));
            Assert.That(context.Request.Headers["Authorization"], Is.EqualTo("Bearer session-token-720"));
            Assert.That(context.Request.ContentType, Does.StartWith("application/json"));

            var request = JsonUtility.FromJson<SubmitScoreRequest>(body);
            Assert.That(request.userId, Is.EqualTo("user-720"));
            Assert.That(request.score, Is.EqualTo(4242));
            Assert.That(request.leaderboardKey, Is.EqualTo("season one"));

            context.Response.StatusCode = 200;
            context.Response.ContentType = "application/json";
            using (var writer = new StreamWriter(context.Response.OutputStream))
            {
                await writer.WriteAsync("{}");
            }
            context.Response.Close();
            Assert.That(await submission, Is.True);

            Task<HttpListenerContext> unexpectedRequest = _listener.GetContextAsync();
            SetCurrentUser(new UserData());
            Assert.That(await LeaderboardManager.Instance.SubmitScore(99, boardKey: "season one"), Is.False);

            Task completed = await Task.WhenAny(unexpectedRequest, Task.Delay(350));
            Assert.That(completed, Is.Not.SameAs(unexpectedRequest),
                "SubmitScore sent a network request even though no user session existed");
        }

        private const string AvailableReward =
            "{\"status\":\"AVAILABLE\",\"period\":{\"start\":\"2026-11-23T00:00:00Z\",\"end\":\"2026-11-30T00:00:00Z\",\"finalAt\":\"2026-11-30T00:05:00Z\",\"standingsFinal\":true}," +
            "\"rank\":2,\"values\":[{\"key\":\"gold\",\"amount\":500}],\"claimableUntil\":\"2026-12-07T00:00:00Z\"}";

        private static string ValuesState(long revision, long gold) =>
            "{\"userId\":\"user-720\",\"day\":\"2026-11-30\",\"definitionVersion\":1,\"revision\":" + revision +
            ",\"values\":[{\"key\":\"gold\",\"balance\":" + gold + ",\"earnedToday\":0,\"dailyCap\":null}]," +
            "\"operationWindow\":{\"serverTime\":\"2026-11-30T00:00:0" + revision + "Z\",\"oldestAcceptedAt\":\"2026-10-30T00:00:00Z\"}}";

        private static string ClaimBody(bool alreadyClaimed, long revision) =>
            "{\"reward\":" + AvailableReward.Replace("AVAILABLE", "CLAIMED").Replace("\"claimableUntil\":\"2026-12-07T00:00:00Z\"", "\"claimedAt\":\"2026-11-30T01:00:00Z\"") +
            ",\"alreadyClaimed\":" + (alreadyClaimed ? "true" : "false") + ",\"playerValues\":" + ValuesState(revision, 600) + "}";

        [Test]
        public async Task GetTop_SendsPeriodOnlyForPrevious_AndSurfacesNoPreviousPeriod()
        {
            Task<HttpListenerContext> incoming = _listener.GetContextAsync();
            var current = LeaderboardManager.Instance.GetTop(5, useCache: false, boardKey: "weekly");
            HttpListenerContext context = await WithTimeout(incoming, TimeSpan.FromSeconds(5));
            Assert.That(context.Request.RawUrl, Is.EqualTo("/api/v1/app/leaderboards/weekly/top?userId=user-720&limit=5"));
            await Respond(context, 200, "{\"entries\":[{\"position\":1,\"username\":\"a\",\"score\":9},{\"position\":1,\"username\":\"b\",\"score\":9}]," +
                                        "\"period\":{\"start\":\"2026-11-30T00:00:00Z\",\"end\":\"2026-12-07T00:00:00Z\"}}");
            var entries = await current;
            Assert.That(entries.Count, Is.EqualTo(2));
            Assert.That(entries[1].position, Is.EqualTo(1));
            Assert.That(LeaderboardManager.Instance.LastPeriod.end, Is.EqualTo("2026-12-07T00:00:00Z"));

            incoming = _listener.GetContextAsync();
            var previous = LeaderboardManager.Instance.GetTop(5, useCache: false, boardKey: "weekly", period: LeaderboardPeriod.Previous);
            context = await WithTimeout(incoming, TimeSpan.FromSeconds(5));
            Assert.That(context.Request.RawUrl, Is.EqualTo("/api/v1/app/leaderboards/weekly/top?userId=user-720&limit=5&period=previous"));
            await Respond(context, 404, "{\"status\":404,\"error\":\"Not Found\",\"code\":\"NO_PREVIOUS_PERIOD\",\"message\":\"No previous period\",\"path\":\"/x\"}");
            Assert.That(await previous, Is.Null);
            Assert.That(LeaderboardManager.Instance.LastErrorCode, Is.EqualTo(LeaderboardErrorCodes.NoPreviousPeriod));
        }

        [Test]
        public async Task GetRewardAndClaimReward_UseSession_SendOnlyUser_AndUpdatePlayerValues()
        {
            Task<HttpListenerContext> incoming = _listener.GetContextAsync();
            var status = LeaderboardManager.Instance.GetReward("weekly");
            HttpListenerContext context = await WithTimeout(incoming, TimeSpan.FromSeconds(5));
            Assert.That(context.Request.HttpMethod, Is.EqualTo("GET"));
            Assert.That(context.Request.RawUrl, Is.EqualTo("/api/v1/app/leaderboards/weekly/reward?userId=user-720"));
            Assert.That(context.Request.Headers["Authorization"], Is.EqualTo("Bearer session-token-720"));
            await Respond(context, 200, AvailableReward);
            var reward = await status;
            Assert.That(reward.IsSuccess, Is.True);
            Assert.That(reward.Data.status, Is.EqualTo(LeaderboardRewardStatuses.Available));
            Assert.That(reward.Data.rank, Is.EqualTo(2));
            Assert.That(reward.Data.values[0].amount, Is.EqualTo(500));
            Assert.That(reward.Data.period.standingsFinal, Is.True);

            incoming = _listener.GetContextAsync();
            var claim = LeaderboardManager.Instance.ClaimReward("weekly");
            context = await WithTimeout(incoming, TimeSpan.FromSeconds(5));
            string body;
            using (var reader = new StreamReader(context.Request.InputStream)) body = await reader.ReadToEndAsync();
            Assert.That(context.Request.HttpMethod, Is.EqualTo("POST"));
            Assert.That(context.Request.RawUrl, Is.EqualTo("/api/v1/app/leaderboards/weekly/reward/claim"));
            Assert.That(context.Request.Headers["Authorization"], Is.EqualTo("Bearer session-token-720"));
            Assert.That(body, Is.EqualTo("{\"userId\":\"user-720\"}"));
            await Respond(context, 200, ClaimBody(false, 2));
            var claimed = await claim;
            Assert.That(claimed.IsSuccess, Is.True);
            Assert.That(claimed.Data.alreadyClaimed, Is.False);
            Assert.That(claimed.Data.reward.claimedAt, Is.EqualTo("2026-11-30T01:00:00Z"));
            Assert.That(PlayerValuesManager.Instance.CurrentState.values[0].balance, Is.EqualTo(600));

            incoming = _listener.GetContextAsync();
            var repeat = LeaderboardManager.Instance.ClaimReward("weekly");
            await Respond(await WithTimeout(incoming, TimeSpan.FromSeconds(5)), 200, ClaimBody(true, 3));
            var replayed = await repeat;
            Assert.That(replayed.IsSuccess, Is.True);
            Assert.That(replayed.Data.alreadyClaimed, Is.True);
            Assert.That(PlayerValuesManager.Instance.CurrentState.revision, Is.EqualTo(3));
            Assert.That(PlayerValuesManager.Instance.CurrentState.values[0].balance, Is.EqualTo(600));
        }

        [Test]
        public async Task GetReward_ReadsScoreTierBasis_AndDefaultsWithoutIt()
        {
            Task<HttpListenerContext> incoming = _listener.GetContextAsync();
            var status = LeaderboardManager.Instance.GetReward("titan");
            await Respond(await WithTimeout(incoming, TimeSpan.FromSeconds(5)), 200,
                AvailableReward.Substring(0, AvailableReward.Length - 1) + ",\"basis\":\"BOTH\",\"scoreTier\":2}");
            var reward = await status;
            Assert.That(reward.IsSuccess, Is.True);
            Assert.That(reward.Data.basis, Is.EqualTo(LeaderboardRewardBases.Both));
            Assert.That(reward.Data.scoreTier, Is.EqualTo(2));

            incoming = _listener.GetContextAsync();
            status = LeaderboardManager.Instance.GetReward("titan");
            await Respond(await WithTimeout(incoming, TimeSpan.FromSeconds(5)), 200,
                AvailableReward.Substring(0, AvailableReward.Length - 1) + ",\"basis\":\"RANK\",\"scoreTier\":null}");
            reward = await status;
            Assert.That(reward.Data.basis, Is.EqualTo(LeaderboardRewardBases.Rank));
            Assert.That(reward.Data.scoreTier, Is.EqualTo(-1), "a null score tier reads as -1");

            incoming = _listener.GetContextAsync();
            status = LeaderboardManager.Instance.GetReward("titan");
            await Respond(await WithTimeout(incoming, TimeSpan.FromSeconds(5)), 200, AvailableReward);
            reward = await status;
            Assert.That(reward.Data.basis, Is.Null, "older servers send no basis");
            Assert.That(reward.Data.scoreTier, Is.EqualTo(-1));
        }

        [Test]
        public void BoardList_ReadsScoreMode_AndLeavesItNullOnOlderServers()
        {
            var list = PM.horizOn.Cloud.Helper.LeaderboardJson.Boards(
                "{\"boards\":[{\"id\":\"b1\",\"key\":\"titan\",\"validatedOnly\":true,\"scoreMode\":\"SUM\"}," +
                "{\"id\":\"b2\",\"key\":\"classic\",\"validatedOnly\":false}],\"totalElements\":2}");
            Assert.That(list.boards[0].scoreMode, Is.EqualTo(LeaderboardScoreModes.Sum));
            Assert.That(list.boards[0].IsSumMode, Is.True);
            Assert.That(list.boards[1].scoreMode, Is.Null);
            Assert.That(list.boards[1].IsSumMode, Is.False);
        }

        [TestCase(404, "NO_REWARD")]
        [TestCase(409, "REWARD_NOT_FINAL")]
        [TestCase(409, "REWARD_CONFLICT")]
        public async Task ClaimReward_SurfacesServerErrorCodes(int status, string code)
        {
            Task<HttpListenerContext> incoming = _listener.GetContextAsync();
            var claim = LeaderboardManager.Instance.ClaimReward("weekly");
            await Respond(await WithTimeout(incoming, TimeSpan.FromSeconds(5)), status,
                "{\"status\":" + status + ",\"error\":\"x\",\"code\":\"" + code + "\",\"message\":\"x\",\"path\":\"/x\"}");
            var result = await claim;
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.ErrorCode, Is.EqualTo(code));
            Assert.That(LeaderboardManager.Instance.LastErrorCode, Is.EqualTo(code));
        }

        private static async Task Respond(HttpListenerContext context, int status, string body)
        {
            context.Response.StatusCode = status;
            context.Response.ContentType = "application/json";
            using (var writer = new StreamWriter(context.Response.OutputStream))
            {
                await writer.WriteAsync(body);
            }
            context.Response.Close();
        }

        private static void SetCurrentUser(UserData user)
        {
            FieldInfo field = typeof(UserManager).GetField("_currentUser", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null);
            field.SetValue(UserManager.Instance, user);
        }

        private static async Task<T> WithTimeout<T>(Task<T> task, TimeSpan timeout)
        {
            Task completed = await Task.WhenAny(task, Task.Delay(timeout));
            if (completed != task)
            {
                throw new TimeoutException("The local leaderboard contract server did not receive a request in time.");
            }
            return await task;
        }
    }
}
