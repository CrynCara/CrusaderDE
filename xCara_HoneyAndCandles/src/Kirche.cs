// Kerzen in Kirchengebäuden – Stufe A (0.7.0): Kerzenvorrat je Kapelle/Kirche/Kathedrale, Verbrauch, längere
// Segensdauer (H1) und höhere Segensabdeckung (H2). Noch ohne Holweg des Priesters (Stufe B) und ohne Lagerware
// (Plan 28): gefüllt wird bis dahin nur über die Test-Quelle (Kerzen.TestVorrat, Chore "church-candles-fill").
//
// Recherche und Adressen: <doc>; Maschinencode und Kontext: KircheStubs.cs.
// Geprüft nur für CrusaderDE.dll SHA-256 FBCB9319…2831E2 (NativePatches.TryVerifyImage ist Pflicht).
//
// Native Stellen (Gruppe "Church.Candles" im APIShared-NativeSiteRegistry, alles oder nichts):
//   Exclusive 0x14ECB2/17 (H1 Segensdauer) und 0xCDC5C/16 (H2 Prozent gesegnet), je JMP [RIP] in KircheStubs.
//   Observe   0x14F39C/15, 0xCDC6C/7, 0xCDCC1/7 (Rücksprungziele) und die Kontextstellen 0x14E503/7, 0x14EC18/9,
//             0xCDB38/10, 0xCDB54/7, 0xCDE10/11 (Registerbelegung, auf der die Stubs beruhen).
//
// Zustand je Gebäude: APIShared BuildingStates, Tabelle "church-candles" (Typen 36/37/38), Spielstand-Eintrag
// "xCara.Candles.Churches": Wert 0 Kerzenvorrat (0..250), Wert 1 Brennfortschritt in Spielsekunden (0..249).
// An Gebäude-ID + GlobalId gebunden; Abriss/Zerstörung = Vorrat verloren (Eintrag inert).
//
// Ablauf je Spielsekunde (SimulationTickEvents "church-candles", Ordnung 20, Native-Tick-Kontext, alle Peers gleich):
//   alle lebenden Kirchengebäude der Spieler 1–8 in aufsteigender ID; brennt (Vorrat > 0 und Priester anwesend
//   +0x1F6 > 0) → Verbrauch nach Größe; danach Datenblock neu: Gid/Duration je brennendem Gebäude (H1), Bonus je
//   Spieler aus dem Anteil brennender Gebäude je Größe (H2). Ohne Kerzen bleibt alles 0 → Stubs exakt Vanilla
//   (KI und Spieler ohne Kerzen merken nichts).
// Laden/Missionsgrenze: Datenblock 0 bei der ersten Initialisierung einer Sitzung und am Ende (unter dem Engine-Monitor).
// Der erste Schritt nach dem Laden läuft ohne vorherigen Tick-Callback und ist daher Vanilla; ab dem ersten Callback
// (gleicher Spielstand auf allen Peers) gilt wieder der gespeicherte Vorrat. Deterministisch: Ganzzahlen, keine Zeit,
// kein Zufall, Einstellungen nur beim Start gelesen und Teil der Einigungs-ID.
// Schwelle 4000 (0x18B1C2, Bauernsuche) bleibt bewusst unverändert, siehe README "Kerzen in Kirchen".
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using APIShared;
using APIShared.Buildings;
using APIShared.NativeSites;
using APIShared.Simulation;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    internal static unsafe class Kirche
    {
        internal const string SiteGroupName = "Church.Candles";
        internal const string TableId = "church-candles";
        internal const string SaveId = "xCara.Candles.Churches";
        internal const int ValueStock = 0, ValueBurn = 1;
        internal const int GameStateRva = 0x366C210;
        private const int MaxStepsPerTick = 3600;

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

        internal static KircheLogic.Settings Settings { get; private set; } = new KircheLogic.Settings();
        private static bool _testFill, _debug;
        private static byte* _data;
        private static long _image;
        private static volatile bool _patched, _active;
        private static object _engine;
        private static IMissionLifecycleCapability _lifecycle;

        internal static BuildingStateTable Table { get; private set; }
        internal static bool IsPatched => _patched;
        internal static bool IsActive => _active;
        internal static bool TestFillConfigured => _testFill;
        /// <summary>Mehrspieler-Einigung "church-candles-…" (alle Werte und der Test-Schalter in der ID).</summary>
        internal static readonly Admission Admission = new Admission(Plugin.Guid, () => _active);
        internal static string FeatureId => $"church-candles-v1-{Settings.Describe()}-t{(_testFill ? 1 : 0)}";
        /// <summary>Test-Füllung erlaubt (Konfiguration, aktiv, für die Mission zugelassen) – auf allen Peers gleich.</summary>
        internal static bool TestFillEnabled => _testFill && _active && Admission.Active;

        // Missionswechsel (Lebenszyklus, beliebiger Thread); sonst nur im Simulations-Tick benutzt.
        private static int _generation;
        private static int _seenGeneration = int.MinValue, _lastTick, _secondsSinceLog;
        private static bool _warnedMonitor;
        private static readonly List<int> PublishedIds = new List<int>();
        private static readonly Dictionary<long, long> ConsumedById = new Dictionary<long, long>();
        private static readonly HashSet<long> LitKeys = new HashSet<long>(), LitNow = new HashSet<long>();
        private static int _minConsumed;

        // Prozesszähler (Diagnose)
        internal static long Consumed, TestFills, TestFillsRejected, LitTransitions, StaleCleared;

        // ---------------------------------------------------------------- Einstellungen (Awake, vor jeder Registrierung)

        internal static void Configure(KircheLogic.Settings settings, bool testFill, bool debug)
        {
            settings.Clamp();
            Settings = settings;
            _testFill = testFill;
            _debug = debug;
        }

        // ---------------------------------------------------------------- native Installation (LibraryLoaded)

        internal static bool TryInstall(string ownerGuid, IntPtr module, out string summary, out string refusal)
        {
            summary = null;
            refusal = null;
            if (module == IntPtr.Zero) { refusal = "CrusaderDE.dll-Modul nicht verfügbar."; return false; }
            if (!NativePatches.TryVerifyImage(module, out refusal)) return false;
            long image = module.ToInt64();

            var checks = new[]
            {
                (Rva: KircheStubs.DurationSiteRva, Length: KircheStubs.DurationSiteLength, Sha: KircheStubs.DurationSiteSha),
                (Rva: KircheStubs.DurationContinuationRva, Length: KircheStubs.DurationContinuationLength, Sha: KircheStubs.DurationContinuationSha),
                (Rva: KircheStubs.CoverageSiteRva, Length: KircheStubs.CoverageSiteLength, Sha: KircheStubs.CoverageSiteSha),
                (Rva: KircheStubs.CoverageNotZeroRva, Length: KircheStubs.CoverageTargetLength, Sha: KircheStubs.CoverageNotZeroSha),
                (Rva: KircheStubs.CoverageZeroRva, Length: KircheStubs.CoverageTargetLength, Sha: KircheStubs.CoverageZeroSha),
                (Rva: KircheStubs.ManagerLeaRva, Length: KircheStubs.ManagerLeaLength, Sha: KircheStubs.ManagerLeaSha),
                (Rva: KircheStubs.TargetLoadRva, Length: KircheStubs.TargetLoadLength, Sha: KircheStubs.TargetLoadSha),
                (Rva: KircheStubs.CursorSetupRva, Length: KircheStubs.CursorSetupLength, Sha: KircheStubs.CursorSetupSha),
                (Rva: KircheStubs.RecordSetupRva, Length: KircheStubs.RecordSetupLength, Sha: KircheStubs.RecordSetupSha),
                (Rva: KircheStubs.CursorStepRva, Length: KircheStubs.CursorStepLength, Sha: KircheStubs.CursorStepSha),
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

            int dataPages = (KircheStubs.DataSize + 0xFFF) & ~0xFFF;
            IntPtr block = VirtualAlloc(IntPtr.Zero, new UIntPtr((uint)(0x1000 + dataPages)), 0x3000, 0x04);
            if (block == IntPtr.Zero) { refusal = $"VirtualAlloc fehlgeschlagen (Fehler {Marshal.GetLastWin32Error()})."; return false; }
            IntPtr table = IntPtr.Zero;
            bool claimed = false, published = false;
            var original = new List<(int Rva, byte[] Bytes)>();
            try
            {
                ulong codeBase = (ulong)block.ToInt64();
                byte* data = (byte*)block + 0x1000;   // vom System genullt = Vanilla
                KircheStubs.Code code = KircheStubs.Build(codeBase, new KircheStubs.Targets
                {
                    CurrentUnit = (ulong)(image + KircheStubs.CurrentUnitRva),
                    DurationContinuation = (ulong)(image + KircheStubs.DurationContinuationRva),
                    CoverageNotZero = (ulong)(image + KircheStubs.CoverageNotZeroRva),
                    CoverageZero = (ulong)(image + KircheStubs.CoverageZeroRva),
                    PlayerCursor = (ulong)(image + KircheStubs.PlayerCursorRva),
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

                var spans = new List<NativeSiteSpan>
                {
                    new NativeSiteSpan(KircheStubs.DurationSiteRva, KircheStubs.DurationSiteLength, NativeSiteMode.Exclusive, KircheStubs.DurationSiteSha),
                    new NativeSiteSpan(KircheStubs.CoverageSiteRva, KircheStubs.CoverageSiteLength, NativeSiteMode.Exclusive, KircheStubs.CoverageSiteSha),
                    new NativeSiteSpan(KircheStubs.DurationContinuationRva, KircheStubs.DurationContinuationLength, NativeSiteMode.Observe, KircheStubs.DurationContinuationSha),
                    new NativeSiteSpan(KircheStubs.CoverageNotZeroRva, KircheStubs.CoverageTargetLength, NativeSiteMode.Observe, KircheStubs.CoverageNotZeroSha),
                    new NativeSiteSpan(KircheStubs.CoverageZeroRva, KircheStubs.CoverageTargetLength, NativeSiteMode.Observe, KircheStubs.CoverageZeroSha),
                    new NativeSiteSpan(KircheStubs.ManagerLeaRva, KircheStubs.ManagerLeaLength, NativeSiteMode.Observe, KircheStubs.ManagerLeaSha),
                    new NativeSiteSpan(KircheStubs.TargetLoadRva, KircheStubs.TargetLoadLength, NativeSiteMode.Observe, KircheStubs.TargetLoadSha),
                    new NativeSiteSpan(KircheStubs.CursorSetupRva, KircheStubs.CursorSetupLength, NativeSiteMode.Observe, KircheStubs.CursorSetupSha),
                    new NativeSiteSpan(KircheStubs.RecordSetupRva, KircheStubs.RecordSetupLength, NativeSiteMode.Observe, KircheStubs.RecordSetupSha),
                    new NativeSiteSpan(KircheStubs.CursorStepRva, KircheStubs.CursorStepLength, NativeSiteMode.Observe, KircheStubs.CursorStepSha),
                };
                NativeSiteRegistrationResult claim = NativeSiteRegistry.Register(ownerGuid, SiteGroupName, spans);
                if (!claim.Succeeded) throw new InvalidOperationException($"NativeSiteRegistry hat abgelehnt ({claim.Status}): {claim.Reason}");
                claimed = true;

                var writes = new[]
                {
                    (Rva: KircheStubs.CoverageSiteRva, Patched: KircheStubs.SitePatch(code.CoverageEntry, KircheStubs.CoverageSiteLength)),
                    (Rva: KircheStubs.DurationSiteRva, Patched: KircheStubs.SitePatch(code.DurationEntry, KircheStubs.DurationSiteLength)),
                };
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
                summary = $"H1 Segensdauer 0x{KircheStubs.DurationSiteRva:X}/{KircheStubs.DurationSiteLength}, H2 Abdeckung 0x{KircheStubs.CoverageSiteRva:X}/{KircheStubs.CoverageSiteLength} " +
                          $"→ Stubs {code.CodeLength} Byte bei 0x{codeBase:X}; registriert als '{SiteGroupName}'.";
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
                    if (!restored) refusal += " Wiederherstellen fehlgeschlagen – Stub bleibt im Speicher (Stelle zeigt evtl. noch darauf).";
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

        // ---------------------------------------------------------------- Laufzeit (Unity-Thread nach APIShared-Bereitschaft)

        internal static bool TryStart(ModApiClient api, out string reason)
        {
            if (!_patched) { reason = "native Stellen nicht aktiv."; return false; }
            if (!api.TryGetNativeWorldReads(out NativeWorldReadClient reads, out NativeCapabilityDiagnostic diag))
            { reason = $"Engine-Monitor nicht verfügbar ({diag?.State}): {diag?.Reason}"; return false; }
            _engine = reads.SyncRoot;
            if (_engine == null) { reason = "Engine-Monitor nicht verfügbar."; return false; }
            if (!api.TryGetMissionLifecycle(out _lifecycle, out diag))
            { reason = $"Missions-Lebenszyklus nicht verfügbar ({diag?.State}): {diag?.Reason}"; return false; }

            var registration = new BuildingStateRegistration(Plugin.Guid, TableId, SaveId,
                new[] { eStructs.STRUCT_CHURCH1, eStructs.STRUCT_CHURCH2, eStructs.STRUCT_CHURCH3 },
                new[]
                {
                    new BuildingStateValue("candle-stock", 250, BuildingStateValueAccess.Simulation),
                    new BuildingStateValue("burn-seconds", 249, BuildingStateValueAccess.Simulation),
                })
            { AcceptsOwnerRequests = () => false };
            if (!BuildingStates.TryRegister(registration, out BuildingStateTable table, out reason))
            { reason = "BuildingStates-Tabelle nicht registriert: " + reason; return false; }
            Table = table;

            if (!SimulationTickEvents.TryRegister(Plugin.Guid, "church-candles", OnTick, out reason, order: 20))
            { reason = "SimulationTickEvents nicht registriert: " + reason; return false; }

            if (!_lifecycle.TryRegisterObserver("church-candles", _ => MissionChanged(),
                    n => { MissionChanged(); Admission.OnEnd(n); Reset(); },
                    n => { if (Admission.OnInitialization(n)) Reset(); }, out diag))
            { reason = $"Missions-Beobachter nicht registriert ({diag?.State}): {diag?.Reason}"; return false; }

            _active = true;
            reason = string.Empty;
            return true;
        }

        private static void MissionChanged()
        {
            Interlocked.Increment(ref _generation);
            ChurchCandleDiagnostics.Publish(null);
        }

        /// <summary>Missionsgrenze: Datenblock (außer Prozesszählern) = 0 → Vanilla. Unter dem Engine-Monitor.</summary>
        private static void Reset()
        {
            if (_data == null) return;
            object gate = _engine;
            if (gate != null) Monitor.Enter(gate);
            try
            {
                for (int i = KircheStubs.Bonus; i < KircheStubs.DataSize; i += 4) *(int*)(_data + i) = 0;
                Interlocked.Exchange(ref _secondsSinceLog, 0);
            }
            finally { if (gate != null) Monitor.Exit(gate); }
        }

        private static int* Field(int offset) => (int*)(_data + offset);
        internal static int ReadField(int offset, int index) => _data == null ? 0 : Volatile.Read(ref *(Field(offset) + index));

        // ---------------------------------------------------------------- Tick (Simulation, alle Peers)

        private struct Church { public int Id, Owner, Size, Stock, Progress, Worker, Present; public uint Gid; public bool Priest; }
        private static readonly List<Church> Churches = new List<Church>();

        private static void OnTick(int tick)
        {
            if (!_active || !Admission.Active || _data == null) return;
            if (!Monitor.IsEntered(_engine))
            {
                if (!_warnedMonitor) { _warnedMonitor = true; Plugin.Log.LogWarning("Kirchen-Kerzen: Tick ohne Engine-Monitor – ausgesetzt (einmalige Meldung)."); }
                return;
            }
            int generation = Volatile.Read(ref _generation);
            if (generation != _seenGeneration)
            {
                // Erster Tick der Mission/des Spielstands: Basis fassen, nichts verbrennen, Datenblock aus dem Stand füllen.
                _seenGeneration = generation;
                _lastTick = tick;
                _secondsSinceLog = _minConsumed = 0;
                ConsumedById.Clear();   // PublishedIds bleiben: Step löscht deren Einträge zuerst (falls kein Reset lief)
                LitKeys.Clear();
                Step(0, tick);
                return;
            }
            if (!SimulationClock.TryGetElapsedTicks(_lastTick, tick, out int elapsed)) { _lastTick = tick; return; }
            long steps = KircheLogic.SecondBoundaries(_lastTick, elapsed);
            _lastTick = tick;
            if (steps <= 0) return;
            Step((int)Math.Min(steps, MaxStepsPerTick), tick);
        }

        private static long Key(int id, uint gid) => ((long)id << 32) | gid;

        private static void Step(int seconds, int tick)
        {
            KircheLogic.Settings s = Settings;
            Churches.Clear();
            var total = new int[9, KircheLogic.Sizes];
            var lit = new int[9, KircheLogic.Sizes];
            Span<GameBuilding> buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            int count = Math.Min(buildings.Length, KircheStubs.MaxBuildingId);
            fixed (GameBuilding* first = buildings)
            {
                for (int index = 0; index < count; index++)
                {
                    GameBuilding* b = first + index;
                    if (b->r_GlobalId == 0 || b->r_AliveState != AliveState.IsAlive) continue;
                    int size = KircheLogic.SizeOf((int)b->r_BuildingType);
                    if (size < 0) continue;
                    int owner = b->r_PlayerIdOwner;
                    if (owner < 1 || owner > 8) continue;
                    var c = new Church { Id = index + 1, Gid = b->r_GlobalId, Owner = owner, Size = size, Priest = PriestPresent(b, index + 1), Worker = b->r_WorkerId_1, Present = b->r_TotalCurrentWorkers };
                    c.Stock = Table.GetValue(c.Id, c.Gid, ValueStock);
                    c.Progress = Table.GetValue(c.Id, c.Gid, ValueBurn);
                    int oldStock = c.Stock, oldProgress = c.Progress;
                    if (c.Stock > s.Capacity[size]) c.Stock = s.Capacity[size];   // Stand mit anderem Höchstvorrat
                    int burned = KircheLogic.Burn(ref c.Stock, ref c.Progress, seconds, s.BurnSeconds[size], c.Priest);
                    if (burned > 0)
                    {
                        Consumed += burned; _minConsumed += burned;
                        long k = Key(c.Id, c.Gid);
                        ConsumedById.TryGetValue(k, out long had);
                        ConsumedById[k] = had + burned;
                    }
                    if (c.Stock != oldStock) Table.TrySetFromSimulation(c.Id, c.Gid, ValueStock, (byte)c.Stock);
                    if (c.Progress != oldProgress) Table.TrySetFromSimulation(c.Id, c.Gid, ValueBurn, (byte)c.Progress);
                    total[owner, size]++;
                    if (KircheLogic.Lit(c.Stock, c.Priest)) lit[owner, size]++;
                    Churches.Add(c);
                }
            }

            SweepStale(buildings);

            // Datenblock für H1/H2 (nur dieser Thread schreibt; die Stubs laufen später im selben Schritt).
            foreach (int id in PublishedIds) { *(Field(KircheStubs.Gid) + id) = 0; *(Field(KircheStubs.Duration) + id) = 0; }
            PublishedIds.Clear();
            LitNow.Clear();
            foreach (Church c in Churches)
            {
                if (!KircheLogic.Lit(c.Stock, c.Priest)) continue;
                *(Field(KircheStubs.Gid) + c.Id) = (int)c.Gid;
                *(Field(KircheStubs.Duration) + c.Id) = KircheLogic.DurationTicks(s.DurationPercent[c.Size]);
                PublishedIds.Add(c.Id);
                LitNow.Add(Key(c.Id, c.Gid));
            }
            var bonus = new int[9];
            var t = new int[KircheLogic.Sizes];
            var l = new int[KircheLogic.Sizes];
            for (int p = 1; p <= 8; p++)
            {
                for (int g = 0; g < KircheLogic.Sizes; g++) { t[g] = total[p, g]; l[g] = lit[p, g]; }
                bonus[p] = KircheLogic.CoverageBonus(t, l, s);
                *(Field(KircheStubs.Bonus) + p) = bonus[p];
            }

            // Übergänge (selten) ins Log; Zähler für die Diagnose.
            foreach (long k in LitNow) if (!LitKeys.Contains(k)) { LitTransitions++; Plugin.Log.LogInfo($"Kirchen-Kerzen: Gebäude {k >> 32} brennt (Kerzen + Priester)."); }
            foreach (long k in LitKeys) if (!LitNow.Contains(k)) { LitTransitions++; Plugin.Log.LogInfo($"Kirchen-Kerzen: Gebäude {k >> 32} brennt nicht mehr (Vorrat leer, Priester fort oder Gebäude weg)."); }
            LitKeys.Clear();
            foreach (long k in LitNow) LitKeys.Add(k);

            PublishDiagnostics(tick, total, lit, bonus);

            _secondsSinceLog += seconds;
            if (_secondsSinceLog >= 60)
            {
                if (_debug && (Churches.Count > 0 || _minConsumed > 0))
                {
                    var sb = new StringBuilder("Kirchen-Kerzen (letzte Spielminute): verbrannt ").Append(_minConsumed)
                        .Append(", Kirchengebäude ").Append(Churches.Count).Append(", brennend ").Append(PublishedIds.Count)
                        .Append("; Segnungen verlängert/Vanilla gesamt ").Append(ReadField(KircheStubs.Extended, 0)).Append('/')
                        .Append(ReadField(KircheStubs.Vanilla, 0)).Append("; Abdeckung roh→gespeichert (Zuschlag) je Spieler:");
                    for (int p = 1; p <= 8; p++)
                        if (bonus[p] > 0 || ReadField(KircheStubs.Raw, p) > 0)
                            sb.Append(' ').Append(p).Append('=').Append(ReadField(KircheStubs.Raw, p)).Append("→")
                              .Append(ReadField(KircheStubs.Final, p)).Append(" (+").Append(bonus[p]).Append(')');
                    Plugin.Log.LogInfo(sb.ToString());
                }
                _secondsSinceLog = _minConsumed = 0;
            }
        }

        // 0.7.2: Anwesenheitsfeld + lebender Priester in Arbeiterplatz 1 (KircheLogic.PriestPresent). Nur Simulationszustand.
        private static bool PriestPresent(GameBuilding* b, int id)
        {
            int worker = b->r_WorkerId_1;
            bool found = false, alive = false, priest = false;
            int workplace = 0;
            if (b->r_TotalCurrentWorkers > 0 && worker > 0 && GameUnitManagerAPI.Instance.TryGetUnitById(worker, out GameUnit* u) && u != null)
            {
                found = u->r_GlobalId != 0;
                alive = u->r_AliveState == AliveState.IsAlive && u->r_CurrentHealth > 0;
                priest = u->r_UnitChimp == eChimps.CHIMP_TYPE_PRIEST;
                workplace = u->r_LinkedProductionBuildingId;
            }
            return KircheLogic.PriestPresent(b->r_TotalCurrentWorkers, worker, found, alive, priest, workplace, id);
        }

        // 0.7.1 (Abnahme Lauf 1 R8): jede Tabellenzeile mit Werten ≠ 0, zu der kein lebendes Kirchengebäude derselben
        // Identität mehr gehört (Abriss, Zerstörung, ID neu vergeben), wird geleert. Liest die feste native Tabelle
        // (BUILDING_STATE.md "Native layout"), schreibt nur über TrySetFromSimulation mit der GlobalId der Zeile – eine
        // neue Identität auf derselben ID bleibt unberührt. Aufsteigende ID, je Spielsekunde und im ersten Tick nach dem
        // Laden (räumt auch gespeicherte Altzeilen ab); auf allen Peers gleich.
        private static void SweepStale(Span<GameBuilding> buildings)
        {
            BuildingStateTable t = Table;
            if (t == null || t.NativeAddress == 0) return;
            byte* table = (byte*)t.NativeAddress;
            int entries = t.Capacity;
            fixed (GameBuilding* first = buildings)
            {
                for (int id = 1; id < entries; id++)
                {
                    byte* e = table + (long)id * t.EntrySize;
                    uint gid = *(uint*)(e + t.GlobalIdOffset);
                    if (gid == 0) continue;
                    int stock = e[t.ValuesOffset + ValueStock], progress = e[t.ValuesOffset + ValueBurn];
                    if (stock == 0 && progress == 0) continue;
                    bool exists = id <= buildings.Length;
                    GameBuilding* b = exists ? first + (id - 1) : null;
                    bool dead = exists && (b->r_AliveState == AliveState.None || b->r_AliveState == AliveState.MarkedForDeletion);
                    if (!KircheLogic.IsStale(gid, stock, progress, exists, exists ? b->r_GlobalId : 0, exists ? (int)b->r_BuildingType : -1, dead))
                        continue;
                    t.TrySetFromSimulation(id, gid, ValueStock, 0);
                    t.TrySetFromSimulation(id, gid, ValueBurn, 0);
                    StaleCleared++;
                    Plugin.Log.LogInfo($"Kirchen-Kerzen: Gebäude {id} (GlobalId {gid}) existiert nicht mehr als Kirchengebäude – {stock} Kerzen verworfen.");
                }
            }
        }

        private static void PublishDiagnostics(int tick, int[,] total, int[,] lit, int[] bonus)
        {
            var list = new List<ChurchCandleDiagnostics.ChurchInfo>(Churches.Count);
            foreach (Church c in Churches)
            {
                ConsumedById.TryGetValue(Key(c.Id, c.Gid), out long consumed);
                bool on = KircheLogic.Lit(c.Stock, c.Priest);
                list.Add(new ChurchCandleDiagnostics.ChurchInfo(c.Id, c.Gid, c.Owner, KircheLogic.ChapelType + c.Size, c.Stock, c.Progress,
                    Settings.Capacity[c.Size], c.Priest, on, on ? KircheLogic.DurationTicks(Settings.DurationPercent[c.Size]) : KircheStubs.VanillaDuration,
                    consumed, ReadField(KircheStubs.Blessed, c.Id), c.Present, c.Worker));
            }
            var players = new List<ChurchCandleDiagnostics.PlayerInfo>(8);
            for (int p = 1; p <= 8; p++)
            {
                if (total[p, 0] + total[p, 1] + total[p, 2] == 0 && bonus[p] == 0) continue;
                players.Add(new ChurchCandleDiagnostics.PlayerInfo(p, new[] { total[p, 0], total[p, 1], total[p, 2] },
                    new[] { lit[p, 0], lit[p, 1], lit[p, 2] }, bonus[p]));
            }
            ChurchCandleDiagnostics.Publish(new ChurchCandleDiagnostics.Snapshot(tick, list.AsReadOnly(), players.AsReadOnly()));
        }

        // ---------------------------------------------------------------- Test-Quelle (Chore, Simulation, alle Peers)

        /// <summary>Kerzen in ein Kirchengebäude des Absenders legen (amount &gt; 0, bis Höchstvorrat) oder es leeren
        /// (amount == 0). Nur mit Kerzen.TestVorrat und für die Mission zugelassen. Kein Log (Chore-Kontext).</summary>
        internal static void TestFill(int sender, int buildingId, uint globalId, int amount)
        {
            if (!TestFillEnabled || Table == null || amount < 0 || amount > 250) { Interlocked.Increment(ref TestFillsRejected); return; }
            Span<GameBuilding> buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            if (buildingId < 1 || buildingId > KircheStubs.MaxBuildingId || buildingId > buildings.Length) { Interlocked.Increment(ref TestFillsRejected); return; }
            ref GameBuilding b = ref buildings[buildingId - 1];
            int size = KircheLogic.SizeOf((int)b.r_BuildingType);
            if (b.r_GlobalId == 0 || b.r_GlobalId != globalId || b.r_AliveState != AliveState.IsAlive || size < 0 || b.r_PlayerIdOwner != sender)
            { Interlocked.Increment(ref TestFillsRejected); return; }
            int stock = Table.GetValue(buildingId, globalId, ValueStock);
            int progress = Table.GetValue(buildingId, globalId, ValueBurn);
            KircheLogic.Fill(ref stock, ref progress, amount, Settings.Capacity[size]);
            Table.TrySetFromSimulation(buildingId, globalId, ValueStock, (byte)stock);
            Table.TrySetFromSimulation(buildingId, globalId, ValueBurn, (byte)progress);
            Interlocked.Increment(ref TestFills);
        }

        /// <summary>Stufe B (0.9.0): Kerzen, die der Priester aus dem Lager gebracht hat, in den Vorrat legen (bis Höchstvorrat,
        /// Regel wie die Test-Quelle). Nur im Simulations-Tick unter dem Engine-Monitor (Kette-Tick). Rückgabe: angenommen.</summary>
        internal static int Deliver(int buildingId, uint globalId, int amount)
        {
            if (!AcceptsDeliveries || amount <= 0) return 0;
            Span<GameBuilding> buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            if (buildingId < 1 || buildingId > KircheStubs.MaxBuildingId || buildingId > buildings.Length) return 0;
            ref GameBuilding b = ref buildings[buildingId - 1];
            int size = KircheLogic.SizeOf((int)b.r_BuildingType);
            if (b.r_GlobalId == 0 || b.r_GlobalId != globalId || b.r_AliveState != AliveState.IsAlive || size < 0) return 0;
            int stock = Table.GetValue(buildingId, globalId, ValueStock);
            int progress = Table.GetValue(buildingId, globalId, ValueBurn);
            int before = Math.Max(0, stock);
            KircheLogic.Fill(ref stock, ref progress, amount, Settings.Capacity[size]);
            if (!Table.TrySetFromSimulation(buildingId, globalId, ValueStock, (byte)stock)) return 0;
            Table.TrySetFromSimulation(buildingId, globalId, ValueBurn, (byte)progress);
            Interlocked.Increment(ref Deliveries);
            return Math.Max(0, stock - before);
        }

        internal static long Deliveries;

        /// <summary>Kirchen nehmen Lieferungen an (Tabelle gebunden, in dieser Mission zugelassen) – auf allen Peers gleich.</summary>
        internal static bool AcceptsDeliveries => _active && Table != null && Admission.Active;

        /// <summary>Höchstvorrat für einen Gebäudetyp (0 = kein Kirchengebäude).</summary>
        internal static int CapacityOf(int buildingType)
        {
            int size = KircheLogic.SizeOf(buildingType);
            return size < 0 ? 0 : Settings.Capacity[size];
        }

        // ---------------------------------------------------------------- Lesen (jeder Thread)

        internal static int StockOf(int buildingId, uint globalId) => Table == null ? -1 : Table.GetValue(buildingId, globalId, ValueStock);
        internal static int BurnOf(int buildingId, uint globalId) => Table == null ? -1 : Table.GetValue(buildingId, globalId, ValueBurn);

        /// <summary>Spieler-Prozentfeld 0x2240 (r_BlessedCiviliansPercent2) direkt aus dem Spielzustand, jeder Thread.</summary>
        internal static int StoredPercent(int player)
        {
            if (_image == 0 || player < 1 || player > 8) return -1;
            return *(int*)(_image + GameStateRva + KircheStubs.RecordsFromG + (long)player * KircheStubs.PlayerStride + KircheStubs.PercentField);
        }
    }
}
