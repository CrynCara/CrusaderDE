# UcpDE (privat, 0.21.3)

Funktionen des Unofficial Crusader Patch (UCP 2.15 / UCP3-Modul `ucp2-legacy`) für **Stronghold Crusader DE 2.8.0.2**
(Build 24816905, `CrusaderDE.dll` MD5 `c720717d140e1919230420a903a09362`). BepInEx-5-Plugin, keine weiteren Abhängigkeiten;
APIShared (`APIShared_Serp`) wird genutzt, wenn vorhanden (weiche Abhängigkeit).

## Wie es arbeitet
- `patches.json` (neben der DLL) beschreibt je Funktion Byte-Eingriffe (`rva`, `orig`, `neu`) und Code-Höhlen (`hooks`: `rva`, `orig`, `code`).
- Ein Hintergrund-Thread wartet, bis `CrusaderDE.dll` geladen ist, und prüft je Funktion **alle** Originalbytes. Passt eine Stelle nicht
  (anderer Spielstand, anderer Mod), bleibt die ganze Funktion aus (Warnung im Log).
- **Ab 0.5.0:** Vor dem Schreiben meldet UcpDE jede Funktion in APIShareds `NativeSiteRegistry` an (Besitzer `xcara.ucpde`,
  Name = Funktionsname, Modus `Exclusive`, je Eingriff/Hook die geschriebene Spanne). Meldet die Registry einen **Konflikt** mit einem
  anderen Mod, bleibt die Funktion aus (Vanilla). Ohne APIShared wird wie bisher geschrieben. Logzeile am Ende:
  `UcpDE: n von 26 Funktionen aktiv (Registry: a angemeldet, k Konflikte).`
- **Ab 0.6.0:** `se_werte` (je Funktion `{ "Name": Wert }`) setzt Spielwerte über den Script Extender (`GameGlobalsManager`,
  `ManagedValue.Push`) statt Bytes – für Stellen, die SE/APIShared selbst rechnen. Ein Hintergrund-Thread prüft alle 2 s und setzt
  den Wert erneut, falls ihn etwas zurückgesetzt hat.
- Code-Höhlen: 64 KB ausführbarer Speicher in ±2 GB um das Modul; `@RVA` = Sprungziel im Modul, `%NAME` = eigener 64-Byte-Datenblock.

## Schalter
`BepInEx\config\xcara.ucpde.cfg`, Abschnitt `[Funktionen]`, je Funktion `true/false`. Wirkt beim nächsten Spielstart.

| Funktion | Standard | Was |
|---|---|---|
| `o_freetrader` | false | Kostenloser Marktplatz |
| `o_shfy_religion` | false | Strongholdify: kein Beliebtheitsbonus durch Kirche (+25) und Kathedrale (+50). Ab 0.6.0 über SE-Werte `ChurchPopModifier`/`CathedralPopModifier` = 0 |
| `o_shfy_beer` | false | Strongholdify: Bierbonus wie Stronghold (Abdeckung <25/50/75/100 %: 0/25/50/100/100 statt 0/50/100/150/200). Ab 0.6.0 über SE-Werte `AlePopModifierTierOne..Four` = 25/50/100/100 |
| `ai_tethers` | true | Ochsenjoch-Spam der KI deaktivieren (kein automatisches Zusatz-Ochsenjoch je Steinbruch) |
| `ai_demolish_eco` | true | KI reißt für Geld keine Gebäude ein (Abrissfunktion 0x2D810 kehrt sofort zurück; umfasst alle Kategorien inkl. Befestigungen) |
| `ai_demolish_walls` | true | KI reißt für Geld keine Befestigungsanlagen ein (Kategorie 3 in 0x2D810 übersprungen) |
| `ai_demolish_trapped` | false | KI reißt eingeschlossene Gebäude nicht ab (JNZ → JMP bei 0x57495) |
| `ai_rebuild` | true | Besseres Reparieren: KI baut auch niedrig beschädigte Mauern nach (Höhe ab 1 statt 12, 0x77D45) und reißt Ruinen/Steinbruchplattformen/Geräteplätze im Weg ab (Typen 0x15, 0x4F, 0x56-0x59, 0x33, 0x35, 0x3B, Hook 0x5D055) |
| `ai_access` | true | KI reißt unzugängliche Gebäude nicht ab (0xC8FD9 JNZ → JMP; Funktion 0xC8F50 = HD 0x424270) |
| `ai_towerengines` | true | Die KI nutzt bis zu 10 statt 5 Standplätze je Verteidigungsgerät (Mangonel, Balliste, Tribok, Feuerballiste), auch nach dem Laden eines Spielstands |
| `ai_recruitstate_initialtimer` | true | KI beginnt nach 15 Sekunden statt 6 Minuten mit dem Rekrutieren (Spielzeit-Schwelle 4800 → 200, 800 = 1 Minute; 0x2F2CB) |
| `o_responsivegates` | true | Tore reagieren schneller: Schließen bei Feind näher als 140 statt 200, Öffnen nach 100 statt 1200 (DE-eigener Zweig, sonst nur in einem Mehrspielermodus aktiv; 0xB7AB8 XOR SIL,SIL → MOV SIL,1, Funktion 0xB7xxx = HD 0x4224F0) |
| `o_firecooldown` | false | Abklingzeit nach Brand 2000 → 4000 (Gebäude fängt länger nicht erneut Feuer; 0xC3CA9, Funktion 0xC3C80 = HD 0x4109F0) |
| `ai_housing_delete` | false | KI reißt keine Wohnhäuser ab (UCP ai_housing/delete_housing; 0x3B1F3 JZ → JMP, Funktion 0x3B1D0 = HD 0x4CB810) |
| `ai_assaultswitch` | true | KI wechselt während eines laufenden Angriffs nicht das Ziel (DE-eigener Zielhalter 0x2F76E galt nur für Zielwahl-Arten 0/1; 0x2F771 JA entfernt → für alle; Funktion 0x2F670 = HD 0x4D4680) |
| `ai_resources_rebuy_flour` | true | KI kauft Mehl schon nach 2 statt 36 Zeiteinheiten (1/12 Monat) ohne Bestand nach (UCP-Vorschlag; Holz/Eisen bleiben 36; 0x2ADEB in Funktion 0x2AA20) |
| `ai_housing_build` | false | KI baut Häuser schon, wenn weniger als 5 Plätze frei sind (UCP build_housing, Standardwert 5; DE 0x414A0 = HD 0x4CB5B0: Kapazität +0x12EC34 − 5 gegen Bewohner +0x130D40, darüber sofort bauen, sonst nicht; die Mindestkapazität 12 entfällt wie bei UCP). Nicht zusammen mit ai_housing_campfire |
| `ai_housing_campfire` | false | KI baut Häuser, solange weniger als 8 Bauern am Lagerfeuer warten (UCP campfire_housing, Standardwert 8; DE 0x414CC Schwelle 5 → 8, zweite Lagerfeuer-/Goldprüfung übersprungen wie bei UCP). Nicht zusammen mit ai_housing_build |
| `ai_resources_rebuy_iron` | false | KI kauft Eisen schon nach 2 statt 36 Zeiteinheiten ohne Bestand nach (UCP ai_noiron_maxtime = HD-Block 2, DE 0x2ADC1 Zähler +0x1316EC → Auftrag +0x131648; Wert-Byte 0x2ADC9) |
| `ai_resources_rebuy_wood` | false | KI kauft Holz schon nach 2 statt 36 Zeiteinheiten ohne Bestand nach (UCP ai_nowood_maxtime = HD-Block 1, DE 0x2AD9F Zähler +0x1316E8 → Auftrag +0x131638 = 5; Wert-Byte 0x2ADA7) |
| `u_spearmen_run` | false | Speerträger rennen standardmäßig (0x15144A JZ entfernt; Folge entspricht HD 0x55E077, Funktion 0x151090). Zuordnung zum Speerträger nur über die Befehlsfolge, im Spiel prüfen |
| `o_increase_path_update_tick_rate` | false | Wege werden alle 50 statt 200 Takte neu geprüft – Einheiten merken schneller, dass ein zerstörtes Tor/Turm den Weg freigibt (UCP-Vorschlag an; DE 0xE49D0 = HD 0x4995E0, Zähler 0x1837ED4CC, Wert-Byte 0xE4A09) |
| `ai_defense` | false | KI ergänzt fehlende Mauerverteidiger, auch wenn noch genug Patrouillen leben (UCP ai_defense; DE zählt Gruppe 1 und 4 zusammen in +0x379DEB8 (Zählung 0x182B00/0x1837DD, Prüfung 0x40CA6 in 0x40740); eigener Zähler nur für Gruppe 1, wird beim ersten gezählten Verteidiger je Durchlauf auf 0 gesetzt). Ab 0.6.0 neben APIShared: Hook 0x40C9F hebt die Schwelle um die Patrouillen an, 0x40CA6 bleibt APIShared |
| `ai_nosleep` | true | KI legt Verarbeitungsgebäude bei Rohstoffmangel nicht schlafen (setzt am Ende von 0x2AA20 dieselben 11 Schlaf-Flags auf 0 wie UCP: +0x130D57/59/5A/60–66/6A) |

## Neu in 0.5.0 (07.12.2026, Teile von UCP3 „Improved Siegeengines“)
| Funktion | Standard | Was |
|---|---|---|
| `ai_siege_scatter` | false (cfg: an seit 07.12.) | Fehlwurf von KI-Katapulten/-Tribocken auf 50 %, Katapult vorher auf das Ziel zentriert. Hook 0x1974FD in `setRandomShootLocation` 0x1971A0 (= HD 0x5330A0). Zähler `%SCATTER` (UcpAbnahme liest ihn) |
| `ai_siege_drop_destroyed` | false (cfg: an seit 07.12.) | KI-Gerät mit Gebäudeziel lässt zerstörte Gebäude fallen (Gebäude+0x12C ≠ 2 → Zielart 3). Hook 0x18FCC6 in `harassBuildingsWithSiegeAI` 0x18FC00 (= HD 0x53D030) |

DE-Erkenntnisse dazu: Einheiten-Satz wie HD 0x490 Byte, Felder um +0x44 verschoben (Typ +0x6E6, Besitzer +0x6EE, Zielart +0x9F4,
Zielgebäude-ID +0x9F8); Gebäude-Tabelle RVA 0x64CCBB0, Satz 0x32C, Lebenszustand +0x12C (2 = steht), Globale ID +0x134;
KI-Aufstellung (`gAILineUp`, int je Spieler 0–8) RVA 0x8574C44.

