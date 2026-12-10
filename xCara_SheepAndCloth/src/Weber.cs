// Weber (Schafkette Stufe 3, 0.18.0): markierter Gerber (STRUCT_TANNERS_WORKSHOP, Mapper 85, 4×4). Notlösung A (xCara 05.12.):
// der Weber geht zur Herde des eigenen Spielers, schert ein Tier mit nachgewachsener Wolle (kurzer Halt), trägt die Wolle in die
// Werkstatt, webt und bringt Wollwaren als Lagerware "wollwaren" ins Lager. Das Tier bleibt bei der Herde; Wolle wächst in
// WollSekunden (180) nach. Design docs/superpowers/specs/2026-12-05-schafkette-design.md.
//
// Native Stellen (Gruppe "Weaver.CowSearch", alles oder nichts): die zwei Kuh-Suchen des Gerbers (FUN_18013e0b0)
//   0x13E452  CALL 0x18B470  und  0x13E726  CALL 0x18B540  → CALL auf je einen Stub: arbeitet der Gerber in einer markierten
//   Werkstatt (Einheit +0x334 r_LinkedProductionBuildingId, nativ [rbx + r12 + 0x990]; Satzbeginn = Manager + 0x65C + Id·0x490,
//   verifiziert über Besitzer +0x92 ↔ 0x6EE und Typ +0x8A ↔ Kuh-Suche 0x6E6), liefert der Stub 0 (keine Kuh), sonst das Original.
// Der Gerber-Arbeiter steht dann ohne Kuh in der Werkstatt; das Plugin schickt ihn per SE MoveToTile (Simulation).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using APIShared;
using APIShared.Economy;
using APIShared.Goods;
using APIShared.NativeSites;
using APIShared.Simulation;
using APIShared.Wildlife;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

using xCara.Core;

namespace xCara.SheepAndCloth
{
    internal static unsafe class Weber
    {
        internal const string SiteGroupName = "Weaver.CowSearch";
        internal const string WoolId = "woollen_goods";
        internal const int WoolStack = 48;
        private const int TableSize = 0x2800;    // Gebäude-IDs 0..10239
        private static readonly (int Site, int Target)[] Sites = { (0x13E452, 0x18B470), (0x13E726, 0x18B540) };

        internal static readonly BuildingVariant V = new BuildingVariant(Plugin.Guid, "Weaver", eStructs.STRUCT_TANNERS_WORKSHOP, "weaver", "xCara.Sheep.Weaver")
        { WithWorkers = true };

        internal static int WollSekunden = 180, WebSekunden = 20, WollwarenJeSchur = 2, WollwarenPlatzhalter = 6;
        internal static string FeatureId => $"weaver-v2-w{WollSekunden}.b{WebSekunden}.n{WollwarenJeSchur}.s{WoolStack}.l{WollwarenPlatzhalter}.p{(Good != null ? Good.SellPrice : 0)}";

        private static byte* _table;
        private static volatile bool _installed;
        internal static bool IsInstalled => _installed;
        /// <summary>Stockpile good "woollen_goods" (declared with xCara Core in Plugin.Awake).</summary>
        internal static CoreGood Good;
        private static NativeStockpileGood _wool;
        internal static NativeStockpileGood Wool => _wool;

        // 1.0.0 (xCara 08.12.): after weaving the weaver carries the woollen goods to the stockpile sector (ToStock), books them
        // on arrival and walks back (Returning). No goods sprite in his hands yet (a carry image comes later).
        private enum Phase : byte { Idle, ToHerd, Shearing, ToWorkshop, Weaving, ToStock, Returning }
        private sealed class Job { public Phase P; public int Animal; public uint AnimalGid; public int Since, Until, LastMove, Pending, BestDist = int.MaxValue, StockX, StockY, SectorX, SectorY; public bool WaitsForStock; }

        /// <summary>Per workshop id the text key of the weaver's current step (sheep.weaver.status.*), for the building panel.
        /// Written once per game second in the simulation, read on the Unity thread (WeberStatusUi).</summary>
        internal static volatile Dictionary<int, string> StatusKeys = new Dictionary<int, string>();

