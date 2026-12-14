# horizOn-Server Unity SDK API Reference

## Overview

This document provides a comprehensive reference for all `/api/v1/app/**` endpoints in the horizOn-Server backend, including Unity SDK code examples for each endpoint.

**Base URL**: `https://horizon.pm`
**All endpoints require**: `X-API-Key` header for authentication
**Rate Limit**: per account, Free plan 10 requests/minute soft and 100 hard, higher on paid plans

## Table of Contents

1. [Authentication & Rate Limiting](#authentication--rate-limiting)
2. [User Management](#user-management)
3. [Gift Codes](#gift-codes)
4. [User Logs](#user-logs)
5. [User Feedback](#user-feedback)
6. [Remote Config](#remote-config)
7. [News](#news)
8. [Cloud Save](#cloud-save)
9. [Leaderboard](#leaderboard)
10. [Player Profile](#player-profile)
11. [Validated Actions](#validated-actions)
12. [Statistics](#statistics)
13. [Achievements](#achievements)
14. [Data Models](#data-models)
15. [Error Handling](#error-handling)

---

## Authentication & Rate Limiting

### Authentication Header
All endpoints require an API key:
```
X-API-Key: horizon_your-api-key-here
```

### Rate Limiting
- Counted **per account**, shared by all players. Free plan: soft limit **10**, hard limit **100** requests per minute. Paid plans have higher limits ([pricing](https://horizon.pm/pricing))
- Above the hard limit, requests return HTTP 429 with a `Retry-After` header
- Design API calls efficiently using caching

### Account Tiers
| Tier | Cloud Save | User Logs |
|------|------------|-----------|
| FREE | 1 KB | Not available |
| BASIC | 5 KB | Available |
| PRO | 20 KB | Available |
| ENTERPRISE | 250 KB | Available |

---

## User Management

Base path: `/api/v1/app/user-management`
**Manager**: `UserManager`

### 1. Sign Up

**Endpoint**: `POST /api/v1/app/user-management/signup`

Signup uses one transport attempt, including on timeout, 5xx or 429. The server creates the
anonymous identity, so a lost response must be reconciled rather than automatically creating
another account. Keep any existing anonymous token and restore that identity before signup.


**Description**: Create a new user account. Supports ANONYMOUS, EMAIL, and GOOGLE authentication.

**Request Body**:
```json
{
  "type": "EMAIL | ANONYMOUS | GOOGLE",
  "username": "string (max 30 chars, optional)",
  "email": "string (max 40 chars, required for EMAIL)",
  "password": "string (4-32 chars, required for EMAIL)",
  "anonymousToken": "string (max 32 chars, for ANONYMOUS)",
  "googleAuthorizationCode": "string (max 2000 chars, for GOOGLE)",
  "googleRedirectUri": "string (for GOOGLE, empty string for mobile apps)"
}
```

**Response (201 Created)**:
```json
{
  "userId": "uuid",
  "username": "string",
  "email": "string (nullable)",
  "isAnonymous": "boolean",
  "isVerified": "boolean",
  "anonymousToken": "string (nullable)",
  "createdAt": "ISO-8601 datetime"
}
```

**Error Responses**:
| Code | Cause | Solution |
|------|-------|----------|
| 400 | Invalid data or user exists | Check input, try different email |
| 401 | Invalid API key | Verify API key in config |
| 429 | Rate limit exceeded | Wait before retrying |

#### Unity SDK Usage

```csharp
using PM.horizOn.Cloud.Manager;

// Anonymous sign-up (recommended for new players)
bool success = await UserManager.Instance.SignUpAnonymous("GuestPlayer");

// Email sign-up
bool success = await UserManager.Instance.SignUpEmail(
    "user@example.com",
    "password123",
    "DisplayName"  // optional
);

// Google sign-up (requires Google Sign-In SDK)
bool success = await UserManager.Instance.SignUpGoogle(
    googleAuthorizationCode,   // from Google Sign-In SDK
    redirectUri: "",           // empty for mobile (Android/iOS)
    username: "DisplayName"    // optional
);

// Error handling
if (!success)
{
    HorizonApp.Log.Error("Sign-up failed - user may already exist");
}
```

---

### 2. Sign In

**Endpoint**: `POST /api/v1/app/user-management/signin`

**Description**: Authenticate an existing user.

**Request Body**:
```json
{
  "type": "EMAIL | ANONYMOUS | GOOGLE",
  "email": "string (for EMAIL)",
  "password": "string (for EMAIL)",
  "anonymousToken": "string (for ANONYMOUS)",
  "googleAuthorizationCode": "string (for GOOGLE)",
  "googleRedirectUri": "string (for GOOGLE, empty string for mobile apps)"
}
```

**Response (200 OK)**:
```json
{
  "userId": "uuid",
  "username": "string",
  "email": "string (nullable)",
  "accessToken": "string",
  "authStatus": "AUTHENTICATED",
  "message": "string (nullable)"
}
```

**Auth Status Values**:
| Status | HTTP Code | Meaning |
|--------|-----------|---------|
| AUTHENTICATED | 200 | Success |
| USER_NOT_FOUND | 404 | User doesn't exist |
| INVALID_CREDENTIALS | 401 | Wrong password/token |
| USER_NOT_VERIFIED | 403 | Email not verified |
| USER_DEACTIVATED | 403 | Account deactivated |

#### Unity SDK Usage

```csharp
using PM.horizOn.Cloud.Manager;

// Email sign-in
bool success = await UserManager.Instance.SignInEmail("user@example.com", "password123");

// Anonymous sign-in (with known token)
bool success = await UserManager.Instance.SignInAnonymous(savedToken);

// Restore anonymous session (uses cached token)
if (UserManager.Instance.HasCachedAnonymousToken())
{
    bool success = await UserManager.Instance.RestoreAnonymousSession();
}

// Safe guest start: restores a stored guest, else creates a new one.
// A failed restore (network error, timeout) never creates a new guest as a fallback.
bool signedIn = await UserManager.Instance.QuickSignInAnonymous("GuestPlayer");

// Google sign-in
bool success = await UserManager.Instance.SignInGoogle(
    googleAuthCode,    // from Google Sign-In SDK
    redirectUri: ""    // empty for mobile (Android/iOS)
);

// Check result and access user data
if (success && UserManager.Instance.IsSignedIn)
{
    var user = UserManager.Instance.CurrentUser;
    Debug.Log($"Welcome back, {user.DisplayName}!");
    Debug.Log($"User ID: {user.UserId}");
    Debug.Log($"Auth Type: {user.AuthType}");
}
else
{
    // Handle specific error cases
    HorizonApp.Log.Error("Sign-in failed - check credentials or verify email");
}
```

---

### 3. Check Authentication

**Endpoint**: `POST /api/v1/app/user-management/check-auth`

**Description**: Verify if session token is still valid.

**Request Body**:
```json
{
  "userId": "uuid",
  "sessionToken": "string"
}
```

**Response (200 OK)**:
```json
{
  "userId": "uuid (nullable)",
  "isAuthenticated": "boolean",
  "authStatus": "AUTHENTICATED | TOKEN_EXPIRED | INVALID_TOKEN | ...",
  "message": "string (nullable)"
}
```

#### Unity SDK Usage

```csharp
using PM.horizOn.Cloud.Manager;

// Call on game startup to validate saved session
bool isValid = await UserManager.Instance.CheckAuth();

if (isValid)
{
    Debug.Log("Session restored successfully");
    // Proceed with authenticated user
}
else
{
    Debug.Log("Session expired - require re-authentication");
    // Show login UI
}
```

---

### 4. Verify Email

**Endpoint**: `POST /api/v1/app/user-management/verify-email`

**Description**: Verify email address using token from email link.

**Request Body**:
```json
{
  "token": "string (max 256 chars)"
}
```

**Response**: 200 OK on success, 400 on invalid/expired token

#### Unity SDK Usage

```csharp
using PM.horizOn.Cloud.Manager;

// Extract token from deep link URL
string verificationToken = ExtractTokenFromDeepLink(url);

bool success = await UserManager.Instance.VerifyEmail(verificationToken);

if (success)
{
    Debug.Log("Email verified successfully!");
}
else
{
    Debug.Log("Verification failed - token may be expired");
}
```

---

### 5. Forgot Password

**Endpoint**: `POST /api/v1/app/user-management/forgot-password`

**Description**: Request password reset email. Always returns success to prevent email enumeration.

**Request Body**:
```json
{
  "email": "string (max 254 chars)"
}
```

**Response**: 200 OK (always)

#### Unity SDK Usage

```csharp
using PM.horizOn.Cloud.Manager;

bool success = await UserManager.Instance.ForgotPassword("user@example.com");

// Always show generic message (for security)
Debug.Log("If an account exists, a password reset email has been sent.");
```

---

### 6. Reset Password

**Endpoint**: `POST /api/v1/app/user-management/reset-password`

**Description**: Set new password using reset token from email.

**Request Body**:
```json
{
  "token": "string (max 256 chars)",
  "newPassword": "string (4-128 chars)"
}
```

**Response**: 200 OK on success, 400 on invalid token

#### Unity SDK Usage

```csharp
using PM.horizOn.Cloud.Manager;

// Extract token from deep link
string resetToken = ExtractTokenFromDeepLink(url);
string newPassword = passwordInput.text;

// Validate password length client-side
if (newPassword.Length < 4 || newPassword.Length > 128)
{
    Debug.LogError("Password must be 4-128 characters");
    return;
}

bool success = await UserManager.Instance.ResetPassword(resetToken, newPassword);

if (success)
{
    Debug.Log("Password reset successfully - please sign in");
}
else
{
    Debug.Log("Reset failed - token may be expired");
}
```

---

### 7. Change Name

**Endpoint**: `POST /api/v1/app/user-management/change-name`

**Description**: Update display name for authenticated user.

**Request Body**:
```json
{
  "userId": "uuid",
  "sessionToken": "string",
  "newName": "string (1-50 chars)"
}
```

**Response (200 OK)**:
```json
{
  "isAuthenticated": "boolean",
  "authStatus": "AUTHENTICATED | TOKEN_EXPIRED | ...",
  "message": "string (nullable)"
}
```

#### Unity SDK Usage

```csharp
using PM.horizOn.Cloud.Manager;

// Requires user to be signed in
if (!UserManager.Instance.IsSignedIn)
{
    Debug.LogError("Must be signed in to change name");
    return;
}

bool success = await UserManager.Instance.ChangeName("NewDisplayName");

if (success)
{
    Debug.Log($"Name changed to: {UserManager.Instance.CurrentUser.DisplayName}");
}
else
{
    Debug.Log("Name change failed - session may have expired");
}
```

---

### Link Account

**Endpoint**: `POST /api/v1/app/user-management/link`

**Description**: Add EMAIL, GOOGLE, APPLE or STEAM to the signed-in account and keep the same user ID. A guest (anonymous) account becomes that account type, its anonymous token is deleted on the server and by the SDK. A non guest account keeps its sign in method and gains the provider. The session token keeps working. Errors carry an `authStatus`: `PROVIDER_ALREADY_SET` (409, the user has this provider), `PROVIDER_ALREADY_LINKED` (409, another user owns it), 401 (invalid session), 400 (weak password, bad token, `APPLE_NOT_CONFIGURED`, `INVALID_APPLE_TOKEN`) and the Steam statuses of Steam Sign In.

**Request Body**: `userId`, `sessionToken`, `type` (`EMAIL | GOOGLE | APPLE | STEAM`), plus `email` and `password` (EMAIL), `googleAuthorizationCode` and `googleRedirectUri` (GOOGLE), `appleIdentityToken` (APPLE) or `steamTicket` (STEAM).

**Response (200 OK)**: `authStatus` is `USER_NOT_VERIFIED` for EMAIL (verification mail sent) and `AUTHENTICATED` for GOOGLE, APPLE and STEAM. STEAM adds `steamId`.

#### Unity SDK Usage

```csharp
using PM.horizOn.Cloud.Manager;

// Requires a signed-in account (guest or non guest)
bool linked = await UserManager.Instance.LinkEmail("user@example.com", "password");
// bool linked = await UserManager.Instance.LinkGoogle(googleAuthorizationCode, redirectUri);
// bool linked = await UserManager.Instance.LinkApple(identityToken);
// SteamAuthResult steam = await UserManager.Instance.LinkSteam(ticketHex); // steam.ErrorCode, steam.SteamId

if (linked)
{
    var user = UserManager.Instance.CurrentUser; // same UserId, IsAnonymous == false
}
// Events: EventKeys.UserLinkRequested, UserLinkSuccess, UserLinkFailed (authStatus or error string)
```

---

### Steam Sign In

**Endpoint**: `POST /api/v1/app/user-management/signin` with `type: STEAM`

**Request Body**: `type`, `steamTicket` (hex from `GetAuthTicketForWebApi("horizon")`, 1 to 4096 characters), `createIfMissing` (the SDK sends `true` by default), optional `displayName` (used only when the user is created).

**Response (200 OK)**: the sign in response plus `created` and `steamId`.

**Errors** (`authStatus`): `INVALID_STEAM_TICKET` (401), `STEAM_NOT_CONFIGURED` (400), `STEAM_NOT_OWNED` (403), `STEAM_UNAVAILABLE` (503, nothing created), `USER_NOT_FOUND` (404, only with `createIfMissing: false`). Against a simpleServer the SDK reports `NOT_SUPPORTED`.

#### Unity SDK Usage

```csharp
using PM.horizOn.Cloud.Core;
using PM.horizOn.Cloud.Manager;

// ticketHex: Steamworks.NET SteamUser.GetAuthTicketForWebApi(HorizonSteam.TicketIdentity), bytes as hex.
// Request a fresh ticket for every call. The SDK sends it once and never retries.
SteamAuthResult result = await UserManager.Instance.SignInSteam(ticketHex, displayName: personaName);
if (result.IsSuccess)
{
    Debug.Log($"{result.UserId} {result.SteamId} created: {result.Created}"); // CurrentUser.AuthType == "STEAM"
}
else
{
    Debug.LogError(result.ErrorCode); // SteamErrorCodes.*
}
```

---

## Gift Codes

Base path: `/api/v1/app/gift-codes`
**Manager**: `GiftCodeManager`

### 8. Redeem Gift Code

**Endpoint**: `POST /api/v1/app/gift-codes/redeem`

**Description**: Redeem a promotional code for rewards.

**Headers**: `X-API-Key` and `Authorization: Bearer <accessToken>` of the signed-in player. The SDK sends the
current session automatically. The server only redeems for the player who owns that session.

**Request Body**:
```json
{
  "code": "string (max 50 chars)",
  "userId": "uuid",
  "idempotencyId": "optional stable ID, 1–128 nonblank characters"
}
```

**Response (200 OK)**:
```json
{
  "success": "boolean",
  "message": "string",
  "giftData": "string (JSON with rewards)",
  "grantedUnlocks": ["string (cosmetic ID)"],
  "grantedValues": [{"key": "gold", "amount": 50}],
  "playerValues": "full PlayerValuesState or null",
  "replayed": false
}
```

`grantedUnlocks` lists the cosmetic IDs from the code's `grants` that the player owns after
this redemption (newly unlocked or owned before), `[]` when the code grants nothing. See
[Player Profile](#player-profile). When it is not empty, the SDK drops the cached
`PlayerProfileManager.CurrentProfile`, so the next `GetProfile()` shows the unlock.

`Redeem(code)` remains supported and makes only one transport attempt, because the server
creates a new redemption ID when the caller omits it. The two-argument overload rejects a null/empty/blank ID before HTTP; it never silently selects
legacy behavior. `Redeem(code, idempotencyId)` preserves your supplied ID
on transport retries; create and durably save it together with the **original code** before
the first request. Reuse that exact pair after a timeout. Do not replace an unresolved
intent or automatically retry permanent 4xx errors. `LastErrorCode` exposes the server code,
`SESSION_REQUIRED`, `INVALID_REQUEST`, `INVALID_RESPONSE`, `STALE_RESPONSE` or an `HTTP_` status when the legacy
nullable return value is null.

`grantedValues` contains the original grant, including on a replay. The manager replaces
`PlayerValuesManager.CurrentState` using the authoritative `playerValues` snapshot before
publishing `GiftCodeRedeemed`. Never add `grantedValues` to balances locally. State adoption
rejects an older revision, definition or server clock and a changed session/project/host or
cleared values cache. Pure giftData responses without a player-values snapshot remain valid
after an unrelated values-cache clear. Scope/session changes still invalidate every response.
The returned snapshot is isolated from the manager cache. Old servers
that omit the new fields produce `[]`, `null`, and `false` respectively.

Import the Examples sample for `GiftCodesExample` and `GiftCodeSampleStore`: startup restores
an existing anonymous identity without silently replacing it, while explicit UI actions save
one UUID per redemption and retain uncertain outcomes. Pending storage belongs to the game,
is scoped to project/player, and survives regional host changes. Connect separate UI buttons
to `RedeemConfiguredCode()` and `RetryPendingRedemption()`; startup does not redeem a code.
Persist the intent atomically in your game's own durable storage for production integration.


**Example giftData**:
```json
{
  "gold": 100,
  "crystals": 50,
  "items": ["sword", "shield"],
  "grants": ["badge.supporter"]
}
```

**Error Responses**:
| Code | Cause |
|------|-------|
| 400 | Invalid/expired/already redeemed |
| 401 | Session missing, invalid or expired (sign in again) |
| 403 | Code doesn't belong to API key, or the session belongs to another player |
| 404 | Code not found |
| 409 | `UNLOCK_LIMIT_REACHED`: the player would hold more than 25 unlocks; the code is not used up |

#### Unity SDK Usage

```csharp
using PM.horizOn.Cloud.Manager;

// Requires user to be signed in
if (!UserManager.Instance.IsSignedIn)
{
    Debug.LogError("Must be signed in to redeem codes");
    return;
}

var result = await GiftCodeManager.Instance.Redeem("SUMMER2024");

if (result != null && result.success)
{
    Debug.Log("Code redeemed successfully!");

    // Parse rewards from giftData (JSON string)
    if (!string.IsNullOrEmpty(result.giftData))
    {
        // Parse JSON and grant rewards
        var rewards = JsonUtility.FromJson<RewardsData>(result.giftData);
        GrantRewards(rewards);
    }

    // Cosmetics unlocked by the code (player profile)
    foreach (var cosmeticId in result.grantedUnlocks)
    {
        Debug.Log($"Unlocked: {cosmeticId}");
    }
}
else
{
    // Redeem returns null on failure; details are in the SDK log.
    // Common causes:
    // - "Code already redeemed"
    // - "Code expired"
    // - "Code not found"
    Debug.Log("Redemption failed");
}
```

---

### 9. Validate Gift Code

**Endpoint**: `POST /api/v1/app/gift-codes/validate`

**Description**: Check if code is valid without redeeming.

**Request Body**:
```json
{
  "code": "string (max 50 chars)",
  "userId": "uuid"
}
```

**Response (200 OK)**:
```json
{
  "valid": "boolean"
}
```

#### Unity SDK Usage

```csharp
using PM.horizOn.Cloud.Manager;

// Validate before showing redeem confirmation
bool? isValid = await GiftCodeManager.Instance.Validate("SUMMER2024");

if (isValid == null)
{
    Debug.Log("Validation request failed");
}
else if (isValid == true)
{
    Debug.Log("Code is valid - show redemption UI");
}
else
{
    Debug.Log("Code is invalid, expired, or already redeemed");
}
```

---

## User Logs

Base path: `/api/v1/app/user-logs`
**Manager**: `UserLogManager`

> **Note**: User Logs are NOT available for FREE tier accounts.

### 10. Create User Log

**Endpoint**: `POST /api/v1/app/user-logs/create`

**Description**: Create server-side log entry for analytics/debugging.

**Request Body**:
```json
{
  "message": "string (max 1000 chars)",
  "errorCode": "string (max 50 chars, optional)",
  "type": "INFO | WARN | ERROR",
  "userId": "uuid"
}
```

**Response (201 Created)**:
```json
{
  "id": "uuid",
  "createdAt": "ISO-8601 datetime"
}
```

**Error Responses**:
| Code | Cause |
|------|-------|
| 400 | Invalid request |
| 403 | FREE tier or user mismatch |
| 429 | Rate limit exceeded |

#### Unity SDK Usage

```csharp
using PM.horizOn.Cloud.Manager;
using PM.horizOn.Cloud.Enums;

// Requires user to be signed in
if (!UserManager.Instance.IsSignedIn)
{
    return; // Silently skip if not authenticated
}

// Convenience methods
await UserLogManager.Instance.Info("Player completed tutorial");
await UserLogManager.Instance.Warn("Low memory detected");
await UserLogManager.Instance.Error("Failed to load asset", errorCode: "ASSET_001");

// Generic method with full control
var result = await UserLogManager.Instance.CreateLog(
    LogType.ERROR,
    "Critical error occurred",
    errorCode: "CRITICAL_001"
);

if (result != null)
{
    Debug.Log($"Log created: {result.Id} at {result.CreatedAt}");
}
else
{
    // Common failure: FREE tier account
    Debug.Log("Logging failed - may require PRO tier");
}
```

**Best Practices**:
- Use sparingly (counts against rate limit)
- Log only significant events
- Message auto-truncates at 1000 characters
- Error code auto-truncates at 50 characters

---

## User Feedback

Base path: `/api/v1/app/user-feedback`
**Manager**: `FeedbackManager`

### 11. Submit Feedback

**Endpoint**: `POST /api/v1/app/user-feedback/submit`

**Description**: Submit user feedback (bugs, features, general).

**Request Body**:
```json
{
  "title": "string (1-100 chars)",
  "message": "string (1-2048 chars)",
  "userId": "uuid"
}
```

**Response (200 OK)**: `"ok"`

**Error Responses**:
| Code | Cause |
|------|-------|
| 400 | Validation errors |
| 403 | Feedback limit exceeded |

#### Unity SDK Usage

```csharp
using PM.horizOn.Cloud.Manager;

// Bug report (auto-includes device info)
bool success = await FeedbackManager.Instance.ReportBug(
    title: "Game crashes on level 5",
    message: "The game crashes when opening the inventory on level 5. " +
             "Steps to reproduce: 1. Start level 5, 2. Open inventory, 3. Crash",
    email: "player@example.com"  // optional
);

// Feature request
bool success = await FeedbackManager.Instance.RequestFeature(
    title: "Add dark mode",
    message: "Please add a dark mode option for the UI to reduce eye strain"
);

// General feedback
bool success = await FeedbackManager.Instance.SendGeneral(
    title: "Great game!",
    message: "Really enjoying the gameplay, keep up the good work!"
);

// Full control method
bool success = await FeedbackManager.Instance.Submit(
    title: "Custom feedback",
    category: "SUPPORT",
    message: "Need help with my account",
    email: "user@example.com",
    includeDeviceInfo: true  // Captures Unity version, OS, device model, etc.
);

if (success)
{
    Debug.Log("Feedback submitted - thank you!");
}
else
{
    Debug.Log("Failed to submit feedback");
}
```

**Device Info Captured** (when `includeDeviceInfo: true`):
- Unity version
- Operating system
- Device model
- Graphics device

---

## Remote Config

Base path: `/api/v1/app/remote-config`
**Manager**: `RemoteConfigManager`

### 12. Get Config Value

**Endpoint**: `GET /api/v1/app/remote-config/{configKey}`

**Description**: Get single configuration value.

**Response (200 OK)**:
```json
{
  "configKey": "string",
  "configValue": "string (nullable)",
  "found": "boolean"
}
```

#### Unity SDK Usage

```csharp
using PM.horizOn.Cloud.Manager;

// Get single config (cached by default)
string value = await RemoteConfigManager.Instance.GetConfig("welcome_message");

// Force fresh fetch
string value = await RemoteConfigManager.Instance.GetConfig("welcome_message", useCache: false);
```

---

### 13. Get All Config Values

**Endpoint**: `GET /api/v1/app/remote-config/all`

**Description**: Get all configurations as key-value map.

**Response (200 OK)**:
```json
{
  "configs": {
    "game.max_level": "100",
    "game.daily_reward": "500"
  },
  "total": 2
}
```

#### Unity SDK Usage

```csharp
using PM.horizOn.Cloud.Manager;

// Get all configs (recommended at startup)
var configs = await RemoteConfigManager.Instance.GetAllConfigs();

if (configs != null)
{
    foreach (var kvp in configs)
    {
        Debug.Log($"{kvp.Key}: {kvp.Value}");
    }
}

// Type-safe getters with defaults
string welcome = await RemoteConfigManager.Instance.GetString("welcome_message", "Welcome!");
int maxLives = await RemoteConfigManager.Instance.GetInt("max_lives", 3);
float speed = await RemoteConfigManager.Instance.GetFloat("player_speed", 1.0f);
bool featureOn = await RemoteConfigManager.Instance.GetBool("new_feature", false);

// Clear cache to force refresh
RemoteConfigManager.Instance.ClearCache();
```

**Best Practices**:
- Load all configs at startup (1 request vs. N requests)
- Use caching (`useCache: true` default)
- Provide sensible default values

---

## News

Base path: `/api/v1/app/news`
**Manager**: `NewsManager`

### 14. Load News

**Endpoint**: `GET /api/v1/app/news`

**Query Parameters**:
- `limit` (optional): 0-100, default 20
- `languageCode` (optional): ISO 639-1 code (e.g., "en", "de")

**Response (200 OK)**:
```json
[
  {
    "id": "uuid",
    "title": "string",
    "message": "string",
    "releaseDate": "ISO-8601 datetime",
    "languageCode": "string"
  }
]
```

#### Unity SDK Usage

```csharp
using PM.horizOn.Cloud.Manager;

// Load news (cached for 5 minutes)
var news = await NewsManager.Instance.LoadNews();

// Load with parameters
var news = await NewsManager.Instance.LoadNews(
    limit: 10,
    languageCode: "en",
    useCache: false  // Force fresh fetch
);

if (news != null)
{
    foreach (var item in news)
    {
        Debug.Log($"[{item.ReleaseDate}] {item.Title}");
        Debug.Log(item.Message);
    }
}

// Get specific news from cache
var specificNews = NewsManager.Instance.GetNewsById("news-uuid-123");

// Clear cache
NewsManager.Instance.ClearCache();
```

**Caching**: News is cached for 5 minutes (300 seconds) by default.

---

## Cloud Save

Base path: `/api/v1/app/cloud-save`
**Manager**: `CloudSaveManager`

All save and load operations require the signed-in player's Bearer session in addition
to the API key. The SDK sends it automatically and rejects missing or mismatched sessions
before making a request.

### 15. Save Cloud Data

**Endpoint**: `POST /api/v1/app/cloud-save/save`

**Request Body (JSON mode)**:
```json
{
  "userId": "uuid",
  "saveData": "string (UTF-8, max 300,000 chars)"
}
```

**Request Body (Binary mode)**:
- Query: `?userId={uuid}`
- Content-Type: `application/octet-stream`
- Body: Raw bytes

**Optional header**: `If-Match: <revision>` (a plain number). The save is only written while the
stored save is still at that revision, `0` for an empty slot. `Save(data, expectedRevision)` and
`SaveBytes(data, expectedRevision)` send it. `Save(data)` and `SaveBytes(data)` do not.

**Response (200 OK)**:
```json
{
  "success": "boolean",
  "dataSizeBytes": "integer",
  "revision": "integer (new revision, 1 after the first save)"
}
```

**Size Limits by Tier**:
| Tier | Limit |
|------|-------|
| FREE | 1,000 bytes |
| BASIC | 5,000 bytes |
| PRO | 20,000 bytes |
| ENTERPRISE | 250,000 bytes |

**Error Responses**:
| Code | Cause |
|------|-------|
| 400 | Invalid request |
| 401 | Missing or invalid player session |
| 403 | Size limit exceeded |
| 409 | The save changed since the `If-Match` revision (another device saved first) |
| 429 | Rate limit exceeded |

---

### 16. Load Cloud Data

**Endpoint**: `POST /api/v1/app/cloud-save/load`

**Request Body**:
```json
{
  "userId": "uuid"
}
```

JSON and binary loading use the same JSON request body. For binary loading,
`LoadBytes()` sends `Accept: application/octet-stream`. The response contains raw bytes
on HTTP 200, or HTTP 204 when no save exists (`LoadBytes()` returns `null`).

**Response (200 OK)**:
```json
{
  "found": "boolean",
  "saveData": "string (nullable)"
}
```

**Response header**: `X-Cloud-Save-Revision: <revision>` on JSON, binary and 204 responses,
`0` for an empty slot. `LoadSnapshot()` and `LoadBytesSnapshot()` return it as `Revision`; a
missing header gives `Revision == null` (unknown, not an empty slot). WebGL builds can read it
because the server exposes it through CORS.

#### Unity SDK Usage

```csharp
using PM.horizOn.Cloud.Manager;

// Define your save data structure
[System.Serializable]
public class GameSaveData
{
    public int Level;
    public int Coins;
    public List<string> UnlockedItems;
    public string LastSaved;
}

// SAVE - Object serialization (recommended)
var saveData = new GameSaveData
{
    Level = 10,
    Coins = 5000,
    UnlockedItems = new List<string> { "sword", "shield" },
    LastSaved = System.DateTime.UtcNow.ToString("O")
};

bool saved = await CloudSaveManager.Instance.SaveObject(saveData);

if (saved)
{
    Debug.Log("Game saved to cloud!");
}
else
{
    // Handle errors
    Debug.LogError("Save failed - check size limits or authentication");
}

// LOAD - Object deserialization
var loaded = await CloudSaveManager.Instance.LoadObject<GameSaveData>();

if (loaded != null)
{
    Debug.Log($"Loaded: Level {loaded.Level}, Coins {loaded.Coins}");
}
else
{
    // No save found - use defaults
    Debug.Log("No cloud save found, starting fresh");
    loaded = new GameSaveData { Level = 1, Coins = 0 };
}

// RAW STRING methods
await CloudSaveManager.Instance.Save(jsonString);
string json = await CloudSaveManager.Instance.Load();

// BINARY methods (for custom formats, compressed data)
await CloudSaveManager.Instance.SaveBytes(binaryData);
byte[] bytes = await CloudSaveManager.Instance.LoadBytes();
```

#### Saving From Several Devices

`Save`, `SaveBytes` and `SaveObject` overwrite unconditionally. When the same player plays on
several devices, use the revision methods so a newer save is never overwritten silently:

| Method | Returns |
|--------|---------|
| `LoadSnapshot()` | `CloudSaveSnapshot<string>`: `IsSuccess`, `Found`, `Data`, `Revision` (`long?`), `Error`, `StatusCode` |
| `LoadBytesSnapshot()` | `CloudSaveSnapshot<byte[]>`, the same fields |
| `Save(string data, long expectedRevision)` | `CloudSaveWriteResult`: `Status` (`Saved`, `Conflict`, `Failed`), `IsSuccess`, `IsConflict`, `Revision` (new, `long?`), `DataSizeBytes`, `Error`, `StatusCode` |
| `SaveBytes(byte[] data, long expectedRevision)` | `CloudSaveWriteResult` |

The flow: load a snapshot, save with its `Revision`, keep the new `Revision` of the result for the
next save. On `Conflict` (HTTP 409) another device saved first and nothing was written: load a new
snapshot, merge or let the player choose, then save with the new revision.

```csharp
var snapshot = await CloudSaveManager.Instance.LoadSnapshot();
if (!snapshot.IsSuccess || !snapshot.HasRevision)
{
    return; // failed, or no revision from the server: unknown state, do not treat it as empty
}

var save = snapshot.Found ? JsonUtility.FromJson<GameSaveData>(snapshot.Data) : new GameSaveData();
save.Coins += 100;

var result = await CloudSaveManager.Instance.Save(JsonUtility.ToJson(save), snapshot.Revision.Value);
switch (result.Status)
{
    case CloudSaveWriteStatus.Saved:
        Debug.Log($"Saved at revision {result.Revision}");
        break;
    case CloudSaveWriteStatus.Conflict:
        // Another device saved first: reload, merge or ask the player, then save again
        break;
    case CloudSaveWriteStatus.Failed:
        Debug.LogError(result.Error);
        break;
}
```

Rules:
- Revision `0` is an empty slot: `Save(data, 0)` only succeeds when there is no save yet.
- `Revision == null` means the server sent no revision (for example a self-hosted simpleServer,
  which does not detect conflicts). It is unknown, not an empty slot.
- A conflict is reported to the game. The SDK never retries or overwrites it automatically.
- A negative `expectedRevision` is rejected before sending.

**Best Practices**:
- Save on natural breakpoints (level complete, quit game)
- Don't save on every frame or minor change
- Check save size against tier limits
- Use `[System.Serializable]` attribute on data classes

---

## Leaderboard

Base path: `/api/v1/app/leaderboard`
**Manager**: `LeaderboardManager`

### 17. Submit Score

**Endpoint**: `POST /api/v1/app/leaderboard/submit`

**Description**: Submit score (only updates if higher than previous).

**Headers**: `X-API-Key` and `Authorization: Bearer <accessToken>` of the signed-in player (sent by the SDK).

**Request Body**:
```json
{
  "userId": "uuid",
  "score": "long (>= 0)"
}
```

There is no `metadata` field: the server never stored score metadata. The `metadata`
parameter of `SubmitScore(long score, string metadata = null, string boardKey = null)` is
deprecated, ignored and not sent. It stays only for source compatibility and will be removed
in the next major version. Pass a board key as a named argument: `SubmitScore(12500, boardKey: "weekly")`.

**Response**: 200 OK on success

**Error Responses**:
| Code | Cause |
|------|-------|
| 400 | Invalid request |
| 403 | Entry limit exceeded |
| 403 | `VALIDATED_SUBMIT_REQUIRED`: the board only accepts validated runs (see [Validated Actions](#validated-actions)); nothing is written |
| 403 | `PLAYER_BANNED`: the player is banned from this board; nothing is written, not retried |

On failure `LeaderboardManager.Instance.LastErrorCode` holds the server `code` (for example
`VALIDATED_SUBMIT_REQUIRED` or `PLAYER_BANNED`), `SESSION_REQUIRED` without a signed-in player, or an HTTP
fallback code. `ListBoards()` returns `validatedOnly` (bool) and `scoreMode` (`BEST` or `SUM`, null on
older servers, see `LeaderboardScoreModes` and `IsSumMode`) for every board. A `SUM` board adds every
accepted validated score of the period. A reward status carries `basis` (`RANK`, `SCORE` or `BOTH`,
see `LeaderboardRewardBases`) and `scoreTier` (index of the highest score tier reached, -1 when none).

#### Unity SDK Usage

```csharp
using PM.horizOn.Cloud.Manager;

// Submit score (only saves if higher than previous best)
bool submitted = await LeaderboardManager.Instance.SubmitScore(12500);

if (submitted)
{
    Debug.Log("Score submitted!");
    // Clear leaderboard cache to see updated rankings
    LeaderboardManager.Instance.ClearCache();
}
else
{
    Debug.Log("Score submission failed");
}

// Submit to a named board of a multi-board leaderboard
bool weekly = await LeaderboardManager.Instance.SubmitScore(12500, boardKey: "weekly");
```

---

### 18. Get Top Entries

**Endpoint**: `GET /api/v1/app/leaderboard/top`

**Query Parameters**:
- `userId` (required): UUID
- `limit` (optional): max 100, default 100

**Response (200 OK)**:
```json
{
  "entries": [
    {
      "position": 1,
      "username": "string",
      "score": 1000,
      "profile": { "avatarId": "avatar.zombie_07", "frameId": null, "badges": ["badge.supporter"] }
    }
  ]
}
```

Every entry carries the player's `profile` (see [Player Profile](#player-profile)). In Unity
`entry.profile` is never null; JSON `null` IDs read as `""`, check `HasAvatar` / `HasFrame`.

#### Unity SDK Usage

```csharp
using PM.horizOn.Cloud.Manager;

// Get top 10 players (cached by default)
var topPlayers = await LeaderboardManager.Instance.GetTop(10);

if (topPlayers != null)
{
    foreach (var entry in topPlayers)
    {
        Debug.Log($"#{entry.position} {entry.username}: {entry.score}");
        if (entry.profile.HasAvatar)
        {
            // Map entry.profile.avatarId to your sprite; unknown IDs count as "not set"
        }
    }
}

// Force fresh fetch
var topPlayers = await LeaderboardManager.Instance.GetTop(10, useCache: false);
```

---

### 19. Get User Rank

**Endpoint**: `GET /api/v1/app/leaderboard/rank`

**Query Parameters**:
- `userId` (required): UUID

**Response (200 OK)**:
```json
{
  "position": 42,
  "username": "string",
  "score": 1000,
  "profile": { "avatarId": null, "frameId": null, "badges": [] }
}
```

**Error Response**: 404 if user has no entry

#### Unity SDK Usage

```csharp
using PM.horizOn.Cloud.Manager;

var myRank = await LeaderboardManager.Instance.GetRank();

if (myRank != null)
{
    Debug.Log($"Your rank: #{myRank.position}");
    Debug.Log($"Your score: {myRank.score}");
    Debug.Log($"Username: {myRank.username}");
    Debug.Log($"Avatar: {(myRank.profile.HasAvatar ? myRank.profile.avatarId : "(none)")}");
}
else
{
    Debug.Log("You haven't submitted a score yet");
}
```

---

### 20. Get Entries Around User

**Endpoint**: `GET /api/v1/app/leaderboard/around`

**Query Parameters**:
- `userId` (required): UUID
- `range` (optional): entries above/below, default 10

**Response (200 OK)**:
```json
{
  "entries": [
    { "position": 8, "username": "Player8", "score": 950, "profile": { "avatarId": "avatar.zombie_07", "frameId": null, "badges": [] } },
    { "position": 9, "username": "CurrentUser", "score": 920, "profile": { "avatarId": null, "frameId": null, "badges": [] } },
    { "position": 10, "username": "Player10", "score": 900, "profile": { "avatarId": null, "frameId": "frame.gold", "badges": ["badge.supporter"] } }
  ]
}
```

#### Unity SDK Usage

```csharp
using PM.horizOn.Cloud.Manager;

// Get players around your position (5 above, 5 below)
var nearby = await LeaderboardManager.Instance.GetAround(5);

if (nearby != null)
{
    foreach (var entry in nearby)
    {
        string marker = entry.username == UserManager.Instance.CurrentUser.DisplayName
            ? " <-- YOU" : "";
        Debug.Log($"#{entry.position} {entry.username}: {entry.score}{marker}");
    }
}
else
{
    Debug.Log("You haven't submitted a score yet");
}

// Force fresh fetch
var nearby = await LeaderboardManager.Instance.GetAround(5, useCache: false);
```

---

### Scoring Periods and Rank Rewards

Boards with a weekly or monthly schedule keep the standings of the current and the previous
period and can pay player values to ranks of the previous period.

**Reads**: `GET /api/v1/app/leaderboards/{boardKey}/top|rank|around?...&period=previous`.
Without `period` the current period is read. Responses carry `period: {start, end}` (ISO 8601,
UTC) for scheduled boards. Without a previous period the server answers `404` with code
`NO_PREVIOUS_PERIOD`.

**Board list**: every scheduled board in `GET /api/v1/app/leaderboards` carries
`period: {type, weekday, monthDay, hour, current, previous, rewards, previousRewards, nextRewards, tieRule}`.

**Reward status**: `GET /api/v1/app/leaderboards/{boardKey}/reward?userId=` (Bearer session)
returns `{status, period, rank, values, finalAt, claimableUntil, claimedAt}` with `status` one of
`NONE`, `PENDING`, `AVAILABLE`, `CLAIMED`.

**Claim**: `POST /api/v1/app/leaderboards/{boardKey}/reward/claim` with body `{"userId": "..."}`
(Bearer session) returns `{reward, alreadyClaimed, playerValues}`. Errors: `404 NO_REWARD`,
`409 REWARD_NOT_FINAL`, `409 REWARD_CONFLICT`, `429` (retried by the SDK).

#### Unity SDK Usage

```csharp
using PM.horizOn.Cloud.Enums;
using PM.horizOn.Cloud.Manager;
using PM.horizOn.Cloud.Objects.Network.Responses;

var boards = await LeaderboardManager.Instance.ListBoards();
var weekly = boards?.Find(b => b.key == "weekly");
if (weekly?.period != null)
{
    Debug.Log($"{weekly.period.type}, ends {weekly.period.current?.end}");
}

var lastWeek = await LeaderboardManager.Instance.GetTop(10, boardKey: "weekly", period: LeaderboardPeriod.Previous);
var myLastRank = await LeaderboardManager.Instance.GetRank("weekly", LeaderboardPeriod.Previous);

LeaderboardRewardResult reward = await LeaderboardManager.Instance.GetReward("weekly");
if (reward.IsSuccess && reward.Data.status == LeaderboardRewardStatuses.Available)
{
    LeaderboardRewardClaimResult claim = await LeaderboardManager.Instance.ClaimReward("weekly");
    if (claim.IsSuccess)
    {
        // Balances after the claim, also in PlayerValuesManager.Instance.CurrentState
        var balances = claim.Data.playerValues.values;
        // false: the local player values changed in flight and were left alone, reload them
        bool applied = claim.Data.playerValuesApplied;
    }
    else if (claim.ErrorCode == LeaderboardErrorCodes.RewardConflict)
    {
        // A parallel claim; claiming again is safe and never credits twice
    }
}
```

A validated run whose period standings are already final is refused with `409 PERIOD_CLOSED`
(`ValidatedActionsErrorCodes.PeriodClosed`); discard the run.

---

## Player Profile

Base path: `/api/v1/app/player-profile`
**Manager**: `PlayerProfileManager`

Leaderboards show an avatar, an optional frame and up to 3 badges next to name and score.
Each API key has a cosmetics catalog, maintained in the horizOn Dashboard: every entry has an
ID, a type (`avatar`, `frame`, `badge`) and `locked`. Free entries can be selected by every
player, locked entries only after an unlock (gift code with `grants`, or the Dashboard). The
server stores IDs only; the game maps them to its own assets and treats unknown IDs as "not set".

**Headers** (both endpoints): `X-API-Key` and `Authorization: Bearer <accessToken>` of the
signed-in player. The SDK sends the current session automatically. Without a signed-in player
both methods fail locally (no request) with `LastErrorCode = "SESSION_REQUIRED"`.

**Cosmetic ID format**: 1 to 32 characters, `^[a-z0-9][a-z0-9._-]{0,31}$`.

### 21. Get Player Profile

**Endpoint**: `GET /api/v1/app/player-profile?userId={uuid}`

**Description**: Profile, unlocks and the full catalog of the API key with an `available`
flag per entry, so a game builds its picker from one call.

**Response (200 OK)**:
```json
{
  "userId": "0d7e...",
  "profile": { "avatarId": "avatar.zombie_07", "frameId": null, "badges": ["badge.supporter"] },
  "unlocks": ["badge.supporter"],
  "cosmetics": [
    { "id": "avatar.zombie_07", "type": "avatar", "locked": false, "available": true },
    { "id": "badge.supporter", "type": "badge", "locked": true, "available": true },
    { "id": "frame.gold", "type": "frame", "locked": true, "available": false }
  ],
  "limits": { "maxBadges": 3, "maxUnlocks": 25 }
}
```

`cosmetics` is sorted by `id`, `available = !locked || id in unlocks`. `unlocks` may contain
IDs that were deleted from the catalog.

**Error Responses**:
| Code | Cause |
|------|-------|
| 401 `SESSION_REQUIRED` | Session missing, invalid or expired |
| 401 (no code) | Invalid API key |
| 403 `SESSION_FORBIDDEN` | Session of another player |
| 404 `PLAYER_NOT_FOUND` | Player missing, deleted, inactive or of another API key |
| 429 | Rate limit; the SDK retries after `Retry-After` |

#### Unity SDK Usage

```csharp
using PM.horizOn.Cloud.Manager;
using PM.horizOn.Cloud.Objects.Network.Responses;

PlayerProfileResponse profile = await PlayerProfileManager.Instance.GetProfile();
if (profile == null)
{
    Debug.Log($"Loading failed: {PlayerProfileManager.Instance.LastErrorCode}");
    return;
}

// Build the pickers from the catalog
foreach (PlayerCosmetic avatar in profile.GetCosmetics("avatar"))
{
    Debug.Log($"{avatar.id} locked={avatar.locked} available={avatar.available}");
}

bool canUseGoldFrame = profile.IsAvailable("frame.gold");
```

`GetProfile()` has no time based cache: every call asks the server, so new unlocks show up
right away. The last result stays in `PlayerProfileManager.Instance.CurrentProfile`.

**Event**: `EventKeys.PlayerProfileLoaded` (307) with the `PlayerProfileResponse`.

---

### 22. Set Player Profile

**Endpoint**: `PUT /api/v1/app/player-profile`

**Description**: Replace the whole visible profile. Returns the same body as GET.

**Request Body**:
```json
{
  "userId": "uuid",
  "avatarId": "string or null",
  "frameId": "string or null",
  "badges": ["string"]
}
```

A missing, `null` or empty `avatarId` / `frameId` clears the slot; missing or `[]` badges clear
all badges. At most 3 distinct badges, order kept. The server checks, in this order: badge count
and duplicates (`INVALID_BADGES`), then per ID the format (`INVALID_COSMETIC_ID`), the catalog
(`COSMETIC_NOT_FOUND`), the type (`COSMETIC_TYPE_MISMATCH`) and the unlock (`COSMETIC_LOCKED`).

**Error Responses**:
| Code | Cause |
|------|-------|
| 400 `INVALID_BADGES` | More than 3 badges, or a badge listed twice |
| 400 `INVALID_COSMETIC_ID` | ID does not match the format |
| 400 `COSMETIC_NOT_FOUND` | ID is not in the catalog of the API key |
| 400 `COSMETIC_TYPE_MISMATCH` | ID exists with another type than the slot |
| 401 `SESSION_REQUIRED` | Session missing, invalid or expired |
| 403 `COSMETIC_LOCKED` | Locked cosmetic and the player has no unlock |
| 403 `SESSION_FORBIDDEN` | Session of another player |
| 404 `PLAYER_NOT_FOUND` | See GET |
| 429 | Rate limit; the SDK retries after `Retry-After` |

#### Unity SDK Usage

```csharp
using PM.horizOn.Cloud.Manager;
using PM.horizOn.Cloud.Objects.Network.Responses;

var current = PlayerProfileManager.Instance.CurrentProfile
              ?? await PlayerProfileManager.Instance.GetProfile();

// PUT replaces everything: pass the current frame to keep it.
// null or "" clears a slot, null or an empty list clears the badges.
PlayerProfileResponse updated = await PlayerProfileManager.Instance.SetProfile(
    "avatar.zombie_07",
    current?.profile.frameId,
    new[] { "badge.supporter" });

if (updated == null)
{
    switch (PlayerProfileManager.Instance.LastErrorCode)
    {
        case PlayerProfileErrorCodes.CosmeticLocked:
            Debug.Log("Unlock this cosmetic first");
            break;
        case PlayerProfileErrorCodes.SessionRequired:
            Debug.Log("Sign in first");
            break;
        default:
            Debug.Log($"Saving failed: {PlayerProfileManager.Instance.LastErrorCode}");
            break;
    }
}
```

The SDK checks locally before sending (no request on failure): signed-in player
(`SESSION_REQUIRED`), more than 3 or duplicate badges (`INVALID_BADGES`) and the ID format
(`INVALID_COSMETIC_ID`). IDs are trimmed like on the server.

On success the SDK also clears the `LeaderboardManager` cache, so the next `GetTop()` /
`GetAround()` shows the new profile (other pods may serve the old one for up to 10 minutes).

**Event**: `EventKeys.PlayerProfileChanged` (204) with the `PlayerProfileResponse`.

### PlayerProfileManager members

| Member | Description |
|--------|-------------|
| `Task<PlayerProfileResponse> GetProfile()` | Load profile, unlocks and catalog; `null` on failure |
| `Task<PlayerProfileResponse> SetProfile(string avatarId, string frameId, IList<string> badges)` | Replace the profile; `null` on failure |
| `PlayerProfileResponse CurrentProfile` | Last result; `null` before the first call, after `ClearCache()`, after sign-out and when another player signed in |
| `string LastErrorCode` | Code of the last failure (see below); `null` after a success |
| `void ClearCache()` | Drop `CurrentProfile` (called by `GiftCodeManager.Redeem` when `grantedUnlocks` is not empty) |

`LastErrorCode` holds the server `code` of the error body. Without one it falls back to an
HTTP based code: `BAD_REQUEST` (400), `UNAUTHORIZED` (401, for example an invalid API key),
`FORBIDDEN` (403), `NOT_FOUND` (404), `CONFLICT` (409), `RATE_LIMITED` (429 after the retries),
`SERVER_ERROR` (5xx), `NETWORK_ERROR` (no response), `INVALID_RESPONSE` (unreadable 2xx body).
All codes are constants in `PlayerProfileErrorCodes`.

---

## Validated Actions

Base path: `/api/v1/app/validated-actions`
**Manager**: `ValidatedActionsManager`

Server-checked runs. The game starts a run and gets a single-use ticket with a server seed,
plays deterministically with that seed while it records the input log, and submits the score
with the SHA-256 of the log. The server checks the ticket and every rule of the API key
(score limits, minimum duration measured by the server, score per second, stage rules) before
anything is written. Rule values never appear in responses or error messages; only the `code`
tells which rule rejected a run. Runs may also earn or spend server-owned values (currency,
loot) defined in the rules; only the server writes them (see 25). The server may ask for the
input log of an accepted run as evidence (see 26). Cloud only: without the
endpoints (simpleServer) the SDK reports `NOT_SUPPORTED`.

**Headers** (every endpoint): `X-API-Key` and `Authorization: Bearer <accessToken>` of the
signed-in player, sent by the SDK. Without a signed-in player every method fails locally (no
request) with `LastErrorCode = "SESSION_REQUIRED"`.

### 23. Start Validated Run

**Endpoint**: `POST /api/v1/app/validated-actions/runs`

**Request Body**:
```json
{
  "userId": "uuid",
  "leaderboardKey": "weekly",
  "context": {
    "gameVersion": "1.4.2",
    "contentVersion": "levels-7",
    "simulationVersion": "sim-3",
    "replayFormatVersion": "inputs-v1",
    "contentDigest": "64 hex characters (SHA-256 of the content)",
    "initialState": "base64 of the initial state bytes"
  }
}
```
`leaderboardKey` is optional and left out when empty (the ticket is then not bound to a board).
`context` (optional) comes from a `ValidatedRunContext` passed to `StartRun` or from
`DefaultRunContext`: versions of at most 64 printable ASCII characters, the content digest and
the raw initial state, sent as standard base64. Empty fields are left out, and a context without
any field is left out entirely. The server binds it to the run and keeps it with a sus run.

**Response** (200):
```json
{
  "runId": "5b0b6c1e-8d0f-4c55-9b0e-0e6a4a8a3d11",
  "ticket": "hzn-rt1:2026-09:Qm9...:c2Vj...",
  "seed": 1834201177,
  "leaderboardKey": "weekly",
  "issuedAt": "2026-09-29T14:00:00.120Z",
  "expiresAt": "2026-09-29T16:00:00.120Z",
  "expiresInSeconds": 7200
}
```

**Error Responses**:
| Code | Cause |
|------|-------|
| 400 | Validation (bad key format, bad `context` field), `INITIAL_STATE_INVALID_ENCODING` |
| 401 | `SESSION_REQUIRED` |
| 403 | `SESSION_FORBIDDEN` |
| 404 | `PLAYER_NOT_FOUND`, `LEADERBOARD_NOT_FOUND` |
| 413 | `INITIAL_STATE_TOO_LARGE` (decoded initial state above the game's evidence size limit) |
| 429 | Account request limit (empty body, retried by the SDK), or `RUN_RATE_LIMITED` / `RUN_CAPACITY_REACHED` (not retried) |
| 503 | `VALIDATED_ACTIONS_UNAVAILABLE` |

#### Unity SDK Usage

```csharp
using PM.horizOn.Cloud.Manager;

ValidatedRun run = await ValidatedActionsManager.Instance.StartRun("weekly");
if (run == null)
{
    Debug.Log(ValidatedActionsManager.Instance.LastErrorCode);
    return;
}
var random = new System.Random(run.seed);

// With a start context (all fields optional)
run = await ValidatedActionsManager.Instance.StartRun("weekly", new ValidatedRunContext(
    Application.version,
    contentVersion: "levels-7",
    contentDigest: ValidatedActionsManager.ComputeInputLogHash(levelBytes),
    initialState: initialStateBytes));
```

The run becomes `CurrentRun`; a new `StartRun` replaces it. A `contentDigest` that is not 64 hex
characters fails locally with `INVALID_CONTENT_DIGEST` (no request).
**Event**: `EventKeys.ValidatedRunStarted` (420) with the `ValidatedRun`.

---

### 24. Submit Validated Run

**Endpoint**: `POST /api/v1/app/validated-actions/submit`

**Request Body**:
```json
{
  "userId": "uuid",
  "ticket": "hzn-rt1:...",
  "inputLogHash": "64 lower case hex characters",
  "score": 18250,
  "stage": "wave_10",
  "leaderboardKey": "weekly",
  "earned": [{ "key": "gold", "amount": 250 }]
}
```
`stage`, `leaderboardKey` and `earned` are left out when empty. Without `leaderboardKey` the
board of the ticket is used; for a run without a board the server ignores `score`. `earned`
(Part 2, at most 64 entries) lists values the run earned (positive) or spent (negative); every
key must be defined under `values` in the rules, so send it only when the game uses server-owned
values.

**Response** (200):
```json
{
  "accepted": true,
  "runId": "5b0b6c1e-8d0f-4c55-9b0e-0e6a4a8a3d11",
  "leaderboardKey": "weekly",
  "score": 18250,
  "bestScore": 21000,
  "isNewHighScore": false,
  "rank": 17,
  "durationSeconds": 734,
  "state": {
    "day": "2026-09-29",
    "values": [
      { "key": "chest.gold", "balance": 1, "earnedToday": 0, "dailyCap": null, "requested": -1, "credited": -1 },
      { "key": "gold", "balance": 1500, "earnedToday": 500, "dailyCap": 500, "requested": 400, "credited": 250 }
    ]
  },
  "evidence": null,
  "sus": false
}
```
`sus` is true when the accepted run crossed a soft threshold of the rules: the score counts, the
server keeps the run with its start context for a review and asks for the input log through
`evidence` (uploaded by the SDK like a top N record). The reasons stay on the server. Older
servers omit the field; the SDK reads it as `false`.
`state` lists every value of the rules; values the run touched carry `requested` and `credited`.
It is `null` when the rules define no values (the SDK keeps an empty `PlayerState`, `HasData`
false, and leaves `CurrentState` unchanged).

**Error Responses**:
| Code | Cause | Run |
|------|-------|-----|
| 400 | Validation, `SCORE_REQUIRED`, `PLAYER_NAME_REQUIRED` | kept |
| 401 / 403 | `SESSION_REQUIRED` / `SESSION_FORBIDDEN` | kept |
| 403 | `SCORE_LIMIT_REACHED` (ticket used up) | dropped |
| 403 | `PLAYER_BANNED` (banned from the target board, checked before the ticket is used) | kept; the same board refuses it again, call `DiscardRun()` |
| 404 | `PLAYER_NOT_FOUND`, `LEADERBOARD_NOT_FOUND` | kept |
| 422 | `TICKET_INVALID`, `TICKET_EXPIRED`, `TICKET_FOREIGN`, `TICKET_CONSUMED` | dropped |
| 422 | `LEADERBOARD_MISMATCH` (checked before the ticket is used) | kept |
| 422 | Rule codes: `STAGE_REQUIRED`, `STAGE_UNKNOWN`, `SCORE_ABOVE_MAX`, `SCORE_BELOW_MIN`, `STAGE_SCORE_ABOVE_MAX`, `STAGE_SCORE_BELOW_MIN`, `DURATION_TOO_SHORT`, `SCORE_RATE_TOO_HIGH` | dropped |
| 422 | Value codes: `UNKNOWN_VALUE_KEY`, `DUPLICATE_VALUE_KEY`, `EARNED_ABOVE_MAX`, `EARNED_BELOW_MIN`, `INSUFFICIENT_BALANCE` | dropped |
| 429 | Account request limit (empty body, retried by the SDK) | kept |
| 503 | `VALIDATED_ACTIONS_UNAVAILABLE` | kept |

#### Unity SDK Usage

```csharp
using PM.horizOn.Cloud.Manager;

// The SDK hashes the log (SHA-256) and sends the ticket of CurrentRun.
ValidatedSubmitResult result = await ValidatedActionsManager.Instance.SubmitValidated(
    18250, inputLog, stage: "wave_10");
if (result == null)
{
    Debug.Log(ValidatedActionsManager.Instance.LastErrorCode);        // e.g. DURATION_TOO_SHORT
    Debug.Log(ValidatedActionsManager.Instance.HasActiveRun);         // false when the ticket is used up
}

// Or with a ready hash
string hash = ValidatedActionsManager.ComputeInputLogHash(inputLog);
result = await ValidatedActionsManager.Instance.SubmitValidatedWithHash(18250, hash);
```

The SDK checks locally before sending (no request on failure): signed-in player
(`SESSION_REQUIRED`), a current run (`NO_ACTIVE_RUN`), the hash format
(`INVALID_INPUT_LOG_HASH`). An expired run (by the device clock) is still sent; the server
decides. After an accepted run with a board the `LeaderboardManager` cache is cleared.

**Events**: `EventKeys.ValidatedRunSubmitted` (421) with the `ValidatedSubmitResult`;
`EventKeys.ValidatedRunRejected` (422) on a 422 or 403 with a `ValidatedRunRejection`
(`code`, `runId`, `httpStatus`, `runCleared`). When the result carries a state,
`EventKeys.ValidatedStateLoaded` (308) is published first with the new `CurrentState`.
When `result.evidence.required` is true and the submit had the raw log, the SDK starts the
evidence upload (see 26) before it publishes `ValidatedRunSubmitted`; the upload finishes in
the background.

---

### 25. Get Player State

**Endpoint**: `GET /api/v1/app/validated-actions/state?userId={userId}`

The signed-in player's server-owned values. Read only: values change only through `earned` of an
accepted validated run; support corrects them in the dashboard.

**Response** (200):
```json
{
  "userId": "0d7e...",
  "day": "2026-09-29",
  "values": [
    { "key": "chest.gold", "balance": 2, "earnedToday": 0, "dailyCap": null },
    { "key": "gold", "balance": 1250, "earnedToday": 250, "dailyCap": 5000 }
  ]
}
```
Every key defined under `values` in the rules is listed, sorted by key (balance 0 when never
earned); `values` is empty when the rules define none. `day` is the current UTC day,
`earnedToday` the positive credit on that day, `dailyCap` `null` without a cap (the SDK reads 0).

**Error Responses**: 401 `SESSION_REQUIRED`, 403 `SESSION_FORBIDDEN`, 404 `PLAYER_NOT_FOUND`
(404 without a code: `NOT_SUPPORTED`), 429 (empty body, retried by the SDK).

#### Unity SDK Usage

```csharp
PlayerState state = await ValidatedActionsManager.Instance.GetState();
if (state == null)
{
    Debug.Log(ValidatedActionsManager.Instance.LastErrorCode);   // SESSION_REQUIRED, NOT_SUPPORTED, ...
    return;
}
PlayerStateValue gold = state.GetValue("gold");
Debug.Log($"{gold.balance} gold, {gold.earnedToday} / {gold.dailyCap} today");
```

The state becomes `CurrentState`. **Event**: `EventKeys.ValidatedStateLoaded` (308) with the
`PlayerState`.

**Cloud save as a mirror.** The cloud save stays a client-written blob. Keep server-owned values
there only as a copy: copy `CurrentState` (or `result.state`) into the save after each accepted
run, call `GetState()` on start and overwrite the copy with it (never the other way round), never
send a value from the save back as a balance, and send values earned offline as `earned` of the
next validated run (the per-run and daily limits apply as always). `PlayerState` is
`[Serializable]`, so it can be a field of the object you pass to `CloudSaveManager.SaveObject`.

---

### 26. Upload Evidence

**Endpoint**: `PUT /api/v1/app/validated-actions/runs/{runId}/evidence`

Only after a submit answered with `evidence` (`required: true`), before `evidence.uploadBefore`
(24 hours). The server asks for the log when the run became the player's new entry on the board
and either carries a soft flag or lands within the board's "Evidence top N"; when the account's
evidence storage is full it asks for nothing (the run still counts).

**Request Body**:
```json
{
  "userId": "uuid",
  "log": "AAECAw=="
}
```
`log` is the raw input log as standard base64 with padding, decoded at most `evidence.maxBytes`
(32,768) bytes. Its SHA-256 must equal the `inputLogHash` sent with the run.

**Response** (200):
```json
{ "runId": "5b0b6c1e-8d0f-4c55-9b0e-0e6a4a8a3d11", "status": "UPLOADED", "bytes": 18234 }
```

**Error Responses**:
| Code | Cause | Retry |
|------|-------|-------|
| 400 | `EVIDENCE_INVALID_ENCODING`: `log` is not standard base64 | no |
| 401 / 403 | `SESSION_REQUIRED` / `SESSION_FORBIDDEN` | after a new sign-in |
| 404 | `EVIDENCE_NOT_REQUESTED`: no request for this run and player (never asked, replaced by a better run, deleted) | no |
| 409 | `EVIDENCE_ALREADY_UPLOADED` | no |
| 410 | `EVIDENCE_EXPIRED`: the 24 h window passed | no |
| 413 | `EVIDENCE_TOO_LARGE`: decoded log above `maxBytes` | no |
| 422 | `EVIDENCE_HASH_MISMATCH`: the bytes differ from the hashed log; the request stays open | yes, with the exact bytes |
| 429 | Account request limit (empty body, retried by the SDK) | |

#### Unity SDK Usage

```csharp
// Automatic: SubmitValidated knows the raw log and uploads it in the background.
ValidatedSubmitResult result = await ValidatedActionsManager.Instance.SubmitValidated(score, inputLog);

// Manual: after SubmitValidatedWithHash, or with AutoUploadEvidence = false.
if (result != null && result.evidence.required)
{
    bool stored = await ValidatedActionsManager.Instance.UploadEvidence(result.evidence.runId, inputLog);
    if (!stored)
    {
        string code = ValidatedActionsManager.Instance.LastErrorCode;   // e.g. EVIDENCE_EXPIRED
        bool retry = ValidatedActionsManager.IsEvidenceRetryable(code);  // hash mismatch or network error
    }
}
```

The SDK checks locally before sending (no request on failure): signed-in player
(`SESSION_REQUIRED`), a run ID (`INVALID_RUN_ID`), a non-empty log (`EMPTY_INPUT_LOG`) and, for the
automatic upload, `evidence.maxBytes` (`EVIDENCE_TOO_LARGE`). Server errors and timeouts are
retried by the network layer; the SDK does not retry an upload on its own beyond that. An upload
never changes the submit result. `UploadEvidence` sets `LastErrorCode` and `LastEvidenceErrorCode`;
the automatic upload sets only `LastEvidenceErrorCode`.

**Events**: `EventKeys.ValidatedEvidenceUploaded` (423) with the `EvidenceUploadResult`;
`EventKeys.ValidatedEvidenceUploadFailed` (424) with a `ValidatedEvidenceFailure` (`runId`,
`code`, `httpStatus` (0 for local and network failures), `retryable`, `automatic`).

### ValidatedActionsManager members

| Member | Description |
|--------|-------------|
| `Task<ValidatedRun> StartRun(string leaderboardKey = null, ValidatedRunContext context = null)` | Start a run; `null` on failure |
| `Task<ValidatedRun> StartRun(string leaderboardKey, ValidatedRunContext context, string targetRef)` | Start a run against an opponent from `GetTargets`; `null` on failure, a refused start books nothing and leaves no run |
| `Task<ValidatedTargets> GetTargets(string leaderboardKey)` | Load the opponents of a board with targeting; `null` on failure |
| `Task<ValidatedSubmitResult> SubmitValidated(long score, byte[] inputLog, string stage = null, string leaderboardKey = null, IList<EarnedValue> earned = null)` | Hash the log and submit the current run; `null` on failure |
| `Task<ValidatedSubmitResult> SubmitValidatedWithHash(long score, string inputLogHash, string stage = null, string leaderboardKey = null, IList<EarnedValue> earned = null)` | Submit with a ready hash; `null` on failure |
| `static string ComputeInputLogHash(byte[] inputLog)` | SHA-256 as 64 lower case hex characters (`null` hashes like an empty log) |
| `ValidatedRun CurrentRun` | The current run; `null` before the first run, after a final submit, after `DiscardRun()`, after sign-out and when another player signed in |
| `bool HasActiveRun` | `CurrentRun != null` |
| `string LastErrorCode` | Code of the last failure; `null` after a success |
| `void DiscardRun()` | Drop the current run without submitting |
| `bool AutoUploadEvidence` | Default `true`: upload the raw log in the background when an accepted `SubmitValidated` asks for evidence |
| `Task<bool> UploadEvidence(string runId, byte[] inputLog)` | Upload the input log of a run whose submit asked for evidence; `false` on failure |
| `string LastEvidenceErrorCode` | Code of the last failed evidence upload (automatic or manual); `null` after a successful upload |
| `static bool IsEvidenceRetryable(string errorCode)` | `true` for `EVIDENCE_HASH_MISMATCH` and `NETWORK_ERROR` |
| `Task<PlayerState> GetState()` | Load the server-owned values; `null` on failure |
| `PlayerState CurrentState` | Last known state (from `GetState`, a run start or the last accepted submit with a state), `requested` and `credited` always 0; `null` before the first load, after sign-out and when another player signed in |

`LastErrorCode` holds the server `code` of the error body, a local code (`SESSION_REQUIRED`,
`NO_ACTIVE_RUN`, `INVALID_INPUT_LOG_HASH`, `INVALID_RUN_ID`, `EMPTY_INPUT_LOG`, `BOARD_KEY_REQUIRED`) or an HTTP fallback: `NOT_SUPPORTED` (404 without a
code, for example a simpleServer), `BAD_REQUEST` (400), `UNAUTHORIZED` (401), `FORBIDDEN` (403),
`UNPROCESSABLE_ENTITY` (422), `RATE_LIMITED` (429 after the retries), `SERVER_ERROR` (5xx),
`NETWORK_ERROR` (no response), `INVALID_RESPONSE` (unreadable 2xx body). All codes are constants
in `ValidatedActionsErrorCodes`.

Competitions (TASK-1206) add these server codes. At start, all 422 and checked before anything is
booked: `INSUFFICIENT_BALANCE` (start costs above the balance), `TARGET_INVALID`, `TARGET_EXPIRED`,
`TARGET_UNAVAILABLE` and `TEAM_INVALID`. At submit, 422 and the ticket is used up:
`SCORE_MISMATCH` (score differs from the server simulation) and `EARNED_NOT_ALLOWED` (a simulation
run sent `earned`).

---

## Statistics

Every endpoint requires the current player's Bearer session and Project API key.

| Method | Endpoint | Result |
|---|---|---|
| GET | `/api/v1/app/statistics?userId=&definitionVersion=` | `StatisticsSnapshot` |
| GET | `/api/v1/app/statistics/definitions?definitionVersion=` | `StatisticsDefinitionsResponse` |
| POST | `/api/v1/app/statistics` | Snapshot plus original `operationId` and `replayed` |

POST body: `{userId,operationId,updates:[{key,value}]}`. All updates apply atomically. Modes
are `sum`, `max`, `min`, `last`; optional resets use UTC midnight or ISO Monday. Missing values
are zero with `hasValue:false`; the first min/max/last report initializes the counter.
Integers are exact `long` values within ±9,007,199,254,740,991. Duplicate keys and overflow
reject the whole batch. An optional positive `maxPerUpdate` bounds the absolute reported value.

| StatisticsManager member | Meaning |
|---|---|
| `Task<StatisticsSnapshot> GetStatistics()` | Explicit snapshot; conditional catalog version is managed by the SDK |
| `Task<StatisticsDefinitionsResponse> GetDefinitions()` | Explicit catalog read; unchanged definitions are folded from cache |
| `Task<StatisticsSnapshot> UpdateStatistics(IList<StatisticUpdate> updates, string operationId)` | One session batch; original ID is mandatory |
| `string CreateOperationId()` | Timestamp:UUID, corrected using the last snapshot's server time |
| `CurrentStatistics`, `CurrentDefinitions` | Last accepted data, cleared on session/host change |
| `LastErrorCode`, `LastSubmittedOperationId` | Stable failure code and original submitted ID |
| `void ClearCache()` | Drop snapshot, catalog, clock correction and pending-ID reference |

Persist the ID and immutable batch before sending. Transport retries use that ID. After a
timeout, load a snapshot and retry the original ID; never silently generate a replacement.
Retained receipts replay the current snapshot; mismatched payloads return `OPERATION_CONFLICT`.
Unknown IDs must be within 24 hours, no more than 30 seconds ahead of server time and newer
than the persistent eviction floor. Only eight receipts are retained, so delayed or
out-of-order unknown IDs can receive `OPERATION_EXPIRED` sooner. Reconcile an uncertain old
operation before deciding to report another session.

Snapshots expose `definitionVersion`, `definitions`, `revision`, `values` with `hasValue` and
`period`, `operationWindow`, and `newlyUnlocked` for achievement integration. Steam Integration adds
`newlyUnlockedSteamApiNames`, the Steam API names of the newly unlocked achievements that have one
(empty when none or from an older server). The Unity SDK
preserves cached definitions when JsonUtility materializes an unchanged null catalog as an
empty array. A higher definition version invalidates the old counter projection. Optional
`maxPerUpdate` is omitted by the server; Unity uses `HasMaxPerUpdate`/zero for absence.
Revision and snapshot-server-time watermarks are independent of the current projection and
survive catalog invalidation. An older snapshot fails locally with `STATE_CONFLICT`, even
when lazy UTC reset left the revision unchanged. Clearing the cache invalidates in-flight
conditional responses and makes the next request load the full catalog.

Methods return null on failure. `StatisticsErrorCodes` includes `SESSION_REQUIRED`,
`SESSION_FORBIDDEN`, `OPERATION_CONFLICT`, `OPERATION_EXPIRED`, `OPERATION_IN_FUTURE`,
`STATE_CONFLICT`, `UNKNOWN_STATISTIC`, `UPDATE_ABOVE_LIMIT`, `VALUE_OVERFLOW` and
`RATE_LIMITED`. A clock behind an already stored UTC bucket fails with `STATE_CONFLICT`;
refresh/retry the original ID. `SESSION_CHANGED` rejects a late response from another session.
No statistics read is added to login, run-start or cloud-save operations.

## Data Models

### Enums

#### AuthType / SignUpType / SignInType
```
ANONYMOUS
EMAIL
GOOGLE
APPLE
STEAM
```

#### UserAuthStatus
```
AUTHENTICATED
USER_NOT_FOUND
INVALID_CREDENTIALS
USER_NOT_VERIFIED
USER_DEACTIVATED
USER_DELETED
TOKEN_EXPIRED
INVALID_TOKEN
```

#### LogType
```
INFO
WARN
ERROR
```

### SimpleLeaderboardEntry
| Field | Type | Description |
|-------|------|-------------|
| position | long | Rank (1-indexed) |
| username | string | Display name |
| score | long | Score value |
| profile | HorizonPlayerProfile | Visible profile of the player, never null |

`AppUserRankResponse` (from `GetRank()`) has the same four fields.

### HorizonPlayerProfile
| Field | Type | Description |
|-------|------|-------------|
| avatarId | string | Selected avatar, empty when not set |
| frameId | string | Selected frame, empty when not set |
| badges | string[] | Displayed badges (0 to 3), order kept |
| HasAvatar | bool (property) | `avatarId` is not empty |
| HasFrame | bool (property) | `frameId` is not empty |

### PlayerProfileResponse
| Field | Type | Description |
|-------|------|-------------|
| userId | string | The player |
| profile | HorizonPlayerProfile | Current selection |
| unlocks | string[] | Owned locked cosmetics (may contain deleted IDs) |
| cosmetics | PlayerCosmetic[] | Catalog of the API key, sorted by `id` |
| limits | PlayerProfileLimits | `maxBadges` (3), `maxUnlocks` (25) |

Helpers: `List<PlayerCosmetic> GetCosmetics(string type)` and `bool IsAvailable(string id)`.

### PlayerCosmetic
| Field | Type | Description |
|-------|------|-------------|
| id | string | Cosmetic ID |
| type | string | `avatar`, `frame` or `badge` |
| locked | bool | Needs an unlock |
| available | bool | The player may select it now |

### RedeemGiftCodeResponse
| Field | Type | Description |
|-------|------|-------------|
| success | bool | Redemption succeeded |
| message | string | Server message |
| giftData | string | JSON string with the rewards |
| grantedUnlocks | string[] | Cosmetic IDs the code unlocked (owned after this redemption), empty when none |
| grantedValues | PlayerValueAmount[] | Original authoritative grant (also on replay); never add locally |
| playerValues | PlayerValuesState | Full current snapshot or null, adopted by PlayerValuesManager |
| replayed | bool | This request replays an existing redemption |

### ValidatedRun
| Field | Type | Description |
|-------|------|-------------|
| runId | string | Ticket ID |
| ticket | string | Opaque token, sent unchanged |
| seed | int | Server seed, 0 to 2,147,483,646 |
| leaderboardKey | string | Bound board, empty when unbound |
| issuedAt, expiresAt | string | ISO 8601 UTC |
| expiresInSeconds | int | Lifetime at issue |
| state | PlayerState | Never null; balances after the start costs, `HasData` false when the server sent none |
| costs | PlayerValueAmount[] | Never null; start costs booked for the run, empty without start costs |

Helpers: `HasLeaderboard`, `ExpiresAtUtc`, `IsExpired` (device clock, informational).

### ValidatedTargets
| Field | Type | Description |
|-------|------|-------------|
| period | LeaderboardPeriodRange | Period of the list, or null |
| own | ValidatedTargetOwnEntry | `position` and `score` of the player, null without an entry |
| serverTime | string | ISO 8601 UTC |
| targets | ValidatedTarget[] | Never null, nearest first |

`ValidatedTarget`: `targetRef` (sealed, send unchanged with `StartRun`), `targetUserId`, `username`,
`position` and `score` (0 for a fallback opponent without an entry), `distance` (1 = directly ahead,
the points a win earns), `fallback`, `profile` (never null).

### ValidatedSubmitResult
| Field | Type | Description |
|-------|------|-------------|
| accepted | bool | Always true on success |
| runId | string | The run |
| leaderboardKey | string | Board written to, empty without a board |
| score | long | Submitted score (0 without a board) |
| bestScore | long | Player's row after the write (0 without a board) |
| isNewHighScore | bool | New best score |
| rank | long | 1-based rank (0 without a board) |
| durationSeconds | long | Server-measured duration |
| state | PlayerState | Never null; `HasData` false when the server sent no state |
| evidence | EvidenceRequest | Never null; `required` false when the server does not ask for the log |
| sus | bool | Accepted run that crossed a soft threshold |
| replayed | bool | Repeated delivery of an accepted submit: the stored first result, nothing booked again |

### EvidenceRequest
| Field | Type | Description |
|-------|------|-------------|
| required | bool | The server wants the input log of this run |
| runId | string | Run whose log is requested (empty when not required) |
| uploadBefore | string | Deadline, ISO 8601 UTC (24 h after the submit) |
| maxBytes | int | Maximum log size in bytes (32,768) |

Helper: `UploadBeforeUtc` (`DateTime?`).

### EvidenceUploadResult
| Field | Type | Description |
|-------|------|-------------|
| runId | string | The run |
| status | string | `UPLOADED` |
| bytes | int | Stored log size |

### EarnedValue
| Field | Type | Description |
|-------|------|-------------|
| key | string | Value key, `^[a-z0-9][a-z0-9._-]{0,23}$` |
| amount | long | Earned (positive) or spent (negative) |

### PlayerState
| Field | Type | Description |
|-------|------|-------------|
| day | string | UTC day of `earnedToday`, empty when the server sent no state |
| values | PlayerStateValue[] | One entry per value key, sorted by key, never null |

Helpers: `GetValue(key)` (null when missing), `GetBalance(key)` (0 when missing), `IsEmpty`,
`HasData`, `WithoutRunDetails()` (copy with `requested` and `credited` set to 0).

### PlayerStateValue
| Field | Type | Description |
|-------|------|-------------|
| key | string | Value key |
| balance | long | Current balance |
| earnedToday | long | Positive credit on `day` |
| dailyCap | long | Daily cap, 0 when none (JSON `null`) |
| requested | long | Amount the run sent (submit results only, touched values; 0 otherwise) |
| credited | long | Amount applied (submit results only, touched values; 0 otherwise) |

Helpers: `HasDailyCap`, `RemainingToday` (`long.MaxValue` without a cap), `IsFullyCredited`
(`credited == requested`; grant a purchase paid with a spend only when true).

### UserNewsResponse
| Field | Type | Description |
|-------|------|-------------|
| id | uuid | News entry ID |
| title | string | News title |
| message | string | News content |
| releaseDate | datetime | Publication date |
| languageCode | string | ISO 639-1 code |

---

## Error Handling

### Standard HTTP Status Codes

| Code | Meaning | Unity SDK Handling |
|------|---------|-------------------|
| 200 | OK | Success, process response |
| 201 | Created | Resource created successfully |
| 204 | No Content | No data found (binary cloud save) |
| 400 | Bad Request | Check input parameters |
| 401 | Unauthorized | Invalid API key, re-authenticate |
| 403 | Forbidden | Tier limit, wrong user, check permissions |
| 404 | Not Found | Resource doesn't exist |
| 409 | Conflict | For example `UNLOCK_LIMIT_REACHED` on a gift code with grants |
| 429 | Rate Limited | Codefree: Retry-After plus0–20% jitter; any nonempty feature code: return immediately |

Player profile errors carry a stable `code` in the JSON body (`COSMETIC_LOCKED`, ...). The
Unity SDK exposes it as `PlayerProfileManager.Instance.LastErrorCode`; switch on the code,
never on the message.
| 500 | Server Error | Retry with exponential backoff |

### Rate Limit Handling

```csharp
// Example: Retry with exponential backoff
private async Task<bool> SubmitWithRetry(long score, int maxRetries = 3)
{
    for (int attempt = 0; attempt < maxRetries; attempt++)
    {
        bool success = await LeaderboardManager.Instance.SubmitScore(score);

        if (success)
            return true;

        // Exponential backoff: 1s, 2s, 4s
        int delay = (int)Math.Pow(2, attempt) * 1000;
        await Task.Delay(delay);

        HorizonApp.Log.Warn($"Retry attempt {attempt + 1} after {delay}ms");
    }

    return false;
}
```

### Common Error Patterns

```csharp
// Pattern 1: Check authentication before operations
if (!UserManager.Instance.IsSignedIn)
{
    HorizonApp.Log.Error("User must be signed in");
    return;
}

// Pattern 2: Handle null responses
var data = await CloudSaveManager.Instance.LoadObject<GameData>();
if (data == null)
{
    // Either no save exists or request failed
    data = new GameData(); // Use defaults
}

// Pattern 3: Nullable bool for validation
bool? isValid = await GiftCodeManager.Instance.Validate(code);
if (isValid == null)
{
    Debug.Log("Validation request failed");
}
else if (isValid == true)
{
    Debug.Log("Code is valid");
}
else
{
    Debug.Log("Code is invalid");
}
```

---

## Quick Reference Table

| # | Feature | Endpoint | Method | Manager Method |
|---|---------|----------|--------|----------------|
| 1 | Sign Up | `/user-management/signup` | POST | `SignUpEmail()`, `SignUpAnonymous()`, `SignUpGoogle()` |
| 2 | Sign In | `/user-management/signin` | POST | `SignInEmail()`, `SignInAnonymous()`, `SignInGoogle()` |
| 3 | Check Auth | `/user-management/check-auth` | POST | `CheckAuth()` |
| 4 | Verify Email | `/user-management/verify-email` | POST | `VerifyEmail()` |
| 5 | Forgot Password | `/user-management/forgot-password` | POST | `ForgotPassword()` |
| 6 | Reset Password | `/user-management/reset-password` | POST | `ResetPassword()` |
| 7 | Change Name | `/user-management/change-name` | POST | `ChangeName()` |
| 8 | Redeem Code | `/gift-codes/redeem` | POST | `Redeem()` |
| 9 | Validate Code | `/gift-codes/validate` | POST | `Validate()` |
| 10 | Create Log | `/user-logs/create` | POST | `Info()`, `Warn()`, `Error()`, `CreateLog()` |
| 11 | Submit Feedback | `/user-feedback/submit` | POST | `ReportBug()`, `RequestFeature()`, `SendGeneral()`, `Submit()` |
| 12 | Get Config | `/remote-config/{key}` | GET | `GetConfig()`, `GetString()`, `GetInt()`, etc. |
| 13 | Get All Configs | `/remote-config/all` | GET | `GetAllConfigs()` |
| 14 | Load News | `/news` | GET | `LoadNews()` |
| 15 | Save Cloud Data | `/cloud-save/save` | POST | `Save()`, `SaveObject()`, `SaveBytes()` |
| 16 | Load Cloud Data | `/cloud-save/load` | POST | `Load()`, `LoadObject()`, `LoadBytes()` |
| 17 | Submit Score | `/leaderboard/submit` | POST | `SubmitScore()` |
| 18 | Get Top | `/leaderboard/top` | GET | `GetTop()` |
| 19 | Get Rank | `/leaderboard/rank` | GET | `GetRank()` |
| 20 | Get Around | `/leaderboard/around` | GET | `GetAround()` |
| 21 | Get Player Profile | `/player-profile?userId=` | GET | `PlayerProfileManager.GetProfile()` |
| 22 | Set Player Profile | `/player-profile` | PUT | `PlayerProfileManager.SetProfile()` |
| 23 | Start Validated Run | `/validated-actions/runs` | POST | `ValidatedActionsManager.StartRun()` |
| 24 | Submit Validated Run | `/validated-actions/submit` | POST | `ValidatedActionsManager.SubmitValidated()`, `SubmitValidatedWithHash()` |
| 25 | Get Player State | `/validated-actions/state?userId=` | GET | `ValidatedActionsManager.GetState()` |
| 26 | Get Statistics | `/statistics?userId=` | GET | `StatisticsManager.GetStatistics()` |
| 27 | Get Statistic Definitions | `/statistics/definitions` | GET | `StatisticsManager.GetDefinitions()` |
| 28 | Update Statistics | `/statistics` | POST | `StatisticsManager.UpdateStatistics()` |

**Listed Endpoints**: 28

---

## Support

- **Dashboard**: [horizon.pm](https://horizon.pm)
- **Quick Start**: See [QUICKSTART.md](../QUICKSTART.md)
- **README**: See [README.md](../README.md)

**Version**: 1.9.0
**Last Updated**: 2026-09-29


### Transport rate-limit retries (TASK-996)

All JSON, binary-upload and binary-download transports handle429 consistently. A response
with any nonempty `code` is a feature limit: return it immediately with the original status,
code and response headers; do not sleep or retry it. An account limit without a code uses
`Retry-After` (seconds or any of the three [HTTP-date formats](https://www.rfc-editor.org/rfc/rfc9110.html#name-date-time-formats)) plus random0–20% additional delay, rounded up to
milliseconds. A missing/invalid header uses the configured positive retry delay (at least1s).
A wait too large for the platform is returned without retrying earlier than the server asked.

Retry limits remain configured by `MaxRetryAttempts`. Original serialized JSON/operation IDs,
binary bytes and custom headers are frozen before the first request. Retry attempts cannot
cross a host/project switch or, for authenticated calls, a session change, even if the value
is switched back. Public reads can finish retrying during a concurrent signin. Binary error
responses additionally expose `ErrorCode`, with existing `Headers`/`GetHeader()` preserved.
Non-idempotent signup and legacy gift-code redemption without caller IDs make only one
transport attempt after an uncertain result. No SDK retry creates a replacement operation ID.

## Achievements

**Manager:** `PM.horizOn.Cloud.Manager.AchievementsManager.Instance`. All three app routes require the current project key and the matching current player's Bearer session.

| REST | Unity |
|---|---|
| `GET /api/v1/app/achievements?userId=&definitionVersion=` | `Task<AchievementsResult> GetAchievements(string userId, string definitionVersion = null)` |
| `POST /api/v1/app/achievements/unlock {userId,key}` | `Task<AchievementUnlockResult> Unlock(string userId, string key)` |
| `POST /api/v1/app/achievements/rewards/deliver {userId,keys}` | `Task<AchievementDeliveryResult> DeliverRewards(string userId, IList<string> keys)` |

Response types expose `IsSuccess`, `Data`, `ErrorCode`, `Error`. `AchievementsSnapshot` contains `userId`, `revision`, `definitionVersion`, `definitions`, `progress`, `limits`, `serverTime`. Unlock data includes `achievements`, `newlyUnlocked`, `newlyUnlockedSteamApiNames`, `replayed`, `deliveryResults`; delivery data includes `achievements`, `results`. Compact progress and status results use `complete`; fresh unlocks return no deliveryResults. Nullable legacy dates, Inbox IDs and pending payloads stay readable for migration.

Fresh achievements atomically grant rewards with the durable unlock. Compact progress uses `rewardState:"complete"` and `unlockedAt:null`; it creates no new pending reward or Inbox entry. `DeliverRewards` is a compatibility/status call for one to eight original keys, not a second grant. Retained legacy `pendingReward`/`inboxEntryId` fields describe old accepted rewards only; unresolved originals require explicit source migration (`MIGRATION_REQUIRED`), never reconstruction from current definitions or automatic regrant. Repeat an uncertain manual unlock with the same key, and read current Player Values instead of adding reward deltas locally.

An opaque version can be used conditionally only with matching player/session metadata. Null metadata retains that cache and an empty array clears it. `CurrentAchievements` is a defensive copy. `ClearCache()` preserves anti-rollback revision/time watermarks; identity changes reset scope and fence in-flight replies. There is no automatic fetch, polling or currency addition. Repeat original manual/delivery keys. Only retained legacy rewards can refer to an Inbox claim; new compact unlocks require no claim. Use the existing Inbox sample's fresh-selection guard before persisting a new claim; replay only the saved original entry ID after uncertainty. See `Samples~/Examples/Features/AchievementsExample.cs` for explicit actions and statistics integration.


Steam Integration: each definition has a nullable `steamApiName` (letters, digits, underscore, up to 128). `AchievementUnlockResult.NewlyUnlockedSteamApiNames` lists the Steam names to set with `SteamUserStats.SetAchievement`, in the order of `newlyUnlocked`. `IReadOnlyList<string> GetUnlockedSteamApiNames()` returns the Steam names of all unlocked achievements in the cached state of `GetAchievements` or `Unlock` without a request, for the backfill after linking Steam to an older account.

## Friends

**Manager:** `PM.horizOn.Cloud.Manager.FriendsManager.Instance`. App calls require the matching current player's Bearer session and project key; they do not authenticate or create players.

| REST | Unity |
|---|---|
| `GET /api/v1/app/friends?userId=` | `Task<FriendsResult> GetFriends(string userId)` |
| `GET /api/v1/app/friends/find?userId=&query=` | `Task<FriendLookupResult> FindPlayer(string userId, string query)` |
| `POST /api/v1/app/friends/request` | `Task<FriendsResult> SendRequest(string userId, string targetUserId, long expectedRevision)` |
| `POST /api/v1/app/friends/accept` | `Task<FriendsResult> AcceptRequest(string userId, string targetUserId, long expectedRevision, string requestId)` |
| `POST /api/v1/app/friends/decline` | `Task<FriendsResult> DeclineRequest(string userId, string targetUserId, long expectedRevision, string requestId)` |
| `POST /api/v1/app/friends/cancel` | `Task<FriendsResult> CancelRequest(string userId, string targetUserId, long expectedRevision, string requestId)` |
| `POST /api/v1/app/friends/remove` | `Task<FriendsResult> RemoveFriend(string userId, string targetUserId, long expectedRevision)` |
| `POST /api/v1/app/friends/block` | `Task<FriendsResult> BlockPlayer(string userId, string targetUserId, long expectedRevision)` |
| `POST /api/v1/app/friends/unblock` | `Task<FriendsResult> UnblockPlayer(string userId, string targetUserId, long expectedRevision)` |

Every action body contains `userId`, `targetUserId`, `expectedRevision`; only accept/decline/cancel additionally contain the original `requestId`. A zero revision is explicit. Self actions, malformed IDs and negative/unsafe revisions fail before HTTP. All seven actions use `NetworkService.PostOnceAsync`, retaining ordinary JSON serialization, headers, session/context fences and error details while suppressing automatic transport retries. Existing `PostAsync` retry behavior is unchanged. Keep the original saved command after an uncertain outcome; a GET and deliberate user reconciliation must precede any new command using a new revision.

Wrappers expose `IsSuccess`, `Data`, `ErrorCode`, `Error`. `FriendsSnapshot` has `userId`, safe64 `revision`, canonical `friendCode`, `friends`, `incoming`, `outgoing`, `blocked`, `limits`, `serverTime`. Friend rows contain `userId`, `since`, public `display`, nullable `lastActiveAt`; request rows contain `userId`, `requestId`, `createdAt`, public `display`; blocks contain only `userId`, `blockedAt`. `FriendLookup` has `userId`, `friendCode`, `display`. Public nullable names/avatar/frame values remain null, and missing activity means unknown, never online. Current limits are authoritative for new additions; retained above-tier lists remain readable. DTOs live in `PM.horizOn.Cloud.Objects.Network.Responses`.

`CurrentFriends` returns independent nested copies. `ClearCache()` keeps anti-rollback revision/time watermarks, while identity changes reset scope and invalidate pending responses. Optional own-player `friends:<userId>` events only invalidate; HTTP refresh is an explicit game lifecycle/button action. No automatic signup, poll or socket connection. `Samples~/Examples/Features/FriendsExample.cs` demonstrates exact lookup, saved original mutations and explicit refresh after conflicts. Its game UI callbacks also fence the public read-only `NetworkService.ContextGeneration` counter.

## Steam Friends

**Manager:** `PM.horizOn.Cloud.Manager.SteamIntegrationManager.Instance`. Requires the current player's Bearer session and a Steam ID on the user (sign in or link with Steam first).

| REST | Unity |
|---|---|
| `POST /api/v1/app/steam/friends/match {userId,steamIds}` | `Task<SteamFriendMatchResult> MatchSteamFriends(IEnumerable<string> steamIds)` |

The SDK removes duplicate IDs and rejects IDs that are not 17 digits (`INVALID_REQUEST`) before any request. The server accepts up to 2000 IDs and one call per user every 600 seconds (defaults). The call makes one transport attempt. `SteamFriendMatchResult` exposes `IsSuccess`, `Data`, `ErrorCode`, `Error` and `RetryAfterSeconds` (from `retryAfterSeconds` or the `Retry-After` header when `ErrorCode` is `RATE_LIMITED`). `Data` holds `matches` (`steamId`, `userId`, public `display`, `state`), `autoFriends` and `friendsRevision`. `state` is `FRIEND`, `REQUEST_SENT`, `INCOMING`, `LIMIT_REACHED`, `BLOCKED_OR_UNAVAILABLE` or `NONE`. Only Steam IDs of the request appear, anything else fails with `INVALID_RESPONSE`.

When `friendsRevision` differs from the cached `FriendsManager.CurrentFriends`, the SDK reloads the friends cache with `GetFriends`. Without a cached snapshot nothing is reloaded.

Errors: `STEAM_NOT_LINKED` (400), `INVALID_REQUEST` (400), `SESSION_REQUIRED` (401), `RATE_LIMITED` (429), `NOT_SUPPORTED` (route missing, simpleServer).
