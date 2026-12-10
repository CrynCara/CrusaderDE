// Schäferei (Schafkette Stufe 2, 0.17.0): markierte Jägerhütte (STRUCT_HUNTERS_HUT 7, Mapper 78, 3×3) auf Gras. Ihr Jäger ist der
// Schäfer: er jagt nicht und geht mit seiner Herde (Vanilla-Ziegen) über die Weide um die Hütte. Design
// docs/superpowers/specs/2026-12-05-schafkette-design.md, Plan docs/superpowers/plans/2026-12-05-schafkette-stufe2-schaeferei.md,
// Spike <doc>
//
// Simulation (SimulationTickEvents "shepherd-herds", alle Rechner gleich):
//   je Tick:    eigene Herden ruhig (HerdFlightRules); Herde am Deckel → Vermehrungszähler (Rohsatz +0x600) = 0.
//   je Sekunde: je Schäferei mit Schäfer: Herde prüfen (HerdId + GlobalId aus der Tabelle), fehlt sie → 2 Ziegen auf der Weide
//               (erstmals sofort, nach Aussterben nach NeuSekunden); alle MitgehSekunden Schäfer per MoveToTile zum Anführer.
//               Ohne Schäfer oder ohne Schäferei → Herde wird wild (Zuordnung weg, nicht mehr ruhig, einmal weggeschickt).
//   Routen:     eigene Herde → Weidekachel (satte Wiese bevorzugt) im Umkreis 6 um den Anführer, reihum.
//   Jäger:      HunterTargetPolicies lehnt jedes Ziel des Schäfers ab; fremde Jäger und Stamm: siehe Stufe 4 (Jagdregel).
using System;
using System.Collections.Generic;
using System.Threading;
using APIShared;
using APIShared.Simulation;
using APIShared.Wildlife;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

using xCara.Core;

namespace xCara.SheepAndCloth
{
    internal static unsafe class Schaeferei
    {
        // Zusatzwerte: HerdId (lo, hi), Herden-GlobalId (4 Bytes), Neustart-Countdown (Sekunden).
        internal static readonly BuildingVariant V = new BuildingVariant(Plugin.Guid, "Sheepfold", eStructs.STRUCT_HUNTERS_HUT, "shepherd", "xCara.Sheep.Fold",
            ("herd-lo", 255), ("herd-hi", 255), ("herd-g0", 255), ("herd-g1", 255), ("herd-g2", 255), ("herd-g3", 255), ("respawn", 255)) { WithWorkers = true };
        private const int VHerdLo = BuildingVariant.ValueBase, VHerdHi = VHerdLo + 1, VGid0 = VHerdLo + 2, VRespawn = VHerdLo + 6;

        internal static int Deckel = 12, StartTiere = 2, WeideRadius = 14, NeuSekunden = 60, MitgehSekunden = 10, Stamm = 6;
        internal static bool JagdRegel = true;
        /// <summary>CrusaderDE.dll (eigene Zuweisung beim Laden der Bibliothek, unabhängig vom Kerzenzieher).</summary>
        internal static IntPtr ModuleHandle;
        internal static string FeatureId => $"shepherd-v1-c{Deckel}.s{StartTiere}.w{WeideRadius}.n{NeuSekunden}.m{MitgehSekunden}.j{(JagdRegel ? Stamm : 0)}";

        private const TileType AnyGrass = TileType.Foliage | TileType.OasisGrass | TileType.ThickFoliage;
        private const TileType RichGrass = TileType.OasisGrass | TileType.ThickFoliage;
        private const TilePropertyFlag Blocked = TilePropertyFlag.IsBuilding | TilePropertyFlag.IsFarm | TilePropertyFlag.IsFarmFence |
                                                 TilePropertyFlag.IsWall | TilePropertyFlag.IsElevated;
        private const int TribeRva = 0x7CC6720, TribeSize = 0x688, RawCount = 0x5C, RawBreedCounter = 0x600;

        private sealed class Herd
        {
            public int HerdId, HutId, Owner, Shepherd, Rotate;
            public uint HerdGid, HutGid;
            public List<(int X, int Y)> Rich = new List<(int, int)>(), Any = new List<(int, int)>();
        }
        // Nur Simulationsthread (Tick, Routen-Handler, Jäger-Policy laufen dort).
        private static readonly Dictionary<int, Herd> Herds_ = new Dictionary<int, Herd>();
        private static readonly Dictionary<int, (int X, int Y)> Fleeing = new Dictionary<int, (int, int)>();
        private static readonly HashSet<int> ShepherdUnits = new HashSet<int>();
        private static HerdFlightRule _calm;
        private static int _lastSecond, _seenGeneration = int.MinValue, _seconds;