        private static string StatusKey(Job j)
        {
            switch (j.P)
            {
                case Phase.ToHerd: return "sheep.weaver.status.to_herd";
                case Phase.Shearing: return "sheep.weaver.status.shearing";
                case Phase.ToWorkshop: return "sheep.weaver.status.to_workshop";
                case Phase.Weaving: return j.WaitsForStock ? "sheep.weaver.status.no_room" : "sheep.weaver.status.weaving";
                case Phase.ToStock: return "sheep.weaver.status.to_stock";
                case Phase.Returning: return "sheep.weaver.status.returning";
                default: return "sheep.weaver.status.waiting_sheep";
            }
        }
        private static readonly Dictionary<int, Job> Jobs = new Dictionary<int, Job>();        // je Werkstatt-Id
        private static readonly Dictionary<(int, uint), int> ShornAt = new Dictionary<(int, uint), int>();   // Tier → Sekunde
        private static int _seconds, _lastSecond, _seenGeneration = int.MinValue;

        internal static long Shorn, Woven, Delivered, NoAnimal, Timeouts, ToStockDeliveries;
        internal static volatile string State = "";

        // ================================================================ native Installation (LibraryLoaded)

        internal static bool TryInstall(string ownerGuid, IntPtr module, out string summary, out string refusal)
        {
            summary = null; refusal = null;
            if (!NativePatches.ImageVerified) { refusal = "DLL-Hash nicht bestätigt."; return false; }
            long image = module.ToInt64();
            foreach (var s in Sites)
            {
                long t = NativeCode.CallTarget(image + s.Site, NativePatches.Read(image + s.Site, 5));
                if (t != image + s.Target) { refusal = $"0x{s.Site:X}: kein CALL auf 0x{s.Target:X} (fremder Patch oder anderer Build)."; return false; }
            }
            IntPtr block = NativeCode.AllocNear(image, 0x1000 + TableSize, out string why);
            if (block == IntPtr.Zero) { refusal = "Kein Speicher nahe dem Modul: " + why; return false; }
            byte* code = (byte*)block;
            _table = code + 0x1000;
            var stubs = new long[Sites.Length];
            int pos = 0;
            for (int i = 0; i < Sites.Length; i++)
            {
                stubs[i] = (long)(code + pos);
                byte[] st = Stub((long)_table, image + Sites[i].Target);
                Marshal.Copy(st, 0, (IntPtr)(code + pos), st.Length);
                pos += (st.Length + 15) & ~15;
            }
            if (!NativeCode.VirtualProtect(block, new UIntPtr(0x1000), 0x20, out _)) { refusal = "VirtualProtect fehlgeschlagen."; return false; }
            var spans = new List<NativeSiteSpan>();
            foreach (var s in Sites) spans.Add(new NativeSiteSpan(s.Site, 5, NativeSiteMode.Exclusive, NativePatches.Sha256Hex(NativePatches.Read(image + s.Site, 5))));
            NativeSiteRegistrationResult claim = NativeSiteRegistry.Register(ownerGuid, SiteGroupName, spans);
            if (!claim.Succeeded) { refusal = $"NativeSiteRegistry hat abgelehnt ({claim.Status}): {claim.Reason}"; return false; }
            var originals = new List<(long, byte[])>();
            try
            {
                for (int i = 0; i < Sites.Length; i++)
                {
                    long site = image + Sites[i].Site;
                    originals.Add((site, NativePatches.Read(site, 5)));
                    long rel = stubs[i] - (site + 5);
                    if (rel < int.MinValue || rel > int.MaxValue) throw new InvalidOperationException("Stub außerhalb ±2 GB.");
                    byte[] call = { 0xE8, (byte)rel, (byte)(rel >> 8), (byte)(rel >> 16), (byte)(rel >> 24) };
                    NativePatches.Write(site, call);
                }
            }
            catch (Exception e)
            {
                foreach (var o in originals) try { NativePatches.Write(o.Item1, o.Item2); } catch { }
                NativeSiteRegistry.Unregister(ownerGuid, SiteGroupName);
                refusal = "Fehlgeschlagen, Originalbytes zurück: " + e.Message;
                return false;
            }
            _installed = true;
            summary = $"Kuh-Suche des Gerbers an 0x13E452/0x13E726 über Stubs (markierte Werkstätten finden keine Kuh), Gruppe '{SiteGroupName}'.";
            return true;
        }

