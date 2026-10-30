# Geführter AEC-Test mit synchronisiertem Overlay

Der Nutzer wünschte sichtbare Sprechhinweise direkt auf dem TV, damit das Timing nicht vom Chat abhängt. Dies wurde als neuer, separat freigegebener Diagnosemodus umgesetzt und bei laufendem YouTube mit ARC/eARC-Soundbar getestet. Der Nutzer bestätigte, dass alle Hinweise sichtbar waren, das Timing gut funktionierte und die Wiedergabe unverändert weiterlief.

## Ablauf

Ein einzelner Prozess startet das native EFL-/Wayland-Overlay und die Audioerfassung. Die Anzeige beginnt mit „Test wird vorbereitet“. Erst nach erfolgreichem Aufbau des Benachrichtigungsfensters startet die Erfassung.

| Aufnahmezeit | Sichtbarer Hinweis | Erwartete Nutzeraktion |
| --- | --- | --- |
| 0–8 s | BITTE STILL BLEIBEN | Fernsehton allein |
| 8–16 s | JETZT SPRECHEN, grüner Hintergrund | normal sprechen, Fernsehton läuft weiter |
| 16–20 s | JETZT WIEDER STILL SEIN | nicht mehr sprechen |
| danach | TEST BEENDET | nicht weiter sprechen |

Die Phasen werden aus der Uhr der Erfassung gesteuert, nicht durch Chatnachrichten oder einen zweiten unabhängig gestarteten Prozess. UI-Änderungen werden über Ecores Thread-Safe-Callback auf dem UI-Thread ausgeführt und quittiert. Die tatsächlichen Quittierungszeiten werden protokolliert. Wie bei jeder Anzeige gibt es zwischen Textänderung und physischer Ausgabe eine Render-/Compositor-Latenz; eine Quittierung allein beweist noch keine sichtbare Darstellung. Die Nutzerbestätigung liefert hierfür den separaten Live-Nachweis.

Das Overlay überspringt den Fokus, hat einen leeren Eingabebereich und übernimmt keine Fernbedienungstasten. Es startet oder beendet keine andere App, pausiert nicht die Wiedergabe und ändert weder Lautstärke noch Soundbar-Ausgang. Die Vorbereitung schlägt fehl, wenn das Fenster nicht erstellt oder nicht auf die vorgesehene Benachrichtigungsebene gesetzt werden kann. Verpasste Phasen und PCM-Diskontinuitäten werden als Fehler behandelt. Bei Fehler wird der Test abgebrochen; bei erreichbarer UI erscheint ein Abbruchhinweis.

Die Aufnahme läuft 20 Sekunden mit festen RAM-Grenzen für maximal 24 Sekunden Daten. Der gesamte Prozess hat ein 55-Sekunden-Zeitlimit. Nach Erfassung werden beide Geräte geschlossen und die temporäre Prozessgruppe zurückgesetzt. Erst danach erfolgt die AEC-Auswertung auf den gepufferten Werten. Nach Abschluss beziehungsweise Abbruch schließt das Overlay selbstständig. Bei Prozessende schließt der Compositor die Verbindung und entfernt das Fenster. Es wurden keine Audiodateien gespeichert oder Audiodaten exportiert; nur Kennzahlen verlassen den TV.

## Implementierung

- `GuidedPlan.cs`: Phasengrenzen und lokal ausführbare Grenzwerttests.
- `GuidedOverlay.cs`: native, transparente EFL-Anzeige mit Nachrichten zwischen Aufnahme- und UI-Thread.
- `EchoProbe.cs --guided`: begrenzte Erfassung und phasenweise Kennzahlen; `--capture` behält den bisherigen ungeführten Zwölfsekundenmodus.
- `EchoDsp.cs`: bisheriger Resampler, Verzögerungsschätzer und Speex-Echo-Canceller.

Die EFL-Signaturen basieren wie der erste Overlay-Nachweis auf dem Unlicense-Projekt samsung-tv-root; die zeitliche Kopplung und Testphasen sind Projektcode. Keine Änderungen an Produktionspaketen oder Autostart-Diensten waren erforderlich.

Die Verzögerung wird ausschließlich aus der ersten Stillphase kalibriert. Der adaptive Canceller verarbeitet den Abschnitt danach chronologisch, einschließlich der Sprechphase. Pro Phase werden eine Sekunde am Anfang und 0,75 Sekunden am Ende aus der Bewertung entfernt. Die Fenster werden auf die ursprüngliche Mikrofonzeitachse zurückgerechnet, sodass der AEC-Zeitabgleich nicht unbemerkt die Sprechgrenzen verschiebt.

