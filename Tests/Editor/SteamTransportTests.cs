using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Threading.Tasks;
using NUnit.Framework;
using PM.horizOn.Cloud.Core;
using PM.horizOn.Cloud.Enums;
using PM.horizOn.Cloud.Manager;
using PM.horizOn.Cloud.Objects.Data;
using PM.horizOn.Cloud.Service;
using UnityEngine;

namespace PM.horizOn.Cloud.Tests
{
    /// <summary>
    /// TASK-1199 Steam Integration against a local contract server: one attempt per ticket, typed statuses,
    /// simpleServer NOT_SUPPORTED, friend match with friends cache refresh and achievement Steam names.
    /// </summary>
    [Category("Transport")]
    public class SteamTransportTests
    {
        private const string Host = "http://127.0.0.1:18199";
        private const string User = "00000000-0000-4000-8000-000000001199";
        private const string Ticket = "14000000A1B2C3D4";
        private const string SteamA = "76561198000000001";
        private const string SteamB = "76561198000000002";
        private const string Display = "{\"name\":\"Ana\",\"profile\":{\"avatarId\":\"a1\",\"frameId\":null,\"badges\":[]}}";

        private HttpListener _listener;
        private HorizonConfig _config;

        [SetUp]
        public void SetUp()
        {
            PlayerPrefs.DeleteKey("horizOn_UserSession");
            PlayerPrefs.DeleteKey("horizOn_AnonymousToken");
            NetworkService.ResetInstance();
            LogService.ResetInstance();
            EventService.ResetInstance();
            _config = ScriptableObject.CreateInstance<HorizonConfig>();
            _config.SetApiKey("fixture-steam");
            _config.SetHosts(new[] { Host });
            NetworkService.Instance.Initialize(_config);
            NetworkService.Instance.SetActiveHost(Host);
            LogService.Instance.EnableUnityLogging = false;
            LogService.Instance.EnableEventPublishing = false;
            _listener = new HttpListener();
            _listener.Prefixes.Add(Host + "/");
            _listener.Start();
        }

        [TearDown]
        public void TearDown()
        {
            _listener?.Close();
            string[] managers = { "[UserManager]", "[FriendsManager]", "[SteamIntegrationManager]", "[AchievementsManager]", "[PlayerValuesManager]", "[InboxManager]" };
            foreach (var gameObject in UnityEngine.Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None))
                if (managers.Contains(gameObject.name)) UnityEngine.Object.DestroyImmediate(gameObject);
            UnityEngine.Object.DestroyImmediate(_config);
            PlayerPrefs.DeleteKey("horizOn_UserSession");
            PlayerPrefs.DeleteKey("horizOn_AnonymousToken");
        }

        [Test]
        public async Task SignInSteam_CreatesUser_SendsTicketAndStoresSteamSession()
        {
            var incoming = _listener.GetContextAsync();
            var pending = UserManager.Instance.SignInSteam(Ticket, "Ana");
            var context = await Timeout(incoming);
            string body = await ReadBody(context);
            Assert.That(context.Request.RawUrl, Is.EqualTo("/api/v1/app/user-management/signin"), "Steam uses the existing sign in endpoint");
            Assert.That(body, Does.Contain("\"type\":\"STEAM\"").And.Contain("\"steamTicket\":\"" + Ticket + "\"")
                .And.Contain("\"createIfMissing\":true").And.Contain("\"displayName\":\"Ana\""), "request fields of the contract");

            await Respond(context, "{\"userId\":\"" + User + "\",\"username\":\"Ana\",\"accessToken\":\"steam-session\",\"authStatus\":\"AUTHENTICATED\",\"created\":true,\"steamId\":\"" + SteamA + "\"}");
            var result = await Timeout(pending);

            Assert.That(result.IsSuccess && result.Created, Is.True, "created on first start");
            Assert.That(result.SteamId, Is.EqualTo(SteamA), "verified Steam ID exposed");
            Assert.That(UserManager.Instance.CurrentUser.AuthType, Is.EqualTo("STEAM"), "sign in method");
            Assert.That(UserManager.Instance.CurrentUser.SteamId, Is.EqualTo(SteamA), "Steam ID stored");
            Assert.That(NetworkService.Instance.GetSessionToken(), Is.EqualTo("steam-session"), "session set");
        }

