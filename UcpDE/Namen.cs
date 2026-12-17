// Config names were German until 0.21.x. Section and option names of an old xcara.ucpde.cfg are converted once (copy kept as .german.bak).
// Generated from the rename list of 0.22.0. Format: old section > new section : old key > new key ...
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static class Namen
    {
        private static readonly string[] Liste =
        {
            "KI-Reparatur>AiRepair:IntervallSekunden>IntervalSeconds SchadenProzent>DamagePercent MindestGold>MinGold FeindAbstand>EnemyDistance KostetGold>CostsGold FehlendesKaufen>BuyMissing Loggen>Log",
            "Aussenposten>Outposts:VerteidigerTyp_Europa>DefenderType_European VerteidigerTyp_Arabisch>DefenderType_Arabian VerteidigerTyp_Beduinen>DefenderType_Bedouin VerteidigerZahl>DefenderCount VerteidigerTakt>DefenderTicks WellenAbstand>WaveInterval RekrutenTakt>RecruitTicks WellenWachstumProzent>WaveGrowthPercent MauerUmkreis>WallRadius",
            "AussenpostenWellen>OutpostWaves:Aufgaben>Tasks NaechsterGegner>NextEnemy AnschlussKI>JoinAi MindestGruppe>MinGroup FeuerAbstand>FireDistance FeuerZeit>FireTime Anteil_Sklaven>Share_Slaves Anteil_Speer>Share_Spearmen Anteil_Streitkolben>Share_Macemen Anteil_Schwert>Share_Swordsmen Anteil_ArabSchwert>Share_ArabSwordsmen Anteil_Ritter>Share_Knights Anteil_Bogen>Share_Archers Anteil_Armbrust>Share_Crossbowmen Anteil_ArabBogen>Share_ArabArchers Anteil_Schleuder>Share_Slingers Anteil_Pferdebogen>Share_HorseArchers Anteil_Feuerwerfer>Share_FireThrowers Anteil_Plaenkler>Share_Skirmishers Anteil_Kamellanze>Share_CamelLancers",
            "Autosave>Autosave:Anzahl>Count EditorMinuten>EditorMinutes Loggen>Log",
            "Belagerungstuerme>SiegeTowers:Suchweite>SearchRange Proben>Probes MitHeer>FollowArmy MauerSchritte>WallSteps Loggen>Log",
            "Tunnel>Tunnels:BrescheSperrSekunden>BreachBlockSeconds BrescheRadius>BreachRadius BrescheLoggen>BreachLog EinfallTempo>CaveInSpeed EinfallUmkreis>CaveInRadius EinfallSchaden>CaveInDamage EinfallLoggen>CaveInLog Einsturzschaden>CollapseDamage EinsturzLoggen>CollapseLog StoppAbstand>StopDistance TreffpunkteLoggen>MeetingLog WeiterZumLagerfeuer>NextTowardsCampfire WeiterRadius>NextRadius Verteilen>Spread VerteilRadius>SpreadRadius TreffpunktAbstand>MeetingDistance",
            "Dauerklick>AutoClick:AbstandMs>RepeatMs",
            "Editor>Editor:AnzeigeAn>ShowBox AnzeigeX>BoxX AnzeigeY>BoxY StaemmeGefaellt>FelledTrunks KarteSperren>LockMap",
            "Zelte>SiegeTents:WeitenBand>RangeBand ReichweiteLoggen>RangeLog IngenieurRadius>EngineerRadius IngenieureLoggen>EngineerLog TruppFreigabeSekunden>TroopReleaseSeconds FeindAbstand>EnemyDistance Loggen>Log VersuchFeindAbstand>RetryEnemyDistance VersuchLoggen>RetryLog",
            "Feuerwehr>Firemen:AufschlagJeMann>PenaltyPerFireman Umweg>MaxDetour Loggen>Log",
            "Gerber>Tannery:KadaverJeGerberei>CarcassesPerTannery Loggen>Log",
            "Kartenfoto>MapScreenshot:Taste>Key Ordner>Folder Massstab>Scale MaxMegapixel>MaxMegapixels",
            "Karte>MapBans:KiBeachtetVerbote>AiRespectsBans",
            "RennendeEinheiten>RunningUnits:KiStandard>AiDefault",
            "KiTaktik>AiTactics:TestSpieler>TestPlayers",
            "Burgverteidiger>CastleDefenders:Startrolle>InitialRole Bewegung>Movement",
            "KiWaren>AiAllyGoods:Abstand>Interval MindestBehalten>MinKeep AnteilProzent>SharePercent GoldGrenze>GoldThreshold GoldBehalten>GoldKeep GoldAnteilProzent>GoldSharePercent Loggen>Log",
            "MauerArbeiter>WallWorkers:Loggen>Log",
            "Mauern>Walls:FlussUmBaeume>FlowAroundTrees FlussUmMauern>FlowAroundWalls ZinneBleibt>KeepCrenel TreppeBleibt>KeepStairs TreppeAuchNiedrig>KeepStairsLowWall Loggen>Log",
            "Mauerwege>WallPaths:TurmEinbahn>NoTowerOneWay ZinneNichtInTurm>NoCrenelToTower DiagonalFest>NoDiagonalStuck ZinneNurAnMauer>CrenelOnlyAtWall WarteSekunden>WaitSeconds",
            "Oel>Oil:Staerke>Strength SchadenProzent>DamagePercent Fenster>Window Loggen>Log",
            "Ochsenjoche>OxTethers:MaxJoche>MaxTethers MindestObergrenze>MinUpperLimit JocheJeSteinbruchGesamt>TethersPerQuarryTotal MinJeSteinbruch>MinPerQuarry MaxJeSteinbruch>MaxPerQuarry SteinlastSchwelle>StoneLoadThreshold EntscheidungenLoggen>DecisionLog KeinErstesJoch>NoFirstTether",
            "Papierkorb>RecycleBin:TageBisLoeschen>DaysUntilDelete",
            "Aufzeichnung>Recorder:Aufnehmen>Record Hoechstens>MaxRecordings PruefsummeAlleTakte>ChecksumTicks Wiedergabe>Replay",
            "Rekruten>Recruits:HaltungFernkampf>RangedStance HaltungNahkampf>MeleeStance Loggen>Log",
            "Reparatur>Repair:KostetGold>CostsGold Loggen>Log",
            "Verbesserter Einkauf>BetterPurchase:MindestGold>MinGold KaufenUnter>BuyBelow AuffuellenAuf>FillUpTo MehlFaktorMitMuehle>FlourFactorWithMill WeizenHopfenFaktor>WheatHopsFactor MuehleZaehlt>MillCountsAs BierOhneBrauerei>AleWithoutBrewery IntervallSekunden>IntervalSeconds Loggen>Log",
            "Schmiede>Blacksmith:Loggen>Log",
            "Schnellbau>FastPlacing:",
            "Katapulte>Catapults:AndereFeinde>OtherEnemies UnterwegsSchiessen>ShootOnTheWay ZieleLoggen>TargetLog",
            "Stall>Stable:FreigabeSekunden>ReleaseSeconds Loggen>Log",
            "Startressourcen>StartResources:ZusatzWaren_Spieler>ExtraGoods_Player",
            "Torhaus>Gatehouse:FernkampfSchadenProzent>RangedDamagePercent",
            "Tueren>Doors:Tasche>Pocket Loggen>Log",
            "Tunnelgraeber>Tunnelers:Takt>Ticks RadiusDefensiv>RadiusDefensive RadiusAggressiv>RadiusAggressive Loggen>Log",
            "Turmgeleit>TowerEscort:Umkreis>Radius Hoechstens>MaxEscorts NurKI>AiOnly Loggen>Log",
            "Verbuendete>AllyDeliveries:Liefersteuer>DeliveryTax Loggen>Log",
            "Verbuendetenhilfe>AllyRelief:Schwelle>Threshold MindestTruppen>MinTroops RuheTakte>CalmTicks MindestTakte>MinTicks HoechstTakte>MaxTicks PauseTakte>PauseTicks Loggen>Log",
            "Wege>Paths:ArbeiterPause>WorkerBreak ArbeiterErsetzen>ReplaceWorkers ArbeiterVersuche>WorkerTries NeuaufbauTakte>RebuildTicks KletternAbSchritten>ClimbFromSteps KletternErsparnis>ClimbSavingPercent Loggen>Log",
            "Wetter>Weather:Art>Type Staerke>Strength Dauer>Duration",
            "Zoom>Zoom:MaxStufe>MaxLevel Gleitdauer>GlideSeconds ZurMaus>ToCursor",
            "Zufall>RandomSeed:Startwert>Seed",
            "Funktionen>Functions:",
        };

        // values the user types (old > new), for the conversion
        private static readonly Dictionary<string, string> Werte = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "Weather/Type=aus", "off" }, { "Weather/Type=regen", "rain" }, { "Weather/Type=schnee", "snow" }, { "Weather/Type=staub", "dust" },
            { "Weather/Type=wechselnd", "changing" }, { "Recorder/Replay=letzte", "latest" },
            { "Recruits/RangedStance=Spiel", "Game" }, { "Recruits/MeleeStance=Spiel", "Game" },
        };

        internal static void Umwandeln(ConfigFile cfg)
        {
            string pfad = cfg.ConfigFilePath;
            if (!File.Exists(pfad)) return;
            string[] zeilen = File.ReadAllLines(pfad);
            bool alt = false, neu = false;
            foreach (string z in zeilen) { string t = z.Trim(); if (t == "[Funktionen]") alt = true; if (t == "[Functions]") neu = true; }
            if (!alt || neu) return;
            var abschnitte = new Dictionary<string, string>();
            var namen = new Dictionary<string, string>();
            foreach (string l in Liste)
            {
                int d = l.IndexOf(':');
                var a = l.Substring(0, d).Split('>');
                abschnitte[a[0]] = a[1];
                foreach (string k in l.Substring(d + 1).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) { var p = k.Split('>'); namen[a[0] + "/" + p[0]] = p[1]; }
            }
            var sb = new StringBuilder();
            string ab = "", abNeu = "";
            int n = 0;
            foreach (string zeile in zeilen)
            {
                string t = zeile.Trim();
                if (t.StartsWith("#")) continue;   // BepInEx writes the (now English) descriptions again
                if (t.StartsWith("[") && t.EndsWith("]"))
                {
                    ab = t.Substring(1, t.Length - 2);
                    abNeu = abschnitte.TryGetValue(ab, out string x) ? x : ab;
                    sb.Append('[').Append(abNeu).Append("]\n");
                    continue;
                }
                int i = t.IndexOf('=');
                if (i <= 0) { sb.Append(t).Append('\n'); continue; }
                string key = t.Substring(0, i).Trim(), wert = t.Substring(i + 1).Trim();
                if (namen.TryGetValue(ab + "/" + key, out string k2)) key = k2;
                if (Werte.TryGetValue(abNeu + "/" + key + "=" + wert, out string w2)) wert = w2;
                sb.Append(key).Append(" = ").Append(wert).Append('\n');
                n++;
            }
            File.Copy(pfad, pfad + ".german.bak", true);
            File.WriteAllText(pfad, sb.ToString(), new UTF8Encoding(false));
            cfg.Reload();
            Plugin.Log.LogInfo($"UcpDE: {n} settings converted to the English names (old file: {Path.GetFileName(pfad)}.german.bak).");
        }

        // Field names in the text files (projectiles, outposts, trail missions): English for the user, German inside and in old files/savegames.
        private static readonly Dictionary<string, string> Felder = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "map", "karte" }, { "player", "spieler" }, { "type", "typ" }, { "count", "zahl" }, { "ticks", "takt" }, { "interval", "abstand" },
            { "recruits", "rekruten" }, { "growth", "wachstum" }, { "tasks", "aufgaben" }, { "join", "anschluss" }, { "title", "titel" },
            { "ammo", "munition" }, { "volley", "salve" }, { "spread", "streuung" }, { "aionly", "nurki" }, { "reload", "nachladen" },
            { "tower", "turm" }, { "standing", "steht" }, { "moving", "laeuft" }, { "wall", "mauer" }, { "cowammo", "kuhmunition" },
            { "cowvolley", "kuhsalve" }, { "hold", "halten" }, { "prefer", "vorliebe" }, { "ammobytarget", "gegentyp" },
        };
        internal static string Feld(string name) => Felder.TryGetValue(name, out string d) ? d : name;

        // New file name, or the old German one while only that exists.
        internal static string Datei(string ordner, string neu, string alt)
        {
            string n = Path.Combine(ordner, neu), a = Path.Combine(ordner, alt);
            return !File.Exists(n) && File.Exists(a) ? a : n;
        }
    }
}
