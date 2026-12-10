// Maschinencode der Kerzenkette (0.8.0): Wachs-Gänge des Imkers ins Lager und der Brauer des Kerzenziehers.
//
// Recherche: <doc> (Abschnitt "Native Stellen der Kette"), <doc>
// §2.1 (Brauer 0x139950) und §2.3/§4 (Milchbauer 0x136D40). Geprüft nur für CrusaderDE.dll SHA-256 FBCB9319…2831E2.
//
// Zwei Arten von Stellen:
//   * Aufrufstellen (CALL rel32, 5 Byte): das Ziel wird auf ein "Trampolin" in nahem Speicher (±2 GB) umgebogen. Das Trampolin
//     prüft den aktuellen Arbeiter (Einheit [0x9302C4]); gehört er nicht zur Kette, springt es mit unveränderten Registern und
//     unverändertem Stapel in die Original-Funktion (Live-Eintrag, also auch durch fremde Umwege). Sonst liefert es das
//     Ergebnis der Kette (wie eine Blattfunktion: nur RAX, RCX, RDX, R8–R11; Rücksprungadresse unberührt).
//   * Zwei Inline-Stellen im Brauer (JMP [RIP], 14 Byte + INT3): laufen im Rahmen von 0x139950 (Entbindung abgeflacht).
//
// Milchbauer (Imker eines Bienenstocks, nur wenn die getragene Ladungsart "Wachs" ist, BuildingStates-Tabelle "honey" Wert 3):
//   0x1371CF / 0x137470  CALL 0xBF9F0 (Kornspeicher mit Platz)  → Ziel-Lagerfeld für Wachs aus der Zieltabelle (oder 0)
//   0x1371FA             CALL 0x17FB80 ("Kornspeicher fehlt")   → 0x17FCA0 ("Lager fehlt")
//   0x137364             CALL 0xBD470 (Platz am Kornspeicher)   → Platz für Wachs im Lagerfeld (Feldtabelle)
//   Die Ablieferung selbst bleibt die Imker-Stelle 0x137371 (ImkerStubs; schreibt die Ladungsart in den Ring).
// Brauer eines Kerzenziehers (Brauerei-Tabelle "candle-maker" Wert 1 = 1):
//   0x139BC2 / 0x139D87 / 0x13A6C5  CALL 0xB9280 (Lager mit Hopfen) → Wachs-Quellfeld (oder 0)
//   0x139CD9 (inline, 14)            Hopfen-Zähler im Feld > 0?    → Wachs im Feld verfügbar? (Reservierung −1)
//   0x139D60                         CALL 0xB6100 (Hopfen −1)       → Entnahme 1 Wachs als Ereignis aufzeichnen, nichts nativ
//   0x13A3A4                         CALL 0xC90E0 nach der Bier-Suche → Kerzen-Zielfeld (RBX/EDX ersetzt)
//   0x13A4B8 (inline, 18)            vor 0xBD490 (Ankunft am Feld)  → Kerze als Ereignis aufzeichnen, weiter 0x13A524
//                                                                       (nach APIShareds Bier-Einlagerung 0x13A514) oder neu suchen
//   0x13A5A8                         CALL 0xBF9F0 (Bier-Lager neu)  → Kerzen-Zielfeld (oder 0)
// Nicht berührt (fremde Stellen): APIShared WorkerProductionBonus 0x13A35D/0x137321 samt Signaturen, ProductionGoodsReceived
// 0x13A514/0x137396, Lager-Kohorte 0xBD490 und ihre neun Aufrufer (u. a. 0x13A4DA, beobachtet).
//
// Datenblock (RW, gleiche nahe Reservierung): Kopf, Ereignis-Ring, Zieltabelle je Gebäude-ID, Feldtabelle je Lagerfeld-ID.
// Nur der Simulationsthread schreibt (Stubs im Einheiten-Update, Tick-Callback); die Stubs benutzen Kopffelder als
// Zwischenspeicher (kein Stapel, keine Wiedereintritte).
// Diese Datei hängt nur von Iced ab und wird zusätzlich vom Stub-Test eingebunden.
using System.Collections.Generic;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    internal static class KetteStubs
    {
        // ---- RVAs (CrusaderDE.dll FBCB9319…2831E2)
        internal const int CurrentUnitRva = 0x9302C4, UnitManagerRva = 0x67E8400, BuildingManagerRva = 0x64CCBB0;
        internal const int FindStoreWithGoodRva = 0xB9280, FindStoreWithRoomRva = 0xBF9F0, GranaryRoomRva = 0xBD470,
                           AddGoodRva = 0xB6100, StoreValidRva = 0xC90E0, NeedGranaryRva = 0x17FB80, NeedStockpileRva = 0x17FCA0;
        internal const int DairyFarmerFunctionRva = 0x136D40, BrewerFunctionRva = 0x139950;

        // ---- Priester holt Kerzen (Stufe B, 0.9.0): Priester-Update 0x14E4E0 (Chimp 33), Recherche 261204_Recherche_Religion_Kerzen.md
        // §2.2/§4.4. Vorlage ist der Wirtshausgang (Zustand 5): Entscheidung in der Kirche (0x14E88A), Wegziel in Zustand 5
        // (0x14EF09), Ankunft (0x14EFAF). Die Ablieferung erkennt der Tick am Zustand (wieder in der Kirche), ohne native Stelle.
        internal const int FindInnRva = 0xBC1B0;
        internal const int PriestDecideRva = 0x14E88A, PriestRetargetRva = 0x14EF09;            // CALL 0xBC1B0 (Wirtshaus suchen)
        internal const int PriestRandomRva = 0x14E88F, PriestDecideSkipRva = 0x14E899;
        internal static readonly byte[] PriestRandomOriginal =
        {
            0x0F, 0xBF, 0x0D, 0x3C, 0xBE, 0x41, 0x08,             // movsx ecx,word [0x8856A6D2]  (Spielzufall)
            0x83, 0xE1, 0x07,                                     // and ecx,7
        };
        internal const int PriestArriveRva = 0x14EFAF, PriestArriveLength = 8, PriestDoneRva = 0x14F39C;
        internal static readonly byte[] PriestArriveOriginal = { 0x46, 0x89, 0xA4, 0x3B, 0x08, 0x09, 0x00, 0x00 };   // mov [rbx+r15+0x908],r12d
        /// <summary>Einheitenfelder relativ zu R15 (Einheitenverwaltung) + RBX (Einheit·0x490) im Priester-Update:
        /// Zustand/Folgezustand +0x2BC/+0x2BE, Hilfsfeld +0x2AC, Zeitzähler +0x2C4, Weg-neu +0x370.</summary>
        internal const int MState = 0x918, MAux = 0x908, MTimer = 0x920, MPathNew = 0x9CC;
        /// <summary>Zustand/Folgezustand im SE-Layout (Einheit +0x2BC / +0x2BE, je Wort).</summary>
        internal const int UState = 0x2BC, UNextState = 0x2BE;
        internal const int ChapelType = 36, CathedralType = 38;
        internal const int PriestStateHome = 1, PriestStateInside = 2, PriestStateFade = 0x6D;

        internal enum Kind { HiveFind, HiveMessage, HiveRoom, WaxFind, WaxWithdraw, CandleCheck, CandleFind, PriestDecide, PriestRetarget }

        internal struct CallSite { public int Rva; public int Callee; public Kind Kind; }

        internal static readonly CallSite[] CallSites =
        {
            new CallSite { Rva = 0x1371CF, Callee = FindStoreWithRoomRva, Kind = Kind.HiveFind },
            new CallSite { Rva = 0x1371FA, Callee = NeedGranaryRva, Kind = Kind.HiveMessage },
            new CallSite { Rva = 0x137364, Callee = GranaryRoomRva, Kind = Kind.HiveRoom },
            new CallSite { Rva = 0x137470, Callee = FindStoreWithRoomRva, Kind = Kind.HiveFind },
            new CallSite { Rva = 0x139BC2, Callee = FindStoreWithGoodRva, Kind = Kind.WaxFind },
            new CallSite { Rva = 0x139D60, Callee = AddGoodRva, Kind = Kind.WaxWithdraw },
            new CallSite { Rva = 0x139D87, Callee = FindStoreWithGoodRva, Kind = Kind.WaxFind },
            new CallSite { Rva = 0x13A3A4, Callee = StoreValidRva, Kind = Kind.CandleCheck },
            new CallSite { Rva = 0x13A5A8, Callee = FindStoreWithRoomRva, Kind = Kind.CandleFind },
            new CallSite { Rva = 0x13A6C5, Callee = FindStoreWithGoodRva, Kind = Kind.WaxFind },
            new CallSite { Rva = PriestDecideRva, Callee = FindInnRva, Kind = Kind.PriestDecide },
            new CallSite { Rva = PriestRetargetRva, Callee = FindInnRva, Kind = Kind.PriestRetarget },
        };
        internal const int CallLength = 5;

        // Inline-Stellen im Brauer (Originalbytes der Datei)
        internal const int PickupRva = 0x139CD9, PickupLength = 14, PickupContinueRva = 0x139CE7, PickupFailRva = 0x139D6A;
        internal static readonly byte[] PickupOriginal =
        {
            0x43, 0x39, 0xB4, 0x28, 0x88, 0x01, 0x00, 0x00,       // cmp [r8+r13+0x188],esi   (Hopfen-Zähler des Feldes)
            0x0F, 0x8E, 0x83, 0x00, 0x00, 0x00,                   // jle 0x139D6A             (neu suchen)
        };
        internal const int DepositRva = 0x13A4B8, DepositLength = 18, DepositNativeRva = 0x13A4CA, DepositDoneRva = 0x13A524, DepositRetryRva = 0x13A586;
        internal static readonly byte[] DepositOriginal =
        {
            0x48, 0x63, 0x05, 0x05, 0x5E, 0x7F, 0x00,             // movsxd rax,[rip+0x7F5E05] = [0x9302C4]
            0x44, 0x8D, 0x4E, 0x10,                               // lea r9d,[rsi+0x10]
            0x48, 0x69, 0xC8, 0x90, 0x04, 0x00, 0x00,             // imul rcx,rax,0x490
        };
        /// <summary>Fortsetzungen, auf die die Inline-Stubs springen (Observe): RVA und erwartete Bytes.</summary>
        internal static readonly (int Rva, byte[] Bytes)[] Continuations =
        {
            (PickupContinueRva, new byte[] { 0x66, 0x46, 0x89, 0xA4, 0x39, 0xE0, 0x09, 0x00, 0x00 }),   // mov [rcx+r15+0x9E0],r12w
            (PickupFailRva, new byte[] { 0x48, 0x69, 0xCA, 0x90, 0x04, 0x00, 0x00 }),                   // imul rcx,rdx,0x490
            (DepositNativeRva, new byte[] { 0x44, 0x8D, 0x46, 0x0E }),                                  // lea r8d,[rsi+0xE]
            (DepositDoneRva, new byte[] { 0x48, 0x63, 0x1D, 0x99, 0x5D, 0x7F, 0x00 }),                  // movsxd rbx,[0x9302C4]
            (DepositRetryRva, new byte[] { 0x48, 0x63, 0x05, 0x37, 0x5D, 0x7F, 0x00 }),                 // movsxd rax,[0x9302C4]
            (PriestRandomRva, PriestRandomOriginal),                                                    // im Holmodus übersprungen
            (PriestDecideSkipRva, new byte[] { 0x85, 0xED, 0x74, 0x46 }),                               // test ebp,ebp; je
            (PriestDoneRva, new byte[] { 0x48, 0x8B, 0x5C, 0x24, 0x60 }),                               // mov rbx,[rsp+0x60] (Epilog)
        };

        // ---- Gebäude (relativ zu Verwaltung + n·0x32C) und Einheiten (SE GameUnit, relativ zu Verwaltung + 0x65C + n·0x490)
        internal const int BuildingStride = 0x32C, BType = 0x12E, BGid = 0x134;
        internal const int UnitStride = 0x490, UnitRecordBias = 0x65C;
        internal const int UWorkplace = 0x334, UWorkplaceGid = 0x364, UTarget = 0x332, UTargetGid = 0x9C, UPlayer = 0x92;
        internal const int BeehiveType = 102, BreweryType = 18, StockpileType = 10, MaxBuildingId = 3999;
        internal const int HiveCarryKindByte = 4 + 3;      // BuildingStates "honey": Wert 3 carry-load-kind
        internal const int CandleStateByte = 4 + 1;        // BuildingStates "candle-maker": Wert 1 candle-state
        internal const int HiveEntrySize = 16, CandleEntrySize = 8;
        internal const int WaxKind = 1, CandleActive = 1;

        // ---- Datenblock
        internal const int Active = 0x00, WaxNeed = 0x04, CandleNeed = 0x08;
        internal const int HiveTable = 0x10, CandleTable = 0x18, CurUnit = 0x20, UnitBase = 0x28, BuildingBase = 0x30;
        internal const int SaveRcx = 0x38, SaveRdx = 0x40, SaveR8 = 0x48, Tmp0 = 0x58, Tmp1 = 0x5C, Tmp2 = 0x60, Tmp3 = 0x64;
        internal const int Write = 0x68, Read = 0x6C, Overflow = 0x70, Recorded = 0x74, FetchOn = 0x78;
        // Zähler (Int32, nur Diagnose)
        internal const int CHiveFindHit = 0x80, CHiveFindMiss = 0x84, CHiveRoomOk = 0x88, CHiveRoomUnknown = 0x8C, CHiveRoomRefused = 0x90,
                           CHiveMessage = 0x94, CWaxFindHit = 0x98, CWaxFindMiss = 0x9C, CPickupOk = 0xA0, CPickupRefused = 0xA4,
                           CWithdraw = 0xA8, CCandleFindHit = 0xAC, CCandleFindMiss = 0xB0, CDepositOk = 0xB4, CDepositUnknown = 0xB8,
                           CDepositRefused = 0xBC, CPriestStart = 0xC0, CPriestBusy = 0xC4, CPriestRetarget = 0xC8, CPriestLost = 0xCC,
                           CPriestArrive = 0xD0;
        internal const int RingOffset = 0x100, Capacity = 256, EntrySize = 32;
        internal const int EType = 0, EBuilding = 4, EBuildingGid = 8, ESector = 12, ESectorGid = 16, EPlayer = 20, EUnit = 24, EAmount = 28;
        internal const int TypeWithdrawWax = 1, TypeDepositCandle = 2, TypePriestStart = 3, TypePriestArrive = 4;
        internal const int Ids = 4000;
        internal const int TargetsOffset = RingOffset + Capacity * EntrySize;   // 0x2100
        internal const int TargetSize = 16, TOwnerGid = 0, TTarget = 4, TSource = 8;
        internal const int SectorsOffset = 0x12000;                                    // ≥ TargetsOffset + Ids·16 (0x11B00)
        internal const int SectorSize = 32, SGid = 0, SClaim = 4, SRoomWax = 8, SRoomCandle = 12, SAvailWax = 16;
        internal const int ClaimNone = 0, ClaimWax = 1, ClaimCandle = 2, ClaimBlocked = 3;
        // Kirchentabelle je Gebäude-ID (vom Tick bei jeder Auffrischung neu geschrieben): Kerzen-Quellfeld für den Priester.
        internal const int ChurchesOffset = SectorsOffset + Ids * SectorSize;          // 0x31400
        internal const int ChurchSize = 16, ChGid = 0, ChSector = 4, ChSectorGid = 8;
        // Priestertabelle je Einheiten-ID (Stubs und Tick; überdauert Auffrischungen, geleert an der Missionsgrenze).
        internal const int PriestsOffset = 0x41000;                                    // ≥ ChurchesOffset + Ids·16 (0x40E00)
        internal const int PriestIds = 8192, PriestSize = 16, PPhase = 0, PChurch = 4, PSector = 8, PSectorGid = 12;
        internal const int PhaseNone = 0, PhaseGoing = 1, PhaseReturning = 2;
        /// <summary>Ende der Tabellen, die jede Auffrischung leert (Ziel-, Feld-, Kirchentabelle).</summary>
        internal const int TablesEnd = PriestsOffset;
        internal const int DataSize = PriestsOffset + PriestIds * PriestSize;          // 0x61000

        internal sealed class Targets
        {
            public ulong Data;                         // Datenblock (Kopf + Ring + Tabellen)
            public ulong FindStoreWithGood, FindStoreWithRoom, GranaryRoom, AddGood, StoreValid, NeedGranary, NeedStockpile;
            public ulong PickupContinue, PickupFail, DepositNative, DepositDone, DepositRetry;
            public ulong FindInn, PriestSkip, PriestDone;
        }

        internal sealed class Code
        {
            public byte[] Bytes;
            public int CodeLength;
            public Dictionary<int, ulong> CallEntries = new Dictionary<int, ulong>();   // Aufrufstelle → Trampolin
            public ulong PickupEntry, DepositEntry, PriestArriveEntry;
            public int UnwindTableOffset, UnwindEntryCount;
        }

        // ================================================================ Erzeugung

        private sealed class Gen
        {
            public readonly Assembler A = new Assembler(64);
            public Label DataCell;
            public readonly Dictionary<ulong, Label> Cells = new Dictionary<ulong, Label>();
            public Label Cell(ulong target)
            {
                if (!Cells.TryGetValue(target, out Label l)) { l = A.CreateLabel(); Cells[target] = l; }
                return l;
            }
        }

        internal static Code Build(ulong codeBase, Targets t)
        {
            var g = new Gen();
            Assembler a = g.A;
            g.DataCell = a.CreateLabel("data");
            var regions = new List<(Label Begin, Label End, bool Brewer)>();
            var code = new Code();
            var entries = new Dictionary<int, Label>();

            // Trampoline (eines je Aufrufstelle; gleiche Art = gleicher Code, eigene Adresse für die Diagnose/den Test)
            foreach (CallSite s in CallSites)
            {
                Label begin = a.CreateLabel(), end = a.CreateLabel();
                a.Label(ref begin);
                switch (s.Kind)
                {
                    case Kind.HiveFind: HiveFind(g, t); break;
                    case Kind.HiveMessage: HiveMessage(g, t); break;
                    case Kind.HiveRoom: HiveRoom(g, t); break;
                    case Kind.WaxFind: WaxFind(g, t); break;
                    case Kind.WaxWithdraw: WaxWithdraw(g, t); break;
                    case Kind.CandleCheck: CandleCheck(g, t); break;
                    case Kind.CandleFind: CandleFind(g, t); break;
                    case Kind.PriestDecide: PriestDecide(g, t); break;
                    case Kind.PriestRetarget: PriestRetarget(g, t); break;
                }
                a.Label(ref end);
                a.int3();
                entries[s.Rva] = begin;
                regions.Add((begin, end, false));
            }
            Label pickup = a.CreateLabel(), pickupEnd = a.CreateLabel(), deposit = a.CreateLabel(), depositEnd = a.CreateLabel();
            a.Label(ref pickup); Pickup(g, t); a.Label(ref pickupEnd); a.int3();
            a.Label(ref deposit); Deposit(g, t); a.Label(ref depositEnd); a.int3();
            regions.Add((pickup, pickupEnd, true));
            regions.Add((deposit, depositEnd, true));
            Label arrive = a.CreateLabel(), arriveEnd = a.CreateLabel();
            a.Label(ref arrive); PriestArrive(g, t); a.Label(ref arriveEnd); a.int3();
            regions.Add((arrive, arriveEnd, false));                 // per CALL erreicht: Blattfunktion

            // Zellen (absolute Ziele), am Ende des Codes
            a.Label(ref g.DataCell);
            a.dq(t.Data);
            foreach (var kv in g.Cells)
            {
                Label l = kv.Value;
                a.Label(ref l);
                a.dq(kv.Key);
            }

            var writer = new ListWriter();
            AssemblerResult result = a.Assemble(writer, codeBase, BlockEncoderOptions.ReturnNewInstructionOffsets);
            code.CodeLength = writer.Bytes.Count;
            foreach (var kv in entries) code.CallEntries[kv.Key] = result.GetLabelRIP(kv.Value);
            code.PickupEntry = result.GetLabelRIP(pickup);
            code.DepositEntry = result.GetLabelRIP(deposit);
            code.PriestArriveEntry = result.GetLabelRIP(arrive);
            AppendUnwind(writer.Bytes, codeBase, code, result, regions);
            code.Bytes = writer.Bytes.ToArray();
            return code;
        }

        // ---- Bausteine (R11 = Datenblock)

        private static void LoadData(Gen g) => g.A.mov(r11, __qword_ptr[g.DataCell]);

        private static void Inc(Gen g, int counter) => g.A.inc(__dword_ptr[r11 + counter]);

        /// <summary>RAX = Zeiger auf die aktuelle Einheit (SE-Layout). Benutzt nur RAX.</summary>
        private static void UnitPtr(Gen g)
        {
            Assembler a = g.A;
            a.mov(rax, __qword_ptr[r11 + CurUnit]);
            a.movsxd(rax, __dword_ptr[rax]);
            a.imul(rax, rax, UnitStride);
            a.add(rax, __qword_ptr[r11 + UnitBase]);
        }

        /// <summary>Arbeitsstätte der aktuellen Einheit prüfen: Typ, lebende GlobalId = Einheit +0x364, Tabelleneintrag mit
        /// derselben GlobalId und Wert. Ergebnis: RCX = Gebäude-ID (1..3999), EDX = GlobalId; sonst Sprung nach <paramref name="not"/>.
        /// Benutzt RAX, RCX, RDX, R10.</summary>
        private static void Workplace(Gen g, int buildingType, int tableCell, bool hive, Label not)
        {
            Assembler a = g.A;
            a.cmp(__dword_ptr[r11 + Active], 0);
            a.je(not);
            UnitPtr(g);
            a.movsx(ecx, __word_ptr[rax + UWorkplace]);
            a.cmp(ecx, 1);
            a.jl(not);
            a.cmp(ecx, MaxBuildingId);
            a.jg(not);
            a.movsxd(rcx, ecx);
            a.mov(edx, __dword_ptr[rax + UWorkplaceGid]);
            a.imul(r10, rcx, BuildingStride);
            a.add(r10, __qword_ptr[r11 + BuildingBase]);
            a.cmp(__word_ptr[r10 + BType], buildingType);
            a.jne(not);
            a.cmp(edx, __dword_ptr[r10 + BGid]);
            a.jne(not);
            a.mov(r10, __qword_ptr[r11 + tableCell]);
            a.test(r10, r10);
            a.jz(not);
            if (hive)
            {
                a.mov(rax, rcx);
                a.shl(rax, 4);                                   // × HiveEntrySize
                a.add(r10, rax);
                a.cmp(edx, __dword_ptr[r10]);
                a.jne(not);
                a.cmp(__byte_ptr[r10 + HiveCarryKindByte], WaxKind);
                a.jne(not);
            }
            else
            {
                a.cmp(edx, __dword_ptr[r10 + rcx * 8]);          // × CandleEntrySize
                a.jne(not);
                a.cmp(__byte_ptr[r10 + rcx * 8 + CandleStateByte], CandleActive);
                a.jne(not);
            }
        }

        /// <summary>Eintrag der Zieltabelle für RCX (Gebäude, GlobalId in EDX) lesen: RCX = Feld-ID aus <paramref name="field"/>,
        /// danach RAX = Feldeintrag, EDX = lebende GlobalId des Feldes; Sprung nach <paramref name="miss"/>, wenn der Eintrag
        /// nicht zum Gebäude passt, das Feld außerhalb 1..3999 liegt oder die Feldtabelle das lebende Feld nicht kennt.</summary>
        private static void TargetSector(Gen g, int field, Label miss)
        {
            Assembler a = g.A;
            a.mov(rax, rcx);
            a.shl(rax, 4);
            a.lea(rax, __[rax + r11 + TargetsOffset]);
            a.cmp(edx, __dword_ptr[rax + TOwnerGid]);
            a.jne(miss);
            a.movsxd(rcx, __dword_ptr[rax + field]);
            SectorEntry(g, miss, miss);
        }

        /// <summary>RCX = Feld-ID (Vorzeichen egal): RAX = Feldeintrag, EDX = lebende GlobalId. Außerhalb 1..3999 →
        /// <paramref name="bad"/>, Feldtabelle kennt das lebende Feld nicht → <paramref name="unknown"/>. R10 = Gebäudezeiger.</summary>
        private static void SectorEntry(Gen g, Label bad, Label unknown)
        {
            Assembler a = g.A;
            a.cmp(ecx, 1);
            a.jl(bad);
            a.cmp(ecx, MaxBuildingId);
            a.jg(bad);
            a.movsxd(rcx, ecx);
            a.imul(r10, rcx, BuildingStride);
            a.add(r10, __qword_ptr[r11 + BuildingBase]);
            a.mov(edx, __dword_ptr[r10 + BGid]);
            a.mov(rax, rcx);
            a.shl(rax, 5);
            a.lea(rax, __[rax + r11 + SectorsOffset]);
            a.cmp(edx, __dword_ptr[rax + SGid]);
            a.jne(unknown);
        }

        private static void Save(Gen g, bool r8Too)
        {
            Assembler a = g.A;
            a.mov(__qword_ptr[r11 + SaveRcx], rcx);
            a.mov(__qword_ptr[r11 + SaveRdx], rdx);
            if (r8Too) a.mov(__qword_ptr[r11 + SaveR8], r8);
        }

        private static void Restore(Gen g, bool r8Too)
        {
            Assembler a = g.A;
            a.mov(rcx, __qword_ptr[r11 + SaveRcx]);
            a.mov(rdx, __qword_ptr[r11 + SaveRdx]);
            if (r8Too) a.mov(r8, __qword_ptr[r11 + SaveR8]);
        }

        private static void PassThrough(Gen g, Label not, ulong callee, bool r8Too)
        {
            Assembler a = g.A;
            a.Label(ref not);
            Restore(g, r8Too);
            a.jmp(__qword_ptr[g.Cell(callee)]);
        }

        /// <summary>Ereignis in den Ring: Gebäude/GlobalId/Feld/GlobalId aus Tmp0..Tmp3, Spieler/Einheit der aktuellen Einheit,
        /// Menge 1. Benutzt RAX, R10.</summary>
        private static void Record(Gen g, int type)
        {
            Assembler a = g.A;
            Label overflow = a.CreateLabel(), done = a.CreateLabel();
            a.mov(eax, __dword_ptr[r11 + Write]);
            a.mov(r10d, eax);
            a.sub(r10d, __dword_ptr[r11 + Read]);
            a.cmp(r10d, Capacity);
            a.jae(overflow);
            a.and(eax, Capacity - 1);
            a.shl(eax, 5);                                       // × EntrySize
            a.lea(r10, __[r11 + rax + RingOffset]);
            a.mov(__dword_ptr[r10 + EType], type);
            a.mov(eax, __dword_ptr[r11 + Tmp0]); a.mov(__dword_ptr[r10 + EBuilding], eax);
            a.mov(eax, __dword_ptr[r11 + Tmp1]); a.mov(__dword_ptr[r10 + EBuildingGid], eax);
            a.mov(eax, __dword_ptr[r11 + Tmp2]); a.mov(__dword_ptr[r10 + ESector], eax);
            a.mov(eax, __dword_ptr[r11 + Tmp3]); a.mov(__dword_ptr[r10 + ESectorGid], eax);
            a.mov(rax, __qword_ptr[r11 + CurUnit]);
            a.movsxd(rax, __dword_ptr[rax]);
            a.mov(__dword_ptr[r10 + EUnit], eax);
            a.imul(rax, rax, UnitStride);
            a.add(rax, __qword_ptr[r11 + UnitBase]);
            a.movsx(eax, __word_ptr[rax + UPlayer]);
            a.mov(__dword_ptr[r10 + EPlayer], eax);
            a.mov(__dword_ptr[r10 + EAmount], 1);
            a.inc(__dword_ptr[r11 + Write]);
            a.inc(__dword_ptr[r11 + Recorded]);
            a.jmp(done);
            a.Label(ref overflow);
            a.inc(__dword_ptr[r11 + Overflow]);                 // nie erwartet: der Tick leert den Ring in jedem Schritt
            a.Label(ref done);
        }

        // ---- Milchbauer

        // 0xBF9F0(Verwaltung, 11 Käse, 1, Spieler): Wachs-Ladung → Ziel-Lagerfeld mit Platz für ein Stück (Feldtabelle), sonst 0.
        private static void HiveFind(Gen g, Targets t)
        {
            Assembler a = g.A;
            Label not = a.CreateLabel(), miss = a.CreateLabel();
            LoadData(g);
            Save(g, false);
            Workplace(g, BeehiveType, HiveTable, true, not);
            TargetSector(g, TTarget, miss);
            a.cmp(__dword_ptr[rax + SClaim], ClaimWax);
            a.ja(miss);                                          // nur frei (0) oder Wachs (1)
            a.mov(r10d, __dword_ptr[rax + SRoomWax]);
            a.cmp(r10d, __dword_ptr[r11 + WaxNeed]);
            a.jl(miss);
            Inc(g, CHiveFindHit);
            a.mov(eax, ecx);
            a.ret();
            a.Label(ref miss);
            Inc(g, CHiveFindMiss);
            a.xor(eax, eax);
            a.ret();
            PassThrough(g, not, t.FindStoreWithRoom, false);
        }

        // 0x17FB80 ("Kornspeicher") → für Wachs 0x17FCA0 ("Lager"). Beide ohne Argumente.
        private static void HiveMessage(Gen g, Targets t)
        {
            Assembler a = g.A;
            Label not = a.CreateLabel();
            LoadData(g);
            Save(g, false);
            Workplace(g, BeehiveType, HiveTable, true, not);
            Inc(g, CHiveMessage);
            Restore(g, false);
            a.jmp(__qword_ptr[g.Cell(t.NeedStockpile)]);
            PassThrough(g, not, t.NeedGranary, false);
        }

        // 0xBD470(Verwaltung, EDX Ziel, 11, 250): Wachs → 1, wenn das Feld Wachs annimmt (frei oder Wachs, Platz ≥ Bedarf;
        // Platz wird reserviert, Feld als Wachs vorgemerkt); unbekanntes, lebendes Lagerfeld → 1 (der Tick bucht mit
        // Ausweichzielen); sonst 0 (der Milchbauer sucht neu).
        private static void HiveRoom(Gen g, Targets t)
        {
            Assembler a = g.A;
            Label not = a.CreateLabel(), refuse = a.CreateLabel(), unknown = a.CreateLabel(), unknownCheck = a.CreateLabel();
            LoadData(g);
            Save(g, false);
            Workplace(g, BeehiveType, HiveTable, true, not);
            a.mov(ecx, __dword_ptr[r11 + SaveRdx]);
            SectorEntry(g, refuse, unknownCheck);
            a.cmp(__dword_ptr[rax + SClaim], ClaimWax);
            a.ja(refuse);
            a.mov(r10d, __dword_ptr[r11 + WaxNeed]);
            a.cmp(__dword_ptr[rax + SRoomWax], r10d);
            a.jl(refuse);
            a.sub(__dword_ptr[rax + SRoomWax], r10d);
            a.mov(__dword_ptr[rax + SClaim], ClaimWax);
            a.mov(__dword_ptr[rax + SRoomCandle], 0);
            Inc(g, CHiveRoomOk);
            a.mov(eax, 1);
            a.ret();
            a.Label(ref unknownCheck);                           // R10 = lebendes Gebäude: nur ein Lagerfeld gilt als "unbekannt"
            a.cmp(__word_ptr[r10 + BType], StockpileType);
            a.jne(refuse);
            a.Label(ref unknown);
            Inc(g, CHiveRoomUnknown);
            a.mov(eax, 1);
            a.ret();
            a.Label(ref refuse);
            Inc(g, CHiveRoomRefused);
            a.xor(eax, eax);
            a.ret();
            PassThrough(g, not, t.GranaryRoom, false);
        }

        // ---- Brauer des Kerzenziehers

        // 0xB9280(Verwaltung, 3 Hopfen, 1, Spieler) → Wachs-Quellfeld mit verfügbarem Wachs, sonst 0.
        private static void WaxFind(Gen g, Targets t)
        {
            Assembler a = g.A;
            Label not = a.CreateLabel(), miss = a.CreateLabel();
            LoadData(g);
            Save(g, false);
            Workplace(g, BreweryType, CandleTable, false, not);
            TargetSector(g, TSource, miss);
            a.cmp(__dword_ptr[rax + SClaim], ClaimWax);
            a.jne(miss);
            a.cmp(__dword_ptr[rax + SAvailWax], 0);
            a.jle(miss);
            Inc(g, CWaxFindHit);
            a.mov(eax, ecx);
            a.ret();
            a.Label(ref miss);
            Inc(g, CWaxFindMiss);
            a.xor(eax, eax);
            a.ret();
            PassThrough(g, not, t.FindStoreWithGood, false);
        }

        // 0xB6100(Verwaltung, EDX Feld, R8D GlobalId, 3 Hopfen, −1, 0x10, 1) → nichts nativ; Entnahme 1 Wachs als Ereignis.
        private static void WaxWithdraw(Gen g, Targets t)
        {
            Assembler a = g.A;
            Label not = a.CreateLabel();
            LoadData(g);
            Save(g, true);
            Workplace(g, BreweryType, CandleTable, false, not);
            a.mov(__dword_ptr[r11 + Tmp0], ecx);
            a.mov(__dword_ptr[r11 + Tmp1], edx);
            a.mov(eax, __dword_ptr[r11 + SaveRdx]); a.mov(__dword_ptr[r11 + Tmp2], eax);
            a.mov(eax, __dword_ptr[r11 + SaveR8]); a.mov(__dword_ptr[r11 + Tmp3], eax);
            Record(g, TypeWithdrawWax);
            Inc(g, CWithdraw);
            a.xor(eax, eax);
            a.ret();
            PassThrough(g, not, t.AddGood, true);
        }

        /// <summary>Kerzen-Zielfeld des Kerzenziehers in RCX (Gebäude) / EDX (GlobalId) prüfen; ECX = Feld bei Erfolg.</summary>
        private static void CandleTarget(Gen g, Label miss)
        {
            Assembler a = g.A;
            Label room = a.CreateLabel();
            TargetSector(g, TTarget, miss);
            a.cmp(__dword_ptr[rax + SClaim], ClaimNone);
            a.je(room);
            a.cmp(__dword_ptr[rax + SClaim], ClaimCandle);
            a.jne(miss);
            a.Label(ref room);
            a.mov(r10d, __dword_ptr[rax + SRoomCandle]);
            a.cmp(r10d, __dword_ptr[r11 + CandleNeed]);
            a.jl(miss);
        }

        // 0xC90E0(Verwaltung, EDX = RBX = Ergebnis der Bier-Suche, 1) nach 0x13A36C: RBX/EDX = Kerzen-Zielfeld (oder 0).
        private static void CandleCheck(Gen g, Targets t)
        {
            Assembler a = g.A;
            Label not = a.CreateLabel(), miss = a.CreateLabel(), tail = a.CreateLabel();
            LoadData(g);
            Save(g, true);
            Workplace(g, BreweryType, CandleTable, false, not);
            CandleTarget(g, miss);
            Inc(g, CCandleFindHit);
            a.movsxd(rbx, ecx);
            a.mov(edx, ecx);
            a.jmp(tail);
            a.Label(ref miss);
            Inc(g, CCandleFindMiss);
            a.xor(ebx, ebx);
            a.xor(edx, edx);
            a.Label(ref tail);
            a.mov(rcx, __qword_ptr[r11 + SaveRcx]);
            a.mov(r8, __qword_ptr[r11 + SaveR8]);
            a.jmp(__qword_ptr[g.Cell(t.StoreValid)]);
            PassThrough(g, not, t.StoreValid, true);
        }

        // 0xBF9F0(Verwaltung, 14 Bier, 1, Spieler) bei der erneuten Suche → Kerzen-Zielfeld oder 0.
        private static void CandleFind(Gen g, Targets t)
        {
            Assembler a = g.A;
            Label not = a.CreateLabel(), miss = a.CreateLabel();
            LoadData(g);
            Save(g, false);
            Workplace(g, BreweryType, CandleTable, false, not);
            CandleTarget(g, miss);
            Inc(g, CCandleFindHit);
            a.mov(eax, ecx);
            a.ret();
            a.Label(ref miss);
            Inc(g, CCandleFindMiss);
            a.xor(eax, eax);
            a.ret();
            PassThrough(g, not, t.FindStoreWithRoom, false);
        }

        // 0x139CD9 (im Rahmen von 0x139950; R8 = Feld·0x32C, R13 = Gebäudeverwaltung, RCX = Einheit·0x490, RDX = Einheit,
        // ESI = 0): Wachs verfügbar → Reservierung −1, weiter 0x139CE7 (Last aufnehmen, dann 0x139D60); sonst 0x139D6A.
        // RCX/RDX/R8 bleiben für beide Fortsetzungen erhalten.
        private static void Pickup(Gen g, Targets t)
        {
            Assembler a = g.A;
            Label native = a.CreateLabel(), refuse = a.CreateLabel(), nativeFail = a.CreateLabel();
            LoadData(g);
            Save(g, true);
            Workplace(g, BreweryType, CandleTable, false, native);
            UnitPtr(g);
            a.movsx(ecx, __word_ptr[rax + UTarget]);
            SectorEntry(g, refuse, refuse);                      // unbekanntes Feld: nie entnehmen
            a.cmp(__dword_ptr[rax + SClaim], ClaimWax);
            a.jne(refuse);
            a.cmp(__dword_ptr[rax + SAvailWax], 0);
            a.jle(refuse);
            a.dec(__dword_ptr[rax + SAvailWax]);
            Inc(g, CPickupOk);
            Restore(g, true);
            a.jmp(__qword_ptr[g.Cell(t.PickupContinue)]);
            a.Label(ref refuse);
            Inc(g, CPickupRefused);
            Restore(g, true);
            a.jmp(__qword_ptr[g.Cell(t.PickupFail)]);
            a.Label(ref native);
            Restore(g, true);
            a.cmp(__dword_ptr[r8 + r13 + 0x188], esi);           // Original 0x139CD9
            a.jle(nativeFail);
            a.jmp(__qword_ptr[g.Cell(t.PickupContinue)]);
            a.Label(ref nativeFail);
            a.jmp(__qword_ptr[g.Cell(t.PickupFail)]);
        }

        // 0x13A4B8 (im Rahmen von 0x139950, ESI = 0): Kerze am Zielfeld (Einheit +0x332, GlobalId +0x9C = lebend, Typ Lager) →
        // Feld nimmt Kerzen (frei oder Kerzen, Platz) oder ist der Feldtabelle unbekannt → Ereignis "Kerze", weiter 0x13A524
        // (Traglast −1 und Ton wie nach der Bier-Einlagerung); sonst 0x13A586 (neu suchen).
        private static void Deposit(Gen g, Targets t)
        {
            Assembler a = g.A;
            Label native = a.CreateLabel(), refuse = a.CreateLabel(), unknown = a.CreateLabel(), room = a.CreateLabel(), record = a.CreateLabel();
            LoadData(g);
            Workplace(g, BreweryType, CandleTable, false, native);
            a.mov(__dword_ptr[r11 + Tmp0], ecx);
            a.mov(__dword_ptr[r11 + Tmp1], edx);
            UnitPtr(g);
            a.mov(r8d, __dword_ptr[rax + UTargetGid]);
            a.movsx(ecx, __word_ptr[rax + UTarget]);
            SectorEntry(g, refuse, unknown);
            a.cmp(r8d, edx);                                     // Ziel noch dieselbe Instanz
            a.jne(refuse);
            a.cmp(__word_ptr[r10 + BType], StockpileType);
            a.jne(refuse);
            a.cmp(__dword_ptr[rax + SClaim], ClaimNone);
            a.je(room);
            a.cmp(__dword_ptr[rax + SClaim], ClaimCandle);
            a.jne(refuse);
            a.Label(ref room);
            a.mov(r9d, __dword_ptr[r11 + CandleNeed]);
            a.cmp(__dword_ptr[rax + SRoomCandle], r9d);
            a.jl(refuse);
            a.sub(__dword_ptr[rax + SRoomCandle], r9d);
            a.mov(__dword_ptr[rax + SClaim], ClaimCandle);
            a.mov(__dword_ptr[rax + SRoomWax], 0);
            Inc(g, CDepositOk);
            a.jmp(record);
            a.Label(ref unknown);                                // R10 = lebendes Gebäude, EDX = seine GlobalId
            a.cmp(r8d, edx);
            a.jne(refuse);
            a.cmp(__word_ptr[r10 + BType], StockpileType);
            a.jne(refuse);
            Inc(g, CDepositUnknown);
            a.Label(ref record);
            a.mov(__dword_ptr[r11 + Tmp2], ecx);
            a.mov(__dword_ptr[r11 + Tmp3], edx);
            Record(g, TypeDepositCandle);
            a.jmp(__qword_ptr[g.Cell(t.DepositDone)]);
            a.Label(ref refuse);
            Inc(g, CDepositRefused);
            a.jmp(__qword_ptr[g.Cell(t.DepositRetry)]);
            a.Label(ref native);                                 // Original 0x13A4B8..0x13A4CA
            a.mov(rax, __qword_ptr[r11 + CurUnit]);
            a.movsxd(rax, __dword_ptr[rax]);
            a.lea(r9d, __[rsi + 0x10]);
            a.imul(rcx, rax, UnitStride);
            a.jmp(__qword_ptr[g.Cell(t.DepositNative)]);
        }

        // ---- Priester (Stufe B)

        /// <summary>R10 = Priestereintrag der aktuellen Einheit ([0x9302C4], 1..PriestIds−1), sonst Sprung nach
        /// <paramref name="not"/>. Prüft vorher Active und FetchOn. Benutzt R9, R10.</summary>
        private static void PriestEntry(Gen g, Label not)
        {
            Assembler a = g.A;
            a.cmp(__dword_ptr[r11 + Active], 0);
            a.je(not);
            a.cmp(__dword_ptr[r11 + FetchOn], 0);
            a.je(not);
            a.mov(r9, __qword_ptr[r11 + CurUnit]);
            a.movsxd(r9, __dword_ptr[r9]);
            a.cmp(r9d, 1);
            a.jl(not);
            a.cmp(r9d, PriestIds - 1);
            a.jg(not);
            a.mov(r10, r9);
            a.shl(r10, 4);                                       // × PriestSize
            a.lea(r10, __[r10 + r11 + PriestsOffset]);
        }

        // 0x14E88A CALL 0xBC1B0 (Verwaltung, Einheit) am Ende des Kirchenaufenthalts (Zustand 2): Hat die Kirche des Priesters
        // (Einheit +0x334, GlobalId +0x364, Typ 36..38) in der Kirchentabelle ein Kerzen-Quellfeld und holt dieser Priester
        // gerade nicht → Holgang eintragen (Phase 1), Ereignis "Start", Rückgabe EAX = 1 ("Ziel vorhanden") und ECX = 0
        // (Zufall 0) direkt nach 0x14E899: der Vergleich dort wählt dann sicher Zustand 5. Sonst Original (unverändert,
        // Rücksprung nach 0x14E88F, Zufall wie Vanilla).
        private static void PriestDecide(Gen g, Targets t)
        {
            Assembler a = g.A;
            Label not = a.CreateLabel(), busy = a.CreateLabel();
            LoadData(g);
            Save(g, false);
            PriestEntry(g, not);                                 // R10 = Priestereintrag
            a.mov(__qword_ptr[r11 + SaveR8], r10);
            UnitPtr(g);
            a.movsx(ecx, __word_ptr[rax + UWorkplace]);
            a.cmp(ecx, 1);
            a.jl(not);
            a.cmp(ecx, MaxBuildingId);
            a.jg(not);
            a.movsxd(rcx, ecx);
            a.mov(edx, __dword_ptr[rax + UWorkplaceGid]);
            a.imul(r10, rcx, BuildingStride);
            a.add(r10, __qword_ptr[r11 + BuildingBase]);
            a.cmp(edx, __dword_ptr[r10 + BGid]);
            a.jne(not);
            a.movsx(eax, __word_ptr[r10 + BType]);
            a.cmp(eax, ChapelType);
            a.jl(not);
            a.cmp(eax, CathedralType);
            a.jg(not);
            a.mov(rax, rcx);
            a.shl(rax, 4);                                       // × ChurchSize
            a.lea(rax, __[rax + r11 + ChurchesOffset]);
            a.cmp(edx, __dword_ptr[rax + ChGid]);
            a.jne(not);
            a.mov(r8d, __dword_ptr[rax + ChSector]);
            a.test(r8d, r8d);
            a.jz(not);
            a.mov(r10, __qword_ptr[r11 + SaveR8]);
            a.cmp(__dword_ptr[r10 + PPhase], PhaseNone);
            a.jne(busy);
            a.mov(r9d, __dword_ptr[rax + ChSectorGid]);
            a.mov(__dword_ptr[r10 + PPhase], PhaseGoing);
            a.mov(__dword_ptr[r10 + PChurch], ecx);
            a.mov(__dword_ptr[r10 + PSector], r8d);
            a.mov(__dword_ptr[r10 + PSectorGid], r9d);
            a.mov(__dword_ptr[rax + ChSector], 0);               // Ziel verbraucht bis zur nächsten Auffrischung
            a.mov(__dword_ptr[r11 + Tmp0], ecx);
            a.mov(__dword_ptr[r11 + Tmp1], edx);
            a.mov(__dword_ptr[r11 + Tmp2], r8d);
            a.mov(__dword_ptr[r11 + Tmp3], r9d);
            Record(g, TypePriestStart);
            Inc(g, CPriestStart);
            a.mov(rax, __qword_ptr[g.Cell(t.PriestSkip)]);
            a.mov(__qword_ptr[rsp], rax);                        // Rücksprung hinter das Zufallswort
            a.mov(eax, 1);
            a.xor(ecx, ecx);
            a.ret();
            a.Label(ref busy);
            Inc(g, CPriestBusy);
            PassThrough(g, not, t.FindInn, false);
        }

        // 0x14EF09 CALL 0xBC1B0 (Verwaltung, Einheit) in Zustand 5 (Weg neu): Holgang (Phase 1) → das eingetragene Lagerfeld,
        // wenn es noch lebt (GlobalId, Typ 10); verschwunden → Holgang beenden (Phase 0) und 0 (Original: Gebet → Kirche).
        // Sonst Original.
        private static void PriestRetarget(Gen g, Targets t)
        {
            Assembler a = g.A;
            Label not = a.CreateLabel(), lost = a.CreateLabel();
            LoadData(g);
            Save(g, false);
            PriestEntry(g, not);
            a.cmp(__dword_ptr[r10 + PPhase], PhaseGoing);
            a.jne(not);
            a.movsxd(rcx, __dword_ptr[r10 + PSector]);
            a.cmp(ecx, 1);
            a.jl(lost);
            a.cmp(ecx, MaxBuildingId);
            a.jg(lost);
            a.imul(rax, rcx, BuildingStride);
            a.add(rax, __qword_ptr[r11 + BuildingBase]);
            a.mov(edx, __dword_ptr[r10 + PSectorGid]);
            a.cmp(edx, __dword_ptr[rax + BGid]);
            a.jne(lost);
            a.cmp(__word_ptr[rax + BType], StockpileType);
            a.jne(lost);
            Inc(g, CPriestRetarget);
            a.mov(eax, ecx);
            a.ret();
            a.Label(ref lost);
            a.mov(__dword_ptr[r10 + PPhase], PhaseNone);
            Inc(g, CPriestLost);
            a.xor(eax, eax);
            a.ret();
            PassThrough(g, not, t.FindInn, false);
        }

        // 0x14EFAF (Ankunft in Zustand 5, 8 Byte "mov [rbx+r15+0x908],r12d" → CALL hierher + 3-Byte-NOP). Läuft im Rahmen
        // von 0x14E4E0: RBX = Einheit·0x490, R15 = Einheitenverwaltung, R12 = 0. Immer zuerst der Originalbefehl.
        // Holgang (Phase 1) → Phase 2, Ereignis "Ankunft" (der Tick bucht die Kerzen), Zustand 1 (heim, Weg neu, Zähler 0) und
        // Rücksprung in den Epilog 0x14F39C statt "ins Wirtshaus" (0x6006D). Sonst Rücksprung hinter die Stelle (Original).
        private static void PriestArrive(Gen g, Targets t)
        {
            Assembler a = g.A;
            Label normal = a.CreateLabel();
            a.mov(__dword_ptr[rbx + r15 + MAux], r12d);          // Original 0x14EFAF
            LoadData(g);
            PriestEntry(g, normal);
            a.cmp(__dword_ptr[r10 + PPhase], PhaseGoing);
            a.jne(normal);
            a.mov(__dword_ptr[r10 + PPhase], PhaseReturning);
            a.mov(eax, __dword_ptr[r10 + PChurch]); a.mov(__dword_ptr[r11 + Tmp0], eax);
            a.mov(__dword_ptr[r11 + Tmp1], 0);
            a.mov(eax, __dword_ptr[r10 + PSector]); a.mov(__dword_ptr[r11 + Tmp2], eax);
            a.mov(eax, __dword_ptr[r10 + PSectorGid]); a.mov(__dword_ptr[r11 + Tmp3], eax);
            Record(g, TypePriestArrive);
            Inc(g, CPriestArrive);
            a.mov(__dword_ptr[rbx + r15 + MState], PriestStateHome);   // Zustand 1, Folgezustand 0
            a.mov(__word_ptr[rbx + r15 + MPathNew], 1);
            a.mov(__word_ptr[rbx + r15 + MTimer], 0);
            a.mov(rax, __qword_ptr[g.Cell(t.PriestDone)]);
            a.mov(__qword_ptr[rsp], rax);
            a.Label(ref normal);
            a.ret();
        }

        /// <summary>Patch für 0x14EFAF: CALL rel32 auf den Ankunfts-Stub + 3-Byte-NOP (8 Byte). Null außerhalb ±2 GB.</summary>
        internal static byte[] PriestArrivePatch(ulong site, ulong entry)
        {
            byte[] call = CallPatch(site, entry);
            if (call == null) return null;
            return new byte[] { call[0], call[1], call[2], call[3], call[4], 0x0F, 0x1F, 0x00 };
        }

        // ================================================================ Entbindung

        /// <summary>Trampoline sind Blattfunktionen (Rücksprungadresse bei [RSP], kein Prolog).</summary>
        internal static readonly byte[] LeafUnwind = { 0x01, 0x00, 0x00, 0x00 };

        // Inline-Stubs laufen im Rahmen von 0x139950 (UNWIND_INFO 0x2370A4, Prolog 0x76, 10 Codes), abgeflacht auf Prolog 0:
        // SAVE_NONVOL RSI@0x78, RBP@0x70, ALLOC_SMALL 0x40, PUSH R15, R13, R12, RDI, RBX (Reihenfolge wie im Modul).
        internal static readonly byte[] BrewerUnwind =
        {
            0x01, 0x00, 0x0A, 0x00,
            0x00, 0x64, 0x0F, 0x00,   // SAVE_NONVOL RSI, [RSP+0x0F*8]
            0x00, 0x54, 0x0E, 0x00,   // SAVE_NONVOL RBP, [RSP+0x0E*8]
            0x00, 0x72,               // ALLOC_SMALL 0x40
            0x00, 0xF0,               // PUSH_NONVOL R15
            0x00, 0xD0,               // PUSH_NONVOL R13
            0x00, 0xC0,               // PUSH_NONVOL R12
            0x00, 0x70,               // PUSH_NONVOL RDI
            0x00, 0x30,               // PUSH_NONVOL RBX
        };

        /// <summary>Originale UNWIND_INFO von 0x139950 im geprüften Build (zum Vergleich beim Start).</summary>
        internal const int BrewerUnwindInfoRva = 0x2370A4;
        internal static readonly byte[] BrewerUnwindOriginal =
        {
            0x01, 0x76, 0x0A, 0x00, 0x76, 0x64, 0x0F, 0x00, 0x71, 0x54, 0x0E, 0x00, 0x0D, 0x72, 0x09, 0xF0,
            0x07, 0xD0, 0x05, 0xC0, 0x03, 0x70, 0x02, 0x30,
        };

        private static void AppendUnwind(List<byte> bytes, ulong codeBase, Code code, AssemblerResult result,
            List<(Label Begin, Label End, bool Brewer)> regions)
        {
            while (bytes.Count % 4 != 0) bytes.Add(0xCC);
            int leaf = bytes.Count;
            bytes.AddRange(LeafUnwind);
            int brewer = bytes.Count;
            bytes.AddRange(BrewerUnwind);
            while (bytes.Count % 4 != 0) bytes.Add(0);
            code.UnwindTableOffset = bytes.Count;
            code.UnwindEntryCount = regions.Count;
            foreach (var r in regions)   // in Code-Reihenfolge erzeugt → aufsteigend sortiert
            {
                int begin = (int)(result.GetLabelRIP(r.Begin) - codeBase);
                int end = (int)(result.GetLabelRIP(r.End) - codeBase);
                foreach (int v in new[] { begin, end, r.Brewer ? brewer : leaf })
                    for (int i = 0; i < 4; i++) bytes.Add((byte)(v >> (8 * i)));
            }
        }

        // ================================================================ Patches

        /// <summary>CALL rel32 auf das Trampolin (5 Byte). Null, wenn das Trampolin außerhalb ±2 GB liegt.</summary>
        internal static byte[] CallPatch(ulong site, ulong target)
        {
            long rel = (long)target - (long)(site + CallLength);
            if (rel < int.MinValue || rel > int.MaxValue) return null;
            int r = (int)rel;
            return new byte[] { 0xE8, (byte)r, (byte)(r >> 8), (byte)(r >> 16), (byte)(r >> 24) };
        }

        /// <summary>JMP [RIP+0] mit absolutem Ziel (14 Byte), Rest INT3.</summary>
        internal static byte[] JumpPatch(ulong entry, int length)
        {
            var patch = new byte[length];
            for (int i = 0; i < patch.Length; i++) patch[i] = 0xCC;
            patch[0] = 0xFF; patch[1] = 0x25;
            // 0.8.2: Verschiebung disp32 = 0 (Ziel direkt hinter dem Befehl). 0.8.0/0.8.1 ließen hier INT3 (0xCC) stehen →
            // JMP [RIP−0x33333334] → Zugriffsverletzung an 0x139CD9 (Abnahme Kette Lauf 2).
            patch[2] = patch[3] = patch[4] = patch[5] = 0;
            for (int i = 0; i < 8; i++) patch[6 + i] = (byte)(entry >> (8 * i));
            return patch;
        }

        /// <summary>Ziel eines CALL rel32 an <paramref name="site"/> aus den 5 gelesenen Bytes, sonst -1.</summary>
        internal static long CallTarget(long site, byte[] bytes)
        {
            if (bytes == null || bytes.Length != CallLength || bytes[0] != 0xE8) return -1;
            int rel = bytes[1] | bytes[2] << 8 | bytes[3] << 16 | bytes[4] << 24;
            return site + CallLength + rel;
        }

        private sealed class ListWriter : CodeWriter
        {
            public readonly List<byte> Bytes = new List<byte>();
            public override void WriteByte(byte value) => Bytes.Add(value);
        }
    }
}
