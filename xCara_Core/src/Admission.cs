// Admission of a simulation-changing feature for the running mission (APIShared SimulationAgreement).
//
// Every feature is registered as "required"; its feature id contains every setting that changes the result. Different ids or
// unequal readiness refuse a multiplayer start; admission comes through the apply callback. Single player / editor:
// SimulationAgreement calls Apply(false) there, so the local readiness at the first "before initialization" point of the
// session counts (like APIShared's AiRaidAdmission). The xCara mods are documented as single player and editor only.
using System;
using System.Threading;
using APIShared;
using APIShared.Multiplayer;

namespace xCara.Core
{
    public sealed class Admission
    {
        private readonly string _owner;
        private readonly Func<bool> _ready;
        private volatile bool _local, _multiplayer;
        private long _session;

        public Admission(string ownerGuid, Func<bool> ready) { _owner = ownerGuid; _ready = ready; }

        /// <summary>Admitted for this mission (locally in single player, by agreement in multiplayer).</summary>
        public bool Active => _local || _multiplayer;
        public string FeatureId { get; private set; }

        /// <summary>Once on the Unity thread at plugin start, with the same id on every machine.</summary>
        public void Register(string featureId)
        {
            FeatureId = featureId;
            SimulationAgreement.Register(_owner, featureId, required: true, isReady: Ready, apply: enabled => _multiplayer = enabled);
        }

        private bool Ready()
        {
            try { return _ready(); } catch { return false; }
        }

        /// <summary>Lifecycle: true at the first initialization point of a new session.</summary>
        public bool OnInitialization(MissionLifecycleNotification n)
        {
            if (n == null || !n.IsBeforeInitialization || n.Context == null) return false;
            long id = n.Context.SessionId;
            if (Interlocked.Exchange(ref _session, id) == id) return false;
            _local = !n.Context.Mode.IsRealMultiplayer && Ready();
            return true;
        }

        public void OnEnd(MissionLifecycleNotification n)
        {
            Interlocked.Exchange(ref _session, 0);
            _local = false;
        }
    }
}
