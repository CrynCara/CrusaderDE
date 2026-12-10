// Honey visible in the granary, on its own food place (1.1.0, xCara 08.12.2026: "dem Honig einen Speiseplatz einbauen";
// drawing variant 2, not as wide as the apples).
//
// How the game shows granary food (CrusaderDE.dll 0xB23F0, granary building tick, every tick): it clears the 16 place codes
// of the granary record and refills them greedily: the food with the largest remaining amount (ties: bread, cheese, meat,
// fruit) takes the next place, at most 32 bread / 16 cheese / 16 meat / 8 apples per place; code = bread n, cheese 0xA0+n,
// meat 0xB0+n, apples 0x98+n (frames of sprite file 28, anim_goods). Each place is one BuildingAnim draw (object id =
// place·4000 + building id, anim layer = place) on a 4×4 grid of tilemap cells next to the granary origin (place 1 =
// origin, 2 = one cell up in tilemap Y, … 5 = one cell left in tilemap X …); sprite pivots are foot points.
//
// Honey is a virtual granary good (APIShared NativeStorage): the game reserves its capacity but has no place for it. Here the
// same greedy distribution is run with honey as a fifth food (after apples on ties, 16 honey per place, 8 stages), so honey
// takes real places in the order of the game and the native foods move on by as many places:
//  - a place the game draws itself gets the sprite of the combined layout (native food frame or honey stage),
//  - places the game does not draw (it needs fewer without honey) get own SpriteRenderers at the measured place position
//    (x = (X−Y)/2, y = (X+Y)/4 + cy, z = (X+Y)/4 + cz, sortingOrder = cs − 49·(X+Y) + (place−1); cy/cz/cs from the first
//    native food draw seen, constants from the measurement 261208 until then),
//  - without honey everything goes back to the game's own sprites.
// Display only, Unity thread, no simulation state is written (the native place codes stay as the game computed them).
// The amounts come from the granary record (GameBuilding + 0x120 + good·4, bread 10 … apples 13); the first granary seen is
// checked against the game's own place codes (GameBuilding + 0x38.., log line "place codes match"); on a mismatch the
// feature switches itself off instead of drawing wrong places.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using APIShared;
using APIShared.Presentation;
using HarmonyLib;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using UnityEngine;

namespace xCara.HoneyAndCandles
{
    internal static unsafe class HonigKornspeicher
    {
        private const int GoodsFile = 28;           // anim_goods
        private const int Places = 16, PlaceStages = 8;
        internal const int HoneyPerPlace = 16;      // like cheese and meat
        private const int GoodsOffset = 0x120;      // GameBuilding: native goods counters, int per eGoods
        private const int ShowFlagOffset = 0x9E;    // GameBuilding: short, the game shows food places only while != 0
        private static readonly int[] PlaceCodeOffsets =   // GameBuilding: the game's 16 place codes (int)
            { 0x38, 0x3C, 0x40, 0x44, 0x5C, 0x60, 0x64, 0x68, 0x6C, 0x70, 0x74, 0x78, 0x7C, 0x80, 0x84, 0x88 };

        private static readonly AccessTools.FieldRef<GameMap, Dictionary<int, BuildingAnim>> Anims =
            AccessTools.FieldRefAccess<GameMap, Dictionary<int, BuildingAnim>>("buildingAnims");

        private static Sprite[] _stages;            // index 1..8
        private static Material _plainMaterial;     // material of a fresh SpriteRenderer (honey on a native renderer)
        private static float _cy = 1.03f, _cz = 200.88f;
        private static int _cs = 9368;
        private static bool _calibrated, _registered, _checked;
        private static float _next;

        private sealed class Granary
        {
            public int Id, Honey, Ox, Oy;
            public readonly int[] Codes = new int[Places];          // combined layout: >0 native frame, <0 honey stage, 0 empty
            public readonly SpriteRenderer[] Own = new SpriteRenderer[Places + 1];
            public readonly HashSet<int> Swapped = new HashSet<int>();   // places whose native renderer shows our layout
        }
        private static readonly Dictionary<int, Granary> Shown = new Dictionary<int, Granary>();
        private static GameObject _root;

