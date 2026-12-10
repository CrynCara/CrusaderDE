// Own values in the AI farm list (xCara Core), from BienenstockDE 0.11–0.21 (research 261205_Recherche_KI_Farm_Bienenstock.md).
//
// The AIC farm list (farm_types1..8) holds building types (30 wheat, 31 hops, 32 apple, 33 dairy). Mods register further values
// with the mapper the AI shall place: 102 → 323 (beehive, Honey & Candles), 7 → 174 (sheepfold, Sheep & Cloth). Audited only for
// CrusaderDE.dll SHA-256 FBCB9319…2831E2; NativePatches.ImageVerified is required.
//
// Native sites (group "xCara.AiFarmList", all or nothing), written by Core once every mod has started and the DLL is loaded:
//   0x576A7/49  FUN_1800575b0 (free AI farm placement): type → mapper, generated from the registered values (at most two):
//               per value "cmp r8d,v / jne / mov r11d,mapper / jmp end", then 30..33 → 70..73 as before, else the old value.
//   0x572A4/6·n stubs "mov eax,mapper; ret" in the CC gap 0x572A1..0x572AF for values whose cost lookup (jump table of
//               FUN_1800c73d0, only used by the cost check FUN_180050d80) returns 0 (entry 0x000C7607). 102: slot 0xC77A0.
//   (optional, CountsAsFarm of one value) farm count FUN_1800b81a0 (only caller "farm needed?" → max_farms and
//               people_to_farm_ratio): Vanilla counts 30, 32, 33 (not hops 31); additionally the value:
//   0xB81C2/5   mask mov ebx,0xFFFC → 0xD (bits 0, 2, 3 = types 30, 32, 33), with hops 0xF.
//   0xB81D6/18  type check: value → count, else jump into the fill bytes 0xB8213/13.
//   (AI.HopsCountAsFarm, UCP3 "Fix AI hop farm counting") without counted value own group "xCara.HopCount": 0xB81E2/6 → 6× NOP.
// Hang guard: if the AI finds no place, 575b0 sets the wait (player +0x67A, RVA 0x379E74A) to 5 and does NOT advance the list –
// the AI would then only try our value and build no farms any more. The watcher counts per AI player how often the wait jumps to
// 5 while the entry is one of our values; from MaxFailures on it advances the index like FUN_18002ccc0. Deterministic.
using System;
using System.Collections.Generic;
using System.Threading;
using APIShared.NativeSites;

namespace xCara.Core
{
    public static unsafe class AiFarmList
    {
        public const string SiteGroupName = "xCara.AiFarmList", HopSiteGroupName = "xCara.HopCount";

        public sealed class Entry { public int Value, Mapper; public bool CostStub, CountsAsFarm; public string Name; }
        private static readonly List<Entry> Entries = new List<Entry>();

        // ---- Code sites
        public const int MapSiteRva = 0x576A7, MapSiteLength = 49;
        public const int StubCaveRva = 0x572A4, StubLength = 6, MaxEntries = 2;
        public const int JumpTableRva = 0xC7608;            // FUN_1800c73d0: entry of type t at JumpTableRva + 4·t (102 → 0xC77A0)
        public const int CostReturnsZero = 0x000C7607;
        private static readonly byte[] MapSiteOriginal = NativePatches.FromHex(
            "41 83 F8 1E 75 06 44 8D 59 FD EB 25 41 83 F8 1F 75 06 45 8D 58 28 EB 19 41 83 F8 20 75 06 45 8D 58 28 EB 0D " +
            "44 8B 5C 24 50 41 83 F8 21 44 0F 44 D9");
        public const int CountMaskRva = 0xB81C2, CountTestRva = 0xB81D6, CountCaveRva = 0xB8213;
        private static readonly byte[] CountMaskOriginal = NativePatches.FromHex("BB FC FF 00 00");
        private static readonly byte[] CountMaskPatched = NativePatches.FromHex("BB 0D 00 00 00");
        private static readonly byte[] CountMaskPatchedHops = NativePatches.FromHex("BB 0F 00 00 00");   // + bit 1 = hops (31)
        private static readonly byte[] CountTestOriginal = NativePatches.FromHex("0F B7 51 FC 8D 42 E2 66 85 C3 75 18 66 83 FA 1F 74 12");
        private static readonly byte[] CountCaveOriginal = NativePatches.FromHex("CC CC CC CC CC CC CC CC CC CC CC CC CC");
        private static readonly byte[] CountCavePatched = NativePatches.FromHex("83 F8 03 77 E2 0F A3 C3 73 DD EB C9 CC");
        public const int HopSkipRva = 0xB81E2;
        private static readonly byte[] HopSkipOriginal = NativePatches.FromHex("66 83 FA 1F 74 12");     // cmp dx,0x1F; je
        private static readonly byte[] HopSkipPatched = NativePatches.FromHex("90 90 90 90 90 90");

