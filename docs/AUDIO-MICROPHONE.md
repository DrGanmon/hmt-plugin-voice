# Erfolgreicher nativer Mikrofonpfad auf Tizen 6

Auf dem untersuchten TV liefert ALSA-Gerät `hw:2,6` (`mic0 cap`) nach explizitem PCM-Start einen Datenstrom mit zwei Kanälen und 16 kHz. Der drei Sekunden lange Test erhielt 95.928 einzelne 16-Bit-Samples, davon 94.855 ungleich null. Die Anzahl entspricht ungefähr drei Sekunden Stereo bei 16 kHz. RMS lag bei 58,89 und die Spitze bei 713 von maximal 32.768. Es wurde nur im Speicher gemessen, kein Ton gespeichert oder übertragen.

Dies ist ein kurzer Funktionsnachweis des Datenpfads. Sprachverständlichkeit, akustische Herkunft/Zuordnung der beiden Kanäle, Empfindlichkeit, Echounterdrückung bei Fernsehton, Dauerlast und Aktivierungsworterkennung wurden damit noch nicht geprüft. Die Gerätebezeichnung allein ersetzt keinen kontrollierten akustischen Vergleich.

## Warum der SDK-Zugriff zunächst scheiterte

Der SDK-Benutzer UID/GID 901 hat keinen normalen Gruppenzugriff auf `/dev/snd/pcmC2D6c`, das root:soundpath gehört. Die vorhandene `/usr/bin/dotnet`-Laufzeit besitzt jedoch unter anderem CAP_SETGID; im gestarteten Diagnoseprozess wurde diese Fähigkeit als effektiv bestätigt.

Der Test liest die GID der Gruppe `soundpath` aus `/etc/group` (auf diesem Gerät 6822), setzt ausschließlich seine eigene effektive Prozessgruppe dorthin, öffnet das Mikrofon und setzt die Gruppe im `finally`-Block auf den vorherigen Wert zurück. Es wird keine Benutzer-/Gruppendatei geändert und kein Geräteknoten umberechtigt. UID bleibt SDK; kein Root-Agent, Root-Shell, Neustart oder Firmware-Patch ist nötig. Dieser Befund gilt nur für die tatsächlich geprüfte Runtime-/Firmware-Konfiguration.

## Warum der erste Versuch nach dem Rechtewechsel noch null Samples lieferte

Der erste Test konnte das Gerät bereits öffnen und auf zwei Kanäle mit 16 kHz einstellen, startete den PCM-Stream aber nicht ausdrücklich. Ein anschließender, separat genehmigter Test maß:

```text
BUFFER frames=8192 period=1024
START_THRESHOLD 8192
STATE_BEFORE_START 2
PCM_START 0 Success
STATE_AFTER_START 3
STATE_FINAL 3 AGAIN 294
METER samples=95928 nonzero=94855 rms=58.89 peak=713 rate=16000 channels=2
RESTORE_EGID 0 effective=901
AUDIO_EXIT=0
```

