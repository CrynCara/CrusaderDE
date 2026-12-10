// Kerzenzieher im KI-Burgenbauplan (AIV), 0.12.0. Entscheidung xCara 05.12.2026, Recherche <doc> §5.
//
// Eigener AIV-Eintrag: Mapper 172 (MAPPER_UNUSED_15) baut eine Brauerei (Typ 18), die das Plugin sofort als Kerzenzieher markiert.
// Geprüft nur für CrusaderDE.dll SHA-256 FBCB9319…2831E2; NativePatches.ImageVerified ist Pflicht.
//
// Native Stellen (Gruppe "CandleMaker.Aiv", alles oder nichts), je 1 Byte, Werte wie beim Brauerei-Mapper 76:
//   0xC7C28  Mapper → Fall (FUN_1800c77c0): 0x5D (Typ 0) → 0x15 (Fall 21 = Typ 18 Brauerei). Pflicht: die AIV-Schritte gelten
//            als erledigt, wenn Gebäudetyp(Feld) == c77c0(Mapper) (FUN_180051790), und die Kostenprüfung nutzt ihn auch.
//   0x6A2D0  Größe Spiel/KI/AIV (FUN_18006a190): 0x0E (nicht platzierbar) → 0x01 (4×4).
//   0x89A54  Größe Editor/DLL_GetMapperSize (FUN_1800898b0): 0x0E → 0x01.
//
// Erkennung (Simulation, alle Rechner gleich, deterministisch): SE OnBuildStructure Pre mit Mapper 172 merkt sich den Bau und
// setzt die Drehung 8 wie bei der Brauerei (FUN_180052270 gibt Mapper 76 die 8, sonst 0xF); die im selben nativen Aufruf
// entstehende Brauerei (OnBuildingSpawn Post) wird in Kerzen.OnSpawn sofort Kerzenzieher. Post löscht die Marke.
using System;
using System.Collections.Generic;
using System.Threading;
using APIShared.NativeSites;
using R3;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Buildings;
using SHCDESE.Interop.Enums;
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    internal static class KerzenAiv
    {
        internal const string SiteGroupName = "CandleMaker.Aiv";
        internal const int Mapper = 172;
        private static readonly (string Name, int Rva, byte Original, byte Patched)[] Sites =
        {
            ("Mapper→Typ[172]", 0xC7C28, 0x5D, 0x15),
            ("Größe(Spiel)[172]", 0x6A2D0, 0x0E, 0x01),
            ("Größe(Editor)[172]", 0x89A54, 0x0E, 0x01),
        };

        private static volatile bool _installed;
        internal static bool IsInstalled => _installed;
        private static IDisposable _sub;

        // Nur Simulationsthread: ein Bau mit Mapper 172 läuft gerade (Pre … Post).
        [ThreadStatic] private static int _pendingPlayer;
        internal static long Builds, Tagged;

        /// <summary>Spieler des laufenden 172-Baus, sonst 0 (für Kerzen.OnSpawn im selben nativen Aufruf).</summary>
        internal static int PendingPlayer => _pendingPlayer;

        internal static bool TryInstall(string ownerGuid, IntPtr module, out string summary, out string refusal)
        {
            summary = null;
            refusal = null;
            if (!NativePatches.ImageVerified) { refusal = "DLL-Hash/Bienenstock-Patches nicht bestätigt."; return false; }
            if (module == IntPtr.Zero) { refusal = "CrusaderDE.dll-Modul nicht verfügbar."; return false; }
            long image = module.ToInt64();
            foreach (var s in Sites)
            {
                byte live = NativePatches.Read(image + s.Rva, 1)[0];
                if (live != s.Original) { refusal = $"RVA 0x{s.Rva:X} ({s.Name}): erwartet {s.Original:X2}, gefunden {live:X2} – fremder Patch oder anderer Build."; return false; }
            }
            var spans = new List<NativeSiteSpan>();
            foreach (var s in Sites)
                spans.Add(new NativeSiteSpan(s.Rva, 1, NativeSiteMode.Exclusive, NativePatches.Sha256Hex(new[] { s.Original })));
            NativeSiteRegistrationResult claim = NativeSiteRegistry.Register(ownerGuid, SiteGroupName, spans);
            if (!claim.Succeeded) { refusal = $"NativeSiteRegistry hat abgelehnt ({claim.Status}): {claim.Reason}"; return false; }

            var written = new List<(int Rva, byte Original)>();
            try
            {
                foreach (var s in Sites)
                {
                    NativePatches.Write(image + s.Rva, new[] { s.Patched });
                    written.Add((s.Rva, s.Original));
                    if (NativePatches.Read(image + s.Rva, 1)[0] != s.Patched) throw new InvalidOperationException($"RVA 0x{s.Rva:X}: Rücklesen stimmt nicht.");
                }
                _sub = BuildingR3EventHooks.OnBuildStructure.Observable.Subscribe(OnBuild);
            }
            catch (Exception e)
            {
                for (int i = written.Count - 1; i >= 0; i--)
                {
                    try { NativePatches.Write(image + written[i].Rva, new[] { written[i].Original }); } catch { /* best effort */ }
                }
                NativeSiteRegistry.Unregister(ownerGuid, SiteGroupName);
                refusal = "Fehlgeschlagen, Originalbytes wiederhergestellt: " + e.Message;
                return false;
            }
            _installed = true;
            summary = $"Mapper {Mapper} → Brauerei 4×4 (0xC7C28 5D→15, 0x6A2D0/0x89A54 0E→01), Erkennung über OnBuildStructure; registriert als '{SiteGroupName}'.";
            return true;
        }

        private static void OnBuild(BuildStructureEventArgs e)
        {
            if (e == null || (int)e.Mappers != Mapper) return;
            if (e.Phase == EventHookPhase.Pre)
            {
                _pendingPlayer = e.PlayerId;
                e.Unknown1 = 8;   // Drehung wie die Brauerei (Mapper 76)
                Interlocked.Increment(ref Builds);
            }
            else if (e.Phase == EventHookPhase.Post) _pendingPlayer = 0;
        }

        internal static void NoteTagged() => Interlocked.Increment(ref Tagged);
    }
}
