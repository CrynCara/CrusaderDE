// Kerzenkette (0.8.0): Wachs ins Lager (Imker), Kerzenzieher holt Wachs und bringt Kerzen ins Lager (sichtbarer Brauer).
//
// Waren: zwei eigene Lagerwaren über APIShared NativeStorage-Lagerfelder (privater Stand contrib/native-storage-stockpile,
// 8649a0b): "wachs" (Stapel 48 je 2×2-Feld) und "kerzen" (Stapel 32). Ein Feld hält genau eine Ware; native Waren sehen
// belegte Felder als voll. Aussehen einstellbar (Standard: leeres Feld).
//
// Native Seite: KetteStubs (Trampoline an 10 Aufrufstellen, 2 Inline-Stellen) im APIShared-NativeSiteRegistry als Gruppe
// "CandleChain", alles oder nichts, nur zusammen mit dem Imker (Imker.IsInstalled) und dem Kerzenzieher (Kerzen.Aktiv).
// Code und Daten liegen in einer nahen Reservierung (±2 GB um CrusaderDE.dll, für CALL rel32).
//
// Ablauf (mehrspielersicher):
//   Stubs (Einheiten-Update): lesen nur die Ziel-/Feldtabellen, reservieren Platz/Wachs in der Feldtabelle und zeichnen
//     Brauer-Ereignisse (Wachs entnommen, Kerze abgeliefert) in den Ring. Wachs-Ankünfte des Imkers laufen über den
//     Imker-Ring (ImkerStubs, Art = Wachs).
//   Tick (SimulationTickEvents "candle-chain", Ordnung 5, nach "honey-production"): Ereignisse in Aufzeichnungsreihenfolge
//     per TryExchange buchen (Feld, sonst nächstes passendes Feld, sonst Spieler-Tausch, sonst Puffer des Kerzenziehers),
//     danach je Spielsekunde (und nach Ereignissen) Feld- und Zieltabelle neu aufbauen (Gebäude aufsteigend, Ganzzahlen).
//   Speichern: offene Ereignisse im eigenen Eintrag "xCara.Candles.Chain" (spielrelevant); Puffer/Reste in BuildingStates.
// KI (0.13.0, KI.Kerzenkette): KI-Bienenstöcke liefern Wachs nur, solange die KI einen Kerzenzieher hat (AIV-Mapper 172) und
//   ihr Wachs < KI.WachsHoechstens und ihre Kerzen < KI.KerzenHoechstens liegen (sonst Zeitfenster ohne Ladung, Lager bleibt frei);
//   KI-Kirchen holen Kerzen wie menschliche. Aus = KI exakt wie bis 0.12.0 (kein Wachs, KI-Kirchen holen nie).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using APIShared;
using APIShared.Buildings;
using APIShared.Economy;
using APIShared.Goods;
using APIShared.Multiplayer;
using APIShared.NativeSites;
using APIShared.Savegames;
using APIShared.Simulation;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    internal static unsafe partial class Kette
    {
        internal const string WaxId = "wax", CandleId = "candles";
        internal const int WaxStack = 48, CandleStack = 32;
        internal const string SiteGroupName = "CandleChain";
        internal const string SaveId = "xCara.Candles.Chain";
        private const string PendingEntry = "pending";
        private const int RefreshTicks = 40;

        /// <summary>Einstellungen (beim Start gelesen, im Mehrspieler gleich; alle in der Einigungs-ID).</summary>
        internal sealed class Settings
        {
            public int HoneyPerLoad = 7, WaxPerLoad = 2, HoneySeconds = 43, WaxSeconds = 42, CandlesPerWax = 1;
            public int WaxLookGood, CandleLookGood;          // 0 = leeres Feld, sonst native Ware mit eigenem Lagerbild
            /// <summary>Stufe B (0.9.0): Priester holen Kerzen aus dem Lager für ihre Kirche.</summary>
            public bool PriestFetch = true;
            /// <summary>Holgang, wenn der Kirchenvorrat unter diesem Anteil des Höchstvorrats liegt (Prozent, 10..100).</summary>
            public int FetchBelowPercent = 50;
            /// <summary>0.13.0: KI nutzt die Kette (Wachs mit Obergrenzen, Kirchen holen). Aus = KI wie bis 0.12.0.</summary>
            public bool AiChain = true;
            /// <summary>KI-Wachs nur unter diesen Lagerbeständen (Stück je Spieler); gilt nur für KI ohne Markt.</summary>
            public int AiWaxMax = 48, AiCandleMax = 64;
            /// <summary>0.14.0: KI mit Markt verkauft Wachs/Kerzen über ihrer AIC-Grenze trade_resources_at (wie Eisen/Pech).</summary>
            public bool AiSell = true;
            /// <summary>Verkaufspreis je 5 Stück (wie die Markttabelle), Gold.</summary>
            public int WaxSellPrice = 40, CandleSellPrice = 60;
            /// <summary>Spielsekunden zwischen zwei Verkaufsprüfungen je KI-Spieler.</summary>
            public int AiSellSeconds = 20;
        }

        [DllImport("kernel32", SetLastError = true)]
        private static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr size, uint type, uint protect);
        [DllImport("kernel32", SetLastError = true)]
        private static extern bool VirtualFree(IntPtr address, UIntPtr size, uint freeType);
        [DllImport("kernel32", SetLastError = true)]
        internal static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")]
        private static extern UIntPtr VirtualQuery(IntPtr address, out MemoryInfo info, UIntPtr length);
        [DllImport("kernel32")]
        private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32")]
        private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32")]
        private static extern bool RtlAddFunctionTable(IntPtr functionTable, uint entryCount, ulong baseAddress);
        [DllImport("kernel32")]
        private static extern bool RtlDeleteFunctionTable(IntPtr functionTable);

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryInfo
        {
            public IntPtr BaseAddress, AllocationBase;
            public uint AllocationProtect;
            public IntPtr RegionSize;
            public uint State, Protect, Type;
        }

        private const int CodeSize = 0x2000;
        private static byte* _data;
        private static long _image;
        private static volatile bool _installed, _started, _hiveBound, _candleBound;
        private static Settings _s = new Settings();
        private static object _engine;
        private static IMissionLifecycleCapability _lifecycle;
        private static NativeStockpileGood _wax, _candles;
        private static NativeStorageClient _storage;
        internal static string InstallSummary { get; private set; } = string.Empty;

        internal static bool IsInstalled => _installed;
        /// <summary>Alles bereit (Stellen, Waren, Tabellen) – Bereitschaft für die Mehrspieler-Einigung.</summary>
        internal static bool IsReady => _installed && _started && _hiveBound && _candleBound;
        internal static readonly Admission Admission = new Admission(Plugin.Guid, () => IsReady);
        /// <summary>Kette in dieser Mission zugelassen (Einzelspieler lokal, Mehrspieler per Einigung).</summary>
        internal static bool MissionActive => IsReady && Admission.Active;
        internal static Settings Current => _s;
        internal static NativeStockpileGood Wax => _wax;
        internal static NativeStockpileGood Candles => _candles;
        internal static int WaxNeed => KetteLogic.NeedPerPiece(_s.WaxPerLoad);
        internal static int CandleNeed => KetteLogic.CandlesPerPiece(_s.CandlesPerWax);
        internal static string FeatureId =>
            $"candle-chain-v1-w{WaxStack}.{_s.WaxLookGood}-c{CandleStack}.{_s.CandleLookGood}-h{_s.HoneyPerLoad}.{_s.HoneySeconds}" +
            $"-x{_s.WaxPerLoad}.{_s.WaxSeconds}-k{_s.CandlesPerWax}" + (_s.PriestFetch ? $"-p{_s.FetchBelowPercent}" : "-p0") +
            (_s.AiChain ? $"-ai{_s.AiWaxMax}.{_s.AiCandleMax}" : "-ai0") +
            (_s.AiChain && _s.AiSell ? $"-as{_s.WaxSellPrice}.{_s.CandleSellPrice}.{_s.AiSellSeconds}" : "-as0");

        internal static void Configure(Settings s) { if (s != null) _s = s; }

        /// <summary>Hat der Bienenstock ein Wachs-Ziel in der Zieltabelle (Stand des letzten Kette-Ticks)? Simulationsthread.</summary>
        internal static bool HasWaxTarget(int hive, uint gid)
        {
            if (_data == null || hive < 1 || hive > KetteStubs.MaxBuildingId) return false;
            byte* e = _data + KetteStubs.TargetsOffset + hive * KetteStubs.TargetSize;
            return *(uint*)(e + KetteStubs.TOwnerGid) == gid && *(int*)(e + KetteStubs.TTarget) > 0;
        }

        // 0.8.1, nur Log: einmal je Gebäude und Ursache und Mission.
        private static readonly HashSet<string> LoggedTargets = new HashSet<string>();
        private static void LogOnce(string key, string text) { if (LoggedTargets.Add(key)) Plugin.Log.LogInfo("Kerzenkette: " + text); }

        // ================================================================ native Installation (LibraryLoaded)

        internal static bool TryInstall(string ownerGuid, IntPtr module, out string summary, out string refusal)
        {
            summary = null;
            refusal = null;
            if (!NativePatches.ImageVerified) { refusal = "DLL-Hash/Bienenstock-Patches nicht bestätigt."; return false; }
            if (!Imker.IsInstalled) { refusal = "Imker-Stellen nicht aktiv (Wachs braucht den sichtbaren Imker)."; return false; }
            if (module == IntPtr.Zero) { refusal = "CrusaderDE.dll-Modul nicht verfügbar."; return false; }
            long image = module.ToInt64();
            _aicImage = image;

            // Prüfen: Aufrufstellen (CALL rel32 auf das erwartete Ziel), Inline-Originale, Fortsetzungen, Entbindung des Brauers.
            foreach (KetteStubs.CallSite s in KetteStubs.CallSites)
            {
                long target = KetteStubs.CallTarget(image + s.Rva, NativePatches.Read(image + s.Rva, KetteStubs.CallLength));
                if (target != image + s.Callee)
                {
                    refusal = $"RVA 0x{s.Rva:X}: kein CALL auf 0x{s.Callee:X} (fremder Patch oder anderer Build).";
                    return false;
                }
            }
            if (!NativePatches.Equal(NativePatches.Read(image + KetteStubs.PickupRva, KetteStubs.PickupLength), KetteStubs.PickupOriginal))
            { refusal = $"RVA 0x{KetteStubs.PickupRva:X}: Bytes weichen ab."; return false; }
            if (!NativePatches.Equal(NativePatches.Read(image + KetteStubs.DepositRva, KetteStubs.DepositLength), KetteStubs.DepositOriginal))
            { refusal = $"RVA 0x{KetteStubs.DepositRva:X}: Bytes weichen ab."; return false; }
            foreach (var c in KetteStubs.Continuations)
                if (!NativePatches.Equal(NativePatches.Read(image + c.Rva, c.Bytes.Length), c.Bytes))
                { refusal = $"RVA 0x{c.Rva:X} (Fortsetzung): Bytes weichen ab."; return false; }
            if (!NativePatches.Equal(NativePatches.Read(image + KetteStubs.BrewerUnwindInfoRva, KetteStubs.BrewerUnwindOriginal.Length), KetteStubs.BrewerUnwindOriginal))
            { refusal = "Entbindungsdaten von 0x139950 weichen ab."; return false; }
            if (!NativePatches.Equal(NativePatches.Read(image + KetteStubs.PriestArriveRva, KetteStubs.PriestArriveLength), KetteStubs.PriestArriveOriginal))
            { refusal = $"RVA 0x{KetteStubs.PriestArriveRva:X} (Priester-Ankunft): Bytes weichen ab."; return false; }

            int dataSize = (KetteStubs.DataSize + 0xFFF) & ~0xFFF;
            int total = CodeSize + dataSize;
            IntPtr block = AllocNear(image, total, out string allocReason);
            if (block == IntPtr.Zero) { refusal = "Keine nahe Reservierung (±2 GB) frei: " + allocReason; return false; }
            IntPtr table = IntPtr.Zero;
            bool claimed = false, published = false;
            var original = new List<(int Rva, byte[] Bytes)>();
            try
            {
                ulong codeBase = (ulong)block.ToInt64();
                byte* data = (byte*)block + CodeSize;
                KetteStubs.Code code = KetteStubs.Build(codeBase, new KetteStubs.Targets
                {
                    Data = (ulong)data,
                    FindStoreWithGood = (ulong)(image + KetteStubs.FindStoreWithGoodRva),
                    FindStoreWithRoom = (ulong)(image + KetteStubs.FindStoreWithRoomRva),
                    GranaryRoom = (ulong)(image + KetteStubs.GranaryRoomRva),
                    AddGood = (ulong)(image + KetteStubs.AddGoodRva),
                    StoreValid = (ulong)(image + KetteStubs.StoreValidRva),
                    NeedGranary = (ulong)(image + KetteStubs.NeedGranaryRva),
                    NeedStockpile = (ulong)(image + KetteStubs.NeedStockpileRva),
                    PickupContinue = (ulong)(image + KetteStubs.PickupContinueRva),
                    PickupFail = (ulong)(image + KetteStubs.PickupFailRva),
                    DepositNative = (ulong)(image + KetteStubs.DepositNativeRva),
                    DepositDone = (ulong)(image + KetteStubs.DepositDoneRva),
                    DepositRetry = (ulong)(image + KetteStubs.DepositRetryRva),
                    FindInn = (ulong)(image + KetteStubs.FindInnRva),
                    PriestSkip = (ulong)(image + KetteStubs.PriestDecideSkipRva),
                    PriestDone = (ulong)(image + KetteStubs.PriestDoneRva),
                });
                if (code.Bytes.Length > CodeSize) throw new InvalidOperationException($"Stubs zu groß ({code.Bytes.Length} Byte).");
                Marshal.Copy(code.Bytes, 0, block, code.Bytes.Length);
                if (!VirtualProtect(block, new UIntPtr((uint)CodeSize), 0x20 /* EXECUTE_READ */, out _))
                    throw new InvalidOperationException($"VirtualProtect (Stubs) fehlgeschlagen (Fehler {Marshal.GetLastWin32Error()}).");
                FlushInstructionCache(GetCurrentProcess(), block, new UIntPtr((uint)CodeSize));
                table = block + code.UnwindTableOffset;
                if (!RtlAddFunctionTable(table, (uint)code.UnwindEntryCount, codeBase))
                {
                    table = IntPtr.Zero;
                    throw new InvalidOperationException("RtlAddFunctionTable fehlgeschlagen.");
                }

                // Kopf: feste Adressen, Bedarf je Stück (Einstellungen stehen seit Awake fest). Aktiv/Tabellen bleiben 0.
                *(long*)(data + KetteStubs.CurUnit) = image + KetteStubs.CurrentUnitRva;
                *(long*)(data + KetteStubs.UnitBase) = image + KetteStubs.UnitManagerRva + KetteStubs.UnitRecordBias;
                *(long*)(data + KetteStubs.BuildingBase) = image + KetteStubs.BuildingManagerRva;
                *(int*)(data + KetteStubs.WaxNeed) = WaxNeed;
                *(int*)(data + KetteStubs.CandleNeed) = CandleNeed;

                // Patches vorbereiten (CALL rel32 muss das Trampolin erreichen)
                var writes = new List<(int Rva, byte[] Patched)>();
                foreach (KetteStubs.CallSite s in KetteStubs.CallSites)
                {
                    byte[] p = KetteStubs.CallPatch((ulong)(image + s.Rva), code.CallEntries[s.Rva]);
                    if (p == null) throw new InvalidOperationException($"Trampolin für 0x{s.Rva:X} liegt außerhalb ±2 GB.");
                    writes.Add((s.Rva, p));
                }
                writes.Add((KetteStubs.PickupRva, KetteStubs.JumpPatch(code.PickupEntry, KetteStubs.PickupLength)));
                writes.Add((KetteStubs.DepositRva, KetteStubs.JumpPatch(code.DepositEntry, KetteStubs.DepositLength)));
                byte[] arrive = KetteStubs.PriestArrivePatch((ulong)(image + KetteStubs.PriestArriveRva), code.PriestArriveEntry);
                if (arrive == null) throw new InvalidOperationException("Priester-Ankunfts-Stub liegt außerhalb ±2 GB.");
                writes.Add((KetteStubs.PriestArriveRva, arrive));

                var spans = new List<NativeSiteSpan>();
                foreach (KetteStubs.CallSite s in KetteStubs.CallSites)
                    spans.Add(new NativeSiteSpan(s.Rva, KetteStubs.CallLength, NativeSiteMode.Exclusive,
                        NativePatches.Sha256Hex(NativePatches.Read(image + s.Rva, KetteStubs.CallLength))));
                spans.Add(new NativeSiteSpan(KetteStubs.PickupRva, KetteStubs.PickupLength, NativeSiteMode.Exclusive, NativePatches.Sha256Hex(KetteStubs.PickupOriginal)));
                spans.Add(new NativeSiteSpan(KetteStubs.DepositRva, KetteStubs.DepositLength, NativeSiteMode.Exclusive, NativePatches.Sha256Hex(KetteStubs.DepositOriginal)));
                spans.Add(new NativeSiteSpan(KetteStubs.PriestArriveRva, KetteStubs.PriestArriveLength, NativeSiteMode.Exclusive, NativePatches.Sha256Hex(KetteStubs.PriestArriveOriginal)));
                foreach (var c in KetteStubs.Continuations)
                    spans.Add(new NativeSiteSpan(c.Rva, c.Bytes.Length, NativeSiteMode.Observe, NativePatches.Sha256Hex(c.Bytes)));
                var callees = new SortedSet<int>();
                foreach (KetteStubs.CallSite s in KetteStubs.CallSites) callees.Add(s.Callee);
                callees.Add(KetteStubs.NeedStockpileRva);
                foreach (int rva in callees) spans.Add(new NativeSiteSpan(rva, 1, NativeSiteMode.CallOnly));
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
                _data = data;
                _image = image;
                _installed = true;
                long distance = Math.Abs((long)codeBase - image);
                summary = $"{KetteStubs.CallSites.Length} Aufrufstellen (Milchbauer 0x1371CF/0x1371FA/0x137364/0x137470, Brauer " +
                          $"0x139BC2/0x139D60/0x139D87/0x13A3A4/0x13A5A8/0x13A6C5, Priester 0x{KetteStubs.PriestDecideRva:X}/0x{KetteStubs.PriestRetargetRva:X}) + " +
                          $"Inline 0x{KetteStubs.PickupRva:X}/0x{KetteStubs.DepositRva:X} + Priester-Ankunft 0x{KetteStubs.PriestArriveRva:X}; " +
                          $"Stubs {code.CodeLength} Byte bei 0x{codeBase:X} (Abstand 0x{distance:X}); registriert als '{SiteGroupName}'.";
                InstallSummary = summary;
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
                    if (!restored) refusal += " Wiederherstellen fehlgeschlagen – Stubs bleiben im Speicher.";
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

        /// <summary>Reservierung innerhalb ±2 GB des Moduls (für CALL rel32 von den Aufrufstellen um 0x137000..0x13A700):
        /// freie Bereiche oberhalb des Moduls, dann unterhalb, in 64-KB-Schritten.</summary>
        internal static IntPtr AllocNear(long image, int size, out string reason)
        {
            reason = string.Empty;
            const long Granularity = 0x10000, Reach = 0x7FF00000L - 0x200000L;
            int sizeOfImage = *(int*)(image + *(int*)(image + 0x3C) + 0x50);
            long low = Math.Max(Granularity, image + 0x13A700 - Reach), high = image + 0x137000 + Reach - size;
            long start = (image + sizeOfImage + Granularity - 1) & ~(Granularity - 1);
            foreach (bool up in new[] { true, false })
            {
                long a = up ? start : ((image - size) & ~(Granularity - 1));
                int guard = 0;
                while (a >= low && a <= high && guard++ < 100000)
                {
                    if (VirtualQuery((IntPtr)a, out MemoryInfo mi, (UIntPtr)Marshal.SizeOf(typeof(MemoryInfo))) == UIntPtr.Zero) break;
                    long regionBase = mi.BaseAddress.ToInt64(), regionSize = mi.RegionSize.ToInt64();
                    if (mi.State == 0x10000 /* MEM_FREE */)
                    {
                        long candidate = up ? ((a + Granularity - 1) & ~(Granularity - 1)) : a;
                        if (candidate + size <= regionBase + regionSize && candidate >= regionBase)
                        {
                            IntPtr p = VirtualAlloc((IntPtr)candidate, new UIntPtr((uint)size), 0x3000, 0x04);
                            if (p != IntPtr.Zero) return p;
                        }
                        if (!up && regionSize >= size)
                        {
                            long top = ((regionBase + regionSize - size) & ~(Granularity - 1));
                            if (top >= regionBase && top >= low)
                            {
                                IntPtr p = VirtualAlloc((IntPtr)top, new UIntPtr((uint)size), 0x3000, 0x04);
                                if (p != IntPtr.Zero) return p;
                            }
                        }
                    }
                    a = up ? ((regionBase + regionSize + Granularity - 1) & ~(Granularity - 1)) : ((regionBase - Granularity) & ~(Granularity - 1));
                }
            }
            reason = "VirtualQuery/VirtualAlloc fanden keinen Bereich.";
            return IntPtr.Zero;
        }

        // ================================================================ Start (Unity, nach APIShared-Bereitschaft)

        /// <summary>Lagerwaren registrieren, Tick und Lebenszyklus anmelden. Danach BindHiveTable/BindCandleTable.</summary>
        internal static bool TryStart(ModApiClient api, object engineMonitor, out string reason)
        {
            if (!_installed) { reason = "native Stellen nicht aktiv."; return false; }
            _engine = engineMonitor;
            if (_engine == null) { reason = "Engine-Monitor nicht verfügbar."; return false; }
            if (!api.TryGetMissionLifecycle(out _lifecycle, out NativeCapabilityDiagnostic diag))
            { reason = $"Missions-Lebenszyklus nicht verfügbar ({diag?.State}): {diag?.Reason}"; return false; }
            NativeStorageClient storage = api.NativeStorage;
            _storage = storage;
            var waxOptions = new NativeStockpileGoodOptions { StackSize = WaxStack, Look = Look(_s.WaxLookGood) };
            if (!storage.TryRegisterStockpileGood(WaxId, waxOptions, out _wax, out reason)) { reason = "Lagerware 'wachs' nicht registriert: " + reason; return false; }
            var candleOptions = new NativeStockpileGoodOptions { StackSize = CandleStack, Look = Look(_s.CandleLookGood) };
            if (!storage.TryRegisterStockpileGood(CandleId, candleOptions, out _candles, out reason)) { reason = "Lagerware 'kerzen' nicht registriert: " + reason; return false; }
            if (!SimulationTickEvents.TryRegister(Plugin.Guid, "candle-chain", OnTick, out reason, order: 5))
            { reason = "SimulationTickEvents nicht registriert: " + reason; return false; }
            if (!_lifecycle.TryRegisterObserver("candle-chain", null,
                    n => { MissionEnded(n); Admission.OnEnd(n); },
                    n => { if (Admission.OnInitialization(n)) { ResetRing(); SetActive(); } }, out diag))
            { reason = $"Missions-Beobachter nicht registriert ({diag?.State}): {diag?.Reason}"; return false; }
            _started = true;
            reason = string.Empty;
            return true;
        }

        // 0.9.1 (Entscheidung xCara): Platzhalter folgt dem Füllstand (APIShared VanillaFill, privater Stand 10b80fa).
        // Ohne Mod sieht man den Vanilla-Stapel der Platzhalterware in passender Höhe; mit Mod ersetzt die Stapelgrafik von xCara Core die Bilder.
        private static NativeStockpileLook Look(int good) => good <= 0 ? NativeStockpileLook.EmptyPad : NativeStockpileLook.VanillaFill(good);

        internal static bool BindHiveTable(BuildingStateTable table)
        {
            if (_data == null || table == null || table.EntrySize != KetteStubs.HiveEntrySize || table.Capacity < KetteStubs.Ids ||
                table.GlobalIdOffset != 0 || table.ValuesOffset != 4) return false;
            if (!Imker.SetHiveTable(table.NativeAddress, table.EntrySize)) return false;
            _hiveTable = table;
            Volatile.Write(ref *(long*)(_data + KetteStubs.HiveTable), (long)table.NativeAddress);
            _hiveBound = true;
            return true;
        }

        internal static bool BindCandleTable(BuildingStateTable table)
        {
            if (_data == null || table == null || table.EntrySize != KetteStubs.CandleEntrySize || table.Capacity < KetteStubs.Ids ||
                table.GlobalIdOffset != 0 || table.ValuesOffset != 4) return false;
            _candleTable = table;
            Volatile.Write(ref *(long*)(_data + KetteStubs.CandleTable), (long)table.NativeAddress);
            _candleBound = true;
            return true;
        }

        private static BuildingStateTable _hiveTable, _candleTable;

        // ================================================================ Lebenszyklus

        private static int _generation;
        private static void MissionEnded(MissionLifecycleNotification n)
        {
            Interlocked.Increment(ref _generation);
            ResetRing();
            DiscardSaved(n?.Context?.SessionId ?? 0);
            DiscardSavedFetches(n?.Context?.SessionId ?? 0);
            KetteDiagnostics.Publish(null);
        }

        /// <summary>Missionsgrenze: Ring, Zähler und Aktiv-Schalter leeren (Tabellen werden im ersten Tick neu aufgebaut).</summary>
        private static void ResetRing()
        {
            Interlocked.Increment(ref _generation);
            if (_data == null) return;
            object gate = _engine;
            if (gate != null) Monitor.Enter(gate);
            try
            {
                *(int*)(_data + KetteStubs.Active) = 0;
                for (int i = KetteStubs.Write; i < KetteStubs.RingOffset; i += 4) *(int*)(_data + i) = 0;
                ClearTables();
                for (int i = KetteStubs.PriestsOffset; i < KetteStubs.DataSize; i += 8) *(long*)(_data + i) = 0;
            }
            finally { if (gate != null) Monitor.Exit(gate); }
        }

        /// <summary>Aktiv-Schalter schon vor dem ersten Schritt einer Mission setzen (der erste Schritt nach dem Laden läuft vor
        /// jedem Tick-Callback). Die Tabellen sind dann noch leer: Suchen liefern 0 (Arbeiter wartet), Ankünfte an lebenden,
        /// unbekannten Lagerfeldern werden angenommen und im ersten Tick mit Ausweichzielen gebucht.</summary>
        private static void SetActive()
        {
            if (_data == null) return;
            object gate = _engine;
            if (gate != null) Monitor.Enter(gate);
            try { *(int*)(_data + KetteStubs.Active) = MissionActive ? 1 : 0; }
            finally { if (gate != null) Monitor.Exit(gate); }
        }

        private static void ClearTables()
        {
            for (int i = KetteStubs.TargetsOffset; i < KetteStubs.TablesEnd; i += 8) *(long*)(_data + i) = 0;
        }

        // ================================================================ Tick (Simulation, alle Rechner)

        private static int _seenGeneration = int.MinValue, _lastRefresh;
        private static bool _warnedMonitor, _warnedFault;
        private static readonly List<KetteLogic.Event> Events = new List<KetteLogic.Event>();
        // Zähler (Prozess, Diagnose)
        internal static long WithdrawEvents, WaxWithdrawn, WithdrawFailed, DepositEvents, CandlesBooked, CandlesToBuffer, CandlesLost,
                             CandlesFromBuffer, WaxBooked, WaxToBuffer, WaxLost, WaxFromBuffer, WaxArrivalPieces, Refreshes, ExchangeFailures;
        internal static string LastFailure;

        private static void OnTick(int tick)
        {
            if (!IsReady) return;
            bool active = Admission.Active;
            if (!Monitor.IsEntered(_engine))
            {
                if (!_warnedMonitor) { _warnedMonitor = true; Plugin.Log.LogWarning("Kerzenkette: Tick ohne Engine-Monitor – ausgesetzt (einmalige Meldung)."); }
                return;
            }
            *(int*)(_data + KetteStubs.Active) = active ? 1 : 0;
            bool fetch = active && _s.PriestFetch && Kirche.AcceptsDeliveries;
            *(int*)(_data + KetteStubs.FetchOn) = fetch ? 1 : 0;
            if (!active) return;
            int generation = Volatile.Read(ref _generation);
            bool fresh = generation != _seenGeneration;
            Events.Clear();
            if (fresh)
            {
                _seenGeneration = generation;
                LoggedTargets.Clear();
                _lastAiSell = tick;
                for (int p = 0; p < AiSalesLogged.Length; p++) AiSalesLogged[p] = 0;
                KetteLogic.Event[] saved = TakeSaved(_lifecycle?.Current?.SessionId ?? 0);
                if (saved != null) Events.AddRange(saved);
                RestorePriests(_lifecycle?.Current?.SessionId ?? 0);
            }
            while (KetteLogic.TryDequeue(_data, out KetteLogic.Event e)) Events.Add(e);
            bool second = fresh || unchecked(tick - _lastRefresh) >= RefreshTicks || unchecked(tick - _lastRefresh) < 0;
            if (Events.Count == 0 && !second) return;

            Scan();
            foreach (KetteLogic.Event e in Events)
            {
                if (e.Type == KetteStubs.TypeWithdrawWax) ApplyWithdraw(e);
                else if (e.Type == KetteStubs.TypeDepositCandle) ApplyDeposit(e);
                else if (e.Type == KetteStubs.TypePriestStart) PriestStarted(e);
                else if (e.Type == KetteStubs.TypePriestArrive) PriestArrived(e);
            }
            if (second)
            {
                _lastRefresh = tick;
                FlushCandleBuffers();
                CheckPriests();
            }
            Refresh();
            if (second && AiSell(tick)) Refresh();   // Verkauf auf frischen Beständen, danach Tabellen neu
            if (fetch) WriteChurchTargets();
            if (second) PublishSnapshot(tick);
        }

        // ---- Gebäude (Lagerfelder, Bienenstöcke, Kerzenzieher), aufsteigende ID

        private struct Building { public int Id, Owner, X, Y, Type; public uint Gid; }
        private static readonly List<Building> Sectors = new List<Building>(), Hives = new List<Building>(), Makers = new List<Building>(),
                                               Churches = new List<Building>();
        private static readonly Dictionary<int, NativeStockpileSector> Observed = new Dictionary<int, NativeStockpileSector>();

        private static void Scan()
        {
            Sectors.Clear(); Hives.Clear(); Makers.Clear(); Churches.Clear(); Observed.Clear();
            for (int p = 0; p < HasMarket.Length; p++) HasMarket[p] = false;
            Span<GameBuilding> buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            int n = Math.Min(buildings.Length, KetteStubs.MaxBuildingId);
            fixed (GameBuilding* first = buildings)
            {
                for (int index = 0; index < n; index++)
                {
                    GameBuilding* b = first + index;
                    if (b->r_GlobalId == 0 || b->r_AliveState != AliveState.IsAlive) continue;
                    int owner = b->r_PlayerIdOwner;
                    if (owner < 1 || owner > 8) continue;
                    var e = new Building { Id = index + 1, Owner = owner, X = b->r_TilePositionXBegin, Y = b->r_TilePositionYBegin, Gid = b->r_GlobalId,
                                           Type = (int)b->r_BuildingType };
                    switch (b->r_BuildingType)
                    {
                        case eStructs.STRUCT_GOODS_YARD: Sectors.Add(e); break;
                        case eStructs.STRUCT_TRADEPOST: HasMarket[owner] = true; break;
                        case eStructs.STRUCT_BEE_HIVE: if (_s.AiChain || !IsAi(owner)) Hives.Add(e); break;
                        case eStructs.STRUCT_BREWERS_WORKSHOP:
                            if (_candleTable != null && _candleTable.GetValue(e.Id, e.Gid, Kerzen.ValueState) == KerzenLogic.StateActive) Makers.Add(e);
                            break;
                        default:
                            if (KircheLogic.SizeOf(e.Type) >= 0 && (_s.AiChain || !IsAi(owner))) Churches.Add(e);
                            break;
                    }
                }
            }
        }

        // ---- Für die Stapelgrafik (Unity liest ohne Sperre; je Auffrischung neue Felder)
        private static byte[] _sectorClaims = new byte[KetteStubs.Ids];
        private static int[] _sectorOrigins = new int[KetteStubs.Ids];
        /// <summary>Belegung des Lagerfelds (Gebäude-ID): 1 Wachs, 2 Kerzen, sonst 0. Stand der letzten Auffrischung (Diagnose; Stapelgrafik und
        /// Lager-Panel nutzen die Tabelle von xCara Core).</summary>
        internal static int SectorClaim(int id)
        {
            byte[] c = Volatile.Read(ref _sectorClaims);
            return id >= 1 && id < c.Length ? c[id] : 0;
        }
        internal static int[] ClaimedSectors()
        {
            byte[] c = Volatile.Read(ref _sectorClaims);
            var list = new List<int>();
            for (int i = 1; i < c.Length; i++) if (c[i] != 0) list.Add(i);
            return list.ToArray();
        }
        internal static bool TrySectorOrigin(int id, out int x, out int y)
        {
            int[] o = Volatile.Read(ref _sectorOrigins);
            x = y = 0;
            if (id < 1 || id >= o.Length || o[id] == 0) return false;
            x = o[id] & 0xFFFF; y = o[id] >> 16;
            return true;
        }

        internal static bool IsAi(int player)
        {
            try { return GamePlayerManagerAPI.Instance.IsAIPlayer(player); } catch { return true; }
        }

        // ---- KI-Wachs (0.13.0): Stand der letzten Auffrischung, nur Simulationsthread (Kette-Tick schreibt, Honig-Tick liest).
        private static readonly bool[] AiWaxOk = new bool[9];
        internal static long AiWaxBlockedRefreshes;
        internal static string AiWaxState = "";

        /// <summary>Darf ein Bienenstock dieses Spielers Wachs laden? Menschen immer; KI nur mit KI.Kerzenkette, eigenem
        /// Kerzenzieher und Lagerbeständen unter den Obergrenzen (Stand der letzten Kette-Auffrischung).</summary>
        internal static bool WaxAllowedFor(int player)
        {
            if (player < 1 || player > 8) return false;
            if (!IsAi(player)) return true;
            return _s.AiChain && AiWaxOk[player];
        }

        // ---- KI-Verkauf (0.14.0): wie die native Verkaufsentscheidung FUN_18003ee10 (Kategorie 6 = trade_resources_at, AIC +0xB0):
        // Reserve = trade_resources_at + trade_minimum (AIC +0xC4); liegt der Bestand darüber, verkauft die KI alles über
        // trade_resources_at. Nur mit Markt (Gebäudetyp 26). Je Prüfung höchstens eine Ware (die mit dem größeren Überschuss).
        private const int AicIdRva = 0x379D0D0, PlayerStride = 0x583C, AicArrayRva = 0x404C950, AicStride = 0x5E4;
        private const int AicTradeResourcesAt = 0xB0, AicTradeMinimum = 0xC4;
        private static long _aicImage;
        private static readonly bool[] HasMarket = new bool[9];
        internal static bool MarketOf(int p) => p >= 1 && p <= 8 && HasMarket[p];
        private static readonly int[] AiSalesLogged = new int[9];
        private static int _lastAiSell;
        internal static long AiWaxSold, AiCandlesSold, AiSellGold, AiSales, AiSellFailed, AiSellRuns, AiSellChecks;
        internal static string AiSellLastError = "";

        /// <summary>AIC-Grenze (trade_resources_at) und Mindestüberschuss (trade_minimum) des Spielers; false ohne KI-Lord.</summary>
        internal static bool AicLimits(int player, out int limit, out int minimum)
        {
            limit = minimum = 0;
            if (_aicImage == 0 || player < 1 || player > 8) return false;
            int aic = *(int*)(_aicImage + AicIdRva + (long)player * PlayerStride);
            if (aic < 1 || aic > 64) return false;
            byte* rec = (byte*)(_aicImage + AicArrayRva + (long)(aic - 1) * AicStride);
            limit = Math.Max(0, *(int*)(rec + AicTradeResourcesAt));
            minimum = Math.Max(0, *(int*)(rec + AicTradeMinimum));
            return true;
        }

        private static bool AiSell(int tick)
        {
            bool any = false;
            if (!_s.AiChain || !_s.AiSell) return false;
            int interval = Math.Max(1, _s.AiSellSeconds) * 40;
            if (unchecked(tick - _lastAiSell) < interval && unchecked(tick - _lastAiSell) >= 0) return false;
            _lastAiSell = tick;
            AiSellRuns++;
            for (int p = 1; p <= 8; p++)
            {
                if (!HasMarket[p] || !IsAi(p) || !AicLimits(p, out int limit, out int minimum)) continue;
                int wax = 0, candles = 0;
                foreach (Choice c in Choices) if (c.Owner == p) { wax += c.Wax; candles += c.Candles; }
                int waxOver = wax > limit + minimum ? wax - limit : 0, candleOver = candles > limit + minimum ? candles - limit : 0;
                if (waxOver == 0 && candleOver == 0) continue;
                int kind = waxOver >= candleOver ? 0 : 1;
                NativeStockpileGood good = kind == 0 ? _wax : _candles;
                int qty = kind == 0 ? waxOver : candleOver;
                int price = kind == 0 ? _s.WaxSellPrice : _s.CandleSellPrice;
                int sold = SellFrom(good, p, qty, price, out int gold);
                if (sold <= 0) { AiSellFailed++; continue; }
                AiSales++; AiSellGold += gold; any = true;
                if (kind == 0) AiWaxSold += sold; else AiCandlesSold += sold;
                string name = kind == 0 ? "Wachs" : "Kerzen";
                if (AiSalesLogged[p]++ < 5)
                    Plugin.Log.LogInfo($"Kerzenkette: KI Spieler {p} verkauft {sold} {name} für {gold} Gold " +
                                       $"(Bestand {(kind == 0 ? wax : candles)}, AIC-Grenze trade_resources_at {limit}, trade_minimum {minimum}).");
            }
            return any;
        }

        /// <summary>Bis zu qty Stück der Ware des Spielers verkaufen: erst alles auf einmal, sonst Feld für Feld (aufsteigende ID).
        /// Gold = Stück × Preis / 5 (abgerundet), je Buchung gutgeschrieben. Rückgabe: verkauft.</summary>
        private static int SellFrom(NativeStockpileGood good, int player, int qty, int pricePer5, out int gold)
        {
            gold = 0;
            int all = qty * pricePer5 / 5;
            if (good.TryGetLastSequence(out long last, out _) && last != long.MaxValue &&
                good.TryExchangePlayer(player, last + 1, -qty, all, out GoodsTransactionStatus st, out _) && st == GoodsTransactionStatus.Applied)
            { Observed.Clear(); gold = all; return qty; }
            int sold = 0;
            foreach (Choice c in Choices)
            {
                if (sold >= qty || c.Owner != player) continue;
                int have = good == _wax ? c.Wax : c.Candles;
                if (have <= 0 || !TryObserve(c.Id, out NativeStockpileSector s) || s.GlobalId != c.Gid || !s.IsClaimedBy(good)) continue;
                int n = Math.Min(have, qty - sold), g = n * pricePer5 / 5;
                if (!good.TryGetLastSequence(out last, out _) || last == long.MaxValue) break;
                if (good.TryExchange(s, last + 1, -n, g, out st, out _) && st == GoodsTransactionStatus.Applied)
                { Observed.Remove(s.BuildingId); sold += n; gold += g; }
            }
            return sold;
        }

        private static void UpdateAiWax()
        {
            var parts = new List<string>();
            for (int p = 1; p <= 8; p++)
            {
                AiWaxOk[p] = false;
                if (!_s.AiChain || !IsAi(p)) continue;
                int makers = 0, wax = 0, candles = 0, hives = 0;
                foreach (Building m in Makers) if (m.Owner == p) makers++;
                foreach (Building h in Hives) if (h.Owner == p) hives++;
                foreach (Choice c in Choices) if (c.Owner == p) { wax += c.Wax; candles += c.Candles; }
                if (makers == 0 && hives == 0 && wax == 0 && candles == 0) continue;
                bool sells = _s.AiSell && HasMarket[p] && AicLimits(p, out _, out _);
                bool ok = sells || (makers > 0 && wax < _s.AiWaxMax && candles < _s.AiCandleMax);
                AiWaxOk[p] = ok;
                if (!ok && hives > 0) AiWaxBlockedRefreshes++;
                string why = sells ? "Wachs erlaubt (Markt, Verkauf über AIC-Grenze)" : ok ? "Wachs erlaubt" : makers == 0 ? "kein Kerzenzieher (kein Markt)" :
                             wax >= _s.AiWaxMax ? "Wachs-Obergrenze" : "Kerzen-Obergrenze";
                parts.Add($"P{p}: {why} (Kerzenzieher {makers}, Bienenstöcke {hives}, Wachs {wax}/{_s.AiWaxMax}, Kerzen {candles}/{_s.AiCandleMax})");
                LogOnce("ai" + p + "/" + why, $"KI Spieler {p}: {why} (Kerzenzieher {makers}, Bienenstöcke {hives}, Wachs {wax}/{_s.AiWaxMax}, Kerzen {candles}/{_s.AiCandleMax}).");
            }
            AiWaxState = string.Join("; ", parts);
        }

        private static bool TryObserve(int id, out NativeStockpileSector sector)
        {
            if (Observed.TryGetValue(id, out sector)) return true;
            if (_storage == null || !_storage.TryObserveStockpileSector(id, out sector, out _)) return false;
            Observed[id] = sector;
            return true;
        }

        // ---- Tabellen für die Stubs

        private struct Choice { public int Id, X, Y, Claim, Room, Avail, Candles, Wax; public int Owner; public uint Gid; }
        private static readonly List<Choice> Choices = new List<Choice>();
        private static readonly HashSet<int> ReservedForWax = new HashSet<int>(), ReservedForCandles = new HashSet<int>();

        private static void Refresh()
        {
            Refreshes++;
            ClearTables();
            Observed.Clear();
            Choices.Clear();
            ReservedForWax.Clear();
            ReservedForCandles.Clear();
            var claims = new byte[KetteStubs.Ids];
            var origins = new int[KetteStubs.Ids];
            foreach (Building s in Sectors)
            {
                if (!TryObserve(s.Id, out NativeStockpileSector o) || o.GlobalId != s.Gid) continue;
                int state = o.State == NativeStockpileSectorState.NativeEmpty ? 1 : o.State == NativeStockpileSectorState.Claimed ? 3 : 0;
                bool byWax = o.IsClaimedBy(_wax), byCandle = o.IsClaimedBy(_candles);
                KetteLogic.SectorInfo info = KetteLogic.Classify(state, byWax, byCandle, o.ClaimedQuantity, o.ClaimCapacity, WaxStack, CandleStack);
                byte* e = _data + KetteStubs.SectorsOffset + s.Id * KetteStubs.SectorSize;
                *(uint*)(e + KetteStubs.SGid) = s.Gid;
                *(int*)(e + KetteStubs.SClaim) = info.Claim;
                *(int*)(e + KetteStubs.SRoomWax) = info.RoomWax;
                *(int*)(e + KetteStubs.SRoomCandle) = info.RoomCandle;
                *(int*)(e + KetteStubs.SAvailWax) = info.AvailWax;
                claims[s.Id] = (byte)(info.Claim == KetteStubs.ClaimWax || info.Claim == KetteStubs.ClaimCandle ? info.Claim : 0);
                origins[s.Id] = (s.X & 0xFFFF) | (s.Y << 16);
                Choices.Add(new Choice
                {
                    Id = s.Id, Owner = o.PlayerId, X = o.TileX, Y = o.TileY, Claim = info.Claim, Gid = s.Gid,
                    Room = info.Claim == KetteStubs.ClaimWax ? info.RoomWax : info.Claim == KetteStubs.ClaimCandle ? info.RoomCandle : 0,
                    Avail = info.AvailWax,
                    Candles = info.Claim == KetteStubs.ClaimCandle ? Math.Max(0, o.ClaimedQuantity) : 0,
                    Wax = info.Claim == KetteStubs.ClaimWax ? Math.Max(0, o.ClaimedQuantity) : 0,
                });
            }
            UpdateAiWax();
            Volatile.Write(ref _sectorOrigins, origins);
            Volatile.Write(ref _sectorClaims, claims);
            // Ziele: zuerst die Kerzenzieher (Quelle Wachs, Ziel Kerzen), dann die Bienenstöcke (Ziel Wachs). Freie Felder werden je
            // Ware reserviert, damit Wachs und Kerzen nicht dasselbe leere Feld ansteuern.
            foreach (Building m in Makers)
            {
                int target = Pick(m, KetteStubs.ClaimCandle, CandleNeed, ReservedForCandles, ReservedForWax);
                int source = PickSource(m);
                WriteTarget(m, target, source);
                if (target == 0) LogOnce(m.Gid + "/ct", $"Kerzenzieher {m.Id} (Spieler {m.Owner}) hat kein Lagerfeld für Kerzen (frei oder Kerzen mit Platz). {SectorSummary(m.Owner)}");
                else LogOnce(m.Gid + "/ct+", $"Kerzenzieher {m.Id}: Kerzen-Ziel Lagerfeld {target}.");
                if (source != 0) LogOnce(m.Gid + "/src", $"Kerzenzieher {m.Id}: Wachs-Quelle Lagerfeld {source}.");
            }
            foreach (Building h in Hives)
            {
                if (!WaxAllowedFor(h.Owner)) continue;   // KI über Obergrenze/ohne Kerzenzieher: kein Ziel, kein reserviertes Feld
                int target = Pick(h, KetteStubs.ClaimWax, WaxNeed, ReservedForWax, ReservedForCandles);
                WriteTarget(h, target, 0);
                if (target == 0) LogOnce(h.Gid + "/wt", $"Bienenstock {h.Id} (Spieler {h.Owner}) hat kein Lagerfeld für Wachs (frei oder Wachs mit Platz). {SectorSummary(h.Owner)}");
                else LogOnce(h.Gid + "/wt+", $"Bienenstock {h.Id}: Wachs-Ziel Lagerfeld {target}.");
            }
        }

        private static string SectorSummary(int owner)
        {
            var parts = new List<string>();
            foreach (Choice c in Choices) if (c.Owner == owner) parts.Add(c.Id + ":" + (c.Claim == 0 ? "frei" : c.Claim == 1 ? "Wachs" : c.Claim == 2 ? "Kerzen" : "belegt"));
            int all = 0;
            foreach (Building s in Sectors) if (s.Owner == owner) all++;
            return $"Lagerfelder des Spielers: {all} gefunden, beobachtet [{string.Join(" ", parts)}].";
        }

        private static void WriteTarget(Building b, int target, int source)
        {
            byte* e = _data + KetteStubs.TargetsOffset + b.Id * KetteStubs.TargetSize;
            *(uint*)(e + KetteStubs.TOwnerGid) = b.Gid;
            *(int*)(e + KetteStubs.TTarget) = target;
            *(int*)(e + KetteStubs.TSource) = source;
        }

        // Nächstes Feld des Besitzers (Chebyshev-Abstand zur Gebäudeecke, bei Gleichstand kleinere ID): zuerst eines der Ware mit
        // Platz, sonst ein freies (nicht für die andere Ware reserviertes).
        private static int Pick(Building b, int claim, int need, HashSet<int> mine, HashSet<int> other)
        {
            int best = 0; long bestD = long.MaxValue;
            foreach (Choice c in Choices)
                if (c.Owner == b.Owner && c.Claim == claim && c.Room >= need) Better(c, b, ref best, ref bestD);
            if (best != 0) return best;
            foreach (Choice c in Choices)
                if (c.Owner == b.Owner && c.Claim == KetteStubs.ClaimNone && !other.Contains(c.Id)) Better(c, b, ref best, ref bestD);
            if (best != 0) mine.Add(best);
            return best;
        }

        private static int PickSource(Building b)
        {
            int best = 0; long bestD = long.MaxValue;
            foreach (Choice c in Choices)
                if (c.Owner == b.Owner && c.Claim == KetteStubs.ClaimWax && c.Avail > 0) Better(c, b, ref best, ref bestD);
            return best;
        }

        private static void Better(Choice c, Building b, ref int best, ref long bestD)
        {
            long d = Math.Max(Math.Abs((long)c.X - b.X), Math.Abs((long)c.Y - b.Y));
            if (d < bestD || (d == bestD && c.Id < best)) { best = c.Id; bestD = d; }
        }

        // ---- Buchungen (nur im Tick unter dem Engine-Monitor)

        private static bool Exchange(NativeStockpileGood good, NativeStockpileSector sector, int delta)
        {
            if (!good.TryGetLastSequence(out long last, out string reason) || last == long.MaxValue) { Fail("Sequenz: " + reason); return false; }
            if (good.TryExchange(sector, last + 1, delta, 0, out GoodsTransactionStatus status, out reason) && status == GoodsTransactionStatus.Applied)
            {
                Observed.Remove(sector.BuildingId);
                return true;
            }
            if (status != GoodsTransactionStatus.CapacityExceeded && status != GoodsTransactionStatus.InsufficientStock) Fail($"Feld {sector.BuildingId}: {status} {reason}");
            return false;
        }

        /// <summary>0.16.0 (Basar): im Simulations-Tick unter dem Engine-Monitor?</summary>
        internal static bool InEngine => _engine != null && Monitor.IsEntered(_engine);

        /// <summary>0.16.0 (Basar): Stück einer Lagerware vom Spieler nehmen (alles oder einzeln). Rückgabe: genommen.</summary>
        internal static int TakeFromPlayer(NativeStockpileGood good, int player, int n)
        {
            if (good == null || n <= 0 || !InEngine) return 0;
            if (ExchangePlayer(good, player, -n)) return n;
            int got = 0;
            while (got < n && ExchangePlayer(good, player, -1)) got++;
            return got;
        }

        private static bool ExchangePlayer(NativeStockpileGood good, int player, int delta)
        {
            if (player < 1 || player > 8 || delta == 0) return false;
            if (!good.TryGetLastSequence(out long last, out string reason) || last == long.MaxValue) { Fail("Sequenz: " + reason); return false; }
            if (good.TryExchangePlayer(player, last + 1, delta, 0, out GoodsTransactionStatus status, out reason) && status == GoodsTransactionStatus.Applied)
            {
                Observed.Clear();
                return true;
            }
            if (status != GoodsTransactionStatus.CapacityExceeded && status != GoodsTransactionStatus.InsufficientStock && status != GoodsTransactionStatus.LimitReached)
                Fail($"Spieler {player}: {status} {reason}");
            return false;
        }

        private static void Fail(string text)
        {
            ExchangeFailures++;
            LastFailure = text;
            try { SimulationAgreement.ReportFault("BienenstockDE Kerzenkette: " + text); } catch { /* nie in die Simulation werfen */ }
            if (!_warnedFault) { _warnedFault = true; Plugin.Log.LogWarning("Kerzenkette: " + text + " (einmalige Meldung)."); }
        }

        /// <summary>Bis zu <paramref name="units"/> einer Lagerware einlagern: genanntes Feld (wenn lebend, gleiche GlobalId und
        /// Besitzer), dann das nächste passende Feld von (x, y), dann Spieler-Tausch, zuletzt Stück für Stück. Rückgabe: eingelagert.</summary>
        private static int Put(NativeStockpileGood good, int sectorId, uint sectorGid, int player, int x, int y, int units)
        {
            if (units <= 0 || player < 1 || player > 8) return 0;
            if (sectorId > 0 && TryObserve(sectorId, out NativeStockpileSector s) && s.GlobalId == sectorGid && s.PlayerId == player &&
                (s.IsClaimedBy(good) || s.State == NativeStockpileSectorState.NativeEmpty) && Exchange(good, s, units)) return units;
            if (good.TryFindDepositSector(player, units, x, y, out NativeStockpileSector near, out _) && Exchange(good, near, units)) return units;
            if (ExchangePlayer(good, player, units)) return units;
            int put = 0;
            while (put < units && ExchangePlayer(good, player, 1)) put++;
            return put;
        }

        private static void Tile(int id, out int x, out int y)
        {
            x = y = 0;
            Span<GameBuilding> buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            if (id < 1 || id > buildings.Length) return;
            x = buildings[id - 1].r_TilePositionXBegin; y = buildings[id - 1].r_TilePositionYBegin;
        }

        private static void ApplyWithdraw(KetteLogic.Event e)
        {
            WithdrawEvents++;
            int n = Math.Max(1, e.Amount);
            for (int i = 0; i < n; i++)
            {
                bool done = false;
                if (TryObserve(e.Sector, out NativeStockpileSector s) && s.GlobalId == e.SectorGid && s.PlayerId == e.Player && s.IsClaimedBy(_wax))
                    done = Exchange(_wax, s, -1);
                if (!done)
                {
                    Tile(e.Building, out int x, out int y);
                    if (_wax.TryFindWithdrawSector(e.Player, 1, x, y, out NativeStockpileSector other, out _)) done = Exchange(_wax, other, -1);
                }
                if (!done) done = ExchangePlayer(_wax, e.Player, -1);
                if (done) WaxWithdrawn++; else WithdrawFailed++;   // sehr selten: der Brauer trägt dann ein Stück ohne Gegenbuchung
            }
        }

        private static void ApplyDeposit(KetteLogic.Event e)
        {
            DepositEvents++;
            int units = Math.Max(1, e.Amount) * Math.Max(1, _s.CandlesPerWax);
            Tile(e.Sector, out int x, out int y);
            int put = Put(_candles, e.Sector, e.SectorGid, e.Player, x, y, units);
            CandlesBooked += put;
            int rest = units - put;
            if (rest <= 0) return;
            if (_candleTable != null && MakerAlive(e.Building, e.BuildingGid))
            {
                int buffer = _candleTable.GetValue(e.Building, e.BuildingGid, Kerzen.ValueBuffer);
                int back = Math.Min(rest, 255 - buffer);
                if (back > 0 && _candleTable.TrySetFromSimulation(e.Building, e.BuildingGid, Kerzen.ValueBuffer, (byte)(buffer + back)))
                { CandlesToBuffer += back; rest -= back; }
            }
            CandlesLost += rest;
        }

        private static bool MakerAlive(int id, uint gid)
        {
            foreach (Building m in Makers) if (m.Id == id && m.Gid == gid) return true;
            return false;
        }

        private static void FlushCandleBuffers()
        {
            if (_candleTable == null) return;
            foreach (Building m in Makers)
            {
                int buffer = _candleTable.GetValue(m.Id, m.Gid, Kerzen.ValueBuffer);
                if (buffer <= 0) continue;
                int put = Put(_candles, 0, 0, m.Owner, m.X, m.Y, buffer);
                if (put > 0 && _candleTable.TrySetFromSimulation(m.Id, m.Gid, Kerzen.ValueBuffer, (byte)(buffer - put))) CandlesFromBuffer += put;
            }
        }

        /// <summary>Honig-Tick: Wachs einer Imker-Ankunft einlagern (Feld, an dem der Imker abgeliefert hat, dann Ausweichziele).
        /// Rückgabe: eingelagert. Nur im Simulations-Tick unter dem Engine-Monitor.</summary>
        internal static int DepositWax(int sectorId, uint sectorGid, int player, int x, int y, int units)
        {
            if (!MissionActive || _wax == null || units <= 0) return 0;
            Observed.Clear();
            int put = Put(_wax, sectorId, sectorGid, player, x, y, units);
            WaxBooked += put;
            return put;
        }

        /// <summary>Wachs-Puffer eines Bienenstocks (je Spielsekunde): Spieler-Tausch, nächstes Feld zuerst.</summary>
        internal static int FlushWax(int player, int x, int y, int units)
        {
            if (!MissionActive || _wax == null || units <= 0) return 0;
            Observed.Clear();
            int put = Put(_wax, 0, 0, player, x, y, units);
            WaxFromBuffer += put;
            return put;
        }

        // ---- Diagnose (je Spielsekunde)

        private static void PublishSnapshot(int tick)
        {
            var wax = new int[9];
            var candles = new int[9];
            for (int p = 1; p <= 8; p++)
            {
                wax[p] = _wax.TryGetStock(p, out GoodsBalance w, out _) ? w.Quantity : -1;
                candles[p] = _candles.TryGetStock(p, out GoodsBalance c, out _) ? c.Quantity : -1;
            }
            var sectors = new List<KetteDiagnostics.SectorInfo>();
            foreach (Choice c in Choices)
            {
                int qWax = 0, qCandle = 0;
                if (TryObserve(c.Id, out NativeStockpileSector o))
                {
                    _wax.TryGetQuantity(o, out qWax, out _);
                    _candles.TryGetQuantity(o, out qCandle, out _);
                }
                byte* e = _data + KetteStubs.SectorsOffset + c.Id * KetteStubs.SectorSize;
                sectors.Add(new KetteDiagnostics.SectorInfo(c.Id, c.Owner, c.Claim, qWax, qCandle, *(int*)(e + KetteStubs.SRoomWax),
                    *(int*)(e + KetteStubs.SRoomCandle), *(int*)(e + KetteStubs.SAvailWax)));
            }
            var makers = new List<KetteDiagnostics.CandleMakerInfo>();
            Span<GameUnit> units = GameUnitManagerAPI.Instance.GetUnitsAsSpan();
            Span<GameBuilding> buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            foreach (Building m in Makers)
            {
                byte* t = _data + KetteStubs.TargetsOffset + m.Id * KetteStubs.TargetSize;
                int worker = buildings[m.Id - 1].r_WorkerId_1, state = -1, carry = -1;
                if (worker > 0 && worker <= units.Length && units[worker - 1].r_AliveState == AliveState.IsAlive &&
                    units[worker - 1].r_LinkedProductionBuildingId == m.Id)
                { state = units[worker - 1].r_AIState; carry = units[worker - 1].r_CarryGoodAmount; }
                else worker = 0;
                makers.Add(new KetteDiagnostics.CandleMakerInfo(m.Id, m.Gid, m.Owner, buildings[m.Id - 1].r_TotalWorkersRequired,
                    buildings[m.Id - 1].r_TotalCurrentWorkers, worker, state, carry, *(int*)(t + KetteStubs.TSource), *(int*)(t + KetteStubs.TTarget),
                    _candleTable.GetValue(m.Id, m.Gid, Kerzen.ValueBuffer)));
            }
            var hives = new List<KetteDiagnostics.HiveTarget>();
            foreach (Building h in Hives)
            {
                byte* t = _data + KetteStubs.TargetsOffset + h.Id * KetteStubs.TargetSize;
                hives.Add(new KetteDiagnostics.HiveTarget(h.Id, h.Gid, h.Owner, *(int*)(t + KetteStubs.TTarget)));
            }
            KetteDiagnostics.Publish(new KetteDiagnostics.Snapshot(tick, wax, candles, sectors.AsReadOnly(), makers.AsReadOnly(), hives.AsReadOnly()));
        }

        // ---- Lesen der Stub-Zähler (jeder Thread)

        internal static int Counter(int offset) => _data == null ? 0 : Volatile.Read(ref *(int*)(_data + offset));
        internal static int RingPending => _data == null ? 0 : Counter(KetteStubs.Write) - Counter(KetteStubs.Read);
        internal static bool StubsActive => Counter(KetteStubs.Active) != 0;

        // ================================================================ Spielstand (offene Brauer-Ereignisse)

        private sealed class Saved { public long Session; public KetteLogic.Event[] Entries; }
        private static Saved _pending;

        /// <summary>Immer registrieren (alle Rechner gleich), in Awake vor dem ersten Laden.</summary>
        internal static void RegisterSaveData()
        {
            var registration = new VersionedSaveDataRegistration(Plugin.Guid, SaveId, currentVersion: 2, minimumReaderVersion: 1,
                knownEntries: new[] { PendingEntry, PriestsEntry }, capture: Capture, loaded: Loaded)
            { SimulationRelevant = true };
            if (!VersionedSaveData.TryRegister(registration, out _, out string reason))
                Plugin.Log.LogWarning("Kerzenkette: Spielstand-Eintrag nicht registriert (offene Ereignisse gehen beim Laden verloren): " + reason);
        }

        private static bool Capture(VersionedSaveWriter writer)
        {
            List<KetteLogic.Event> list = KetteLogic.Peek(_data);
            Saved saved = Volatile.Read(ref _pending);
            if (saved?.Entries != null) list.InsertRange(0, saved.Entries);
            writer.Write(PendingEntry, KetteLogic.Encode(list));
            writer.Write(PriestsEntry, KetteLogic.EncodeFetches(Volatile.Read(ref _priestSnapshot)));
            return true;
        }

        private static void Loaded(VersionedSaveLoad load)
        {
            Saved saved = null;
            if (load.Status == VersionedSaveLoadStatus.Restored && load.Entries.TryGetValue(PendingEntry, out byte[] bytes))
            {
                KetteLogic.Event[] entries = KetteLogic.Decode(bytes);
                if (entries != null && entries.Length > 0) saved = new Saved { Session = load.MissionSessionId, Entries = entries };
            }
            Volatile.Write(ref _pending, saved);
            SavedFetches fetches = null;
            if (load.Status == VersionedSaveLoadStatus.Restored && load.Entries.TryGetValue(PriestsEntry, out byte[] pb))
            {
                KetteLogic.Fetch[] list = KetteLogic.DecodeFetches(pb);
                if (list != null && list.Length > 0) fetches = new SavedFetches { Session = load.MissionSessionId, Entries = list };
            }
            Volatile.Write(ref _pendingFetches, fetches);
        }

        private static KetteLogic.Event[] TakeSaved(long currentSession)
        {
            Saved saved = Volatile.Read(ref _pending);
            if (saved == null) return null;
            if (saved.Session != 0 && (currentSession == 0 || saved.Session != currentSession)) return null;
            return Interlocked.CompareExchange(ref _pending, null, saved) == saved ? saved.Entries : null;
        }

        private static void DiscardSaved(long endingSession)
        {
            Saved saved = Volatile.Read(ref _pending);
            if (saved != null && endingSession != 0 && saved.Session == endingSession)
                Interlocked.CompareExchange(ref _pending, null, saved);
        }

        internal static int SavedPendingCount => Volatile.Read(ref _pending)?.Entries?.Length ?? 0;
    }
}
