# Mikrofon und Standby: Diagnose

**Aktualisierung:** Der hier zuerst gescheiterte direkte Mikrofonzugriff wurde anschließend mit temporärer `soundpath`-Prozessgruppe und explizitem ALSA-Start erfolgreich getestet. Siehe AUDIO-MICROPHONE.md. Die nachfolgenden Erstbefunde und der Standby-Neustart bleiben als Diagnosehistorie erhalten.

Diagnose auf dem vorhandenen Tizen-6-TV, SDK-Benutzer UID 901. Vor dem Test bestätigte der Nutzer laufende Netflix-Wiedergabe und erlaubte einen begrenzten Pegeltest ohne Tondatei. Ein Standby-Test wurde separat freigegeben; vorangehende App und die Einschränkung bei der Filmpositions-Wiederherstellung wurden ausdrücklich geklärt. Diese Freigaben gelten nicht automatisch für spätere Testläufe; immer AGENTS.md beachten.

## Audio-Geräte und erster Pegeltest

ALSA meldet unter anderem `hw:2,6` als `mic0 cap` und `hw:2,12` als `mic1 cap`. Der erste Geräteknoten gehört root:soundpath, während der SDK-Benutzer audio, video und display, aber nicht soundpath als Gruppen hat. Ein Öffnungsversuch ergab für mic0 -13 (Permission denied), für mic1 -22 (Invalid argument). Beide scheiterten bereits vor der Parametrierung. Es wurden keine Mikrofonsamples gelesen, gespeichert oder übertragen. Ein Name im ALSA-Inventar belegt weder ein angeschlossenes Mikrofon noch einen nutzbaren Audiopfad.

PulseAudio bietet nur `tizenaudio-sink.monitor`, `sink_null.monitor` und `source_null`; diese sind kein belegter Mikrofoneingang. Die vorhandene PulseAudio-Gerätezuordnung beschreibt nur Lautsprecherausgabe. Kein Ausgabemonitor wurde als Mikrofon verwendet.

`src/diagnostics/audio/AudioProbe.cs` ist ein begrenzter reiner Pegeltest über libasound. Er akzeptiert nur die beiden genannten Geräte, liest bei erfolgreichem Öffnen höchstens drei Sekunden und berechnet nur Samplezahl, Nichtnull-Anzahl, RMS und Spitze. Ein zusätzlicher Hintergrundthread beendet den Prozess nach acht Sekunden. Ein erneuter Lauf benötigt eine neue Zustimmung. Die Diagnose wird separat gebaut und gestaged, nicht in die Produktions-App integriert.

## Private Schnittstellen als weiterer Ansatz

Auf dem TV sind die Samsung-Bibliotheken `libfarfield-voice-api`, `libondevice-voice-api` und `libcapi-ffaudio-device-control-tv` vorhanden. Lesende ELF-Analyse zeigt unter anderem die Exportnamen `farfield_voice_register_audio_cb`, `farfield_voice_unregister_audio_cb`, `farfield_voice_set_power_state`, `ondevice_enable_engine` und einen Getter/Setter für den Mikrofonmodus. Die Farfield-Bibliothek verwendet Message Ports mit Bezug auf `com.samsung.tv.farfieldvoice`.

Es wurden keine dieser Funktionen aufgerufen, keine Sprachdienste gestoppt und keine Mikrofonmodi geändert. Exportnamen sind kein Funktionsnachweis. Vor einem Test müssen Funktionssignaturen, Callback-Format, Rechte und die Bedeutung der Modi geklärt werden. Selbst empfangene Daten könnten erst nach dem Samsung-Aktivierungswort bereitstehen; eine kontinuierliche Aufnahme darf nicht vorausgesetzt werden. Die Binärdateien und Analyseausgaben bleiben ausschließlich lokal unter `local/research/audio-research/`.

## Standby-Prüfung

Nach separater Freigabe schaltete der Nutzer den TV mit kurzem Power-Tastendruck aus. Die TV-API meldete zunächst `standby`, etwa sechs Sekunden später waren sowohl TV-HTTP-API als auch Helper-Health-Endpunkt nicht mehr erreichbar. Dieser Befund beweist keine vollständige Abschaltung aller Prozessoren und auch nicht die Abschaltung einer speziellen Sprachhardware. Er zeigt nur, dass die getesteten regulären Netzwerkdienste nach diesem Übergang nicht erreichbar bleiben.

Für den Aufweckversuch wird nach 30 Sekunden ein Wake-on-LAN-Paket an die vorher ermittelte lokale TV-MAC gesendet. MAC, Zeitreihe und vollständige Geräteantworten bleiben privat unter `private/backups/audio-preflight-*/`. Nach Wiedererreichbarkeit sind Uptime, Helper- und Capture-Zustand zu vergleichen und Netflix bei Bedarf im vorher vereinbarten Rahmen wiederherzustellen. Kein Fernbedienungs-/Power-Toggle auf einen unbekannten Zustand senden.

Eine Nutzung bei dunklem Panel und eine Nutzung im echten Standby sind weiterhin getrennte Fragen. Ein eigener Wake-Word-Dienst ist mit dieser Diagnose noch nicht nachgewiesen. Als Nächstes ist der native kontinuierliche Mikrofonpfad zu klären, bevor Modelle portiert oder Systemeinstellungen verändert werden.

## Ergebnis des Aufweckens und Wiederherstellung

Wake-on-LAN machte die TV-API wieder erreichbar, sie meldete jedoch weiterhin Standby; ein sichtbares Einschalten wurde dadurch nicht bestätigt. Der Nutzer schaltete mit der Fernbedienung ein. Netflix war nicht mehr geöffnet. Der direkte HTTP-App-Start wurde abgewiesen, und der Helper war zunächst noch nicht verfügbar. Der Nutzer stellte Netflix und anschließend die vorherige laufende Wiedergabe wieder her und bestätigte normales Bild und Ton. Der Helper kehrte nach dem Start automatisch zurück.

Die Kernel-Uptime vor und nach dem Zyklus belegt einen Neustart des Hauptsystems. Ein eigener normaler Userspace-Prozess kann diesen getesteten Zyklus daher nicht durchgehend weiterlaufen. Das beweist nicht, dass jede mögliche Bereitschaftskonfiguration dieses TVs identisch arbeitet; spezielle Sprach-/Standby-Hardware wurde nicht untersucht. Die temporären Meter-DLL-/Konfigurationsdateien wurden wieder entfernt.

Stand nach diesem ersten Diagnoselauf (durch AUDIO-MICROPHONE.md beim Mikrofonzugriff inzwischen ergänzt): Ein kontinuierlicher Mikrofonstream war noch nicht nachgewiesen; ein dauerhafter eigener Wake-Word-Dienst im getesteten Standby ist nicht gegeben. Der konkrete weitere Ansatz ist die lesende Analyse des Farfield-Message-Port-Protokolls und der Audio-Callback-Signaturen. Ein weiterer Test dieser Schnittstellen oder ein anderer Bereitschaftsmodus benötigt erneut die passende ausdrückliche Freigabe. Es wurde keine dauerhafte Änderung an TV-Power-, Audio- oder Sprachkonfiguration vorgenommen.