        internal static long Spawned, Released, Capped, Moves, RoutesSet, HunterRefused, RefusedShepherd, RefusedForeign, RefusedStamm, AllowedOwn;
        internal static volatile string State = "";

        internal static bool TryStart(ModApiClient api, out string reason)
        {
            if (!Herds.IsAvailable) { reason = "APIShared-Herden nicht verfügbar: " + Herds.UnavailableReason; return false; }
            V.AcceptFilter = OnGrass;
            if (!V.TryStart(api, out reason)) return false;
            if (!HerdFlightRules.TryRegister(Plugin.Guid, "shepherd-calm", out _calm, out reason)) { reason = "Ruhe-Regel: " + reason; return false; }
            if (!HerdRouteEvents.TryRegister(Plugin.Guid, "shepherd-route", OnRoute, out reason)) { reason = "Routen-Ereignis: " + reason; return false; }
            if (!HunterTargetPolicies.TryRegister(Plugin.Guid, "shepherd-hunt", OnHunterTarget, out reason)) { reason = "Jäger-Regel: " + reason; return false; }
            if (!SimulationTickEvents.TryRegister(Plugin.Guid, "shepherd-herds", OnTick, out reason, order: 35)) { reason = "Tick: " + reason; return false; }
            reason = string.Empty;
            return true;
        }

        // ---- Platzierung: alle 9 Felder Gras
        private static bool OnGrass(int id, GameBuilding* b, out string why)
        {
            GameTileManagerAPI t = GameTileManagerAPI.Instance;
            int size = Math.Max(1, (int)b->r_OccupyTileGridSize), gras = 0;
            for (int y = b->r_TilePositionYBegin; y < b->r_TilePositionYBegin + size; y++)
                for (int x = b->r_TilePositionXBegin; x < b->r_TilePositionXBegin + size; x++)
                    if (t.IsTileInsideMapBounds(x, y) && (t.GetTileType(t.GetTileId(x, y)) & AnyGrass) != 0) gras++;
            why = $"nur {gras}/{size * size} Felder Gras (Schäferei braucht Gras).";
            return gras == size * size;
        }

        // ================================================================ Tick (Simulation)

        private static void OnTick(int tick)
        {
            if (!V.IsActive || !V.Admission.Active) return;
            int gen = V.Generation;
            if (gen != _seenGeneration)
            {
                _seenGeneration = gen;
                Herds_.Clear(); Fleeing.Clear(); ShepherdUnits.Clear(); NoShepherd.Clear();
                _calm?.ClearAll();
                _lastSecond = tick;
                _loadedAt = _seconds;
            }
            // 0.19.1 (Läufe schafladen6/7): bis die erste Sekunde die Herden neu zuordnet, die gespeicherten Herden der Schäfereien
            // schon jeden Tick beruhigen – sonst startet die geladene Herde in dieser Lücke eine Flucht.
            if (Herds_.Count == 0) CalmSaved();
            // je Tick: Ruhe und Deckel
            foreach (Herd h in Herds_.Values)
            {
                _calm.TrySetCalm(h.HerdId, true);
                short* raw = Raw(h.HerdId);
                if (raw != null && *(short*)((byte*)raw + RawCount) >= Deckel && *(short*)((byte*)raw + RawBreedCounter) != 0)
                { *(short*)((byte*)raw + RawBreedCounter) = 0; Capped++; }
            }
            if (unchecked(tick - _lastSecond) < 40 && unchecked(tick - _lastSecond) >= 0) return;
            _lastSecond = tick;
            _seconds++;
            Second();
        }

        private static int _loadedAt = -1000;
        private static readonly Dictionary<int, int> NoShepherd = new Dictionary<int, int>();
        internal static int SchaeferKarenz = 10;   // Sekunden ohne Schäfer, bevor die Herde wild wird

        private static void CalmSaved()
        {
            BuildingStates_Table t = new BuildingStates_Table(V);
            foreach (BuildingVariant.Tag tag in V.Tags)
            {
                uint gid = (uint)(t.Get(tag, VGid0) | (t.Get(tag, VGid0 + 1) << 8) | (t.Get(tag, VGid0 + 2) << 16) | (t.Get(tag, VGid0 + 3) << 24));
                if (gid != 0) _calm.TrySetCalm(t.Get(tag, VHerdLo) | (t.Get(tag, VHerdHi) << 8), true);
            }
        }

