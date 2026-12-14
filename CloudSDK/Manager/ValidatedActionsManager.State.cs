using System.Threading.Tasks;
using PM.horizOn.Cloud.Core;
using PM.horizOn.Cloud.Enums;
using PM.horizOn.Cloud.Objects.Network.Requests;
using PM.horizOn.Cloud.Objects.Network.Responses;
using PM.horizOn.Cloud.Transport;
using PM.horizOn.Cloud.Service;

namespace PM.horizOn.Cloud.Manager
{
    /// <summary>
    /// Validated Actions Part 2 (TASK-887): server-owned player state.
    /// Currency and loot counters are written only by the server, through <c>earned</c> of an
    /// accepted validated run. The SDK reads them with <see cref="GetState"/> and keeps the last
    /// known state in <see cref="CurrentState"/>. There is no method that writes the state.
    ///
    /// Cloud save as a mirror: copy the state into your save for display and offline start, load
    /// it with <see cref="GetState"/> on start and overwrite the copy with it (never the other
    /// way round), and never send a cloud save value back as a balance. Values earned offline go
    /// into <c>earned</c> of the next validated run.
    /// </summary>
    public partial class ValidatedActionsManager
    {
        private PlayerState _currentState;
        private string _currentStateUserId, _currentStateScope;
        private NetworkService _currentStateNetwork;

        /// <summary>
        /// Last known server-owned state of the signed-in player: from the last successful
        /// <see cref="GetState"/> or the last accepted submit that carried a state, whichever came
        /// last. <c>requested</c> and <c>credited</c> are always 0 here (read them from the submit
        /// result). Null before the first load, after sign-out and when another player signed in.
        /// </summary>
        public PlayerState CurrentState
        {
            get
            {
                if (_currentState != null && (!BelongsToCurrentUser(_currentStateUserId) || _currentStateScope != null && (_currentStateScope != RunScope() || !ReferenceEquals(_currentStateNetwork, HorizonApp.Network))))
                {
                    _currentState = null;
                    _currentStateUserId = null;
                }
                return _currentState;
            }
        }

        /// <summary>
        /// Load the server-owned values of the signed-in player
        /// (GET /api/v1/app/validated-actions/state). Every value defined in the rules of the API
        /// key is listed, sorted by key (balance 0 when never earned); <c>values</c> is empty when
        /// the rules define no values. On success the state becomes <see cref="CurrentState"/> and
        /// <see cref="EventKeys.ValidatedStateLoaded"/> (308) is published. No cache: every call
        /// asks the server.
        /// </summary>
        /// <returns>The state, or null on failure (then <see cref="ValidatedActionsManager.LastErrorCode"/> is set,
        /// for example SESSION_REQUIRED or NOT_SUPPORTED)</returns>
        public async Task<PlayerState> GetState()
        {
            if (!ValidatedActionsTransportContract.TryCreateGetStatePlan(
                    UserManager.Instance.CurrentUser,
                    HorizonApp.Network.GetSessionToken(),
                    out var plan,
                    out var localError))
            {
                return FailLocally<PlayerState>(localError, "User must be signed in to load the validated actions state");
            }

            var network = HorizonApp.Network; string scope = RunScope();
            var response = await network.GetAsync<PlayerState>(
                plan.Endpoint,
                useSessionToken: plan.UseSessionToken
            );

            if (!ReferenceEquals(network, HorizonApp.Network) || scope != RunScope()) return FailLocally<PlayerState>("STALE_RESPONSE", "Validated state identity changed");
            if (!response.IsSuccess || response.Data == null)
            {
                LastErrorCode = ResolveErrorCode(response);
                HorizonApp.Log.Error($"Validated actions state load failed ({LastErrorCode}): {response.Error}");
                return null;
            }

            PlayerState state = response.Data;
            state.Normalize();
            LastErrorCode = null;

            if (BelongsToCurrentUser(plan.UserId))
            {
                // A sign-out or another sign-in during the request must not take over this state.
                SetCurrentState(state.WithoutRunDetails(), plan.UserId);
            }

            HorizonApp.Log.Info($"Validated actions state loaded: {state.values.Length} values ({state.day})");
            if (!ReferenceEquals(network, HorizonApp.Network) || scope != RunScope()) return FailLocally<PlayerState>("STALE_RESPONSE", "Validated state changed during logging");
            HorizonApp.Events.Publish(EventKeys.ValidatedStateLoaded, state);
            return ReferenceEquals(network, HorizonApp.Network) && scope == RunScope() ? state : FailLocally<PlayerState>("STALE_RESPONSE", "Validated state changed during callback");
        }