        // movzx eax, word [rbx+r12+0x990]; cmp eax, TableSize; jae orig; mov r10, table; cmp byte [r10+rax], 0; je orig;
        // xor eax, eax; ret; orig: mov rax, target; jmp rax
        internal static byte[] Stub(long table, long target)
        {
            var b = new List<byte> { 0x42, 0x0F, 0xB7, 0x84, 0x23, 0x90, 0x09, 0x00, 0x00 };
            b.Add(0x3D); b.AddRange(BitConverter.GetBytes(TableSize));
            int jae = b.Count; b.Add(0x73); b.Add(0);
            b.Add(0x49); b.Add(0xBA); b.AddRange(BitConverter.GetBytes(table));
            b.AddRange(new byte[] { 0x41, 0x80, 0x3C, 0x02, 0x00 });
            int je = b.Count; b.Add(0x74); b.Add(0);
            b.AddRange(new byte[] { 0x31, 0xC0, 0xC3 });
            int orig = b.Count;
            b.Add(0x48); b.Add(0xB8); b.AddRange(BitConverter.GetBytes(target));
            b.AddRange(new byte[] { 0xFF, 0xE0 });
            b[jae + 1] = (byte)(orig - (jae + 2));
            b[je + 1] = (byte)(orig - (je + 2));
            return b.ToArray();
        }

        // ================================================================ Start (Unity)

        internal static bool TryStart(ModApiClient api, out string reason)
        {
            if (!_installed) { reason = "native Stellen nicht aktiv."; return false; }
            if (Good == null) { reason = "good not declared"; return false; }
            if (!Good.TryRegister(api, out reason)) return false;
            _wool = Good.Handle;
            if (!V.TryStart(api, out reason)) return false;
            if (!SimulationTickEvents.TryRegister(Plugin.Guid, "weaver-work", OnTick, out reason, order: 36)) { reason = "Tick: " + reason; return false; }
            reason = string.Empty;
            return true;
        }

        // ================================================================ Tick (Simulation)

        private static void OnTick(int tick)
        {
            if (!V.IsActive || !V.Admission.Active) return;
            int gen = V.Generation;
            if (gen != _seenGeneration)
            {
                _seenGeneration = gen;
                Jobs.Clear(); ShornAt.Clear(); StatusKeys = new Dictionary<int, string>();
                if (_table != null) for (int i = 0; i < TableSize; i++) _table[i] = 0;
                _lastSecond = tick; _seconds = 0;
                return;
            }
            if (unchecked(tick - _lastSecond) < 40 && unchecked(tick - _lastSecond) >= 0) return;
            _lastSecond = tick;
            _seconds++;
            Second();
        }

        private static void Second()
        {
            var tags = V.Tags;
            // Stub-Tabelle neu (nur markierte lebende Werkstätten finden keine Kuh)
            if (_table != null)
            {
                for (int i = 0; i < TableSize; i++) _table[i] = 0;
                foreach (var t in tags) if (t.Id > 0 && t.Id < TableSize) _table[t.Id] = 1;
            }
            var parts = new List<string>();
            var alive = new HashSet<int>();
            var keys = new Dictionary<int, string>();
            foreach (var t in tags)
            {
                alive.Add(t.Id);
                GameBuilding* b = BuildingVariant.Ptr(t.Id, t.Gid);
                if (b == null) continue;
                if (!Jobs.TryGetValue(t.Id, out Job j)) Jobs[t.Id] = j = new Job();
                int worker = b->r_WorkerId_1;
                GameUnit* w = null;
                if (worker == 0 || !GameUnitManagerAPI.Instance.TryGetUnitById(worker, out w) || w == null || w->r_AliveState != AliveState.IsAlive)
                { j.P = Phase.Idle; parts.Add($"{t.Id}:ohne Weber"); continue; }
                Step(t, b, worker, w, j);
                parts.Add($"{t.Id}(P{t.Owner}):{j.P}");
                keys[t.Id] = StatusKey(j);
            }
            foreach (int id in new List<int>(Jobs.Keys)) if (!alive.Contains(id)) Jobs.Remove(id);
            State = string.Join(" ", parts);
            StatusKeys = keys;
            PublishStock();
        }

        // Punkt 6 (0.19.1): Wollwaren-Bestand je Spieler für die Oberfläche (Lager-Panel), einmal je Spielsekunde im Tick.
        private static int[] _shownStock = new int[9];
        internal static int StockOf(int player) => player >= 1 && player <= 8 ? Volatile.Read(ref _shownStock)[player] : -1;
        private static void PublishStock()
        {
            var n = new int[9];
            NativeStockpileGood g = _wool;
            for (int p = 1; p <= 8; p++)
            {
                if (g == null) { n[p] = -1; continue; }
                try { n[p] = g.TryGetStock(p, out GoodsBalance bal, out _) ? bal.Quantity : 0; } catch { n[p] = -1; }
            }
            Volatile.Write(ref _shownStock, n);
        }

