// Own AIV mappers for building variants (xCara Core): an AI castle plan entry with an unused mapper builds the template
// building, which the variant takes over at once (BuildingVariant.PendingPlayer). Registered by the mods in Awake, installed by
// Core once CrusaderDE.dll is loaded and every mod has started:
//   173 (MAPPER_UNUSED_16) → inn (type 22, 5×5)          = bazaar (Core)
//   174 (MAPPER_UNUSED_17) → hunter's hut (type 7, 3×3)  = sheepfold (Sheep & Cloth)
//   188 (MAPPER_UNUSED_27) → tanner (type 16, 4×4)       = weaver (Sheep & Cloth)
// Per mapper three bytes like the template mapper: mapper→case 0xC7B98+(m−0x1C), size game 0x6A250+(m−0x2C), size editor
// 0x899D4+(m−0x2C). The rotation stays 0xF like the templates. Detection: SE OnBuildStructure Pre remembers the player, the
// variant takes the building that appears in the same native call. Group "xCara.AivMappers", all or nothing; CrusaderDE.dll FBCB9319….
using System;
using System.Collections.Generic;
using APIShared.NativeSites;
using R3;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Buildings;

namespace xCara.Core
{
    public static class AivMappers
    {
        public const string SiteGroupName = "xCara.AivMappers";
        private const int TypeTable = 0xC7B98, SizeGame = 0x6A250, SizeEditor = 0x899D4;
        private static readonly List<(int Mapper, int Template, string Name)> Map = new List<(int, int, string)>();

        private static volatile bool _installed;
        public static bool IsInstalled => _installed;
        private static IDisposable _sub;
        [ThreadStatic] private static int _pendingMapper, _pendingPlayer;
        public static long Builds;
        public static string Summary { get; private set; } = "";

        /// <summary>Awake: an unused mapper builds the template building for a variant. Returns the "pending player" function
        /// to put into BuildingVariant.PendingPlayer.</summary>
        public static Func<int> Register(int mapper, int templateMapper, string name)
        {
            lock (Map) { Map.RemoveAll(m => m.Mapper == mapper); Map.Add((mapper, templateMapper, name)); }
            return () => PendingFor(mapper);
        }

        public static bool IsRegistered(int mapper) { lock (Map) return Map.Exists(m => m.Mapper == mapper); }

        public static int PendingFor(int mapper) => _pendingMapper == mapper ? _pendingPlayer : 0;

        internal static bool TryInstall(IntPtr module, out string summary, out string refusal)
        {
            summary = null; refusal = null;
            (int Mapper, int Template, string Name)[] map;
            lock (Map) map = Map.ToArray();
            if (map.Length == 0) { summary = "no mapper registered."; return true; }
            if (!NativePatches.ImageVerified) { refusal = "DLL hash not verified."; return false; }
            long image = module.ToInt64();
            var sites = new List<(int Rva, byte Original, byte Patched)>();
            foreach (var m in map)
                foreach (var (table, bias) in new[] { (TypeTable, 0x1C), (SizeGame, 0x2C), (SizeEditor, 0x2C) })
                {
                    int rva = table + m.Mapper - bias;
                    byte live = NativePatches.Read(image + rva, 1)[0];
                    byte want = NativePatches.Read(image + table + m.Template - bias, 1)[0];
                    byte expect = table == TypeTable ? (byte)0x5D : (byte)0x0E;
                    if (live != expect) { refusal = $"mapper {m.Mapper} @0x{rva:X}: expected {expect:X2}, found {live:X2}."; return false; }
                    sites.Add((rva, live, want));
                }
            var spans = new List<NativeSiteSpan>();
            foreach (var s in sites) spans.Add(new NativeSiteSpan(s.Rva, 1, NativeSiteMode.Exclusive, NativePatches.Sha256Hex(new[] { s.Original })));
            NativeSiteRegistrationResult claim = NativeSiteRegistry.Register(CorePlugin.Guid, SiteGroupName, spans);
            if (!claim.Succeeded) { refusal = $"NativeSiteRegistry refused ({claim.Status}): {claim.Reason}"; return false; }
            var written = new List<(int, byte)>();
            try
            {
                foreach (var s in sites) { NativePatches.Write(image + s.Rva, new[] { s.Patched }); written.Add((s.Rva, s.Original)); }
                _sub = BuildingR3EventHooks.OnBuildStructure.Observable.Subscribe(OnBuild);
            }
            catch (Exception e)
            {
                for (int i = written.Count - 1; i >= 0; i--) try { NativePatches.Write(image + written[i].Item1, new[] { written[i].Item2 }); } catch { }
                NativeSiteRegistry.Unregister(CorePlugin.Guid, SiteGroupName);
                refusal = "failed, original bytes restored: " + e.Message;
                return false;
            }
            _installed = true;
            var parts = new List<string>();
            foreach (var m in map) parts.Add($"{m.Mapper} → {m.Name} (template mapper {m.Template})");
            summary = Summary = string.Join(", ", parts) + "; group '" + SiteGroupName + "'.";
            return true;
        }

        private static void OnBuild(BuildStructureEventArgs e)
        {
            if (e == null) return;
            int m = (int)e.Mappers;
            if (!IsRegistered(m)) return;
            if (e.Phase == EventHookPhase.Pre) { _pendingMapper = m; _pendingPlayer = e.PlayerId; Builds++; }
            else if (e.Phase == EventHookPhase.Post) { _pendingMapper = 0; _pendingPlayer = 0; }
        }
    }
}