## Neu in 0.6.0 (07.12.2026)
| Funktion | Standard | Was |
|---|---|---|
| `o_shfy_religion`, `o_shfy_beer` | false | jetzt über SE-Spielwerte (siehe oben) – wirken wieder |
| `ai_defense` | false | jetzt neben APIShareds Quoten-Stelle: Hook 0x40C9F (vor 0x40CA6) rechnet `Schwelle + (Gesamt − Mauerverteidiger)`; APIShared vergleicht weiter seine „reguläre“ Zahl (ohne Zusatztruppen) damit → wirkt wie UCP |
| `w_church_priests` | false | UCP3 `workers`: neue Kirchen stellen 2 Priester ein (Tabelle benötigte Arbeiter 0x2E5DE0, Eintrag 0x25) |
| `w_cathedral_priests` | false | UCP3 `workers`: neue Kathedralen stellen 2 Priester ein (Eintrag 0x26) |
| `c_no_child`, `c_no_mother`, `c_no_drunk`, `c_no_chicken`, `c_no_jester` | false | UCP3 `citizens`: diese Bürger erscheinen nicht (Aufruf Einheit-Anlegen 0x17FEF0 → `xor eax,eax` an 0xD329A/0xD312E/0xCD11B/0xD2B5C/0xC29FF) |
| ~~`run_macemen`~~ | entfernt 0.9.0 | UCP3 `running-units`: Streitkolbenträger rennen immer (0x147013 → Lauf-Zweig 0x147048) – **belegt** (U6: 42/42 Bewegungsproben Lauf-Animation 0x81, Vanilla 0/22) |
| ~~`run_slingers`~~ | entfernt 0.9.0 | dto. Schleuderer (0x16B5B9 → 0x16B602) – Wirkung nur teilweise (7/26 Proben 0x81, Vanilla 0/32) |
| ~~`run_spearmen`~~ | entfernt 0.9.0 | dto. Speerträger (0x143BD9 → 0x143D51; DE rennt sonst nur mit der Lobby-Option „Verbesserte Lanzenträger“) – Wirkung nur teilweise (2/25, Vanilla 0/28) |
| ~~`run_slaves`~~ | entfernt 0.9.0 | dto. Sklaven (0x16A217 → 0x16A24F wie UCP) – **keine sichtbare Wirkung** (0/35), DE-Ablauf weicht von HD ab |

Abnahme 07.12.: U060 6/6 (alles an) gegen U060B 6/6 (aus): Kinder/Mütter/Betrunkene/Hühner/Narren 0 statt 81/40/8/18/4,
Priester 2 statt 1, SE-Werte gesetzt. Laufen: RUN5 gegen RUN5B.

**Korrektur:** Das frühere `u_spearmen_run` (0x15144A) traf die **Mönch**-Funktion 0x151090 (Typ 37), nicht den Speerträger –
entfernt, ersetzt durch `run_spearmen`. Einheiten-Funktionstabelle: RVA 0x321CB0, 8 Byte je Einheitentyp (eChimps).

Hopfenfarm-Zählung (UCP3 „Fix AI hop farm counting“) liegt in **BienenstockDE 0.21.0** (`KI.HopfenZaehltAlsFarm`), weil die Zählfunktion
0xB81A0 dort schon für den Bienenstock gepatcht wird – nicht in UcpDE einschalten.

## Befunde der Abnahme (07.12.2026)
- `o_shfy_religion`/`o_shfy_beer`: die Byte-Stellen 0xCB3CB…0xCB456 sind im Spiel mit NOPs belegt (Beliebtheit rechnet der Script
  Extender) → seit 0.6.0 über SE-Werte gelöst.
- `ai_defense`: 0x40CA6 gehört APIShared (`ai-military-recruitment-quotas`, Exclusive) → seit 0.6.0 Hook davor (0x40C9F).

## Wichtig
- **Lanzen- und Leiterträger doppelt:** DE hat eigene Skirmish-Optionen „Verbesserte Lanzenträger/Leiterträger“ (`advopt_improved_spearmen`
  / `_laddermen`, Flags RVA 0x87EE304 / 0x87EE300). `u_spearmen`/`u_laddermen` ändern die Schadenstabellen dauerhaft. Sind beide an, wirken
  sie zusammen (stärker als UCP). Entweder die DE-Option oder die UcpDE-Funktion nutzen.
- `o_responsivegates` aus lassen: die Torhaus-Funktion gehört APIShared (Funktions-Hash); Torwerte setzt **GatehouseDE** (früher TorhausDE, im Spiel noch unter diesem Namen).
- `ai_housing_build` und `ai_housing_campfire` nicht gleichzeitig.
- Wirkung im Spiel bestätigt: `ai_nosleep` (13.10.2026). Alle anderen: angewendet ohne Fehler, Wirkung noch ohne Abnahme
  (Plugin `UcpAbnahme`, ab 07.12.2026). `ai_siege_scatter`: Kriegslauf S3 PASS (60 KI-Würfe verkleinert, stabil).