        private static short* Raw(int herdId)
        {
            long image = (long)ModuleHandle;
            if (image == 0 || herdId < 0 || herdId > Herds.MaximumHerdId) return null;
            return (short*)(image + TribeRva + (long)herdId * TribeSize);
        }

        private static void Second()
        {
            BuildingStates_Table t = new BuildingStates_Table(V);
            var seen = new HashSet<int>();
            ShepherdUnits.Clear();
            foreach (BuildingVariant.Tag tag in V.Tags)
            {
                GameBuilding* b = BuildingVariant.Ptr(tag.Id, tag.Gid);
                if (b == null) continue;
                int shepherd = ShepherdOf(b);
                if (shepherd != 0) ShepherdUnits.Add(shepherd);
                int herdId = t.Get(tag, VHerdLo) | (t.Get(tag, VHerdHi) << 8);
                uint herdGid = (uint)(t.Get(tag, VGid0) | (t.Get(tag, VGid0 + 1) << 8) | (t.Get(tag, VGid0 + 2) << 16) | (t.Get(tag, VGid0 + 3) << 24));
                bool assigned = herdGid != 0;
                bool alive = assigned && Herds.TryGet(herdId, out HerdInfo info) && info.GlobalId == herdGid && info.AnimalCount > 0;

                if (shepherd == 0)
                {
                    // 0.19.1 (Lauf kiwolle3): die KI zieht ihren Arbeiter kurz ab → Herde nicht sofort verwildern lassen.
                    int missing = NoShepherd.TryGetValue(tag.Id, out int m) ? m + 1 : 1;
                    NoShepherd[tag.Id] = missing;
                    if (assigned && missing < SchaeferKarenz)
                    {
                        if (Herds_.ContainsKey(herdId)) seen.Add(herdId);
                        _calm.TrySetCalm(herdId, true);
                        continue;
                    }
                    if (assigned) { Release(herdId, b->r_TilePositionXBegin, b->r_TilePositionYBegin, "kein Schäfer seit " + missing + " s"); t.SetHerd(tag, 0, 0); }
                    continue;
                }
                NoShepherd.Remove(tag.Id);
                if (!alive && assigned && _seconds - _loadedAt < 3) { _calm.TrySetCalm(herdId, true); continue; }   // Herdendaten nach dem Laden noch nicht bereit (Lauf schafladen7)
                if (!alive)
                {
                    if (assigned) { Herds_.Remove(herdId); t.SetHerd(tag, 0, 0); t.Set(tag, VRespawn, (byte)Math.Min(255, NeuSekunden)); }
                    int wait = t.Get(tag, VRespawn);
                    if (wait > 0) { t.Set(tag, VRespawn, (byte)(wait - 1)); continue; }
                    var pasture = Pasture(b);
                    if (pasture.Any.Count == 0) continue;
                    (int X, int Y) spot = Nearest(pasture.Rich.Count > 0 ? pasture.Rich : pasture.Any, b);
                    if (!Herds.TrySpawn(HerdKind.Goat, spot.X, spot.Y, StartTiere, out int newId, out string why))
                    { Plugin.Log.LogWarning($"Schäferei {tag.Id}: Herde nicht erzeugt ({why})."); continue; }
                    if (!Herds.TryGet(newId, out HerdInfo ni)) continue;
                    t.SetHerd(tag, newId, ni.GlobalId);
                    herdId = newId; herdGid = ni.GlobalId;
                    Spawned++;
                    Plugin.Log.LogInfo($"Schäferei {tag.Id} (Spieler {tag.Owner}): neue Herde {newId} mit {ni.AnimalCount} Ziegen bei {spot.X},{spot.Y}.");
                    Herds_[herdId] = new Herd { HerdId = herdId, HerdGid = herdGid, HutId = tag.Id, HutGid = tag.Gid, Owner = tag.Owner, Rich = pasture.Rich, Any = pasture.Any };
                }
                if (!Herds_.TryGetValue(herdId, out Herd h))
                {
                    var pasture = Pasture(b);
                    h = Herds_[herdId] = new Herd { HerdId = herdId, HerdGid = herdGid, HutId = tag.Id, HutGid = tag.Gid, Owner = tag.Owner, Rich = pasture.Rich, Any = pasture.Any };
                }
                if (_seconds % 60 == 0) { var p = Pasture(b); h.Rich = p.Rich; h.Any = p.Any; }
                h.Shepherd = shepherd;
                _calm.TrySetCalm(herdId, true);
                seen.Add(herdId);
                if (_seconds % Math.Max(1, MitgehSekunden) == 0) FollowHerd(h);
            }
            // Herden ohne lebende Schäferei → wild
            var gone = new List<int>();
            foreach (var kv in Herds_) if (!seen.Contains(kv.Key)) gone.Add(kv.Key);
            foreach (int id in gone) Release(id, -1, -1, "Schäferei weg");
            var parts = new List<string>();
            foreach (Herd h in Herds_.Values)
                parts.Add($"{h.HutId}(P{h.Owner}):Herde {h.HerdId} {(Herds.TryGet(h.HerdId, out HerdInfo i) ? i.AnimalCount : 0)}/{Deckel} Weide {h.Rich.Count}+{h.Any.Count - h.Rich.Count}");
            State = string.Join(" ", parts);
        }

