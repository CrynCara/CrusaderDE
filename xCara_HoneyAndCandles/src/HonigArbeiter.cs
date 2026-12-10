// Imker-Modus der Honigproduktion (0.5.0, Config Honig.Arbeiter): Simulationsseite zu Imker.cs.
//
// Seit 0.8.0 (Kerzenkette) trägt der eine Imker abwechselnd eine Ladung Honig (Kornspeicher) und eine Ladung Wachs (Lager).
// Zustand je Bienenstock in BuildingStates (Honig.Table):
//   progress-seconds  Spielsekunden zur nächsten Ladung (nur mit Imker); nötig sind Honig.HonigSekunden bzw. WachsSekunden.
//   next-load-kind    Art der nächsten Ladung (0 Honig, 1 Wachs).
//   carry-load-kind   Art der bereitgestellten/getragenen Ladung – gesetzt beim BEREITSTELLEN. Bereitgestellt wird nur, wenn
//                     der Imker zu Hause wartet (Zustand 1, trägt nichts): die vorige Ladung ist dann fertig, die Art bleibt
//                     für die ganze nächste Tour stabil. Die Stubs lesen sie nativ (Suche/Ankunft am Lager, Ablieferung).
//   load-armed        1 = Zähler +0x1A8 gesetzt, Abholung noch nicht gesehen.
//   honey-/wax-remainder  Rest der Umrechnung: je abgeliefertem Stück Basis/3 Einheiten (KetteLogic.Scale). Der Imker trägt
//                     die native Ausbeute 0x18D940(unit,3,1) – Kampagne 3 Stück, Gefecht im Mittel 4,5 –, gebucht werden
//                     also Basis bzw. Basis·1,5 (Honig 7 / Wachs 2 je Kampagnen-Ladung).
//   buffered-honey / buffered-wax  Rückläufer ohne Platz; je Sekunde erneut eingelagert.
//   in-flight-honey   bis 0.7 (Reservierung beim Bereitstellen); wird geleert, wenn er noch etwas enthält.
// KI-Bienenstöcke liefern Wachs nur nach Kette.WaxAllowedFor (0.13.0: KI.Kerzenkette, eigener Kerzenzieher, unter den
// Obergrenzen); sonst verstreicht das Wachs-Zeitfenster ohne Ladung (gleiche Honigrate wie beim Menschen).
// Ohne Kerzenkette (aus oder nicht zugelassen) gilt dasselbe für alle Bienenstöcke.
// Alle Schreibzugriffe nur im SimulationTickEvents-Callback (Engine-Monitor, Native-Tick-Mutationskontext):
// deterministisch auf allen Peers (Gebäude aufsteigend, Ankünfte in Aufzeichnungsreihenfolge, Ganzzahlen).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using APIShared;
using APIShared.Economy;
using APIShared.Goods;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    internal static unsafe partial class Honig
    {
        private static volatile bool _workers;
        private static IMissionLifecycleCapability _lifecycle;
        private static long _loadsArmed, _loadsPickedUp, _honeyArrived, _arrivalsApplied, _arrivalsReturned, _arrivalsLost, _arrivalEntries;
        private static long _arrivalsExcess, _inFlightExpired, _waxLoadsArmed, _waxSlotsSkipped, _honeyUnitsBooked,
                            _honeyNoTarget, _waxNoTarget, _honeyLoadsArmed;
        // Nur Diagnose/Log (nicht simulationsrelevant): je Bienenstock-GlobalId erste Meldungen und Wartesekunden.
        private static readonly HashSet<string> Logged = new HashSet<string>();
        private static readonly Dictionary<uint, int> WaitingSeconds = new Dictionary<uint, int>();
        private static int _lastCarried;
        // Nur Diagnose (nicht simulationsrelevant): abgelieferte Menge je Bienenstock seit der letzten fertigen Ladung.
        private static readonly Dictionary<int, int> DeliveredThisLoad = new Dictionary<int, int>();
        private static readonly Dictionary<int, int> LastCarriedByHive = new Dictionary<int, int>();
        private static int _minArrived, _minLost;
        private static readonly List<ImkerLogic.Arrival> Arrivals = new List<ImkerLogic.Arrival>();

        internal static bool WorkerMode => _workers && _active;
        /// <summary>Puffer je Bienenstock im Imker-Modus: mindestens eine Ladung.</summary>
        internal static int WorkerBufferMax => Math.Max(_bufferMax, Imker.LoadSize);
        internal static long LoadsArmed => Interlocked.Read(ref _loadsArmed);
        internal static long LoadsPickedUp => Interlocked.Read(ref _loadsPickedUp);
        internal static long HoneyArrived => Interlocked.Read(ref _honeyArrived);
        internal static long ArrivalsApplied => Interlocked.Read(ref _arrivalsApplied);
        internal static long ArrivalsReturned => Interlocked.Read(ref _arrivalsReturned);
        internal static long ArrivalsLost => Interlocked.Read(ref _arrivalsLost);
        internal static long ArrivalEntriesProcessed => Interlocked.Read(ref _arrivalEntries);
        internal static long ArrivalsExcess => Interlocked.Read(ref _arrivalsExcess);
        internal static long InFlightExpired => Interlocked.Read(ref _inFlightExpired);
        internal static long WaxLoadsArmed => Interlocked.Read(ref _waxLoadsArmed);
        internal static long WaxSlotsSkipped => Interlocked.Read(ref _waxSlotsSkipped);
        internal static long HoneyUnitsBooked => Interlocked.Read(ref _honeyUnitsBooked);
        internal static long HoneyLoadsArmed => Interlocked.Read(ref _honeyLoadsArmed);
        /// <summary>0.8.1: Fenster ohne Ladung, weil die fällige Art kein Ziel hatte (kein Kornspeicher mit Platz / kein Wachsfeld).</summary>
        internal static long HoneySlotsNoTarget => Interlocked.Read(ref _honeyNoTarget);
        internal static long WaxSlotsNoTarget => Interlocked.Read(ref _waxNoTarget);
        internal static int HoneyPerLoad => _honeyPerLoad;
        internal static int WaxPerLoad => _waxPerLoad;
        internal static int HoneySeconds => _honeySeconds;
        internal static int WaxSeconds => _waxSeconds;
        /// <summary>Abgelieferte Menge der zuletzt fertig gewordenen Ladung (irgendein Bienenstock), 0 = noch keine.</summary>
        internal static int LastCarried => Volatile.Read(ref _lastCarried);

        // Feldversätze, auf die sich Stub und Tick verlassen (SE-Layout muss zur Disassembly passen, sonst kein Imker-Modus).
        // Gebäude: die nativen Versätze im Stub (0x12E, 0x134, …) zählen ab Verwaltung + n·0x32C (so adressiert der Spielcode,
        // z. B. 0x1374AB [RCX+R14+0x134]); SEs GameBuilding beginnt 0x5C später (GameBuildingManager.BuildingsArray nach
        // 23 UInt32). Also SE-Versatz = nativ − 0x5C. Einheiten: SEs GameUnit beginnt bei Verwaltung + 0x65C + n·0x490, der
        // Stub adressiert R13 + 0x65C + Feld → SE-Versatz = Feld.
        internal static bool TryPrepareWorkers(ModApiClient api, out string reason)
        {
            const int bias = ImkerStubs.BuildingRecordBias;
            var expected = new (Type Struct, string Field, int Offset)[]
            {
                (typeof(GameBuilding), "r_BuildingType", ImkerStubs.BuildingType - bias),          // 0xD2
                (typeof(GameBuilding), "r_GlobalId", ImkerStubs.BuildingGid - bias),               // 0xD8
                (typeof(GameBuilding), "r_CheeseAmount", ImkerStubs.BuildingReadyCounter - bias),  // 0x14C
                (typeof(GameBuilding), "r_TotalWorkersRequired", 0x1F4 - bias),                    // 0x198
                (typeof(GameBuilding), "r_TotalCurrentWorkers", 0x1F6 - bias),                     // 0x19A
                (typeof(GameBuilding), "r_WorkerId_1", 0x1FA - bias),                              // 0x19E
                (typeof(GameUnit), "r_LinkedProductionBuildingId", ImkerStubs.UnitWorkplace - ImkerStubs.UnitRecordBias),          // 0x334
                (typeof(GameUnit), "r_LinkedProductionBuildingGlobalId", ImkerStubs.UnitWorkplaceGid - ImkerStubs.UnitRecordBias), // 0x364
                (typeof(GameUnit), "r_CarryGoodAmount", ImkerStubs.UnitCarry - ImkerStubs.UnitRecordBias),                         // 0x384
            };
            foreach (var e in expected)
            {
                int actual = (int)Marshal.OffsetOf(e.Struct, e.Field);
                if (actual != e.Offset) { reason = $"{e.Struct.Name}.{e.Field} liegt bei 0x{actual:X}, erwartet 0x{e.Offset:X}."; return false; }
            }
            if (!api.TryGetMissionLifecycle(out _lifecycle, out NativeCapabilityDiagnostic diag))
            {
                reason = $"Missions-Lebenszyklus nicht verfügbar ({diag?.State}): {diag?.Reason}";
                return false;
            }
            reason = string.Empty;
            return true;
        }

        private static GameBuilding* BuildingPtr(int id, uint gid)
        {
            Span<GameBuilding> buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            if (id < 1 || id > buildings.Length) return null;
            fixed (GameBuilding* first = buildings)
            {
                GameBuilding* b = first + (id - 1);
                if (b->r_GlobalId != gid || b->r_AliveState != AliveState.IsAlive || b->r_BuildingType != eStructs.STRUCT_BEE_HIVE) return null;
                return b;   // native Verwaltung: Adresse bleibt fest
            }
        }

        // Je Produktionssekunde (aus Step): Ladungsfolge (KetteLogic.HiveStep), Wachs-Puffer, Altlast "in-flight" leeren.
        private static void WorkerStep(Hive h, int seconds, ref int progress)
        {
            if (Table.GetValue(h.Id, h.GlobalId, ValueInFlight) != 0)
            {
                _inFlightExpired += Table.GetValue(h.Id, h.GlobalId, ValueInFlight);
                Table.TrySetFromSimulation(h.Id, h.GlobalId, ValueInFlight, 0);
            }
            FlushWaxBuffer(h);
            int next = Table.GetValue(h.Id, h.GlobalId, ValueNextKind), oldNext = next;
            bool waxAllowed = Kette.MissionActive && Kette.WaxAllowedFor(h.Owner);
            GameBuilding* b = BuildingPtr(h.Id, h.GlobalId);
            string why = "Bienenstock nicht lebend";
            bool canArm = b != null && CanArm(h, b, out why);
            int due = next;
            bool honeyTarget = HasGranaryRoom(h.Owner, out _granaryWhy), waxTarget = !waxAllowed || Kette.HasWaxTarget(h.Id, h.GlobalId);
            KetteLogic.HiveAction action = KetteLogic.HiveStep(ref progress, ref next, seconds, h.Workers > 0, canArm, waxAllowed,
                _honeySeconds, _waxSeconds, out int kind, honeyTarget, waxTarget);
            Diagnose(h, action, due, canArm, why, progress, seconds);
            if (action == KetteLogic.HiveAction.Arm)
            {
                // Art zuerst (die Stubs lesen sie ab der Abholung), dann der native Zähler.
                Table.TrySetFromSimulation(h.Id, h.GlobalId, ValueCarryKind, (byte)kind);
                Table.TrySetFromSimulation(h.Id, h.GlobalId, ValueArmed, 1);
                b->r_CheeseAmount = 1;
                _loadsArmed++;
                if (kind == (int)LoadKind.Wax) _waxLoadsArmed++; else _honeyLoadsArmed++;
                _minProduced++;
            }
            else if (action == KetteLogic.HiveAction.Skip) _waxSlotsSkipped++;
            else if (action == KetteLogic.HiveAction.SkipNoTarget) { if (due == (int)LoadKind.Wax) _waxNoTarget++; else _honeyNoTarget++; }
            if (next != oldNext) Table.TrySetFromSimulation(h.Id, h.GlobalId, ValueNextKind, (byte)next);
        }

        // Bereitstellen nur, wenn nichts offen ist und der Imker zu Hause wartet (Zustand 1, trägt nichts).
        private static bool CanArm(Hive h, GameBuilding* b, out string why)
        {
            why = null;
            if (Table.GetValue(h.Id, h.GlobalId, ValueArmed) != 0) { why = "Ladung bereitgestellt, Abholung offen"; return false; }
            if (b->r_CheeseAmount != 0) { why = "Zähler +0x1A8 = " + b->r_CheeseAmount; return false; }
            if (h.WorkerId <= 0) { why = "kein Imker eingetragen"; return false; }
            Span<GameUnit> units = GameUnitManagerAPI.Instance.GetUnitsAsSpan();
            if (h.WorkerId > units.Length) { why = "Imker-ID außerhalb"; return false; }
            fixed (GameUnit* first = units)
            {
                GameUnit* u = first + (h.WorkerId - 1);
                if (u->r_AliveState != AliveState.IsAlive || u->r_LinkedProductionBuildingId != h.Id || u->r_LinkedProductionBuildingGlobalId != h.GlobalId)
                { why = "Imker " + h.WorkerId + " lebt nicht/gehört nicht zum Bienenstock"; return false; }
                if (u->r_AIState == HomeState && u->r_CarryGoodAmount == 0) return true;
                why = "Imker " + h.WorkerId + " nicht wartend zu Hause (Zustand " + u->r_AIState + ", trägt " + u->r_CarryGoodAmount + ")";
                return false;
            }
        }

        // Ein Kornspeicher des Besitzers mit freiem Platz (NativeStorage, wie die Einlagerung)?
        private static bool HasGranaryRoom(int owner, out string why)
        {
            why = null;
            var sb = new StringBuilder();
            int n = 0;
            foreach (Store s in Granaries)
            {
                if (s.Owner != owner) continue;
                n++;
                if (_storage.TryObserve(s.Id, out NativeStorageSnapshot snap, out string reason))
                {
                    if (snap.PlayerId == owner && snap.Available > 0) return true;
                    if (sb.Length < 300) sb.Append(" #").Append(s.Id).Append(" player=").Append(snap.PlayerId).Append(" available=").Append(snap.Available);
                }
                else if (sb.Length < 300) sb.Append(" #").Append(s.Id).Append(" observe failed: ").Append(reason);
            }
            why = n + " granaries" + sb;
            return false;
        }
        private static string _granaryWhy;

        // 0.8.1, nur Log (immer an, je Bienenstock und Ursache einmal je Mission): warum keine Ladung bereitgestellt wird.
        private static void Diagnose(Hive h, KetteLogic.HiveAction action, int due, bool canArm, string why, int progress, int seconds)
        {
            string kindText = due == (int)LoadKind.Wax ? "Wachs" : "Honig";
            if (action == KetteLogic.HiveAction.Arm)
            {
                WaitingSeconds.Remove(h.GlobalId);
                if (Logged.Add(h.GlobalId + "/arm" + due))
                    Plugin.Log.LogInfo($"Imker: Bienenstock {h.Id} (Spieler {h.Owner}) – erste {kindText}-Ladung bereitgestellt.");
                return;
            }
            if (action == KetteLogic.HiveAction.SkipNoTarget)
            {
                if (Logged.Add(h.GlobalId + "/notarget" + due))
                    Plugin.Log.LogInfo($"Imker: Bienenstock {h.Id} (Spieler {h.Owner}) – {kindText}-Fenster ohne Ladung: " +
                                       (due == (int)LoadKind.Wax ? "kein Lagerfeld für Wachs (frei oder Wachs mit Platz)." : "kein Kornspeicher mit Platz (" + _granaryWhy + ").") +
                                       " Weitere Fälle nur im Zähler.");
                return;
            }
            if (action == KetteLogic.HiveAction.Skip)
            {
                if (Logged.Add(h.GlobalId + "/skip"))
                    Plugin.Log.LogInfo($"Imker: Bienenstock {h.Id} (Spieler {h.Owner}) – Wachs-Fenster ohne Ladung (KI oder Kerzenkette nicht aktiv).");
                return;
            }
            // Fällig, aber nicht bereitstellbar: nach 120 Spielsekunden Warten einmal den Grund melden.
            int dur = due == (int)LoadKind.Wax ? _waxSeconds : _honeySeconds;
            if (canArm || progress < dur) { WaitingSeconds.Remove(h.GlobalId); return; }
            WaitingSeconds.TryGetValue(h.GlobalId, out int w);
            w += seconds;
            WaitingSeconds[h.GlobalId] = w;
            if (w >= 120 && Logged.Add(h.GlobalId + "/wait" + due))
                Plugin.Log.LogWarning($"Imker: Bienenstock {h.Id} (Spieler {h.Owner}) – {kindText}-Ladung seit {w} Spielsekunden fällig, nicht bereitgestellt: {why}.");
        }

        internal static void ResetDiagnosis()
        {
            Logged.Clear();
            WaitingSeconds.Clear();
        }

        /// <summary>Milchbauer wartet an der Arbeitsstätte (0x136D40 Zustand 1, pollt +0x1A8).</summary>
        private const int HomeState = 1;

        private static void FlushWaxBuffer(Hive h)
        {
            int buffer = Table.GetValue(h.Id, h.GlobalId, ValueWaxBuffer);
            if (buffer <= 0 || !Kette.MissionActive) return;
            int put = Kette.FlushWax(h.Owner, h.X, h.Y, buffer);
            if (put > 0) Table.TrySetFromSimulation(h.Id, h.GlobalId, ValueWaxBuffer, (byte)(buffer - put));
        }

        // Jeder Tick: Abholungen sehen, dann aufgezeichnete Ankünfte einbuchen.
        private static void WorkerTick()
        {
            foreach (Hive h in Hives)
            {
                if (Table.GetValue(h.Id, h.GlobalId, ValueArmed) == 0) continue;
                GameBuilding* b = BuildingPtr(h.Id, h.GlobalId);
                if (b == null || b->r_CheeseAmount != 0) continue;
                Table.TrySetFromSimulation(h.Id, h.GlobalId, ValueArmed, 0);   // Der Imker hat die Ladung abgeholt (Zustand 1 → 4)
                _loadsPickedUp++;
            }

            Arrivals.Clear();
            ImkerLogic.Arrival[] saved = Imker.TakeSaved(_lifecycle?.Current?.SessionId ?? 0);
            if (saved != null) Arrivals.AddRange(saved);
            while (Imker.TryDequeue(out ImkerLogic.Arrival a)) Arrivals.Add(a);
            if (Arrivals.Count == 0) return;

            Scan();   // aktuelle Kornspeicher/Bienenstöcke für Ausweichziele
            foreach (ImkerLogic.Arrival a in Arrivals) ApplyArrival(a);
            FinishLoads();
        }

        // Diagnose: eine Ladung ist fertig, wenn der Imker des Bienenstocks nichts mehr trägt.
        private static void FinishLoads()
        {
            if (DeliveredThisLoad.Count == 0) return;
            List<int> done = null;
            foreach (var kv in DeliveredThisLoad)
            {
                int carry = -1;
                foreach (Hive h in Hives)
                    if (h.Id == kv.Key) { carry = WorkerCarry(h); break; }
                if (carry > 0) continue;   // trägt noch (liefert Stück für Stück ab)
                (done ??= new List<int>()).Add(kv.Key);
            }
            if (done == null) return;
            foreach (int id in done)
            {
                int n = DeliveredThisLoad[id];
                DeliveredThisLoad.Remove(id);
                LastCarriedByHive[id] = n;
                Volatile.Write(ref _lastCarried, n);
            }
        }

        private static int WorkerCarry(Hive h)
        {
            if (h.WorkerId <= 0) return -1;
            Span<GameUnit> units = GameUnitManagerAPI.Instance.GetUnitsAsSpan();
            if (h.WorkerId > units.Length) return -1;
            fixed (GameUnit* first = units)
            {
                GameUnit* u = first + (h.WorkerId - 1);
                if (u->r_AliveState != AliveState.IsAlive || u->r_LinkedProductionBuildingId != h.Id ||
                    u->r_LinkedProductionBuildingGlobalId != h.GlobalId) return -1;
                return u->r_CarryGoodAmount;
            }
        }

        private static void ApplyArrival(ImkerLogic.Arrival a)
        {
            _arrivalEntries++;
            int pieces = a.Amount;
            if (pieces <= 0) return;
            _honeyArrived += pieces;
            _minArrived += pieces;
            DeliveredThisLoad.TryGetValue(a.Hive, out int sofar);
            DeliveredThisLoad[a.Hive] = sofar + pieces;
            // Art: vom Stub aus der Tabelle des Bienenstocks gelesen (0.8.0), also auch richtig, wenn er inzwischen weg ist.
            if (a.Kind == (int)LoadKind.Wax) ApplyWax(a, pieces);
            else ApplyHoney(a, pieces);
        }

        private static int Units(ImkerLogic.Arrival a, int pieces, int baseUnits, int remainderValue, bool hiveAlive)
        {
            int rem = hiveAlive ? Table.GetValue(a.Hive, a.HiveGid, remainderValue) : 0, before = rem;
            int units = KetteLogic.Scale(pieces, baseUnits, ref rem);
            if (hiveAlive && rem != before) Table.TrySetFromSimulation(a.Hive, a.HiveGid, remainderValue, (byte)rem);
            // 0.15.0: Beet-Bonus auf die Menge (nur lebender Bienenstock, Stand des letzten Scans).
            return hiveAlive ? WithBonus(units, a.Hive, a.HiveGid, remainderValue == ValueWaxRemainder ? 1 : 0) : units;
        }

        private static void ApplyWax(ImkerLogic.Arrival a, int pieces)
        {
            bool hiveAlive = BuildingPtr(a.Hive, a.HiveGid) != null;
            Kette.WaxArrivalPieces += pieces;
            int units = Units(a, pieces, _waxPerLoad, ValueWaxRemainder, hiveAlive);
            if (units <= 0) return;
            int x = 0, y = 0;
            foreach (Hive h in Hives) if (h.Id == a.Hive && h.GlobalId == a.HiveGid) { x = h.X; y = h.Y; break; }
            int put = Kette.DepositWax(a.Granary, a.GranaryGid, a.Player, x, y, units);
            int rest = units - put;
            _arrivalsApplied += put;
            if (rest > 0 && hiveAlive)
            {
                int buffer = Table.GetValue(a.Hive, a.HiveGid, ValueWaxBuffer);
                int back = Math.Min(rest, 255 - buffer);
                if (back > 0 && Table.TrySetFromSimulation(a.Hive, a.HiveGid, ValueWaxBuffer, (byte)(buffer + back)))
                {
                    rest -= back;
                    Kette.WaxToBuffer += back;
                    _arrivalsReturned += back;
                }
            }
            if (rest > 0) { Kette.WaxLost += rest; _arrivalsLost += rest; _minLost += rest; }
        }

        private static void ApplyHoney(ImkerLogic.Arrival a, int pieces)
        {
            bool hiveAlive = BuildingPtr(a.Hive, a.HiveGid) != null;
            int amount = Units(a, pieces, _honeyPerLoad, ValueHoneyRemainder, hiveAlive);
            if (amount <= 0) return;
            int x = 0, y = 0;
            bool located = false;
            foreach (Store s in Granaries) if (s.Id == a.Granary) { x = s.X; y = s.Y; located = true; break; }
            if (!located)
                foreach (Hive h in Hives) if (h.Id == a.Hive && h.GlobalId == a.HiveGid) { x = h.X; y = h.Y; break; }

            ImkerLogic.Booking r = ImkerLogic.Book(amount, -1,
                rest => DepositTarget(a, rest),
                rest => a.Player >= 1 && a.Player <= 8 ? Deposit(new Hive { Id = a.Hive, GlobalId = a.HiveGid, Owner = a.Player, X = x, Y = y }, rest) : 0,
                rest =>
                {
                    if (!hiveAlive) return 0;
                    int buffer = Table.GetValue(a.Hive, a.HiveGid, ValueBuffer);
                    int back = Math.Min(rest, 255 - buffer);
                    return back > 0 && Table.TrySetFromSimulation(a.Hive, a.HiveGid, ValueBuffer, (byte)(buffer + back)) ? back : 0;
                });
            _honeyUnitsBooked += r.Applied;
            _arrivalsApplied += r.Applied;
            _arrivalsReturned += r.Returned;
            _arrivalsLost += r.Lost; _minLost += r.Lost;
        }

        // Der Kornspeicher, an dem der Arbeiter abgeliefert hat (gleiche GlobalId, gleicher Besitzer). Rückgabe: eingelagert.
        private static int DepositTarget(ImkerLogic.Arrival a, int amount)
        {
            bool known = false;
            foreach (Store s in Granaries) if (s.Id == a.Granary && s.GlobalId == a.GranaryGid && s.Owner == a.Player) { known = true; break; }
            if (!known) return 0;   // abgerissen, erobert oder ersetzt
            if (!_storage.TryObserve(a.Granary, out NativeStorageSnapshot store, out string reason))
            {
                NoteFailure("Beobachten " + a.Granary + ": " + reason, false);
                return 0;
            }
            if (store.Pool != NativeStoragePool.Granary || store.PlayerId != a.Player || store.GlobalId != a.GranaryGid) return 0;
            int put = Math.Min(amount, store.Available);
            if (put <= 0) return 0;
            if (TryExchangeHoney(store, put, out GoodsTransactionStatus status, out reason) && status == GoodsTransactionStatus.Applied)
            {
                _minDeposited += put; _totalDeposited += put;
                return put;
            }
            NoteFailure("Einlagern in " + a.Granary + ": " + status + " " + reason, true);
            return 0;
        }

        private static HoneyDiagnostics.BeehiveHoney DescribeHive(Hive h, int buffer, int progress)
        {
            if (!_workers)
                return new HoneyDiagnostics.BeehiveHoney(h.Id, h.GlobalId, h.Owner, buffer, progress, _interval);
            GameBuilding* b = BuildingPtr(h.Id, h.GlobalId);
            int ready = b == null ? 0 : (int)b->r_CheeseAmount;
            int unitId = 0, carry = -1, state = -1;
            if (h.WorkerId > 0)
            {
                Span<GameUnit> units = GameUnitManagerAPI.Instance.GetUnitsAsSpan();
                if (h.WorkerId <= units.Length)
                    fixed (GameUnit* first = units)
                    {
                        GameUnit* u = first + (h.WorkerId - 1);
                        if (u->r_AliveState == AliveState.IsAlive && u->r_LinkedProductionBuildingId == h.Id &&
                            u->r_LinkedProductionBuildingGlobalId == h.GlobalId)
                        {
                            unitId = h.WorkerId;
                            carry = u->r_CarryGoodAmount;
                            state = u->r_AIState;
                        }
                    }
            }
            int next = Table.GetValue(h.Id, h.GlobalId, ValueNextKind);
            return new HoneyDiagnostics.BeehiveHoney(h.Id, h.GlobalId, h.Owner, buffer, progress, next == (int)LoadKind.Wax ? _waxSeconds : _honeySeconds,
                h.Required, h.Workers, unitId, carry, state, ready,
                Table.GetValue(h.Id, h.GlobalId, ValueArmed) != 0,
                Table.GetValue(h.Id, h.GlobalId, ValueNextKind), Table.GetValue(h.Id, h.GlobalId, ValueCarryKind),
                Table.GetValue(h.Id, h.GlobalId, ValueInFlight),
                LastCarriedByHive.TryGetValue(h.Id, out int lastCarried) ? lastCarried : 0);
        }

        private static void AppendWorkerLog(StringBuilder sb)
        {
            int staffed = 0;
            foreach (Hive h in Hives) if (h.Workers > 0) staffed++;
            sb.Append("; Imker: besetzt ").Append(staffed).Append('/').Append(Hives.Count)
              .Append(", Ladungen bereitgestellt/abgeholt ").Append(_loadsArmed).Append('/').Append(_loadsPickedUp)
              .Append(" (Wachs ").Append(_waxLoadsArmed).Append(", Wachs-Fenster ohne Ladung ").Append(_waxSlotsSkipped).Append(')')
              .Append(", angekommen (Minute) ").Append(_minArrived).Append(", verloren (Minute) ").Append(_minLost)
              .Append(", offen ").Append(Imker.RingPending).Append(", Überlauf ").Append(Imker.RingOverflow);
            _minArrived = _minLost = 0;
        }
    }
}
