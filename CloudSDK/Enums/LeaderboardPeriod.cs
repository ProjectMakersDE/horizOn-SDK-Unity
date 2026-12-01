namespace PM.horizOn.Cloud.Enums
{
    /// <summary>
    /// Scoring period of a leaderboard read (TASK-1168). Only boards with a weekly or monthly
    /// schedule have a previous period.
    /// </summary>
    public enum LeaderboardPeriod
    {
        /// <summary>
        /// The running period (default). Nothing is sent, so servers without periods answer as before.
        /// </summary>
        Current,

        /// <summary>
        /// The period that ended last. Sent as <c>period=previous</c>; only on board key paths.
        /// A board without a previous period answers <c>NO_PREVIOUS_PERIOD</c>.
        /// </summary>
        Previous
    }
}
