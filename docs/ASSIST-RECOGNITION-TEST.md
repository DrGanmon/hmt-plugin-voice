# Geführter Assist-Erkennungstest (vorbereitet, noch nicht am TV erprobt)

Der optionale Test vergleicht die Spracherkennung desselben Satzes vor und nach Speex-Echounterdrückung. Er ist kein dauerhafter Mikrofon- oder Assist-Dienst. Vor jedem TV-Lauf gelten AGENTS.md: aktuelle Wiedergabe erfassen, Aufnahme/Overlay und Audioübertragung konkret freigeben lassen, anschließend Wiedergabe bestätigen und temporäre TV-Dateien entfernen.

## Datenfluss

EchoProbe `--guided` behält seine 20 Sekunden und die an die Erfassung gekoppelten Hinweise (8 Sekunden still, 8 Sekunden sprechen, 4 Sekunden still). Nur wenn `HT_ASSIST_URL` ausdrücklich gesetzt ist, überträgt es nach Geräteschließung und Gruppenrücksetzung die Sprechphase als zwei PCM-Spuren (Rohmikrofon und AEC-Ausgang). Kalibrier- und Erholungsphasen sowie die separate digitale Tonreferenz werden nicht exportiert. Ohne URL bleibt der bisherige reine Kennzahlentest erhalten.

`tools/assist_test.py receive` startet einen einmaligen HTTP-Empfänger auf der angegebenen lokalen Adresse. Er akzeptiert höchstens neun Sekunden je Spur, nur vom konfigurierten TV und mit einem zufälligen URL-Schlüssel. Er endet nach einem gültigen Upload oder spätestens 120 Sekunden Wartezeit. Keine Weiterleitungen; TV-HTTP-Zeitlimit zehn Sekunden. Das ist ein Testtransport im lokalen Netz ohne Transportverschlüsselung, kein dauerhaft zu betreibender Dienst.

Der Empfänger hält PCM ausschließlich im Arbeitsspeicher und schickt beide Spuren nacheinander an den konfigurierten Home Assistant. Der Token liegt ausschließlich in `.private/secrets/homeassistant-token.txt` (Dateirechte 0600), niemals auf dem TV. Der Code prüft den eindeutig benannten lokalen Assistenten mit `stt.faster_whisper`, Sprache `de` und lokalem Konversationsagenten. Die Pipeline wird explizit von `stt` bis `stt` ausgeführt. Keine Intent-Verarbeitung, keine Gerätebefehle und keine Sprachausgabe. Die tatsächliche Lokalität des hinter Whisper konfigurierten Servers muss zur Installation passen.

Erkannter Text und Fehler liegen privat in `.private/backups/assist-recognition.json`; keine Audiodateien werden geschrieben. Auch Transkripte gehören niemals in Git. Home Assistant bzw. dessen Spracherkennungsdienst kann eigene Diagnose-/Aufbewahrungsregeln besitzen; die Implementierung löscht dort keine Historie.

## Vorbereitung und Bedienung

- `python3 tools/assist_test.py preflight` prüft nur Authentifizierung und Pipeline, ohne Audio.
- `python3 tools/assist_test.py selftest` prüft Paketgrenzen und Spuraufteilung ohne Netzwerk und Mikrofon.
- EchoProbe wie in AUDIO-AEC-GUIDED.md bauen; `--selftest` prüft DSP und Hinweisgrenzen ohne Gerätezugriff.
- Erst nach konkreter Zustimmung `receive` starten. Die zufällige Empfänger-URL steht temporär in `.private/assist-test-receiver.json`. Diese nicht öffentlich ausgeben.
- Die URL beim freigegebenen Start von `EchoProbe.dll --guided` als `HT_ASSIST_URL` setzen. Keine Home-Assistant-Zugangsdaten an den TV übertragen.
- Für den Vergleich einen bekannten Satz nur während des grünen Hinweises sprechen. Danach beide Texte privat mit diesem Satz vergleichen. Erkennungsfehler nicht allein anhand von Pegeln beurteilen.
- Keine automatische Wiederholung bei Fehlern. Vorherigen Wiedergabezustand prüfen, Mikrofonfreigabe bestätigen, eigene Testdateien und den temporären URL-Schlüssel entfernen.

## Lokale Prüfung

Build erfolgreich; DSP-/Phasengrenzentest und Paketgrenzen erfolgreich. Mit simulierten WebSocket-Ereignissen wurden reine STT-Stufenauswahl, PCM-Handlerpräfix, Endemarkierung, Textübernahme und Verbindungsschließung geprüft. Authentifizierung und Pipelinevorprüfung gegen den vorhandenen Home Assistant erfolgreich. Ein echter Audio-Erkennungslauf steht noch aus.

