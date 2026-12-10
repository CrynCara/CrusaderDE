// Reine Kerzenzieher-Logik ohne APIShared/Spiel-Abhängigkeiten (auch vom Stub-Test eingebunden):
// Entscheidungen für Markierung, Haltezeit und Ladereparatur, Lookup der markierten Gebäude.
//
// Begriffe (siehe Kerzen.cs):
//   Wunsch  BuildingStates-Wert 0 "candle-request" (Besitzer-Anfrage, 1 = als Kerzenzieher gewünscht)
//   Zustand BuildingStates-Wert 1 "candle-state"   (Simulation: 0 offen, 1 Kerzenzieher, 2 abgelehnt)
//   Halten  eine frisch gebaute Brauerei eines menschlichen Spielers startet mit Arbeiterbedarf 0, bis der
//           Wunsch ankommt (→ Kerzenzieher) oder die Haltezeit abläuft (→ Bedarf zurück, normale Brauerei).
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    internal static class KerzenLogic
    {
        internal const byte StateOpen = 0, StateActive = 1, StateRefused = 2;

        internal enum Decision
        {
            /// <summary>Nichts tun (gehaltene Brauerei: weiter halten).</summary>
            None,
            /// <summary>Zum Kerzenzieher machen: Zustand 1, Bedarf 0, fehlende Arbeiter 0.</summary>
            Accept,
            /// <summary>Wunsch ablehnen (es ist schon ein Arbeiter zugeteilt): Zustand 2, bleibt Brauerei.</summary>
            Refuse,
            /// <summary>Haltezeit beenden: Bedarf zurück auf den Wert vor dem Halten (normale Brauerei).</summary>
            Release,
            /// <summary>Eintrag verwerfen (Gebäude weg oder schon entschieden), nichts schreiben.</summary>
            Drop,
        }

        /// <summary>Entscheidung für eine gehaltene Brauerei (jeder Simulations-Tick).</summary>
        internal static Decision DecideHeld(bool alive, byte requested, byte state, bool hasWorker, bool deadlinePassed)
        {
            if (!alive) return Decision.Drop;
            if (state == StateActive) return Decision.Drop;          // schon Kerzenzieher, Bedarf bleibt 0
            if (state == StateRefused) return Decision.Release;
            if (requested != 0) return hasWorker ? Decision.Refuse : Decision.Accept;
            return deadlinePassed ? Decision.Release : Decision.None;
        }

        /// <summary>Entscheidung für eine nicht gehaltene Brauerei (Sekunden-Scan): nur offene Wünsche.</summary>
        internal static Decision DecideScanned(byte requested, byte state, bool hasWorker)
        {
            if (state != StateOpen || requested == 0) return Decision.None;
            return hasWorker ? Decision.Refuse : Decision.Accept;
        }

        /// <summary>Arbeiterbedarf einer Brauerei nach dem Laden: Kerzenzieher 0 (ohne Produktion) bzw. Tabellenwert (0.8.0,
        /// Kerzenkette: Brauer holt Wachs); eine Brauerei mit Bedarf 0, die kein Kerzenzieher ist (z. B. in der Haltezeit
        /// gespeichert), bekommt den Tabellenwert zurück; sonst unverändert.</summary>
        internal static ushort DemandAfterLoad(byte state, ushort demand, ushort tableDemand, bool production = false)
        {
            if (state == StateActive) return production ? tableDemand : (ushort)0;
            return demand == 0 ? tableDemand : demand;
        }

        /// <summary>Wert der nativen Bedarfstabelle (0x2E5DE0) plausibel? Sonst gilt 1 (Brauerei, verifiziert).</summary>
        internal static ushort SaneTableDemand(int raw) => raw >= 1 && raw <= 3 ? (ushort)raw : (ushort)1;

        /// <summary>Platzier-Aktion von MainControls.CurrentAction (Bauen/Platzieren).</summary>
        internal const int PlacementAction = 5;

        /// <summary>Kerzen-Modus je Bild (0.6.3): bleibt an, solange das Spiel platziert (MainControls.CurrentAction 5;
        /// CurrentSubAction ist der Rückgabewert von StartMapperItem, nicht verlässlich der Mapper – ein anderes Gebäude
        /// beendet den Modus über EditorDirector.placeBuilding). Wurde Platzieren einmal gesehen und gilt nicht mehr
        /// (Abbruch/StopAllPlacement, anderes Werkzeug), ist der Modus aus. Bevor es gesehen wurde
        /// (gleiches Bild wie der Knopfdruck), bleibt er an.</summary>
        internal static bool ModeStep(bool mode, ref bool seenPlacing, int action, float secondsSinceOn)
        {
            if (!mode) { seenPlacing = false; return false; }
            if (action == PlacementAction) { seenPlacing = true; return true; }
            if (seenPlacing || secondsSinceOn > EnterGraceSeconds) { seenPlacing = false; return false; }
            return true;
        }

        /// <summary>So lange darf das Spiel nach dem Knopfdruck brauchen, um die Platzierung zu beginnen.</summary>
        internal const float EnterGraceSeconds = 2f;

        /// <summary>Kartenzähler erreicht (mit Int32-Überlauf).</summary>
        internal static bool Reached(int now, int deadline) => unchecked(now - deadline) >= 0;

        /// <summary>Hat das Gebäude einen Arbeiter (anwesend oder in einem der drei Plätze eingetragen)?</summary>
        internal static bool HasWorker(int present, int slot1, int slot2, int slot3) =>
            present > 0 || slot1 != 0 || slot2 != 0 || slot3 != 0;

        /// <summary>Lookup für Paint/Panel: GlobalId je Gebäude-ID (0 = kein Kerzenzieher). Die lebende GlobalId muss
        /// passen (Platz-Wiederverwendung zwischen zwei Veröffentlichungen).</summary>
        internal static bool IsTagged(uint[] gids, int buildingId, uint liveGlobalId) =>
            gids != null && buildingId > 0 && buildingId < gids.Length && liveGlobalId != 0 && gids[buildingId] == liveGlobalId;

        /// <summary>Gleicher Inhalt (spart neue Veröffentlichungen, wenn sich nichts geändert hat).</summary>
        internal static bool SameTags(uint[] a, uint[] b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }
    }
}
