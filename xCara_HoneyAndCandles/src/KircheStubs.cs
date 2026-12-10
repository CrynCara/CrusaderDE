// Maschinencode für "Kerzen in Kirchengebäuden" Stufe A (0.7.0): Segensdauer (H1) und Segensabdeckung (H2).
//
// Recherche: <doc> §1.2, §2.2, §4.1, §4.2. Geprüft nur für CrusaderDE.dll
// SHA-256 FBCB9319…2831E2. Beide Stellen werden per JMP [RIP] (14 Byte) betreten und laufen im Rahmen der nativen
// Funktion (keine Aufrufe, kein Stapel, keine nicht-flüchtigen Register verändert).
//
// H1 0x14ECB2/17 im Priester-Update FUN_18014e4e0 (Zustand 8, Bauer erreicht):
//     original  MOV dword [R15+RBP+0xA3C],0x1F40 (12 B)  ; Segenszähler des Bauern (+0x3E0) = 8000
//               JMP 0x14F39C (5 B)                       ; Epilog
//     Kontext   R15 = Einheitenverwaltung (Modul+0x67E8400, LEA bei 0x14E503, einziger Schreiber), RBP = Ziel·0x490
//               (IMUL bei 0x14EC2A), EAX = 9 (bleibt unverändert: das Original kehrt mit EAX = 9 zurück).
//               Frei: RCX, RDX, R8–R11 (0x14F39C lädt RBX/RBP/RSI vom Stapel, POPt den Rest, RET).
//     Stub      Priester = [0x9302C4]; Kirche n = Einheit +0x334 (Verwaltung+0x990), GlobalId Einheit +0x364 (+0x9C0).
//               n in 1..3999, Gid[n] == GlobalId und Duration[n] > 8000 → Zähler = Duration[n] (Kerzen-Kirche),
//               sonst 8000 (Vanilla, auch jede KI und jeder Spieler ohne Kerzen). Dann JMP 0x14F39C.
// H2 0xCDC5C/16 in der Statistik FUN_1800cdb20 (Prozent gesegnet), Sprungziel aus 0xCDC41/0xCDC53 und Durchfall:
//     original  MOV [R8+0x21BC],EAX (7 B)                ; → Spieler +0x2240 r_BlessedCiviliansPercent2
//               CMP [R10+0x1812D4],R12D (7 B); JZ 0xCDCC1 (2 B)
//     Kontext   R10 = G (MOV R10,RCX bei 0xCDB38), R8 = P(p)+0x84 = G+0x134480+(p−1)·0x583C, RBX = Modul+0x87EEDBE+2(p−1)
//               (LEA bei 0xCDB3B, ADD RBX,2 je Spieler bei 0xCDE10), R12 = 0, EAX = Prozent (0..100).
//               Frei: RCX, RDX, R9 (alle drei werden auf jedem Folgepfad vor dem Lesen neu geschrieben).
//     Stub      p−1 = (RBX − Basis)/2, nur 0..7 und nur wenn R8 genau zu p passt; Raw[p] = EAX;
//               Bonus[p] > 0 → EAX = min(100, EAX + Bonus[p]); Final[p] = EAX. Speichern wie das Original, dann der
//               Vergleich wie das Original und JMP 0xCDCC1 (gleich) bzw. 0xCDC6C (ungleich).
//     HUD (0x19E397), Berater, Bericht und SE-Beliebtheit (BulkPlayerDetours.cs:312, r_BlessedCiviliansPercent2) lesen
//     genau diesen gespeicherten Wert; die Kopie 0x227E entsteht daraus im nächsten Schritt (FUN_1800cc7d0).
//
// Datenblock (eigener RW-Speicher, nur der Simulationsthread schreibt: Tick-Callback und die beiden Stubs; Diagnose
// liest einzelne ausgerichtete Int32):
//   +0x00 Extended   Segnungen mit verlängerter Dauer (H1, Prozess)
//   +0x04 Vanilla    Segnungen mit 8000 (H1, Prozess)
//   +0x08 Raised     Statistik-Durchläufe mit Bonus > 0 (H2, Prozess)
//   +0x0C Calls      Statistik-Durchläufe gesamt (H2, Prozess)
//   +0x40 Bonus[9]   Zuschlag in Prozentpunkten je Spieler (Index = Spieler 0..8, 0 = Vanilla)
//   +0x80 Raw[9]     Prozent gesegnet vor dem Zuschlag (letzter Durchlauf)
//   +0xC0 Final[9]   gespeicherter Prozentwert nach dem Zuschlag
//   +0x100           Gid[4000]       GlobalId der Kerzen-Kirche je Gebäude-ID (0 = keine)
//   +0x100+16000     Duration[4000]  Segensdauer in Ticks (0 = Vanilla)
//   +0x100+32000     Blessed[4000]   verlängerte Segnungen je Gebäude-ID (Diagnose)
// Diese Datei hängt nur von Iced ab und wird zusätzlich vom Stub-Test eingebunden.
using System.Collections.Generic;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    internal static class KircheStubs
    {
        // ---- RVAs (CrusaderDE.dll FBCB9319…2831E2)
        internal const int CurrentUnitRva = 0x9302C4;
        internal const int DurationSiteRva = 0x14ECB2, DurationSiteLength = 17;
        internal const int DurationContinuationRva = 0x14F39C, DurationContinuationLength = 15;
        internal const int CoverageSiteRva = 0xCDC5C, CoverageSiteLength = 16;
        internal const int CoverageNotZeroRva = 0xCDC6C, CoverageZeroRva = 0xCDCC1, CoverageTargetLength = 7;
        internal const int PlayerCursorRva = 0x87EEDBE;      // RBX-Startwert in 0xCDB20 (LEA RBX,[RIP+…] bei 0xCDB3B)
        // Beobachtete Stellen, auf denen der Registerkontext beruht (nur prüfen, nie schreiben)
        internal const int ManagerLeaRva = 0x14E503, ManagerLeaLength = 7;      // LEA R15,[Einheitenverwaltung]
        internal const int TargetLoadRva = 0x14EC18, TargetLoadLength = 9;      // MOVSX RAX,[unit+0x39A] (→ IMUL RBP)
        internal const int CursorSetupRva = 0xCDB38, CursorSetupLength = 10;    // MOV R10,RCX; LEA RBX,[…]
        internal const int RecordSetupRva = 0xCDB54, RecordSetupLength = 7;     // LEA R8,[RCX+0x134480]
        internal const int CursorStepRva = 0xCDE10, CursorStepLength = 11;      // ADD RBX,2; ADD R8,0x583C

        // Originalbytes (Datei des geprüften Builds, ohne Relokationen)
        internal static readonly byte[] DurationSiteOriginal =
        {
            0x41, 0xC7, 0x84, 0x2F, 0x3C, 0x0A, 0x00, 0x00, 0x40, 0x1F, 0x00, 0x00,   // mov dword [r15+rbp+0xA3C],0x1F40
            0xE9, 0xD9, 0x06, 0x00, 0x00,                                           // jmp 0x14F39C
        };
        internal static readonly byte[] CoverageSiteOriginal =
        {
            0x41, 0x89, 0x80, 0xBC, 0x21, 0x00, 0x00,                               // mov [r8+0x21BC],eax
            0x45, 0x39, 0xA2, 0xD4, 0x12, 0x18, 0x00,                               // cmp [r10+0x1812D4],r12d
            0x74, 0x55,                                                             // jz 0xCDCC1
        };
        internal const string DurationSiteSha = "11B06CC8F2DA1557B97F664D04684FB49D1C4C69D8F584E822A2583CA7B58934";
        internal const string DurationContinuationSha = "F57A12F3DA438639A043B74BD761438EFE9ACAC62C4340BF113F8FB960AB435D";
        internal const string CoverageSiteSha = "C09133A397A6DEB154F7D6F3526680550BD9A8F970CFC6DC0AF950931C8DD073";
        internal const string CoverageNotZeroSha = "32EF9DDC4A672D7AA80B6AF7A1AC8F4434924B3C33B6E21DA60F23014EEAF467";
        internal const string CoverageZeroSha = "66BB44ACD9DA305624E286555D1F4CB36BD1324D78F5B659059BB110B02FCE2B";
        internal const string ManagerLeaSha = "21FC1D6329C1E95C7577440AA8F673977EE1502470E28510634F5E55AB4B1D48";
        internal const string TargetLoadSha = "2D8637619A2D8ADF89F2B5C18D9968E5B6C25F68318F70FFBB342B0E3B6AF76D";
        internal const string CursorSetupSha = "6311771642C9E39DA28B50A6938C138CF1A22CA53555195CDF3B1E07B4953820";
        internal const string RecordSetupSha = "13B649998218D808FF3FB65A7FEA4EF9202904247FA18BEDF7AD152939BA7AEE";
        internal const string CursorStepSha = "747FE9E7240BE4F61DAAB019D44E0B36E70564D4490725536BA76B0CBA8F6AE7";

        // ---- Felder
        internal const int VanillaDuration = 8000;            // 0x1F40
        internal const int UnitStride = 0x490;
        internal const int UnitWorkplace = 0x990;             // Einheit +0x334 (Verwaltung + 0x65C + Versatz)
        internal const int UnitWorkplaceGid = 0x9C0;          // Einheit +0x364
        internal const int UnitBlessTimer = 0xA3C;            // Einheit +0x3E0 r_BlessedElapseTickTimer
        internal const int MaxBuildingId = 3999;
        internal const int RecordsFromG = 0x12EBC0, PlayerStride = 0x583C;
        internal const int R8Bias = 0x84;                     // R8 = P(p) + 0x84
        internal const int FirstR8FromG = RecordsFromG + PlayerStride + R8Bias;   // 0x134480 (p = 1)
        internal const int PercentFromR8 = 0x21BC;            // R8 + 0x21BC = P(p) + 0x2240
        internal const int FlagFromG = 0x1812D4;              // [R10+0x1812D4] (Original-Vergleich)
        internal const int PercentField = 0x2240;             // r_BlessedCiviliansPercent2

        // ---- Datenblock
        internal const int Extended = 0x00, Vanilla = 0x04, Raised = 0x08, Calls = 0x0C;
        internal const int Bonus = 0x40, Raw = 0x80, Final = 0xC0;
        internal const int TableEntries = MaxBuildingId + 1;
        internal const int Gid = 0x100, Duration = Gid + 4 * TableEntries, Blessed = Duration + 4 * TableEntries;
        internal const int DataSize = Blessed + 4 * TableEntries;

        internal sealed class Targets
        {
            public ulong CurrentUnit;          // Modul + 0x9302C4
            public ulong DurationContinuation; // Modul + 0x14F39C
            public ulong CoverageNotZero;      // Modul + 0xCDC6C
            public ulong CoverageZero;         // Modul + 0xCDCC1
            public ulong PlayerCursor;         // Modul + 0x87EEDBE
            public ulong Data;
        }

        internal sealed class Code
        {
            public byte[] Bytes;
            public ulong DurationEntry, CoverageEntry;
            public int CodeLength;
            public int UnwindTableOffset, UnwindEntryCount;
        }

        internal static Code Build(ulong codeBase, Targets t)
        {
            var a = new Assembler(64);
            Label duration = a.CreateLabel("duration"), coverage = a.CreateLabel("coverage");

            // ---- H1: Segensdauer ----
            a.Label(ref duration);
            {
                Label vanilla = a.CreateLabel(), store = a.CreateLabel(), cont = a.CreateLabel();
                a.mov(r10, t.Data);
                a.mov(r11, t.CurrentUnit);
                a.movsxd(r11, __dword_ptr[r11]);
                a.imul(rcx, r11, UnitStride);
                a.movsx(rdx, __word_ptr[rcx + r15 + UnitWorkplace]);   // Kirche des Priesters
                a.lea(r9, __[rdx - 1]);
                a.cmp(r9, MaxBuildingId - 1);
                a.ja(vanilla);                                           // vorzeichenlos: 0 und negativ ebenfalls
                a.mov(r9d, __dword_ptr[rcx + r15 + UnitWorkplaceGid]);
                a.test(r9d, r9d);
                a.jz(vanilla);
                a.cmp(r9d, __dword_ptr[r10 + rdx * 4 + Gid]);
                a.jne(vanilla);
                a.mov(r8d, __dword_ptr[r10 + rdx * 4 + Duration]);
                a.cmp(r8d, VanillaDuration);
                a.jle(vanilla);                                          // nur verlängern, nie verkürzen
                a.inc(__dword_ptr[r10 + rdx * 4 + Blessed]);
                a.inc(__dword_ptr[r10 + Extended]);
                a.jmp(store);
                a.Label(ref vanilla);
                a.mov(r8d, VanillaDuration);
                a.inc(__dword_ptr[r10 + Vanilla]);
                a.Label(ref store);
                a.mov(__dword_ptr[r15 + rbp + UnitBlessTimer], r8d);    // wie das Original, nur mit Wert aus R8D
                a.jmp(__qword_ptr[cont]);
                a.Label(ref cont);
                a.dq(t.DurationContinuation);
            }

            // ---- H2: Segensabdeckung ----
            a.Label(ref coverage);
            {
                Label store = a.CreateLabel(), done = a.CreateLabel(), zero = a.CreateLabel(), zeroCell = a.CreateLabel(), notZeroCell = a.CreateLabel();
                a.mov(rdx, t.PlayerCursor);
                a.mov(rcx, rbx);
                a.sub(rcx, rdx);
                a.shr(rcx, 1);                                           // p − 1 (bei passendem RBX)
                a.cmp(rcx, 7);
                a.ja(store);                                             // unbekannter Spieler: Vanilla
                a.imul(rdx, rcx, PlayerStride);
                a.add(rdx, r10);
                a.add(rdx, FirstR8FromG);
                a.cmp(rdx, r8);
                a.jne(store);                                            // R8 passt nicht zu p: Vanilla
                a.mov(r9, t.Data);
                a.inc(__dword_ptr[r9 + Calls]);
                a.mov(__dword_ptr[r9 + rcx * 4 + (Raw + 4)], eax);
                a.mov(edx, __dword_ptr[r9 + rcx * 4 + (Bonus + 4)]);
                a.test(edx, edx);
                a.jle(done);
                a.add(eax, edx);
                {
                    Label capped = a.CreateLabel();
                    a.cmp(eax, 100);
                    a.jle(capped);
                    a.mov(eax, 100);
                    a.Label(ref capped);
                }
                a.inc(__dword_ptr[r9 + Raised]);
                a.Label(ref done);
                a.mov(__dword_ptr[r9 + rcx * 4 + (Final + 4)], eax);
                a.Label(ref store);
                a.mov(__dword_ptr[r8 + PercentFromR8], eax);             // wie das Original
                a.cmp(__dword_ptr[r10 + FlagFromG], r12d);               // wie das Original (Flags für JZ)
                a.je(zero);
                a.jmp(__qword_ptr[notZeroCell]);
                a.Label(ref zero);
                a.jmp(__qword_ptr[zeroCell]);
                a.Label(ref notZeroCell);
                a.dq(t.CoverageNotZero);
                a.Label(ref zeroCell);
                a.dq(t.CoverageZero);
            }

            var writer = new ListWriter();
            AssemblerResult result = a.Assemble(writer, codeBase, BlockEncoderOptions.ReturnNewInstructionOffsets);
            var code = new Code
            {
                DurationEntry = result.GetLabelRIP(duration),
                CoverageEntry = result.GetLabelRIP(coverage),
                CodeLength = writer.Bytes.Count,
            };
            AppendUnwind(writer.Bytes, codeBase, code);
            code.Bytes = writer.Bytes.ToArray();
            return code;
        }

        // Entbindung: beide Stubs laufen im Rahmen ihrer nativen Funktion, abgeflacht auf Prolog 0 (alle Codes sofort gültig).
        //   H1 im Rahmen von 0x14E4E0 (UNWIND_INFO 0x23736C, Prolog 0x1C, 12 Codes): SAVE_NONVOL RSI@0x70, RBP@0x68,
        //      RBX@0x60, ALLOC_SMALL 0x30, PUSH R15, R14, R13, R12, RDI.
        //   H2 im Rahmen von 0xCDB20 (UNWIND_INFO 0x2307E4, Prolog 0x18, 11 Codes): SAVE_NONVOL RSI@0x40, RBP@0x38,
        //      RBX@0x30, PUSH R15, R14, R13, R12, RDI (kein ALLOC).
        internal static readonly byte[] DurationUnwind =
        {
            0x01, 0x00, 0x0C, 0x00,
            0x00, 0x64, 0x0E, 0x00,   // SAVE_NONVOL RSI, [RSP+0x0E*8]
            0x00, 0x54, 0x0D, 0x00,   // SAVE_NONVOL RBP, [RSP+0x0D*8]
            0x00, 0x34, 0x0C, 0x00,   // SAVE_NONVOL RBX, [RSP+0x0C*8]
            0x00, 0x52,               // ALLOC_SMALL 0x30
            0x00, 0xF0,               // PUSH_NONVOL R15
            0x00, 0xE0,               // PUSH_NONVOL R14
            0x00, 0xD0,               // PUSH_NONVOL R13
            0x00, 0xC0,               // PUSH_NONVOL R12
            0x00, 0x70,               // PUSH_NONVOL RDI
        };
        internal static readonly byte[] CoverageUnwind =
        {
            0x01, 0x00, 0x0B, 0x00,
            0x00, 0x64, 0x08, 0x00,   // SAVE_NONVOL RSI, [RSP+0x08*8]
            0x00, 0x54, 0x07, 0x00,   // SAVE_NONVOL RBP, [RSP+0x07*8]
            0x00, 0x34, 0x06, 0x00,   // SAVE_NONVOL RBX, [RSP+0x06*8]
            0x00, 0xF0,               // PUSH_NONVOL R15
            0x00, 0xE0,               // PUSH_NONVOL R14
            0x00, 0xD0,               // PUSH_NONVOL R13
            0x00, 0xC0,               // PUSH_NONVOL R12
            0x00, 0x70,               // PUSH_NONVOL RDI
            0x00, 0x00,               // Füllung auf gerade Code-Anzahl
        };

        private static void AppendUnwind(List<byte> bytes, ulong codeBase, Code code)
        {
            int h1 = (int)(code.DurationEntry - codeBase), h2 = (int)(code.CoverageEntry - codeBase);
            if (!(h1 < h2 && h2 < code.CodeLength)) throw new System.InvalidOperationException("Unerwartete Stub-Reihenfolge.");
            while (bytes.Count % 4 != 0) bytes.Add(0xCC);
            int i1 = Put(bytes, DurationUnwind), i2 = Put(bytes, CoverageUnwind);
            code.UnwindTableOffset = bytes.Count;
            code.UnwindEntryCount = 2;
            foreach (int v in new[] { h1, h2, i1, h2, code.CodeLength, i2 })
                for (int i = 0; i < 4; i++) bytes.Add((byte)(v >> (8 * i)));
        }

        private static int Put(List<byte> bytes, byte[] info)
        {
            int at = bytes.Count;
            bytes.AddRange(info);
            while (bytes.Count % 4 != 0) bytes.Add(0);
            return at;
        }

        /// <summary>Patch für eine Stelle: JMP [RIP+0] mit absolutem Ziel (14 Byte, kein Register verändert), Rest INT3.</summary>
        internal static byte[] SitePatch(ulong entry, int length)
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