        private static void Release(int herdId, int hx, int hy, string why)
        {
            Herd h;
            Herds_.TryGetValue(herdId, out h);
            Herds_.Remove(herdId);
            _calm.TrySetCalm(herdId, false);
            int x = hx >= 0 ? hx : h?.Any.Count > 0 ? h.Any[0].X : 0, y = hy >= 0 ? hy : h?.Any.Count > 0 ? h.Any[0].Y : 0;
            if (Herds.TryGet(herdId, out HerdInfo info) && GameUnitManagerAPI.Instance.TryGetUnitById(info.LeaderUnitId, out GameUnit* u) && u != null)
            {
                int dx = u->r_CurrentTilePositionX - x, dy = u->r_CurrentTilePositionY - y;
                int len = Math.Max(1, Math.Max(Math.Abs(dx), Math.Abs(dy)));
                Fleeing[herdId] = (u->r_CurrentTilePositionX + dx * 20 / len, u->r_CurrentTilePositionY + dy * 20 / len);
            }
            Released++;
            Plugin.Log.LogInfo($"Schäferei: Herde {herdId} wird wild ({why}).");
        }

        private static int ShepherdOf(GameBuilding* b)
        {
            int w = b->r_WorkerId_1;
            if (w == 0) return 0;
            if (!GameUnitManagerAPI.Instance.TryGetUnitById(w, out GameUnit* u) || u == null || u->r_AliveState != AliveState.IsAlive) return 0;
            return w;
        }

        private static void FollowHerd(Herd h)
        {
            if (h.Shepherd == 0 || !Herds.TryGet(h.HerdId, out HerdInfo info)) return;
            if (!GameUnitManagerAPI.Instance.TryGetUnitById(info.LeaderUnitId, out GameUnit* leader) || leader == null) return;
            if (!GameUnitManagerAPI.Instance.TryGetUnitById(h.Shepherd, out GameUnit* s) || s == null) return;
            int lx = leader->r_CurrentTilePositionX, ly = leader->r_CurrentTilePositionY;
            if (Math.Max(Math.Abs(s->r_CurrentTilePositionX - lx), Math.Abs(s->r_CurrentTilePositionY - ly)) <= 3) return;
            GameUnitManagerAPI.Instance.MoveToTile(h.Shepherd, lx + 2, ly + 1);
            Moves++;
        }

        // ---- Weide
        private static (List<(int X, int Y)> Rich, List<(int X, int Y)> Any) Pasture(GameBuilding* b)
        {
            var t = GameTileManagerAPI.Instance;
            var rich = new List<(int, int)>(); var any = new List<(int, int)>();
            int cx = b->r_TilePositionXBegin + 1, cy = b->r_TilePositionYBegin + 1;
            for (int y = cy - WeideRadius; y <= cy + WeideRadius; y++)
                for (int x = cx - WeideRadius; x <= cx + WeideRadius; x++)
                {
                    if (!t.IsTileInsideMapBounds(x, y)) continue;
                    int id = t.GetTileId(x, y);
                    TileType typ = t.GetTileType(id);
                    if ((typ & AnyGrass) == 0 || (t.GetTilePropertyFlag(id) & Blocked) != 0) continue;
                    any.Add((x, y));
                    if ((typ & RichGrass) != 0) rich.Add((x, y));
                }
            return (rich, any);
        }

        private static (int X, int Y) Nearest(List<(int X, int Y)> tiles, GameBuilding* b)
        {
            int cx = b->r_TilePositionXBegin + 1, cy = b->r_TilePositionYBegin + 1, best = int.MaxValue;
            (int X, int Y) r = tiles[0];
            foreach (var p in tiles)
            {
                int d = Math.Max(Math.Abs(p.X - cx), Math.Abs(p.Y - cy));
                if (d >= 3 && d < best) { best = d; r = p; }
            }
            return r;
        }