        // ---- Settings (Core config)
        public static bool HopsCount = true;
        public static int MaxFailures = 2;

        public static bool IsInstalled { get; private set; }
        public static bool HopsActive { get; private set; }
        public static bool CountsAsFarm { get; private set; }
        public static string Summary { get; private set; } = "";

        // ---- Data (player p: + p·0x583C)
        private const int PlayerStride = 0x583C;
        private const int AicIdRva = 0x379D0D0;        // AIC id (0 = human)
        private const int FarmIndexRva = 0x379D824;    // index in the farm list (0..7)
        private const int FarmWaitRva = 0x379E74A;     // short, wait of the farm placement (5 after "no place")
        private const int AicArrayRva = 0x404C950;     // AIC records of 0x5E4, id 1 = first
        private const int AicStride = 0x5E4;
        private const int FarmListOffset = 0x2C;       // farm_types1..8
        private const short WaitAfterNoPlace = 5;
        private static long _image;

        // ---- Diagnosis (tests read via reflection)
        public static long Failures, Advanced;
        public static volatile string Last = "";
        private static readonly short[] _prevWait = new short[9];
        private static readonly int[] _fails = new int[9];

        /// <summary>Awake: the AI shall place <paramref name="mapper"/> for farm-list value <paramref name="value"/> (imm8, ≤ 127).
        /// costStub: the cost lookup of the value returns 0 in Vanilla (type without own entry, e.g. 102) → stub with the mapper.
        /// countsAsFarm: the value counts against max_farms like wheat/apple/dairy (at most one value).</summary>
        public static bool Register(int value, int mapper, bool costStub, bool countsAsFarm, string name)
        {
            if (value < 1 || value > 127 || (value >= 30 && value <= 33)) { CorePlugin.Log.LogWarning($"AI farm list: value {value} not allowed."); return false; }
            lock (Entries)
            {
                Entries.RemoveAll(e => e.Value == value);
                if (Entries.Count >= MaxEntries) { CorePlugin.Log.LogWarning($"AI farm list: value {value} refused, at most {MaxEntries} values."); return false; }
                if (countsAsFarm && Entries.Exists(e => e.CountsAsFarm)) { CorePlugin.Log.LogWarning($"AI farm list: only one value can count as farm ({value} does not)."); countsAsFarm = false; }
                Entries.Add(new Entry { Value = value, Mapper = mapper, CostStub = costStub, CountsAsFarm = countsAsFarm, Name = name });
            }
            return true;
        }

        public static Entry[] Registered { get { lock (Entries) { var a = Entries.ToArray(); Array.Sort(a, (x, y) => y.Value.CompareTo(x.Value)); return a; } } }

