// Native byte patches for the beehive (STRUCT_BEE_HIVE 102 / MAPPER_BEE_HIVE 323).
//
// Audited for CrusaderDE.dll SHA-256 FBCB9319…2831E2 (game 2.8.0.2, build 24816905) only.
// Every site is registered in APIShared's NativeSiteRegistry (exclusive, with the SHA-256 of the
// expected original bytes) BEFORE anything is written, and additionally compared byte by byte with
// live memory. Any mismatch (other DLL, other mod already patched it, registry conflict) means:
// nothing is written at all (fail closed, all-or-nothing).
//
// Sites (RVA relative to CrusaderDE.dll):
//   0x6A367  size jump-table index byte of FUN_18006a190 (game/AI/AIV/placement size), mapper 323.
//            0x0E (default case: size -1, not placeable) -> 0x02 (3x3) / 0x04 (2x2) / 0x01 (4x4).
//   0x89AEB  same for FUN_1800898b0 (= DLL_GetMapperSize, editor/non-ingame path), mapper 323.
//   0x2DEE10 building tick table slot of type 102 (absolute pointer in .data).
//            image+0xAB9F0 (clears two anim fields only) -> image+0xAB910 (statue tick: also registers
//            the building in the AI list and the per-player building list).
// Not patched on purpose: 0xBCF4B (good-thing mask) – decision: the beehive is not a "good thing".
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using APIShared.NativeSites;
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    internal static class BeehivePatches
    {
        internal const string SiteGroupName = "Beehive.Placement";

        internal const int SizeByteGameRva = 0x6A367;
        internal const int SizeByteEditorRva = 0x89AEB;
        internal const byte SizeByteOriginal = 0x0E;
        internal const int TickSlotRva = 0x2DEE10;
        internal const int TickOriginalRva = 0xAB9F0;
        internal const int TickStatueRva = 0xAB910;

        /// <summary>All beehive sites validated and written.</summary>
        internal static bool Applied { get; private set; }

        /// <summary>Jump-table case index for a square footprint side length (see research report §1).</summary>
        internal static bool TryGetSizeCase(int tiles, out byte caseIndex)
        {
            switch (tiles)
            {
                case 2: caseIndex = 0x04; return true; // not 0x00: case 0 also sets the moat flag
                case 3: caseIndex = 0x02; return true;
                case 4: caseIndex = 0x01; return true;
                default: caseIndex = 0; return false;
            }
        }


        private sealed class Site
        {
            public string Name;
            public int Rva;
            public byte[] Original;
            public byte[] Patched;
        }

        /// <summary>
        /// Verifies and applies all sites. Returns false (and writes nothing) on any mismatch.
        /// Call once, from the Script Extender's LibraryLoaded handler (before the first mission).
        /// </summary>
        internal static bool TryApply(string ownerGuid, IntPtr module, int tiles, out string summary, out string refusal)
        {
            summary = null;
            refusal = null;
            if (module == IntPtr.Zero) { refusal = "CrusaderDE.dll-Modul nicht verfügbar."; return false; }
            if (!TryGetSizeCase(tiles, out byte sizeCase)) { refusal = $"Ungültige Kachelgröße {tiles} (erlaubt: 2, 3, 4)."; return false; }

            // 1) DLL identity: hash the module file on disk (the loaded image comes from it).
            if (!NativePatches.TryVerifyImage(module, out refusal)) return false;   // xCara Core checked it already

            long image = module.ToInt64();
            var sites = new List<Site>
            {
                new Site { Name = "size(game)", Rva = SizeByteGameRva, Original = new[] { SizeByteOriginal }, Patched = new[] { sizeCase } },
                new Site { Name = "size(editor)", Rva = SizeByteEditorRva, Original = new[] { SizeByteOriginal }, Patched = new[] { sizeCase } },
                new Site
                {
                    Name = "tick[102]", Rva = TickSlotRva,
                    Original = BitConverter.GetBytes(image + TickOriginalRva),
                    Patched = BitConverter.GetBytes(image + TickStatueRva)
                },
            };

            // 2) Live bytes must be pristine (catches unregistered foreign patches, e.g. older mods).
            foreach (var s in sites)
            {
                byte[] live = NativePatches.Read(image + s.Rva, s.Original.Length);
                if (!NativePatches.Equal(live, s.Original))
                {
                    refusal = $"RVA 0x{s.Rva:X} ({s.Name}): erwartet {NativePatches.Hex(s.Original)}, gefunden {NativePatches.Hex(live)} – fremder Patch oder anderer Build.";
                    return false;
                }
            }

            // 3) Cooperative registration (exclusive spans with expected original-byte hashes); atomic group.
            var spans = new List<NativeSiteSpan>();
            foreach (var s in sites)
                spans.Add(new NativeSiteSpan(s.Rva, s.Original.Length, NativeSiteMode.Exclusive, NativePatches.Sha256Hex(s.Original)));
            // The statue tick is only called (by the game's tick loop through our slot); nothing is written there.
            spans.Add(new NativeSiteSpan(TickStatueRva, 1, NativeSiteMode.CallOnly));

            NativeSiteRegistrationResult claim = NativeSiteRegistry.Register(ownerGuid, SiteGroupName, spans);
            if (!claim.Succeeded)
            {
                refusal = $"NativeSiteRegistry hat abgelehnt ({claim.Status}): {claim.Reason}";
                return false;
            }
            if (!NativeSiteRegistry.IsImageBound)
                Plugin.Log.LogWarning("APIShared hat das Image noch nicht gebunden – Originalbyte-Hashes wurden nur vom Plugin selbst geprüft.");

            // 4) Write all sites; on any failure restore what was written and give the claim back.
            var written = new List<Site>();
            try
            {
                foreach (var s in sites)
                {
                    NativePatches.Write(image + s.Rva, s.Patched);
                    written.Add(s);
                    byte[] check = NativePatches.Read(image + s.Rva, s.Patched.Length);
                    if (!NativePatches.Equal(check, s.Patched))
                        throw new InvalidOperationException($"RVA 0x{s.Rva:X}: Rücklesen ergab {NativePatches.Hex(check)}.");
                }
            }
            catch (Exception e)
            {
                foreach (var s in written)
                {
                    try { NativePatches.Write(image + s.Rva, s.Original); } catch { /* best effort */ }
                }
                NativeSiteRegistry.Unregister(ownerGuid, SiteGroupName);
                refusal = "Schreiben fehlgeschlagen, Originalbytes wiederhergestellt: " + e.Message;
                return false;
            }

            Applied = true;
            summary = $"Größe {tiles}x{tiles} (RVA 0x{SizeByteGameRva:X} und 0x{SizeByteEditorRva:X}: 0E→{sizeCase:X2}), " +
                      $"Tick-Slot 0x{TickSlotRva:X}: Modul+0x{TickOriginalRva:X}→Modul+0x{TickStatueRva:X} (Statuen-Tick); " +
                      $"DLL-Hash und Originalbytes geprüft, im NativeSiteRegistry als '{SiteGroupName}' registriert.";
            return true;
        }

    }
}
