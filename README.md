# Strompreis-Radar

Windows-Dashboard für dynamische Stromtarife (etwa Rabot Energy, Tibber, Octopus): Day-Ahead-Börsenpreise DE-LU in Viertelstunden, Prognose für die nächsten Tage und geschätzter Endpreis je kWh. Bei Neuigkeiten kommt das Fenster dezent nach vorne, ohne den Fokus zu übernehmen.

![Vorschau](docs/vorschau.png)

## Installation

Keine Installation nötig. Voraussetzung ist das .NET Framework 4.8, das in Windows 10 und 11 enthalten ist.

- **Fertige exe:** unter [Releases](../../releases) herunterladen, in einen eigenen Ordner legen und starten.
- **Selbst bauen:** Repository herunterladen und `build.cmd` ausführen. Das Skript nutzt den C#-Compiler, den Windows mit dem .NET Framework mitbringt, und erzeugt `StrompreisRadar.exe`.

Beim ersten Start in den Einstellungen den Aufschlag je kWh aus dem eigenen Stromvertrag eintragen (siehe unten).

## Funktionen

- **Jetzt:** Preis der laufenden Viertelstunde mit Einordnung (günstig/mittel/teuer relativ zu heute und morgen), Preis in einer Stunde, tiefster Wert des restlichen Tages.
- **Kacheln:** günstigstes Zeitfenster der nächsten 24 Stunden (Länge einstellbar), Tagesmittel mit Spanne für heute, morgen und übermorgen, gemessene Prognosegüte.
- **Diagramm:** 2, 4 oder 7 Tage. Volle Balken sind veröffentlichte Börsenergebnisse, schraffierte Balken Prognose. Maus über einen Balken zeigt Details.
- **Umschalter Endpreis/Börse:** geschätzter Endpreis brutto oder reiner Börsenpreis netto.
- **Taskleisten- und Infobereich-Symbol:** zeigt den aktuellen Preis als Zahl in Ampelfarbe; ein Punkt markiert ungelesene Neuigkeiten.

## Dezent nach vorne kommen

Anlässe (einzeln abschaltbar):

1. Day-Ahead-Preise für morgen sind veröffentlicht (meist gegen 13 Uhr), mit Tagesmittel, Spanne, günstigstem Fenster und Abweichung der vorherigen Prognose.
2. Das günstigste Fenster beginnt in Kürze.
3. Der Endpreis fällt unter die eingestellte Günstig-Schwelle.
4. Negative Börsenpreise heute oder morgen.
5. Die Prognose für einen der nächsten vier Tage verschiebt sich im Tagesmittel deutlich.

Das Fenster blendet sich ein und legt sich über andere Fenster, ohne Fokus, Ton oder Blinken. In der Ruhezeit (Standard 22–7 Uhr) sowie bei Vollbild, Präsentation oder gesperrtem Bildschirm wird die Meldung nachgeholt, solange sie aktuell ist. Test über Rechtsklick auf das Infobereich-Symbol → „Dezentes Auftauchen testen".

## Endpreis einstellen

Endpreis = Börsenpreis × (1 + MwSt.) + Aufschlag (Aufschlag brutto) bzw. (Börsenpreis + Aufschlag) × (1 + MwSt.) (Aufschlag netto).

Der Aufschlag umfasst alle festen Bestandteile je kWh: Netzentgelt, Stromsteuer, Umlagen, Konzessionsabgabe und den Anteil des Anbieters. Grundgebühr und Messstellenbetrieb gehören nicht hinein.

Beispiel: Zeigt die Anbieter-App 43 ct brutto bei 21 ct Börsenpreis netto, ist der Aufschlag 43 − 21 × 1,19 ≈ 18,0 ct brutto. Die Mehrwertsteuer auf den Börsenpreis rechnet die App selbst.

Nicht abgebildet sind zeitvariable Netzentgelte nach § 14a EnWG (Modul 3).

## Datenquellen

| Baustein | Quelle | Abruf |
|---|---|---|
| Börsenergebnisse | [Energy-Charts API](https://api.energy-charts.info/) (Fraunhofer ISE), Daten Bundesnetzagentur / SMARD.de, CC BY 4.0 | alle 15 min; zwischen 12:40 und 18 Uhr alle 3 min, bis die Preise für morgen da sind |
| Prognose | [EpexPredictor](https://github.com/b3nn0/EpexPredictor) (LightGBM-Modell, Wetterdaten Open-Meteo), freier Dienst ohne Gewähr, faire Nutzung | stündlich |

Fällt die Prognose aus, zeigt die App weiter die Börsenergebnisse. Die Kachel „Prognosegüte" vergleicht die letzte Prognose vor jeder Veröffentlichung mit dem tatsächlichen Ergebnis.

## Dateien und Daten

- `src/` – Quellcode (C# 5, Windows Forms, keine externen Bibliotheken)
- `build.cmd` – baut `StrompreisRadar.exe` mit dem in Windows enthaltenen Compiler
- `Daten/` – entsteht beim Start neben der exe: `einstellungen.ini`, `zustand.json` (Preise, Neuigkeiten, Prognosegüte), `protokoll.txt`

Mit `--minimized` startet die App unsichtbar im Infobereich (so trägt sie auch der Autostart aus den Einstellungen ein).

## Lizenz

MIT, siehe [LICENSE](LICENSE). Keine Gewähr für die Richtigkeit der Preise und Prognosen.