## Bauen und installieren
`dotnet build -c Release` → `<build output>\UcpDE\bin\Release\net481\` (`UcpDE.dll`, `patches.json`)
nach `BepInEx\plugins\UcpDE\`. Vorher Backup in `DE_Backup\<JJMMTT>_…`.

## Herkunft der Adressen
Abgleich HD 1.41 ↔ DE: `17_UCP_vs_DE.md`, `<ucp port notes>\` (asm_hd/asm_de, ucp_zuordnung.tsv), Ghidra-Projekt `SHC_neu`.
Gesamtplan UCP3 → DE: `daten\261206_UCP3_Abgleich.md`.

## Umzug nach RebalanceDE (07.12.2026)
`u_spearmen` und `u_laddermen` sind nach **RebalanceDE** umgezogen (07.12.2026): Die Werte stehen dort als Voreinstellung in
`rebalance.json` (Speerträger Pfeil 2000 / Armbrust 9999; Leiterträger Pfeil 420 / Stein 1000 / Armbrust 1000), damit nicht zwei
Plugins dieselben Tabellenzellen schreiben. Die alten Einträge in `xcara.ucpde.cfg` sind wirkungslos.

## Neu in 0.7.0 (07.12.2026)
Drei Funktionen mit C#-Anteil (Dateien `SiegeTargeting.cs`, `OxTethers.cs`, `Startressourcen.cs`; gemeinsamer Simulationstakt `SimTakt.cs`
über APIShared `SimulationTickEvents`, per Reflexion). Ohne APIShared bleiben die beiden Takt-Funktionen wirkungslos (Vanilla).

| Funktion | Standard | Was |
|---|---|---|
| `ai_catapult_targets` | false | UCP3 Improved Siegeengines, Hauptteil: KI-Katapulte/-Triböcke suchen rundum in Wurfweite (Tabelle 0x2DA8F0 − 2) das nächste feindliche Ziel; Mauern, Türme, Torhäuser vor zivilen Gebäuden, der belagerte Spieler (solange sein Lord lebt) vor anderen Feinden. Hook 0x18FE13 in `harassBuildingsWithSiegeAI` füllt die Suchstruktur 0x60AD660 und springt zum Schuss 0x18FFB7. Optionen `[Katapulte] AndereFeinde`, `ZieleLoggen` |
| `ai_ox_tethers_dynamic` | false | Eigene Neufassung (Idee: gynt): jeder Steinbruch bekommt zuerst sein Joch, weitere nach Steinlast; beim Verlust eines Bruchs werden überzählige abgerissen. Hook an 0x2DD30. Optionen `[Ochsenjoche]` (MindestObergrenze 9, MaxJoche 100, JocheJeSteinbruchGesamt 3, MinJeSteinbruch 1, MaxJeSteinbruch 6, SteinlastSchwelle 20). Details: `daten\neu_ochsen_261207\BERICHT.md` |
| `o_start_resources` | false | UCP3-Modul startResources (Waren, Gold): Tabellen 0x2D4E40 (25 Waren je Modus) und 0x2D4DA0 (Gold je Vorteilsstufe Mensch/KI), Werte aus `[Startressourcen]`, leer = Vanilla. Truppen noch nicht (DE-Tabelle anders aufgebaut) |

Geändert: `run_slaves` setzt jetzt den Geschwindigkeitswert +0x916 wie der Lauf-Zweig der Streitkolbenträger (vorher nur Sprung, ohne
messbare Wirkung; Sklaven haben keine Lauf-Animation). Schleuderer/Speerträger: UCP3 patcht dieselbe einzige Lauf-Entscheidung – die
Teilwirkung entspricht dem Original.

## Neu in 0.8.0 (07.12.2026)
| Funktion | Standard | Was |
|---|---|---|
| `ai_repair` | false | UCP3 Smarter Buildings, Teil „KI repariert Gebäude“ (`KiReparatur.cs`): je KI alle `[KI-Reparatur] IntervallSekunden` (60) das am stärksten beschädigte Gebäude (ab `SchadenProzent` 20, nicht brennend, kein Feind näher als `FeindAbstand` 15), wenn Gold > `MindestGold` (2000) und Holz/Stein reichen. Kosten wie die Spieler-Reparatur (0xB6F70: Schadensanteil × Baukosten, Tabelle 0x67E5B8C), Ausführung über die Spielfunktion 0xD5030 Repair(Spieler, Gebäude, Holz, Stein, UID), Goldanteil über 0xB7D80. Fehlendes Holz/Stein wird nicht am Markt gekauft (UCP3 tut das). Abnahme U9 (REP1): 4/4 künstlich beschädigte KI-Gebäude repariert und bezahlt |

**`o_start_resources` wirkt nicht** (Läufe NEU7C/D, SW3, REP1): weder KI (Werte aus der Lord-Konfiguration) noch Mensch (Holz 15 bei Lobby-Startwaren „hoch“ trotz markierter Tabelle) bekommen die Werte der Tabelle 0x2D4E40. DE holt die Startwaren anderswo her – offen. Funktion bleibt aus.

## Neu in 0.8.1 (07.12.2026)
- `ai_repair`: fehlendes Holz/Stein wird vor der Reparatur am Markt gekauft (Option `[KI-Reparatur] FehlendesKaufen`, Standard an) – über die
  KI-eigene Kauffunktion **0x29650** buyGoods(_, Spieler, Ware, Menge) (= HD 0x4CC000; Preis 0xCEB10, Einbuchen 0xB58B0 mit Lagerplatzprüfung,
  Gold +0x12F0CC und Statistik). Abnahme REP4: 3/3 Gebäude mit Holzkosten über dem Vorrat repariert, gekauft Holz 2/2/14; Gegenlauf REP3 (aus): 0/2.
- `o_start_resources`: neuer Schlüssel `[Startressourcen] ZusatzWaren_Spieler` – bucht 1 s nach Missionsstart die genannten Waren für den
  lokalen Spieler (0x88E3D70) über 0xB58B0 ein. REP2: +100 Holz angekommen (114 statt 14); Brot ohne Kornspeicher abgelehnt (kein Lagerplatz).
  Die alten Tabellen-Schlüssel `Waren_*`/`Gold_*` wirken in DE nicht (Lobby/Karte überschreibt).
- KI-Einkaufsschleife gefunden: **0x3EC90** geht je KI eine Warenliste durch und kauft die Wunschmenge aus Spielerblock **+0x131630 + Ware×4**
  (0x366C210 + Spieler×0x583C) – reicht das Gold, über 0x29650, sonst Bitte an Verbündete 0x300F0. Grundlage für „Rohstoffe je Produktionsgebäude nachkaufen“.

## Neu in 0.9.0 (07.12.2026)
| Funktion | Standard | Was |
|---|---|---|
| `ai_improved_resource_purchase` | false | „improved resource purchase“ (eigene Regel, `Rohstoffkauf.cs`): je KI alle 2 s die stehenden Werkstätten zählen (N); Lager < 0,5·N → Wunschmenge auf 0,8·N (gerundet). Holz: Bogner+Drechsler, Eisen: Schmied+Rüstungsschmied, Mehl: Bäcker (mit Mühle halbe Werte), Weizen: Mühle×3 und Hopfen: Brauerei (je ×1,5), Bier: Gasthaus nur ohne Brauerei. Nur ab 200 Gold. Gekauft wird über die KI-Kaufschleife 0x3EC90 (Wunschtabelle +0x131630; Markt, Lagerplatz, Preis, ohne Gold Bitte an Verbündete). Größere Wunschmengen aus Bau/Aushebung bleiben. Ersetzt den alten Werkstatt-Nachkauf (0x2AD99 → Sprung ans Ende 0x2AE27, `ai_nosleep` wirkt weiter) und `buy_wheat_at`/`buy_hops_at` (Schreibbefehle 0x2A4D0/0x2A4F4); Äpfel/Käse/Brot, Bau-, Reparatur- und Aushebungskäufe unverändert. Optionen `[Verbesserter Einkauf]`. Fundstellen: `daten/261207_KI_Wunschmengen_Einkauf.md` |

### Rennen
Die Funktionen `run_spearmen`, `run_macemen`, `run_slaves`, `run_slingers` und die Abnahme U6 sind entfernt. Das Rennen liegt jetzt in
**RebalanceDE** (ab 0.2.0, allgemeiner Lauf-Hook 0x1841E6 im Bewegungstakt, Felder `running`/`runStrength` je Einheit) – siehe dort, Abschnitt „Rennen“.

## Neu in 0.10.0 (07.12.2026) – Improved Tunnelers, KI-Teil
| Funktion | Standard | Was |
|---|---|---|
| `ai_raid_tunnelers` | false | UCP3 Improved Tunnelers, Teil KI-Raubzüge: Tunnelgräber (Typ 5) aus `harrasment_troops` werden wie Streitkolbenträger einem Raubtrupp zugeordnet (Hook 0x2B7AD in der Trupp-Zuordnung 0x2B780 = HD getDefensiveTribeForUnit, Tabelle 0x2CEF80 mit 28 Typen ohne Tunnelgräber). Ohne Tunnelgräbergilde geht die KI zur nächsten Einheit, statt den Rekrutierungsdurchlauf abzubrechen (Hook 0x40BF3 → 0x40CE4). Wirkt nur bei Lords mit 5 in `harrasment_troops` – derzeit hat das kein Vanilla- und kein eigener Lord. TUN1 (an): Tunnelgräber → Trupp, TUN2 (aus): Trupp 0 |
| `ai_tunnel_meeting` | false | UCP3 Improved Tunnelers, Teil „Tunnel treffen sich“, Stufe 1 (`Tunnelziel.cs`): alle Tunnel gegen denselben Spieler graben zum selben Treffpunkt (erstes Ziel des Spiels), wenn er höchstens 80 Felder je Achse vom Tunneleingang liegt; fällt die Festung dort, wird er freigegeben. Hook 0x12EC7A nach der Zielsuche 0x187CF0 (= HD findTunnelTarget) in der Tunnelgräber-Funktion 0x12E400 (= HD UpdateTunneler), überschreibt die Suchstruktur 0x60AD68C/690/694. Gilt für alle Tunnel (KI und Spieler). TUN2 (Richard): 1 Treffpunkt, 2 Tunnel dorthin umgelenkt, Festung gefallen, Treffpunkt freigegeben. Stufe 2a (Tunnelziel.cs, Optionen `[Tunnel] WeiterZumLagerfeuer`, `WeiterRadius` 12): fällt der Treffpunkt, wird die nächste stehende Festung des Gegners (Mauer oder Turm/Tor) in Richtung Lagerfeuer (sonst Bergfried) neuer Treffpunkt – gebaut, im Lauf TUN3 noch nicht bestätigt (Richard grub dort keinen Tunnel). Offen: schon gegrabene Tunnel bei Ankunft auf Schutt weiterschicken, Tunnel verteilen, Bauverbot, Schaden statt Löschen |

## Neu in 0.11.0 (07.12.2026) – Umstellung auf APIShared-Schnittstellen (Abgleich `daten/261207_APIShared_Abgleich.md`, U1–U4, U6)
- **U1** `o_responsivegates` entfernt – das macht TorhausDE (heute GatehouseDE) über `TryGetGatehouseTiming`.
- **U2** `ai_raid_tunnelers`: Trupp-Zuordnung jetzt über `AiRaidAdmission.TryRegister(…, CHIMP_TYPE_TUNNELER, AiRaidProfile.Melee, …)` statt Hook 0x2B7AD (APIShared hängt selbst an 0x2B813). Der Hook 0x40BF3 (fehlende Gilde → nächste Einheit) bleibt, bis APIShared das kann (PR-Entwurf `daten/261207_PR_Entwurf_P3_RaidGilde.md`). Anmeldung beim Start → Änderung wirkt nach Spielneustart.
- **U3** `c_no_chicken`: `ChickenPopulationModifiers` mit Zielwert 0 statt Aufruf 0xD2B5C (vorhandene Hühner verschwinden nach und nach).
- **U4** `o_freetrader`: `ConstructionCostModifiers` (Marktplatz `STRUCT_TRADEPOST`, Holz `STORED_WOOD_PLANKS` = 0) statt Datenbyte 0x2DE448; gesetzt auf dem Unity-Thread über einen APIShared-Vor-dem-Rendern-Rückruf, sobald APIShared bereit ist.
- **U6** aufgerufene Spielfunktionen 0xB58B0, 0x29650, 0xD5030, 0xB7D80 als `CallOnly` in der `NativeSiteRegistry`.
- UcpDE referenziert dafür APIShared.dll und SHCDESE.dll direkt (nur in `ApiBausteine.cs`; ohne APIShared bleiben diese Funktionen aus).
- Abnahme (K1, API1–API3): U11 Tunnelgräber → Trupp, U5 Hühner 0, Marktplatz-Holzkosten 5 → 0.

## Neu in 0.12.0 (07.12.2026) – Stable Rework (`o_stable_rework`, Standard aus)
- Ein Stall hat höchstens 4 Pferde (+0x2F3), davon an Ritter vergeben +0x303, Ritterliste +0x33C/+0x344. Vanilla gibt ein Pferd erst frei, wenn der Ritter stirbt – ein Stall versorgt also höchstens 4 lebende Ritter.
- Mit der Funktion gibt jeder Ritter seinen Platz `[Stall] FreigabeSekunden` (Standard 90) nach dem Rekrutieren zurück (Buchung wie beim Tod, 0x16F47B); danach bringt der Stallknecht neue Pferde. Die Wartezeit bremst den Nachschub.
- Nur C# (`Stallpferde.cs`), kein Spielcode. Braucht APIShared (Simulationstakt).
- Abnahme U14 (K1, STALL2): 4 Ritter über die Spielfunktion 0xD4040 an einen Stall gebunden → nach der Wartezeit alle 4 Plätze frei, Knecht füllt wieder auf. PASS.

## Neu in 0.13.0 (08.12.2026) – Belagerungstürme (eigener Entwurf; Idee wie UCP3 Improved Siegeengines von Monsterfish_)
Code, Regeln und Grenzen sind selbst aus dem DE-Spielcode abgeleitet, nichts aus Monsterfishs Modul übernommen.
- `o_siege_tower_dock` (Standard aus, gilt für alle Türme): Das Spiel lässt einen Turm nur gerade andocken (0x181E30, Tabellen 0x336950…: Mitte 2 Kacheln vor der Mauer, 3×3 frei, Mauer läuft quer weiter). Liefert das 0, gilt dieselbe Regel um 45° gedreht (schräge Mauern); sonst folgt die Suche der zusammenhängenden Mauer bis `[Belagerungstuerme] MauerSchritte` (4) Kacheln. Hook am Funktionsanfang (14 Byte), C#-Rückruf über Datenblock `TURMFN`.
- `ai_siege_tower_walls` (Standard aus): Ein bemannter KI-Turm ohne Mauerauftrag sucht alle 2 s die nächste feindliche Mauer (zuerst des belagerten Spielers +0xA8A) im Umkreis `Suchweite` (80), fragt bis zu `Proben` (24) Stellen nach einem Andockplatz und fährt hin (Felder wie das Spiel bei 0x1602A0). Kommt er 30 s lang nicht näher, wird die Mauer 2 min gesperrt und neu gesucht. Braucht APIShared.
- Turmzustände (+0x918): 6 = wartet auf 4 Ingenieure (Zielart 0x10, Ziel +0x9F6), 0 mit Besatzung 4 (+0xA0C) = bereit, 1/0x65 = fährt, 8 = dockt, 9 = angedockt.
- Abnahme U15 (K1): TURM8 (beide an) PASS – Andockprobe an schräger Burgmauer liefert Plätze, der KI-Turm fährt selbst zur Mauer und dockt (Befehl 9). TURM9B (beide aus): Andockprobe an der schrägen Kachel 0, Turm bleibt stehen.
- Türme ohne Mauer fahren mit dem Heer (`[Belagerungstuerme] MitHeer`, Standard an): Ziel ist die Mitte der Angriffstruppen der KI (Einheit +0xA82 = Rolle 10–20), wenn der Turm mehr als 8 Kacheln entfernt ist. Abnahme U16 (HEER5): Turm fährt 19 Kacheln zur Truppe, PASS. Keine Aufträge, solange die KI zum Rückzug bläst (+0x2BA4 = 8/9, Absprache KiAngriffDE).
- Offen: Fußtruppen auf Türmen.

## Neu in 0.14.0 (08.12.2026) – Katapulte schießen unterwegs (Teil von `ai_catapult_targets`, eigene Regel)
- `[Katapulte] UnterwegsSchiessen` (seit 08.12. abends **Standard an**, siehe unten; früherer Stand:): Hat ein fahrendes KI-Katapult/-Tribock (Ziel +0x744/+0x746 ≠ Standort +0x71C/+0x71E) ein gültiges Ziel in Wurfweite, hält C# es an wie HD stopWalking 0x52F070 (DE inline: +0x752/+0x754/+0x92A/+0x8EC = 0). Abnahme U17 (KATW1–3): Geräte halten (auch echte KI-Katapulte, alle 2 s neu angehalten), schießen danach aber kaum (1 Schuss-Hook in 60 s bei 4 Geräten) – der Befehlszustand bleibt vermutlich „fahren“. Offen: Befehlszustand der Katapulte auf „bereit“ setzen.

## Neu in 0.14.0 – Schmied beginnt mit Streitkolben (`o_blacksmith_maces`, Standard aus)
- Idee wie UCP3 Smarter Buildings (Monsterfish_), eigene Umsetzung nur nach der Beschreibung. Über die SE-API (`GameBuilding.r_NextProducedGoodId`/`r_ProducedGoodId`), kein nativer Eingriff: jede neu gesehene Schmiede, die auf Schwerter steht und noch nichts gefertigt hat, wird einmal auf Streitkolben gestellt. Auch Schmieden, die beim Missionsstart schon stehen und noch nichts gefertigt haben (vorgebaute Burgen).
- Abnahme U18 (SCHMIED1): Schmiede sofort Schwerter → nach 3 s Streitkolben, PASS.

## Neu in 0.14.0 – Reparatur-Knopf für alle Gebäude (`o_repair_all_buildings`, Standard aus)
- Idee wie UCP3 Smarter Buildings (Monsterfish_), eigene Umsetzung nur nach der Beschreibung. Knopf „Reparieren: … Holz … Gold“ unten rechts im Gebäudefenster über **APIShared BuildingPanelSections** (keine eigene XAML-Änderung), für alle Gebäudetypen außer denen mit Vanilla-Reparatur (Tore 45–48, Türme 74–78). Sichtbar nur bei beschädigten, nicht brennenden Gebäuden des lokalen Spielers.
- Klick → Auftrag → Simulationstakt prüft erneut (Besitzer, GlobalId, Schaden), Kosten = Schadensanteil der Baukosten (Holz, Stein, Gold; `[Reparatur] KostetGold`), Spielfunktion 0xD5030 repariert und bucht Holz/Stein ab, Gold über 0xB7D80. Nur Einzelspieler (kein Chore).
- Abnahme U19 (REPKN4, Mensch in Slot 1): Schmiede 75/300 → 300/300; gegen 2 s Grunddrift −16 Holz, −160 Gold (berechnet 15/150). PASS. Lage des Knopfs im Panel noch nicht per Bildschirmfoto geprüft.

## Neu in 0.14.0 – Feuerwehr verteilt sich (`o_firemen_spread`, Standard aus)
- Idee wie UCP3 Smarter Buildings (Monsterfish_), eigene Umsetzung. Brandwahl des Feuerwehrmanns (Typ 53, Funktion 0x159C30) ist 0xB8F40: nächstes brennendes (+0x31A), lebendes Gebäude des eigenen Teams, erreichbar; Ziel in Einheit +0x9F6/+0x9F8. Hook am Anfang von 0xB8F40 (5 Byte), C#-Rückruf über Datenblock `FEUERFN`: erst das Original, dann Wertung Kachelabstand + `[Feuerwehr] AufschlagJeMann` (12) × schon dorthin unterwegs; nur Brände bis `Umweg` (40) weiter als der nächste, erreichbar (0xE2610).
- Abnahme U20 (FEUER8): drei Feuerwehrleute, zwei Brände (d 10/20) → Verteilung 10×2, 23×1, „Brand 23 statt 10“. PASS (im Spiel). Testfallen: erzeugte Feuerwehrleute erscheinen verzögert; ein Brand mit wenig HP brennt ab und die Gebäudenummer wird neu vergeben.

## Neu in 0.14.0 – Start-Haltung neuer Rekruten (`o_recruit_stance`, Standard aus)
- Idee wie UCP3 Smarter Recruits (Start-Haltung; Monsterfish_), eigene Umsetzung. Neu erscheinende Kampfeinheiten des lokalen Spielers bekommen einmal über SE `GameTribeManagerAPI.SetStance` (Trupp +0x930) die Haltung aus `[Rekruten] HaltungFernkampf` (Standard Defensive) bzw. `HaltungNahkampf` (Aggressive); `Spiel` = unverändert. Einheiten, die beim ersten Durchlauf schon da sind, bleiben; Starttruppen, die etwas später erscheinen, zählen als neu.
- Abnahme U21 (REKR1, Mensch in Slot 1, echte Rekrutierung über GameAction MakeTroop): 5 Bogenschützen → Defensive; Speerträger-Trupp → Aggressive. PASS.
- Knopf „Start-Haltung: …“ im Fenster von Kaserne (Holz/Stein) und Beduinenlager (APIShared BuildingPanelSections): wechselt reihum Halten → Verteidigen → Angriff → wie eingestellt; gilt bis Spielende für alle neuen Rekruten. Abnahme U25 (KNOPF1): Knopf = Halten → 5/5 Bogenschützen Hold. PASS. Söldnerposten: kein eigener eStructs-Typ gefunden.

## Neu in 0.14.0 – Wiederkehrende Lieferungen an Verbündete (`o_ally_deliveries`, Standard aus)
- Idee wie UCP3 Ally Deliveries (Krarilotus), eigene Umsetzung ganz über APIShared: Knopf „Wiederholen: nie/monatlich/vierteljährlich/jährlich“ unten im Senden-Dialog (`AllyGoodsPanelExtensions`); schickt der Spieler mit gewählter Wiederholung ab, merkt `AllyTransferEvents` (Post) die Lieferung als Regel; mit „nie“ endet eine Regel für Empfänger + Ware. Fällige Regeln laufen im Simulationstakt über `AllyTransfers.TryExecute` (Bündnis, lebende Lords, Bestand, Lagerplatz wie das Spiel). `[Verbuendete] Liefersteuer` (%) kürzt jede Wiederholung.
- Monat = Jahr·12 + Monat (`GameTimeManagerAPI`; `GetMonthsInYear` liefert 0). Nur Einzelspieler, Regeln gelten für die laufende Mission (noch nicht im Spielstand).
- Abnahme U22 (VERB6): Spieler 1 und KI 2 verbündet, Regel 10 Holz → geliefert. PASS. Knopf im Dialog noch nicht per Bildschirmfoto geprüft.

## Neu in 0.14.0 – Autosave-Rotation (`o_autosave_rotation`, Standard aus)
- Idee wie UCP3 Autosave (MIT), eigene Umsetzung ohne Eingriff ins Spiel: Dateiwächter im Spielstandordner (`persistentDataPath\Saves`); jede fertig geschriebene Datei `autosave*` (Namen im Spielcode: `autosave`, `autosave.msv`, `autosave%d.msv`) wird nach 2 s Ruhe reihum nach `Autosave_Rotation_1..N` kopiert (`[Autosave] Anzahl`, Standard 5). Die Kopien erscheinen im Laden-Dialog.
- Abnahme U23 (AUTO1): drei Testdateien → drei Rotationsstände, PASS. Den echten Autosave-Dateinamen im Einzelspieler noch im Spiel bestätigen.

## Neu in 0.14.0 – Grabende Tunnelgräber geschützt (`o_tunneler_protect`, Standard aus)
- Idee wie UCP3 Improved Tunnelers („Diggers are left alone“; Monsterfish_), eigene Umsetzung: Tunnelgräber (Typ 5) im Befehlszustand 8 (Eingang graben) oder 109 (Eingang anlegen) behalten volle Lebenspunkte (+0xA20 = +0xA24), jeden Simulationstakt. Gilt für alle Spieler. Sie bleiben angreifbar (Ziele), nehmen aber keinen Schaden.
- Abnahme U24 (TSCH1): HP 5000/10000 in Zustand 8 → nach 1 s 10000/10000. PASS.

## Neu in 0.14.0 – Fester Zufallsstartwert (`o_random_seed`, Standard aus)
- UCP2 `o_seed_modification`, eigene Umsetzung. Spiel-Zufall = Objekt 0x856A6D0 (Startwert +4, 20 000 Zahlen ab +8), aufgebaut von 0x8600 (= HD 0x46A760; srand 0x1DED20 + rand 0x1DECF4). Skirmish würfelt den Startwert nach Uhrzeit. Das Modul schreibt beim ersten Simulationstakt jeder Mission den gültigen Startwert ins Log; mit `[Zufall] Startwert` ≠ 0 setzt es ihn und baut die Tabelle neu auf → nachstellbare Spiele/Tests.
- Abnahme U26 (SEED1): Startwert 1796762309 → 4242, erster Tabelleneintrag 13891 = erwartet. PASS.

## Neu in 0.14.0 – Strongholdify: Liefermenge und Bauern (Fireflys Stronghold-Werte)
- `o_shfy_resourcequantity` (Standard aus): Crusader gibt im Spielmodus 0x8574B90 (Skirmish: 99) einen festen Produktionszuschlag von 50 % (0x18D940 = HD 0x530D70). Die Stelle gehört APIShared `Economy.WorkerProduction`; daher über **APIShared WorkerProductionModifiers** fester Bonus 0. Abnahme U28: Holzfäller 100 → 100 (an) gegen 100 → 150 (aus, SHFY4B). PASS.
- `o_shfy_peasantspawnrate` (Standard aus): Lagerfeuer-Funktion 0xD2C40 (= HD 0x45B4A0) wählt mit demselben Schalter die Crusader-Spawntabelle; beide Abfragen (0xD2CB6, 0xD2CC5) → `cmp r14d,r14d` (immer Stronghold-Zweig). Bytes in U0 bestätigt, Wirkung (Spawnabstand) noch nicht gemessen.
- Die Werte sind Fireflys Spielwerte (Stronghold 1); die Stellen sind aus dem DE-Code abgeleitet.

## Neu in 0.14.0 – Tunnel-Einsturz, Tunnelziele, Smooth Zoom (Standard aus)
- `o_tunnel_collapse_damage`: Hook 0x12F07B im Einsturz-Zustand 4 des Tunnelgräbers – statt Sofort-Löschen (0xC4290/0x71FE0) Schaden über den Spielweg 0x7EB00 (`[Tunnel] Einsturzschaden`, 2500); Torhäuser fallen samt Partnerteil, Türme werden zu Ruinen. U29 (EINST2): Turm Typ 77 1600 → 0 HP über 0x7EB00, PASS.
- `o_tunnel_targets`: Tunnel-Flächensuche 0xF1400 reiht Tore 45–48 und Türme 74–78 ein (Vanilla nur 74–76), Hook 0xF16CC. Nur zusammen mit `o_tunnel_collapse_damage`. Wirkt auch auf die Platzierung der Tunnelbaustelle. Noch ohne eigenen Wirkungstest (Bytes in U0).
- `o_smooth_zoom`: Harmony auf `PerfectPixelWithZoom` – Mausrad-Zoom zur Maus, größte Stufe im Spiel `[Zoom] MaxStufe` (4 = 200 %, Spiel 100 %), `Gleitdauer`. U30: 1,0 → 2,0, PASS. „Zur Maus“ und Darstellung über 100 % bitte im Spiel ansehen.
- Recherche dazu: daten/261208_RE_Tunnel2.md, daten/261208_RE_Mauern_Wege_Editor.md (Subagenten, nur DE-Code und Modulbeschreibungen).

## Neu in 0.14.0 – Milchfarm, Pferdebogenschützen, Torhaus-Fernkampfschaden (Standard aus)
- `o_dairy_thin_scrub`: Bauplatzprüfer 0x77E60 verlangt für Höfe ≥ 50 „gute“ Kacheln (0x798B4); Hook lässt die Schwelle für die Milchfarm (Mapper 0x49) weg – dünnes Gestrüpp genügt (jede Kachel fruchtbar bleibt Pflicht). U31 (MILCH2): Weizen 0 erlaubt, Milchfarm 412 erlaubt, PASS.
- `o_horsearcher_rally_shoot`: Pferdebogenschütze (Typ 74) im Sammelpunkt-Zustand 0x69 → Laufzustand 0x65 + Rekrutenmerker +0x708 = 1; Vanillas Laufzweig schießt. U32: 6 Umstellungen, 600 Schaden unterwegs, PASS.
- `o_gatehouse_ranged_damage`: SE `OnUnitTakeProjectileDamageEx` – Einheiten auf großen Torhäusern (Typ 45) erhalten `[Torhaus] FernkampfSchadenProzent` (50).
- Recherche: daten/261208_RE_Gebaeude_Torhaus.md, daten/261208_RE_Rekruten_AttackMove.md, daten/261208_RE_Belagerung.md.

## Neu in 0.14.0 – Katapulte schießen unterwegs (gelöst), Zeltplätze, Zelt-Ingenieure
- Katapulte unterwegs: Anhalten jetzt wie das Spiel einen Fahrzustand verlässt (RE_Belagerung Punkt 5): Stopp-Routine 0x196FD0, Befehl +0x918 = 0, +0x916/+0x908 = 0, Wartezeit +0xA14 = 0, +0x74E = 0, Wegfelder 0, Laufziel = Standort – nur mit Besatzung (+0xA0C = 2) und Munition (+0x9BA > 0). U17 (ZELT1): 2 bemannte Katapulte angehalten, schießen (Munition 16 → 3, 16 Schuss-Hooks); unbemannte fahren weiter. PASS.
- `o_siege_tent_spots_free`: Zeltpunkt-Liste 0x2EA946C – belegte Punkte (Zustand 3, vom Spiel nie zurückgesetzt) werden frei, wenn Trupp weg, 3×3 leer und kein Soldat in `[Zelte] FeindAbstand`. U34 (ZELT2): Punkt Zustand 3 → 0 nach 3 s, PASS.
- `o_siege_tent_engineers`: fehlende Ingenieure je KI-Zelt (Bedarf 0xBCE20) werden aus untätigen Ingenieuren (Befehl 0 oder 0x69 = Sammelpunkt, ohne Trupp) auf eine freie Türnachbarkachel geschickt (Befehl 8). U35 (TUER1): 2 geschickt, beide im Zelt, Zelt baute sein Katapult fertig, PASS.

## ai_patrol_ring (zurückgestellt, Standard aus) und ai_siege_guard_spread (verworfen)
Patrouille = Rolle 16 (+0xA82, AIC `AttUnitPatrol`, lordjson `siege_storm_*`), Belagerungswache = Rolle 19 (`AttUnitSiegeDef`, `siege_reserve_*`); Hinweis xCara.
- **1. Fassung (Hook 0x3CEEC), K3 UCPRING2:** ein Laufbefehl abgelehnt; die 10 gezählten Vanilla-Fälle waren dieser Fehlschlag und die danach eingebaute Sperre. Die frühere Deutung „kein Ziel-Bergfried, EDX keine Tribe-ID“ war falsch; wahrscheinlich war der Ringpunkt nicht erreichbar.
- **2. Fassung (Einzelbefehle 0x196280), K3 UCPROLLEN4a/4b (Sentinel + Marshal, 60 min, je ein Lauf):**
  - Ohne Befehle steht die Patrouille 56–86 Kacheln vor der Burg (0,0° Winkeländerung).
  - Mit Befehlen rückte sie auf 25–26 Kacheln vor, erreichte aber keinen Ringpunkt und fiel in 3000 statt 6000–13000 Takten. Fehler: jede Einheit hatte ihren eigenen Ringpunkt.
  - Die Wache hielt Turmgeschütze der eigenen Burg (Typ 41/61) für Belagerungsgeräte und lief heim. Die überlebenden Wachen hielten den Angriff offen (Verlustprüfung 0x2FD40). Die Wachenabstände aller Läufe sind deshalb unbrauchbar.
- **3. Fassung:** Der Trupp läuft geschlossen um die Burg, vor dem äußersten Bauwerk, nur zu erreichbaren Punkten (`Angriffsrollen.cs`). `[Patrouillen] Messen`/`NurMessen` für Vergleichsläufe.
  - **K3 UCPROLLEN6b (ucpde_079, 60 min, Sentinel, zwei Angriffe):** 20 Truppbefehle angenommen, 0 abgelehnt, aber kein Ringpunkt erreicht. Der Trupp (8 bzw. 9 Mann) kam auf 39 bzw. 44 Kacheln heran und schrumpfte in 2000 bzw. 5000 Takten auf 1. Nur bedingt mit 4a vergleichbar (Kiting 0.2.0 statt der früheren Fassung, kleinere Trupps). Ob er fällt oder umgelenkt wird, bevor er ankommt, ist ungeprüft.
  - **Daher zurückgestellt.** Wieder aufnehmen nur, wenn geklärt ist, was den Trupp aufhält (Laufziel und Todesort je Einheit mitschreiben).
- **ai_siege_guard_spread entfernt:** Die Truppe hat meist nur einen Trupp (`siege_reserve_tribes` 1), und das Spiel lenkt Einzelbefehle fast immer um.

## Neu in 0.21.3 – KI-Taktik: Belagern, Patrouille und Wachen repariert (11.12.2026)

- **`ai_siege_harass_together`:** Warte- und Feuerplatz zählen ab der äußersten Mauer statt ab dem Bergfried. Vorher fuhren die Geräte bei großen Burgen ins Mauerfeuer und starben, bevor sie schossen.
- **`ai_patrol_ring` (DefenceDistances):** Ein Ringpunkt wird jetzt bis außerhalb der Schussweite (54 Kacheln) gesucht, Mauerschützen zählen doppelt statt vierfach. Vorher galt fast jeder Punkt als zu gefährlich (0–8 Befehle je Partie).
- **`ai_siege_screen`:** Schützen-Wachen stellen sich SiegeScreenForward Kacheln hinter das Gerät. Vorher wurden nur Nahkämpfer verlegt; beide getesteten KIs nehmen aber Schützen.
- **Messung** (je Option 4 Partien Fertility 2v2, feste Startplätze, 45 min, `daten/261211_KI_Taktik_Vergleich.md`): Keine der Optionen H, P, Q, R, S, Z schadet messbar; alle Unterschiede liegen im Rahmen der Kontrollpartien. Die Aussagen unter 0.20.0 und 0.21.0 („macht den Wazir schwächer“) beruhten auf zufälligen Startplätzen und sind damit überholt.

## Neu in 0.21.2 – Turmgeräte der KI repariert

- **Fehler bis 0.21.1:** `ai_towerengines` hob nur die 5er-Grenze auf. Ab der 6. Feuerballiste überschrieb die KI eigene Werte (u. a. „werde bedroht“, Angriffsbefehl).
- **Jetzt:** Die Plätze 6–10 haben eigene Zustände (`Turmgeraete.cs`), die mit im Spielstand liegen.
- **Getestet (U170, zwei Sultanas mit Burg 8):** 10 Ballisten und 9 Feuerballisten, 12 Minuten, Speichern und Laden, 5 weitere Minuten: nichts überschrieben, nichts doppelt gebaut.
- **Nicht getestet:** Spielstände aus 0.21.1 und älter. Dort sucht die KI ihre Geräte am Platz und übernimmt sie.

## Neu in 0.21.1 – Turm, Tunnel, Zelt-Ingenieure nachgebessert
- **`o_siege_tower_dock`:** Türme, die über Eck andocken, waren eine Sackgasse: Das Spiel gibt in 0xE0770 nur die vier geraden Übergänge frei (Richtungsbits 0x51890D0). Hook 0xE0777 ergänzt die Ecken. Gilt auch für KI-Truppen.
- **`o_siege_tower_escort` / `o_siege_tower_escort_order`:** Begleiter gehen auf die nächste erreichbare Mauerkachel (Umkreis 6) statt stur auf die Andockkachel, die oft eine gesperrte Zinne ist. KI-Begleiter kommen in einen eigenen Trupp (`KiTrupps`); ob das nötig war, ist nicht belegt. U99: 8 von 8 Läufen, U58: 3 von 3.
- **`o_tunnel_under_town`:** Funktion war in Ordnung, der Test nicht: 0x182B00 setzt das Grabziel +0xA8A von KI-Gräbern jeden Takt auf PB+0x2BD8. U95: 4 von 4 Läufen, Gegenprobe ok; U96 an und aus ok.
- **`o_siege_tent_engineers`:** U64 3 von 3 (Testkopie: TruppFreigabeSekunden = 10). Im Vergleich ohne die Funktion gingen die Ingenieure mal von selbst, mal blieben sie hängen.
- **Stabilität:** 30 Spielminuten mit 142 von 145 Funktionen ohne Absturz und ohne Fehlermeldung.

## Neu in 0.21.0 – UCP3-Reste, Aufzeichnung, Wetter, Karten-Screenshot
Alles Neue ist ab Werk aus. Einzelberichte: `daten/261211_UCP3_Reste/`.
- **Neu gebaut und im Spiel bestanden:** `o_map_screenshot` (U130/U132), `o_weather` (U131), `o_map_bans` (U140–U142), `ai_keep_stores` (U143), `o_recorder` (U151–U153: Wiedergabe ohne Abweichung über 6 Prüfsummen), `o_trail_missions` (U163). Lieferregeln und Außenposten-Werte stehen im Spielstand (U162). Haltungs-Knopf auch in Kathedrale (U160) und Ingenieurgilde (U161).
- **Früher ungetestet, jetzt bestanden:** `o_shift_waypoints` (U100), `o_unique_preview` (U101), `o_fast_placing` (U103), `o_shop_autoclick` (U104), `o_gatehouse_centred` (U106), `u_assassins_shortcut` (U107), `ai_storage_max` (U110), `ai_target_choice` (U111), `ai_recruit_policy` (U112), `ai_wall_assault` (U113), `ai_breach_orders` (U114), `ai_raid_targets` (U115), `ai_rally_distance` (U116), `ai_siege_harass_together` (U117), `o_outpost_wall_guards` (U118), Editor (U120–U126), `o_tunnel_stop_at_walls` (U96), `o_tunneler_unpickable` (U97), `o_tunneler_attack_button` (U98, nur Knopf).
- **Mit Einschränkung:** `o_tunnel_under_town` (U95: 1 von 3 Läufen, sonst Einsturz am Eingang, Ursache offen), `o_siege_tower_escort_order` (U99: 1 von 3 Läufen, 2 von 5 Schützen auf der Mauer; nur wenn die Mauer vom Turm aus erreichbar wird), Radierer „nur Gebäude“ (der Radierer des Spiels löscht die Testhütte auch nicht).
- **Behoben:** `o_fast_placing` setzte versetzt; Editor-Tasten hingen an einem toten Update; `ai_breach_orders` half nicht; `ai_patrol_ring`, `ai_siege_harass_together`, `ai_rally_distance` schwächten die KI.
- **Gestrichen:** `o_gamespeed` (Script Extender kann es: MaxGameSpeed), `o_lobby_load` (DE zeigt den Knopf selbst).
- **KI-Taktik-Vergleich nach der Korrektur** (wie unter 0.20.0, Truppen mit:ohne nach 45 min): Wazir 208:45 und 216:32, Sentinel 88:537 und 259:335. Je nur zwei Partien.
- **Stabilität:** 30 Spielminuten mit 142 von 145 Funktionen und 30 Minuten nur mit Standard, ohne Absturz.
- **Ungetestet:** `o_wall_repair_people`, Tunnelgräber-Haltung aus der Gilde. Aufzeichnung: direkte Plugin-Knöpfe werden nicht aufgezeichnet; kein Mehrspieler.

## Neu in 0.20.0 – Reste der teilweise portierten UCP3-Module
Alle neuen Funktionen sind ab Werk aus.
- **Behoben:** `ai_engineer_count` (seit 0.18.0) sprang bei Ingenieuren in Turm, Zelt, Öl oder Gerät mitten in einen Befehl und ließ das Spiel abstürzen. Prüfung aller Hooks: `skripte/ucpde_sprungtest.py`.
- **Stabilität:** zwei Läufe zu 30 Spielminuten mit 139 von 140 Funktionen an, vier KIs, ohne Absturz und ohne Fehlermeldung (ohne `ai_siege_costs`).
- Einzelheiten je Modul: `daten/261210_UCP3_Teilmodule/`.
- **Im Spiel geprüft (Abnahme-Schritt):** `o_gatehouse_enemy_routes`, `o_gatehouse_reachable_only` (U79) · `o_recruit_run` (U78), `o_recruit_ranged_fight` (U77; bricht ab, wenn am Weg ein echtes Gefecht tobt) · `o_projectile_modifier` Stufe 3, `o_projectile_target_bias` (U71, U87) · `o_worker_unstuck` (U82) · `u_assassins_resume`, `o_path_rebuild_limit` (U83) · `ai_attackwave` (U91) · `ai_running_units` (U94), `ai_defender_behaviour` (U93) · `o_wall_flow`, `o_wall_repair_only`, `o_crenel_heights`, `o_wall_paths`, `o_crenel_walkable` (U80, U81) · `o_wall_over_workers` (U90) · `o_outpost_jobs` (U84, U85) · `o_tunnel_cave_in` (U89) · `ai_lord_hunt` (U75) · `ai_siege_tent_retry` (U76).
- **Nur von Hand prüfbar:** Editor-Funktionen, `o_fast_placing`, `o_gamespeed`, `o_shift_waypoints`, `o_shop_autoclick`, `o_lobby_load`, `o_unique_preview`, Knöpfe für Tunnelgräber und Belagerungsturm.
- **KI-Taktik-Vergleich (Fertility 2v2, 4 Läufe je 45 min, gleiche KI gegen sich selbst, zwei Seiten getauscht):** `ai_patrol_ring`, `ai_siege_screen`, `ai_siege_harass_together`, `ai_rally_distance` und `ai_raid_targets` zusammen machten den Wazir in beiden Läufen schwächer (Truppen nach 45 min 30:197 und 43:253), die Sentinel einmal klar (62:492) und einmal knapp (294:307). Empfehlung: aus lassen. Welche der fünf Funktionen schadet, ist nicht getrennt gemessen.

## Neu in 0.19.5 – Feuerintervall (o_projectile_modifier Stufe 2)
- **Weitere Schlüssel** in `xcara.ucpde.geschosse.txt`:
  - `Nachladen=300`: Prozent der Nachladezeit; 100 = Vanilla, 300 = dreimal so lang, unter 100 = schneller.
  - `Turm=…`: eigener Prozentwert für Schützen deutlich über dem Ziel (+0x9E2).
  - `Halten=1`: Feuer halten.
- **Wirkung:** Gestreckt wird die Schrittdauer +0x69C im Nachlade-Zustand 4 (Pferdebogen: Unterzustand +0xA7C). Beim Verlassen von Zustand 4 wird der Originalwert zurückgeschrieben. Grundlage: `daten/261209_RE_Feuerintervall.md`.
- **Test U71:** Die Nachladedauer stieg mit 300 % je Lauf von 45–58 auf 134–357 Ticks (Läufe FIRE13–18). Nur Fußschützen sind gemessen. Die Schussrate ist nicht belegt (zu wenige Schüsse).
- **Nicht belegt:**
  - Halten und „wieder 100 %“: Auch ohne Modul schießen die Testschützen ab dem zweiten Abschnitt kaum noch (Gegenlauf FIRE17B).
  - Schützen auf Mauern und Türmen nutzen andere Zustände (105 und andere); ob dort etwas wirkt, ist ungeklärt.

## 0.19.4 – Korrektur ai_patrol_ring
- **Fehler:** Im Hook 0x3CEEC passte die Push-Reihenfolge nicht zur Pop-Reihenfolge. RCX und RDX kamen vertauscht in 0x113F60 an, sobald der Ringbefehl scheiterte.
- **Folge:** Absturz in K3, Lauf UCPRING1 bei KI-Angriff, Spielminute 19.
- **Behoben:** Die Reihenfolge stimmt jetzt; die übrigen Hooks wurden auf denselben Fehler geprüft und sind korrekt.
- **Zusätzlich:** Ein abgelehnter Laufbefehl führt zu 30 Aufrufen Vanilla, bevor erneut versucht wird.

## Neu in 0.19.3 – Geschosse je Einheitentyp (o_projectile_modifier, Stufe 1, Standard aus)
- **Datei:** `BepInEx/config/xcara.ucpde.geschosse.txt`, eine Zeile je Einheitentyp:
  `Typ=22; Salve=3; Streuung=2; Munition=7; NurKI=0`
- **Wirkung über SE OnProjectileSpawn:**
  - Munition tauschen (ProjectileType).
  - Salve: Zusatzgeschosse per CreateProjectile mit deterministischem Versatz.
  - Auf KI beschränkbar.
- **Nicht enthalten:** Reichweiten bleiben bei SE/Tweaker (RebalanceDE).
- **Test U70:** Bogenschützen mit Salve 3 und Bolzen. 95 Schüsse ergaben 183 Zusatzgeschosse; die Munition war bei allen getauscht.
- **Offen (Stufe 2):** Feuerintervall, Zielvorliebe und Gebäude als Ziel.

## Neu in 0.19.2
- **o_save_recyclebin:** Strg+O im Laden-Dialog öffnet den Explorer mit der markierten Datei, ohne Auswahl den Spielstandordner. Der Tastendruck selbst ist nicht automatisch getestet; U53 bleibt PASS.
- **Neu, aber UNGETESTET** (Standard aus; Test in K3 bei KI-Angriff vereinbart):
  - `ai_siege_guard_spread`: Belagerungsschutz-Gruppen 190/191 verteilen sich.
  - `ai_patrol_ring`: Angriffspatrouillen ziehen einen Ring um die Zielburg (Hook 0x3CEEC).

## Neu in 0.19.1 – Außenposten je Außenposten einstellen (o_outpost_control Stufe 2)
- **Datei:** `BepInEx\configÊra.ucpde.aussenposten.txt`, eine Zeile je Außenposten, `#` = Kommentar, zum Beispiel:
  `Karte=*; X=400; Y=300; Radius=6; Spieler=0; Typ=27; Zahl=4; Takt=600; Abstand=1000; Rekruten=10; Wachstum=50`