        internal static long Updates;
        internal static volatile string Status = "";

        /// <summary>Awake: loads the 8 stage images; the GUI-check hook follows in <see cref="RegisterPoll"/>.</summary>
        internal static void Load(string pluginDll)
        {
            try
            {
                string folder = Path.Combine(Path.GetDirectoryName(pluginDll) ?? "", "Grafik", "Kornspeicher_Honig");
                var pivots = ReadPivots(Path.Combine(folder, "pivots.json"));
                var stages = new Sprite[PlaceStages + 1];
                for (int n = 1; n <= PlaceStages; n++)
                {
                    string png = Path.Combine(folder, "honig_" + n + ".png");
                    if (!File.Exists(png)) { Plugin.Log.LogWarning("Honey in the granary: missing " + png + " – honey stays invisible."); return; }
                    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = "xCara_honey_granary_" + n, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
                    if (!ImageConversion.LoadImage(tex, File.ReadAllBytes(png))) { Plugin.Log.LogWarning("Honey in the granary: unreadable " + png); return; }
                    Vector2 pivot = pivots.TryGetValue("honig_" + n, out Vector2 p) ? p : new Vector2(0.5f, 3f / tex.height);
                    Sprite s = Sprite.Create(tex, new UnityEngine.Rect(0, 0, tex.width, tex.height), pivot, 64f, 0, SpriteMeshType.FullRect);
                    s.name = "xCara honey granary " + n;
                    s.hideFlags = HideFlags.HideAndDontSave;
                    stages[n] = s;
                }
                _stages = stages;
                Plugin.Log.LogInfo("Honey in the granary: 8 stages loaded (own food place, " + HoneyPerPlace + " honey per place).");
            }
            catch (Exception e) { Plugin.Log.LogError("Honey in the granary: loading failed – honey stays invisible: " + e); }
        }

        /// <summary>APIShared ready (Unity): GUI checks (layout update) and the BuildingAnim observer (keeps native places on
        /// the combined layout, calibration).</summary>
        internal static void RegisterPoll()
        {
            if (_stages == null || _registered) return;
            _registered = true;
            if (!PresentationEvents.TryRegister(PresentationOperation.GuiChecks, Plugin.Guid, "honey-granary-art", null, _ => Poll(), out string reason))
                Plugin.Log.LogWarning("Honey in the granary: not hooked to the GUI checks (" + reason + ").");
            if (!PaintEvents.TryRegisterLayer(PaintLayer.BuildingAnim, Plugin.Guid, "honey-granary-places", OnFoodDraw, out string r2, 0, new[] { GoodsFile }))
                Plugin.Log.LogWarning("Honey in the granary: food draws not observed (" + r2 + "); places are corrected every 0.25 s only.");
        }

        // ---- Layout ---------------------------------------------------------------------------------------------------

        /// <summary>The game's greedy place distribution (0xB23F0), with honey as a fifth food when honey > 0.
        /// Returns the number of places used.</summary>
        internal static int Plan(int bread, int cheese, int meat, int fruit, int honey, int[] codes)
        {
            Array.Clear(codes, 0, codes.Length);
            int n = 0;
            while (n < Places)
            {
                int kind = bread > 0 ? 1 : 0, v = bread > 0 ? bread : 0;
                if (v < cheese) { kind = 2; v = cheese; }
                if (v < meat) { kind = 3; v = meat; }
                if (v < fruit) { kind = 4; v = fruit; }
                if (v < honey) { kind = 5; v = honey; }
                if (kind == 0) break;
                int take;
                switch (kind)
                {
                    case 1: take = Math.Min(v, 32); bread -= take; codes[n] = take; break;
                    case 2: take = Math.Min(v, 16); cheese -= take; codes[n] = 0xA0 + take; break;
                    case 3: take = Math.Min(v, 16); meat -= take; codes[n] = 0xB0 + take; break;
                    case 4: take = Math.Min(v, 8); fruit -= take; codes[n] = 0x98 + take; break;
                    default:
                        take = Math.Min(v, HoneyPerPlace); honey -= take;
                        codes[n] = -Math.Max(1, Math.Min(PlaceStages, (take * PlaceStages + HoneyPerPlace - 1) / HoneyPerPlace));
                        break;
                }
                n++;
            }
            return n;
        }

