# Private Sprach-, Audio- und Power-Schnittstellen auf Tizen 6

Diese Befunde stammen aus lesender ELF-Analyse der Dateien des eigenen TVs, aus D-Bus-Introspektion bereits laufender Dienste und aus einem separat genehmigten achtsekündigen Callback-Test. Sie gelten für das untersuchte Gerät und dessen Firmware. Die Samsung-Binärdateien werden nicht im Repository verteilt. Ihre lokalen SHA256-Werte stehen in `local/research/audio-research/binary-manifest.json`; die privaten Laufzeitprotokolle liegen unter `private/backups/private-api-analysis-*/`.

## Ergebnis

Es existiert ein Samsung-Audio-Sharing-Pfad mit zwei 16-kHz-Mikrofonkanälen. Dessen direkte SDK-Anfrage scheitert an der Sicherheitszuordnung; der alternative Farfield-Callback lieferte beim ersten Test keine Daten. Eine anschließende Untersuchung belegt eine feste App-ID-Zulassung im Farfield-Dienst. Als unabhängiger Weg wurde inzwischen der native ALSA-Pfad erfolgreich mit temporärer Prozessgruppe und explizitem PCM-Start getestet: zwei Kanäle bei 16 kHz, ohne Root oder Firmware-Patch. Details stehen in AUDIO-MICROPHONE.md. Sprachverständlichkeit, Aktivierungsworterkennung und ein dauerhafter Dienst im Standby bleiben ungetestet.

Ein späterer direkter Referenzton-Test hat einen zugänglichen Stereo-Pfad bei ARC/eARC nachgewiesen und die vorhandene Samsung-Vorverarbeitung genauer untersucht; siehe AUDIO-AEC.md.

## Audio Sharing

`/usr/apps/com.samsung.tv.audio-share/bin/audio-share` läuft als owner. Sein registrierter System-D-Bus-Name ist `org.tizen.tv.ffaudio`, Objekt `/org/tizen/tv/ffaudio`, Interface `org.tizen.tv.ffaudio.interface`. Introspektion erfolgte über den zuvor abgefragten eindeutigen Busbesitzer, sodass kein Dienst zur Untersuchung gestartet wurde.

Die Methode `Request` nimmt `(int32 pid, int32 reqId, string input)` entgegen und gibt `(int32 result, string output)` zurück. Zusätzlich gibt es das Signal `Response(string command, string output)`. Der JSON-Dispatcher kennt `hello`, `bye`, `prepare`, `unprepare`, `mic_state` und `get_fd`. Diese Namen sind keine Freigabe, sie aufzurufen: Registrierung, Vorbereitung und Descriptor-Anforderung können Zustand verändern.

Die Bibliothek `libcapi-audio-share-tv.so.0` exportiert `audio_share_create`, `audio_share_prepare`, `audio_share_read`, `audio_share_unprepare`, `audio_share_destroy`, Zustands-/Mikrofon-Callbacks und Abfragen unterstützter Sample-Spezifikationen. Daten werden über Shared Memory/Descriptor-Weitergabe und Synchronisation bereitgestellt. `audio_share_read` prüft einen vorbereiteten Zustand; die API darf nicht wie ein beliebiger Dateideskriptor behandelt werden.

Die lesbare Datei `/opt/usr/home/owner/share/.audio-share/.support_specs` beschreibt vier Konfigurationen:

| Mikrofonkanäle | Referenzkanäle | Abtastrate | sample_type |
| --- | --- | --- | --- |
| 2 | 0 | 16000 Hz | 1 |
| 0 | 8 | 48000 Hz | 1 |
| 2 | 8 | 16000 Hz | 1 |
| 0 | 2 | 48000 Hz | 1 |

Die Referenzkanäle sind ein Ansatz für Echounterdrückung; ihre genaue Signalbelegung und Synchronisation sind nicht gemessen. Im Farfield-Aufrufer wird die konfigurierte 16-Bit-Breite auf Typcode 1 abgebildet. Das Format muss an tatsächlich empfangenen Daten bestätigt werden, bevor daraus ein PCM-Decoder gebaut wird.

Der Server ermittelt die Identität des D-Bus-Absenders und ruft Cynara für `http://developer.samsung.com/privilege/audiorecorder.platform` auf. Das Manifest des Samsung-Farfield-Dienstes deklariert diese Berechtigung ebenfalls. Es genügt daher nicht, die Methodennamen oder JSON-Kommandos zu kennen.