        private static void Step(BuildingVariant.Tag t, GameBuilding* b, int worker, GameUnit* w, Job j)
        {
            int wx = w->r_CurrentTilePositionX, wy = w->r_CurrentTilePositionY;
            int size = Math.Max(1, (int)b->r_OccupyTileGridSize);
            int x0 = b->r_TilePositionXBegin, y0 = b->r_TilePositionYBegin;
            // 1.0.0: back to the workshop on its nearest side. A fixed door tile (right side) could be blocked by a building or
            // rock (run kiwolle 261208-0108: AI weaver sheared 5 times and never arrived). Arrived = next to any side.
            int doorX = Math.Min(Math.Max(wx, x0 - 1), x0 + size), doorY = Math.Min(Math.Max(wy, y0 - 1), y0 + size);
            int toWorkshop = Math.Max(Math.Max(x0 - wx, wx - (x0 + size - 1)), Math.Max(y0 - wy, wy - (y0 + size - 1)));
            // Wie der Vanilla-Gerber keine feste Zeitgrenze: abbrechen nur, wenn der Weber 120 s lang nicht näher kommt (Weg versperrt).
            int toStock = Math.Max(Math.Abs(j.StockX - wx), Math.Abs(j.StockY - wy));
            int dist = j.P == Phase.ToWorkshop || j.P == Phase.Returning ? toWorkshop
                     : j.P == Phase.ToStock ? toStock
                     : j.P == Phase.ToHerd && AnimalPos(j.Animal, j.AnimalGid, out int tx, out int ty) ? Math.Max(Math.Abs(tx - wx), Math.Abs(ty - wy)) : -1;
            if (dist >= 0)
            {
                if (dist < j.BestDist) { j.BestDist = dist; j.Since = _seconds; }
                else if (_seconds - j.Since > 120)
                {
                    Timeouts++;
                    if (j.P == Phase.ToStock && LoggedTargets.Add(-t.Id))
                        Plugin.Log.LogWarning($"Weber {t.Id}: kommt 120 s nicht näher ans Lagerfeld (Ziel {j.StockX},{j.StockY}, Weber bei {wx},{wy}, Abstand {toStock}).");
                    // Never lose woven goods: with goods in hand back to "weave and deliver" (it tries the stockpile again).
                    if (j.Pending > 0) { j.P = Phase.Weaving; j.Until = _seconds; j.Since = _seconds; j.BestDist = int.MaxValue; }
                    else j.P = Phase.Idle;
                    return;
                }
            }
            switch (j.P)
            {
                case Phase.Idle:
                {
                    if (!FindAnimal(t.Owner, wx, wy, out int animal, out uint gid, out int ax, out int ay)) { NoAnimal++; return; }
                    j.Animal = animal; j.AnimalGid = gid; j.P = Phase.ToHerd; j.Since = _seconds; j.LastMove = _seconds; j.BestDist = int.MaxValue;
                    GameUnitManagerAPI.Instance.MoveToTile(worker, ax, ay);
                    return;
                }
                case Phase.ToHerd:
                {
                    if (!AnimalPos(j.Animal, j.AnimalGid, out int ax, out int ay)) { j.P = Phase.Idle; return; }
                    // Ein anderer Weber hat das Tier inzwischen geschoren → neues Tier suchen (sonst doppelte Wolle).
                    if (ShornAt.TryGetValue((j.Animal, j.AnimalGid), out int at) && _seconds - at < WollSekunden) { j.P = Phase.Idle; return; }
                    if (Math.Max(Math.Abs(ax - wx), Math.Abs(ay - wy)) <= 2)
                    {
                        ShornAt[(j.Animal, j.AnimalGid)] = _seconds;
                        Shorn++;
                        j.P = Phase.Shearing; j.Until = _seconds + 3;
                        return;
                    }
                    if (_seconds - j.LastMove >= 5) { GameUnitManagerAPI.Instance.MoveToTile(worker, ax, ay); j.LastMove = _seconds; }
                    return;
                }
                case Phase.Shearing:
                    if (_seconds < j.Until) return;
                    j.P = Phase.ToWorkshop; j.LastMove = _seconds; j.BestDist = int.MaxValue; j.Since = _seconds;
                    GameUnitManagerAPI.Instance.MoveToTile(worker, doorX, doorY);
                    return;
                case Phase.ToWorkshop:
                    if (toWorkshop <= 2) { j.P = Phase.Weaving; j.Until = _seconds + WebSekunden; return; }
                    if (_seconds - j.LastMove >= 10) { GameUnitManagerAPI.Instance.MoveToTile(worker, doorX, doorY); j.LastMove = _seconds; }
                    return;
                case Phase.Weaving:
                {
                    if (_seconds < j.Until) return;
                    if (j.Pending == 0) { j.Pending = WollwarenJeSchur; Woven += WollwarenJeSchur; }
                    // Walk the goods to the stockpile sector they will go to; they are booked on arrival.
                    if (CoreSim.FindDepositSector(_wool, t.Owner, j.Pending, x0, y0, out int sector, out int sx, out int sy, out string why))
                    {
                        // Walk target: the sector's origin as xCara Core knows it (TileX/TileY of the sector as fallback).
                        int ox = sx, oy = sy;
                        if (CoreSim.TrySectorOrigin(sector, out int cx, out int cy)) { sx = cx; sy = cy; }
                        if (LoggedTargets.Add(t.Id))
                            Plugin.Log.LogInfo($"Weber {t.Id}: Wollwaren zum Lagerfeld {sector} (Kachel {ox},{oy}, Ursprung {sx},{sy}), Weber bei {wx},{wy}.");
                        WarnedFull.Remove(t.Id);
                        j.WaitsForStock = false;
                        j.SectorX = sx; j.SectorY = sy;
                        // Units do not walk onto stockpile tiles (run weber 261208-1143: he never moved): a free tile next to it.
                        WalkTile(sector, sx, sy, wx, wy, out j.StockX, out j.StockY);
                        j.P = Phase.ToStock; j.LastMove = _seconds; j.BestDist = int.MaxValue; j.Since = _seconds;
                        GameUnitManagerAPI.Instance.MoveToTile(worker, j.StockX, j.StockY);
                        return;
                    }
                    // No sector takes them: as before the player exchange, else the weaver waits with the goods (nothing is lost).
                    int put = Deliver(t.Owner, j.Pending, x0, y0);
                    j.WaitsForStock = put == 0;
                    if (put == 0)
                    {
                        j.Since = _seconds;   // no timeout while he waits
                        if (WarnedFull.Add(t.Id)) Plugin.Log.LogWarning($"Weber {t.Id}: Wollwaren warten auf Lagerplatz ({LastDeliverFailure}; {why}).");
                        return;
                    }
                    WarnedFull.Remove(t.Id);
                    Delivered += put;
                    j.Pending = 0;
                    j.P = Phase.Idle; j.Since = _seconds;
                    return;
                }
                case Phase.ToStock:
                {
                    if (toStock <= 1)
                    {
                        int put = Deliver(t.Owner, j.Pending, j.SectorX, j.SectorY);
                        if (put > 0)
                        {
                            Delivered += put;
                            j.Pending = 0;
                            ToStockDeliveries++;
                        }
                        // Sector full meanwhile: another one, else back to the workshop with the goods (they wait there).
                        else if (CoreSim.FindDepositSector(_wool, t.Owner, j.Pending, wx, wy, out int ns, out int nx, out int ny, out _))
                        {
                            if (CoreSim.TrySectorOrigin(ns, out int ncx, out int ncy)) { nx = ncx; ny = ncy; }
                            if (nx != j.SectorX || ny != j.SectorY)
                            {
                                j.SectorX = nx; j.SectorY = ny;
                                WalkTile(ns, nx, ny, wx, wy, out j.StockX, out j.StockY);
                                j.LastMove = _seconds; j.BestDist = int.MaxValue; j.Since = _seconds;
                                GameUnitManagerAPI.Instance.MoveToTile(worker, j.StockX, j.StockY);
                                return;
                            }
                        }
                        j.P = Phase.Returning; j.LastMove = _seconds; j.BestDist = int.MaxValue; j.Since = _seconds;
                        GameUnitManagerAPI.Instance.MoveToTile(worker, doorX, doorY);
                        return;
                    }
                    if (_seconds - j.LastMove >= 10) { GameUnitManagerAPI.Instance.MoveToTile(worker, j.StockX, j.StockY); j.LastMove = _seconds; }
                    return;
                }
                case Phase.Returning:
                    if (toWorkshop <= 2)
                    {
                        // Goods still in hand (stockpile was full): wait and try again from the workshop.
                        if (j.Pending > 0) { j.P = Phase.Weaving; j.Until = _seconds; }
                        else j.P = Phase.Idle;
                        j.Since = _seconds;
                        return;
                    }
                    if (_seconds - j.LastMove >= 10) { GameUnitManagerAPI.Instance.MoveToTile(worker, doorX, doorY); j.LastMove = _seconds; }
                    return;
            }
        }