        /// <summary>The 49 bytes for 0x576A7 for the entries (descending value), padded so the end is 0x576D8.</summary>
        public static byte[] BuildMapSite(Entry[] entries)
        {
            var b = new List<byte>();
            var jumps = new List<int>();
            foreach (Entry e in entries)
            {
                b.AddRange(new byte[] { 0x41, 0x83, 0xF8, (byte)e.Value, 0x75, 0x08, 0x41, 0xBB });
                b.AddRange(BitConverter.GetBytes(e.Mapper));
                jumps.Add(b.Count); b.AddRange(new byte[] { 0xEB, 0x00 });
            }
            b.AddRange(new byte[] { 0x41, 0x8D, 0x40, 0xE2, 0x83, 0xF8, 0x03, 0x77, 0x06, 0x45, 0x8D, 0x58, 0x28 });
            jumps.Add(b.Count); b.AddRange(new byte[] { 0xEB, 0x00 });
            b.AddRange(new byte[] { 0x44, 0x8B, 0x5C, 0x24, 0x50 });
            int pad = MapSiteLength - b.Count;
            if (pad < 0) throw new InvalidOperationException("too many farm-list values for the 49-byte block.");
            if (pad > 2) { b.Add(0xEB); b.Add((byte)(pad - 2)); pad -= 2; }
            for (int i = 0; i < pad; i++) b.Add(0x90);
            foreach (int j in jumps) b[j + 1] = (byte)(MapSiteLength - (j + 2));
            return b.ToArray();
        }

        private static byte[] CountTest(int value) =>
            NativePatches.FromHex("0F B7 51 FC 8D 42 E2 83 F8 " + ((byte)(value - 30)).ToString("X2") + " 74 06 E9 2C 00 00 00 90");

        internal static bool TryInstall(IntPtr module, out string summary, out string refusal)
        {
            summary = null; refusal = null;
            Entry[] entries = Registered;
            if (entries.Length == 0) { summary = "no value registered – AI farm list stays Vanilla."; return true; }
            if (!NativePatches.ImageVerified) { refusal = "DLL hash not verified."; return false; }
            if (module == IntPtr.Zero) { refusal = "CrusaderDE.dll module not available."; return false; }
            long image = module.ToInt64();
            var sites = new List<(string Name, int Rva, byte[] Original, byte[] Patched)>();
            int stub = 0;
            foreach (Entry e in entries)
            {
                if (!e.CostStub) continue;
                int rva = StubCaveRva + stub * StubLength;
                byte[] code = new byte[StubLength];
                code[0] = 0xB8; Array.Copy(BitConverter.GetBytes(e.Mapper), 0, code, 1, 4); code[5] = 0xC3;   // mov eax,mapper; ret
                sites.Add(($"stub {e.Value} (CC gap)", rva, NativePatches.FromHex("CC CC CC CC CC CC"), code));
                stub++;
            }
            sites.Add(("type→mapper (575b0)", MapSiteRva, MapSiteOriginal, BuildMapSite(entries)));
            stub = 0;
            foreach (Entry e in entries)
            {
                if (!e.CostStub) continue;
                sites.Add(($"jump table c73d0[{e.Value}]", JumpTableRva + 4 * e.Value, BitConverter.GetBytes(CostReturnsZero), BitConverter.GetBytes(StubCaveRva + stub * StubLength)));
                stub++;
            }
            Entry counted = Array.Find(entries, e => e.CountsAsFarm);
            if (counted != null)
            {
                // Fill bytes first, then the mask, last the check that jumps there (write order = list order).
                sites.Add(("farm count fill bytes", CountCaveRva, CountCaveOriginal, CountCavePatched));
                sites.Add(("farm count mask", CountMaskRva, CountMaskOriginal, HopsCount ? CountMaskPatchedHops : CountMaskPatched));
                sites.Add(("farm count type check", CountTestRva, CountTestOriginal, CountTest(counted.Value)));
            }
            foreach (var s in sites)
            {
                byte[] live = NativePatches.Read(image + s.Rva, s.Original.Length);
                if (!NativePatches.Equal(live, s.Original))
                { refusal = $"RVA 0x{s.Rva:X} ({s.Name}): bytes differ ({NativePatches.Hex(live)}) – other patch or other build."; return false; }
            }
            var spans = new List<NativeSiteSpan>();
            foreach (var s in sites) spans.Add(new NativeSiteSpan(s.Rva, s.Original.Length, NativeSiteMode.Exclusive, NativePatches.Sha256Hex(s.Original)));
            NativeSiteRegistrationResult claim = NativeSiteRegistry.Register(CorePlugin.Guid, SiteGroupName, spans);
            if (!claim.Succeeded) { refusal = $"NativeSiteRegistry refused ({claim.Status}): {claim.Reason}"; return false; }
            var written = new List<(int Rva, byte[] Original)>();
            try
            {
                foreach (var s in sites)
                {
                    NativePatches.Write(image + s.Rva, s.Patched);
                    written.Add((s.Rva, s.Original));
                    if (!NativePatches.Equal(NativePatches.Read(image + s.Rva, s.Patched.Length), s.Patched))
                        throw new InvalidOperationException($"RVA 0x{s.Rva:X}: read back differs.");
                }
            }
            catch (Exception e)
            {
                for (int i = written.Count - 1; i >= 0; i--) try { NativePatches.Write(image + written[i].Rva, written[i].Original); } catch { }
                NativeSiteRegistry.Unregister(CorePlugin.Guid, SiteGroupName);
                refusal = "writing failed, original bytes restored: " + e.Message;
                return false;
            }
            _image = image;
            IsInstalled = true;
            CountsAsFarm = counted != null;
            if (counted != null && HopsCount) HopsActive = true;
            var parts = new List<string>();
            foreach (Entry e in entries) parts.Add($"{e.Value} → mapper {e.Mapper} ({e.Name}{(e.CostStub ? ", cost stub" : "")}{(e.CountsAsFarm ? ", counts as farm" : "")})");
            summary = Summary = string.Join("; ", parts) + (HopsActive ? "; hops count as farm (mask 0xF)" : "") +
                                $"; group '{SiteGroupName}', hang guard after {MaxFailures} failures.";
            return true;
        }

