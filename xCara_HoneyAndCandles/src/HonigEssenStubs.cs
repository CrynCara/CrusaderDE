// Maschinencode für "Honig ist essbar" (P1/P2/P3 aus <doc> §7).
//
// Diese Datei hängt nur von Iced (Assembler des Script Extenders) ab und wird zusätzlich vom Stub-Test
// (plugin/BienenstockDE.StubTest) eingebunden, der die Stubs gegen einen nachgebauten Spielersatz ausführt.
//
// Datenblock (eigener, nie freigegebener RW-Speicher; Int32-Felder je Spieler 0..8, Index = Spieler-ID):
//   Edible    Honig, den der Spieler in diesem Schritt essen darf (Bestand − Schuld; 0 = zählt nicht als Sorte)
//   Debt      gegessener, noch nicht aus NativeStorage entnommener Honig (Entnahme im nächsten Tick-Callback)
//   Eaten     gegessener Honig seit Missionsstart/Laden (Diagnose)
//   TrueTypes Sorten beim letzten Essereignis inkl. Honig (0..5; nativ wird höchstens 4 gespeichert)
//   Types     Kopie von 0x20A0 aus dem Tick-Callback (Diagnose)
//   LastBonus zuletzt vergebener Zusatz-Beliebtheitswert für die fünfte Sorte (Diagnose)
//   Forbidden 1 = Spieler hat "Honig nicht essen" gewählt (0.4.0; nur Tick-Callback und Chore lesen/schreiben,
//             die Stubs nie – der Tick setzt dann Edible = 0, damit zählt Honig weder als Sorte noch als Vorrat)
// Nur der Simulationsthread schreibt (Stubs im nativen Schritt, Tick-Callback, Chore, Beliebtheits-Ereignis);
// Diagnose liest einzelne ausgerichtete Int32 (atomar).
using System.Collections.Generic;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    internal static class HonigEssenStubs
    {
        // Datenblock (Byte-Offsets; je Feld 9 Int32 = 36 Byte, auf 0x40 aufgerundet)
        internal const int Edible = 0x00, Debt = 0x40, Eaten = 0x80, TrueTypes = 0xC0, Types = 0x100, LastBonus = 0x140;
        internal const int Forbidden = 0x180;
        internal const int DataSize = 0x1C0;

        // Spielersatz GamePlayerResources: P(p) = G + FirstRecord − Stride + p·Stride (p = 1..8)
        internal const int RecordsFromG = 0x12EBC0;
        internal const int Stride = 0x583C;
        internal const int ActiveA = 0x94, ActiveB = 0x1D4;           // beide > 0 = aktiver Spieler (wie 0xCB9D0)
        internal const int StockBread = 0x208C;                       // Brot, Käse, Fleisch, Äpfel (je +4), ohne "nicht essen"-Sorten
        internal const int StockTotal = 0x209C;                       // r_FoodStockTotal
        internal const int TypesField = 0x20A0;                       // r_PreferredFoodType = Sorten im Lager
        internal const int VarietyField = 0x20A8;                     // r_FoodVarietyAmount = Sorten beim letzten Essen
        internal const int CursorField = 0x20AC;                      // r_FoodTypeConsumptionIndex
        internal const int AccumulatorField = 0x20B4;                 // r_ConsumptionAccumulator
        internal const int RationsPopField = 0x2160;                  // r_RationsPopularityModifier
        internal const int RbxBias = 0x1D4;                           // in 0xCEBF0: RBX = P(p) + 0x1D4

        internal const int HoneySlot = 4;                             // Rotation: 0 Brot, 1 Käse, 2 Fleisch, 3 Äpfel, 4 Honig
        internal const int FirstNativeFood = 10;                      // eGoods Brot = 10 … Äpfel = 13
        internal const int MaxTotalWithHoney = 100000;                // P1-Kappung (15000 × 100000 < 2^31)

        internal sealed class Targets
        {
            public ulong G;              // Spielzustand (Modul + 0x366C210)
            public ulong BuildingManager; // M (Modul + 0x64CCBB0), erstes Argument von 0xC60F0 und 0xB7D80
            public ulong BuildingLoop;   // 0xC60F0
            public ulong Subtract;       // 0xB7D80 (Script-Extender-Detour bleibt wirksam: Aufruf über den Live-Eintrag)
            public ulong Continuation;   // 0xCEECC (Schleifenfortsetzung in 0xCEBF0)
            public ulong Data;           // Datenblock
        }

        internal sealed class Code
        {
            public byte[] Bytes;
            public ulong TypesEntry;     // Ersatz für 0xCB9D0 (P2)
            public ulong EatEntry;       // Ersatz für 0xCEE38..0xCEECC (P3), per JMP betreten, endet mit JMP Continuation
            public ulong TotalsEntry;    // ersetzt LEA RCX,[M] + CALL 0xC60F0 bei 0xCE1AD (P1)
            public int CodeLength;       // Maschinencode; danach Entbindungsdaten
            public int UnwindTableOffset, UnwindEntryCount; // RUNTIME_FUNCTION[] relativ zu codeBase
        }

        /// <summary>Assembliert alle drei Stubs für die Ladeadresse <paramref name="codeBase"/>.</summary>
        internal static Code Build(ulong codeBase, Targets t)
        {
            var a = new Assembler(64);
            Label types = a.CreateLabel("types"), eat = a.CreateLabel("eat"), totals = a.CreateLabel("totals");

            // ---- P2: Sorten im Lager (vollständiger Ersatz von 0xCB9D0, RCX = G) ----
            // Wie das Original: nur aktive Spieler; 0x20A0 = Anzahl(Bestand_i > 0, i = 0..3) + (Edible[p] > 0).
            // Original verändert nur RAX/RDX (RCX bleibt G); wir sichern R8/R9 zusätzlich.
            a.Label(ref types);
            a.push(r8);
            a.push(r9);
            a.lea(r8, __[rcx + (RecordsFromG + Stride)]);
            a.mov(r9, t.Data);
            a.mov(edx, 1);
            {
                Label loop = a.CreateLabel(), next = a.CreateLabel();
                a.Label(ref loop);
                a.cmp(__dword_ptr[r8 + ActiveA], 0);
                a.jle(next);
                a.cmp(__dword_ptr[r8 + ActiveB], 0);
                a.jle(next);
                a.xor(eax, eax);
                for (int i = 0; i < 4; i++)
                {
                    Label skip = a.CreateLabel();
                    a.cmp(__dword_ptr[r8 + (StockBread + 4 * i)], 0);
                    a.jle(skip);
                    a.inc(eax);
                    a.Label(ref skip);
                }
                {
                    Label skip = a.CreateLabel();
                    a.cmp(__dword_ptr[r9 + rdx * 4 + Edible], 0);
                    a.jle(skip);
                    a.inc(eax);
                    a.Label(ref skip);
                }
                a.mov(__dword_ptr[r8 + TypesField], eax);
                a.Label(ref next);
                a.add(r8, Stride);
                a.inc(edx);
                a.cmp(edx, 9);
                a.jl(loop);
            }
            a.pop(r9);
            a.pop(r8);
            a.ret();

            // ---- P3: Essereignis mit Fünfer-Rotation (betreten per JMP an 0xCEE38) ----
            // Kontext (verifiziert, 0xCEBF0): RBX = P(p)+0x1D4, EDI = Spieler, RSP 16-ausgerichtet,
            // [RSP+0x20] = 5. Argument. Frei: RAX, RCX, RDX, R8–R11. Rate/Rationen/KI-×1,8 sind schon verrechnet.
            a.Label(ref eat);
            a.mov(eax, __dword_ptr[rbx + (TypesField - RbxBias)]);
            a.mov(r10, t.Data);
            a.mov(edx, edi);                                       // RDX = Spieler (nullerweitert)
            a.mov(__dword_ptr[r10 + rdx * 4 + TrueTypes], eax);    // wahre Vielfalt inkl. Honig
            {
                Label capped = a.CreateLabel();
                a.cmp(eax, 4);
                a.jle(capped);
                a.mov(eax, 4);                                     // nativ höchstens 4 (SE kennt nur 2/3/4)
                a.Label(ref capped);
            }
            a.mov(__dword_ptr[rbx + (VarietyField - RbxBias)], eax);
            a.mov(__dword_ptr[rbx + (AccumulatorField - RbxBias)], 0);
            a.mov(ecx, 5);                                         // höchstens 5 Versuche – nie eine Endlosschleife
            {
                Label next = a.CreateLabel(), inRange = a.CreateLabel(), honey = a.CreateLabel(),
                      native = a.CreateLabel(), fail = a.CreateLabel(), done = a.CreateLabel();
                a.Label(ref next);
                a.mov(eax, __dword_ptr[rbx + (CursorField - RbxBias)]);
                a.inc(eax);
                a.cmp(eax, HoneySlot);
                a.jbe(inRange);                                    // vorzeichenlos: auch negative Werte → 0
                a.xor(eax, eax);
                a.Label(ref inRange);
                a.mov(__dword_ptr[rbx + (CursorField - RbxBias)], eax);
                a.cmp(eax, HoneySlot);
                a.je(honey);
                a.cmp(__dword_ptr[rbx + rax * 4 + (StockBread - RbxBias)], 0);
                a.jg(native);
                a.Label(ref fail);
                a.dec(ecx);
                a.jnz(next);
                a.jmp(done);                                       // nichts Essbares: nichts essen (kein Hängen)

                a.Label(ref honey);
                a.cmp(__dword_ptr[r10 + rdx * 4 + Edible], 0);
                a.jle(fail);
                a.dec(__dword_ptr[r10 + rdx * 4 + Edible]);
                a.inc(__dword_ptr[r10 + rdx * 4 + Debt]);
                a.inc(__dword_ptr[r10 + rdx * 4 + Eaten]);
                a.jmp(done);

                a.Label(ref native);                               // wie das Original: B7D80(M, Spieler, 10+i, 1, 0)
                a.lea(r8d, __[rax + FirstNativeFood]);
                a.mov(r9d, 1);
                a.mov(__dword_ptr[rsp + 0x20], 0);
                a.mov(edx, edi);
                a.mov(rcx, t.BuildingManager);
                a.mov(rax, t.Subtract);
                a.call(rax);

                a.Label(ref done);
                a.mov(rax, t.Continuation);
                a.jmp(rax);
            }

            // ---- P1: Gesamtvorrat inkl. Honig (ersetzt LEA RCX,[M]; CALL 0xC60F0 an 0xCE1AD, per CALL RAX betreten) ----
            // Erst die native Gebäudeschleife (Kornspeicher-Aggregation), dann 0x209C += Edible[p] für aktive Spieler,
            // bevor KI (0x57330), Monate/Warnungen (0xCEBF0) und HUD 0x209C lesen. 0xCC7D0 setzt 0x209C jeden Schritt zurück.
            a.Label(ref totals);
            a.sub(rsp, 0x28);
            a.mov(rcx, t.BuildingManager);
            a.mov(rax, t.BuildingLoop);
            a.call(rax);
            a.mov(rcx, t.G + RecordsFromG + Stride);
            a.mov(r9, t.Data);
            a.mov(edx, 1);
            {
                Label loop = a.CreateLabel(), next = a.CreateLabel();
                a.Label(ref loop);
                a.cmp(__dword_ptr[rcx + ActiveA], 0);
                a.jle(next);
                a.cmp(__dword_ptr[rcx + ActiveB], 0);
                a.jle(next);
                a.mov(eax, __dword_ptr[r9 + rdx * 4 + Edible]);
                a.test(eax, eax);
                a.jle(next);
                // Kappung: Gesamtvorrat nach Honig höchstens MaxTotalWithHoney, damit 0xCED1F
                // (IMUL ECX,[0x209C] mit ECX ≤ 15000) nie über 2^31 läuft.
                Label add = a.CreateLabel();
                a.mov(r8d, MaxTotalWithHoney);
                a.sub(r8d, __dword_ptr[rcx + StockTotal]);
                a.jle(next);
                a.cmp(eax, r8d);
                a.jle(add);
                a.mov(eax, r8d);
                a.Label(ref add);
                a.add(__dword_ptr[rcx + StockTotal], eax);
                a.Label(ref next);
                a.add(rcx, Stride);
                a.inc(edx);
                a.cmp(edx, 9);
                a.jl(loop);
            }
            a.add(rsp, 0x28);
            a.ret();

            var writer = new ListWriter();
            AssemblerResult result = a.Assemble(writer, codeBase, BlockEncoderOptions.ReturnNewInstructionOffsets);
            var code = new Code
            {
                TypesEntry = result.GetLabelRIP(types),
                EatEntry = result.GetLabelRIP(eat),
                TotalsEntry = result.GetLabelRIP(totals),
                CodeLength = writer.Bytes.Count,
            };
            AppendUnwind(writer.Bytes, codeBase, code);
            code.Bytes = writer.Bytes.ToArray();
            return code;
        }

        // Entbindungsdaten (x64 UNWIND_INFO + RUNTIME_FUNCTION-Tabelle) hinter dem Code, für RtlAddFunctionTable
        // mit BaseAddress = codeBase. Damit laufen SEH-Entbindung und Absturzabbilder durch die Stubs:
        //   types  PUSH R8; PUSH R9            → Prolog 4: UWOP_PUSH_NONVOL R9 @4, R8 @2
        //   eat    läuft im Rahmen von 0xCEBF0 → dessen Entbindung, abgeflacht (Prolog 0, alle Codes sofort gültig):
        //          Kette 0xCEC23 (0x230F1C): SAVE_NONVOL R14@0x30, RDI@0x38, RSI@0x60, RBP@0x50,
        //          Elternteil 0xCEBF0 (0x230F14): ALLOC_SMALL 0x40, PUSH_NONVOL RBX. Ein JMP hinein verlangt
        //          genau diesen Rahmen; Kettenverweise auf das Modul gingen mit eigener BaseAddress nicht.
        //   totals SUB RSP,0x28                → Prolog 4: UWOP_ALLOC_SMALL 0x28
        internal static readonly byte[] TypesUnwind = { 0x01, 0x04, 0x02, 0x00, 0x04, 0x90, 0x02, 0x80 };
        internal static readonly byte[] EatUnwind =
        {
            0x01, 0x00, 0x0A, 0x00,
            0x00, 0xE4, 0x06, 0x00,   // SAVE_NONVOL R14, [RSP+6*8]
            0x00, 0x74, 0x07, 0x00,   // SAVE_NONVOL RDI, [RSP+7*8]
            0x00, 0x64, 0x0C, 0x00,   // SAVE_NONVOL RSI, [RSP+12*8]
            0x00, 0x54, 0x0A, 0x00,   // SAVE_NONVOL RBP, [RSP+10*8]
            0x00, 0x72,               // ALLOC_SMALL (7+1)*8 = 0x40
            0x00, 0x30,               // PUSH_NONVOL RBX
        };
        internal static readonly byte[] TotalsUnwind = { 0x01, 0x04, 0x01, 0x00, 0x04, 0x42, 0x00, 0x00 };

        private static void AppendUnwind(List<byte> bytes, ulong codeBase, Code code)
        {
            int types = (int)(code.TypesEntry - codeBase), eat = (int)(code.EatEntry - codeBase), totals = (int)(code.TotalsEntry - codeBase);
            if (!(types < eat && eat < totals && totals < code.CodeLength))
                throw new System.InvalidOperationException("Unerwartete Stub-Reihenfolge.");
            while (bytes.Count % 4 != 0) bytes.Add(0xCC);
            int typesInfo = Put(bytes, TypesUnwind), eatInfo = Put(bytes, EatUnwind), totalsInfo = Put(bytes, TotalsUnwind);
            code.UnwindTableOffset = bytes.Count;
            code.UnwindEntryCount = 3;
            foreach (int v in new[] { types, eat, typesInfo, eat, totals, eatInfo, totals, code.CodeLength, totalsInfo })
                for (int i = 0; i < 4; i++) bytes.Add((byte)(v >> (8 * i)));
            // Reihenfolge oben: (Begin, End, UnwindData) je Eintrag, aufsteigend nach Begin.
        }

        private static int Put(List<byte> bytes, byte[] info)
        {
            int at = bytes.Count;
            bytes.AddRange(info);
            while (bytes.Count % 4 != 0) bytes.Add(0);
            return at;
        }

        /// <summary>Die 148 Byte für 0xCEE38: absoluter Sprung in den Ess-Stub, Rest INT3 (nie ausgeführt).</summary>
        internal static byte[] EatSitePatch(ulong eatEntry, int length)
        {
            var patch = new byte[length];
            for (int i = 0; i < patch.Length; i++) patch[i] = 0xCC;
            System.Buffer.BlockCopy(AbsoluteBranch(eatEntry, jmp: true), 0, patch, 0, 12);
            return patch;
        }

        /// <summary>12 Byte: MOV RAX, imm64; JMP RAX (jmp=true) bzw. CALL RAX.</summary>
        internal static byte[] AbsoluteBranch(ulong target, bool jmp)
        {
            var b = new byte[12];
            b[0] = 0x48; b[1] = 0xB8;
            for (int i = 0; i < 8; i++) b[2 + i] = (byte)(target >> (8 * i));
            b[10] = 0xFF; b[11] = jmp ? (byte)0xE0 : (byte)0xD0;
            return b;
        }

        private sealed class ListWriter : CodeWriter
        {
            public readonly List<byte> Bytes = new List<byte>();
            public override void WriteByte(byte value) => Bytes.Add(value);
        }
    }
}