        internal static volatile string LastDeliverFailure = "";
        private static readonly HashSet<int> WarnedFull = new HashSet<int>();
        private static readonly HashSet<int> LoggedTargets = new HashSet<int>();

        // A free tile (no building) around the stockpile sector, nearest to the weaver; the origin itself if none is found.
        private static void WalkTile(int sector, int sx, int sy, int wx, int wy, out int tx, out int ty)
        {
            tx = sx; ty = sy;
            GameBuilding* s = BuildingVariant.Ptr(sector, 0, false);
            int size = s != null ? Math.Max(1, (int)s->r_OccupyTileGridSize) : 1;
            if (s != null) { sx = s->r_TilePositionXBegin; sy = s->r_TilePositionYBegin; }
            GameTileManagerAPI tiles = GameTileManagerAPI.Instance;
            int best = int.MaxValue;
            for (int y = sy - 1; y <= sy + size; y++)
                for (int x = sx - 1; x <= sx + size; x++)
                {
                    if (x >= sx && x < sx + size && y >= sy && y < sy + size) continue;   // inside the sector
                    if (!tiles.IsTileInsideMapBounds(x, y)) continue;
                    int id = tiles.GetTileId(x, y);
                    if (!tiles.IsValidTileId(id) || tiles.GetTileBuildingId(id) != 0) continue;
                    int d = Math.Max(Math.Abs(x - wx), Math.Abs(y - wy));
                    if (d < best) { best = d; tx = x; ty = y; }
                }
        }

