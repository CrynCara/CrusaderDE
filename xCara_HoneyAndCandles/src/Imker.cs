// Sichtbarer Imker (0.5.0): ein Arbeiter je Bienenstock trägt den Honig zum Kornspeicher.
//
// Recherche und verifizierte Adressen: <doc> (§1 Einstellen, §2.3 Milchbauer, §4.1).
// Geprüft nur für CrusaderDE.dll SHA-256 FBCB9319…2831E2; NativePatches.ImageVerified ist Pflicht.
//
// Native Stellen (Gruppe "Beehive.Worker" im APIShared-NativeSiteRegistry, alles oder nichts):
//   0x2E5F78/4  Tabelle "benötigte Arbeiter" [102]   0 → 1   (gelesen beim Gebäudeanlegen und nach dem Laden)
//   0x2E4FB8/4  Tabelle "Arbeitertyp" [102]          0 → 14  (Milchbauer; gelesen nur von 0xB6340/0xB63A4)
//   0x137371/37 Argumentvorbereitung der Käse-Einlagerung des Milchbauern → JMP [RIP] in ImkerStubs (siehe dort)
//   Observe 0x1373F5/14 (Fortsetzung, Rücksprungziel), CallOnly 0x137396 (APIShareds "Cattle"-Quelle, Weiterlauf
//   aller anderen Milchbauern).
// Einstellen ist danach komplett nativ: Bienenstöcke stehen NICHT in der Jobprioritätsliste 0x2DEE50 und bekommen
// daher die niedrigste Priorität (0x1E) – bei Arbeitermangel werden alle anderen Arbeitsplätze zuerst besetzt.
//
// Ablauf (Mehrspieler-sicher, deterministisch):
//   Tick (Honig.cs, SimulationTickEvents): Fortschritt nur mit anwesendem Arbeiter (+0x1F6 > 0); ab LoadSize Honig im
//   Puffer und freiem Zähler setzt der Tick Gebäude +0x1A8 (nativer "Käse fertig"-Zähler) = 1. Der Milchbauer räumt
//   ihn in Zustand 1 ab, trägt (Traglast = native Ausbeute 0x18D940(unit,3,1), Grafik Käselaib 0x4F1) zum
//   Kornspeicher (Suche 0xBF9F0 und Ankunft 0xBD470 nativ; APIShared zählt eigene Güter dort schon mit).
//   Einheiten-Update: der Stub zeichnet je abgeliefertem Stück eine Ankunft auf (kein Käse, keine Statistik).
//   Nächster Tick: Ankünfte in Aufzeichnungsreihenfolge per NativeStorage TryExchange einbuchen (Ziel-Kornspeicher,
//   sonst andere Kornspeicher des Besitzers, sonst zurück in den Puffer des Bienenstocks, sonst verloren).
//   Speichern: offene Ankünfte im eigenen VersionedSaveData-Eintrag "xCara.Honey.Beekeepers" (spielrelevant).
// Tod des Arbeiters unterwegs: Last verloren (wie nativ), keine Buchung.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using APIShared.NativeSites;
using APIShared.Savegames;
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    /// <summary>Art einer Imker-Ladung. Phase 3 (Wachs ins Lager) braucht das APIShared-Lager-Feature (Plan 28).</summary>
    internal enum LoadKind { Honey = 0, Wax = 1 }

    internal static unsafe class Imker
    {
        internal const string SiteGroupName = "Beehive.Worker";
        internal const string SaveId = "xCara.Honey.Beekeepers";
        private const string PendingEntry = "pending";
        /// <summary>Honig je Ladung (Basis der nativen Ausbeute 0x18D940(unit,3,1) bei 0x13727E).</summary>
        internal const int LoadSize = 3;

        [DllImport("kernel32", SetLastError = true)]
        private static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr size, uint type, uint protect);
        [DllImport("kernel32", SetLastError = true)]
        private static extern bool VirtualFree(IntPtr address, UIntPtr size, uint freeType);
        [DllImport("kernel32", SetLastError = true)]
        private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")]
        private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32")]
        private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32")]
        private static extern bool RtlAddFunctionTable(IntPtr functionTable, uint entryCount, ulong baseAddress);
        [DllImport("kernel32")]
        private static extern bool RtlDeleteFunctionTable(IntPtr functionTable);

        private static byte* _ring;
        private static volatile bool _installed, _tablesActive;
        private static object _engine;
        private static long _image;

        /// <summary>Ablieferstelle 0x137371 aktiv (bleibt für die Prozesslebensdauer; ohne Tabellen reicht sie alles durch).</summary>
        internal static bool IsInstalled => _installed;
        /// <summary>Tabellen 0x2E5F78/0x2E4FB8 gepatcht: Bienenstöcke stellen einen Imker ein.</summary>
        internal static bool TablesActive => _tablesActive;

        // Spielstand: beim Laden gelesen (Archiv-Thread), im ersten Tick der passenden Sitzung eingebucht.
        private sealed class Saved { public long Session; public ImkerLogic.Arrival[] Entries; }
        private static Saved _pending;

        // ---------------------------------------------------------------- native Installation (LibraryLoaded)

        internal static bool TryInstall(string ownerGuid, IntPtr module, out string summary, out string refusal)
        {
            summary = null;
            refusal = null;
            if (!NativePatches.ImageVerified) { refusal = "DLL-Hash/Bienenstock-Patches nicht bestätigt."; return false; }
            if (module == IntPtr.Zero) { refusal = "CrusaderDE.dll-Modul nicht verfügbar."; return false; }
            long image = module.ToInt64();

            var checks = new[]
            {
                (Rva: ImkerStubs.SiteRva, Length: ImkerStubs.SiteLength, Sha: ImkerStubs.SiteSha),
                (Rva: ImkerStubs.ContinuationRva, Length: ImkerStubs.ContinuationLength, Sha: ImkerStubs.ContinuationSha),
                (Rva: ImkerStubs.DemandRva, Length: 4, Sha: ImkerStubs.ZeroIntSha),
                (Rva: ImkerStubs.WorkerTypeRva, Length: 4, Sha: ImkerStubs.ZeroIntSha),
            };
            foreach (var c in checks)
            {
                string live = NativePatches.Sha256Hex(NativePatches.Read(image + c.Rva, c.Length));
                if (!string.Equals(live, c.Sha, StringComparison.OrdinalIgnoreCase))
                {
                    refusal = $"RVA 0x{c.Rva:X}/{c.Length}: Bytes weichen ab (SHA-256 {live}) – fremder Patch oder anderer Build.";
                    return false;
                }
            }
            // Vorlage prüfen: Milchkuhfarm (33) hat 1 Arbeiter vom Typ 14 – sonst stimmen die Tabellen nicht.
            if (*(int*)(image + ImkerStubs.DemandTableRva + 33 * 4) != 1 || *(int*)(image + ImkerStubs.WorkerTypeTableRva + 33 * 4) != ImkerStubs.DairyFarmerChimp)
            {
                refusal = "Tabellen 0x2E5DE0/0x2E4E20: Milchkuhfarm-Eintrag ist nicht 1/14.";
                return false;
            }

            // Code (0x1000) + Ring (RW, vom System genullt), Prozesslebensdauer.
            int dataPages = (ImkerStubs.DataSize + 0xFFF) & ~0xFFF;
            IntPtr block = VirtualAlloc(IntPtr.Zero, new UIntPtr((uint)(0x1000 + dataPages)), 0x3000, 0x04);
            if (block == IntPtr.Zero) { refusal = $"VirtualAlloc fehlgeschlagen (Fehler {Marshal.GetLastWin32Error()})."; return false; }
            IntPtr table = IntPtr.Zero;
            bool claimed = false, published = false;
            var original = new List<(int Rva, byte[] Bytes)>();
            try
            {
                ulong codeBase = (ulong)block.ToInt64();
                byte* ring = (byte*)block + 0x1000;
                ImkerStubs.Code code = ImkerStubs.Build(codeBase, new ImkerStubs.Targets
                {
                    CurrentUnit = (ulong)(image + ImkerStubs.CurrentUnitRva),
                    Resume = (ulong)(image + ImkerStubs.ResumeRva),
                    Continuation = (ulong)(image + ImkerStubs.ContinuationRva),
                    Data = (ulong)ring,
                });
                if (code.Bytes.Length > 0x1000) throw new InvalidOperationException($"Stub zu groß ({code.Bytes.Length} Byte).");
                Marshal.Copy(code.Bytes, 0, block, code.Bytes.Length);
                if (!VirtualProtect(block, new UIntPtr(0x1000), 0x20 /* EXECUTE_READ */, out _))
                    throw new InvalidOperationException($"VirtualProtect (Stub) fehlgeschlagen (Fehler {Marshal.GetLastWin32Error()}).");
                FlushInstructionCache(GetCurrentProcess(), block, new UIntPtr(0x1000));
                table = block + code.UnwindTableOffset;
                if (!RtlAddFunctionTable(table, (uint)code.UnwindEntryCount, codeBase))
                {
                    table = IntPtr.Zero;
                    throw new InvalidOperationException("RtlAddFunctionTable fehlgeschlagen.");
                }

                var spans = new List<NativeSiteSpan>
                {
                    new NativeSiteSpan(ImkerStubs.DemandRva, 4, NativeSiteMode.Exclusive, ImkerStubs.ZeroIntSha),
                    new NativeSiteSpan(ImkerStubs.WorkerTypeRva, 4, NativeSiteMode.Exclusive, ImkerStubs.ZeroIntSha),
                    new NativeSiteSpan(ImkerStubs.SiteRva, ImkerStubs.SiteLength, NativeSiteMode.Exclusive, ImkerStubs.SiteSha),
                    new NativeSiteSpan(ImkerStubs.ContinuationRva, ImkerStubs.ContinuationLength, NativeSiteMode.Observe, ImkerStubs.ContinuationSha),
                    new NativeSiteSpan(ImkerStubs.ResumeRva, 1, NativeSiteMode.CallOnly),
                };
                NativeSiteRegistrationResult claim = NativeSiteRegistry.Register(ownerGuid, SiteGroupName, spans);
                if (!claim.Succeeded) throw new InvalidOperationException($"NativeSiteRegistry hat abgelehnt ({claim.Status}): {claim.Reason}");
                claimed = true;

                // Erst den Code-Umweg (ohne Tabellen gibt es keine Bienenstock-Arbeiter, er reicht dann alles durch),
                // dann die beiden Tabelleneinträge.
                var writes = new[]
                {
                    (Rva: ImkerStubs.SiteRva, Patched: ImkerStubs.SitePatch(code.Entry)),
                    (Rva: ImkerStubs.WorkerTypeRva, Patched: BitConverter.GetBytes(ImkerStubs.DairyFarmerChimp)),
                    (Rva: ImkerStubs.DemandRva, Patched: BitConverter.GetBytes(1)),
                };
                foreach (var w in writes)
                {
                    original.Add((w.Rva, NativePatches.Read(image + w.Rva, w.Patched.Length)));
                    NativePatches.Write(image + w.Rva, w.Patched);
                    if (!NativePatches.Equal(NativePatches.Read(image + w.Rva, w.Patched.Length), w.Patched))
                        throw new InvalidOperationException($"RVA 0x{w.Rva:X}: Rücklesen stimmt nicht.");
                }
                published = true;
                _ring = ring;
                _image = image;
                _installed = true;
                _tablesActive = true;
                summary = $"Tabellen 0x{ImkerStubs.DemandRva:X} (Arbeiter 0→1) und 0x{ImkerStubs.WorkerTypeRva:X} (Typ 0→{ImkerStubs.DairyFarmerChimp}, Milchbauer), " +
                          $"Ablieferung 0x{ImkerStubs.SiteRva:X}/{ImkerStubs.SiteLength} → Stub {code.CodeLength} Byte bei 0x{codeBase:X}; registriert als '{SiteGroupName}'.";
                return true;
            }
            catch (Exception e)
            {
                refusal = e.Message;
                return false;
            }
            finally
            {
                if (!published)
                {
                    bool restored = true;
                    for (int i = original.Count - 1; i >= 0; i--)
                    {
                        try
                        {
                            NativePatches.Write(image + original[i].Rva, original[i].Bytes);
                            if (!NativePatches.Equal(NativePatches.Read(image + original[i].Rva, original[i].Bytes.Length), original[i].Bytes)) restored = false;
                        }
                        catch { restored = false; }
                    }
                    if (!restored)
                    {
                        // Eine Stelle springt evtl. noch in den Stub: Stub, Entbindung und Registrierung bleiben bestehen.
                        refusal += " Wiederherstellen fehlgeschlagen – Stub bleibt im Speicher (Stelle zeigt evtl. noch darauf).";
                    }
                    else
                    {
                        if (original.Count > 0) refusal += " Originalbytes wiederhergestellt.";
                        if (claimed) NativeSiteRegistry.Unregister(ownerGuid, SiteGroupName);
                        if (table != IntPtr.Zero) RtlDeleteFunctionTable(table);
                        VirtualFree(block, UIntPtr.Zero, 0x8000);
                    }
                }
            }
        }

        internal static void SetEngine(object engine) => _engine = engine;

        /// <summary>0.8.0: Adresse der BuildingStates-Tabelle "honey" für die Ablieferstelle (Ladungsart je Ankunft). Nur mit
        /// Eintragsgröße 16 (Wert 3 bei +7); einmal beim Start, bevor eine Mission läuft. False = Stub bleibt bei Art 0.</summary>
        internal static bool SetHiveTable(ulong nativeAddress, int entrySize)
        {
            if (_ring == null || nativeAddress == 0 || entrySize != ImkerStubs.HiveEntrySize) return false;
            Volatile.Write(ref *(long*)(_ring + ImkerStubs.HiveTableCell), (long)nativeAddress);
            return true;
        }

        /// <summary>Rückfall auf den Zeitgeber, wenn der Honig-Start im Imker-Modus scheitert: Tabelleneinträge wieder 0
        /// (Bienenstöcke stellen niemanden mehr ein). Nur vor der ersten Mission (Unity-Thread nach APIShared-Bereitschaft):
        /// die Tabellen liest das Spiel nur beim Anlegen eines Gebäudes und nach dem Laden. Die Ablieferstelle bleibt
        /// (reicht ohne Bienenstock-Arbeiter alles nativ durch, verwirft nie Käse anderer Milchbauern), die
        /// Registrierung ebenfalls (Registrierungen gelten für die Prozesslebensdauer).</summary>
        internal static bool TryRevertTables(out string reason)
        {
            reason = string.Empty;
            if (!_tablesActive) return true;
            try
            {
                var tables = new[] { (Rva: ImkerStubs.DemandRva, Ours: 1), (Rva: ImkerStubs.WorkerTypeRva, Ours: ImkerStubs.DairyFarmerChimp) };
                foreach (var t in tables)
                    if (*(int*)(_image + t.Rva) != t.Ours) { reason = $"RVA 0x{t.Rva:X} enthält nicht mehr unseren Wert – nicht zurückgesetzt."; return false; }
                NativePatches.Write(_image + ImkerStubs.DemandRva, BitConverter.GetBytes(0));
                NativePatches.Write(_image + ImkerStubs.WorkerTypeRva, BitConverter.GetBytes(0));
                _tablesActive = false;
                return true;
            }
            catch (Exception e) { reason = e.Message; return false; }
        }

        // ---------------------------------------------------------------- Ring (nur Simulationsthread, außer Diagnose)

        private static int* Field(int offset) => (int*)(_ring + offset);
        internal static int RingPending => _ring == null ? 0 : Volatile.Read(ref *Field(ImkerStubs.Write)) - Volatile.Read(ref *Field(ImkerStubs.Read));
        internal static int RingRecorded => _ring == null ? 0 : Volatile.Read(ref *Field(ImkerStubs.Recorded));
        internal static int RingOverflow => _ring == null ? 0 : Volatile.Read(ref *Field(ImkerStubs.Overflow));
        internal static int RingDropped => _ring == null ? 0 : Volatile.Read(ref *Field(ImkerStubs.Dropped));

        /// <summary>Nächste offene Ankunft entnehmen (Tick). False = Ring leer.</summary>
        internal static bool TryDequeue(out ImkerLogic.Arrival a) => ImkerLogic.TryDequeue(_ring, out a);

        /// <summary>Gespeicherte offene Ankünfte der aktuellen Sitzung genau einmal abholen (Tick).
        /// Nur bei passender Sitzung (oder Stand ohne Sitzungs-ID); sonst bleiben sie liegen (Verwurf erst am Missionsende
        /// der zugehörigen Sitzung, siehe DiscardSaved). Ohne bekannte aktuelle Sitzung wird nichts entnommen.</summary>
        internal static ImkerLogic.Arrival[] TakeSaved(long currentSession)
        {
            Saved saved = Volatile.Read(ref _pending);
            if (saved == null) return null;
            if (saved.Session != 0 && (currentSession == 0 || saved.Session != currentSession)) return null;
            return Interlocked.CompareExchange(ref _pending, null, saved) == saved ? saved.Entries : null;
        }

        /// <summary>Missionsende: nicht eingebuchte gespeicherte Ankünfte genau dieser Sitzung verwerfen (ein später
        /// geladener Stand einer anderen Sitzung bleibt liegen).</summary>
        internal static void DiscardSaved(long endingSession)
        {
            Saved saved = Volatile.Read(ref _pending);
            if (saved != null && endingSession != 0 && saved.Session == endingSession)
                Interlocked.CompareExchange(ref _pending, null, saved);
        }

        /// <summary>Missionsgrenze: Ring leeren, unter dem Engine-Monitor (kein Schritt sieht halbe Werte).</summary>
        internal static void ResetRing()
        {
            if (_ring == null) return;
            object gate = _engine;
            if (gate != null) Monitor.Enter(gate);
            // Nur die Zähler (0x00..0x1F); die Tabellenzelle +0x20 bleibt für die Prozesslebensdauer.
            try { for (int i = 0; i < ImkerStubs.HiveTableCell; i += 4) *(int*)(_ring + i) = 0; }
            finally { if (gate != null) Monitor.Exit(gate); }
        }

        // ---------------------------------------------------------------- Spielstand

        /// <summary>Immer registrieren (alle Rechner gleich), in Awake vor dem ersten Laden.</summary>
        internal static void RegisterSaveData()
        {
            var registration = new VersionedSaveDataRegistration(Plugin.Guid, SaveId, currentVersion: 1, minimumReaderVersion: 1,
                knownEntries: new[] { PendingEntry }, capture: Capture, loaded: Loaded)
            { SimulationRelevant = true };
            if (!VersionedSaveData.TryRegister(registration, out _, out string reason))
                Plugin.Log.LogWarning("Imker: Spielstand-Eintrag nicht registriert (offene Ankünfte gehen beim Laden verloren): " + reason);
        }

        // Speicher-Thread, zwischen zwei Schritten (nur der Simulationsthread schreibt den Ring). Format: Anzahl (Int32),
        // dann je Ankunft 8 × Int32 (Bienenstock, -GlobalId, Kornspeicher, -GlobalId, Spieler, Einheit, Menge, Art).
        private static bool Capture(VersionedSaveWriter writer)
        {
            List<ImkerLogic.Arrival> list = ImkerLogic.Peek(_ring);
            // Noch nicht eingebuchte, geladene Ankünfte (Speichern direkt nach dem Laden) gehen vor.
            Saved saved = Volatile.Read(ref _pending);
            if (saved?.Entries != null) list.InsertRange(0, saved.Entries);
            writer.Write(PendingEntry, ImkerLogic.Encode(list));
            return true;
        }

        private static void Loaded(VersionedSaveLoad load)
        {
            Saved saved = null;
            if (load.Status == VersionedSaveLoadStatus.Restored && load.Entries.TryGetValue(PendingEntry, out byte[] bytes))
            {
                ImkerLogic.Arrival[] entries = ImkerLogic.Decode(bytes);
                if (entries != null) saved = new Saved { Session = load.MissionSessionId, Entries = entries };
            }
            Volatile.Write(ref _pending, saved);
        }

        internal static int SavedPendingCount => Volatile.Read(ref _pending)?.Entries?.Length ?? 0;
    }
}
