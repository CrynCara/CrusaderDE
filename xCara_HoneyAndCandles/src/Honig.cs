// Honigproduktion des Bienenstocks (Typ 102).
//
// Honig ist ein eigenes Gut ("honey", Besitzer xcara.bienenstockde) im Kornspeicher über APIShared NativeStorage
// (docs/NATIVE_STORAGE.md): kein nativer eGoods-Platz, belegt aber die gemeinsamen 250 Plätze des Kornspeichers.
// Speicherung des Honigs: NativeStorage-eigener VersionedSaveData-Eintrag (ledger/stores, SimulationRelevant).
// Puffer und Fortschritt je Bienenstock: APIShared BuildingStates (docs/BUILDING_STATE.md), eigener versionierter
// Eintrag "xCara.Honey.Hives"; an Gebäude-ID + GlobalId gebunden, verfällt mit dem Abriss/der Zerstörung.
//
// Ablauf: SimulationTickEvents (docs/THIRD_PARTY_GUIDE.md "Native simulation ticks") liefert den nativen,
// gespeicherten Kartenzähler (40 Ticks = 1 Spielsekunde). An jeder Sekundengrenze nach dem ersten Tick einer
// Mission (Phase bleibt beim Laden erhalten) bekommt jeder fertige, lebende Bienenstock eines Spielers 1–8
// Fortschritt; volle Intervalle werden zu Honig im Puffer, der sofort in den nächstgelegenen Kornspeicher
// desselben Besitzers mit freiem Platz eingelagert wird (NativeStoredGood.TryExchange, Gold 0).
// Deterministisch: Ganzzahlen, Gebäude in aufsteigender ID, Kornspeicher nach (Abstand², ID), Einstellungen nur
// beim Start gelesen, keine Uhrzeit/Zufall/Threads. Alles läuft im Tick unter dem Engine-Monitor (APIShared setzt
// dort den Native-Tick-Mutationskontext, der auch im Mehrspieler für Exchanges verlangt wird).
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using APIShared;
using APIShared.Buildings;
using APIShared.Economy;
using APIShared.Goods;
using APIShared.Multiplayer;
using APIShared.Simulation;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    internal static unsafe partial class Honig
    {
        internal const string GoodId = "honey";
        internal const string TableId = "honey";
        internal const string SaveId = "xCara.Honey.Hives";
        internal const int TicksPerSecond = 40;          // native Kartenticks je Spielsekunde
        private const int StageOffset = 0x102;           // Bauphase im Gebäudesatz, 15 = fertig (Recherche Bienenstock §4)
        private const ushort StageDone = 15;
        internal const int ValueProgress = 0;            // Spielsekunden Fortschritt bis zum nächsten Honig
        internal const int ValueBuffer = 1;              // Honig im Bienenstock, der noch keinen Kornspeicher fand
        // 0.5.0 (Imker, neue Werte nur am Ende – ältere Stände laden sie als 0):
        internal const int ValueNextKind = 2;            // Art der nächsten Ladung (LoadKind), Wechsel-Haken für Wachs
        internal const int ValueCarryKind = 3;           // Art der Ladung, die der Imker gerade trägt (beim Abholen gelatcht)
        internal const int ValueArmed = 4;               // 1 = Ladung bereitgestellt (+0x1A8 gesetzt), Abholung noch nicht gesehen
        internal const int ValueInFlight = 5;            // bis 0.7: Honig unterwegs (Reservierung); seit 0.8.0 ungenutzt, beim Lesen geleert
        // 0.8.0 (Kerzenkette, neue Werte nur am Ende):
        internal const int ValueHoneyRemainder = 6;      // Bruchteil (0..2 Drittel) der Honig-Umrechnung Stück → Einheiten
        internal const int ValueWaxRemainder = 7;        // dito für Wachs
        internal const int ValueWaxBuffer = 8;           // Wachs, das beim Abliefern keinen Lagerplatz fand (je Sekunde nachgelagert)
        private const int MaxStepsPerTick = 3600;

        // Für ein späteres Essbarkeits-Modul im selben Plugin: dieselbe Gut-Registrierung und derselbe
        // Sequenzstrom (TryExchangeHoney) – nie eine zweite Registrierung oder eigene Sequenzen.
        internal static NativeStoredGood Good { get; private set; }
        internal static BuildingStateTable Table { get; private set; }
        private static NativeStorageClient _storage;
        private static object _engine;
        private static int _interval, _bufferMax;
        // 0.8.0: Ladungen des Imkers (Einheiten je Kampagnen-Ladung, Spielsekunden je Ladung)
        private static int _honeyPerLoad = 7, _waxPerLoad = 2, _honeySeconds = 43, _waxSeconds = 42;
        private static bool _debug;
        private static volatile bool _active;

        internal static bool IsActive => _active;
        /// <summary>Mehrspieler-Einigung "honey-production-…" (Merkmals-ID enthält Intervall und Puffer).</summary>
        internal static readonly Admission Admission = new Admission(Plugin.Guid, () => _active);
        internal static NativeStorageClient Storage => _storage;
        internal static int IntervalSeconds => _interval;
        internal static int BufferMax => _bufferMax;

        // Missionswechsel (vom Lebenszyklus-Beobachter, beliebiger Thread).
        private static int _generation;
        // Nur im Simulations-Tick benutzt:
        private static int _seenGeneration = int.MinValue, _lastTick;
        private static int _secondsSinceLog, _minProduced, _minDeposited, _minNoSpace;
        private static string _minFailure;
        private static long _totalProduced, _totalDeposited;
        private static bool _warnedMonitor, _warnedFailure;

        private struct Store { public int Id, Owner, X, Y; public uint GlobalId; }
        private struct Hive { public int Id, Owner, X, Y, Required, Workers, WorkerId; public uint GlobalId; }
        private static readonly List<Store> Granaries = new List<Store>();
        private static readonly List<Hive> Hives = new List<Hive>();
        private static readonly List<Store> Candidates = new List<Store>();
        private static int _cx, _cy;
        private static readonly Comparison<Store> ByDistance = (a, b) =>
        {
            long da = Dist2(a.X - _cx, a.Y - _cy), db = Dist2(b.X - _cx, b.Y - _cy);
            return da != db ? da.CompareTo(db) : a.Id.CompareTo(b.Id);
        };
        private static long Dist2(int dx, int dy) => (long)dx * dx + (long)dy * dy;

        /// <summary>Unity-Start nach APIShared-Bereitschaft, vor der ersten Mission. Alles oder nichts für die Produktion.</summary>
        internal static bool TryStart(ModApiClient api, object engineMonitor, int intervalSeconds, int bufferMax, bool workers, bool debug,
            Kette.Settings chain, out string reason)
        {
            _interval = intervalSeconds;
            if (chain != null)
            {
                _honeyPerLoad = chain.HoneyPerLoad; _waxPerLoad = chain.WaxPerLoad;
                _honeySeconds = chain.HoneySeconds; _waxSeconds = chain.WaxSeconds;
            }
            _bufferMax = bufferMax;
            _debug = debug;
            _engine = engineMonitor;
            if (_engine == null) { reason = "Engine-Monitor nicht verfügbar."; return false; }
            if (workers && !(Imker.IsInstalled && Imker.TablesActive && _lifecycle != null))
            { reason = "Imker-Modus verlangt, aber Imker-Stellen/Voraussetzungen nicht aktiv (TryPrepareWorkers zuerst)."; return false; }
            _workers = workers;
            Imker.SetEngine(engineMonitor);

            _storage = api.NativeStorage;
            if (!_storage.TryRegisterGood(GoodId, NativeStoragePool.Granary, out NativeStoredGood good, out reason))
                return Fail("NativeStorage-Gut 'honey' nicht registriert: ", ref reason);
            Good = good;

            var registration = new BuildingStateRegistration(Plugin.Guid, TableId, SaveId,
                new[] { eStructs.STRUCT_BEE_HIVE },
                new[]
                {
                    new BuildingStateValue("progress-seconds", 255, BuildingStateValueAccess.Simulation),
                    new BuildingStateValue("buffered-honey", 255, BuildingStateValueAccess.Simulation),
                    new BuildingStateValue("next-load-kind", 1, BuildingStateValueAccess.Simulation),
                    new BuildingStateValue("carry-load-kind", 1, BuildingStateValueAccess.Simulation),
                    new BuildingStateValue("load-armed", 1, BuildingStateValueAccess.Simulation),
                    new BuildingStateValue("in-flight-honey", 255, BuildingStateValueAccess.Simulation),
                    new BuildingStateValue("honey-remainder", 2, BuildingStateValueAccess.Simulation),
                    new BuildingStateValue("wax-remainder", 2, BuildingStateValueAccess.Simulation),
                    new BuildingStateValue("buffered-wax", 255, BuildingStateValueAccess.Simulation),
                })
            { AcceptsOwnerRequests = () => false };
            if (!BuildingStates.TryRegister(registration, out BuildingStateTable table, out reason))
                return Fail("BuildingStates-Tabelle nicht registriert: ", ref reason);
            Table = table;

            if (!SimulationTickEvents.TryRegister(Plugin.Guid, "honey-production", OnTick, out reason))
                return Fail("SimulationTickEvents nicht registriert: ", ref reason);

            _active = true;
            HoneyDiagnostics.Configure(intervalSeconds, bufferMax);
            reason = string.Empty;
            return true;
        }

        private static bool Fail(string prefix, ref string reason) { reason = prefix + reason; return false; }

        /// <summary>Missionsstart/-ende: Basis-Tick neu fassen, Diagnose leeren.</summary>
        internal static void MissionChanged()
        {
            Interlocked.Increment(ref _generation);
            HoneyDiagnostics.Publish(null);
        }

        // Simulations-Thread, Native-Tick-Kontext.
        private static void OnTick(int tick)
        {
            if (!_active || !Admission.Active) return;   // nicht für diese Mission zugelassen: keine Produktion
            if (!Monitor.IsEntered(_engine))
            {
                if (!_warnedMonitor) { _warnedMonitor = true; Plugin.Log.LogWarning("Honig: Tick ohne Engine-Monitor – Produktion ausgesetzt (einmalige Meldung)."); }
                return;
            }
            int generation = Volatile.Read(ref _generation);
            if (_workers)
            {
                if (generation != _seenGeneration) { Hives.Clear(); Beds.Clear(); ResetDiagnosis(); ResetBedBonus(); }   // Liste der Vormission nie für Zugriffe benutzen
                WorkerTick();
            }
            if (generation != _seenGeneration)
            {
                // Erster Tick der Mission/des Spielstands: nur Basis fassen, bereits gespeicherte Grenze nicht wiederholen.
                _seenGeneration = generation;
                _lastTick = tick;
                _secondsSinceLog = _minProduced = _minDeposited = _minNoSpace = 0;
                _minFailure = null;
                return;
            }
            if (!SimulationClock.TryGetElapsedTicks(_lastTick, tick, out int elapsed))
            {
                _lastTick = tick;
                return;
            }
            int phase = ((_lastTick % TicksPerSecond) + TicksPerSecond) % TicksPerSecond;
            long steps = ((long)phase + elapsed) / TicksPerSecond;
            _lastTick = tick;
            if (steps <= 0) return;
            Step((int)Math.Min(steps, MaxStepsPerTick), tick);
        }

        private static void Step(int seconds, int tick)
        {
            Scan();
            string bonusBefore = BonusState;
            PublishBonusState();
            PublishHiveOrigins();
            if (BonusState != bonusBefore && BonusState.Length > 0) Plugin.Log.LogInfo("Beet-Bonus: " + BonusState);
            int bufferedTotal = 0;
            var hiveInfo = new List<HoneyDiagnostics.BeehiveHoney>(Hives.Count);
            foreach (Hive h in Hives)
            {
                int progress = Table.GetValue(h.Id, h.GlobalId, ValueProgress);
                int buffer = Table.GetValue(h.Id, h.GlobalId, ValueBuffer);
                int oldProgress = progress, oldBuffer = buffer;

                if (_workers)
                {
                    // Imker-Modus (0.8.0): abwechselnd eine Ladung Honig (Kornspeicher) und eine Ladung Wachs (Lager), je nach
                    // HonigSekunden/WachsSekunden; Fortschritt nur mit Imker. Der Puffer nimmt nur noch Rückläufer auf.
                    if (buffer > 0)
                    {
                        int put = Deposit(h, buffer);
                        buffer -= put;
                        if (buffer > 0) _minNoSpace++;
                    }
                    WorkerStep(h, seconds, ref progress);
                }
                else
                {
                    progress += seconds;
                    while (progress >= _interval && buffer < _bufferMax)
                    {
                        progress -= _interval;
                        buffer++;
                        _minProduced++; _totalProduced++;
                    }
                    if (progress > _interval) progress = _interval;   // Puffer voll: Fortschritt wartet bei 100 %

                    if (buffer > 0)
                    {
                        int put = Deposit(h, buffer);
                        buffer -= put;
                        if (buffer > 0) _minNoSpace++;
                    }
                }

                if (progress != oldProgress) Table.TrySetFromSimulation(h.Id, h.GlobalId, ValueProgress, (byte)progress);
                if (buffer != oldBuffer) Table.TrySetFromSimulation(h.Id, h.GlobalId, ValueBuffer, (byte)buffer);
                bufferedTotal += buffer;
                hiveInfo.Add(DescribeHive(h, buffer, progress));
            }

            var perPlayer = new int[9];
            for (int p = 1; p <= 8; p++)
                perPlayer[p] = Good.TryGetStock(p, out GoodsBalance balance, out _) ? balance.Quantity : -1;
            // Honig je Kornspeicher für die Anzeige (Kornspeicher-Panel). Nur lesen, unter dem Engine-Monitor, den
            // NativeStorage.TryObserve verlangt; ein Lesefehler ist hier keine Simulationsstörung (-1 = unbekannt).
            var granaryInfo = new List<HoneyDiagnostics.GranaryHoney>(Granaries.Count);
            foreach (Store s in Granaries)
            {
                int q = _storage.TryObserve(s.Id, out NativeStorageSnapshot snap, out _) && Good.TryGetQuantity(snap, out int n, out _) ? n : -1;
                granaryInfo.Add(new HoneyDiagnostics.GranaryHoney(s.Id, s.GlobalId, s.Owner, q));
            }
            HoneyDiagnostics.Publish(new HoneyDiagnostics.HoneySnapshot(tick, perPlayer, hiveInfo.AsReadOnly(),
                granaryInfo.AsReadOnly(), _totalProduced, _totalDeposited, _minFailure));

            _secondsSinceLog += seconds;
            if (_secondsSinceLog >= 60)
            {
                if (_debug && (_minProduced > 0 || _minDeposited > 0 || bufferedTotal > 0 || _minFailure != null))
                {
                    var sb = new StringBuilder();
                    sb.Append("Honig (letzte Spielminute): erzeugt ").Append(_minProduced)
                      .Append(", eingelagert ").Append(_minDeposited)
                      .Append(", im Puffer ").Append(bufferedTotal).Append(" (").Append(Hives.Count).Append(" Bienenstöcke)")
                      .Append(", Puffer-Wartesekunden ").Append(_minNoSpace).Append("; Kornspeicher je Spieler:");
                    for (int p = 1; p <= 8; p++) if (perPlayer[p] > 0) sb.Append(' ').Append(p).Append('=').Append(perPlayer[p]);
                    if (_workers) AppendWorkerLog(sb);
                    if (_minFailure != null) sb.Append("; letzter Fehler: ").Append(_minFailure);
                    Plugin.Log.LogInfo(sb.ToString());
                }
                _secondsSinceLog = _minProduced = _minDeposited = _minNoSpace = 0;
                _minFailure = null;
            }
        }

        // Lebende Kornspeicher und fertige Bienenstöcke der Spieler 1–8, aufsteigende ID.
        private static void Scan()
        {
            Granaries.Clear();
            Hives.Clear();
            Beds.Clear();
            Span<GameBuilding> buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            fixed (GameBuilding* first = buildings)
            {
                for (int index = 0; index < buildings.Length; index++)
                {
                    GameBuilding* b = first + index;
                    if (b->r_GlobalId == 0 || b->r_AliveState != AliveState.IsAlive) continue;
                    int owner = b->r_PlayerIdOwner;
                    if (owner < 1 || owner > 8) continue;
                    ScanBed(b, index, owner);
                    if (b->r_BuildingType == eStructs.STRUCT_GRANARY)
                        Granaries.Add(new Store { Id = index + 1, Owner = owner, X = b->r_TilePositionXBegin, Y = b->r_TilePositionYBegin, GlobalId = b->r_GlobalId });
                    else if (b->r_BuildingType == eStructs.STRUCT_BEE_HIVE && *(ushort*)((byte*)b + StageOffset) == StageDone)
                        Hives.Add(new Hive
                        {
                            Id = index + 1, GlobalId = b->r_GlobalId, Owner = owner, X = b->r_TilePositionXBegin, Y = b->r_TilePositionYBegin,
                            Required = b->r_TotalWorkersRequired, Workers = b->r_TotalCurrentWorkers, WorkerId = b->r_WorkerId_1,
                        });
                }
            }
        }

        // Lagert bis zu 'amount' Honig in Kornspeicher des Besitzers ein (nächstgelegener zuerst). Rückgabe: eingelagert.
        private static int Deposit(Hive h, int amount)
        {
            Candidates.Clear();
            foreach (Store s in Granaries) if (s.Owner == h.Owner) Candidates.Add(s);
            if (Candidates.Count == 0) return 0;
            _cx = h.X; _cy = h.Y;
            Candidates.Sort(ByDistance);

            int remaining = amount;
            foreach (Store s in Candidates)
            {
                if (!_storage.TryObserve(s.Id, out NativeStorageSnapshot store, out string reason)) { NoteFailure("Beobachten " + s.Id + ": " + reason, false); continue; }
                if (store.Pool != NativeStoragePool.Granary || store.PlayerId != h.Owner) continue;
                int put = Math.Min(remaining, store.Available);
                if (put <= 0) continue;
                if (TryExchangeHoney(store, put, out GoodsTransactionStatus status, out reason) && status == GoodsTransactionStatus.Applied)
                {
                    remaining -= put;
                    _minDeposited += put; _totalDeposited += put;
                    if (remaining == 0) break;
                }
                else NoteFailure("Einlagern in " + s.Id + ": " + status + " " + reason, true);
            }
            return amount - remaining;
        }

        /// <summary>Einziger Weg, Honig zu verändern (+ einlagern, − entnehmen), Gold 0. Nur im Simulations-Tick oder
        /// einer authentifizierten Chore unter dem Engine-Monitor. Vergibt die nächste Eigentümer-Sequenz unmittelbar
        /// vor der Ausführung (NATIVE_STORAGE.md: Sequenz erst beim Ausführen lesen, nicht über Int64.MaxValue).</summary>
        internal static bool TryExchangeHoney(NativeStorageSnapshot store, int quantityDelta, out GoodsTransactionStatus status, out string reason)
        {
            status = GoodsTransactionStatus.InvalidRequest;
            if (Good == null) { reason = "Honig ist nicht registriert."; return false; }
            if (!Good.TryGetLastSequence(out long last, out reason)) return false;
            if (last == long.MaxValue) { reason = "Sequenzstrom erschöpft."; return false; }
            return Good.TryExchange(store, last + 1, quantityDelta, 0, out status, out reason);
        }

        private static void NoteFailure(string text, bool warn)
        {
            _minFailure = text;
            // Beobachtungs-/Einlagerungsfehler können Peers trennen: im Mehrspieler Welt stoppen (Einzelspieler: wirkungslos).
            try { SimulationAgreement.ReportFault("BienenstockDE Honig: " + text); } catch { /* nie in die Simulation werfen */ }
            if (warn && !_warnedFailure)
            {
                _warnedFailure = true;
                Plugin.Log.LogWarning("Honig: " + text + " (einmalige Meldung; weitere im Debug-Protokoll je Minute).");
            }
        }
    }
}