        [Test]
        public async Task SignInSteam_ValveUnavailable_MakesExactlyOneAttempt()
        {
            var incoming = _listener.GetContextAsync();
            var pending = UserManager.Instance.SignInSteam(Ticket);
            await Respond(await Timeout(incoming), "{\"authStatus\":\"STEAM_UNAVAILABLE\",\"message\":\"Valve timeout\"}", 503);
            var retry = _listener.GetContextAsync();

            var result = await Timeout(pending);

            Assert.That(result.ErrorCode, Is.EqualTo("STEAM_UNAVAILABLE"), "typed status of the 503 body");
            Assert.That(await Task.WhenAny(retry, Task.Delay(300)), Is.Not.SameAs(retry), "a ticket is never sent twice");
            Assert.That(UserManager.Instance.IsSignedIn, Is.False, "nothing signed in");
        }

        [TestCase(400, "{\"error\":true,\"message\":\"Only ANONYMOUS signin is supported by this server\",\"code\":\"BAD_REQUEST\"}")]
        [TestCase(401, "{\"authStatus\":\"INVALID_STEAM_TICKET\",\"message\":\"x\"}")]
        public async Task SignInSteam_Failure_MapsStatus(int status, string body)
        {
            var incoming = _listener.GetContextAsync();
            var pending = UserManager.Instance.SignInSteam(Ticket);
            await Respond(await Timeout(incoming), body, status);

            var result = await Timeout(pending);

            Assert.That(result.ErrorCode, Is.EqualTo(status == 400 ? "NOT_SUPPORTED" : "INVALID_STEAM_TICKET"), "simpleServer and Cloud statuses");
        }

        [Test]
        public async Task LinkSteam_NonGuest_AddsSteamAndKeepsSignInMethod()
        {
            SetUser(User, "EMAIL");
            var incoming = _listener.GetContextAsync();
            var pending = UserManager.Instance.LinkSteam(Ticket);
            var context = await Timeout(incoming);
            string body = await ReadBody(context);
            Assert.That(context.Request.RawUrl, Is.EqualTo("/api/v1/app/user-management/link"), "existing link endpoint");
            Assert.That(body, Does.Contain("\"type\":\"STEAM\"").And.Contain("\"steamTicket\":\"" + Ticket + "\"").And.Contain("\"userId\":\"" + User + "\""), "link body");

            await Respond(context, "{\"userId\":\"" + User + "\",\"email\":\"ana@example.com\",\"isVerified\":true,\"authStatus\":\"AUTHENTICATED\",\"steamId\":\"" + SteamA + "\"}");
            var result = await Timeout(pending);

            Assert.That(result.IsSuccess, Is.True, "linked");
            Assert.That(result.SteamId, Is.EqualTo(SteamA), "Steam ID of the link response");
            Assert.That(UserManager.Instance.CurrentUser.AuthType, Is.EqualTo("EMAIL"), "a non guest keeps its sign in method");
            Assert.That(UserManager.Instance.CurrentUser.SteamId, Is.EqualTo(SteamA), "Steam ID stored");
        }

        [Test]
        public async Task LinkSteam_ProviderAlreadyLinked_ReturnsStatusWithOneAttempt()
        {
            SetUser(User, "EMAIL");
            var incoming = _listener.GetContextAsync();
            var pending = UserManager.Instance.LinkSteam(Ticket);
            await Respond(await Timeout(incoming), "{\"authStatus\":\"PROVIDER_ALREADY_LINKED\",\"message\":\"taken\"}", 409);

            var result = await Timeout(pending);

            Assert.That(result.ErrorCode, Is.EqualTo("PROVIDER_ALREADY_LINKED"), "status of the link body");
            Assert.That(UserManager.Instance.CurrentUser.SteamId, Is.Empty, "nothing stored");
        }

