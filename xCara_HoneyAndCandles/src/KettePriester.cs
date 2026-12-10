// Kerzen in Kirchen, Stufe B (0.9.0): der Priester holt Kerzen aus dem Lager (Entscheidung xCara 04.12.2026:
// "Der Priester selbst holt zwischen seinen Segnungsrunden Kerzen aus dem Lager und bringt sie zur Kirche").
//
// Native Seite (KetteStubs, Gruppe "CandleChain"): Vorlage ist der eingebaute Wirtshausgang des Priesters (Zustand 5).
//   0x14E88A  Entscheidung in der Kirche: Kirchentabelle hat ein Quellfeld → Holgang (Phase 1), Zustand 5 sicher.
//   0x14EF09  Wegziel in Zustand 5: das eingetragene Lagerfeld (statt des Wirtshauses); Feld weg → Holgang aus, Gebet.
//   0x14EFAF  Ankunft: Phase 2, Ereignis "Ankunft", Zustand 1 (heim) statt "ins Wirtshaus".
// Verwaltete Seite (Kette-Tick, alle Rechner gleich, unter dem Engine-Monitor):
//   Ereignis "Start" → Holgang merken; "Ankunft" → Kerzen aus dem Feld buchen (so viele, wie bis zum Höchstvorrat fehlen,
//   höchstens der Feldbestand; leer → nächstes Kerzenfeld; nichts da → leer heim). Je Spielsekunde: wieder in der Kirche
//   (Zustand 2 bzw. 0x6D→2) → Kerzen in den Kirchenvorrat (Kirche.Deliver); Priester tot/ersetzt → getragene Kerzen
//   verloren; Kirche weg → verloren. Danach die Kirchentabelle: Kirchen (KI nur mit KI.Kerzenkette) unter HolenUnterProzent ohne laufenden
//   Holgang bekommen das nächste eigene Lagerfeld mit Kerzen (Chebyshev-Abstand, Gleichstand kleinere ID).
// Speichern: Holgänge im Kette-Eintrag ("priests"); der erste Tick nach dem Laden schreibt sie in die Priestertabelle zurück.
// KI: mit KI.Kerzenkette (0.13.0) holen KI-Priester wie menschliche; aus = KI-Kirchen bekommen nie ein Quellfeld (Vanilla).
using System;
using System.Collections.Generic;
using System.Threading;
using APIShared.Economy;
using APIShared.Goods;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    internal static unsafe partial class Kette
    {
        private const string PriestsEntry = "priests";

        /// <summary>Laufende Holgänge je Einheiten-ID (aufsteigend → deterministische Reihenfolge).</summary>
        private static readonly SortedDictionary<int, KetteLogic.Fetch> Priests = new SortedDictionary<int, KetteLogic.Fetch>();
        private static KetteLogic.Fetch[] _priestSnapshot = new KetteLogic.Fetch[0];

        // Zähler (Prozess, Diagnose)
        internal static long PriestStarts, PriestArrivals, CandlesFetched, PriestDeliveries, CandlesDelivered, PriestAborts,
                             CandlesLostOnWay, PriestEmptyPickups, ChurchTargetsWritten;

        private sealed class SavedFetches { public long Session; public KetteLogic.Fetch[] Entries; }
        private static SavedFetches _pendingFetches;

        internal static int PriestCount => Volatile.Read(ref _priestSnapshot).Length;
        internal static KetteLogic.Fetch[] PriestSnapshot => Volatile.Read(ref _priestSnapshot);
        internal static bool FetchActive => _data != null && Counter(KetteStubs.FetchOn) != 0;

        private static void PublishPriests()
        {
            var list = new KetteLogic.Fetch[Priests.Count];
            Priests.Values.CopyTo(list, 0);
            Volatile.Write(ref _priestSnapshot, list);
        }

        private static byte* PriestRow(int unit) =>
            unit >= 1 && unit < KetteStubs.PriestIds ? _data + KetteStubs.PriestsOffset + unit * KetteStubs.PriestSize : null;

        private static void WriteRow(KetteLogic.Fetch f)
        {
            byte* row = PriestRow(f.Unit);
            if (row == null) return;
            *(int*)(row + KetteStubs.PPhase) = f.Phase;
            *(int*)(row + KetteStubs.PChurch) = f.Church;
            *(int*)(row + KetteStubs.PSector) = f.Sector;
            *(uint*)(row + KetteStubs.PSectorGid) = f.SectorGid;
        }

        private static void ClearRow(int unit)
        {
            byte* row = PriestRow(unit);
            if (row != null) { *(long*)row = 0; *(long*)(row + 8) = 0; }
        }

        private static bool TryUnit(int id, out GameUnit* unit)
        {
            unit = null;
            Span<GameUnit> units = GameUnitManagerAPI.Instance.GetUnitsAsSpan();
            if (id < 1 || id > units.Length) return false;
            fixed (GameUnit* first = units) unit = first + (id - 1);
            return true;
        }

        private static bool UnitAlive(int id, uint gid, out GameUnit* unit) =>
            TryUnit(id, out unit) && unit->r_GlobalId != 0 && (gid == 0 || unit->r_GlobalId == gid) &&
            unit->r_AliveState == AliveState.IsAlive && unit->r_CurrentHealth > 0;

        private static int StateOf(GameUnit* u, out int next)
        {
            next = *(ushort*)((byte*)u + KetteStubs.UNextState);
            return *(ushort*)((byte*)u + KetteStubs.UState);
        }

        // ---- Ereignisse aus dem Ring

        private static void PriestStarted(KetteLogic.Event e)
        {
            PriestStarts++;
            uint gid = TryUnit(e.Unit, out GameUnit* u) ? u->r_GlobalId : 0;
            Priests[e.Unit] = new KetteLogic.Fetch
            {
                Unit = e.Unit, UnitGid = gid, Church = e.Building, ChurchGid = e.BuildingGid, Sector = e.Sector, SectorGid = e.SectorGid,
                Player = e.Player, Phase = KetteStubs.PhaseGoing,
            };
            PublishPriests();
            Plugin.Log.LogInfo($"Kerzen holen: Priester {e.Unit} (Spieler {e.Player}) geht von Kirche {e.Building} zum Lagerfeld {e.Sector}.");
        }

        private static void PriestArrived(KetteLogic.Event e)
        {
            PriestArrivals++;
            if (!Priests.TryGetValue(e.Unit, out KetteLogic.Fetch f))
            {
                // Holgang ohne Start (z. B. Start vor dem Laden nicht gespeichert): aus dem Ereignis und der Einheit aufbauen.
                uint gid = TryUnit(e.Unit, out GameUnit* u) ? u->r_GlobalId : 0;
                int church = e.Building;
                uint churchGid = 0;
                Span<GameBuilding> bs = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
                if (church >= 1 && church <= bs.Length) churchGid = bs[church - 1].r_GlobalId;
                f = new KetteLogic.Fetch { Unit = e.Unit, UnitGid = gid, Church = church, ChurchGid = churchGid, Sector = e.Sector, SectorGid = e.SectorGid, Player = e.Player };
            }
            f.Phase = KetteStubs.PhaseReturning;
            f.Carried = TakeCandles(f);
            CandlesFetched += f.Carried;
            if (f.Carried == 0) PriestEmptyPickups++;
            Priests[e.Unit] = f;
            PublishPriests();
            Plugin.Log.LogInfo($"Kerzen holen: Priester {f.Unit} nimmt {f.Carried} Kerze(n) am Lagerfeld {f.Sector} für Kirche {f.Church}.");
        }

        /// <summary>Kerzen für den Holgang buchen: zuerst das Zielfeld, sonst das nächste Kerzenfeld des Spielers von der Kirche aus.</summary>
        private static int TakeCandles(KetteLogic.Fetch f)
        {
            if (_candles == null || f.Player < 1 || f.Player > 8) return 0;
            Span<GameBuilding> bs = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            if (f.Church < 1 || f.Church > bs.Length || bs[f.Church - 1].r_GlobalId != f.ChurchGid) return 0;
            int capacity = Kirche.CapacityOf((int)bs[f.Church - 1].r_BuildingType);
            int stock = Kirche.StockOf(f.Church, f.ChurchGid);
            int need = KetteLogic.FetchAmount(stock, capacity, int.MaxValue);
            if (need <= 0) return 0;
            Observed.Clear();
            if (TryObserve(f.Sector, out NativeStockpileSector s) && s.GlobalId == f.SectorGid && s.PlayerId == f.Player && s.IsClaimedBy(_candles) &&
                _candles.TryGetQuantity(s, out int q, out _) && q > 0)
            {
                int take = Math.Min(need, q);
                if (Exchange(_candles, s, -take)) return take;
            }
            int x = bs[f.Church - 1].r_TilePositionXBegin, y = bs[f.Church - 1].r_TilePositionYBegin;
            if (_candles.TryFindWithdrawSector(f.Player, 1, x, y, out NativeStockpileSector other, out _) &&
                _candles.TryGetQuantity(other, out int q2, out _) && q2 > 0)
            {
                int take = Math.Min(need, q2);
                if (Exchange(_candles, other, -take)) return take;
            }
            return 0;
        }

        // ---- Je Spielsekunde: Ablieferung, Abbrüche, verwaiste Zeilen

        private static readonly List<int> DoneUnits = new List<int>();

        private static void CheckPriests()
        {
            if (_data == null) return;
            DoneUnits.Clear();
            bool changed = false;
            foreach (KeyValuePair<int, KetteLogic.Fetch> kv in Priests)
            {
                KetteLogic.Fetch f = kv.Value;
                byte* row = PriestRow(f.Unit);
                int nativePhase = row == null ? 0 : *(int*)(row + KetteStubs.PPhase);
                if (!UnitAlive(f.Unit, f.UnitGid, out GameUnit* u))
                {
                    DoneUnits.Add(f.Unit);
                    PriestAborts++;
                    CandlesLostOnWay += f.Carried;
                    Plugin.Log.LogInfo($"Kerzen holen: Priester {f.Unit} lebt nicht mehr – Holgang beendet, {f.Carried} Kerze(n) verloren.");
                    continue;
                }
                int state = StateOf(u, out int next);
                if (f.Phase == KetteStubs.PhaseGoing)
                {
                    if (nativePhase == KetteStubs.PhaseNone || KetteLogic.BackInChurch(state, next))
                    {
                        DoneUnits.Add(f.Unit);
                        PriestAborts++;
                        Plugin.Log.LogInfo($"Kerzen holen: Priester {f.Unit} – Lagerfeld {f.Sector} nicht mehr erreichbar/vorhanden, Holgang abgebrochen.");
                    }
                    else if (nativePhase == KetteStubs.PhaseReturning)
                    {
                        // Ankunft liegt noch im Ring (nächster Tick) – nichts tun.
                    }
                    continue;
                }
                if (!KetteLogic.BackInChurch(state, next)) continue;
                int put = f.Carried > 0 ? Kirche.Deliver(f.Church, f.ChurchGid, f.Carried) : 0;
                DoneUnits.Add(f.Unit);
                PriestDeliveries++;
                CandlesDelivered += put;
                CandlesLostOnWay += Math.Max(0, f.Carried - put);
                Plugin.Log.LogInfo($"Kerzen holen: Priester {f.Unit} bringt {put} von {f.Carried} Kerze(n) in Kirche {f.Church} " +
                                   $"(Vorrat jetzt {Kirche.StockOf(f.Church, f.ChurchGid)}).");
            }
            foreach (int unit in DoneUnits) { Priests.Remove(unit); ClearRow(unit); changed = true; }
            // Zeilen ohne Holgang (z. B. erster Schritt nach dem Laden) leeren, damit kein Priester "festhängt".
            for (int unit = 1; unit < KetteStubs.PriestIds; unit++)
            {
                byte* row = _data + KetteStubs.PriestsOffset + unit * KetteStubs.PriestSize;
                if (*(int*)(row + KetteStubs.PPhase) != 0 && !Priests.ContainsKey(unit)) { ClearRow(unit); changed = true; }
            }
            if (changed) PublishPriests();
        }

        // ---- Kirchentabelle (nach jeder Auffrischung)

        private static void WriteChurchTargets()
        {
            var busy = new HashSet<int>();
            foreach (KetteLogic.Fetch f in Priests.Values) busy.Add(f.Church);
            foreach (Building c in Churches)
            {
                if (busy.Contains(c.Id)) continue;
                int capacity = Kirche.CapacityOf(c.Type);
                int stock = Kirche.StockOf(c.Id, c.Gid);
                if (!KetteLogic.NeedsCandles(stock, capacity, _s.FetchBelowPercent)) continue;
                int best = 0; long bestD = long.MaxValue; uint bestGid = 0;
                foreach (Choice s in Choices)
                {
                    if (s.Owner != c.Owner || s.Claim != KetteStubs.ClaimCandle || s.Candles <= 0) continue;
                    long d = Math.Max(Math.Abs((long)s.X - c.X), Math.Abs((long)s.Y - c.Y));
                    if (d < bestD || (d == bestD && s.Id < best)) { best = s.Id; bestD = d; bestGid = s.Gid; }
                }
                if (best == 0) continue;
                byte* e = _data + KetteStubs.ChurchesOffset + c.Id * KetteStubs.ChurchSize;
                *(uint*)(e + KetteStubs.ChGid) = c.Gid;
                *(int*)(e + KetteStubs.ChSector) = best;
                *(uint*)(e + KetteStubs.ChSectorGid) = bestGid;
                ChurchTargetsWritten++;
                LogOnce(c.Gid + "/fetch", $"Kirche {c.Id} (Spieler {c.Owner}, Vorrat {stock}/{capacity}) – Priester holt Kerzen vom Lagerfeld {best}.");
            }
        }

        /// <summary>Abnahme: Kerzen per Spieler-Tausch einlagern (nur mit Kerzen.TestVorrat, in der Simulation).</summary>
        internal static int TestPutCandles(int player, int amount) => TestPut(_candles, player, amount);
        internal static int TestPutWax(int player, int amount) => TestPut(_wax, player, amount);
        private static int TestPut(NativeStockpileGood good, int player, int amount)
        {
            if (!MissionActive || !Kirche.TestFillEnabled || good == null || amount <= 0 || amount > 250) return 0;
            Observed.Clear();
            return Put(good, 0, 0, player, 0, 0, amount);
        }

        // ---- Spielstand

        private static void RestorePriests(long session)
        {
            Priests.Clear();
            SavedFetches saved = Volatile.Read(ref _pendingFetches);
            if (saved != null && (saved.Session == 0 || (session != 0 && saved.Session == session)) &&
                Interlocked.CompareExchange(ref _pendingFetches, null, saved) == saved)
            {
                foreach (KetteLogic.Fetch f in saved.Entries)
                {
                    if (f.Unit < 1 || f.Unit >= KetteStubs.PriestIds) continue;
                    if (f.Phase != KetteStubs.PhaseGoing && f.Phase != KetteStubs.PhaseReturning) continue;
                    Priests[f.Unit] = f;
                    WriteRow(f);
                }
                if (Priests.Count > 0) Plugin.Log.LogInfo($"Kerzen holen: {Priests.Count} Holgang/-gänge aus dem Spielstand übernommen.");
            }
            PublishPriests();
        }

        private static void DiscardSavedFetches(long endingSession)
        {
            SavedFetches saved = Volatile.Read(ref _pendingFetches);
            if (saved != null && endingSession != 0 && saved.Session == endingSession)
                Interlocked.CompareExchange(ref _pendingFetches, null, saved);
        }
    }
}