        /// <summary>Hops fix without counted value (own group). Only if TryInstall did not take it over.</summary>
        internal static bool TryInstallHops(IntPtr module, out string summary, out string refusal)
        {
            summary = null; refusal = null;
            if (HopsActive) { summary = "already active via the farm count"; return true; }
            if (!NativePatches.ImageVerified) { refusal = "DLL hash not verified."; return false; }
            if (module == IntPtr.Zero) { refusal = "CrusaderDE.dll module not available."; return false; }
            long image = module.ToInt64();
            byte[] live = NativePatches.Read(image + HopSkipRva, HopSkipOriginal.Length);
            if (!NativePatches.Equal(live, HopSkipOriginal)) { refusal = $"RVA 0x{HopSkipRva:X}: bytes differ ({NativePatches.Hex(live)}) – other patch or other build."; return false; }
            var spans = new List<NativeSiteSpan> { new NativeSiteSpan(HopSkipRva, HopSkipOriginal.Length, NativeSiteMode.Exclusive, NativePatches.Sha256Hex(HopSkipOriginal)) };
            NativeSiteRegistrationResult claim = NativeSiteRegistry.Register(CorePlugin.Guid, HopSiteGroupName, spans);
            if (!claim.Succeeded) { refusal = $"NativeSiteRegistry refused ({claim.Status}): {claim.Reason}"; return false; }
            try
            {
                NativePatches.Write(image + HopSkipRva, HopSkipPatched);
                if (!NativePatches.Equal(NativePatches.Read(image + HopSkipRva, HopSkipPatched.Length), HopSkipPatched))
                    throw new InvalidOperationException($"RVA 0x{HopSkipRva:X}: read back differs.");
            }
            catch (Exception e)
            {
                try { NativePatches.Write(image + HopSkipRva, HopSkipOriginal); } catch { }
                NativeSiteRegistry.Unregister(CorePlugin.Guid, HopSiteGroupName);
                refusal = "writing failed, original bytes restored: " + e.Message;
                return false;
            }
            _image = image;
            HopsActive = true;
            summary = $"hops count as farm (0x{HopSkipRva:X}/6 NOP), group '{HopSiteGroupName}'.";
            return true;
        }