        [Test]
        public async Task LinkGoogle_NonGuest_KeepsStoredEmailAndVerification()
        {
            SetUser(User, "APPLE");
            var current = UserManager.Instance.CurrentUser;
            current.Email = "relay@privaterelay.appleid.com";
            current.IsPrivateRelayEmail = true;
            current.IsEmailVerified = false;
            current.AppleUserId = "apple-sub";
            var incoming = _listener.GetContextAsync();
            var pending = UserManager.Instance.LinkGoogle("code", "https://example.com/cb");
            await Respond(await Timeout(incoming), "{\"userId\":\"" + User + "\",\"email\":\"ana@gmail.com\",\"googleId\":\"g1\",\"isVerified\":true,\"authStatus\":\"AUTHENTICATED\"}");

            Assert.That(await Timeout(pending), Is.True, "linked");

            Assert.That(current.Email, Is.EqualTo("relay@privaterelay.appleid.com"), "stored email kept");
            Assert.That(current.IsEmailVerified, Is.False, "verification kept");
            Assert.That(current.IsPrivateRelayEmail, Is.True, "relay flag kept");
            Assert.That(current.AppleUserId, Is.EqualTo("apple-sub"), "Apple ID kept");
            Assert.That(current.AuthType, Is.EqualTo("APPLE"), "sign in method kept");
        }

        [Test]
        public async Task LinkEmail_Guest_LegacyConflictBody_ReportsErrorText()
        {
            SetUser(User, "ANONYMOUS");
            UserManager.Instance.CurrentUser.IsAnonymous = true;
            string failure = null;
            EventService.Instance.Subscribe<string>(EventKeys.UserLinkFailed, code => failure = code);
            var incoming = _listener.GetContextAsync();
            var pending = UserManager.Instance.LinkEmail("ana@example.com", "Passw0rd!x");
            await Respond(await Timeout(incoming), "{\"error\":\"Email already registered\"}", 409);

            Assert.That(await Timeout(pending), Is.False, "not linked");

            Assert.That(failure, Is.EqualTo("Email already registered"), "error field of the legacy 409 body");
        }

        [Test]
        public async Task Link_SignedOut_ExistingMethodsKeepNotGuest_SteamUsesSessionRequired()
        {
            string failure = null;
            EventService.Instance.Subscribe<string>(EventKeys.UserLinkFailed, code => failure = code);

            Assert.That(await UserManager.Instance.LinkEmail("ana@example.com", "Passw0rd!x"), Is.False);
            Assert.That(failure, Is.EqualTo("NOT_GUEST"), "existing methods");

            var steam = await UserManager.Instance.LinkSteam(Ticket);
            Assert.That(steam.ErrorCode, Is.EqualTo("SESSION_REQUIRED"), "Steam");
            Assert.That(failure, Is.EqualTo("SESSION_REQUIRED"), "Steam event");
        }