- **Zuordnung:**
  - Karte = Kartenname (`*` = alle)
  - X/Y/Radius = Lage des Außenpostens in Kacheln
  - Spieler = Besitzer (0 = alle)
- **Werte:** Fehlende oder 0-Werte nehmen die globalen `[Aussenposten]`-Werte. Die Datei wird bei Änderung im Spiel neu gelesen.
- **Test U69:** Zwei Außenposten; der mit Eintrag bekommt Schwertkämpfer, der andere die globalen Speerträger.
- **Offen:** Speichern in Karte oder Spielstand sowie Eingabe im Editor.

## Neu in 0.19.0 – Mauern in beliebigem Winkel (o_wall_any_angle, Standard aus)
- **Problem:** Beim Mauerziehen geht DE erst diagonal, dann gerade (Bau 0x6F230, Linienprüfung 0x7A3B0, Vorschau 0x61210).
- **Umsetzung:** Drei Hooks (0x6F854, 0x7A82C, 0x61466) holen die nächste Kachel aus C#, berechnet nach Bresenham.
  - Start und Ende des Baus kommen aus SE OnBuildWall, die der Vorschau aus den Spielvariablen 0x60AD484…490.
  - Vorschau, Rot-Prüfung, Kosten und Bau folgen derselben Linie.