        private static bool TryRecord(int id, out byte* rec)
        {
            rec = null;
            if (!GameBuildingManagerAPI.Instance.TryGetBuildingById(id, out GameBuilding* b) || b == null) return false;
            if (b->r_BuildingType != eStructs.STRUCT_GRANARY || b->r_AliveState != AliveState.IsAlive) return false;
            rec = (byte*)b;
            return true;
        }

        private static int Good(byte* rec, eGoods g) => *(int*)(rec + GoodsOffset + 4 * (int)g);

        // Combined layout of one granary; false when the game shows no food places on it right now.
        private static bool Compute(Granary g, byte* rec)
        {
            if (*(short*)(rec + ShowFlagOffset) == 0) { Array.Clear(g.Codes, 0, Places); return false; }
            Plan(Good(rec, eGoods.STORED_FOOD_BREAD), Good(rec, eGoods.STORED_FOOD_CHEESE), Good(rec, eGoods.STORED_FOOD_MEAT),
                 Good(rec, eGoods.STORED_FOOD_FRUIT), g.Honey, g.Codes);
            return true;
        }

        // Once per session: our reading of the record must reproduce the game's own place codes.
        private static bool CheckOnce(byte* rec, int id)
        {
            if (_checked) return true;
            if (*(short*)(rec + ShowFlagOffset) == 0) return true;   // nothing to compare yet
            var mine = new int[Places];
            int bread = Good(rec, eGoods.STORED_FOOD_BREAD), cheese = Good(rec, eGoods.STORED_FOOD_CHEESE),
                meat = Good(rec, eGoods.STORED_FOOD_MEAT), fruit = Good(rec, eGoods.STORED_FOOD_FRUIT);
            if (bread + cheese + meat + fruit <= 0) return true;
            Plan(bread, cheese, meat, fruit, 0, mine);
            var sb = new System.Text.StringBuilder();
            bool same = true;
            for (int i = 0; i < Places; i++)
            {
                int native = *(int*)(rec + PlaceCodeOffsets[i]);
                if (native != mine[i]) same = false;
                sb.Append(native.ToString("X")).Append(native == mine[i] ? " " : "≠" + mine[i].ToString("X") + " ");
            }
            _checked = true;
            Plugin.Log.LogInfo("Honey in the granary: granary " + id + " (bread " + bread + ", cheese " + cheese + ", meat " + meat +
                ", apples " + fruit + ") place codes " + (same ? "match" : "DIFFER") + ": " + sb.ToString().Trim());
            return same;
        }

        // ---- Presentation ---------------------------------------------------------------------------------------------

        private static void OnFoodDraw(ref LayerPaint p)
        {
            if (_stages == null || p.File != GoodsFile || p.AnimLayer < 1 || p.AnimLayer > Places) return;
            try
            {
                if (!_calibrated) Calibrate(ref p);
                int id = p.ObjectId - p.AnimLayer * 4000;
                if (!Shown.TryGetValue(id, out Granary g) || p.Visual == null) return;
                if (!TryRecord(id, out byte* rec)) return;
                Compute(g, rec);   // the game may just have changed the amounts
                if (p.IsClaimed && p.ClaimedBy != Plugin.Guid) return;
                ApplyNative(g, p.AnimLayer, p.Visual as BuildingAnim);
            }
            catch (Exception e) { Fail(e); }
        }