        [Test]
        public async Task MatchSteamFriends_ChangedRevision_RefreshesCachedFriends()
        {
            SetUser(User, "STEAM");
            var read = FriendsManager.Instance.GetFriends(User);
            await Respond(await Timeout(_listener.GetContextAsync()), Friends(3, 1));
            Assert.That((await read).IsSuccess, Is.True, "friends cached");

            var incoming = _listener.GetContextAsync();
            var pending = SteamIntegrationManager.Instance.MatchSteamFriends(new[] { SteamA, SteamB, SteamA });
            var context = await Timeout(incoming);
            string body = await ReadBody(context);
            Assert.That(context.Request.RawUrl, Is.EqualTo("/api/v1/app/steam/friends/match"), "match endpoint");
            Assert.That(context.Request.Headers["Authorization"], Is.EqualTo("Bearer session-" + User), "Bearer session");
            Assert.That(body, Is.EqualTo("{\"userId\":\"" + User + "\",\"steamIds\":[\"" + SteamA + "\",\"" + SteamB + "\"]}"), "duplicates removed, order kept");
            var refresh = _listener.GetContextAsync();
            await Respond(context, "{\"matches\":[{\"steamId\":\"" + SteamA + "\",\"userId\":\"11223344-5566-7788-99aa-bbccddeeff00\",\"display\":" + Display + ",\"state\":\"FRIEND\"}],\"autoFriends\":true,\"friendsRevision\":4}");
            var refreshContext = await Timeout(refresh);
            Assert.That(refreshContext.Request.HttpMethod + " " + refreshContext.Request.RawUrl, Is.EqualTo("GET /api/v1/app/friends?userId=" + User), "friends reloaded");
            await Respond(refreshContext, Friends(4, 2));

            var result = await Timeout(pending);

            Assert.That(result.IsSuccess, Is.True, "match succeeded");
            Assert.That(result.Data.matches[0].state, Is.EqualTo("FRIEND"), "state");
            Assert.That(result.Data.matches[0].display.profile.frameId, Is.Null, "nullable display kept");
            Assert.That(FriendsManager.Instance.CurrentFriends.revision, Is.EqualTo(4), "cache at the new revision");
        }

        [TestCase(429, "{\"code\":\"RATE_LIMITED\",\"message\":\"wait\",\"retryAfterSeconds\":412}", "RATE_LIMITED")]
        [TestCase(400, "{\"code\":\"STEAM_NOT_LINKED\",\"message\":\"link Steam first\"}", "STEAM_NOT_LINKED")]
        [TestCase(404, "{\"error\":true,\"message\":\"Not found\",\"code\":\"NOT_FOUND\"}", "NOT_SUPPORTED")]
        public async Task MatchSteamFriends_Failure_ReturnsTypedCodeWithOneAttempt(int status, string body, string expected)
        {
            SetUser(User, "STEAM");
            var incoming = _listener.GetContextAsync();
            var pending = SteamIntegrationManager.Instance.MatchSteamFriends(new[] { SteamA });
            var context = await Timeout(incoming);
            if (status == 429) context.Response.Headers["Retry-After"] = "412";
            await Respond(context, body, status);
            var retry = _listener.GetContextAsync();

            var result = await Timeout(pending);

            Assert.That(result.ErrorCode, Is.EqualTo(expected), "typed code");
            Assert.That(result.RetryAfterSeconds, Is.EqualTo(status == 429 ? 412 : 0), "retry after only for RATE_LIMITED");
            Assert.That(await Task.WhenAny(retry, Task.Delay(300)), Is.Not.SameAs(retry), "one attempt");
        }

        [Test]
        public async Task MatchSteamFriends_InvalidInput_SendsNothing()
        {
            SetUser(User, "STEAM");
            var unexpected = _listener.GetContextAsync();

            var empty = await SteamIntegrationManager.Instance.MatchSteamFriends(new string[0]);
            var malformed = await SteamIntegrationManager.Instance.MatchSteamFriends(new[] { "7656119800000000" });

            Assert.That(empty.ErrorCode, Is.EqualTo("INVALID_REQUEST"), "empty list");
            Assert.That(malformed.ErrorCode, Is.EqualTo("INVALID_REQUEST"), "16 digits");
            Assert.That(await Task.WhenAny(unexpected, Task.Delay(100)), Is.Not.SameAs(unexpected), "no request");
        }