Eine ausschließlich lesende `mic_state`-Anfrage mit tatsächlicher Prozess-ID des D-Bus-Clients wurde aus dem bestehenden SDK-Zugang durchgeführt. Ergebnis: `-1073741826` und `get information for cynara`. Das belegt ein Problem bei der Sicherheits-/Identitätszuordnung dieses Aufrufwegs. Es beweist weder eine generelle Sperre für alle eigenen Apps noch eine bereits gewährte Plattformberechtigung. Kein `hello`, `prepare`, `get_fd` oder Moduswechsel wurde für diesen direkten Pfad ausgeführt.

## Farfield-Client-API

`libfarfield-voice-api.so.0` nutzt Message Ports und den Dienst `com.samsung.tv.farfieldvoice`. Die Rekonstruktion auf ARM32 ergibt folgende ABI-Kandidaten; sie sind keine veröffentlichten SDK-Header:

```c
void *farfield_voice_init(void);
int farfield_voice_register_audio_cb(void *handle,
    void (*callback)(const void *bytes, int length, void *user), void *user);
int farfield_voice_unregister_audio_cb(void *handle);
int farfield_voice_final(void *handle);
```

Der Message-Port-Callback liest `command=audio_cb` und binäres Feld `audio`, dann ruft er den hinterlegten Audio-Callback mit Datenzeiger, Länge und Userdaten auf. Die Registrierung verwendet den lokalen Portnamen `farfield_voice_api` und sendet bei verfügbarem Remote-Port ein `~hello~`; die Abmeldung verwendet `~bye~`.

Wichtige Einschränkung: Ein Rückgabewert 0 der Registrierung ist kein belegter Ende-zu-Ende-Nachweis einer akzeptierten oder aktiven Audioübertragung. Die Bibliothek quittiert nicht alle Fehler des internen Registrierungs-/Hello-Pfads separat. Das bloße Vorhandensein eines Port- oder Funktionsnamens reicht ebenfalls nicht aus.

Der Nutzer genehmigte einen Test bei laufendem Netflix. `src/diagnostics/farfield/FarfieldProbe.cs` wurde separat gebaut, temporär gestaged und einmal ausgeführt. Ergebnis:

```text
REGISTER 0
COUNTERS callbacks=0 bytes=0 invalid=0
UNREGISTER 0
FINAL 0
FARFIELD_EXIT=0
```

Der Test zählte ausschließlich Blöcke und Längen, ohne Audiozeiger zu dereferenzieren, Ton zu speichern oder Ton zu übertragen. Er änderte keinen Energie-, Erkennungs- oder Mikrofonmodus. Die Hauptschleife läuft acht Sekunden, ein zusätzlicher Prozess-Watchdog maximal elf Sekunden. Anschließend wurden die TV-Testdateien gelöscht. Der Nutzer bestätigte unveränderte Netflix-Wiedergabe; HyperTizen lief mit derselben Prozess-ID ohne gemeldete Fehler weiter.

Beim ersten Test waren die Gründe für null Blöcke noch offen. Die nachfolgende statische Prüfung der Registrierungslogik fand eine feste Zulassung für `org.tizen.multi-assistant-service` und `com.samsung.tv.digitalbutler-app`: andere IDs werden mit „App registration failed“ abgewiesen. Dies ist eine konkrete Einschränkung unabhängig vom lokalen Rückgabecode 0. Es wurde keine Samsung-ID nachgeahmt und keine Zulassungsliste geändert. Der unabhängige ALSA-Pfad ist deshalb der aktuell besser belegte Weg. Nicht einfach eine unbekannte `set_recognition_state`-Zahl durchprobieren.

`farfield_voice_set_power_state(int)` und `farfield_voice_set_recognition_state(int)` erzeugen JSON `{"value":...}` für den Farfield-Dienst. Die Zuordnung der Zahlen darf nicht aus dem Namen geraten werden. Die hier vorliegenden Implementierungen von `farfield_voice_set_poweroff`, `farfield_voice_set_sensivity`, `farfield_voice_bypass_trigger`, `farfield_voice_cancel` und den Event-Callback-Wrappern enthalten lediglich Deprecated-Meldungen. Sie sind kein verwendbarer Ersatz für eine eigene Aktivierungswortfunktion.

Der laufende Samsung-Farfield-Dienst verwendet selbst `audio_share_*`, Audio-Vorverarbeitung und Power-Ereignisse. Seine Verfügbarkeit belegt nicht, dass ein beliebiger Client kontinuierlich Audio erhält. Die vorliegenden Protokolle haben keine zusätzliche Ursache für die fehlenden Callback-Daten geliefert.