        private static void Calibrate(ref LayerPaint p)
        {
            Renderer r = p.Renderer;
            if (r == null) return;
            Vector3 pos = r.transform.position;
            int sum = p.X + p.Y;
            if (Math.Abs(pos.x - (p.X - p.Y) / 2f) > 0.6f) return;   // not the expected projection
            _cy = pos.y - sum / 4f; _cz = pos.z - sum / 4f;
            _cs = r.sortingOrder + 49 * sum - (p.AnimLayer - 1);
            _calibrated = true;
            Plugin.Log.LogInfo($"Honey in the granary: calibrated from a food draw (cy {_cy:F2}, cz {_cz:F2}, sort {_cs}).");
        }

        private static void Poll()
        {
            if (_stages == null || Time.realtimeSinceStartup < _next) return;
            _next = Time.realtimeSinceStartup + 0.25f;
            try
            {
                GameMap map = GameMap.instance;
                HoneyDiagnostics.HoneySnapshot snap = HoneyDiagnostics.Current;
                if (map == null || snap == null || !Honig.IsActive) { Clear(); return; }
                Dictionary<int, BuildingAnim> anims = Anims(map);
                var alive = new HashSet<int>();
                var sb = new System.Text.StringBuilder();
                foreach (HoneyDiagnostics.GranaryHoney gh in snap.Granaries)
                {
                    if (gh.Honey <= 0 || !TryRecord(gh.BuildingId, out byte* rec)) continue;
                    if (((GameBuilding*)rec)->r_GlobalId != gh.GlobalId) continue;
                    if (!CheckOnce(rec, gh.BuildingId)) { Switch("the game's place codes differ from the reading of the granary record"); return; }
                    if (!Shown.TryGetValue(gh.BuildingId, out Granary g)) Shown[gh.BuildingId] = g = new Granary { Id = gh.BuildingId };
                    alive.Add(g.Id);
                    g.Honey = gh.Honey;
                    var b = (GameBuilding*)rec;
                    map.mapGameTileToTilemapCoord(b->r_TilePositionXBegin, b->r_TilePositionYBegin, out g.Ox, out g.Oy);
                    Compute(g, rec);
                    Apply(g, anims);
                    sb.Append(g.Id).Append(':').Append(g.Honey).Append('[').Append(Describe(g)).Append("] ");
                }
                foreach (int id in new List<int>(Shown.Keys)) if (!alive.Contains(id)) Remove(Shown[id], anims);
                Status = sb.ToString().Trim();
                Updates++;
            }
            catch (Exception e) { Fail(e); }
        }

        // All 16 places of one granary: native renderers where the game draws, own renderers elsewhere.
        private static void Apply(Granary g, Dictionary<int, BuildingAnim> anims)
        {
            for (int place = 1; place <= Places; place++)
            {
                BuildingAnim native = anims != null && anims.TryGetValue(place * 4000 + g.Id, out BuildingAnim a) && a?.sprRenderer != null ? a : null;
                if (native != null)
                {
                    Hide(g.Own[place]);
                    ApplyNative(g, place, native);
                    continue;
                }
                g.Swapped.Remove(place);
                int code = g.Codes[place - 1];
                if (code == 0) { Hide(g.Own[place]); continue; }
                SpriteRenderer r = g.Own[place];
                if (r == null) g.Own[place] = r = Create(g.Id, place);
                int col = (place - 1) / 4, row = (place - 1) % 4;
                int x = g.Ox - col, y = g.Oy - row, sum = x + y;
                r.transform.position = new Vector3((x - y) / 2f, sum / 4f + _cy, sum / 4f + _cz);
                r.sortingOrder = _cs - 49 * sum + (place - 1);
                SetSprite(r, code);
                r.enabled = true;
            }
        }

        // A place the game draws: show the combined layout's content on the game's renderer.
        private static void ApplyNative(Granary g, int place, BuildingAnim native)
        {
            SpriteRenderer r = native?.sprRenderer;
            if (r == null) return;
            int code = g.Codes[place - 1];
            if (code == 0 || code == native.state)
            {
                // The game's own frame is right (code 0 cannot happen: the combined layout uses at least the game's places).
                if (g.Swapped.Remove(place)) SpriteMapping.SetBodySprite(r, native.type, native.state, native.colour, false, 0, native.transparency);
                return;
            }
            SetSprite(r, code, native);
            g.Swapped.Add(place);
        }