        [Test]
        public async Task Unlock_ReturnsSteamApiNames_AndCachedStateListsUnlockedNames()
        {
            SetUser(User, "STEAM");
            var incoming = _listener.GetContextAsync();
            var pending = AchievementsManager.Instance.Unlock(User, "first_win");
            await Respond(await Timeout(incoming), "{\"achievements\":" + Achievements() + ",\"newlyUnlocked\":[\"first_win\"],\"newlyUnlockedSteamApiNames\":[\"ACH_WIN_ONE\"],\"replayed\":false,\"deliveryResults\":[]}");

            var result = await Timeout(pending);

            Assert.That(result.IsSuccess, Is.True, "unlocked");
            Assert.That(result.Data.newlyUnlocked, Is.EqualTo(new[] { "first_win" }), "keys unchanged");
            Assert.That(result.NewlyUnlockedSteamApiNames, Is.EqualTo(new[] { "ACH_WIN_ONE" }), "Steam names for SetAchievement");
            Assert.That(result.Data.achievements.definitions[0].steamApiName, Is.EqualTo("ACH_WIN_ONE"), "definition DTO");
            Assert.That(AchievementsManager.Instance.GetUnlockedSteamApiNames(), Is.EqualTo(new[] { "ACH_WIN_ONE", "ACH_OLD" }), "backfill list of unlocked names");
        }

        private static string Achievements()
        {
            string Definition(string key, string steam) => "{\"key\":\"" + key + "\",\"name\":\"N\",\"description\":\"\",\"imageUrl\":null,\"steamApiName\":" + steam
                + ",\"hidden\":false,\"active\":true,\"mode\":\"manual\",\"condition\":null,\"rewards\":{\"values\":[]}}";
            string Progress(string key) => "{\"key\":\"" + key + "\",\"unlockedAt\":null,\"rewardState\":\"complete\",\"inboxEntryId\":null,\"pendingReward\":null}";
            return "{\"userId\":\"" + User + "\",\"revision\":3,\"definitionVersion\":\"" + new string('c', 64) + "\",\"definitions\":["
                + Definition("first_win", "\"ACH_WIN_ONE\"") + "," + Definition("old_win", "\"ACH_OLD\"") + "," + Definition("plain", "null") + "," + Definition("locked", "\"ACH_LOCKED\"")
                + "],\"progress\":[" + Progress("first_win") + "," + Progress("old_win") + "," + Progress("plain")
                + "],\"limits\":{\"maxDefinitions\":20,\"maxLifetimeKeys\":500},\"serverTime\":\"2026-12-13T00:00:00Z\"}";
        }

        private static string Friends(long revision, int second)
        {
            string hex = Guid.Parse(User).ToString("N");
            byte[] bytes = Enumerable.Range(0, 16).Select(i => Convert.ToByte(hex.Substring(i * 2, 2), 16)).ToArray();
            string code = "H-" + Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            return "{\"userId\":\"" + User + "\",\"revision\":" + revision + ",\"friendCode\":\"" + code + "\",\"friends\":[],\"incoming\":[],\"outgoing\":[],\"blocked\":[],"
                + "\"limits\":{\"maxFriends\":20,\"maxIncomingRequests\":20,\"maxOutgoingRequests\":20,\"maxBlocked\":100},\"serverTime\":\"2026-12-13T00:00:0" + second + "Z\"}";
        }

        private static void SetUser(string id, string authType)
        {
            NetworkService.Instance.SetSessionToken("session-" + id);
            typeof(UserManager).GetField("_currentUser", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(UserManager.Instance, new UserData { UserId = id, AccessToken = "session-" + id, AuthType = authType });
        }

        private static async Task<string> ReadBody(HttpListenerContext context)
        {
            using (var reader = new StreamReader(context.Request.InputStream)) return await reader.ReadToEndAsync();
        }

        private static async Task<T> Timeout<T>(Task<T> task)
        {
            if (await Task.WhenAny(task, Task.Delay(5000)) != task) throw new TimeoutException("The local Steam contract server did not answer in time.");
            return await task;
        }

        private static async Task Respond(HttpListenerContext context, string body, int status = 200)
        {
            context.Response.StatusCode = status;
            context.Response.ContentType = "application/json";
            using (var writer = new StreamWriter(context.Response.OutputStream)) await writer.WriteAsync(body);
            context.Response.Close();
        }
    }
}