State 2 ist PREPARED, State 3 RUNNING. Der erste Reader verlangte nur 480 Frames pro Leseaufruf; das lag unter der Startschwelle von 8192 Frames. Bei Capture ist der automatische Start an diese Anforderung gebunden. `snd_pcm_start` löst den Start ausdrücklich aus. Die Nullmessung des ersten Versuchs war deshalb kein Beleg für einen fehlenden Mikrofon-Signalweg. Siehe [ALSA-Zustände und Startschwelle](https://www.alsa-project.org/alsa-doc/alsa-lib/pcm.html).

Ein Kanal wurde vom Gerät abgelehnt; zwei Kanäle wurden akzeptiert. Der Test verwendete S16_LE und interleavte Samples, ohne ALSA-Resampling.

## Abgrenzung zum Farfield-/Audio-Sharing-Weg

Der Samsung-Farfield-Dienst enthält eine feste Client-App-ID-Zulassung. Die analysierte RegisterApp-Logik akzeptiert nur `org.tizen.multi-assistant-service` und `com.samsung.tv.digitalbutler-app`; andere IDs führen zum Fehlerpfad „App registration failed“. Ein lokales `REGISTER 0` der Client-Bibliothek bestätigt daher nicht die Zulassung durch den Dienst. Eine normale neue App mit eigener ID löst dieses Problem allein nicht. Die Samsung-App-IDs wurden nicht nachgeahmt und der Dienst wurde nicht geändert.

Der direkte Audio-Sharing-D-Bus-Pfad prüft seinerseits die Senderidentität/Cynara-Berechtigung. Auch dieser Pfad wurde nicht durch das Erraten einer ID oder durch Änderungen an Cynara freigeschaltet. Der erfolgreiche ALSA-Test verwendet eine unabhängige, bereits vorhandene Prozessberechtigung der TV-Runtime.

## Reproduzieren

Quellcode: `src/diagnostics/audio/AudioProbe.cs`, Target netcoreapp3.1. Der Meter öffnet nur die zwei ausdrücklich erlaubten Diagnose-Geräte. `--soundpath` ist ausschließlich zusammen mit `hw:2,6` zulässig. Ohne effektives CAP_SETGID endet dieser Modus, statt Rechte zu erzwingen. Die Gruppe wird anhand ihres Namens ermittelt, nicht allein durch eine hartcodierte GID.

**Vor jedem Lauf erneut AGENTS.md beachten:** vorherige App/Quelle und Wiedergabezustand erfassen, ausdrückliche Zustimmung zum Test und zu möglichen Unterbrechungen einholen. Frühere Freigaben gelten nicht automatisch für Wiederholungen. Nicht im Hintergrund automatisch testen.

Nach separatem lokalem Build und genehmigtem Staging lautet der Aufruf auf dem TV:

```sh
/usr/bin/dotnet /home/owner/share/tmp/sdk_tools/AudioProbe.dll hw:2,6 --soundpath
```

Der Standardmodus läuft höchstens drei Sekunden in der eigentlichen Messschleife; ein Watchdog beendet den gesamten Prozess nach acht Sekunden. Der separat freizugebende Modus `--channels` misst sechs Sekunden und hat ein Zehn-Sekunden-Zeitlimit (siehe AUDIO-CHANNELS.md). Es werden nur Datenmenge, Nichtnull-Anteil, RMS, Spitze und PCM-Zustände ausgegeben. Bei normalem Ende werden Gerät und effektive Gruppe freigegeben. Bei Watchdog-Abbruch beendet das Betriebssystem den gesamten Prozess; kein Gruppenwechsel in anderen Prozessen bleibt zurück.

Nach jedem genehmigten Lauf Wiedergabe bestätigen lassen, Gerät als `closed` prüfen und eigene temporäre DLL/deps/runtimeconfig-Dateien wieder entfernen. Beim erfolgreichen Test bestätigte der Nutzer laufendes Netflix mit normalem Bild und Ton. HyperTizen blieb unter derselben PID 5829 aktiv und meldete keine Capture-/Transportfehler. Die privaten Ergebnisse liegen unter `.private/backups/voice-client-identity-*/` und gehören nicht ins Git.

## Nächster sinnvoller Nachweis

Ein erster Vergleich von Ruhe, angeleiteter Sprachphase und Fernsehton wurde inzwischen durchgeführt; siehe AUDIO-CHANNELS.md. Beide Kanäle reagieren ähnlich, und im kurzen Vergleich war der Fernsehton stärker als die Sprachphase. Sprachverständlichkeit und Erkennung bleiben offen.

Ein kontrollierter Pegelvergleich mit einem Geräusch nahe am TV und definiertem Fernsehton sollte zuerst die Kanalzuordnung und akustische Herkunft bestätigen. Danach lassen sich Kanalwahl, Mono-Konvertierung und Lautstärke beurteilen, bevor ein Wake-Word-Modell integriert wird. Jeder weitere Live-Test benötigt erneut die Zustimmung. Der erfolgreiche Aufnahmeweg löst den separat gemessenen Neustart des Hauptsystems im normalen Standby nicht.