        // code > 0: frame of anim_goods (with the game's material); code < 0: honey stage (plain sprite material).
        private static void SetSprite(SpriteRenderer r, int code, BuildingAnim native = null)
        {
            if (code > 0)
            {
                Sprite want = SpriteMapping.getBodyImage(GoodsFile, code);
                if (r.sprite != want || (_plainMaterial != null && r.sharedMaterial == _plainMaterial))
                    SpriteMapping.SetBodySprite(r, GoodsFile, code, native?.colour ?? 0, false, 0, native?.transparency ?? 0);
                return;
            }
            Sprite honey = _stages[-code];
            if (r.sprite != honey) r.sprite = honey;
            Material plain = PlainMaterial();
            if (plain != null && r.sharedMaterial != plain) { r.sharedMaterial = plain; r.color = Color.white; }
        }

        // The default material of a fresh SpriteRenderer (what the own renderers of 1.0.0 drew with).
        private static Material PlainMaterial()
        {
            if (_plainMaterial != null) return _plainMaterial;
            var probe = new GameObject("xCara honey material probe");
            try { _plainMaterial = probe.AddComponent<SpriteRenderer>().sharedMaterial; }
            finally { UnityEngine.Object.Destroy(probe); }
            return _plainMaterial;
        }

        private static string Describe(Granary g)
        {
            var sb = new System.Text.StringBuilder();
            foreach (int c in g.Codes) { if (c == 0) break; sb.Append(c < 0 ? "H" + (-c) : c.ToString("X")).Append(' '); }
            return sb.ToString().Trim();
        }

        private static SpriteRenderer Create(int id, int place)
        {
            if (_root == null) { _root = new GameObject("xCara honey in granaries"); UnityEngine.Object.DontDestroyOnLoad(_root); }
            var go = new GameObject("granary " + id + "/" + place);
            go.transform.SetParent(_root.transform, false);
            var r = go.AddComponent<SpriteRenderer>();
            r.sortingLayerName = "Default";
            return r;
        }

        private static void Hide(SpriteRenderer r) { if (r != null && r.enabled) r.enabled = false; }

        // Honey gone or granary gone: native renderers back to the game's own frame, own renderers destroyed.
        private static void Remove(Granary g, Dictionary<int, BuildingAnim> anims)
        {
            foreach (int place in g.Swapped)
                if (anims != null && anims.TryGetValue(place * 4000 + g.Id, out BuildingAnim a) && a?.sprRenderer != null)
                    SpriteMapping.SetBodySprite(a.sprRenderer, a.type, a.state, a.colour, false, 0, a.transparency);
            g.Swapped.Clear();
            foreach (SpriteRenderer r in g.Own) if (r != null) UnityEngine.Object.Destroy(r.gameObject);
            Shown.Remove(g.Id);
        }

        private static void Clear()
        {
            if (Shown.Count == 0) return;
            GameMap map = GameMap.instance;
            Dictionary<int, BuildingAnim> anims = map != null ? Anims(map) : null;
            foreach (Granary g in new List<Granary>(Shown.Values)) Remove(g, anims);
        }

        private static void Fail(Exception e) => Switch("exception: " + e);

        private static void Switch(string why)
        {
            try { Clear(); } catch { }
            _stages = null;   // switch off, the game keeps running
            Plugin.Log.LogError("Honey in the granary: switched off (" + why + ").");
        }

        // pivots.json of the drawing: { "pivots": { "honig_1": [0.5, 0.13], … } }
        private static Dictionary<string, Vector2> ReadPivots(string path)
        {
            var result = new Dictionary<string, Vector2>();
            if (!File.Exists(path)) return result;
            foreach (Match m in Regex.Matches(File.ReadAllText(path), "\"(honig_\\d+)\"\\s*:\\s*\\[\\s*([-0-9.eE]+)\\s*,\\s*([-0-9.eE]+)\\s*\\]"))
                result[m.Groups[1].Value] = new Vector2(float.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), float.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture));
            return result;
        }
    }
}
