using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using PM.horizOn.Cloud.Enums;

namespace UnityEngine
{
    public static class PlayerPrefs
    {
        private static readonly Dictionary<string, string> Values = new Dictionary<string, string>();

        public static bool HasKey(string key) => Values.ContainsKey(key);
        public static string GetString(string key) => Values.TryGetValue(key, out string value) ? value : string.Empty;
        public static void SetString(string key, string value) => Values[key] = value;
        public static void DeleteKey(string key) => Values.Remove(key);
        public static void DeleteAll() => Values.Clear();
        public static void Save() { }
    }

    public static class JsonUtility
    {
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions { IncludeFields = true };

        public static string ToJson<T>(T value, bool prettyPrint = false)
            => JsonSerializer.Serialize(value, Options);
        public static T FromJson<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);
    }

    public static class Debug
    {
        public static void LogError(string message) { }
    }
}

namespace PM.horizOn.Cloud.Base
{
    public abstract class BaseManager<T> where T : class
    {
        private static T _instance;
        public static T Instance
        {
            get
            {
                if (_instance == null) ((BaseManager<T>)(object)Activator.CreateInstance<T>()).Init();
                return _instance;
            }
            private set { _instance = value; }
        }

        public virtual bool Init()
        {
            Instance = (T)(object)this;
            OnInit();
            return true;
        }

        protected virtual void OnInit() { }
        protected virtual void RegisterEvents() { }
        protected virtual void OnDisable() { }
        protected void RegisterEvent<TData>(EventKeys key, Action<TData> handler) { }
    }
}

namespace PM.horizOn.Cloud.Core
{
    public static class HorizonApp
    {
        public static TestLog Log { get; } = new TestLog();
        public static TestEvents Events { get; } = new TestEvents();
        public static PM.horizOn.Cloud.Service.NetworkService Network { get; set; }
    }

    public sealed class TestLog
    {
        public void Info(string message) { }
        public void Warning(string message) { }
        public void Error(string message) { }
    }

    public sealed class TestEvents
    {
        private readonly List<EventKeys> _published = new List<EventKeys>();

        public object LastPayload { get; private set; }
        public void Publish<T>(EventKeys key, T data) { _published.Add(key); LastPayload = data; }
        public bool WasPublished(EventKeys key) => _published.Contains(key);
        public void Clear() => _published.Clear();
    }
}

namespace PM.horizOn.Cloud.Manager
{
    public static class HorizonAppleSignInBridge
    {
        public sealed class AppleAuthResult
        {
            public bool Success { get; set; }
            public string IdentityToken { get; set; }
            public string ErrorCode { get; set; }
            public string FirstName { get; set; }
            public string LastName { get; set; }
        }

        public static AppleAuthResult Result { get; set; }
        public static Task<AppleAuthResult> RequestSignIn() => Task.FromResult(Result);
    }
}

namespace PM.horizOn.Cloud.Service
{
    public sealed class NetworkService
    {
        public static NetworkService Instance { get; private set; }
        public Func<string, object, object> Respond { get; set; }
        public Func<string, object, Task<object>> RespondAsync { get; set; }
        public string SessionToken { get; private set; }
        public string ActiveHost { get; private set; }
        private string _apiKey = "statistics-project";
        internal long ContextGeneration { get; private set; }
        public string ApiKey { get => _apiKey; set { if (_apiKey != value) ContextGeneration++; _apiKey = value; } }
        public bool LastUseSessionToken { get; private set; }
        public int RequestCount { get; private set; }

        public NetworkService() => Instance = this;

        public async Task<NetworkResponse<T>> PostAsync<T>(string endpoint, object requestData, bool useSessionToken = false) where T : class
        {
            LastUseSessionToken = useSessionToken;
            RequestCount++;
            return (NetworkResponse<T>)(RespondAsync == null
                ? Respond(endpoint, requestData)
                : await RespondAsync(endpoint, requestData));
        }
        public Task<NetworkResponse<T>> GetAsync<T>(string endpoint, bool useSessionToken = false) where T : class
            => PostAsync<T>(endpoint, null, useSessionToken);
        // This boundary has no retry layer; expose the production once-only entry point as one delegate call.
        public Task<NetworkResponse<T>> PostOnceAsync<T>(string endpoint, object requestData = null, bool useSessionToken = false) where T : class
            => PostAsync<T>(endpoint, requestData, useSessionToken);

        public void SetSessionToken(string token) { if (SessionToken != token) ContextGeneration++; SessionToken = token; }
        public void ClearSessionToken() => SetSessionToken(null);
        public string GetSessionToken() => SessionToken;
        public void SetActiveHost(string host) { if (ActiveHost != host) ContextGeneration++; ActiveHost = host; }
        public string GetActiveHost() => ActiveHost;
        public string GetApiKey() => ApiKey;
    }

    public sealed class NetworkResponse<T> where T : class
    {
        public bool IsSuccess { get; private set; }
        public T Data { get; private set; }
        public string Error { get; private set; }
        public string ErrorBody { get; private set; }
        public long StatusCode { get; private set; }
        public string ErrorCode { get; private set; }

        public static NetworkResponse<T> Success(T data, long statusCode = 200)
            => new NetworkResponse<T> { IsSuccess = true, Data = data, StatusCode = statusCode };

        public static NetworkResponse<T> Failure(string error, long statusCode, string errorCode = null, string errorBody = null)
            => new NetworkResponse<T> { IsSuccess = false, Error = error, StatusCode = statusCode, ErrorCode = errorCode, ErrorBody = errorBody };
    }
}