## Live-Ergebnis

Die Sprech- und Stillhinweise wurden bei 8001,6 beziehungsweise 16001,6 ms quittiert. Der Prozess meldete normale Gerätefreigabe, erfolgreiche Gruppenrücksetzung und Exitcode 0.

| Phase | Bewertete Dauer | Roh-Mikrofon AC-RMS | AEC-Ausgang AC-RMS | Referenz AC-RMS | Gesamtabsenkung |
| --- | --- | --- | --- | --- | --- |
| Fernsehton, Nutzer still | 6,25 s | 226,85 | 50,74 | 2700,19 | 13,01 dB |
| Fernsehton und angeleitete Sprache | 6,25 s | 348,38 | 68,50 | 2838,57 | 14,13 dB |
| Fernsehton, danach wieder still | 2,25 s | 316,90 | 46,58 | 3058,99 | 16,65 dB |

Der Datensatz enthielt 20,09475 Sekunden Mikrofon und 20,096 Sekunden Referenz. Die nominelle Dauerabweichung betrug −1,25 ms. Der frühe Korrelations-Versatz lag bei 115,5 ms, der späte bei 131,5 ms. Diese Differenz kann unter anderem von wechselndem Inhalt beziehungsweise akustischen Pfaden abhängen; sie ist kein isolierter Clock-Drift-Nachweis. Die eigentliche nachträgliche AEC-Verarbeitung dauerte rund 694 ms, ohne Aufnahme, UI, Resampling und Verzögerungssuche.

## Einordnung

Die beiden Stillphasen bestätigen eine deutliche Pegelabsenkung des vom Mikrofon erfassten Fernsehtons. In der angeleiteten Sprachphase stiegen Roh- und Ausgangspegel. Da gleichzeitig anderer Fernsehton lief, isolieren diese Werte die Nutzerstimme nicht. Insbesondere darf die Gesamtabsenkung von 14,13 dB während dieser Phase **nicht** als erwünschte reine Echoabsenkung oder als Nachweis erhaltener Sprache interpretiert werden: auch Nutzsprache könnte teilweise betroffen sein. Ein nicht stummer Ausgang allein genügt nicht.

Die Nutzerbestätigung belegt die Bedienbarkeit der Hinweise und unveränderte Wiedergabe, nicht die Qualität des bereinigten Audios. Der Test hat weder Ton wiedergegeben noch Sprache transkribiert. Sprachverständlichkeit, Aktivierungsworterkennung und Erkennungsrate bei gleichzeitigem Fernsehton bleiben deshalb zu prüfen. Ein laufender AEC-/Assist-Dienst ist weiterhin nicht installiert.

## Wiederholen

Vor jedem Start die Regel in AGENTS.md beachten: aktuelle App/Quelle und Wiedergabezustand erfassen, Aufnahme-/Overlay-Test konkret genehmigen lassen und die Wiederherstellung vereinbaren. Frühere Freigaben gelten nicht für spätere Läufe. Zeitgesteuerte Sprachtests sollen künftig standardmäßig sichtbare, gekoppelte Hinweise verwenden; dies ersetzt keine Testfreigabe.

Das separat gebaute Diagnosepaket wird nach Zustimmung über den vorhandenen authentifizierten Stage-Endpunkt übertragen und mit `EchoProbe.dll --guided` gestartet. Standard-I/O wird wegen der längeren Laufzeit getrennt umgeleitet; die Ausgabedatei enthält ausschließlich Kennzahlen und technische Meldungen. Auf Ergebnis und Exitcode warten, Overlay- und Wiedergabeverhalten vom Nutzer bestätigen lassen und anschließend die eigenen temporären Dateien entfernen. Keine automatische Wiederholung bei Fehlern.

Der lokale `--selftest` prüft zusätzlich die exakten Phasengrenzen 0/8/16/20 Sekunden. Der Modus darf beim lokalen Test keine TV-Geräte öffnen oder ein Fenster erzeugen. Unbekannte oder kombinierte Startargumente werden vor jedem Gerätezugriff abgewiesen.

Private Zustimmungen, vollständige Kennzahlen und Vorher-/Nachher-Zustände liegen unter `.private/backups/aec-guided-*/`. Nach dem Live-Test wurden alle eigenen TV-Dateien entfernt, beide Geräte meldeten `closed`, und HyperTizen blieb unter derselben Prozess-ID 16775 ohne Capture-/Transportfehler aktiv.