## DBMDX und Mikrofonmodus

Die separate Bibliothek `libcapi-ffaudio-device-control-tv.so.1` enthält einen Gerätepfad `/dev/dbmdx-1` und Operationen für Modus, Modelltransfer und Trigger-Interrupt. Auf diesem TV ist kein `/dev/dbmdx*`-Gerät vorhanden. Zudem schreibt der exportierte Mikrofonmodus-Getter in dieser Implementierung lediglich den festen Wert 0 in den Ausgabepointer. Ein Erfolg dieses Getters wäre somit kein Hardware- oder Betriebsnachweis. Es wurden weder IOCTLs noch Modelltransfers oder Trigger ausgelöst.

## Private Power-APIs

Der laufende Dienst `org.tizen.system.deviced` bietet unter `/Org/Tizen/System/DeviceD/Display` das Interface `org.tizen.system.deviced.display`. Lesend bestätigte Introspektion zeigt unter anderem:

| Methode | Eingabe | Ausgabe | Wirkung |
| --- | --- | --- | --- |
| GetState | keine | string | Zustand lesen |
| GetLockCount | string Zustand | int32 | Zähler lesen |
| lockstate | string, string, string, int32 | int32 | verändert Sperren; nicht getestet |
| unlockstate | string, string | int32 | verändert Sperren; nicht getestet |
| ChangeState / changestate | string | int32 | Zustandswechsel; nicht getestet |

Die Bibliothek `libdeviced.so.1.0.3` enthält dazu `device_power_lock_state`, `device_power_unlock_state`, `device_power_get_lock_count` und Ereignisabonnements. Die Lock-Wrapper kennen `lcdon`, `lcdoff`, `standby` sowie die Bezeichner `staycurstate`, `holdkeyblock` und `sleepmargin`. Das sind konkrete Ansatzpunkte für das Verhindern oder Verzögern eines Zustandswechsels. Ihre genaue Semantik, Berechtigungen, Timeout-Einheiten, Rücknahme und tatsächlicher Stromverbrauch sind noch nicht experimentell geklärt.

Nur Getter wurden aufgerufen: `GetState` lieferte `lcdon`; die Lock-Zähler waren lcdon=0, lcdoff=1, standby=0. Diese Werte sind eine Momentaufnahme bereits vorhandener Systemzustände. Keine Sperre wurde von uns gesetzt oder gelöst.

Zusätzlich enthalten die Power-Bibliotheken Implementierungen für `setAutoSuspend`, `setResumeMode`, `blockPowerOff`, `sustainPowerExtDevice`, Panel-Mute und Picture-Off. Es wurde keine dieser Funktionen aufgerufen. Diese APIs könnten einen Betrieb mit dunklem Panel beziehungsweise verändertem Bereitschaftsverhalten ermöglichen, stellen aber keine nachgewiesene Ausführung eigener Modelle im stromsparenden Standby dar. Der zuvor gemessene normale Standby-Zyklus startete das Hauptsystem neu (siehe AUDIO-STANDBY.md).

## Reproduzierbare Offline-Analyse

`tools/inspect_native.py` (im Repository hmt-plugin-ambilight) liest ausschließlich lokale little-endian ARM32-ELFs. Benötigt werden pyelftools und capstone. Der lokal verwendete Zusatzpfad ist `local/audio-python`. Ausgaben gehören in `local/` oder `private/`.

```sh
python3 tools/inspect_native.py local/research/audio-research/libfarfield-voice-api.so.0 --include-unwind
```

Das Werkzeug zeigt Exporte/Importe, ARM-/Thumb-Disassembly und Kandidaten für PC-relative Stringadressen. PLT-Namen werden über die tatsächlichen GOT-Ziele zugeordnet, da Thumb-Veneers die Slotlänge verändern können. Versteckte Funktionsbereiche aus `.ARM.exidx` werden ausdrücklich als inferierte Thumb-Bereiche benannt. Das ist ein Analysehelfer mit begrenzter heuristischer Registerverfolgung, kein vollständiger Decompiler; Datenpools können als Instruktionen erscheinen. Kritische Signaturen sind am Aufrufer und an der Implementierung gegenzuprüfen.

Die Datei lädt oder startet keine TV-Bibliothek und verändert die Eingabedatei nicht. Jeder neue Lauf eines Diagnoseprogramms auf dem TV, jede Audiomodusänderung und jeder Power-/Standby-Test benötigt die in AGENTS.md vorgeschriebene gesonderte Zustimmung und Wiederherstellung des vorherigen Zustands.
