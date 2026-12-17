// o_projectile_target_bias – Zielvorliebe je schießendem Einheitentyp (Stufe 3 des Moduls „Geschosse“).
// Idee wie UCP3-Store „Custom Projectiles“ (target_bias_tiles; nur Beschreibung gelesen), eigene Umsetzung.
// Die Zielsuche 0x18E9A0 rechnet je Gegner: Wert = Abstand (8 je Kachel, größere Achse) + 50 · Angreiferzahl (+0xA34), danach kommen die
// Typregeln des Spiels, und der kleinste Wert gewinnt. Hook 0x18F49D (gleich nach dieser Summe, EBX): Wert −= Vorliebe · 8, mindestens 0.
// Reiner Maschinencode ohne C#-Rückruf; die Zelle GZIELTAB hält einen Zeiger auf short[9][128][128] (Besitzer, Schützentyp, Zieltyp).
// Reichweite, Sicht, Zieltyp-Verbote und „schon angegriffen“-Regeln des Spiels gelten weiter. Befehle des Spielers (Zielart 4/5/9/0x22) laufen nicht über die Stelle.
// Katapult/Tribock (39/40) suchen dort nicht selbst – ohne Wirkung.
// Regeln: Vorliebe=<Zieltyp>:<Kacheln>,… in xcara.ucpde.geschosse.txt (gelesen von Geschosse.cs, o_projectile_modifier muss an sein).
using System;
using System.Runtime.InteropServices;

namespace UcpDE
{
    internal static unsafe class GeschossZiele
    {
        private const int Spieler = 9, Typen = 128, Anzahl = Spieler * Typen * Typen;
        private static IntPtr _tabelle;
        private static byte* _b;
        private static int _ki = -1;
        internal static int Eintraege;   // belegte Tabellenplätze (für Tests/Log)

        internal static void Starten(IntPtr basis, long zelle)
        {
            _b = (byte*)basis;
            _tabelle = Marshal.AllocHGlobal(Anzahl * 2);
            Marshal.Copy(new short[Anzahl], 0, _tabelle, Anzahl);
            Bauen();
            *(long*)zelle = _tabelle.ToInt64();   // zuletzt: ab hier liest der Hook die Tabelle
            Plugin.Log.LogInfo("[o_projectile_target_bias] active (rules are read by o_projectile_modifier).");
        }

        private static int KiMaske()
        {
            int m = 0;
            for (int p = 1; p <= 8; p++) if (*(int*)(_b + 0x8574C44 + p * 4) > 0) m |= 1 << p;
            return m;
        }

        // Im Simulationstakt: KI-Spieler stehen erst mit der Mission fest (NurKI).
        internal static void Pruefen()
        {
            if (_tabelle != IntPtr.Zero && KiMaske() != _ki) Bauen();
        }

        internal static void Bauen()
        {
            if (_tabelle == IntPtr.Zero) return;
            int ki = KiMaske(), n = 0;
            var t = new short[Anzahl];
            foreach (var kv in Geschosse.Regeln)
            {
                if (kv.Value.Vorliebe == null || kv.Key >= Typen) continue;
                for (int p = 0; p < Spieler; p++)
                {
                    if (kv.Value.NurKI != 0 && (ki & (1 << p)) == 0) continue;
                    foreach (var z in kv.Value.Vorliebe)
                    {
                        if (z.Key <= 0 || z.Key >= Typen) continue;
                        t[(p * Typen + kv.Key) * Typen + z.Key] = (short)(8 * Math.Max(0, Math.Min(255, z.Value)));
                        n++;
                    }
                }
            }
            Marshal.Copy(t, 0, _tabelle, Anzahl);
            _ki = ki; Eintraege = n;
        }
    }
}
