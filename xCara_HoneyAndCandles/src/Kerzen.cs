// Kerzenzieher (0.6.0) – Simulationsseite. Der Kerzenzieher ist eine VARIANTE DER BRAUEREI (STRUCT_BREWERS_WORKSHOP 18):
// eine echte native Brauerei, von diesem Plugin markiert. Kein neuer Gebäudetyp, kein ungenutzter nativer Platz.
// Ohne das Plugin ist sie einfach eine Brauerei (siehe README: Arbeiterbedarf 0 steht dann aber im Spielstand).
//
// Markierung: APIShared BuildingStates, Tabelle "candle-maker" (Spielstand-Eintrag "xCara.Candles.Makers"):
//   Wert 0 "candle-request" (Besitzer-Anfrage, max 1): der platzierende Rechner schickt nach dem Bau
//          RequestChange(id, GlobalId, 0, 1) – eine authentifizierte Chore, auf allen Rechnern im selben Tick
//          angewandt, nur für Gebäude des Absenders (BUILDING_STATE.md "Owner requests").
//   Wert 1 "candle-state" (Simulation, max 2): 0 offen, 1 Kerzenzieher, 2 abgelehnt. Nur dieser Code setzt ihn,
//          deterministisch im Simulations-Tick (KerzenLogic).
//
// Kein Brauer/kein Bier: native Einstellung liest nur den Datensatz (verifiziert, all.c):
//   FUN_1800c98a0 (Gebäudeschleife) rechnet "fehlende Arbeiter" +0x1F8 = Bedarf +0x1F4 − anwesend +0x1F6 NUR wenn
//   Bedarf > 0; sonst bleibt +0x1F8 unverändert stehen. FUN_1800b6890 (Einstellungsliste) nimmt Gebäude mit
//   +0x1F8 > 0, FUN_1800b6340 stellt ein. Darum setzt der Kerzenzieher BEIDE Felder auf 0 (Bedarf und fehlend).
//   Laden: FUN_1800c8380 schreibt den Bedarf aus der Tabelle 0x2E5DE0 nur bei abweichender Spielstand-Version neu
//   (FUN_1800ca0d0); sonst kommt der gespeicherte Wert (0) zurück. Trotzdem wird nach jedem Laden (NativeLoaded und
//   erster Tick) und in jedem Tick für jeden Kerzenzieher nachgezogen.
//
// Zeitfenster Platzieren → Markierung: die Chore kommt 1+ Ticks nach dem Bau, die native Einstellung läuft jeden Tick.
// Deshalb HALTEN: jede neu gebaute Brauerei eines menschlichen Spielers (nicht KI) startet auf allen Rechnern gleich
// (OnBuildingSpawn Post, Simulation) mit Bedarf 0 und fehlend 0. Kommt der Wunsch innerhalb von HoldTicks, wird sie
// Kerzenzieher; sonst bekommt sie ihren Bedarf zurück (normale Brauerei, stellt ≤ 5 s später ein). Ein später
// Wunsch wird noch angenommen, solange kein Arbeiter zugeteilt ist; sonst abgelehnt (bleibt Brauerei).
// KI-Brauereien werden nie gehalten und nie markiert.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using APIShared;
using APIShared.Buildings;
using APIShared.Simulation;
using R3;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Buildings;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    internal static unsafe class Kerzen
    {
        internal const string TableId = "candle-maker";
        internal const string SaveId = "xCara.Candles.Makers";
        internal const eStructs BaseType = eStructs.STRUCT_BREWERS_WORKSHOP;   // 18
        internal const string BaseCommand = "STRUCT_BREWERS_WORKSHOP";
        internal const int BaseMapper = 76;                                     // MAPPER_BREWER
        internal const int HoldTicks = 200;                                     // 5 Spielsekunden (40 Ticks = 1 s)
        internal const int ValueRequest = 0, ValueState = 1;
        /// <summary>0.8.0: Kerzen, die beim Abliefern keinen Lagerplatz fanden (der Kette-Tick lagert sie je Sekunde nach).</summary>
        internal const int ValueBuffer = 2;
        private const int DemandTableRva = 0x2E5DE0;                            // int je Typ, Brauerei = 1 (verifiziert)
        private const int ScanTicks = 40;

        internal static BuildingStateTable Table { get; private set; }
        /// <summary>CrusaderDE.dll (Script Extender LibraryLoaded, aus Plugin.Awake).</summary>
        internal static IntPtr ModuleHandle;
        private static volatile bool _active;
        private static ushort _tableDemand = 1;
        private static IDisposable _spawn;
        private static IMissionLifecycleCapability _lifecycle;

        internal static bool IsActive => _active;
        internal static readonly Admission Admission = new Admission(Plugin.Guid, () => _active);
        // v2 (0.8.0): mit Kerzenkette stellt der Kerzenzieher einen Brauer ein (Produktion über Kette.cs).
        internal static string FeatureId => $"candle-maker-v3-h{HoldTicks}-a{(KerzenAiv.IsInstalled ? 1 : 0)}";
        /// <summary>Produktion (Brauer holt Wachs, bringt Kerzen): nur wenn die Kerzenkette in dieser Mission zugelassen ist;
        /// sonst wie 0.6/0.7 ohne Arbeiter.</summary>
        internal static bool Production => Kette.MissionActive;

        private struct Held { public int Id; public uint Gid; public ushort Demand; public int Deadline; public bool HasDeadline; }
        private struct Tag { public int Id; public uint Gid; }
        private static readonly HashSet<uint> WarnedWorker = new HashSet<uint>();

        // Nur unter _sync (Spawn-Ereignis, Tick und NativeLoaded laufen alle in der Simulation bzw. beim Laden).
        private static readonly object _sync = new object();
        private static readonly List<Held> HeldList = new List<Held>();
        private static readonly List<Tag> Tags = new List<Tag>();
        private static int _generation, _seenGeneration = int.MinValue, _lastScan;

        // Veröffentlichung für Paint/Panel (Unity-Thread liest ohne Sperre): GlobalId je Gebäude-ID.
        private static uint[] _published = new uint[1];

        // ---- Zähler (Prozess, nicht gespeichert) für die Diagnose
        internal static long Holds, HoldsReleased, HoldReapplied, HoldsDropped, Accepted, Refused, DemandReapplied, LoadRepairs, TaggedWithWorker,
                             RequestsSent, RequestsFailed;
        internal static string LastRequestFailure;

        /// <summary>Unity-Start nach APIShared-Bereitschaft. Alles oder nichts; bei Fehlschlag bleibt jede Brauerei Vanilla.</summary>
        internal static bool TryStart(ModApiClient api, out string reason)
        {
            // Feldversätze des SE-Gebäudes = nativer Versatz − 0x5C (ImkerStubs.BuildingRecordBias).
            const int bias = ImkerStubs.BuildingRecordBias;
            var expected = new (string Field, int Offset)[]
            {
                ("r_BuildingType", 0x12E - bias), ("r_PlayerIdOwner", 0x132 - bias), ("r_GlobalId", 0x134 - bias),
                ("r_TotalWorkersRequired", 0x1F4 - bias), ("r_TotalCurrentWorkers", 0x1F6 - bias),
                ("r_TotalMissingWorkers", 0x1F8 - bias), ("r_WorkerId_1", 0x1FA - bias), ("r_WorkerId_2", 0x1FC - bias),
                ("r_WorkerId_3", 0x1FE - bias),
            };
            foreach (var e in expected)
            {
                int actual = (int)Marshal.OffsetOf(typeof(GameBuilding), e.Field);
                if (actual != e.Offset) { reason = $"GameBuilding.{e.Field} liegt bei 0x{actual:X}, erwartet 0x{e.Offset:X}."; return false; }
            }
            try
            {
                long module = (long)ModuleHandle;
                int raw = module != 0 ? *(int*)(module + DemandTableRva + (int)BaseType * 4) : 1;
                _tableDemand = KerzenLogic.SaneTableDemand(raw);
                if (raw != _tableDemand) Plugin.Log.LogWarning($"Kerzenzieher: native Bedarfstabelle Brauerei = {raw}, nehme {_tableDemand}.");
            }
            catch (Exception e) { _tableDemand = 1; Plugin.Log.LogWarning("Kerzenzieher: Bedarfstabelle nicht lesbar (" + e.Message + "), nehme 1."); }

            if (!api.TryGetMissionLifecycle(out _lifecycle, out NativeCapabilityDiagnostic diag))
            { reason = $"Missions-Lebenszyklus nicht verfügbar ({diag?.State}): {diag?.Reason}"; return false; }

            var registration = new BuildingStateRegistration(Plugin.Guid, TableId, SaveId,
                new[] { BaseType },
                new[]
                {
                    new BuildingStateValue("candle-request", 1, BuildingStateValueAccess.OwnerRequest),
                    new BuildingStateValue("candle-state", 2, BuildingStateValueAccess.Simulation),
                    new BuildingStateValue("buffered-candles", 255, BuildingStateValueAccess.Simulation),   // 0.8.0, am Ende
                })
            { AcceptsOwnerRequests = () => _active && Admission.Active };   // auf allen Rechnern gleich (Einigung)
            if (!BuildingStates.TryRegister(registration, out BuildingStateTable table, out reason))
            { reason = "BuildingStates-Tabelle nicht registriert: " + reason; return false; }
            Table = table;

            if (!SimulationTickEvents.TryRegister(Plugin.Guid, "candle-maker", OnTick, out reason))
            { reason = "SimulationTickEvents nicht registriert: " + reason; return false; }

            if (!_lifecycle.TryRegisterObserver("candle-maker", _ => MissionChanged(), n => { MissionChanged(); Admission.OnEnd(n); }, OnInitialization, out diag))
            { reason = $"Missions-Beobachter nicht registriert ({diag?.State}): {diag?.Reason}"; return false; }

            _spawn = BuildingR3EventHooks.OnBuildingSpawn.Observable.Subscribe(OnSpawn);
            _active = true;
            reason = string.Empty;
            return true;
        }

        private static void MissionChanged()
        {
            Interlocked.Increment(ref _generation);
            Volatile.Write(ref _published, new uint[1]);
            KerzenUi.MissionChanged();
        }

        private static void OnInitialization(MissionLifecycleNotification n)
        {
            if (n == null) return;
            Admission.OnInitialization(n);
            if (n.Kind == MissionLifecycleKind.Initialization && n.Phase == MissionInitializationPhase.NativeLoaded)
            {
                // Spielstand ist geladen (inkl. BuildingStates-Eintrag), die Simulation läuft noch nicht: sofort reparieren,
                // damit die erste Einstellungsrunde keinen Kerzenzieher sieht. Auf allen Rechnern gleich (gleicher Spielstand).
                if (!_active || !Admission.Active) return;
                try { lock (_sync) RepairAfterLoad(); }
                catch (Exception e) { Plugin.Log.LogError("Kerzenzieher: Reparatur nach dem Laden fehlgeschlagen: " + e); }
            }
        }

        // ================================================================ Bau (Simulation, alle Rechner)

        private static void OnSpawn(BuildingSpawnEventArgs args)
        {
            if (args == null || args.Phase != EventHookPhase.Post || !_active || !Admission.Active) return;
            if (args.ReturnValue <= 0 || args.ReturnValue > int.MaxValue) return;
            try
            {
                int id = (int)args.ReturnValue;
                GameBuilding* b = Ptr(id, 0, requireAlive: false);
                if (b == null || b->r_BuildingType != BaseType) return;
                int owner = b->r_PlayerIdOwner;
                // 0.12.0: Bau aus dem AIV-Eintrag Mapper 172 (KerzenAiv, gleicher nativer Aufruf) → sofort Kerzenzieher.
                if (owner >= 1 && owner <= 8 && KerzenAiv.PendingPlayer == owner)
                {
                    lock (_sync) { if (!Tags.Exists(t => t.Id == id)) Accept(id, b->r_GlobalId, b); }
                    KerzenAiv.NoteTagged();
                    return;
                }
                if (owner < 1 || owner > 8 || GamePlayerManagerAPI.Instance.IsAIPlayer(owner)) return;   // KI (ohne 172): nie
                uint gid = b->r_GlobalId;
                lock (_sync)
                {
                    var h = new Held { Id = id, Gid = gid, Demand = b->r_TotalWorkersRequired };
                    if (h.Demand == 0) h.Demand = _tableDemand;
                    if (SimulationTickEvents.TryGetCurrentTick(out int now)) { h.Deadline = unchecked(now + HoldTicks); h.HasDeadline = true; }
                    b->r_TotalWorkersRequired = 0;
                    b->r_TotalMissingWorkers = 0;
                    HeldList.RemoveAll(x => x.Id == id);
                    HeldList.Add(h);
                    Holds++;
                    PublishHeld();
                }
                // Nur der platzierende Rechner: Kerzen-Modus des eigenen Baumenüs → Markierung anfragen (Unity-Thread).
                if (KerzenUi.PlacementMode && owner == GamePlayerManagerAPI.Instance.GetLocalPlayerId())
                    Plugin.PostToUnity(() => RequestTag(id, gid));
            }
            catch (Exception e) { Plugin.Log.LogError("Kerzenzieher: Bau-Ereignis fehlgeschlagen: " + e); }
        }

        // Unity-Thread.
        private static void RequestTag(int id, uint gid)
        {
            BuildingStateTable t = Table;
            if (t == null) return;
            try
            {
                var r = t.RequestChange(id, gid, ValueRequest, 1);
                if (r.Submitted) { Interlocked.Increment(ref RequestsSent); return; }
                Interlocked.Increment(ref RequestsFailed);
                LastRequestFailure = r.ToString();
                Plugin.Log.LogWarning($"Kerzenzieher: Markierung für Gebäude {id} nicht gesendet ({r}) – bleibt Brauerei.");
            }
            catch (Exception e)
            {
                Interlocked.Increment(ref RequestsFailed);
                LastRequestFailure = e.Message;
                Plugin.Log.LogError("Kerzenzieher: Markierung fehlgeschlagen: " + e);
            }
        }

        // ================================================================ Tick (Simulation, alle Rechner)

        private static void OnTick(int tick)
        {
            if (!_active || !Admission.Active) return;
            lock (_sync)
            {
                int generation = Volatile.Read(ref _generation);
                bool fresh = generation != _seenGeneration;
                if (fresh)
                {
                    _seenGeneration = generation;
                    WarnedWorker.Clear();
                    HeldList.Clear();                // Haltezeiten gelten nur innerhalb einer laufenden Mission
                    RepairAfterLoad();                // idempotent: auch nach Missionsstart ohne NativeLoaded-Meldung
                    _lastScan = tick;
                }

                for (int i = HeldList.Count - 1; i >= 0; i--)
                {
                    Held h = HeldList[i];
                    if (!h.HasDeadline) { h.Deadline = unchecked(tick + HoldTicks); h.HasDeadline = true; HeldList[i] = h; }
                    GameBuilding* b = Ptr(h.Id, h.Gid);
                    // Halten in jedem Tick erzwingen (Lauf 1, K4: auch falls etwas den Bedarf zurückschreibt).
                    if (b != null && (b->r_TotalWorkersRequired != 0 || b->r_TotalMissingWorkers != 0))
                    {
                        b->r_TotalWorkersRequired = 0;
                        b->r_TotalMissingWorkers = 0;
                        HoldReapplied++;
                    }
                    byte req = b != null ? Table.GetValue(h.Id, h.Gid, ValueRequest) : (byte)0;
                    byte state = b != null ? Table.GetValue(h.Id, h.Gid, ValueState) : (byte)0;
                    bool worker = b != null && Worker(b);
                    switch (KerzenLogic.DecideHeld(b != null, req, state, worker, KerzenLogic.Reached(tick, h.Deadline)))
                    {
                        case KerzenLogic.Decision.Accept: Accept(h.Id, h.Gid, b); HeldList.RemoveAt(i); break;
                        case KerzenLogic.Decision.Refuse: Refuse(h.Id, h.Gid); Release(b, h.Demand); HeldList.RemoveAt(i); break;
                        case KerzenLogic.Decision.Release: Release(b, h.Demand); HeldList.RemoveAt(i); break;
                        case KerzenLogic.Decision.Drop: HoldsDropped++; HeldList.RemoveAt(i); break;
                    }
                }

                if (fresh || unchecked(tick - _lastScan) >= ScanTicks || unchecked(tick - _lastScan) < 0)
                {
                    _lastScan = tick;
                    Scan();
                }
                Enforce();
                PublishHeld();
            }
        }

        private static void Accept(int id, uint gid, GameBuilding* b)
        {
            Table.TrySetFromSimulation(id, gid, ValueState, KerzenLogic.StateActive);
            if (Production) b->r_TotalWorkersRequired = _tableDemand;   // 0.8.0: Brauer einstellen (fehlend rechnet das Spiel)
            else
            {
                b->r_TotalWorkersRequired = 0;
                b->r_TotalMissingWorkers = 0;
            }
            if (!Tags.Exists(t => t.Id == id)) Tags.Add(new Tag { Id = id, Gid = gid });
            Accepted++;
            Publish();
            Plugin.Log.LogInfo($"Kerzenzieher: Gebäude {id} (Spieler {b->r_PlayerIdOwner}) ist jetzt ein Kerzenzieher" +
                               (Production ? " (stellt einen Brauer ein)." : "."));
        }

        private static void Refuse(int id, uint gid)
        {
            Table.TrySetFromSimulation(id, gid, ValueState, KerzenLogic.StateRefused);
            Refused++;
            Plugin.Log.LogWarning($"Kerzenzieher: Gebäude {id} hat schon einen Arbeiter – Markierung abgelehnt, bleibt Brauerei.");
        }

        private static void Release(GameBuilding* b, ushort demand)
        {
            if (b == null) return;
            if (b->r_TotalWorkersRequired == 0) b->r_TotalWorkersRequired = demand;
            HoldsReleased++;
            Plugin.Log.LogInfo($"Kerzenzieher: Haltezeit einer Brauerei beendet (Spieler {b->r_PlayerIdOwner}), Arbeiterbedarf wieder {b->r_TotalWorkersRequired}.");
        }

        // Jede Sekunde: Kerzenzieher-Liste aus der Tabelle neu (Abriss, Laden, Platz-Wiederverwendung) und späte Wünsche.
        private static void Scan()
        {
            Tags.Clear();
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
                    if (state == KerzenLogic.StateActive) { Tags.Add(new Tag { Id = id, Gid = gid }); continue; }
                    if (IsHeld(id)) continue;
                    switch (KerzenLogic.DecideScanned(Table.GetValue(id, gid, ValueRequest), state, Worker(b)))
                    {
                        case KerzenLogic.Decision.Accept: Accept(id, gid, b); break;
                        case KerzenLogic.Decision.Refuse: Refuse(id, gid); break;
                    }
                }
            }
            Publish();
            CandleMakerDiagnostics.PublishFromTick(Tags.Count, HeldList.Count, Describe());
        }

        // Jeden Tick: Kerzenzieher behalten Bedarf 0 und fehlend 0 (deckt jedes Zurückschreiben ab, auch nach dem Laden).
        private static void Enforce()
        {
            for (int i = Tags.Count - 1; i >= 0; i--)
            {
                Tag t = Tags[i];
                GameBuilding* b = Ptr(t.Id, t.Gid);
                if (b == null) { Tags.RemoveAt(i); Publish(); continue; }   // abgerissen/zerstört: Eintrag ist in BuildingStates inert
                if (Production)
                {
                    // 0.8.0: Kerzenzieher mit Brauer – Bedarf = Tabellenwert (Halten/Laden können 0 hinterlassen haben).
                    if (b->r_TotalWorkersRequired != _tableDemand) { b->r_TotalWorkersRequired = _tableDemand; DemandReapplied++; }
                    continue;
                }
                if (b->r_TotalWorkersRequired != 0 || b->r_TotalMissingWorkers != 0)
                {
                    b->r_TotalWorkersRequired = 0;
                    b->r_TotalMissingWorkers = 0;
                    DemandReapplied++;
                }
                if (Worker(b) && WarnedWorker.Add(t.Gid))
                {
                    TaggedWithWorker++;
                    Plugin.Log.LogWarning($"Kerzenzieher {t.Id}: unerwartet ist ein Arbeiter eingetragen (bleibt bis zu seinem Ende; einmalige Meldung).");
                }
            }
        }

        // Nach dem Laden (und am ersten Tick): Kerzenzieher Bedarf 0; nicht markierte Brauereien mit Bedarf 0 (in der
        // Haltezeit gespeichert) bekommen den Tabellenwert zurück.
        private static void RepairAfterLoad()
        {
            Span<GameBuilding> buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            Tags.Clear();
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
                    if (state == KerzenLogic.StateActive) Tags.Add(new Tag { Id = id, Gid = b->r_GlobalId });
                    ushort target = KerzenLogic.DemandAfterLoad(state, b->r_TotalWorkersRequired, _tableDemand, Production);
                    if (target != b->r_TotalWorkersRequired) { b->r_TotalWorkersRequired = target; LoadRepairs++; }
                    if (state == KerzenLogic.StateActive && !Production) b->r_TotalMissingWorkers = 0;
                }
            }
            Publish();
        }

        // Neu erzeugte Gebäude stehen zuerst auf NeedsInit (Einstellung verlangt IsAlive, b6890 +0x12C == 2).
        private static bool Living(AliveState s) => s == AliveState.IsAlive || s == AliveState.NeedsInit;

        private static bool IsHeld(int id)
        {
            foreach (Held h in HeldList) if (h.Id == id) return true;
            return false;
        }

        private static bool Worker(GameBuilding* b) =>
            KerzenLogic.HasWorker(b->r_TotalCurrentWorkers, b->r_WorkerId_1, b->r_WorkerId_2, b->r_WorkerId_3);

        private static GameBuilding* Ptr(int id, uint gid, bool requireAlive = true)
        {
            Span<GameBuilding> buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            if (id < 1 || id > buildings.Length) return null;
            fixed (GameBuilding* first = buildings)
            {
                GameBuilding* b = first + (id - 1);
                if (b->r_GlobalId == 0 || (gid != 0 && b->r_GlobalId != gid)) return null;
                if (requireAlive && !Living(b->r_AliveState)) return null;
                return b;   // native Verwaltung: Adresse bleibt fest
            }
        }

        private static void Publish()
        {
            int max = 0;
            foreach (Tag t in Tags) if (t.Id > max) max = t.Id;
            var gids = new uint[max + 1];
            foreach (Tag t in Tags) gids[t.Id] = t.Gid;
            if (!KerzenLogic.SameTags(gids, Volatile.Read(ref _published))) Volatile.Write(ref _published, gids);
        }

        private static List<CandleMakerDiagnostics.CandleMakerInfo> Describe()
        {
            var list = new List<CandleMakerDiagnostics.CandleMakerInfo>(Tags.Count);
            foreach (Tag t in Tags)
            {
                GameBuilding* b = Ptr(t.Id, t.Gid);
                if (b == null) continue;
                list.Add(new CandleMakerDiagnostics.CandleMakerInfo(t.Id, t.Gid, b->r_PlayerIdOwner, b->r_TotalWorkersRequired,
                    b->r_TotalCurrentWorkers, b->r_TotalMissingWorkers, b->r_WorkerId_1));
            }
            list.Sort((a, c) => a.BuildingId.CompareTo(c.BuildingId));
            return list;
        }

        // ================================================================ Lesen (jeder Thread, ohne Sperre)

        /// <summary>Ist das lebende Gebäude ein Kerzenzieher? Paint/Panel: liest nur die veröffentlichte Tabelle und die
        /// lebende GlobalId (kein BuildingStates-Zugriff, keine Sperre).</summary>
        internal static bool IsCandleMaker(int buildingId)
        {
            uint[] gids = Volatile.Read(ref _published);
            if (buildingId <= 0 || buildingId >= gids.Length || gids[buildingId] == 0) return false;
            Span<GameBuilding> buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            if (buildingId > buildings.Length) return false;
            ref GameBuilding b = ref buildings[buildingId - 1];
            return Living(b.r_AliveState) && KerzenLogic.IsTagged(gids, buildingId, b.r_GlobalId);
        }

        internal static bool IsCandleMaker(int buildingId, uint globalId)
        {
            uint[] gids = Volatile.Read(ref _published);
            return KerzenLogic.IsTagged(gids, buildingId, globalId);
        }

        private static int[] _heldIds = new int[0];
        private static void PublishHeld()
        {
            int[] cur = Volatile.Read(ref _heldIds);
            bool same = cur.Length == HeldList.Count;
            for (int i = 0; same && i < cur.Length; i++) same = cur[i] == HeldList[i].Id;
            if (same) return;
            var ids = new int[HeldList.Count];
            for (int i = 0; i < ids.Length; i++) ids[i] = HeldList[i].Id;
            Volatile.Write(ref _heldIds, ids);
        }
        internal static int[] HeldIds() => (int[])Volatile.Read(ref _heldIds).Clone();

        /// <summary>Native Arbeiterfelder eines lebenden Gebäudes über die SE-Felder (richtige Versätze), jeder Thread.</summary>
        internal static bool TryWorkerFields(int id, out int required, out int present, out int missing, out int worker1)
        {
            required = present = missing = worker1 = -1;
            GameBuilding* b = Ptr(id, 0);
            if (b == null) return false;
            required = b->r_TotalWorkersRequired; present = b->r_TotalCurrentWorkers; missing = b->r_TotalMissingWorkers; worker1 = b->r_WorkerId_1;
            return true;
        }

        /// <summary>Linke obere Kachel eines lebenden Gebäudes (nur lesen, jeder Thread).</summary>
        internal static bool TryOrigin(int id, out int x, out int y)
        {
            x = y = 0;
            GameBuilding* b = Ptr(id, 0);
            if (b == null) return false;
            x = b->r_TilePositionXBegin; y = b->r_TilePositionYBegin;
            return true;
        }

        internal static int[] PublishedIds()
        {
            uint[] gids = Volatile.Read(ref _published);
            var ids = new List<int>();
            for (int i = 1; i < gids.Length; i++) if (gids[i] != 0) ids.Add(i);
            return ids.ToArray();
        }
    }
}
