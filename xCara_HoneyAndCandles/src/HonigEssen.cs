// Honig ist essbar (Kornspeicher-Honig zählt als fünfte Nahrungssorte).
//
// Plan und verifizierte Adressen: <doc> und …Nahrung2.md (§2, §3, §7).
// Geprüft nur für CrusaderDE.dll SHA-256 FBCB9319…2831E2 (Build 24816905); NativePatches.ImageVerified ist Pflicht.
//
// Native Stellen (Gruppe "Beehive.HoneyFood" im APIShared-NativeSiteRegistry, alles oder nichts, nur zusammen):
//   P1 0xCE1AD/12  LEA RCX,[M]; CALL 0xC60F0  →  MOV RAX,stub; CALL RAX   (Gesamtvorrat 0x209C += essbarer Honig,
//                  Summe gekappt auf 100000, damit 0xCED1F IMUL ECX,[0x209C] nicht überläuft)
//   P2 0xCB9D0/763 Sorten im Lager (ganze Funktion)  →  MOV RAX,stub; JMP RAX + Rest unverändert (toter Code)
//   P3 0xCEE38/148 Vielfalt/Rundlauf/Essen  →  MOV RAX,stub; JMP RAX + INT3-Füllung (Fünfer-Rotation, Honig-Schuld)
//   Observe 0xCEE32/6 (JLE in die Schleifenfortsetzung) und 0xCEECC/22 (Fortsetzung, Ziel des Stub-Rücksprungs);
//   CallOnly 0xC60F0 und 0xB7D80 (Letztere ist ein SE-Detour; wir rufen wie das Original über den Live-Eintrag).
// Die Stubs haben eigene Entbindungsdaten (RtlAddFunctionTable, siehe HonigEssenStubs.AppendUnwind).
// P2 und P3 gehören zusammen: zählt P2 Honig, aber der native Rundlauf läuft, hängt ein Spieler nur mit Honig
// in 0xCEE50..0xCEEAE für immer.
//
// Ablauf je Simulationsschritt (0xCDE60):
//   1. D1AD0 → SE-Zeit-Hook → APIShared SimulationTickEvents: "honey-production" (Ordnung 0), dann "honey-food"
//      (Ordnung 10, > −1000 = nach NativeStorage-Abgleich): Schuld entnehmen (TryExchange −n, Gold 0), Bestand
//      lesen, Edible = Bestand − Schuld, 0x20A0 neu = native Sorten (Vorschritt) + Honig.
//      Danach CB090 → SE-Beliebtheit → OnPlayerCalculatePopularity: +25 bei fünf Sorten (Route A).
//   2. CC7D0 setzt 0x208C..0x20A0 zurück; 4. C60F0 (Kornspeicher-Aggregation) → P1 addiert Honig in 0x209C.
//   6./7. KI liest 0x209C; 8. CEBF0: P2 (Sorten), Rate/Rationen/KI-×1,8 nativ unverändert, bei > 15000 P3.
//   9. CDB20 endet mit P2.
// Mehrspieler: Stubs rechnen nur mit Ganzzahlen und Simulationszustand; die einzige Ledger-Änderung (Entnahme)
// passiert im SimulationTickEvents-Callback (Native-Tick-Autorität, auf allen Peers gleich, Sequenz = letzte+1).
// Honig zählt nur, wenn die Funktion für die Mission zugelassen ist (Admission: SimulationAgreement "required");
// sonst bleibt Edible 0 und die Stubs verhalten sich wie Vanilla. Lesefehler im Mehrspieler → ReportFault.
// Laden: Datenblock bei der ersten Initialisierung einer Sitzung und am Ende auf 0 (unter dem Engine-Monitor).
// Schuld, wahre Vielfalt und (0.4.0, Satzversion 2) der Schalter "Honig nicht essen" stehen im eigenen
// Spielstand-Eintrag und werden im ersten Tick nach dem Laden wieder eingesetzt. Der erste Schritt nach dem Laden
// (läuft ohne vorherigen Tick-Callback) sieht keinen Honig.
// "Honig nicht essen" (HonigSchalter, authentifizierte Chore): Forbidden[p] = 1 → Edible[p] = 0 im Tick; damit zählt
// Honig weder als Sorte (P2) noch zum Vorrat (P1) und P3 überspringt ihn. Bestand und Produktion bleiben unverändert.
// Bekannte Kleinigkeit: verschwindet Honig mitten im Schritt (Abriss/Eroberung des Kornspeichers), kann ein schon
// gezählter Honig gegessen werden, ohne dass er noch entnommen werden kann (höchstens 1 je Spieler und Schritt,
// deterministisch; die Schuld verfällt).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using APIShared;
using APIShared.Economy;
using APIShared.Goods;
using APIShared.Multiplayer;
using APIShared.NativeSites;
using APIShared.Savegames;
using APIShared.Simulation;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Player;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    internal static unsafe class HonigEssen
    {
        internal const string SiteGroupName = "Beehive.HoneyFood";
        /// <summary>Zusatz für fünf Sorten in internen Beliebtheitseinheiten (25 = 1 angezeigter Punkt).</summary>
        internal const int VarietyBonusFifthType = 25;
        internal const string SaveId = "xCara.Honey.Food";
        private const string SaveEntry = "food";
        // 0.4.0 (Satzversion 2, Mindestleser 1): "Honig nicht essen" je Spieler, 8 Byte (Spieler 1..8, 0/1).
        // Version-1-Stände haben den Eintrag nicht → alle essen Honig.
        private const string ForbiddenEntry = "forbidden";

        internal const int GameStateRva = 0x366C210;
        internal const int BuildingManagerRva = 0x64CCBB0;
        internal const int BuildingLoopRva = 0xC60F0;
        internal const int SubtractRva = 0xB7D80;
        internal const int TotalsSiteRva = 0xCE1AD, TotalsSiteLength = 12;
        internal const int TypesRva = 0xCB9D0, TypesLength = 763;
        internal const int EatSiteRva = 0xCEE38, EatSiteLength = 148;
        internal const int GuardRva = 0xCEE32, GuardLength = 6;
        internal const int ContinuationRva = 0xCEECC, ContinuationLength = 22;

        // SHA-256 der Originalbytes (aus der Datei des geprüften Builds; Spannen ohne Relokationen).
        private const string TotalsSha = "2D8345002740DC950ED3AE91865232B841F527DD848A4937BF8932307FCAE55A";
        private const string TypesSha = "80E3E0D60A33024785C58422D65A0E3802CDD4D3A6F4FBAFA1FDCD1AFD80A96F";
        private const string EatSha = "B132D92ABC37985B656AF2DF2A6A19236612E187DCE287A9E815AE3C79FF8FF4";
        private const string GuardSha = "41EE10E94E5F1EE7BD865797F66A18BF3CB10252470F78DC8FEF2B87CBA48273";
        private const string ContinuationSha = "E10B8B594CD021922EAE6EBFB904E52E131420AA14BD66F7641A490EFF9CC246";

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

        /// <summary>Mehrspieler-Einigung "honey-food-…" (Merkmals-ID enthält den Vielfaltszuschlag).</summary>
        internal static readonly Admission Admission = new Admission(Plugin.Guid, () => _ready && Honig.IsActive);

        private static long _image;
        private static byte* _data;            // Datenblock (HonigEssenStubs), Prozesslebensdauer
        private static volatile bool _patched, _ready;
        private static object _engine;
        private static bool _debug;
        private static IDisposable _popularity;
        private static IMissionLifecycleCapability _lifecycle;

        // Spielstand: beim Laden gelesen (Archiv-Thread), im ersten zugelassenen Tick der Sitzung eingesetzt.
        private sealed class Saved { public long Session; public int[] Debt = new int[9], TrueTypes = new int[9], Forbidden = new int[9]; }
        private static Saved _pending;

        // Nur im Simulations-Tick benutzt:
        private static int _ticksSinceLog;
        private static long _withdrawn, _forgiven;
        private static int _minWithdrawn, _minForgiven;
        private static string _lastFailure;
        private static bool _warnedMonitor, _warnedFailure;

        private struct Store { public int Id, Owner; }
        private struct Lot { public int Id, Quantity; public NativeStorageSnapshot Snapshot; }
        private static readonly List<Store> Granaries = new List<Store>();
        private static readonly List<Lot> Lots = new List<Lot>();
        private static readonly Comparison<Lot> SmallestFirst = (x, y) =>
            x.Quantity != y.Quantity ? x.Quantity.CompareTo(y.Quantity) : x.Id.CompareTo(y.Id);

        internal static bool IsPatched => _patched;
        /// <summary>Installiert, gestartet und für die laufende Mission zugelassen.</summary>
        internal static bool IsActive => _ready && Admission.Active;

        // ---------------------------------------------------------------- native Installation (LibraryLoaded)

        /// <summary>Prüft, registriert und schreibt P1–P3 atomar. Nur nach erfolgreichem NativePatches.TryApply
        /// und vor der ersten Mission. False = nichts geschrieben (eigener Speicher wieder frei), Spiel isst wie Vanilla.</summary>
        internal static bool TryInstall(string ownerGuid, IntPtr module, out string summary, out string refusal)
        {
            summary = null;
            refusal = null;
            if (!NativePatches.ImageVerified) { refusal = "DLL-Hash/Bienenstock-Patches nicht bestätigt."; return false; }
            if (module == IntPtr.Zero) { refusal = "CrusaderDE.dll-Modul nicht verfügbar."; return false; }
            long image = module.ToInt64();

            var checks = new[]
            {
                (Rva: TotalsSiteRva, Length: TotalsSiteLength, Sha: TotalsSha),
                (Rva: TypesRva, Length: TypesLength, Sha: TypesSha),
                (Rva: EatSiteRva, Length: EatSiteLength, Sha: EatSha),
                (Rva: GuardRva, Length: GuardLength, Sha: GuardSha),
                (Rva: ContinuationRva, Length: ContinuationLength, Sha: ContinuationSha),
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

            // Code- und Datenseite (beliebige Adresse: alle Einsprünge sind absolute MOV RAX/JMP|CALL RAX).
            IntPtr block = VirtualAlloc(IntPtr.Zero, new UIntPtr(0x2000), 0x3000 /* COMMIT|RESERVE */, 0x04 /* RW */);
            if (block == IntPtr.Zero) { refusal = $"VirtualAlloc fehlgeschlagen (Fehler {Marshal.GetLastWin32Error()})."; return false; }
            IntPtr table = IntPtr.Zero;
            bool claimed = false, published = false;
            var original = new List<(int Rva, byte[] Bytes)>();
            try
            {
                ulong codeBase = (ulong)block.ToInt64();
                byte* data = (byte*)block + 0x1000;   // vom System genullt

                HonigEssenStubs.Code code = HonigEssenStubs.Build(codeBase, new HonigEssenStubs.Targets
                {
                    G = (ulong)(image + GameStateRva),
                    BuildingManager = (ulong)(image + BuildingManagerRva),
                    BuildingLoop = (ulong)(image + BuildingLoopRva),
                    Subtract = (ulong)(image + SubtractRva),
                    Continuation = (ulong)(image + ContinuationRva),
                    Data = (ulong)data,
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

                var writes = new[]
                {
                    // P3 vor P2 vor P1 (vor der ersten Mission läuft ohnehin kein Schritt).
                    (Rva: EatSiteRva, Patched: HonigEssenStubs.EatSitePatch(code.EatEntry, EatSiteLength)),
                    (Rva: TypesRva, Patched: HonigEssenStubs.AbsoluteBranch(code.TypesEntry, jmp: true)),
                    (Rva: TotalsSiteRva, Patched: HonigEssenStubs.AbsoluteBranch(code.TotalsEntry, jmp: false)),
                };
                var spans = new List<NativeSiteSpan>
                {
                    new NativeSiteSpan(TotalsSiteRva, TotalsSiteLength, NativeSiteMode.Exclusive, TotalsSha),
                    new NativeSiteSpan(TypesRva, TypesLength, NativeSiteMode.Exclusive, TypesSha),
                    new NativeSiteSpan(EatSiteRva, EatSiteLength, NativeSiteMode.Exclusive, EatSha),
                    new NativeSiteSpan(GuardRva, GuardLength, NativeSiteMode.Observe, GuardSha),
                    new NativeSiteSpan(ContinuationRva, ContinuationLength, NativeSiteMode.Observe, ContinuationSha),
                    new NativeSiteSpan(BuildingLoopRva, 1, NativeSiteMode.CallOnly),
                    new NativeSiteSpan(SubtractRva, 1, NativeSiteMode.CallOnly),
                };
                NativeSiteRegistrationResult claim = NativeSiteRegistry.Register(ownerGuid, SiteGroupName, spans);
                if (!claim.Succeeded) throw new InvalidOperationException($"NativeSiteRegistry hat abgelehnt ({claim.Status}): {claim.Reason}");
                claimed = true;

                foreach (var w in writes)
                {
                    original.Add((w.Rva, NativePatches.Read(image + w.Rva, w.Patched.Length)));
                    NativePatches.Write(image + w.Rva, w.Patched);
                    if (!NativePatches.Equal(NativePatches.Read(image + w.Rva, w.Patched.Length), w.Patched))
                        throw new InvalidOperationException($"RVA 0x{w.Rva:X}: Rücklesen stimmt nicht.");
                }
                published = true;

                _image = image;
                _data = data;
                _patched = true;
                summary = $"P1 0x{TotalsSiteRva:X} (Gesamtvorrat), P2 0x{TypesRva:X} (Sorten), P3 0x{EatSiteRva:X} (Fünfer-Rotation); " +
                          $"Stubs {code.CodeLength} Byte + Entbindungsdaten bei 0x{codeBase:X}, registriert als '{SiteGroupName}'.";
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
                    foreach (var o in original) { try { NativePatches.Write(image + o.Rva, o.Bytes); } catch { /* best effort */ } }
                    if (original.Count > 0) refusal += " Originalbytes wiederhergestellt.";
                    if (claimed) NativeSiteRegistry.Unregister(ownerGuid, SiteGroupName);
                    if (table != IntPtr.Zero) RtlDeleteFunctionTable(table);
                    VirtualFree(block, UIntPtr.Zero, 0x8000 /* MEM_RELEASE */);
                }
            }
        }

        // ---------------------------------------------------------------- Startregistrierungen (Unity-Thread)

        /// <summary>Spielstand-Eintrag (Schuld, wahre Vielfalt). Immer registrieren (alle Rechner gleich), in Awake.</summary>
        internal static void RegisterSaveData()
        {
            var registration = new VersionedSaveDataRegistration(Plugin.Guid, SaveId, currentVersion: 2, minimumReaderVersion: 1,
                knownEntries: new[] { SaveEntry, ForbiddenEntry }, capture: Capture, loaded: Loaded)
            { SimulationRelevant = true };
            if (!VersionedSaveData.TryRegister(registration, out _, out string reason))
                Plugin.Log.LogWarning("Honig essen: Spielstand-Eintrag nicht registriert (Schuld/Vielfalt gehen beim Laden verloren): " + reason);
        }

        // Speicher-Thread. "food": 8 × Schuld + 8 × wahre Vielfalt (Spieler 1..8, Int32 LE); "forbidden": 8 × 0/1.
        private static bool Capture(VersionedSaveWriter writer)
        {
            var bytes = new byte[64];
            var forbidden = new byte[8];
            // Kein Engine-Lock hier (Speicher-Thread; ein Warten auf den Simulationsthread könnte verklemmen). Gespeichert
            // wird zwischen zwei Schritten; die Werte schreibt nur der Simulationsthread (einzelne Int32).
            if (_data != null && IsActive)
                for (int p = 1; p <= 8; p++)
                {
                    Put(bytes, (p - 1) * 4, Volatile.Read(ref *(Field(HonigEssenStubs.Debt) + p)));
                    Put(bytes, 32 + (p - 1) * 4, Volatile.Read(ref *(Field(HonigEssenStubs.TrueTypes) + p)));
                    forbidden[p - 1] = Volatile.Read(ref *(Field(HonigEssenStubs.Forbidden) + p)) != 0 ? (byte)1 : (byte)0;
                }
            writer.Write(SaveEntry, bytes);
            writer.Write(ForbiddenEntry, forbidden);
            return true;
        }

        private static void Put(byte[] b, int at, int v) { for (int i = 0; i < 4; i++) b[at + i] = (byte)(v >> (8 * i)); }
        private static int Get(byte[] b, int at) => b[at] | b[at + 1] << 8 | b[at + 2] << 16 | b[at + 3] << 24;

        // Ende jeder Archiv-Ladung (Post). Nur merken; eingesetzt wird im ersten Tick der passenden Sitzung.
        private static void Loaded(VersionedSaveLoad load)
        {
            Saved saved = null;
            if (load.Status == VersionedSaveLoadStatus.Restored && load.Entries.TryGetValue(SaveEntry, out byte[] bytes) && bytes?.Length == 64)
            {
                saved = new Saved { Session = load.MissionSessionId };
                for (int p = 1; p <= 8; p++)
                {
                    saved.Debt[p] = Math.Max(0, Get(bytes, (p - 1) * 4));
                    saved.TrueTypes[p] = Math.Max(0, Math.Min(5, Get(bytes, 32 + (p - 1) * 4)));
                }
                if (load.Entries.TryGetValue(ForbiddenEntry, out byte[] flags) && flags?.Length == 8)
                    for (int p = 1; p <= 8; p++) saved.Forbidden[p] = flags[p - 1] != 0 ? 1 : 0;
            }
            Volatile.Write(ref _pending, saved);
        }

        /// <summary>Lebenszyklus (vom gemeinsamen Beobachter in Plugin): erste Initialisierung einer Sitzung / Ende.</summary>
        internal static void OnInitialization(MissionLifecycleNotification n)
        {
            if (Admission.OnInitialization(n)) Reset();
        }

        internal static void OnEnd(MissionLifecycleNotification n)
        {
            Admission.OnEnd(n);
            Reset();
        }

        // ---------------------------------------------------------------- Laufzeit (Unity-Thread nach Honig.TryStart)

        internal static bool TryStart(ModApiClient api, object engineMonitor, bool debug, out string reason)
        {
            _engine = engineMonitor;
            _debug = debug;
            if (!_patched) { reason = "native Stellen nicht aktiv."; return false; }
            if (!Honig.IsActive || Honig.Good == null) { reason = "Honigproduktion nicht aktiv (kein Honig-Gut)."; return false; }
            if (_engine == null) { reason = "Engine-Monitor nicht verfügbar."; return false; }
            if (!api.TryGetMissionLifecycle(out _lifecycle, out NativeCapabilityDiagnostic diag))
            {
                reason = $"Missions-Lebenszyklus nicht verfügbar ({diag?.State}): {diag?.Reason}";
                return false;
            }
            if (!SimulationTickEvents.TryRegister(Plugin.Guid, "honey-food", OnTick, out reason, order: 10))
            {
                reason = "SimulationTickEvents nicht registriert: " + reason;
                return false;
            }
            try { _popularity = PlayerR3EventHooks.OnPlayerCalculatePopularity.Observable.Subscribe(OnPopularity); }
            catch (Exception e)
            {
                reason = "OnPlayerCalculatePopularity nicht abonniert: " + e.Message;
                return false;
            }
            _ready = true;
            reason = string.Empty;
            return true;
        }

        /// <summary>Missionsgrenze: Startwert des Datenblocks = 0. Unter dem Engine-Monitor, damit kein Simulationsschritt
        /// (etwa der Abschlussschritt nach dem Laden) halb zurückgesetzte Werte sieht.</summary>
        private static void Reset()
        {
            if (_data == null) return;
            object gate = _engine;
            if (gate != null) Monitor.Enter(gate);
            try
            {
                for (int i = 0; i < HonigEssenStubs.DataSize; i += 4) *(int*)(_data + i) = 0;
                Interlocked.Exchange(ref _ticksSinceLog, 0);
            }
            finally { if (gate != null) Monitor.Exit(gate); }
        }

        private static int* Field(int offset) => (int*)(_data + offset);
        private static byte* Record(int player) =>
            (byte*)(_image + GameStateRva + HonigEssenStubs.RecordsFromG + (long)player * HonigEssenStubs.Stride);
        private static bool IsActivePlayer(byte* rec) =>
            *(int*)(rec + HonigEssenStubs.ActiveA) > 0 && *(int*)(rec + HonigEssenStubs.ActiveB) > 0;

        // Simulations-Thread, Native-Tick-Kontext (Engine-Monitor, Mutationsautorität auch im Mehrspieler).
        private static void OnTick(int tick)
        {
            if (!IsActive) return;
            if (!Monitor.IsEntered(_engine))
            {
                if (!_warnedMonitor) { _warnedMonitor = true; Plugin.Log.LogWarning("Honig essen: Tick ohne Engine-Monitor – ausgesetzt (einmalige Meldung)."); }
                Fault("Tick ohne Engine-Monitor");
                return;
            }

            // Gespeicherte Schuld/Vielfalt der geladenen Sitzung genau einmal einsetzen (alle Peers laden denselben Stand).
            Saved saved = Interlocked.Exchange(ref _pending, null);
            if (saved != null && saved.Session != 0 && saved.Session != (_lifecycle?.Current?.SessionId ?? 0)) saved = null;
            if (saved != null)
                for (int p = 1; p <= 8; p++)
                {
                    *(Field(HonigEssenStubs.Debt) + p) += saved.Debt[p];
                    *(Field(HonigEssenStubs.Forbidden) + p) = saved.Forbidden[p];
                }

            bool scanned = false;
            for (int p = 1; p <= 8; p++)
            {
                byte* rec = Record(p);
                int* debt = Field(HonigEssenStubs.Debt) + p;
                int* edible = Field(HonigEssenStubs.Edible) + p;
                if (!IsActivePlayer(rec))
                {
                    *edible = 0;   // inaktive Spieler essen nicht; Schuld bleibt bis zur nächsten aktiven Abrechnung
                    continue;
                }

                if (*debt > 0)
                {
                    if (!scanned) { ScanGranaries(); scanned = true; }
                    *debt -= Withdraw(p, *debt);
                }

                int stock = Honig.Good.TryGetStock(p, out GoodsBalance balance, out string reason) ? balance.Quantity : -1;
                if (stock < 0)
                {
                    NoteFailure("Bestand Spieler " + p + ": " + reason);
                    *edible = 0;   // Einzelspieler: Honig zählt diesen Schritt nicht; Mehrspieler: Welt wird gestoppt
                }
                else
                {
                    if (*debt > stock)
                    {
                        // Honig ist mit seinem Kornspeicher verschwunden (Abriss/Eroberung): Schuld verfällt.
                        int lost = *debt - stock;
                        _forgiven += lost; _minForgiven += lost;
                        *debt = stock;
                    }
                    // "Honig nicht essen": nichts essbar → zählt weder als Sorte (P2) noch zum Vorrat (P1), P3 überspringt ihn.
                    *edible = *(Field(HonigEssenStubs.Forbidden) + p) != 0 ? 0 : stock - *debt;
                }

                if (saved != null)
                {
                    // Vielfalt wie beim Speichern, solange seither kein Essereignis sie geändert hat.
                    int was = saved.TrueTypes[p], variety = *(int*)(rec + HonigEssenStubs.VarietyField);
                    if (variety == Math.Min(was, 4) && (was < 5 || *edible > 0))
                        *(Field(HonigEssenStubs.TrueTypes) + p) = was;
                }

                // Sorten neu (= P2 mit frischem Edible), damit die Beliebtheit dieses Schritts – auch direkt nach dem
                // Laden – den aktuellen Honig sieht. Bestände 0x208C.. stammen noch aus dem Vorschritt (Reset erst in CC7D0).
                int count = 0;
                for (int i = 0; i < 4; i++) if (*(int*)(rec + HonigEssenStubs.StockBread + 4 * i) > 0) count++;
                if (*edible > 0) count++;
                *(int*)(rec + HonigEssenStubs.TypesField) = count;
                *(Field(HonigEssenStubs.Types) + p) = count;
            }

            if (_debug && ++_ticksSinceLog >= 60 * Honig.TicksPerSecond)
            {
                _ticksSinceLog = 0;
                var sb = new StringBuilder("Honig essen (letzte Spielminute): entnommen ").Append(_minWithdrawn)
                    .Append(", verfallen ").Append(_minForgiven).Append("; je Spieler gegessen/Schuld/essbar/Sorten:");
                bool any = false;
                for (int p = 1; p <= 8; p++)
                {
                    int eaten = *(Field(HonigEssenStubs.Eaten) + p), d = *(Field(HonigEssenStubs.Debt) + p), e = *(Field(HonigEssenStubs.Edible) + p);
                    if (eaten == 0 && d == 0 && e == 0) continue;
                    any = true;
                    sb.Append(' ').Append(p).Append('=').Append(eaten).Append('/').Append(d).Append('/').Append(e)
                      .Append('/').Append(*(Field(HonigEssenStubs.Types) + p));
                }
                if (_lastFailure != null) sb.Append("; letzter Fehler: ").Append(_lastFailure);
                if (any || _minWithdrawn > 0 || _lastFailure != null) Plugin.Log.LogInfo(sb.ToString());
                _minWithdrawn = _minForgiven = 0;
                _lastFailure = null;
            }
        }

        // Lebende Kornspeicher aller Spieler, aufsteigende Gebäude-ID.
        private static void ScanGranaries()
        {
            Granaries.Clear();
            Span<GameBuilding> buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            fixed (GameBuilding* first = buildings)
            {
                for (int index = 0; index < buildings.Length; index++)
                {
                    GameBuilding* b = first + index;
                    if (b->r_GlobalId == 0 || b->r_AliveState != AliveState.IsAlive) continue;
                    if (b->r_BuildingType != eStructs.STRUCT_GRANARY) continue;
                    int owner = b->r_PlayerIdOwner;
                    if (owner >= 1 && owner <= 8) Granaries.Add(new Store { Id = index + 1, Owner = owner });
                }
            }
        }

        // Entnimmt bis zu 'amount' Honig des Spielers, kleinster Bestand zuerst, dann kleinste ID (wie 0xB7D80).
        private static int Withdraw(int player, int amount)
        {
            Lots.Clear();
            foreach (Store s in Granaries)
            {
                if (s.Owner != player) continue;
                if (!Honig.Storage.TryObserve(s.Id, out NativeStorageSnapshot snap, out string reason)) { NoteFailure("Beobachten " + s.Id + ": " + reason); continue; }
                if (snap.Pool != NativeStoragePool.Granary || snap.PlayerId != player) continue;
                if (!Honig.Good.TryGetQuantity(snap, out int q, out reason)) { NoteFailure("Menge " + s.Id + ": " + reason); continue; }
                if (q > 0) Lots.Add(new Lot { Id = s.Id, Quantity = q, Snapshot = snap });
            }
            Lots.Sort(SmallestFirst);
            int remaining = amount;
            foreach (Lot lot in Lots)
            {
                int take = Math.Min(remaining, lot.Quantity);
                if (Honig.TryExchangeHoney(lot.Snapshot, -take, out GoodsTransactionStatus status, out string reason) &&
                    status == GoodsTransactionStatus.Applied)
                {
                    remaining -= take;
                    _withdrawn += take; _minWithdrawn += take;
                    if (remaining == 0) break;
                }
                else NoteFailure("Entnahme aus " + lot.Id + ": " + status + " " + reason);
            }
            return amount - remaining;
        }

        // SE-Beliebtheit (Simulation, alle Peers). Route A: nativ höchstens 4 Sorten; bei fünf Sorten +25 obendrauf.
        private static void OnPopularity(PlayerCalculatePopularityEventArgs e)
        {
            try
            {
                if (!IsActive || e == null) return;
                int p = e.PlayerId;
                if (p < 1 || p > 8) return;
                byte* rec = Record(p);
                int bonus = *(Field(HonigEssenStubs.TrueTypes) + p) >= 5 && *(int*)(rec + HonigEssenStubs.VarietyField) == 4
                    ? VarietyBonusFifthType : 0;
                *(Field(HonigEssenStubs.LastBonus) + p) = bonus;
                if (bonus == 0) return;
                e.Popularity += bonus;
                *(int*)(rec + HonigEssenStubs.RationsPopField) += bonus;   // Rationen+Vielfalt-Anteil für Bericht/HUD
            }
            catch (Exception ex) { NoteFailure("Beliebtheit: " + ex.Message); }
        }

        // Jeder Lese-/Entnahmefehler kann Peers trennen: im Mehrspieler die Welt über APIShared stoppen
        // (im Einzelspieler ist ReportFault wirkungslos; dort bleibt die Protokollzeile).
        private static void NoteFailure(string text)
        {
            _lastFailure = text;
            Fault(text);
            if (!_warnedFailure)
            {
                _warnedFailure = true;
                Plugin.Log.LogWarning("Honig essen: " + text + " (einmalige Meldung; weitere im Debug-Protokoll je Minute).");
            }
        }

        private static void Fault(string text)
        {
            try { SimulationAgreement.ReportFault("BienenstockDE Honig essen: " + text); } catch { /* nie in die Simulation werfen */ }
        }

        // ---------------------------------------------------------------- "Honig nicht essen" (HonigSchalter-Chore)

        /// <summary>Nur aus der authentifizierten Chore (Simulation, alle Peers im selben Schritt). Setzt den Schalter des
        /// verifizierten Absenders; beim Verbieten wird Edible sofort 0, damit P3 im laufenden Schritt keinen Honig mehr isst.
        /// Sorten/Vorrat folgen im nächsten Tick-Callback bzw. P2 (wie bei Vanilla-Nahrungsschaltern, ein Schritt Verzug).</summary>
        internal static void SetForbidden(int player, bool forbid)
        {
            if (_data == null || player < 1 || player > 8) return;
            *(Field(HonigEssenStubs.Forbidden) + player) = forbid ? 1 : 0;
            if (forbid) *(Field(HonigEssenStubs.Edible) + player) = 0;
            Interlocked.Increment(ref _toggles);
        }

        private static long _toggles;
        internal static long ToggleCount => Interlocked.Read(ref _toggles);
        internal static bool IsForbidden(int player) => Read(HonigEssenStubs.Forbidden, player) != 0;

        // ---------------------------------------------------------------- Diagnose (beliebiger Thread, atomare Int32-Lesungen)

        internal static int Read(int field, int player) =>
            _data == null || player < 1 || player > 8 ? 0 : Volatile.Read(ref *(Field(field) + player));
        internal static long Withdrawn => Interlocked.Read(ref _withdrawn);
        internal static long Forgiven => Interlocked.Read(ref _forgiven);
    }
}