        // ---------------------------------------------------------------- game state (simulation thread)

        private static long Image => _image != 0 ? _image : NativePatches.Module.ToInt64();
        private static int* PlayerInt(int rva, int p) => (int*)(Image + rva + (long)p * PlayerStride);

        /// <summary>AIC id of the player, 0 = human / no AI lord.</summary>
        public static int AicId(int p) => Image == 0 ? 0 : *PlayerInt(AicIdRva, p);

        private static int* FarmList(int aicId) => (int*)(Image + AicArrayRva + (long)(aicId - 1) * AicStride + FarmListOffset);

        /// <summary>Farm list of AI player p (8 values) or null.</summary>
        public static int[] ReadFarmList(int p)
        {
            int aic = AicId(p);
            if (aic <= 0) return null;
            int* list = FarmList(aic);
            var r = new int[8];
            for (int i = 0; i < 8; i++) r[i] = list[i];
            return r;
        }

        /// <summary>Tests: overwrite the farm list of player p's AIC record live (from the next build decision; applies to every
        /// player with the same lord). Simulation thread only.</summary>
        public static bool WriteFarmList(int p, int[] values)
        {
            int aic = AicId(p);
            if (aic <= 0 || values == null || values.Length != 8) return false;
            int* list = FarmList(aic);
            for (int i = 0; i < 8; i++) list[i] = values[i];
            *PlayerInt(FarmIndexRva, p) = 0;
            return true;
        }

        public static int FarmIndex(int p) => Image == 0 ? -1 : *PlayerInt(FarmIndexRva, p);
        public static short FarmWait(int p) => Image == 0 ? (short)0 : *(short*)(Image + FarmWaitRva + (long)p * PlayerStride);

        /// <summary>Mission boundary: clear the watcher state.</summary>
        internal static void Reset()
        {
            Array.Clear(_prevWait, 0, _prevWait.Length);
            Array.Clear(_fails, 0, _fails.Length);
        }

        /// <summary>Hang guard, every simulation tick (under the engine monitor).</summary>
        internal static void Tick()
        {
            if (!IsInstalled || MaxFailures <= 0) return;
            Entry[] entries = Registered;
            for (int p = 1; p <= 8; p++)
            {
                int aic = AicId(p);
                short wait = FarmWait(p);
                short prev = _prevWait[p];
                _prevWait[p] = wait;
                if (aic <= 0) { _fails[p] = 0; continue; }
                int idx = FarmIndex(p);
                if (idx < 0 || idx > 7) continue;
                int* list = FarmList(aic);
                int value = list[idx];
                Entry e = Array.Find(entries, x => x.Value == value);
                if (e == null) { _fails[p] = 0; continue; }
                if (wait != WaitAfterNoPlace || prev == WaitAfterNoPlace) continue;
                Interlocked.Increment(ref Failures);
                if (++_fails[p] < MaxFailures)
                {
                    Last = $"p{p} no place for {e.Name} ({_fails[p]}/{MaxFailures}), index {idx}";
                    continue;
                }
                // like FUN_18002ccc0 (without the hops special case, the game does that at the next advance)
                int next = idx + 1 < 8 ? idx + 1 : 0;
                if (list[next] == 0) next = 0;
                *PlayerInt(FarmIndexRva, p) = next;
                _fails[p] = 0;
                Interlocked.Increment(ref Advanced);
                Last = $"p{p} no place for {e.Name}, farm list {idx}→{next} advanced";
                CorePlugin.Log.LogInfo("AI farm list: " + Last);
            }
        }
    }
}
