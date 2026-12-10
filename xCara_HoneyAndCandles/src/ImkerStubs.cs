// Maschinencode für den sichtbaren Imker (0.5.0): Ablieferung eines Bienenstock-Arbeiters am Kornspeicher.
//
// Recherche: <doc> §2.3/§4.1. Arbeiter = Milchbauer (Chimp 14, Funktion 0x136D40).
// Ersetzt werden die 37 Byte 0x137371..0x137396 im Zustand 5 (Ankunft am Kornspeicher, nach 0xC9080 "nah genug" und
// 0xBD470 "Platz frei"): MOVSXD RAX,[0x9302C4]; LEA R9D,[RDI+0xB]; IMUL R8,RAX,0x490; MOV [RSP+0x30],ESI;
// MOV RCX,R14; MOV [RSP+0x28],0xFA; MOV [RSP+0x20],ESI — die Argumente von 0xB6100 (Käse +1, Kapazität 250).
// Ab 0x137396 liegt APIShareds ProductionGoodsReceived-Quelle "Cattle" (Exclusive 0x137396/22, ruft 0xB6100 und meldet
// den Eingang); danach Käsestatistik (0x1373AC..0x1373F5). Deshalb hier NUR die Argumentvorbereitung:
//   Arbeiter eines Bienenstocks (Einheit +0x334 → Gebäude Typ 102, GlobalId Einheit +0x364 = Gebäude +0x134):
//       Ankunft in den Ring schreiben (kein 0xB6100, kein Käse, keine Käsestatistik, kein ProductionGoodsReceived),
//       Traglast −1 (wie nativ bei 0x1373CD), weiter bei 0x1373F5 (Ton/Weiterlauf unverändert).
//   Arbeitsstätte vom Typ 102 mit fremder GlobalId (Bienenstock ersetzt, Arbeiter noch unterwegs): Stück verworfen
//       (Zähler "Dropped"), Traglast −1, weiter bei 0x1373F5 – nie Käse.
//   jeder andere Milchbauer: dieselben sieben Befehle wie das Original, dann JMP [0x137396] (APIShareds Haken bzw.
//       das Original), Register und Stapel exakt wie nativ.
// Kontext (verifiziert in 0x136D40): R13 = Einheitenverwaltung (Modul+0x67E8400, Einheit n bei R13+0x65C+n·0x490),
// R14 = Gebäudeverwaltung (Modul+0x64CCBB0, Gebäude n bei R14+n·0x32C), EDI = 0, ESI = 1, R12D = 2. Frei: RAX, RCX,
// RDX, R8–R11 (0x1373F5 lädt alles neu). Betreten per JMP [RIP] (14 Byte) im Rahmen von 0x136D40.
//
// Ring (eigener RW-Speicher, nur der Simulationsthread schreibt: Stub im Einheiten-Update, Tick-Callback liest):
//   +0x00 Write (Zähler), +0x04 Read (Zähler, nur der Tick), +0x08 Überlauf, +0x0C Ankünfte gesamt, +0x10 verworfen,
//   ab +0x40 Capacity Einträge zu je 32 Byte: Bienenstock-ID, -GlobalId, Kornspeicher-ID, -GlobalId, Spieler,
//   Einheit, Menge (1), Art. Seit 0.8.0 liest der Stub die Art aus der BuildingStates-Tabelle "honey" des Bienenstocks
//   (Kopfzelle +0x20 = NativeAddress, Eintrag 16 Byte, GlobalId bei +0, Wert 3 "carry-load-kind" bei +7); ohne Tabelle
//   oder bei fremder GlobalId 0 (Honig).
// Diese Datei hängt nur von Iced ab und wird zusätzlich vom Stub-Test eingebunden.
using System.Collections.Generic;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    internal static class ImkerStubs
    {
        // ---- RVAs (CrusaderDE.dll FBCB9319…2831E2)
        internal const int CurrentUnitRva = 0x9302C4;
        internal const int SiteRva = 0x137371, SiteLength = 37;
        internal const int ResumeRva = 0x137396;          // APIShared "Cattle"-Quelle bzw. Original (Exclusive von APIShared)
        internal const int ContinuationRva = 0x1373F5, ContinuationLength = 14;
        internal const int DemandTableRva = 0x2E5DE0, WorkerTypeTableRva = 0x2E4E20;
        internal const int BeehiveType = 102;
        internal const int DemandRva = DemandTableRva + BeehiveType * 4;          // 0x2E5F78
        internal const int WorkerTypeRva = WorkerTypeTableRva + BeehiveType * 4;  // 0x2E4FB8
        internal const int DairyFarmerChimp = 14;
        internal const int DairyFarmerFunctionRva = 0x136D40;

        // Originalbytes (Datei des geprüften Builds)
        internal static readonly byte[] SiteOriginal =
        {
            0x48, 0x63, 0x05, 0x4C, 0x8F, 0x7F, 0x00,             // movsxd rax,[rip+0x7F8F4C] = [0x9302C4]
            0x44, 0x8D, 0x4F, 0x0B,                               // lea r9d,[rdi+0xB]
            0x4C, 0x69, 0xC0, 0x90, 0x04, 0x00, 0x00,             // imul r8,rax,0x490
            0x89, 0x74, 0x24, 0x30,                               // mov [rsp+0x30],esi
            0x49, 0x8B, 0xCE,                                     // mov rcx,r14
            0xC7, 0x44, 0x24, 0x28, 0xFA, 0x00, 0x00, 0x00,       // mov dword [rsp+0x28],0xFA
            0x89, 0x74, 0x24, 0x20,                               // mov [rsp+0x20],esi
        };
        internal const string SiteSha = "518CBCF6A9A20DC6D6D66F66760E2DC5FF87C4ACDB5FFFA80667B913A3414688";
        internal const string ContinuationSha = "52D17A037444E69FA3CF73C17F596E65D5075724103CDB180CB027EF6AD74476";
        internal const string ZeroIntSha = "DF3F619804A92FDB4057192DC43DD748EA778ADC52BC498CE80524C014B81119";

        // ---- Felder relativ zu R13 (Einheitenverwaltung) bzw. R14 (Gebäudeverwaltung)
        internal const int UnitStride = 0x490;
        internal const int UnitWorkplace = 0x990;       // Einheit +0x334 r_LinkedProductionBuildingId (Int16)
        internal const int UnitWorkplaceGid = 0x9C0;    // Einheit +0x364 r_LinkedProductionBuildingGlobalId
        internal const int UnitTargetStore = 0x98E;     // Einheit +0x332 Ziel-Lager
        internal const int UnitTargetGid = 0x6F8;       // Einheit +0x9C GlobalId des Ziel-Lagers
        internal const int UnitPlayer = 0x6EE;          // Einheit +0x92 Besitzer
        internal const int UnitCarry = 0x9E0;           // Einheit +0x384 r_CarryGoodAmount
        internal const int BuildingStride = 0x32C;
        internal const int BuildingType = 0x12E, BuildingGid = 0x134, BuildingReadyCounter = 0x1A8;
        /// <summary>SEs GameBuilding beginnt bei Verwaltung + 0x5C + n·0x32C (BuildingsArray nach 23 UInt32): SE-Versatz = nativ − 0x5C.</summary>
        internal const int BuildingRecordBias = 0x5C;
        /// <summary>SEs GameUnit beginnt bei Verwaltung + 0x65C + n·0x490: die R13-Versätze oben = 0x65C + SE-Versatz.</summary>
        internal const int UnitRecordBias = 0x65C;
        internal const int MaxBuildingId = 3999;

        // ---- Ring
        internal const int Write = 0x00, Read = 0x04, Overflow = 0x08, Recorded = 0x0C, Dropped = 0x10;
        /// <summary>Kopfzelle (Int64): NativeAddress der BuildingStates-Tabelle "honey" (0 = keine; dann Art 0).</summary>
        internal const int HiveTableCell = 0x20;
        internal const int HiveEntrySize = 16, HiveCarryKindByte = 4 + 3;
        internal const int Entries = 0x40, EntrySize = 0x20, Capacity = 256;
        internal const int EHive = 0, EHiveGid = 4, EGranary = 8, EGranaryGid = 12, EPlayer = 16, EUnit = 20, EAmount = 24, EKind = 28;
        internal const int DataSize = Entries + Capacity * EntrySize;

        internal sealed class Targets
        {
            public ulong CurrentUnit;     // Modul + 0x9302C4
            public ulong Resume;          // Modul + 0x137396
            public ulong Continuation;    // Modul + 0x1373F5
            public ulong Data;            // Ring
        }

        internal sealed class Code
        {
            public byte[] Bytes;
            public ulong Entry;
            public int CodeLength;
            public int UnwindTableOffset, UnwindEntryCount;
        }

        internal static Code Build(ulong codeBase, Targets t)
        {
            var a = new Assembler(64);
            Label entry = a.CreateLabel("entry"), native = a.CreateLabel("native"), overflow = a.CreateLabel("overflow"), dropped = a.CreateLabel("dropped"),
                  carry = a.CreateLabel("carry"), contCell = a.CreateLabel("cont"), resumeCell = a.CreateLabel("resume"),
                  kindDone = a.CreateLabel("kindDone");

            a.Label(ref entry);
            a.mov(rax, t.CurrentUnit);
            a.movsxd(rax, __dword_ptr[rax]);
            a.imul(rcx, rax, UnitStride);
            a.movsx(rdx, __word_ptr[rcx + r13 + UnitWorkplace]);   // Arbeitsstätte (1..3999)
            a.lea(r8, __[rdx - 1]);
            a.cmp(r8, MaxBuildingId - 1);
            a.ja(native);                                           // vorzeichenlos: 0 und negativ ebenfalls
            a.imul(r8, rdx, BuildingStride);
            a.cmp(__word_ptr[r8 + r14 + BuildingType], BeehiveType);
            a.jne(native);
            a.mov(r9d, __dword_ptr[r8 + r14 + BuildingGid]);
            a.cmp(r9d, __dword_ptr[rcx + r13 + UnitWorkplaceGid]);
            a.jne(dropped);                                         // Typ 102, aber nicht (mehr) dieser Bienenstock: nie Käse

            // Ankunft aufzeichnen
            a.mov(r10, t.Data);
            a.mov(eax, __dword_ptr[r10 + Write]);
            a.mov(r11d, eax);
            a.sub(r11d, __dword_ptr[r10 + Read]);
            a.cmp(r11d, Capacity);
            a.jae(overflow);
            a.and(eax, Capacity - 1);
            a.shl(eax, 5);                                          // × EntrySize
            a.lea(r11, __[r10 + rax + Entries]);
            a.mov(__dword_ptr[r11 + EHive], edx);
            a.mov(__dword_ptr[r11 + EHiveGid], r9d);
            a.movsx(eax, __word_ptr[rcx + r13 + UnitTargetStore]);
            a.mov(__dword_ptr[r11 + EGranary], eax);
            a.mov(eax, __dword_ptr[rcx + r13 + UnitTargetGid]);
            a.mov(__dword_ptr[r11 + EGranaryGid], eax);
            a.movsx(eax, __word_ptr[rcx + r13 + UnitPlayer]);
            a.mov(__dword_ptr[r11 + EPlayer], eax);
            a.mov(rax, t.CurrentUnit);
            a.mov(eax, __dword_ptr[rax]);
            a.mov(__dword_ptr[r11 + EUnit], eax);
            a.mov(__dword_ptr[r11 + EAmount], 1);
            // Art aus der Tabelle des Bienenstocks (0.8.0): Eintrag = Tabelle + Bienenstock·16, GlobalId muss passen.
            a.mov(__dword_ptr[r11 + EKind], 0);
            a.mov(rax, __qword_ptr[r10 + HiveTableCell]);
            a.test(rax, rax);
            a.jz(kindDone);
            a.mov(r8, rdx);                                         // R8 wird danach nicht mehr gebraucht (0x1373F5 lädt neu)
            a.shl(r8, 4);
            a.add(rax, r8);
            a.cmp(r9d, __dword_ptr[rax]);
            a.jne(kindDone);
            a.movzx(eax, __byte_ptr[rax + HiveCarryKindByte]);
            a.mov(__dword_ptr[r11 + EKind], eax);
            a.Label(ref kindDone);
            a.inc(__dword_ptr[r10 + Write]);
            a.inc(__dword_ptr[r10 + Recorded]);
            a.jmp(carry);
            a.Label(ref overflow);
            a.inc(__dword_ptr[r10 + Overflow]);                     // Ring voll (nie erwartet: Tick leert jeden Schritt) → Last verloren
            a.jmp(carry);
            a.Label(ref dropped);
            a.mov(r10, t.Data);
            a.inc(__dword_ptr[r10 + Dropped]);
            a.Label(ref carry);
            a.dec(__word_ptr[rcx + r13 + UnitCarry]);               // wie nativ 0x1373CD
            a.jmp(__qword_ptr[contCell]);

            // Jeder andere Milchbauer: Original-Argumentvorbereitung, dann 0x137396 (RAX = Einheit wie nativ)
            a.Label(ref native);
            a.mov(rax, t.CurrentUnit);
            a.movsxd(rax, __dword_ptr[rax]);
            a.lea(r9d, __[rdi + 0xB]);
            a.imul(r8, rax, UnitStride);
            a.mov(__dword_ptr[rsp + 0x30], esi);
            a.mov(rcx, r14);
            a.mov(__dword_ptr[rsp + 0x28], 0xFA);
            a.mov(__dword_ptr[rsp + 0x20], esi);
            a.jmp(__qword_ptr[resumeCell]);

            a.Label(ref contCell);
            a.dq(t.Continuation);
            a.Label(ref resumeCell);
            a.dq(t.Resume);

            var writer = new ListWriter();
            AssemblerResult result = a.Assemble(writer, codeBase, BlockEncoderOptions.ReturnNewInstructionOffsets);
            var code = new Code { Entry = result.GetLabelRIP(entry), CodeLength = writer.Bytes.Count };
            AppendUnwind(writer.Bytes, codeBase, code);
            code.Bytes = writer.Bytes.ToArray();
            return code;
        }

        // Entbindung: der Stub läuft im Rahmen von 0x136D40 (dessen UNWIND_INFO 0x237030, Prolog 0x1C, 12 Codes),
        // abgeflacht auf Prolog 0: SAVE_NONVOL RSI@0x88, RBP@0x80, RBX@0x78, ALLOC_SMALL 0x40,
        // PUSH R15, R14, R13, R12, RDI (gleiche Reihenfolge wie im Modul).
        internal static readonly byte[] SiteUnwind =
        {
            0x01, 0x00, 0x0C, 0x00,
            0x00, 0x64, 0x11, 0x00,   // SAVE_NONVOL RSI, [RSP+0x11*8]
            0x00, 0x54, 0x10, 0x00,   // SAVE_NONVOL RBP, [RSP+0x10*8]
            0x00, 0x34, 0x0F, 0x00,   // SAVE_NONVOL RBX, [RSP+0x0F*8]
            0x00, 0x72,               // ALLOC_SMALL 0x40
            0x00, 0xF0,               // PUSH_NONVOL R15
            0x00, 0xE0,               // PUSH_NONVOL R14
            0x00, 0xD0,               // PUSH_NONVOL R13
            0x00, 0xC0,               // PUSH_NONVOL R12
            0x00, 0x70,               // PUSH_NONVOL RDI
        };

        private static void AppendUnwind(List<byte> bytes, ulong codeBase, Code code)
        {
            int begin = (int)(code.Entry - codeBase);
            int end = code.CodeLength;
            while (bytes.Count % 4 != 0) bytes.Add(0xCC);
            int info = bytes.Count;
            bytes.AddRange(SiteUnwind);
            while (bytes.Count % 4 != 0) bytes.Add(0);
            code.UnwindTableOffset = bytes.Count;
            code.UnwindEntryCount = 1;
            foreach (int v in new[] { begin, end, info })
                for (int i = 0; i < 4; i++) bytes.Add((byte)(v >> (8 * i)));
        }

        /// <summary>Die 37 Byte für 0x137371: JMP [RIP+0] mit absolutem Ziel (14 Byte, kein Register verändert), Rest INT3.</summary>
        internal static byte[] SitePatch(ulong entry, int length = SiteLength)
        {
            var patch = new byte[length];
            for (int i = 0; i < patch.Length; i++) patch[i] = 0xCC;
            patch[0] = 0xFF; patch[1] = 0x25;   // jmp qword ptr [rip+0]
            patch[2] = patch[3] = patch[4] = patch[5] = 0;
            for (int i = 0; i < 8; i++) patch[6 + i] = (byte)(entry >> (8 * i));
            return patch;
        }

        private sealed class ListWriter : CodeWriter
        {
            public readonly List<byte> Bytes = new List<byte>();
            public override void WriteByte(byte value) => Bytes.Add(value);
        }
    }
}
