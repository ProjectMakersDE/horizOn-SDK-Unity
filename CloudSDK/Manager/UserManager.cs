using System;
using System.Threading.Tasks;
using UnityEngine;
using PM.horizOn.Cloud.Base;
using PM.horizOn.Cloud.Core;
using PM.horizOn.Cloud.Enums;
using PM.horizOn.Cloud.Objects.Data;
using PM.horizOn.Cloud.Objects.Network.Requests;
using PM.horizOn.Cloud.Objects.Network.Responses;
using PM.horizOn.Cloud.Service;

namespace PM.horizOn.Cloud.Manager
{
    /// <summary>
    /// Manager for user authentication and account management.
    /// Handles signup, signin, email verification, password reset, and session management.
    /// Steam sign in and linking live in UserManager.Steam.cs.
    /// </summary>
    public partial class UserManager : BaseManager<UserManager>
    {
        private UserData _currentUser;

        private string _lastAuthStatus;

        /// <summary>Structured status of the latest sign-in or sign-up, or null if unavailable.</summary>
        public string LastAuthStatus => _lastAuthStatus;

        /// <summary>HTTP status of the latest sign-in or sign-up, or zero before a response.</summary>
        public long LastAuthHttpStatus { get; private set; }

        private void ResetAuthStatus()
        {
            _lastAuthStatus = null;
            LastAuthHttpStatus = 0;
        }

        private void RecordAuthStatus(NetworkResponse<AuthResponse> response)
        {
            LastAuthHttpStatus = response.StatusCode;
            string status = response.Data?.authStatus;
            if (!response.IsSuccess && string.IsNullOrWhiteSpace(status))
                status = SteamErrorCodes.AuthStatusOf(response.ErrorBody);
            // A status is a protocol code. Never forward prose as a failure event.
            _lastAuthStatus = status != null && System.Text.RegularExpressions.Regex.IsMatch(status, @"\A[A-Z][A-Z0-9_]*\z")
                ? status : null;
        }

        /// <summary>
        /// Get the current authenticated user.
        /// </summary>
        public UserData CurrentUser => _currentUser;

        /// <summary>
        /// Check if a user is currently signed in.
        /// </summary>
        public bool IsSignedIn => _currentUser != null && _currentUser.IsValid();

        protected override void OnInit()
        {
            base.OnInit();
            _currentUser = new UserData();

            // Try to load cached session
            LoadCachedSession();
        }

        // ===== SIGN UP =====

        /// <summary>
        /// Sign up with anonymous authentication.
        /// </summary>
        /// <param name="displayName">Optional display name</param>
        /// <param name="anonymousToken">Retained for source compatibility; the server now issues the token.</param>
        /// <returns>True once signup and anonymous signin establish a session</returns>
        public async Task<bool> SignUpAnonymous(string displayName = null, string anonymousToken = null)
        {
            ResetAuthStatus();
            // Check if already signed in
            if (IsSignedIn)
            {
                HorizonApp.Log.Warning("User is already signed in. Sign out first to create a new anonymous account.");
                return false;
            }

            if (!string.IsNullOrEmpty(anonymousToken))
                HorizonApp.Log.Warning("Client-supplied anonymous token ignored; the server issues it.");

            if (!await SignUp(SignUpRequest.CreateAnonymous(displayName)))
                return false;

            string issuedToken = _currentUser?.AnonymousToken;
            if (string.IsNullOrEmpty(issuedToken))
            {
                HorizonApp.Log.Error("Anonymous signup did not return a token.");
                return false;
            }

            return await SignInAnonymous(issuedToken);
        }

        /// <summary>
        /// Sign up with email and password.
        /// </summary>
        /// <param name="email">User email</param>
        /// <param name="password">User password</param>
        /// <param name="username">Optional username</param>
        /// <returns>True if signup succeeded, false otherwise</returns>
        public async Task<bool> SignUpEmail(string email, string password, string username = null)
        {
            ResetAuthStatus();
            if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password))
            {
                HorizonApp.Log.Error("Email and password are required");
                return false;
            }