        /// <summary>
        /// Load the opponents of a board with targeting (TASK-1206,
        /// GET /api/v1/app/validated-actions/targets): up to the configured number of players directly
        /// ahead of the signed-in player, nearest first. A win against a target earns its
        /// <see cref="ValidatedTarget.distance"/>. Start the attack with
        /// <see cref="ValidatedActionsManager.StartRun(string, ValidatedRunContext, string)"/> and the
        /// target's <see cref="ValidatedTarget.targetRef"/>. No cache: every call asks the server.
        /// </summary>
        /// <param name="leaderboardKey">Board with targeting in the rules</param>
        /// <returns>The targets, or null on failure (then <see cref="ValidatedActionsManager.LastErrorCode"/> is set,
        /// for example SESSION_REQUIRED, BOARD_KEY_REQUIRED or LEADERBOARD_NOT_FOUND)</returns>
        public async Task<ValidatedTargets> GetTargets(string leaderboardKey)
        {
            if (!ValidatedActionsTransportContract.TryCreateGetTargetsPlan(
                    UserManager.Instance.CurrentUser,
                    HorizonApp.Network.GetSessionToken(),
                    leaderboardKey,
                    out var plan,
                    out var localError))
            {
                return FailLocally<ValidatedTargets>(localError, localError == ValidatedActionsErrorCodes.BoardKeyRequired
                    ? "Validated targets need a board key"
                    : "User must be signed in to load validated targets");
            }

            var network = HorizonApp.Network; string scope = RunScope();
            var response = await network.GetAsync<ValidatedTargets>(plan.Endpoint, useSessionToken: plan.UseSessionToken);

            if (!ReferenceEquals(network, HorizonApp.Network) || scope != RunScope()) return FailLocally<ValidatedTargets>("STALE_RESPONSE", "Validated targets identity changed");
            if (!response.IsSuccess || response.Data == null)
            {
                LastErrorCode = ResolveErrorCode(response);
                HorizonApp.Log.Error($"Validated targets load failed ({LastErrorCode}): {response.Error}");
                return null;
            }

            LastErrorCode = null;
            HorizonApp.Log.Info($"Validated targets loaded: {response.Data.targets.Length} targets");
            return response.Data;
        }

        /// <summary>
        /// Adopt the state a run start carried (TASK-1206, start costs). A start without a state keeps
        /// the previous <see cref="CurrentState"/>.
        /// </summary>
        private void AdoptStartState(ValidatedRun run, string userId)
        {
            PlayerState cached = ValidatedActionsTransportContract.StateToCache(run.state);
            if (cached == null || !BelongsToCurrentUser(userId))
            {
                return;
            }

            SetCurrentState(cached, userId);
            HorizonApp.Events.Publish(EventKeys.ValidatedStateLoaded, cached);
        }

        partial void OnStateReceived(ValidatedSubmitResult result)
        {
            PlayerState cached = ValidatedActionsTransportContract.StateToCache(result.state);
            if (cached == null)
            {
                // No state in the result: keep the previous CurrentState.
                return;
            }

            var user = UserManager.Instance.CurrentUser;
            if (user == null || !user.IsValid())
            {
                return;
            }

            SetCurrentState(cached, user.UserId);
            HorizonApp.Events.Publish(EventKeys.ValidatedStateLoaded, cached);
        }

        private void SetCurrentState(PlayerState state, string userId)
        {
            _currentState = state;
            _currentStateUserId = userId;
            _currentStateScope = RunScope(); _currentStateNetwork = HorizonApp.Network;
        }
    }
}
