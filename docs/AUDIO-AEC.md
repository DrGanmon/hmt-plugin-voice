# AEC und Referenzton bei HDMI ARC/eARC

## Ergebnis

Ein unabhängiger Referenztonpfad ist auf dem untersuchten TV nachgewiesen. `hw:0,5` liefert bei Netflix-Wiedergabe Stereo-PCM mit 48 kHz. Bei pausiertem Netflix lieferte derselbe Pfad ausschließlich Nullen, obwohl der Nutzer für den angeleiteten Vergleich sprechen sollte. Das passt zu einer digitalen Wiedergabereferenz und unterscheidet diesen Eingang vom bereits geprüften Raum-Mikrofon `hw:2,6` (Stereo, 16 kHz).

Der Nutzer hört über eine Soundbar beziehungsweise einen Receiver an HDMI ARC/eARC. Ein späterer, separat genehmigter SpeexDSP-Test hat inzwischen 16,62 dB Absenkung im Fernsehton-Abschnitt und 0,88 dB Pegelverlust in einer getrennten Sprachphase ergeben; siehe AUDIO-AEC-TEST.md. Es ist weiterhin kein AEC-Dauerdienst aktiv. Ein separater Aufnahmeprozess, der die Referenz kennt, ist für sich allein kein Echo-Canceller. Der getestete Wiedergabefall darf nicht pauschal auf alle Quellen, Audioformate, Passthrough-Modi und Ausgangseinstellungen übertragen werden.

## Native Samsung-Vorverarbeitung

Der Samsung-Farfield-Dienst lädt `libVPP.so` und verwendet `VPP_DSPC_2021_TV.json`. Die lesend kopierte Konfiguration beschreibt:

| Feld | Vorhandener Wert |
| --- | --- |
| Mikrofone | 2 |
| Referenzen | 6 |
| Ausgänge | 8 |
| Abtastrate | 16000 Hz |
| Blockgröße | 640 Samples |
| gewünschte Latenz | 640 Samples |

640 Samples bei 16 kHz entsprechen 40 ms; daraus folgt noch keine gemessene Ende-zu-Ende-Latenz. Welche Bedeutung jeder der acht Ausgänge und der sechs Referenzkanäle hat, ist nicht vollständig geklärt.

Die Bibliothek enthält tatsächlich AEC-Bausteine, unter anderem Kalman-AEC-Module, Synchronisations- und AEC-Leistungsschätzung. Der Farfield-Aufrufer löst die C-Exporte `voice_pre_process_init`, `voice_pre_process_fini`, `voice_pre_process_process_16bits`, `voice_pre_process_get_version`, `voice_pre_process_read_value` und `voice_pre_process_write_value` auf.

In der JSON-Konfiguration stehen unter anderem getrennte WUW-/ASR-Verstärkungen und weitere Rausch-/Nachverarbeitungsparameter. Es wurde nichts daran geändert. Einzelne Namen und Werte, insbesondere `enable_res`, sind ohne geklärte Semantik kein Nachweis, dass die gesamte AEC ein- oder ausgeschaltet ist. Das interne Audio-Weaver-Design ist eine separate gerätespezifische AWB-Datei. Eine Wiederverwendung muss Signaturen, Eingangsbelegung, Callback-Format, Ausgabeformat und Nebenwirkungen zuerst klären; unbekannte Parameter nicht durchprobieren.

Die unveränderten Samsung-Dateien liegen ausschließlich privat/lokal unter `local/research/audio-research/`. SHA256 und Dateigrößen stehen in `binary-manifest.json`. Keine Samsung-Binärdatei, kein internes Design und keine vollständige Originalkonfiguration wird im Repository verteilt.

## Aufnahmegeräte und Live-Vergleich

Die Offline-Analyse der statischen Gerätekonfiguration des Samsung-Audio-Sharing-Dienstes lieferte unter anderem diese Kandidaten. Die Rate-/Kanalzuordnung wurde anschließend durch erfolgreiches Parametrieren im Test bestätigt:

| Gerät | Rate | Kanäle | Ergebnis bei Netflix / ARC-eARC |
| --- | --- | --- | --- |
| `hw:2,5` / amp cap | 48000 Hz | 8 | laufender Stream, aber nur Nullen |
| `hw:0,5` / pcm dump0 | 48000 Hz | 2 | deutliches Signal bei Wiedergabe |
| `hw:0,5` bei pausiertem Netflix | 48000 Hz | 2 | ausschließlich Nullen |

Der Achtkanal-Test las 287.600 Frames ohne einen Nichtnull-Sample. Das kann zu einem bei externer Tonausgabe inaktiven internen Verstärkerpfad passen; die Ursache wurde nicht experimentell bewiesen. Der Nullbefund bedeutet nicht, dass kein anderer Referenzton verfügbar ist.

Der Stereo-Test bei Wiedergabe las 287.744 Frames; die AC-RMS-Werte waren 1184,34 und 1182,43, die Spitzen 11744 und 11807. Im gesondert freigegebenen Pause-/Sprachvergleich las er erneut 287.744 Frames, diesmal mit exakt null in beiden Kanälen. Die Werte sind digitale Amplituden, keine Schalldruckmessung. Es wurden keine Samples gespeichert oder übertragen.