- **Unverändert:** Gerade und 45°-Linien sowie Treppen und Zinnen. Es gilt nur für Mauer und Holzwand.
- **Test U68:** Mauer (x,y) → (x+10,y+3). Bau und Vorschau ergeben 0,0,1,1,1,2,2,2,2,3,3; Vanilla 0,1,2,3,…
- **Noch nicht geprüft:** Die Vorschau mit echtem Mausziehen im Spiel ist nicht angesehen. Im Mehrspieler brauchen alle Spieler dieselbe Einstellung.
- **Nicht enthalten:** „Um Hindernisse herumfließen“.
- Recherche: `daten/261209_RE_Mauervorschau_Lagerziel.md`.

## Neu in 0.18.0 – KI-Taktik: Ingenieurzählung, Verbündetenhilfe (Standard aus)
Recherche: `daten/261209_RE_KI_Taktik_frei.md` (aic-tactics, nur Beschreibung gelesen; Abgrenzung mit KiAngriffDE in der Restliste).

**ai_engineer_count – Ingenieure werden in ihrer Rolle gezählt**
- Die Rollen-Zählung in 0x182B00 überspringt Ingenieure außer in Rolle 10 (0x1837A9).
- Folge in Vanilla: Stehen Ingenieure in Verteidiger-, Raub- oder Angriffslisten, sieht die Rekrutierung die Quote nie erfüllt.
- Ein Hook zählt sie mit, außer im Turm, Zelt, Öl oder Gerät.
- U60: 548 Zählungen in 3 s für 3 Verteidiger-Ingenieure; Vanilla 0.
- Die Wirkung auf die Rekrutierung selbst ist noch nicht gemessen.