        // ---- Routen (Simulation)
        private static void OnRoute(HerdRoute route)
        {
            int id = route.Herd.HerdId;
            if (Fleeing.TryGetValue(id, out var away)) { route.ReplaceWithSingleWaypoint(away.X, away.Y); Fleeing.Remove(id); return; }
            if (!Herds_.TryGetValue(id, out Herd h) || h.Any.Count == 0) return;
            var near = new List<(int X, int Y)>();
            foreach (var g in h.Rich) if (Math.Max(Math.Abs(g.X - route.LeaderTileX), Math.Abs(g.Y - route.LeaderTileY)) <= 6) near.Add(g);
            if (near.Count == 0) foreach (var g in h.Any) if (Math.Max(Math.Abs(g.X - route.LeaderTileX), Math.Abs(g.Y - route.LeaderTileY)) <= 6) near.Add(g);
            if (near.Count == 0) near = h.Rich.Count > 0 ? h.Rich : h.Any;
            h.Rotate = unchecked(h.Rotate * 31 + 7919) & 0x7FFFFFFF;
            var pick = near[h.Rotate % near.Count];
            route.ReplaceWithSingleWaypoint(pick.X, pick.Y);
            RoutesSet++;
        }

        // ---- Jäger (Simulation): Schäfer jagt nie; Stufe 4: fremde Jäger nie, eigene nur über dem Stamm.
        private static HunterTargetDecision OnHunterTarget(in HunterTargetCandidate c)
        {
            if (ShepherdUnits.Contains(c.HunterUnitId)) { if (c.IsSimulationQuery) { HunterRefused++; RefusedShepherd++; } return HunterTargetDecision.Refuse; }
            if (!JagdRegel) return HunterTargetDecision.Default;
            if (!GameUnitManagerAPI.Instance.TryGetUnitById(c.CandidateUnitId, out GameUnit* prey) || prey == null) return HunterTargetDecision.Default;
            if (!Herds_.TryGetValue(prey->r_TribeId, out Herd h)) return HunterTargetDecision.Default;
            int hunterOwner = GameUnitManagerAPI.Instance.TryGetUnitById(c.HunterUnitId, out GameUnit* hu) && hu != null ? hu->r_ControllableForPlayerId : 0;
            int count = Herds.TryGet(h.HerdId, out HerdInfo info) ? info.AnimalCount : 0;
            if (hunterOwner != h.Owner || count <= Stamm)
            {
                if (c.IsSimulationQuery) { HunterRefused++; if (hunterOwner != h.Owner) RefusedForeign++; else RefusedStamm++; }
                return HunterTargetDecision.Refuse;
            }
            if (c.IsSimulationQuery) AllowedOwn++;
            return HunterTargetDecision.Default;
        }

        /// <summary>Herde einer Schäferei (für Weber/Abnahme), Simulationsthread.</summary>
        internal static bool TryHerdOf(int hutId, out int herdId)
        {
            foreach (Herd h in Herds_.Values) if (h.HutId == hutId) { herdId = h.HerdId; return true; }
            herdId = -1; return false;
        }

        /// <summary>Alle zugeordneten Herden (HerdId, Besitzer, Schäferei), Simulationsthread.</summary>
        internal static List<(int HerdId, int Owner, int HutId)> ManagedHerds()
        {
            var r = new List<(int, int, int)>();
            foreach (Herd h in Herds_.Values) r.Add((h.HerdId, h.Owner, h.HutId));
            r.Sort((a, b) => a.Item1.CompareTo(b.Item1));
            return r;
        }

        // Kleine Hilfe für die Tabellenwerte.
        private readonly struct BuildingStates_Table
        {
            private readonly BuildingVariant _v;
            public BuildingStates_Table(BuildingVariant v) { _v = v; }
            public int Get(BuildingVariant.Tag t, int value) => _v.Table.GetValue(t.Id, t.Gid, value);
            public void Set(BuildingVariant.Tag t, int value, byte v) => _v.Table.TrySetFromSimulation(t.Id, t.Gid, value, v);
            public void SetHerd(BuildingVariant.Tag t, int herdId, uint gid)
            {
                Set(t, VHerdLo, (byte)(herdId & 0xFF)); Set(t, VHerdHi, (byte)((herdId >> 8) & 0xFF));
                for (int i = 0; i < 4; i++) Set(t, VGid0 + i, (byte)((gid >> (8 * i)) & 0xFF));
            }
        }
    }
}
