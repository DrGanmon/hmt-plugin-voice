# Vergleich der beiden Mikrofonkanäle

Auf dem vorhandenen Tizen-6-TV wurde der native Pfad `hw:2,6` mit zwei Kanälen bei 16 kHz erneut geprüft. Jede der drei Messungen wurde vor dem Start gesondert freigegeben. Die Ausgangssituation war laufendes Netflix. Der Nutzer pausierte es für Ruhe und Sprache und nahm vor der dritten Messung die ursprüngliche Wiedergabe bei üblicher Lautstärke wieder auf. Abschließend bestätigte er normales Bild und normalen Ton.

## Verfahren

Der ergänzte Diagnosemodus `AudioProbe.dll hw:2,6 --soundpath --channels` misst sechs Sekunden nach Aufnahmestart und berechnet getrennte Kanalstatistiken. Der gesamte Prozess hat ein Zehn-Sekunden-Zeitlimit. Der normale bisherige Dreisekundenmodus behält sein Acht-Sekunden-Zeitlimit. `--channels` ist nur mit dem ausdrücklich gewählten Gerätegruppenmodus zulässig. Kein Modus startet automatisch durch Autostart oder normale Projektprüfungen.

`ChannelStats.cs` berechnet je Kanal Mittelwert (DC), RMS, AC-RMS nach DC-Abzug und Spitze. Zusätzlich werden die Korrelation der ersten zwei Kanäle und die AC-RMS einer gleichgewichteten Mono-Mischung ermittelt. Etwa halbsekündige Aggregatfenster zeigen zeitliche Pegeländerungen. Es werden keine Samples gespeichert oder an den Rechner übertragen. Die Diagnose gibt ausschließlich aggregierte Zahlen aus.

Der lokale Selbsttest verwendet bekannte synthetische Signale und prüft unterschiedliche Kanalpegel, DC-Abzug, Korrelation, gegenphasige Mono-Auslöschung und den signed-16-Bit-Grenzwert. Er benötigt kein Aufnahmegerät:

```sh
dotnet AudioProbe.dll --stats-selftest
```

Auf dem TV benötigen alle Messungen erneut die ausdrückliche Freigabe gemäß AGENTS.md. Die Erfassung verwendet die bereits nachgewiesene temporäre Prozessgruppe soundpath, expliziten PCM-Start und anschließende Freigabe. Es wurden keine Audio-, System- oder Diensteinstellungen geändert.

## Ergebnisse

Die Werte sind digitale 16-Bit-Amplituden, keine kalibrierten Schalldruckpegel.

| Bedingung | Kanal 1 AC-RMS | Kanal 2 AC-RMS | Korrelation | Mono AC-RMS |
| --- | --- | --- | --- | --- |
| Netflix pausiert, Nutzer still | 15,61 | 14,95 | 0,656 | 13,90 |
| Netflix pausiert, angeleitete Sprachphase | 24,36 | 23,87 | 0,851 | 23,20 |
| Netflix läuft, Nutzer still | 34,60 | 32,50 | 0,873 | 32,46 |

Sprachphase relativ zur Ruhe: +3,87 / +4,07 dB. Fernsehton relativ zur Ruhe: +6,92 / +6,75 dB. Die gemittelte Fernsehton-Phase liegt damit rund 3 dB über der gemittelten Sprachphase. Das sind relative Unterschiede zwischen getrennten Messphasen, **keine** isoliert gemessene Sprach-Signal-Rausch- oder Echo-Unterdrückungskennzahl.

Die angeleitete Sprachphase lieferte Spitzen von 928 / 994, die Fernsehton-Phase 282 / 199. Die zeitlichen Pegel schwanken; ein Mittelwertvergleich allein beschreibt nicht die Erkennbarkeit einzelner Wörter. Beide Kanäle sind ähnlich laut und nicht digital identisch. Eine entgegengesetzte Phase, die die Mono-Mischung auslöschen würde, trat in diesen Messungen nicht auf.

Der Ruhelauf und der TV-Lauf erhielten je 95.892 Frames, der Sprachlauf 86.328 Frames innerhalb der jeweils sechssekündigen Messschleife. Das entspricht ungefähr 6,0 beziehungsweise 5,4 Sekunden PCM bei 16 kHz. Eine garantiert lückenlose dauerhafte Aufnahme ist damit noch nicht nachgewiesen; dafür sind unter anderem Zeitverhalten und Scheduling länger zu prüfen.

Der darauf aufbauende Referenzton-Test bei HDMI ARC/eARC ist in AUDIO-AEC.md dokumentiert. Ein Stereo-Referenzpfad wurde gefunden; AEC ist noch nicht aktiv.

## Schlussfolgerungen und Grenzen

- Beide Kanäle zeigen in der angeleiteten Sprachphase höhere Pegel als bei Ruhe. Kein Kanal bietet bislang einen klaren Vorteil für die Stimme gegenüber dem Fernsehton.
- Eine gleichgewichtete Mono-Mischung ist ein begründeter Ausgangspunkt für einen weiteren Erkennungstest; sie ist keine nachgewiesene Echounterdrückung.
- Mehr Verstärkung allein verbessert den relativen Abstand zwischen Stimme und Fernsehton nicht. Beide würden angehoben. Eventuelle automatische Verstärkung muss zudem auf Clipping und Rauschverstärkung geprüft werden.
- Räumliche Position der Mikrofone, exakte akustische Kanalzuordnung, Sprachverständlichkeit und Aktivierungsworterkennung bleiben offen. Die Statistik ersetzt keinen kontrollierten akustischen Nachweis beziehungsweise eine Erkennungsmessung.
- Ein weiterer sinnvoller Test wäre eine klar synchronisierte Sprach-/Aktivierungswortprüfung am üblichen Sitzplatz, getrennt mit und ohne Fernsehton. Falls Fernsehton die Erkennung beeinträchtigt, sind Audio-Referenzpfad und Echounterdrückung zu prüfen. Nicht allein wegen der Pegel eine Erkennung als unmöglich oder zuverlässig darstellen.

Der Nutzer bestätigte nach allen Tests unveränderte Netflix-Wiedergabe. Die temporären TV-Dateien wurden entfernt, ALSA meldete das Gerät anschließend als `closed`, und HyperTizen blieb unter derselben PID 5829 ohne gemeldeten Capture-/Transportfehler aktiv. Die privaten Zustimmungsnachweise, Aggregatprotokolle und Auswertung stehen unter `.private/backups/microphone-channels-*/` und werden nicht committed.