Jeder dieser drei sechssekündigen Tests wurde einzeln vom Nutzer genehmigt. Nur Aufnahmegeräte wurden geöffnet, keine Wiedergabegeräte. Kein Mischer, keine Lautstärke, kein Audioausgang und keine Samsung-Sprachkonfiguration wurden verändert. Ein versuchtes reines Auflisten der ALSA-Mischer wurde mit „Operation not permitted“ abgewiesen; es erfolgte kein Schreibzugriff oder Rechteänderungsversuch am Mischer.

Nach dem Vergleich nahm der Nutzer Netflix wieder auf und bestätigte normales Bild und normalen Ton. Alle temporären Testdateien wurden entfernt; die getesteten PCM-Geräte meldeten `closed`. HyperTizen blieb unter derselben PID 5829 ohne Capture-/Transportfehler aktiv. Private Zustimmungen und vollständige Aggregatprotokolle liegen unter `private/backups/aec-analysis-*/`.

## Bereits vorhandene alternative AEC-Engine

Auf dem TV ist `libspeexdsp.so.1` vorhanden. Die lesende Symbolprüfung bestätigte unter anderem:

- `speex_echo_state_init`, `speex_echo_state_init_mc`, `speex_echo_cancellation`, `speex_echo_ctl`, `speex_echo_state_destroy`;
- `speex_resampler_init`, `speex_resampler_process_int` und interleavte Resampler-Funktionen.

In der ursprünglichen Bestandsaufnahme wurde die Bibliothek nicht für AEC aufgerufen; der anschließende begrenzte Live-Test ist in AUDIO-AEC-TEST.md dokumentiert. Die Symbole belegen eine verfügbare Implementierung, nicht ihre gemessene Wirksamkeit auf diesem TV. Eine eigene Implementierung könnte den bereits zugänglichen zweikanaligen Referenzton nutzen und wäre weniger an Samsungs sechskanalige interne Referenzbelegung gebunden.

## Anforderungen vor einer dauerhaften Integration

Ein erster zeitlich abgeglichener RAM-Test wurde inzwischen durchgeführt (AUDIO-AEC-TEST.md). Laufender Betrieb, gleichzeitige Nutzersprache mit TV-Ton und Erkennungsqualität bleiben offen. Die folgenden Punkte gelten weiterhin für eine Integration:

Zuerst sind Mikrofon und Referenz gleichzeitig mit bekannten Zeitbeziehungen zu erfassen und die Verzögerung beziehungsweise Clock-Drift zu bestimmen. Mikrofon läuft hier mit 16 kHz, Referenz mit 48 kHz: Resampling muss gefiltert und zustandsbehaftet erfolgen. Einfach Samples zu subtrahieren oder jeden dritten Referenzwert zu nehmen ist kein nachgewiesener Echo-Canceller.

Danach lässt sich eine ausschließlich im Speicher arbeitende AEC in einem begrenzten Testprozess prüfen: Fernsehton allein muss am Ausgang schwächer werden, während zusätzliche Nutzersprache möglichst erhalten bleibt. Erforderlich sind getrennte Referenz-/Mikrofon-/Ausgangspegel, Verhalten bei gleichzeitiger Sprache, Laufzeit/CPU und Fehlersignale. Eine bloß leise oder stumme Ausgabe zählt nicht als erfolgreiche AEC. Auch Verstärkung allein verbessert den relativen Sprachabstand nicht.

Vor jedem Testprogramm, neuen Aufnahme-Test oder Wiedergabe-/Audiozustandswechsel erneut die Zustimmung gemäß AGENTS.md einholen. Die drei hier dokumentierten Freigaben gelten nicht für eine spätere AEC-Ausführung oder dauerhafte Aufnahme. Kein Dauerdienst oder Autostart wurde hinzugefügt.

## Diagnosemodus

`AudioProbe` akzeptiert Referenzgeräte ausschließlich mit ausdrücklichem Modus:

```sh
/usr/bin/dotnet /home/owner/share/tmp/sdk_tools/AudioProbe.dll hw:2,5 --reference
/usr/bin/dotnet /home/owner/share/tmp/sdk_tools/AudioProbe.dll hw:0,5 --reference
```

Dies sind manuell freizugebende Aufrufe, keine automatisch auszuführende Einrichtung. Der jeweilige Stream wird fest auf 48 kHz und 8 beziehungsweise 2 Kanäle eingestellt. Die Messschleife läuft sechs Sekunden, der Prozess-Watchdog zehn Sekunden. Die Statistik unterstützt nun acht Kanäle; der lokale Selbsttest prüft deren Reihenfolge zusätzlich zu den bisherigen DC-/Phasenprüfungen. Unbekannte Geräte und unpassende Moduskombinationen werden vor dem Öffnen abgewiesen.

`tools/inspect_native.py --function-regex PATTERN` begrenzt bei der Offline-Analyse großer Bibliotheken die ausgegebenen Funktionen. Die bisherigen Grenzen der heuristischen ARM-/Thumb-Analyse gelten weiterhin.
