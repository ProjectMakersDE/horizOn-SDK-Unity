using System.Net;
using System.Text;
using PM.horizOn.Cloud.Core;
using PM.horizOn.Cloud.Enums;
using PM.horizOn.Cloud.Manager;
using PM.horizOn.Cloud.Objects.Network.Responses;
using PM.horizOn.Cloud.Service;
using UnityEngine;

internal static class AuthContractTests
{
    public static async Task Run()
    {
        const string missing = "{\"authStatus\":\"USER_NOT_FOUND\"}";
        PlayerPrefs.DeleteAll();
        var transport = new NetworkService();
        HorizonApp.Network = transport;
        var manager = new UserManager();
        manager.Init();
        HorizonAppleSignInBridge.Result = new HorizonAppleSignInBridge.AppleAuthResult
        {
            Success = true, IdentityToken = "fixture"
        };

        using (var listener = new HttpListener())
        using (var client = new HttpClient(new HttpClientHandler { UseProxy = false }))
        {
            const string host = "http://127.0.0.1:18595/";
            listener.Prefixes.Add(host);
            listener.Start();
            client.BaseAddress = new Uri(host);
            transport.RespondAsync = async (endpoint, request) =>
            {
                using var content = new StringContent(JsonUtility.ToJson(request), Encoding.UTF8, "application/json");
                using var reply = await client.PostAsync(endpoint, content);
                return NetworkResponse<AuthResponse>.Failure(reply.ReasonPhrase, (long)reply.StatusCode,
                    errorBody: await reply.Content.ReadAsStringAsync());
            };
            var signIn = manager.SignInApple("fixture");
            var context = await listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Check(context.Request.RawUrl == "/api/v1/app/user-management/signin", "signin route");
            context.Response.StatusCode = 404;
            context.Response.ContentType = "application/json";
            context.Response.Close(Encoding.UTF8.GetBytes(missing), false);
            Check(!await signIn && manager.LastAuthHttpStatus == 404 && manager.LastAuthStatus == "USER_NOT_FOUND",
                "loopback signin failure");
            transport.RespondAsync = null;
        }

        foreach (var (http, body, expected) in new (int, string, string)[]
        {
            (404, missing, "USER_NOT_FOUND"),
            (403, missing, "USER_NOT_FOUND"),
            (404, null, null), (404, "", null), (404, "USER_NOT_FOUND", null),
            (404, missing + "!", null), (404, "{\"authStatus\":false}", null),
            (404, "{\"authStatus\":\"  \"}", null),
            (404, "{\"authStatus\":\"reason USER_NOT_FOUND\"}", null),
            (404, "{\"nested\":" + missing + "}", null),
            (404, "{\"message\":\"USER_NOT_FOUND\"}", null),
            (404, "{\"authStatus\":\"OTHER\",\"authStatus\":\"USER_NOT_FOUND\"}", null),
            (404, "{\"authStatus\":\"USER_NOT_FOUND_OTHER\"}", "USER_NOT_FOUND_OTHER")
        })
        {
            HorizonApp.Events.Clear();
            transport.Respond = (endpoint, _) =>
            {
                Check(endpoint.EndsWith("/signin"), "unexpected signup");
                return NetworkResponse<AuthResponse>.Failure("USER_NOT_FOUND", http, "USER_NOT_FOUND", body);
            };
            bool positive = http == 404 && body == missing;
            Check(!(positive ? await manager.SignInApple("fixture") : await manager.SignInWithApple()), "failed signin");
            Check(manager.LastAuthHttpStatus == http && manager.LastAuthStatus == expected, "structured status");
            Check(HorizonApp.Events.WasPublished(EventKeys.UserSignInFailed) &&
                Equals(HorizonApp.Events.LastPayload, expected ?? "NETWORK_ERROR"), "signin event");
        }

        int calls = 0;
        transport.Respond = (endpoint, _) =>
        {
            Check(endpoint.EndsWith(++calls == 1 ? "/signin" : "/signup"), "Apple request order");
            return calls == 1 ? NetworkResponse<AuthResponse>.Failure(null, 404, null, missing)
                : NetworkResponse<AuthResponse>.Failure("ignored", 400, null, "{\"authStatus\":\"INVALID_APPLE_TOKEN\"}");
        };
        Check(!await manager.SignInWithApple() && calls == 2, "one signup for explicit missing account");
        Check(manager.LastAuthHttpStatus == 400 && manager.LastAuthStatus == "INVALID_APPLE_TOKEN" &&
            HorizonApp.Events.WasPublished(EventKeys.UserSignUpFailed) &&
            Equals(HorizonApp.Events.LastPayload, "INVALID_APPLE_TOKEN"), "signup event and status");
        Check(!await manager.SignInApple("") && manager.LastAuthStatus == null && manager.LastAuthHttpStatus == 0,
            "clear previous status on invalid input");
        transport.Respond = (_, _) => NetworkResponse<AuthResponse>.Success(new AuthResponse
            { authStatus = "AUTHENTICATED", userId = "fixture" }, 201);
        Check(await manager.SignUpApple("fixture") && manager.LastAuthStatus == "AUTHENTICATED" &&
            manager.LastAuthHttpStatus == 201, "success status");
        HorizonAppleSignInBridge.Result = null;
        PlayerPrefs.DeleteAll();
        Console.WriteLine("Apple auth status and registration contracts passed.");
    }

    private static void Check(bool valid, string message)
    {
        if (!valid) throw new Exception(message);
    }
}
