using System;

namespace PM.horizOn.Cloud.Objects.Network.Requests
{
    /// <summary>
    /// Request object for user sign in.
    /// </summary>
    [Serializable]
    public class SignInRequest
    {
        public string type; // EMAIL, ANONYMOUS, GOOGLE, APPLE or STEAM
        public string email;
        public string password;
        public string anonymousToken;
        public string googleAuthorizationCode;
        public string googleRedirectUri;
        public string appleIdentityToken;
        /// <summary>Hex ticket from GetAuthTicketForWebApi(HorizonSteam.TicketIdentity), STEAM only.</summary>
        public string steamTicket;
        /// <summary>STEAM only: create the user when no user owns this Steam ID. Null leaves it out of the body.</summary>
        public bool? createIfMissing;
        /// <summary>STEAM only: initial name, used only when the user is created.</summary>
        public string displayName;
    }
}