            return await SignUp(SignUpRequest.CreateEmail(email, password, username));
        }

        /// <summary>
        /// Sign up with Google authentication.
        /// </summary>
        /// <param name="googleAuthorizationCode">Google authorization code from Google Sign-In SDK</param>
        /// <param name="redirectUri">OAuth redirect URI. Leave empty for mobile apps (Android/iOS).</param>
        /// <param name="username">Optional username</param>
        /// <returns>True if signup succeeded, false otherwise</returns>
        public async Task<bool> SignUpGoogle(string googleAuthorizationCode, string redirectUri = "", string username = null)
        {
            ResetAuthStatus();
            if (string.IsNullOrEmpty(googleAuthorizationCode))
            {
                HorizonApp.Log.Error("Google authorization code is required");
                return false;
            }

            return await SignUp(SignUpRequest.CreateGoogle(googleAuthorizationCode, redirectUri, username));
        }

        /// <summary>
        /// Sign up with Apple Sign-In using a pre-obtained identity token.
        /// Use this overload if the game already integrates an Apple Sign-In plugin of its own
        /// and has the identityToken in hand.
        /// </summary>
        /// <param name="identityToken">JWT returned by Apple after user consent</param>
        /// <param name="firstName">Optional - Apple first-login-only profile data</param>
        /// <param name="lastName">Optional - Apple first-login-only profile data</param>
        /// <param name="username">Optional - SDK-side username override</param>
        /// <returns>True on AUTHENTICATED; false otherwise (see HorizonApp.Log for details)</returns>
        public async Task<bool> SignUpApple(string identityToken, string firstName = null, string lastName = null, string username = null)
        {
            ResetAuthStatus();
            if (string.IsNullOrEmpty(identityToken))
            {
                HorizonApp.Log.Error("Apple identity token is required");
                HorizonApp.Events.Publish(EventKeys.UserSignUpFailed, "INVALID_APPLE_TOKEN");
                return false;
            }

            return await SignUp(SignUpRequest.CreateApple(identityToken, firstName, lastName, username));
        }

        /// <summary>
        /// Internal signup method.
        /// </summary>
        private async Task<bool> SignUp(SignUpRequest request)
        {
            HorizonApp.Events.Publish(EventKeys.UserSignUpRequested, request);

            var response = await HorizonApp.Network.PostAsync<AuthResponse>("/api/v1/app/user-management/signup", request);
            RecordAuthStatus(response);

            if (response.IsSuccess && response.Data != null && !string.IsNullOrEmpty(response.Data.userId))
            {
                UpdateCurrentUser(response.Data, request.anonymousToken);
                CacheSession();

                HorizonApp.Log.Info("User signed up successfully");
                HorizonApp.Events.Publish(EventKeys.UserSignUpSuccess, _currentUser);

                return true;
            }
            else
            {
                string errorPayload = LastAuthStatus ?? (LastAuthHttpStatus == 409 ? "USER_ALREADY_EXISTS" : "NETWORK_ERROR");
                HorizonApp.Log.Error($"Signup failed (HTTP {LastAuthHttpStatus})");
                HorizonApp.Events.Publish(EventKeys.UserSignUpFailed, errorPayload);

                return false;
            }
        }

        // ===== SIGN IN =====

        /// <summary>
        /// Sign in with email and password.
        /// </summary>
        /// <param name="email">User email</param>
        /// <param name="password">User password</param>
        /// <returns>True if signin succeeded, false otherwise</returns>
        public async Task<bool> SignInEmail(string email, string password)
        {
            ResetAuthStatus();
            if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password))
            {
                HorizonApp.Log.Error("Email and password are required");
                return false;
            }

            var request = new SignInRequest
            {
                email = email,
                password = password,
                type = AuthType.EMAIL.ToString()
            };

            return await SignIn(request);
        }

        /// <summary>
        /// Sign in with Google authentication.
        /// </summary>
        /// <param name="googleAuthorizationCode">Google authorization code from Google Sign-In SDK</param>
        /// <param name="redirectUri">OAuth redirect URI. Leave empty for mobile apps (Android/iOS).</param>
        /// <returns>True if signin succeeded, false otherwise</returns>
        public async Task<bool> SignInGoogle(string googleAuthorizationCode, string redirectUri = "")
        {
            ResetAuthStatus();
            if (string.IsNullOrEmpty(googleAuthorizationCode))
            {
                HorizonApp.Log.Error("Google authorization code is required");
                return false;
            }

            var request = new SignInRequest
            {
                googleAuthorizationCode = googleAuthorizationCode,
                googleRedirectUri = redirectUri,
                type = AuthType.GOOGLE.ToString()
            };

            return await SignIn(request);
        }

        /// <summary>
        /// Sign in an existing Apple-registered user with a pre-obtained identity token.
        /// </summary>
        /// <param name="identityToken">JWT returned by Apple after user consent</param>
        /// <returns>True if signin succeeded, false otherwise</returns>
        public async Task<bool> SignInApple(string identityToken)
        {
            ResetAuthStatus();
            if (string.IsNullOrEmpty(identityToken))
            {
                HorizonApp.Log.Error("Apple identity token is required");
                HorizonApp.Events.Publish(EventKeys.UserSignInFailed, "INVALID_APPLE_TOKEN");
                return false;
            }

            var request = new SignInRequest
            {
                appleIdentityToken = identityToken,
                type = AuthType.APPLE.ToString()
            };

            return await SignIn(request);
        }

        /// <summary>
        /// Convenience end-to-end Apple Sign-In flow.
        /// On iOS opens the native ASAuthorizationController sheet via the AuthenticationServices
        /// bridge. On other platforms opens a system-browser OAuth redirect using the customer-
        /// configured Services ID. Harvests the identityToken, attempts SignInApple, and falls
        /// through to SignUpApple when the server responds HTTP 404 with USER_NOT_FOUND.
        /// </summary>
        /// <returns>True if signin or signup succeeded, false otherwise</returns>
        public async Task<bool> SignInWithApple()
        {
            ResetAuthStatus();
            HorizonApp.Log.Info("Starting Apple Sign-In end-to-end flow...");

            HorizonAppleSignInBridge.AppleAuthResult appleResult;
            try
            {
                appleResult = await HorizonAppleSignInBridge.RequestSignIn();
            }
            catch (Exception)
            {
                HorizonApp.Log.Error("Apple Sign-In bridge error");
                HorizonApp.Events.Publish(EventKeys.UserSignInFailed, "INVALID_APPLE_TOKEN");
                return false;
            }

            if (appleResult == null || !appleResult.Success || string.IsNullOrEmpty(appleResult.IdentityToken))
            {
                string code = appleResult?.ErrorCode ?? "INVALID_APPLE_TOKEN";
                HorizonApp.Log.Error("Apple Sign-In failed before backend call");
                HorizonApp.Events.Publish(EventKeys.UserSignInFailed, code);
                return false;
            }

            // Try sign-in first.
            bool signedIn = await SignInApple(appleResult.IdentityToken);
            if (signedIn)
            {
                return true;
            }

            // If backend says USER_NOT_FOUND, fall through to sign-up.
            if (LastAuthHttpStatus == 404 && LastAuthStatus == "USER_NOT_FOUND")
            {
                HorizonApp.Log.Info("No existing Apple user, falling through to SignUpApple");
                return await SignUpApple(appleResult.IdentityToken, appleResult.FirstName, appleResult.LastName);
            }

            return false;
        }

        /// <summary>
        /// Sign in with anonymous token.
        /// </summary>
        /// <param name="anonymousToken">The anonymous token from previous session</param>
        /// <returns>True if signin succeeded, false otherwise</returns>
        public async Task<bool> SignInAnonymous(string anonymousToken)
        {
            ResetAuthStatus();
            if (string.IsNullOrEmpty(anonymousToken))
            {
                HorizonApp.Log.Error("Anonymous token is required for sign in");
                return false;
            }

            var request = new SignInRequest
            {
                anonymousToken = anonymousToken,
                type = AuthType.ANONYMOUS.ToString()
            };

            return await SignIn(request);
        }

        /// <summary>
        /// Try to restore anonymous session from cached token.
        /// </summary>
        /// <returns>True if session was restored, false otherwise</returns>
        public async Task<bool> RestoreAnonymousSession()
        {
            ResetAuthStatus();
            string cachedToken = GetCachedAnonymousToken();

            if (string.IsNullOrEmpty(cachedToken))
            {
                HorizonApp.Log.Warning("No cached anonymous token found");
                return false;
            }

            HorizonApp.Log.Info("Attempting to restore anonymous session...");
            return await SignInAnonymous(cachedToken);
        }

        /// <summary>
        /// Guest start: restores the stored guest when a token exists, otherwise creates a new guest.
        /// A failed restore (network error, timeout) never creates another player as a fallback,
        /// because the progress of the stored guest would be orphaned. The game decides explicitly
        /// whether to retry or to call <see cref="ClearAnonymousToken"/> and <see cref="SignUpAnonymous"/>.
        /// </summary>
        /// <param name="displayName">Display name, used only when a new guest is created</param>
        /// <returns>True if signed in, false otherwise</returns>
        public async Task<bool> QuickSignInAnonymous(string displayName = "")
        {
            ResetAuthStatus();
            if (HasCachedAnonymousToken())
            {
                return await RestoreAnonymousSession();
            }

            return await SignUpAnonymous(displayName);
        }

        /// <summary>
        /// Internal signin method.
        /// </summary>
        private async Task<bool> SignIn(SignInRequest request)
        {
            HorizonApp.Events.Publish(EventKeys.UserSignInRequested, request);

            var response = await HorizonApp.Network.PostAsync<AuthResponse>("/api/v1/app/user-management/signin", request);
            RecordAuthStatus(response);

            if (response.IsSuccess && response.Data != null && response.Data.authStatus == "AUTHENTICATED")
            {
                UpdateCurrentUser(response.Data, request.anonymousToken);
                CacheSession();

                HorizonApp.Log.Info("User signed in successfully");
                HorizonApp.Events.Publish(EventKeys.UserSignInSuccess, _currentUser);

                return true;
            }
            else
            {
                string errorPayload = LastAuthStatus ?? "NETWORK_ERROR";
                HorizonApp.Log.Error($"Signin failed (HTTP {LastAuthHttpStatus})");
                HorizonApp.Events.Publish(EventKeys.UserSignInFailed, errorPayload);

                return false;
            }
        }

        // ===== LINK ACCOUNT =====

        /// <summary>
        /// Add an email and password to the signed-in account. A guest (anonymous) account becomes an
        /// email account, a non guest account keeps its sign in method and gains the provider.
        /// The user ID stays the same. The server sends a verification mail and answers
        /// USER_NOT_VERIFIED, which counts as success here; CurrentUser.IsEmailVerified stays false
        /// until the email is verified. A provider the user already has fails with PROVIDER_ALREADY_SET,
        /// one owned by another user with PROVIDER_ALREADY_LINKED (via EventKeys.UserLinkFailed).
        /// </summary>
        /// <param name="email">User email</param>
        /// <param name="password">User password</param>
        /// <returns>True if the account was linked, false otherwise</returns>
        public async Task<bool> LinkEmail(string email, string password)
        {
            if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password))
            {
                HorizonApp.Log.Error("Email and password are required");
                return false;
            }

            return await LinkAccount(new LinkAccountRequest
            {
                type = AuthType.EMAIL.ToString(),
                email = email,
                password = password
            });
        }

        /// <summary>
        /// Add a Google account to the signed-in account (guest or non guest, see <see cref="LinkEmail"/>).
        /// The user ID stays the same.
        /// </summary>
        /// <param name="googleAuthorizationCode">Google authorization code from Google Sign-In SDK</param>
        /// <param name="redirectUri">OAuth redirect URI. Leave empty for mobile apps (Android/iOS).</param>
        /// <returns>True if the account was linked, false otherwise</returns>
        public async Task<bool> LinkGoogle(string googleAuthorizationCode, string redirectUri = "")
        {
            if (string.IsNullOrEmpty(googleAuthorizationCode))
            {
                HorizonApp.Log.Error("Google authorization code is required");
                return false;
            }

            return await LinkAccount(new LinkAccountRequest
            {
                type = AuthType.GOOGLE.ToString(),
                googleAuthorizationCode = googleAuthorizationCode,
                googleRedirectUri = redirectUri
            });
        }

        /// <summary>
        /// Add an Apple account to the signed-in account (guest or non guest, see <see cref="LinkEmail"/>)
        /// using a pre-obtained identity token. The user ID stays the same.
        /// </summary>
        /// <param name="identityToken">JWT returned by Apple after user consent</param>
        /// <returns>True if the account was linked, false otherwise</returns>
        public async Task<bool> LinkApple(string identityToken)
        {
            if (string.IsNullOrEmpty(identityToken))
            {
                HorizonApp.Log.Error("Apple identity token is required");
                HorizonApp.Events.Publish(EventKeys.UserLinkFailed, "INVALID_APPLE_TOKEN");
                return false;
            }

            return await LinkAccount(new LinkAccountRequest
            {
                type = AuthType.APPLE.ToString(),
                appleIdentityToken = identityToken
            });
        }

        private async Task<bool> LinkAccount(LinkAccountRequest request) => (await LinkAccountCore(request, false)).IsSuccess;

        /// <summary>
        /// Internal link method. The current session token keeps working. A guest becomes the linked
        /// type and its anonymous token, deleted on the server, is removed locally. A non guest keeps its
        /// sign in method, its cached guest token of an earlier session is left alone.
        /// </summary>
        /// <param name="request">The link request without userId and sessionToken</param>
        /// <param name="isSteam">Steam: one attempt (a ticket is never reused) and Steam status mapping</param>
        private async Task<SteamAuthResult> LinkAccountCore(LinkAccountRequest request, bool isSteam)
        {
            if (!IsSignedIn)
            {
                HorizonApp.Log.Error("Linking requires a signed-in account");
                // The existing methods keep their NOT_GUEST code for a signed out caller, Steam is new.
                string signedOutCode = isSteam ? SteamErrorCodes.SessionRequired : "NOT_GUEST";
                HorizonApp.Events.Publish(EventKeys.UserLinkFailed, signedOutCode);
                return new SteamAuthResult { ErrorCode = signedOutCode, Error = signedOutCode };
            }

            bool wasGuest = _currentUser.IsAnonymous;
            string linkedUserId = _currentUser.UserId;
            string linkedToken = _currentUser.AccessToken;
            request.userId = linkedUserId;
            request.sessionToken = linkedToken;

            HorizonApp.Events.Publish(EventKeys.UserLinkRequested, request.type);

            var response = isSteam
                ? await HorizonApp.Network.PostOnceAsync<AuthResponse>(LinkEndpoint, request)
                : await HorizonApp.Network.PostAsync<AuthResponse>(LinkEndpoint, request);
            string authStatus = response.Data?.authStatus ?? SteamErrorCodes.AuthStatusOf(response.ErrorBody);

            // The session may have been replaced while the request was in flight.
            if (_currentUser == null || _currentUser.UserId != linkedUserId || _currentUser.AccessToken != linkedToken)
                return new SteamAuthResult { ErrorCode = SteamErrorCodes.SessionChanged, Error = SteamErrorCodes.SessionChanged };

            if (response.IsSuccess && response.Data != null &&
                (response.Data.authStatus == "AUTHENTICATED" || response.Data.authStatus == "USER_NOT_VERIFIED"))
            {
                ApplyLink(response.Data, request.type, wasGuest);

                HorizonApp.Log.Info($"Account {_currentUser.UserId} linked to {request.type}");
                HorizonApp.Events.Publish(EventKeys.UserDataChanged, _currentUser);
                HorizonApp.Events.Publish(EventKeys.UserLinkSuccess, _currentUser);

                return new SteamAuthResult { IsSuccess = true, UserId = _currentUser.UserId, SteamId = NullIfEmpty(_currentUser.SteamId) };
            }

            // Prefer the server-reported authStatus (e.g. PROVIDER_ALREADY_SET, INVALID_APPLE_TOKEN),
            // then the legacy 409 body {"error":"..."} a guest gets for a taken email or provider
            // (NetworkService reads only "message"), then the generic error.
            string errorPayload = isSteam
                ? (response.IsSuccess ? authStatus ?? SteamErrorCodes.InvalidResponse : SteamErrorCodes.ResolveAuth(response.StatusCode, response.ErrorCode, response.ErrorBody))
                : authStatus ?? SteamErrorCodes.ErrorTextOf(response.ErrorBody) ?? response.Error ?? response.Data?.message ?? "NETWORK_ERROR";

            HorizonApp.Log.Error($"Link failed: {errorPayload}");
            HorizonApp.Events.Publish(EventKeys.UserLinkFailed, errorPayload);

            return new SteamAuthResult { ErrorCode = errorPayload, Error = response.Error ?? errorPayload };
        }

        /// <summary>
        /// Apply a successful link response. The link response carries no access token: the current one keeps working.
        /// </summary>
        private void ApplyLink(AuthResponse data, string linkedType, bool wasGuest)
        {
            if (wasGuest)
            {
                _currentUser.Email = data.email ?? string.Empty;
                _currentUser.AuthType = linkedType;
                _currentUser.AppleUserId = data.appleUserId ?? string.Empty;
                _currentUser.IsPrivateRelayEmail = data.isPrivateRelayEmail;
                _currentUser.IsEmailVerified = data.isVerified;
                _currentUser.IsAnonymous = false;
                _currentUser.AnonymousToken = string.Empty;
                ClearAnonymousToken();
            }
            else
            {
                // A non guest keeps its sign in method and its stored email, like the server. Only the
                // new provider's fields are merged. Email and verification change only when linking EMAIL
                // (the server then holds the new, unverified email). Google and Apple answers carry the
                // provider's email and verified flag, which the server did not store, and the Apple relay
                // flag stays with the stored email.
                if (linkedType == nameof(AuthType.EMAIL) && !string.IsNullOrEmpty(data.email))
                {
                    _currentUser.Email = data.email;
                    _currentUser.IsPrivateRelayEmail = false;
                    _currentUser.IsEmailVerified = data.isVerified;
                }
                else if (linkedType == nameof(AuthType.APPLE) && !string.IsNullOrEmpty(data.appleUserId))
                {
                    _currentUser.AppleUserId = data.appleUserId;
                }
            }

            if (!string.IsNullOrEmpty(data.steamId)) _currentUser.SteamId = data.steamId;
            CacheSession();
        }

        // ===== CHECK AUTH =====

        /// <summary>
        /// Check if the current session token is still valid.
        /// </summary>
        /// <returns>True if session is valid, false otherwise</returns>
        public async Task<bool> CheckAuth()
        {
            if (!IsSignedIn)
            {
                HorizonApp.Log.Warning("No user signed in");
                return false;
            }

            string checkedUserId = _currentUser.UserId;
            string checkedToken = _currentUser.AccessToken;
            var request = new CheckAuthRequest
            {
                userId = checkedUserId,
                sessionToken = checkedToken
            };

            var response = await HorizonApp.Network.PostAsync<CheckAuthResponse>("/api/v1/app/user-management/check-auth", request);

            // A cached-session check may finish after a fresh sign-in replaces its token.
            // Its result must not publish events or sign out the newer session.
            if (_currentUser == null || _currentUser.UserId != checkedUserId || _currentUser.AccessToken != checkedToken)
                return false;

            if (response.IsSuccess && response.Data != null && response.Data.isAuthenticated)
            {
                HorizonApp.Log.Info("Session token is valid");
                HorizonApp.Events.Publish(EventKeys.UserAuthCheckSuccess, _currentUser);
                return true;
            }
            else
            {
                HorizonApp.Log.Warning("Session token is invalid or expired");
                HorizonApp.Events.Publish(EventKeys.UserAuthCheckFailed, response.Error);
                SignOut(); // Clear invalid session
                return false;
            }
        }

        // ===== EMAIL VERIFICATION =====

        /// <summary>
        /// Verify email with verification token.
        /// </summary>
        /// <param name="token">Verification token from email</param>
        /// <returns>True if verification succeeded, false otherwise</returns>
        public async Task<bool> VerifyEmail(string token)
        {
            if (string.IsNullOrEmpty(token))
            {
                HorizonApp.Log.Error("Verification token is required");
                return false;
            }

            var request = new VerifyEmailRequest { token = token };

            var response = await HorizonApp.Network.PostAsync<MessageResponse>("/api/v1/app/user-management/verify-email", request);

            if (response.IsSuccess && response.Data.success)
            {
                if (_currentUser != null)
                {
                    _currentUser.IsEmailVerified = true;
                    CacheSession();
                }

                HorizonApp.Log.Info("Email verified successfully");
                HorizonApp.Events.Publish(EventKeys.UserEmailVerified, token);

                return true;
            }
            else
            {
                HorizonApp.Log.Error($"Email verification failed: {response.Error ?? response.Data?.message}");
                return false;
            }
        }

        // ===== PASSWORD RESET =====

        /// <summary>
        /// Request a password reset email.
        /// </summary>
        /// <param name="email">User email</param>
        /// <returns>True if request succeeded, false otherwise</returns>
        public async Task<bool> ForgotPassword(string email)
        {
            if (string.IsNullOrEmpty(email))
            {
                HorizonApp.Log.Error("Email is required");
                return false;
            }

            var request = new ForgotPasswordRequest { email = email };

            var response = await HorizonApp.Network.PostAsync<MessageResponse>("/api/v1/app/user-management/forgot-password", request);

            if (response.IsSuccess && response.Data.success)
            {
                HorizonApp.Log.Info("Password reset email sent");
                HorizonApp.Events.Publish(EventKeys.UserPasswordResetRequested, email);

                return true;
            }
            else
            {
                HorizonApp.Log.Error($"Password reset request failed: {response.Error ?? response.Data?.message}");
                return false;
            }
        }

        /// <summary>
        /// Reset password with reset token.
        /// </summary>
        /// <param name="token">Reset token from email</param>
        /// <param name="newPassword">New password</param>
        /// <returns>True if reset succeeded, false otherwise</returns>
        public async Task<bool> ResetPassword(string token, string newPassword)
        {
            if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(newPassword))
            {
                HorizonApp.Log.Error("Token and new password are required");
                return false;
            }

            var request = new ResetPasswordRequest
            {
                token = token,
                newPassword = newPassword
            };

            var response = await HorizonApp.Network.PostAsync<MessageResponse>("/api/v1/app/user-management/reset-password", request);

            if (response.IsSuccess && response.Data.success)
            {
                HorizonApp.Log.Info("Password reset successful");
                HorizonApp.Events.Publish(EventKeys.UserPasswordResetSuccess, token);

                return true;
            }
            else
            {
                HorizonApp.Log.Error($"Password reset failed: {response.Error ?? response.Data?.message}");
                return false;
            }
        }

        // ===== CHANGE NAME =====

        /// <summary>
        /// Change the display name of the current user.
        /// </summary>
        /// <param name="newName">The new display name</param>
        /// <returns>True if name change succeeded, false otherwise</returns>
        public async Task<bool> ChangeName(string newName)
        {
            if (!IsSignedIn)
            {
                HorizonApp.Log.Error("User must be signed in to change name");
                return false;
            }

            if (string.IsNullOrEmpty(newName))
            {
                HorizonApp.Log.Error("New name is required");
                return false;
            }

            var request = new ChangeNameRequest
            {
                userId = _currentUser.UserId,
                sessionToken = _currentUser.AccessToken,
                newName = newName
            };

            var response = await HorizonApp.Network.PostAsync<CheckAuthResponse>("/api/v1/app/user-management/change-name", request);

            if (response.IsSuccess && response.Data != null && response.Data.isAuthenticated)
            {
                _currentUser.DisplayName = newName;
                CacheSession();

                HorizonApp.Log.Info($"Display name changed to: {newName}");
                HorizonApp.Events.Publish(EventKeys.UserDataChanged, _currentUser);

                return true;
            }
            else
            {
                HorizonApp.Log.Error($"Name change failed: {response.Error ?? response.Data?.authStatus ?? response.Data?.message}");
                return false;
            }
        }

        // ===== SIGN OUT =====

        /// <summary>
        /// Sign out the current user.
        /// </summary>
        /// <param name="keepAnonymousToken">If true and user is anonymous, preserves the anonymous token for future sign-in</param>
        public void SignOut(bool keepAnonymousToken = true)
        {
            // Save anonymous token before clearing if needed
            string anonymousTokenToKeep = null;
            if (keepAnonymousToken && _currentUser != null && _currentUser.IsAnonymous && !string.IsNullOrEmpty(_currentUser.AnonymousToken))
            {
                anonymousTokenToKeep = _currentUser.AnonymousToken;
                HorizonApp.Log.Info("Preserving anonymous token for future sign-in");
            }

            _currentUser?.Clear();
            ClearCachedSession();

            if (NetworkService.Instance != null)
            {
                NetworkService.Instance.ClearSessionToken();
            }

            // Restore anonymous token to cache if we're keeping it
            if (!string.IsNullOrEmpty(anonymousTokenToKeep))
            {
                SaveAnonymousToken(anonymousTokenToKeep);
            }

            HorizonApp.Log.Info("User signed out");
            HorizonApp.Events.Publish(EventKeys.UserSignOutSuccess, DateTime.UtcNow);
        }

        // ===== HELPER METHODS =====

        /// <summary>
        /// Update current user data from auth response.
        /// </summary>
        /// <param name="response">The auth response from signup/signin</param>
        /// <param name="sentAnonymousToken">The anonymous token this client sent with the request, if any.
        /// The signin response does not echo the token back, so it must be taken from the request -
        /// otherwise every session restore wipes it (TASK-451).</param>
        /// <param name="authType">Sign in method when the request names it (STEAM), else derived from the response</param>
        private void UpdateCurrentUser(AuthResponse response, string sentAnonymousToken = null, string authType = null)
        {
            // Signin responses omit isAnonymous; the anonymous signin request
            // carries the token that identifies the auth type.
            bool isAnonymous = response.isAnonymous || !string.IsNullOrEmpty(sentAnonymousToken);
            string anonymousToken = ResolveAnonymousToken(isAnonymous, response.anonymousToken, sentAnonymousToken);

            // Ensure _currentUser is initialized
            if (_currentUser == null)
            {
                _currentUser = new UserData();
            }

            _currentUser.UserId = response.userId;
            _currentUser.Email = response.email ?? string.Empty;
            _currentUser.DisplayName = response.username ?? string.Empty;
            _currentUser.AuthType = isAnonymous
                ? "ANONYMOUS"
                : authType ?? (!string.IsNullOrEmpty(response.appleUserId)
                    ? "APPLE"
                    : (!string.IsNullOrEmpty(response.googleId) ? "GOOGLE" : "EMAIL"));
            _currentUser.SteamId = response.steamId ?? string.Empty;
            _currentUser.AccessToken = response.accessToken ?? string.Empty;
            _currentUser.AnonymousToken = anonymousToken;
            _currentUser.AppleUserId = response.appleUserId ?? string.Empty;
            _currentUser.IsPrivateRelayEmail = response.isPrivateRelayEmail;
            _currentUser.IsEmailVerified = response.isVerified;
            _currentUser.IsAnonymous = isAnonymous;
            _currentUser.LastLoginTime = DateTime.UtcNow;

            // Set session token in network service
            if (NetworkService.Instance != null && !string.IsNullOrEmpty(response.accessToken))
            {
                NetworkService.Instance.SetSessionToken(response.accessToken);
            }

            // Save anonymous token separately for future sign-in. Must also run for
            // sign-in (not just signup), so a recovery token used on a new device
            // survives past the first session (TASK-451).
            if (isAnonymous && !string.IsNullOrEmpty(anonymousToken))
            {
                SaveAnonymousToken(anonymousToken);
            }

            HorizonApp.Events.Publish(EventKeys.UserDataChanged, _currentUser);
        }

        /// <summary>
        /// Pick the anonymous token to keep for an authenticated user: prefer the one
        /// the server echoes (signup), fall back to the one this client sent (signin).
        /// </summary>
        internal static string ResolveAnonymousToken(bool isAnonymous, string responseToken, string sentToken)
        {
            if (!isAnonymous)
                return string.Empty;

            if (!string.IsNullOrEmpty(responseToken))
                return responseToken;

            return sentToken ?? string.Empty;
        }

        /// <summary>
        /// Cache the current session to PlayerPrefs.
        /// </summary>
        private void CacheSession()
        {
            if (_currentUser != null && _currentUser.IsValid())
            {
                string json = JsonUtility.ToJson(_currentUser);
                PlayerPrefs.SetString("horizOn_UserSession", json);
                PlayerPrefs.Save();
            }
        }

        /// <summary>
        /// Load cached session from PlayerPrefs.
        /// </summary>
        private void LoadCachedSession()
        {
            if (PlayerPrefs.HasKey("horizOn_UserSession"))
            {
                try
                {
                    string json = PlayerPrefs.GetString("horizOn_UserSession");
                    var cachedUser = JsonUtility.FromJson<UserData>(json);

                    if (cachedUser != null && cachedUser.IsValid())
                    {
                        _currentUser = cachedUser;

                        if (NetworkService.Instance != null)
                        {
                            NetworkService.Instance.SetSessionToken(_currentUser.AccessToken);
                        }

                        HorizonApp.Log.Info("Cached session loaded");

                        // Verify session is still valid
                        _ = CheckAuth(); // Fire and forget
                    }
                    else
                    {
                        HorizonApp.Log.Warning("Cached session is invalid or empty");
                    }
                }
                catch (Exception e)
                {
                    HorizonApp.Log.Error($"Failed to load cached session: {e.Message}");
                }
            }
        }

        /// <summary>
        /// Clear cached session from PlayerPrefs.
        /// </summary>
        private void ClearCachedSession()
        {
            PlayerPrefs.DeleteKey("horizOn_UserSession");
            PlayerPrefs.Save();
        }

        /// <summary>
        /// Save anonymous token to PlayerPrefs for future sign-in.
        /// </summary>
        /// <param name="anonymousToken">The anonymous token to save</param>
        private void SaveAnonymousToken(string anonymousToken)
        {
            if (!string.IsNullOrEmpty(anonymousToken))
            {
                PlayerPrefs.SetString("horizOn_AnonymousToken", anonymousToken);
                PlayerPrefs.Save();
                HorizonApp.Log.Info("Anonymous token saved to cache");
            }
        }

        /// <summary>
        /// Get cached anonymous token from PlayerPrefs.
        /// </summary>
        /// <returns>The cached anonymous token, or null if not found or invalid</returns>
        private string GetCachedAnonymousToken()
        {
            if (PlayerPrefs.HasKey("horizOn_AnonymousToken"))
            {
                string token = PlayerPrefs.GetString("horizOn_AnonymousToken");

                // Validate token length (API requires max 32 chars)
                if (!string.IsNullOrEmpty(token) && token.Length <= 32)
                {
                    return token;
                }

                // Reading must never destroy an identity that may own valuable pending actions.
                HorizonApp.Log.Warning("Cached anonymous identity needs reconciliation. Token retained.");
            }
            return null;
        }

        /// <summary>
        /// Clear cached anonymous token from PlayerPrefs.
        /// </summary>
        public void ClearAnonymousToken()
        {
            PlayerPrefs.DeleteKey("horizOn_AnonymousToken");
            PlayerPrefs.Save();
            HorizonApp.Log.Info("Anonymous token cleared from cache");
        }

        /// <summary>
        /// Check if there is a cached anonymous token available.
        /// </summary>
        /// <returns>True if an anonymous token is cached, false otherwise</returns>
        public bool HasCachedAnonymousToken()
        {
            return PlayerPrefs.HasKey("horizOn_AnonymousToken") &&
                   !string.IsNullOrEmpty(PlayerPrefs.GetString("horizOn_AnonymousToken"));
        }
    }
}
