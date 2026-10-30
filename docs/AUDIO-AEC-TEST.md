# Begrenzter AEC-Nachweis auf dem TV

Die vorhandene SpeexDSP-Bibliothek wurde auf dem untersuchten Tizen-6-TV erstmals für eine eigene AEC ausgewertet. Der Test lief als gesonderter Diagnoseprozess, ohne Samsung-Konfiguration, Lautstärke, Soundbar-Ausgabe oder Produktionsdienste zu ändern. Die Ergebnisse sind kurze Machbarkeitsnachweise für die getestete YouTube-Wiedergabe über HDMI ARC/eARC, keine allgemeine Qualitätszusage.

## Testaufbau

`src/diagnostics/echo/` enthält einen eigenständigen netcoreapp3.1-Diagnoseprozess. Er verwendet:

- Mikrofon `hw:2,6`, 16 kHz, zwei Kanäle, S16_LE;
- Wiedergabereferenz `hw:0,5`, 48 kHz, zwei Kanäle, S16_LE;
- temporäre effektive Prozessgruppe soundpath mit dem vorhandenen CAP_SETGID, ohne Root;
- gefiltertes Resampling der mono gemischten Referenz von 48 auf 16 kHz durch SpeexDSP;
- Mono-Mischung der beiden Mikrofonkanäle;
- Speex-Echo-Canceller mit 160 Samples pro Block (10 ms bei 16 kHz), 8000 Samples Filterlänge (500 ms).

Mikrofon und Referenz werden nacheinander unmittelbar gestartet und gemeinsam nichtblockierend gelesen. Diskontinuitätsfehler führen zum Abbruch statt zu einer unbemerkten Reparatur der Zeitachse. Feste Arraygrenzen begrenzen den Arbeitsspeicher. Die Erfassung läuft zwölf Sekunden; danach schließen beide Geräte und die Prozessgruppe wird zurückgesetzt. Die folgenden Berechnungen erfolgen auf den gepufferten PCM-Werten ausschließlich im RAM des TV. Es wird kein Ton gespeichert, abgespielt, an den Rechner übertragen oder an einen Server gesendet.

Ein Prozess-Watchdog beendet spätestens nach 35 Sekunden. In normalem Verlauf bestätigt das Protokoll `CAPTURE_CLOSED group_restored=True` und `ECHO_EXIT=0`. Bei Prozessende schließt das Betriebssystem verbliebene eigene Deskriptoren. Es wird kein dauerhafter Gruppen-/Geräte-Rechtewechsel eingerichtet.

## Zeitabgleich und Bewertung

Für die Verzögerungsschätzung werden beide Signale gefiltert auf 2 kHz gebracht und normalisierte Korrelationen bei bis zu ±500 ms Versatz geprüft. Das frühe Kalibrierungsfenster bestimmt den festen Ausgleich, mit 20 ms kausalem Filterspielraum. Ein spätes Fenster dient als zusätzlicher Vergleich. Dies ist noch keine kontinuierliche Driftregelung.

Die AEC verarbeitet danach den erfassten Abschnitt chronologisch. Die letzten drei Sekunden bilden das Bewertungsfenster; Referenz, rohes Mikrofon und AEC-Ausgang werden im gleichen Fenster verglichen. Bei vollständig stummer Referenz wird kein akustischer Versatz behauptet und keine Verschiebung vorgenommen. Es werden nur Aggregatwerte ausgegeben. Die angegebenen RMS-Werte sind um DC bereinigte digitale Amplituden, keine kalibrierten Schalldruckpegel.

Die Audioverarbeitung erfolgt im Test **nach** der Erfassung. Die zwölfsekündige RAM-Pufferung ist keine vorgesehene Latenz einer späteren Sprachsteuerung. Eine laufende Integration braucht einen separaten Nachweis zu Pufferung, Drift, CPU, Überläufen und Ende-zu-Ende-Latenz.

## Lokaler Vorabtest mit künstlichen Signalen

Der lokale Selbsttest verwendet ausschließlich deterministisch erzeugte Zahlen, ohne Aufnahmegeräte. Ein bekanntes Echo mit 100 ms Verzögerung wird mit einem zusätzlichen unabhängigen Nutzsignal kombiniert. Auf dem Entwicklungsrechner wurden gemessen:

| Prüfung | Ergebnis |
| --- | --- |
| wiedergefundene Verzögerung | 100 ms |
| normierte Korrelation am Versatz | 0,99997 |
| Echoabsenkung nach Adaption | 21,56 dB |
| Projektion auf das zusätzliche Nutzsignal | 0,9805 |

Der Selbsttest verlangt mindestens 10 dB Echoabsenkung und eine Nutzsignalprojektion zwischen 0,8 und 1,2. Eine pauschal stumme oder skalierte Ausgabe würde damit nicht als Erfolg akzeptiert. Die Zahlen sind ein Test der Implementierung und der auf dem Rechner verfügbaren SpeexDSP-Laufzeit, keine TV-Messung und keine Sprachverständlichkeitsevaluation.

Die C-Schnittstellen wurden gegen die [SpeexDSP-Echo-Header](https://github.com/xiph/speexdsp/blob/master/include/speex/speex_echo.h) und [Resampler-Header](https://github.com/xiph/speexdsp/blob/master/include/speex/speex_resampler.h) geprüft. Die Bibliothek stammt auf dem TV aus dessen bestehender Installation; sie wird nicht im Repository verteilt.

## Live-Test 1: YouTube läuft, Nutzer still

Der Nutzer bestätigte laufendes YouTube mit Soundbar über ARC/eARC und genehmigte die zwölfsekündige RAM-Erfassung separat. YouTube lief nach seiner Bestätigung ohne Unterbrechung weiter.

| Messwert | Ergebnis |
| --- | --- |
| erfasste Mikrofon-/Referenzdauer | 12,05275 / 12,05333 s |
| Differenz dieser Dauern | −0,58 ms |
| früher / später Korrelations-Versatz | 129,5 / 132,5 ms |
| frühe / späte normierte Korrelation | −0,428 / −0,451 |
| angewandte Verschiebung | 109,5 ms |
| Mikrofon AC-RMS vor AEC | 171,91 |
| Ausgang AC-RMS nach AEC | 25,37 |
| Referenz AC-RMS | 2594,50 |
| Absenkung im letzten Dreisekundenfenster | **16,62 dB** |
| AEC-Ausgang nicht stumm | ja |
| reine AEC-Berechnungszeit für den gepufferten Abschnitt | 436 ms |

Die negative Korrelation verhindert eine adaptive Echomodellierung nicht; der Filter kann auch negative Koeffizienten bilden. Der genaue Ursprung der Polarität wurde nicht untersucht. Die Unterschiede zwischen früher und später Verzögerung können auch vom Inhalt und vom akustischen Pfad abhängen und dürfen nicht allein als Clock-Drift interpretiert werden.

Die Berechnungszeit umfasst hier den eigentlichen AEC-Blockdurchlauf, nicht Erfassung, Resampling oder Verzögerungssuche. Daraus allein folgt keine gemessene Gesamt-CPU-Last eines laufenden Dienstes.

## Live-Test 2: YouTube pausiert, angeleitete Nutzersprache

Nach erneuter Freigabe pausierte der Nutzer YouTube und sollte zwölf Sekunden normal sprechen. Die Referenz war im aufgenommenen Abschnitt vollständig null; deshalb wurde keine Verzögerung geschätzt oder angewandt. Dies ist eine separate Sprach-Gegenprobe, kein gleichzeitiger Sprecher-/Fernsehton-Test.

| Messwert | Ergebnis |
| --- | --- |
| erfasste Mikrofon-/Referenzdauer | 12,0365 / 12,05333 s |
| Differenz dieser Dauern | −16,83 ms |
| Mikrofon AC-RMS vor AEC | 26,11 |
| Ausgang AC-RMS nach AEC | 23,58 |
| Referenz AC-RMS | 0 |
| Absenkung im letzten Dreisekundenfenster | **0,88 dB** |
| gleichzeitige Roh-/Ausgangs-Wellenformkorrelation im Bewertungsfenster | 0,810 |
| AEC-Ausgang nicht stumm | ja |
| reine AEC-Berechnungszeit | 343 ms |

Der Nutzsignalpegel blieb weitgehend erhalten. Das Signal blieb jedoch nicht mathematisch unverändert; die Statistik beweist weder perfekte Klangtreue noch Sprachverständlichkeit oder Erkennungsrate. Eine unabhängige Bewertung des gesprochenen Inhalts erfolgte nicht, da keine Audioausgabe/-speicherung/-übertragung vorgesehen war.

Ein späterer, separat genehmigter Versuch mit gleichzeitigem Fernsehton und angeleiteter Sprache sowie sichtbaren Sprechhinweisen ist in AUDIO-AEC-GUIDED.md dokumentiert. Er bestätigt die zeitliche Bedienführung; aus den Mischsignal-Pegeln allein folgt weiterhin keine Sprachverständlichkeit.

## Grenzen und nächster Nachweis

- Eine deutliche Absenkung bei Fernsehton allein und geringer Pegelverlust in der separaten Sprachphase sind nachgewiesen.
- Die zweite hier dokumentierte Live-Messung beweist gleichzeitiges Sprechen bei laufendem TV nicht. Der spätere geführte Versuch erfasst diesen Fall, seine Pegelstatistik ersetzt aber keinen Erkennungs-/Verständlichkeitstest (AUDIO-AEC-GUIDED.md).
- Der Test setzt identische nominale Samplingraten und einen festen ermittelten Versatz voraus. Ein Dauerdienst muss tatsächliche Clock-Drift und Frame-Verluste behandeln; die zwölfsekündigen Messungen reichen dafür nicht aus.
- Die Referenz wurde mono gemischt. Andere Inhalte, Stereo-/Mehrkanalbelegung, HDMI-/Passthrough-/Soundbar-Modi oder geänderte Latenzen können andere Ergebnisse liefern.
- Aktivierungsworterkennung, Spracherkennung, Home-Assistant-Anbindung und Standby-Betrieb sind noch nicht integriert.
- Es wurde kein AEC-Dauerdienst oder Autostart eingerichtet. Der aktuelle Produktions-Audiopfad ist unverändert.

Nach dem zweiten Test nahm der Nutzer YouTube wieder auf und bestätigte normales Bild und normalen Ton. Alle eigenen DLL/deps/runtimeconfig- und Kennzahlen-Logdateien wurden vom TV entfernt. Beide Aufnahmegeräte meldeten `closed`; HyperTizen blieb unter derselben Prozess-ID 16775 aktiv und meldete nach wieder laufender Wiedergabe keine Capture-/Transportfehler. Die privaten Zustimmungen und vollständigen Kennzahlen stehen unter `.private/backups/aec-probe-*/` und gehören nicht in Git.

## Reproduzieren

Das Projekt wird getrennt vom Produktionspaket mit dem lokalen .NET-SDK und den vorhandenen Offline-Paketen gebaut. Der lokale Selbsttest benötigt SpeexDSP auf dem Entwicklungsrechner:

```sh
dotnet EchoProbe.dll --selftest
```

Der TV-Lauf benötigt eine **neue konkrete Freigabe** gemäß AGENTS.md, die aktuelle App/Quelle und den Wiedergabezustand sowie eine Vereinbarung zur Wiederherstellung. Dateien nur über den authentifizierten vorhandenen Staging-Endpunkt übertragen. Nach Genehmigung `EchoProbe.dll --capture` im vorhandenen SDK-Zugang starten. Aufgrund der maximal 35 Sekunden getrennt mit umgeleitetem Standard-I/O starten; der SDK-Endpunkt selbst hat ein kürzeres Zeitlimit. Die umgeleitete Datei darf ausschließlich die ausgegebenen Kennzahlen enthalten. Keine Rohsamples umleiten oder ergänzende Audio-Dumps aktivieren.

Nach Prozessende das Protokoll privat sichern, Rückgabecode und Freigabe der Geräte prüfen, Wiedergabe bestätigen lassen beziehungsweise wie vereinbart wiederherstellen und die eigenen temporären TV-Dateien entfernen. Ein erneut gestarteter Versuch benötigt erneut die Zustimmung; nicht bei unerwarteten Werten automatisch wiederholen.