**o_ai_ally_relief – KI-Verbündete helfen einander**
- DE kennt den Hilfe-Modus 2 (Spielerblock +0x384C), setzt ihn aber nur für Bitten eines Menschen.
- C# setzt ihn für eine untätige KI, wenn ein KI-Verbündeter bedroht ist. Wege und Heimweg laufen nativ.
- Beendet wird nur der eigene Eintrag; der Konter von KiAngriffDE (Modus 1) bleibt unberührt.
- U61: Modus 2 mit dem richtigen Bittsteller, danach wieder 0; Vanilla bleibt 0.
- Noch nicht im Spiel gesehen: dass ein echtes Angriffsheer losläuft. Beim Start haben die KIs keins.

**o_ai_ally_goods – KI-Verbündete helfen mit Waren und Gold (0.18.1)**
- Eine KI mit Ware auf der Wunschliste, die sie nicht bezahlen kann, bekommt sie von einem ruhigen KI-Verbündeten mit Überschuss.
- Der Geber behält mindestens `MindestBehalten` und gibt höchstens `AnteilProzent` seines Bestands.
- Eine bedrohte, arme KI bekommt Gold.
- Übertragen wird über APIShared AllyTransfers.
- U62: B gibt A 15 Stein (30 % von 50); Vanilla 0.

