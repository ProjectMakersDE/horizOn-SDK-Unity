namespace PM.horizOn.Cloud.Core
{
    /// <summary>
    /// Steam values the game passes to its own Steam library. The SDK takes no Steamworks dependency.
    /// </summary>
    public static class HorizonSteam
    {
        /// <summary>
        /// Identity for <c>SteamUser.GetAuthTicketForWebApi</c>. horizOn rejects tickets created for any
        /// other identity. Request a fresh ticket for every SignInSteam and LinkSteam call.
        /// </summary>
        public const string TicketIdentity = "horizon";
    }
}
