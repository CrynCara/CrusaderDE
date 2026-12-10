// Reusable marking engine (xCara Core): a variant of a Vanilla building (bazaar = inn, sheepfold = hunter's hut, weaver =
// tanner). Same procedure as the candle maker of Honey & Candles:
//   - BuildingStates table: value 0 "request" (owner request via chore), value 1 "state" (0 open, 1 variant, 2 refused),
//     then the variant's own extra values.
//   - Human buildings are held HoldTicks long with worker demand 0; if the request of the placing machine arrives (variant
//     placement mode of the build menu), the building becomes the variant, otherwise a normal Vanilla building.
//   - AI: built from an AIV entry of the variant (PendingPlayer) → variant at once. Other AI buildings stay Vanilla.
//   - WithWorkers = false: the variant keeps demand 0 and missing 0 (every tick), so it never hires a worker.
// Deterministic (simulation, ascending ids), agreement per variant feature id.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using APIShared;
using APIShared.Buildings;
using APIShared.Simulation;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Buildings;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace xCara.Core
{
    public sealed unsafe class BuildingVariant
    {
        public const int ValueRequest = 0, ValueState = 1, ValueBase = 2;
        public const int HoldTicks = 800;   // 20 s: Chore-Wunsch kam im Weber-Lauf 6 nach 5 s zu spät (Wirt schon eingestellt)
        private const int ScanTicks = 40;

        public readonly string Name;
        public readonly eStructs BaseType;
        private readonly string _tableId, _saveId;
        private readonly (string Name, int Max)[] _extra;

        public bool WithWorkers;
        /// <summary>Unity: platziert der lokale Spieler gerade diese Variante?</summary>
        public Func<bool> PlacementMode = () => false;
        /// <summary>Simulation: Spieler eines laufenden AIV-Baus dieser Variante, sonst 0.</summary>
        public Func<int> PendingPlayer = () => 0;
        /// <summary>Simulation: ein Gebäude wurde gerade Variante (id, gid, owner).</summary>
        public Action<int, uint, int> Tagged;
        /// <summary>Simulation: darf dieses Gebäude Variante werden? (z. B. Schäferei nur auf Gras). false → bleibt Vanilla.</summary>
        public AcceptFilterFn AcceptFilter;
        public delegate bool AcceptFilterFn(int id, GameBuilding* b, out string why);

        public BuildingStateTable Table { get; private set; }
        public readonly Admission Admission;
        /// <summary>GUID of the mod that owns this variant (BuildingStates table, tick, agreement).</summary>
        public readonly string Owner;
        private volatile bool _active;
        public bool IsActive => _active;
        /// <summary>Zählt Missionsbeginne/-enden (für Ticks anderer Klassen, die ihren Zustand neu fassen müssen).</summary>
        public int Generation => Volatile.Read(ref _generation);
        private IDisposable _spawn;
        private IMissionLifecycleCapability _lifecycle;

        private struct Held { public int Id; public uint Gid; public ushort Demand; public int Deadline; public bool HasDeadline; }
        public struct Tag { public int Id; public uint Gid; public int Owner; }
        private readonly object _sync = new object();
        private readonly List<Held> _held = new List<Held>();
        private readonly List<Tag> _tags = new List<Tag>();
        private int _generation, _seenGeneration = int.MinValue, _lastScan;
        private uint[] _published = new uint[1];

        public long Holds, Accepted, Refused, Released, DemandReapplied, RequestsSent, RequestsFailed, Unanswered;
        public volatile string LastUnanswered = "";

        // Punkt 5 (0.19.1): gesendete Wünsche verfolgen; bleibt einer ohne Ergebnis, wird das gemeldet statt still zu scheitern.
        private const int AnswerTicks = 600;   // 15 s Spielzeit
        private struct Asked { public int Id; public uint Gid; public int Since; public bool HasSince; public int Tries; }
        private const int RetryTicks = 120, MaxTries = 4;   // APIShared verwirft Wünsche für noch nicht lebende Gebäude still (NeedsInit direkt nach dem Bau)
        public long Retries;
        private readonly List<Asked> _asked = new List<Asked>();

        public BuildingVariant(string ownerGuid, string name, eStructs baseType, string tableId, string saveId, params (string Name, int Max)[] extra)
        {
            Owner = ownerGuid; Name = name; BaseType = baseType; _tableId = tableId; _saveId = saveId; _extra = extra ?? new (string, int)[0];
            Admission = new Admission(ownerGuid, () => _active);
        }

        public bool TryStart(ModApiClient api, out string reason)
        {
            if (!api.TryGetMissionLifecycle(out _lifecycle, out NativeCapabilityDiagnostic diag))
            { reason = $"Missions-Lebenszyklus nicht verfügbar ({diag?.State}): {diag?.Reason}"; return false; }
            var values = new List<BuildingStateValue>
            {
                new BuildingStateValue("request", 1, BuildingStateValueAccess.OwnerRequest),
                new BuildingStateValue("state", 2, BuildingStateValueAccess.Simulation),
            };
            foreach (var e in _extra) values.Add(new BuildingStateValue(e.Name, (byte)Math.Max(1, Math.Min(255, e.Max)), BuildingStateValueAccess.Simulation));
            var registration = new BuildingStateRegistration(Owner, _tableId, _saveId, new[] { BaseType }, values.ToArray())
            { AcceptsOwnerRequests = () => _active && Admission.Active };
            if (!BuildingStates.TryRegister(registration, out BuildingStateTable table, out reason))
            { reason = "BuildingStates-Tabelle nicht registriert: " + reason; return false; }
            Table = table;
            if (!SimulationTickEvents.TryRegister(Owner, _tableId, OnTick, out reason))
            { reason = "SimulationTickEvents nicht registriert: " + reason; return false; }
            if (!_lifecycle.TryRegisterObserver(_tableId, _ => MissionChanged(), n => { MissionChanged(); Admission.OnEnd(n); }, OnInitialization, out diag))
            { reason = $"Missions-Beobachter nicht registriert ({diag?.State}): {diag?.Reason}"; return false; }
            _spawn = BuildingR3EventHooks.OnBuildingSpawn.Observable.Subscribe(OnSpawn);
            _active = true;
            reason = string.Empty;
            return true;
        }

        private void MissionChanged()
        {
            Interlocked.Increment(ref _generation);
            Volatile.Write(ref _published, new uint[1]);
        }

        private void OnInitialization(MissionLifecycleNotification n)
        {
            if (n == null) return;
            Admission.OnInitialization(n);
            if (n.Kind == MissionLifecycleKind.Initialization && n.Phase == MissionInitializationPhase.NativeLoaded && _active && Admission.Active)
            {
                try { lock (_sync) RepairAfterLoad(); }
                catch (Exception e) { CorePlugin.Log.LogError($"{Name}: Reparatur nach dem Laden fehlgeschlagen: " + e); }
            }
        }

        // ================================================================ Bau (Simulation)

        private void OnSpawn(BuildingSpawnEventArgs args)
        {
            if (args == null || args.Phase != EventHookPhase.Post || !_active || !Admission.Active) return;
            if (args.ReturnValue <= 0 || args.ReturnValue > int.MaxValue) return;
            try
            {
                int id = (int)args.ReturnValue;
                GameBuilding* b = Ptr(id, 0, requireAlive: false);
                if (b == null || b->r_BuildingType != BaseType) return;
                int owner = b->r_PlayerIdOwner;
                if (owner < 1 || owner > 8) return;
                if (PendingPlayer() == owner)
                {
                    lock (_sync) { if (!_tags.Exists(t => t.Id == id)) Accept(id, b->r_GlobalId, b); }
                    return;
                }
                if (GamePlayerManagerAPI.Instance.IsAIPlayer(owner)) return;
                uint gid = b->r_GlobalId;
                lock (_sync)
                {
                    var h = new Held { Id = id, Gid = gid, Demand = b->r_TotalWorkersRequired };
                    if (h.Demand == 0) h.Demand = 1;
                    if (SimulationTickEvents.TryGetCurrentTick(out int now)) { h.Deadline = unchecked(now + HoldTicks); h.HasDeadline = true; }
                    b->r_TotalWorkersRequired = 0;
                    b->r_TotalMissingWorkers = 0;
                    _held.RemoveAll(x => x.Id == id);
                    _held.Add(h);
                    Holds++;
                }
                if (PlacementMode() && owner == GamePlayerManagerAPI.Instance.GetLocalPlayerId())
                    CorePlugin.PostToUnity(() => RequestTag(id, gid));
            }
            catch (Exception e) { CorePlugin.Log.LogError($"{Name}: Bau-Ereignis fehlgeschlagen: " + e); }
        }

        /// <summary>Unity: Markierungswunsch für ein eigenes Gebäude senden (auch für die Abnahme).</summary>
        public bool RequestTag(int id, uint gid) => SendTag(id, gid, 1);

        private bool SendTag(int id, uint gid, int tries)
        {
            BuildingStateTable t = Table;
            if (t == null) return false;
            try
            {
                var r = t.RequestChange(id, gid, ValueRequest, 1);
                CorePlugin.Log.LogInfo($"{Name}: Markierungswunsch für Gebäude {id} (GlobalId {gid}): {r}.");
                if (r.Submitted)
                {
                    Interlocked.Increment(ref RequestsSent);
                    lock (_sync) { _asked.RemoveAll(a => a.Id == id); _asked.Add(new Asked { Id = id, Gid = gid, Tries = tries }); }
                    return true;
                }
                Interlocked.Increment(ref RequestsFailed);
                CorePlugin.Log.LogWarning($"{Name}: Markierung für Gebäude {id} nicht gesendet ({r}).");
            }
            catch (Exception e) { Interlocked.Increment(ref RequestsFailed); CorePlugin.Log.LogError($"{Name}: Markierung fehlgeschlagen: " + e); }
            return false;
        }

        // ================================================================ Tick (Simulation)

        private void OnTick(int tick)
        {
            if (!_active || !Admission.Active) return;
            lock (_sync)
            {
                int generation = Volatile.Read(ref _generation);
                if (generation != _seenGeneration)
                {
                    _seenGeneration = generation;
                    _held.Clear();
                    RepairAfterLoad();
                    _lastScan = tick;
                }
                for (int i = _held.Count - 1; i >= 0; i--)
                {
                    Held h = _held[i];
                    if (!h.HasDeadline) { h.Deadline = unchecked(tick + HoldTicks); h.HasDeadline = true; _held[i] = h; }
                    GameBuilding* b = Ptr(h.Id, h.Gid);
                    if (b != null && (b->r_TotalWorkersRequired != 0 || b->r_TotalMissingWorkers != 0)) { b->r_TotalWorkersRequired = 0; b->r_TotalMissingWorkers = 0; }
                    byte req = b != null ? Table.GetValue(h.Id, h.Gid, ValueRequest) : (byte)0;
                    byte state = b != null ? Table.GetValue(h.Id, h.Gid, ValueState) : (byte)0;
                    switch (VariantLogic.DecideHeld(b != null, req, state, b != null && Worker(b), VariantLogic.Reached(tick, h.Deadline)))
                    {
                        case VariantLogic.Decision.Accept: Accept(h.Id, h.Gid, b); _held.RemoveAt(i); break;
                        case VariantLogic.Decision.Refuse: Refuse(h.Id, h.Gid); Release(b, h.Demand); _held.RemoveAt(i); break;
                        case VariantLogic.Decision.Release: Release(b, h.Demand); _held.RemoveAt(i); break;
                        case VariantLogic.Decision.Drop:
                            if (b == null)
                            {
                                GameBuilding* raw = Ptr(h.Id, h.Gid, requireAlive: false);
                                if (raw != null) CorePlugin.Log.LogWarning($"{Name}: gehaltenes Gebäude {h.Id} nicht (mehr) lebend (Zustand {raw->r_AliveState}) – Haltung beendet.");
                            }
                            _held.RemoveAt(i); break;
                    }
                }
                if (unchecked(tick - _lastScan) >= ScanTicks || unchecked(tick - _lastScan) < 0) { _lastScan = tick; Scan(); }
                Enforce();
                CheckAsked(tick);
            }
        }

        private void Accept(int id, uint gid, GameBuilding* b)
        {
            if (AcceptFilter != null && !AcceptFilter(id, b, out string why))
            {
                Table.TrySetFromSimulation(id, gid, ValueState, VariantLogic.StateRefused);
                if (b->r_TotalWorkersRequired == 0) b->r_TotalWorkersRequired = 1;
                Refused++;
                CorePlugin.Log.LogWarning($"{Name}: Gebäude {id} (Spieler {b->r_PlayerIdOwner}) bleibt Vanilla: {why}");
                return;
            }
            Table.TrySetFromSimulation(id, gid, ValueState, VariantLogic.StateActive);
            if (!WithWorkers) { b->r_TotalWorkersRequired = 0; b->r_TotalMissingWorkers = 0; }
            else if (b->r_TotalWorkersRequired == 0) b->r_TotalWorkersRequired = 1;
            int owner = b->r_PlayerIdOwner;
            if (!_tags.Exists(t => t.Id == id)) _tags.Add(new Tag { Id = id, Gid = gid, Owner = owner });
            Accepted++;
            Publish();
            CorePlugin.Log.LogInfo($"{Name}: Gebäude {id} (Spieler {owner}) ist jetzt {Name}.");
            try { Tagged?.Invoke(id, gid, owner); } catch (Exception e) { CorePlugin.Log.LogError($"{Name}: Tagged-Handler: " + e); }
        }

        private void CheckAsked(int tick)
        {
            for (int i = _asked.Count - 1; i >= 0; i--)
            {
                Asked a = _asked[i];
                if (!a.HasSince) { a.Since = tick; a.HasSince = true; _asked[i] = a; continue; }
                GameBuilding* b = Ptr(a.Id, 0, requireAlive: false);
                byte state = b != null && b->r_GlobalId == a.Gid ? Table.GetValue(a.Id, a.Gid, ValueState) : (byte)0;
                if (state == VariantLogic.StateActive) { _asked.RemoveAt(i); continue; }
                if (state == VariantLogic.StateRefused) { _asked.RemoveAt(i); continue; }   // Grund wurde bei der Ablehnung geloggt
                if (state == 0 && b != null && b->r_GlobalId == a.Gid && a.Tries < MaxTries && unchecked(tick - a.Since) >= RetryTicks &&
                    Table.GetValue(a.Id, a.Gid, ValueRequest) == 0 && b->r_PlayerIdOwner == GamePlayerManagerAPI.Instance.GetLocalPlayerId())
                {
                    // Wunsch nicht angekommen (meist: Gebäude war bei der Ausführung noch nicht IsAlive) → erneut senden.
                    _asked.RemoveAt(i);
                    Retries++;
                    int id = a.Id, tries = a.Tries + 1; uint gid = a.Gid;
                    CorePlugin.Log.LogInfo($"{Name}: Markierungswunsch für Gebäude {id} nicht angekommen (Zustand {b->r_AliveState}) – Versuch {tries}.");
                    CorePlugin.PostToUnity(() => SendTag(id, gid, tries));
                    continue;
                }
                if (unchecked(tick - a.Since) < AnswerTicks + RetryTicks * (MaxTries - 1) && a.Tries < MaxTries) continue;
                if (a.Tries >= MaxTries && unchecked(tick - a.Since) < RetryTicks * 2) continue;
                _asked.RemoveAt(i);
                Unanswered++;
                string why;
                if (b == null) why = "Gebäude-Slot leer";
                else if (b->r_GlobalId != a.Gid) why = $"GlobalId geändert ({a.Gid} → {b->r_GlobalId})";
                else
                {
                    byte req = Table.GetValue(a.Id, a.Gid, ValueRequest);
                    why = $"Typ {b->r_BuildingType}, Zustand {b->r_AliveState}, Besitzer {b->r_PlayerIdOwner}, Wunsch in Tabelle {req}, " +
                          $"Status {state}, gehalten {IsHeld(a.Id)}, Arbeiter {Worker(b)}, Bedarf {b->r_TotalWorkersRequired}" +
                          (req == 0 ? " – Wunsch kam nie an (Chore verworfen?)" : " – Wunsch liegt vor, aber keine Entscheidung");
                }
                LastUnanswered = $"{Name} {a.Id}: {why}";
                CorePlugin.Log.LogWarning($"{Name}: Markierungswunsch für Gebäude {a.Id} nach {AnswerTicks / 40} s ohne Ergebnis – bleibt Vanilla. {why}");
            }
        }

        private void Refuse(int id, uint gid)
        {
            Table.TrySetFromSimulation(id, gid, ValueState, VariantLogic.StateRefused);
            Refused++;
            CorePlugin.Log.LogWarning($"{Name}: Gebäude {id} hat schon einen Arbeiter – Markierung abgelehnt.");
        }

        private void Release(GameBuilding* b, ushort demand)
        {
            if (b == null) return;
            if (b->r_TotalWorkersRequired == 0) b->r_TotalWorkersRequired = demand;
            Released++;
        }

        private void Scan()
        {
            _tags.Clear();
            Span<GameBuilding> buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            fixed (GameBuilding* first = buildings)
            {
                for (int index = 0; index < buildings.Length; index++)
                {
                    GameBuilding* b = first + index;
                    if (b->r_GlobalId == 0 || !Living(b->r_AliveState) || b->r_BuildingType != BaseType) continue;
                    int owner = b->r_PlayerIdOwner;
                    if (owner < 1 || owner > 8) continue;
                    int id = index + 1;
                    uint gid = b->r_GlobalId;
                    byte state = Table.GetValue(id, gid, ValueState);
                    if (state == VariantLogic.StateActive) { _tags.Add(new Tag { Id = id, Gid = gid, Owner = owner }); continue; }
                    if (IsHeld(id)) continue;
                    switch (VariantLogic.DecideScanned(Table.GetValue(id, gid, ValueRequest), state, Worker(b)))
                    {
                        case VariantLogic.Decision.Accept: Accept(id, gid, b); break;
                        case VariantLogic.Decision.Refuse: Refuse(id, gid); break;
                    }
                }
            }
            Publish();
        }

        private void Enforce()
        {
            for (int i = _tags.Count - 1; i >= 0; i--)
            {
                Tag t = _tags[i];
                GameBuilding* b = Ptr(t.Id, t.Gid);
                if (b == null) { _tags.RemoveAt(i); Publish(); continue; }
                if (WithWorkers) continue;
                if (b->r_TotalWorkersRequired != 0 || b->r_TotalMissingWorkers != 0)
                { b->r_TotalWorkersRequired = 0; b->r_TotalMissingWorkers = 0; DemandReapplied++; }
            }
        }

        private void RepairAfterLoad()
        {
            _tags.Clear();
            Span<GameBuilding> buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            fixed (GameBuilding* first = buildings)
            {
                for (int index = 0; index < buildings.Length; index++)
                {
                    GameBuilding* b = first + index;
                    if (b->r_GlobalId == 0 || !Living(b->r_AliveState) || b->r_BuildingType != BaseType) continue;
                    int owner = b->r_PlayerIdOwner;
                    if (owner < 1 || owner > 8) continue;
                    int id = index + 1;
                    byte state = Table.GetValue(id, b->r_GlobalId, ValueState);
                    if (state == VariantLogic.StateActive)
                    {
                        _tags.Add(new Tag { Id = id, Gid = b->r_GlobalId, Owner = owner });
                        if (!WithWorkers) { b->r_TotalWorkersRequired = 0; b->r_TotalMissingWorkers = 0; }
                    }
                    else if (b->r_TotalWorkersRequired == 0) b->r_TotalWorkersRequired = 1;   // in der Haltezeit gespeichert
                }
            }
            Publish();
        }

        // ---- Abfragen

        /// <summary>Simulation: markierte lebende Gebäude (Stand des letzten Scans/Ticks), aufsteigende ID.</summary>
        public List<Tag> Tags { get { lock (_sync) return new List<Tag>(_tags); } }

        public bool IsTagged(int id, uint gid) => VariantLogic.IsTagged(Volatile.Read(ref _published), id, gid);

        public int[] PublishedIds()
        {
            uint[] g = Volatile.Read(ref _published);
            var ids = new List<int>();
            for (int i = 1; i < g.Length; i++) if (g[i] != 0) ids.Add(i);
            return ids.ToArray();
        }

        private void Publish()
        {
            int max = 0;
            foreach (Tag t in _tags) if (t.Id > max) max = t.Id;
            var gids = new uint[max + 1];
            foreach (Tag t in _tags) gids[t.Id] = t.Gid;
            if (!VariantLogic.SameTags(gids, Volatile.Read(ref _published))) Volatile.Write(ref _published, gids);
        }

        private bool IsHeld(int id) { foreach (Held h in _held) if (h.Id == id) return true; return false; }
        private static bool Living(AliveState s) => s == AliveState.IsAlive || s == AliveState.NeedsInit;
        private static bool Worker(GameBuilding* b) => VariantLogic.HasWorker(b->r_TotalCurrentWorkers, b->r_WorkerId_1, b->r_WorkerId_2, b->r_WorkerId_3);

        public static GameBuilding* Ptr(int id, uint gid, bool requireAlive = true)
        {
            Span<GameBuilding> buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            if (id < 1 || id > buildings.Length) return null;
            fixed (GameBuilding* first = buildings)
            {
                GameBuilding* b = first + (id - 1);
                if (b->r_GlobalId == 0 || (gid != 0 && b->r_GlobalId != gid)) return null;
                if (requireAlive && !Living(b->r_AliveState)) return null;
                return b;
            }
        }
    }
}