**o_siege_tent_engineers – Ergänzung (0.18.2): Ingenieur-Trupps ohne Zelt werden frei**
- Die KI legt beim Gerätebau Trupps an (Verhalten 0x410), die ihre Ingenieure behalten, auch wenn kein Zelt entsteht.
- Nach `[Zelte] TruppFreigabeSekunden` (60) nimmt das Modul sie aus dem Trupp (SE UnassignUnit).
- Danach schickt der Hauptteil sie ins nächste Zelt.
- U64: alle 3 frei; Vanilla bleiben alle 3 im Trupp.

**o_doors_relocate – Stufe B (0.18.3): Tür in zugemauerter Tasche**
- Meldet das Spiel die Tür als vom eigenen Bergfried unerreichbar (0xE2610), verlegt das Modul sie selbst.
- Ziel ist die nächste freie Randkachel des Gebäudes, von der aus der Bergfried erreichbar ist (`[Tueren] Tasche`).
- Arbeiter im Gebäude treten an der neuen Tür heraus. Wer an der alten Tür feststeckt, wird hinübergesetzt (APIShared UnitRelocationService).
- U57: Tür verlegt; Vanilla bleibt sie in der Tasche.
- Das Versetzen von Arbeitern lief im Test nicht mit, weil kein Arbeiter an der Tür stand.

**o_gatehouse_capture_fix – Torhaus-Eroberung nur durch Lebende (0.18.4)**
- Store gatehouse-capture-fix, nur nach der Beschreibung umgesetzt; Recherche in `daten/261209_RE_Store_Fixes.md`.
- Die Eroberung (0xB73D0) zählte auch sterbende Einheiten. Hook 0xB7549 lässt nur lebende Einheiten zählen, die nicht gerade sterben.
- Der Lord bekommt Gewicht 10 statt 0 und kann allein erobern (Hook 0xB7575).
- U65: Halter wechselt 11 Takte nach dem Tod des Verteidigers; Vanilla erst nach 152 Takten.
- Der Lord-Teil ist nicht eigens getestet.

**o_hunter_targeting – Jäger zielen auf nahe Hirsche (0.18.5)**
- Die Zielsuche (0x18AF50) ignorierte Hirsche unter 20 Kacheln, sobald ein fernerer da war.
- Ein Byte setzt den Mindestabstand auf 3 Kacheln.
- Ein Hook lässt verdeckte Hirsche im selben Wegnetz-Gebiet als Ziel zu, mit 32 Kacheln Aufschlag. Der Jäger geht dann näher.
- U66: Hirsch in 8 Feldern wird gewählt; Vanilla den fernen.
- Der Teil mit verdeckter Sicht ist nicht eigens getestet.

**ai_siege_tent_check, ai_siege_costs – UNGETESTET**
- Beide Hooks sind gebaut.
- Der Test U63 erzwingt einen KI-Angriff (Rezept KiAngriffDE). Der Angriff läuft, baut in K1 aber keine Belagerungszelte.
- Die beiden Stellen werden deshalb nicht durchlaufen.

**o_wall_over_workers – UNGETESTET** (Stand dieser Version; überholt: mit dem neuen Testaufbau U90 in 0.20.0 bestanden, siehe dort)
- Befund U59: Gebäude lassen sich in DE über eigenen Arbeitern bauen, Mauern nicht.
- Das Modul stellt die Mauer zurück, versetzt die Arbeiter (APIShared UnitRelocationService, wirkt) und baut neu.
- Der Mauer-Testaufbau in K1 ist unzuverlässig: Testmauern verschwinden, auch ohne Arbeiter. Die Wirkung ist deshalb nicht belegt, das Modul wird nicht eingeschaltet.

## Neu in 0.17.0 – Öl, Rekruten, Bergfried, Turmgeleit, Papierkorb (alles Standard aus)
Recherche-Berichte: `daten/261209_RE_Oel_Turmtruppen.md`, `daten/261209_RE_Arbeiter_Lord_Bergfried_Alt.md`, `daten/261209_Store_Restmodule.md`, `daten/261209_RE_Mauervorschau_Lagerziel.md`.

**o_oil_amount – Ölmenge einstellbar**
- Hook 0x993A3 (Aufprall Öltopf). Die feste Stärke 5 wird zu `[Oel] Staerke`, Standard 4.
- Feldzahl je Stärke: 5 → 41, 4 → 25, 3 → 13, 2 → 5.
- U54: 17–29 Ölfelder im Umkreis gegen 30–55 in Vanilla (OEL1–OEL4).

**o_oil_building_damage – Öl beschädigt Gebäude**
- Das Spiel zündet getroffene Gebäude nur an. Hooks an den beiden Anzündaufrufen 0x9C2BC und 0x9DDF6 merken sie vor.
- Abzug je Fenster (`[Oel] Fenster` 300 Takte): höchstens `[Oel] SchadenProzent` (33) der Lebenspunkte, nie unter 1.
- Mauern, Tore, Türme und den Bergfried zündet das Spiel nicht an, die bleiben unberührt.
- Belegt in der KI-Schlacht (OEL2): Söldnerposten 500 → 497 → 494 → …
- Ein künstlich erzeugter Öltopf zündet im Test keine Hütte und keine Bognerwerkstatt an, auch nicht in Vanilla. Ein eigener Test fehlt deshalb.

**o_recruit_terrain_speed – Gelände bremst Rekruten**
- 26 Schreibbefehle in den Soldaten-Typfunktionen setzten die Schrittzeit im Sammelpunkt-Zustand 0x69 jeden Takt zurück. Sie werden zu NOP.
- U55: mit Patch 10 gebremste Takte, ohne Patch 0.

**o_player_keep_rotation – Spieler-Bergfried gedreht wie die KI**
- Über das SE-Ereignis OnBuildStructure beim Spielstart. Wird die gedrehte Grundfläche abgelehnt, baut das Modul ungedreht nach.
- U56: Spieler bei 457,486 bekommt Richtung 2, genau wie die KI auf derselben Kartenseite.

**o_siege_tower_escort – Turmgeleit (Stufe 1)**
- Fernkämpfer bis 3 Felder um einen fahrenden KI-Turm werden gebunden (höchstens 9) und folgen ihm.
- Nach dem Andocken schickt das Modul sie bis zu 15 s lang zur Mauerkachel des Turms.
- U58: mit Modul standen alle 5 Schützen auf der Mauer. Ohne Modul keiner, die KI zog sie bis 233 Felder weg.
- Sichtbares Mitfahren gibt DE nicht her.

**o_save_recyclebin – Papierkorb im Laden-Dialog**
- Entf verschiebt den markierten Spielstand nach `Saves\Papierkorb`, Strg+Z holt ihn zurück.
- Die Spielliste wird selbst gepflegt. Der Dateiwächter des Spiels meldet das Verschieben als Umbenennung und würde die Datei sonst wieder eintragen.
- U53: Verschieben, aus der Liste, Zurückholen mit belegtem Namen, wieder in der Liste – alles PASS. Der Tastendruck selbst ist im Test nicht nachgestellt.

**o_doors_relocate – Ergänzung**
- Arbeiter, die gerade im Gebäude sind, treten nach dem Verlegen an der neuen Tür heraus.
- Befund U57: Für eine Tür in einer zugemauerten Tasche wählt 0xC90E0 keine neue Tür. Das braucht eine eigene Feststeck-Erkennung, sie ist offen.

**Messungen**
- U52, o_shfy_peasantspawnrate: 55 statt 181 neue Bauern in 120 s bei 4 KIs.
- Steinbruchlager als Angriffsziel: in DE nicht nötig. Typ 21 ist nicht beschädigbar.
- Lord-Haltung und Mönche: DE hat beides behoben.
- Alt-Stapeln: laut Code in DE vorhanden.