Protokoll: https://contributors.home-assistant.io/core/internals/assist-pipelines/

## Erster Live-Lauf und vorbereiteter Pegelvergleich

Der erste freigegebene Lauf wurde bei YouTube über ARC/eARC abgeschlossen. Der Nutzer bestätigte sichtbare, passende Sprechhinweise und unveränderte Wiedergabe. Beide PCM-Geräte wurden geschlossen und eigene Testdateien entfernt. Die rohe Erkennung wich erheblich vom Testsatz ab; nach AEC war der Satz besser wiederzuerkennen, aber weiterhin fehlerhaft. Ein einzelner Satz beweist keine zuverlässige Erkennungsrate. Private Transkripte und Statusdaten liegen ausschließlich in `.private/backups/assist-live-*/`.

Der nächste Lauf ist vorbereitet, aber noch nicht durchgeführt: Der Empfänger erzeugt aus derselben AEC-Spur zusätzlich `aec_leveled`. Eine konstante Verstärkung für die gesamte Sprechphase zielt auf RMS 2068 (ungefähr −24 dBFS), begrenzt auf Faktor 12 und Spitzenwert 26213 (ungefähr −2 dBFS). Bereits lautere Spuren werden unverändert gelassen. Nahezu stille Eingaben unter RMS 10 werden nicht angehoben. Kein dynamischer Kompressor, kein Gate und keine automatische Verstärkungsänderung innerhalb des Satzes. Der Abstand zwischen Sprache und Restgeräusch wird dadurch nicht verbessert; auch Restgeräusch wird angehoben.

Alle drei Varianten (roh, AEC, AEC mit festem Pegel) werden separat nur zur STT geschickt. Dafür ist vor dem Lauf die Zustimmung zu dieser dritten Verarbeitung einzuholen. TV-Aufnahme und Overlay bleiben unverändert. Die zusätzliche Variante entsteht auf dem Empfänger im RAM, keine erneute Aufnahme und keine zusätzliche PCM-Datei. Selbsttests prüfen Stille, beinahe stille Eingaben, Verstärkungsgrenze, Transienten/Headroom, Polarität, unveränderte laute Eingaben und Paketlänge. Der Live-Nutzen bleibt zu prüfen.

## Vorbereiteter Aktivierungswort-Test

`tools/assist_test.py preflight --wake` findet genau eine vorhandene deutsche Whisper-Pipeline mit `wake_word.openwakeword` und `okay_nabu`. Bei dieser Installation ist das „Zuhause“. Deren Konversationsagent wird nicht verwendet: der Test setzt ausdrücklich `start_stage=wake_word` und `end_stage=stt`. Kein Intent-Aufruf, keine Gerätebefehle, keine Claude-Anfrage, keine Sprachausgabe. Es wird keine Home-Assistant-Pipeline umkonfiguriert.

`receive --wake` verarbeitet nach gesonderter Zustimmung Rohmikrofon und AEC-Spur der achtsekündigen Sprechphase mit dem vorhandenen openWakeWord-Dienst. Die zusätzliche Pegelvariante entfällt, weil sie im bisherigen Vergleich keinen erkennbaren Vorteil brachte. Während des grünen Hinweises einmal deutlich sagen: „Okay Nabu, wie spät ist es?“ Es wird keine Antwort ausgegeben; der Test prüft Aktivierungswort-Ereignis und anschließenden Text. Ergebnisse sind privat unter `.private/backups/assist-wake.json` abgelegt. Erkennung zählt nur bei einem tatsächlichen `wake_word-end` mit ID `okay_nabu`, nicht anhand eines von Whisper geschriebenen Wortes.

Der Test überträgt eine begrenzte Aufnahme nach Ende der Erfassung, erprobt daher noch keine sofortige Reaktion, keinen Dauerbetrieb, keine Erkennungsrate und keine Fehlaktivierungen über längere Zeit. Er verwendet weiterhin dasselbe freizugebende TV-Overlay und schließt danach beide Audiogeräte. Im Gegensatz zu einer direkt auf dem TV laufenden Wake-Word-Engine erfolgt die Erkennung hier beim vorhandenen Home-Assistant-Dienst. Vorprüfung ohne Audio erfolgreich; lokale simulierte Protokolltests prüfen Erkennung und Nichterkennung, Binärrahmen/Endemarkierung, reines STT-Endstadium und Ablehnung unerwarteter Intent-Ereignisse. Der echte Wake-Word-Lauf steht noch aus.