        // Nearest fitting stockpile sector (from the workshop), else the player exchange (xCara Core).
        private static int Deliver(int player, int n, int x, int y)
        {
            int put = CoreSim.Deposit(_wool, player, n, x, y, out string why);
            if (put == 0) LastDeliverFailure = why;
            return put;
        }

        private static bool AnimalPos(int id, uint gid, out int x, out int y)
        {
            x = y = 0;
            if (!GameUnitManagerAPI.Instance.TryGetUnitById(id, out GameUnit* u) || u == null || u->r_GlobalId != gid || u->r_AliveState != AliveState.IsAlive) return false;
            x = u->r_CurrentTilePositionX; y = u->r_CurrentTilePositionY;
            return true;
        }

        /// <summary>Nächstes Tier mit nachgewachsener Wolle in den Herden der Schäfereien des Spielers (Tie: kleinere Id).</summary>
        private static bool FindAnimal(int owner, int wx, int wy, out int animal, out uint gid, out int ax, out int ay)
        {
            animal = 0; gid = 0; ax = ay = 0;
            int best = int.MaxValue;
            var members = new List<int>();
            foreach (var h in Schaeferei.ManagedHerds())
            {
                if (h.Owner != owner) continue;
                members.Clear();
                Herds.TryCopyMemberUnitIds(h.HerdId, members);
                members.Sort();
                foreach (int id in members)
                {
                    if (!GameUnitManagerAPI.Instance.TryGetUnitById(id, out GameUnit* u) || u == null || u->r_AliveState != AliveState.IsAlive) continue;
                    if (ShornAt.TryGetValue((id, u->r_GlobalId), out int at) && _seconds - at < WollSekunden) continue;
                    int d = Math.Max(Math.Abs(u->r_CurrentTilePositionX - wx), Math.Abs(u->r_CurrentTilePositionY - wy));
                    if (d < best) { best = d; animal = id; gid = u->r_GlobalId; ax = u->r_CurrentTilePositionX; ay = u->r_CurrentTilePositionY; }
                }
            }
            return animal != 0;
        }

        /// <summary>Tiere mit Wolle / geschoren in den Herden des Spielers (Abnahme), Simulationsthread.</summary>
        internal static (int WithWool, int Shorn) WoolCount(int owner)
        {
            int with = 0, shorn = 0;
            var members = new List<int>();
            foreach (var h in Schaeferei.ManagedHerds())
            {
                if (h.Owner != owner) continue;
                members.Clear();
                Herds.TryCopyMemberUnitIds(h.HerdId, members);
                foreach (int id in members)
                {
                    if (!GameUnitManagerAPI.Instance.TryGetUnitById(id, out GameUnit* u) || u == null || u->r_AliveState != AliveState.IsAlive) continue;
                    if (ShornAt.TryGetValue((id, u->r_GlobalId), out int at) && _seconds - at < WollSekunden) shorn++; else with++;
                }
            }
            return (with, shorn);
        }
    }
}