## Neu in 0.16.0 – Tunnelgräber mit Haltung (o_tunneler_stance, Standard aus)
- **Verhalten:** Trupps, die nur aus untätigen Tunnelgräbern eines menschlichen Spielers bestehen (Zustand 5/6, nicht unter der Erde), greifen bei Haltung Defensiv/Aggressiv den nächsten Gegner an. Der Umkreis ist `[Tunnelgraeber] RadiusDefensiv` 5 bzw. `RadiusAggressiv` 25 Felder, wie bei Vanilla-Soldaten.
- **Befehl:** SE-Befehl `AttackUnit`, Feindsuche alle `Takt` (16) Simulationstakte. Defensive Trupps laufen danach auf ihren Platz zurück.
- **Vanilla:** Die Tunnelgräber-Funktion 0x12E400 ruft die Feindsuche der Soldaten nie auf (RE Tunnel2, Abschnitt 5).
- **Test U51 (K1):**
  - STA1/STA2 an: Die Gräber laufen in Zustand 0x65 zum Speerträger (Abstand 6 → 2) und töten ihn in unter 5 s.
  - STA1B aus: Die Gräber bleiben in Zustand 5 stehen (Abstand 7–9). Der Speerträger stirbt dort an Burgschützen.
- **Nicht umgesetzt:** Ein eigener Knopf „Angriff hier“ für reine Tunnelgräber-Auswahl. Dort zeigt die Oberfläche am selben Platz „Tunnel hier“ (0x196CB0 vor 0x196AC0).

## Neu in 0.16.0 – Tunnel treffen sich / verteilen sich (ai_tunnel_meeting Stufe 2, Standard aus)
- **Umbau:** Die Zielwahl sitzt jetzt in der Trefferstelle der Flächensuche (Hook 0xF17C4 in 0xF1400, C#-Rückruf `Tunnelziel.Treffer`). Verworfene Treffer laufen bei 0xF1626 weiter, das Spiel sucht dann die nächste Kachel.
- **Befund (K1 TS3/TS4):** Der Tunnelweg 0x196280 (Modus 2) folgt der Abstandskarte dieser Suche. Wird das Ziel erst nach der Suche umgeschrieben (wie in Stufe 1 über die Hooks 0x12EC7A/0x12EEE1), stürzt der Tunnel sofort am Eingang ein. Stufe 1 hätte also jeden umgelenkten Tunnel gekostet. Sie war nie im Spiel bestätigt und im Original aus.
- **Treffpunkt:** Je Zielspieler gibt es einen. Liegt er höchstens `[Tunnel] TreffpunktAbstand` (80) Felder vom Suchstart entfernt, gelten nur Treffer im Umkreis `VerteilRadius` um ihn. Fällt die Festung dort, wird der nächste Treffpunkt Richtung Lagerfeuer gesetzt, wie bisher.
- **Verteilen** (`[Tunnel] Verteilen`, Standard an): Eine Kachel, die schon ein anderer lebender Tunnel reserviert hat, wird verworfen. Jeder Tunnel gräbt so zu einer eigenen Kachel.
- **Letzter Suchversuch** (Eingang +0x2B8 ≥ 5, Umkreis 80): Jeder Treffer wird angenommen, sonst gäbe der Tunnel auf.
- **Test U50 (K1, TS5):** 3 Tunneleingänge vor einer KI-Mauer → 3 verschiedene Zielkacheln (396,269 / 395,269 / 395,268), alle Tunnelgräber bleiben am Leben.
- **Gegenlauf TS5B (Revert):** Keine Rückrufe. Die Gräber bleiben dort wie im A-Lauf in Zustand 9 stehen. Der Stillstand liegt also am künstlichen Testaufbau (das Graben selbst ist im Test nicht nachgestellt), nicht am Modul.

## Neu in 0.15.0 – Smarter Buildings / Tunnel / Recruits / Öl (Standard aus)
- `o_cows_stay`: 2 Bytes 0x15884A (`74 56` → `90 90`) – die Kuh löscht sich nicht mehr, wenn ihrer Milchfarm der Bauer fehlt. Die Farm (0xA3A70) füllt Kuhplätze nur für tote Kühe nach, keine doppelten Kühe. U36 (KUH1): Farm, Bauer kommt, 2 Kühe, Bauer getötet → nach 10 s 2/2 Kühe leben, PASS.
- `o_doors_relocate`: C# im Takt; ist die Tür (+0x15A/+0x15C) eines stehenden Gebäudes (Hütten, Werkstätten, Waffenkammer, Kornspeicher, Gasthaus, Brunnen, Markt, Stall, Kirchen, Höfe …) zugebaut (Flags & 0x50501481), ruft UcpDE die Spielfunktion 0xC90E0 (Tür prüfen, neu wählen). U37 (TUER1): Brunnen auf die Hüttentür → Tür 443,373 → 442,372 (frei), PASS.
- `o_farm_soil_red`: Harmony-Prefix `GameMap.processTestMap` – in der Bauvorschau eines Hofs werden unfruchtbare Kacheln (Logic2 ohne 0x01/0x10/0x80) rot. Nur Anzeige. U38 (KUH1): Logikprobe 62 → 55 bzw. bleibt 62, PASS.
- `o_breach_no_build`: Tunnelgräber in Zustand 4 verschwindet → Bresche; `[Tunnel] BrescheSperrSekunden` (120) lang ist im `[Tunnel] BrescheRadius` (3) kein Bau möglich (SE `OnPlacementValidation`, Spieler und KI; Ruinen, Tunnel, Lagerfeuer, Belagerungsgeräte ausgenommen). U39 (KUH1B): Hütte auf der Bresche abgelehnt, 10 Kacheln daneben gebaut, PASS.
- `o_rally_buttons`: Knopfreihe „Sammelpunkt: 1 … n“ im Fenster von Kaserne, Söldnerposten, Beduinenlager, Gilden, Kathedrale; Klick = Zifferntaste (`EditorDirector.placeBuildingInteraction`, Mapper 332+/360+/391+/367–370). U40 (OEL2): 6 Knopfreihen, Mapper-Aktion 0 → 334, PASS. Der Söldnerposten heißt im Spiel `STRUCT_CAMPGROUND` – seit 0.15.0 hat er auch den Haltungs-Knopf.
- `o_oil_ground_only`: Ingenieur im Gieß-Zustand 0xA mit Ziel auf Mauer/Gebäude → nächste freie Bodenkachel auf der Linie, sonst Abbruch (Topf bleibt voll). U41 (OEL2): Ziel auf Hütte → Nachbarkachel davor, PASS. Öl nach Menge/Gebäudeschaden fehlt (Aufprallfunktion des Öltopfs nicht gefunden).
- `o_siege_tent_range`: Hook am Zeltpunkt-Suchaufruf 0x113822 (`CALL 0xEB690`, Höhle → C#). Für Katapult (190)/Tribock (191) nimmt C# den freien Zeltpunkt mit Abstand zur nächsten feindlichen Befestigung in [Wurfweite − `[Zelte] WeitenBand`, Wurfweite], nächster zum Anführer; sonst Vanilla. U42 (OEL2, Logikprobe mit 5 Testpunkten): Punkt mit Abstand 63 bei Weite 73, PASS.
- `o_tannery_meat`: SE `OnTannerStoreCowHides` (Post) → an der Gerberei-Tür ein wilder Hirsch, im nächsten Takt getötet (Kadaver: Besitzer 0, Typ 44, stirbt) – die Kadaversuche der Jäger (0x18B640) findet ihn. Höchstens `[Gerber] KadaverJeGerberei` (2). U43 (GERB1): Kadaver liegt, PASS.
- `o_editor_tools`: Karteneditor Strg+Umschalt+F Schaum, +1…4 Sträucher 1B–1E, +P Schotter, +T Steine (`EditorDirector.mapEditorInteraction`); `[Editor] KarteSperren` (Harmony-Prefix `SaveSaveGameOrMap`). Im Editor nicht automatisch testbar (Testkit startet keinen Editor) – nur Laden geprüft.
- `o_start_resources` neu: `[Startressourcen] ZusatzTruppen_Spieler` (z. B. `bogen=10,speer=5`) – Einheiten erscheinen 1 Spielsekunde nach Start am Bergfried des Spielers (SE `CreateUnitWorld`).
- `o_wall_repair_keep`: Hook 0x6F450 im Mauerziehen 0x6F230 (C#-Rückruf). Mauer über beschädigte Zinne → bleibt Zinne (Zinnen-Zweig 0x6F4B7, kostenlos wie Vanilla); über beschädigte Treppe → alte Stufenhöhe (Höhe + Schaden, ggf. + 0x14, per 16er-Raster der Nachbarstufen), weiter bei 0x6F53D. Heile Zinnen werden weiter zur Mauer (Vanilla-Weg). U46 (MAUER10): Zinne 0x300/Höhe 106, Treppe Höhe 82, PASS; Gegenlauf B: Zinne → Mauer, Treppe → 98. KI-Mauern (0x6CB20) unverändert. Recherche: daten/261208_RE_Mauerreparatur_Aussenposten.md.
- `o_recruit_fight_through` / `o_attack_move` (Kampfmarsch.cs): Nahkämpfer mit Haltung Verteidigen/Angriff prüfen auf dem Weg zum Sammelpunkt bzw. auf Shift-Routen alle 16 statt 64/128 Takte auf Gegner (+0xA94); Rückweg vom Kampf bleibt Sammelpunkt-Zustand 0x69; auf Routen hält der Trupp-Zähler +0x56 während des Gefechts an, danach läuft der Trupp den Wegpunkt wieder an. U47 (DURCH5, 4 Schwertkämpfer, 2 Feindgruppen am Weg): an → beide Gruppen besiegt, alle am Sammelpunkt, 9 Umstellungen 0x65→0x69. **Befund Gegenlauf (aus):** DE schafft denselben Aufbau auch (Haltung Angriff, Suchradius 25) – messbarer Unterschied nur in Reaktionszeit/Zustand. `o_attack_move` U48 (ROUTE2, gemischter Trupp 2 Bogen + 3 Schwert, Haltung Angriff, Route 4 Punkte, Feinde an Punkt 1): an → Index bleibt im Gefecht stehen, letzter Punkt erreicht; **aus → Vanilla bricht die Route im Gefecht ab** (Modus 0 nach 30 s, 26 Kacheln vor dem Ziel). Recherche: daten/261208_RE_Nahkampf_AttackMove.md.
- `o_outpost_control` (Stufe 1, gilt für alle Außenposten): `[Aussenposten]` VerteidigerTyp_Europa/_Arabisch/_Beduinen (Hook 0xAC02D), VerteidigerZahl 1–8 (+0x303; nativ höchstens 8 Plätze) und VerteidigerTakt (+0x2F6), WellenAbstand ohne Mindestwert 600 (Hook 0xAC51B), RekrutenTakt (Hook 0xAC8D4), WellenWachstumProzent (Hook 0xAC805, je Außenposten gezählt, Obergrenze 500). 0 = Spiel. U49 (OUT1): 3 Speerträger als Verteidiger, Wellen 26 → 197 bei 50 %, PASS. Je Außenposten im Editor einstellbar (Stufe 2) noch nicht.
