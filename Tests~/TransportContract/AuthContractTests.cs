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
