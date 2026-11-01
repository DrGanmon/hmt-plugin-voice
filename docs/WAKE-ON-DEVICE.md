# openWakeWord direkt auf dem TV: Kompatibilitätsprüfung

Stand: 31.10.2026. Die Abschnitte unten sind chronologisch; diese Zusammenfassung gibt den aktuellen Stand wieder.

**Nachgewiesen auf dem TV (nur synthetische Eingaben, kein Mikrofon):**

- Eigene TensorFlow-Lite-2.15-C-Laufzeit (ARMv7 softfp) lädt im regulären App-Kontext des separaten Testpakets `org.example.htwake` (installiert über `vd_appinstall`, unsichtbar, ohne Autostart).
- Die vollständige openWakeWord-Kette (Mel → Embedding → Okay Nabu) in C# (`WakeEngine`) rechnet auf dem Rechner wie die unveränderte openWakeWord-0.6.0-Referenz und auf dem TV wie auf dem Rechner (Scores bis 2·10⁻⁹ gleich).
- Mit XNNPACK (Embedding und Klassifikator): 13,5 ms Median, 16,7 ms p95 pro 80-ms-Block, 0,16 CPU-Kerne. Ohne XNNPACK: 43 ms, 0,49 Kerne. HyperTizen-Aufnahme und YouTube blieben während der Messläufe unbeeinträchtigt.
- Die frühere Installationsablehnung `-22` lag am Installationsweg (`pkgcmd` im SDK-Benutzerkontext), nicht an Signatur, Bibliothek oder Modellen.

- **Antwortausgabe (31.10.):** Piper-Antwort aus Home Assistant über die TV-Audioausgabe abgespielt; laufende App (YouTube) währenddessen per Sound-Manager-Ducking hörbar abgesenkt und danach wiederhergestellt (vom Nutzer bestätigt).
- **Live-Erkennung auf dem TV (31.10.):** Aufnahme, Speex-AEC je 10 ms und Wake-Word-Erkennung je 80 ms laufen gleichzeitig (zwei Prozesse, Spur nur temporär auf dem TV). Live-Läufe: 6 von 6 mit Trefferanzeige im Overlay (vom Nutzer gesehen); im ersten Lauf 4× gesprochen, 3 Treffer (0,87/0,89/0,90, max. 0,97) in der Sprechphase, kein Fehlalarm, höchstens 0,05 s hinter Echtzeit, 21 ms je Block.
- **Testserie mit echter Stimme auf dem TV (31.10.):** 3 von 3 Sprechversuchen erkannt (Score 0,93/0,96/0,97 auf der echo-unterdrückten Spur), 0 Fehlalarme (Lauf ohne Sprache max. 0,0011; in allen TV-only-Phasen kein Score über 0,05). Ohne Echo-Unterdrückung nur 0,20/0,63/0,13.
- **Erster Treffer mit echter Stimme auf dem TV (31.10.):** geführter Mikrofontest bei laufendem YouTube; Echo-Unterdrückung und Wake-Word-Kette liefen auf dem TV, nur Scores verließen ihn. Echo-unterdrückte Spur: Score 0,93 in der Sprechphase („Okay Nabu, wie spät ist es?“), Rohspur: 0,20. In den Phasen nur mit TV-Ton kein Score über 0,05.

**Nicht nachgewiesen:** Erkennungs- und Fehlalarmrate über viele Versuche und lange Laufzeiten, Trefferanzeige im Overlay, Dauerbetrieb, Autostart, Standby, Weiterleitung an Home Assistant nach einem Treffer. Die früheren Home-Assistant-Pipelineversuche sind kein Nachweis für die lokale Erkennung; Home Assistant ist an der Erkennung nicht beteiligt.

**Nächste Schritte:** Wiederholte geführte Tests (Treffer- und Fehlalarmrate, verschiedene Abstände und Lautstärken); dann Streaming-Betrieb (Mikrofon und Referenz blockweise, Speex-AEC je 10 ms, Erkennung je 80 ms) mit Trefferanzeige im Overlay; erst danach nach einem Treffer ein begrenztes Sprachfenster an Home Assistant.

## Werkzeuge im Überblick

| Werkzeug | Zweck | TV-Zugriff |
| --- | --- | --- |
| `tools/prepare_wake_toolchain.py`, `tools/build_wake_runtime.py [--host] [--xnnpack]` | isolierte Toolchain, TFLite-C-Laufzeit für ARM bzw. x86-64 | nein |
| `tools/check_wake_runtime.py [--xnnpack] [--emulate]` | ABI-/glibc-Prüfung, ARM-Emulation mit `synthetic.cc` | nein |
| `tools/wake_reference.py`, `tools/wake_compare.py [--xnnpack]` | openWakeWord-Referenz und blockweiser Vergleich mit `WakeEngine` | nein |
| `tools/build_wake_package.py [--variant] [--distributor] [--runtime]` | signierte Testpakete, lokale Signaturprüfung (`src/diagnostics/package-verify`) | nein |
| `tools/wake_tts_test.py` | Positivtest ohne TV: lokale Piper-Sprachausgabe von Home Assistant als Testaudio, Auswertung mit `WakeEngine` auf dem Rechner | nein |
| `tools/wake_install_test.py stage/install/result/cleanup/launch/launch-result/restore` | Installation über `vd_appinstall`, Start über `was_execute` (`src/diagnostics/sdb-install`), Ergebnis, Aufräumen | ja, nur nach Freigabe |
| `tools/wake_install_test.py mic-stage/mic-capture/mic-log/mic-cleanup` | geführter Mikrofontest; Spuren nur temporär auf dem TV, Auswertung in der Test-App | ja, nur nach Freigabe |

## Lesend bestätigter Bestand

- Samsung Tizen 6, Userspace `armv7l`, glibc 2.30, NEON/VFP verfügbar.
- Vorhanden: `/usr/lib/libinference-engine-tflite.so`, 1.453.320 Bytes, SHA256 `db2e823ad4525e404ac142c3aa57c026c46dec2a308ab76a56b1f48580e3f822`.
- Die Bibliothek wurde ausschließlich gelesen und unter `.local/wake-research/` analysiert. Sie wird nicht ins öffentliche Repository übernommen.
- Exportiert werden Samsung-InferenceEngine- und TFLite-C++-Methoden, jedoch keine Standard-C-Interpreter-API (`TfLiteInterpreterCreate`, `TfLiteModelCreateFromFile` etc.). Einzelne `TfLiteTensor*`-Exporte ersetzen diese API nicht.
- Abhängigkeit `ld-linux.so.3`: ABI nicht mit üblichen Raspberry-Pi-armhf-Paketen gleichsetzen. Float-ABI und kompatible C++-Runtime müssen vor einem eigenen Build ausdrücklich geprüft werden.

## Modelle und statischer Vergleich

Die offiziellen openWakeWord-v0.5.1-Featuremodelle wurden lokal heruntergeladen; die URLs stammen aus openWakeWord v0.6.0 `openwakeword/__init__.py`:

| Datei | SHA256 |
| --- | --- |
| melspectrogram.tflite | 96fa0adccb6e8cf95cb14465409a1a2898ee4a96a85bb9ed3c7eb0e68bf163e8 |
| embedding_model.tflite | c0aea21eb84a4ce90a08c870da41b7a7173b45269e6a3207c71d67c40f3a59d8 |

Der FlatBuffer-Operatorvergleich ergibt beim Mel-Modell unter anderem `BATCH_MATMUL` (Code 126, Version 1). Für diesen Operator fehlt ein passender `Register_BATCH_MATMUL`-Export in der TV-Bibliothek; die übrigen benötigten Operatortypen haben entsprechende Exportnamen. Das ist ein statischer Hinweis, kein geprüfter Interpreter-Ladevorgang. Auch vorhandene Namen garantieren keine passende Operatorversion oder erfolgreiche Inferenz.

Die Dateien und Operatorliste liegen lokal in `.local/wake-research/`, vollständige TV-Bestandsdaten privat in `.private/backups/wake-device-preflight-*/`. Keine Nutzeraufnahmen oder Zugangsdaten sind dafür erforderlich.

## Nächster Implementierungsschritt

Eine eigene, versionierte TFLite-C-Laufzeit für die tatsächliche ARMv7-Tizen-ABI bauen und mit C# über P/Invoke anbinden. Zunächst ohne Mikrofon nur Modellladen, Tensorformen und deterministische Testeingaben prüfen. Dafür wie für jeden Testprozess vorher Zustimmung einholen. Danach Modellkette (Mel, Embedding, Okay-Nabu-Klassifikator) mit der Referenzimplementierung auf identischen synthetischen Eingaben vergleichen und Rechenzeit/RAM messen. Der konkrete Okay-Nabu-Modellstand muss noch ausgewählt und mit Prüfsumme festgehalten werden.

Erst danach begrenzten Mikrofontest mit vorhandener AEC und synchronisiertem Overlay vorbereiten. Die Erkennung soll vollständig auf dem TV erfolgen; nur Treffer/Zeit-/Score-Metriken dürfen den TV verlassen. Kein Home-Assistant-Token und kein Audioupload für diesen Test. Dauerbetrieb, Autostart und Standby sind separate, noch ungelöste Schritte. Die bisherige Offline-AEC arbeitet auf einer gepufferten Aufnahme; für eine sofortige Anzeige während des Sprechens ist zusätzlich ein Streamingpfad nötig.

## Quellen

- https://github.com/dscripka/openWakeWord/tree/v0.6.0
- https://github.com/dscripka/openWakeWord/releases/tag/v0.5.1
- https://developers.google.com/edge/litert/build/cmake_arm
- https://github.com/tensorflow/tensorflow/blob/v2.15.0/tensorflow/lite/schema/schema.fbs

## Eigene Laufzeit gebaut und lokal emuliert

TensorFlow Lite C API 2.15.0 ist als eigenständige ARMv7-Soft-Float-Bibliothek gebaut. Optionen: NEON/VFPv4 mit `-mfloat-abi=softfp`, ein Inferenzthread im Test, XNNPACK/RUY/NNAPI/GPU/externe Delegates deaktiviert; C++- und GCC-Runtime statisch eingebunden. Keine Tizen-Systembibliothek wird ersetzt. Das Ergebnis benötigt `libpthread.so.0`, `libdl.so.2`, `libm.so.6`, `libc.so.6`, `ld-linux.so.3` und höchstens GLIBC_2.29. Der TV hat glibc 2.30. Das belegt statische ABI-Kompatibilität, noch keine erfolgreiche Ausführung auf dem TV.

Die Toolchain ist Debian GCC 10.2.1 (`g++-10-arm-linux-gnueabi`, `10.2.1-6cross1`) aus Bullseye, ausschließlich entpackt unter `.local/wake-build/sysroot`. QEMU 5.2 ist ebenfalls nur lokal entpackt. Es wurden keine Systempakete installiert. APT verwendet eine separate leere Paketstatusdatei und einen getrennten Downloadcache; alle Schritte laufen ohne Root. Das Setup nutzt den offiziellen Debian-HTTPS-Server und Paketindex-Hashes; die isolierte Quelle ist als `trusted=yes` eingetragen, also ohne zusätzliche Debian-Release-Signaturprüfung. Für eine streng hermetische Weitergabe sind die erfassten Paketprüfsummen und ein signiertes/snapshotfixiertes Debian-Repository zu verwenden.

Der TensorFlow-Quellarchivhash (v2.15.0) lautet `9cec5acb0ecf2d47b16891f8bc5bc6fbfdffe1700bdadc0d9ebe27ea34f0c220`. CMake-Abhängigkeiten sind auf die vom TensorFlow-Release referenzierten Commits/Tags fixiert. Der erste Linaro-Downloadversuch lieferte HTML statt eines Toolchains und wurde nicht ausgeführt; er wird nicht verwendet.

### Lokale Prüfungen

- ARM ELF32, EABI5, Soft-Float bestätigt; alle geforderten glibc-Versionen höchstens 2.29.
- Das tatsächlich gebaute ARM-Programm wird lokal mit `qemu-arm-static` ausgeführt, nicht eine x86-Ersatzbibliothek.
- Mel-Modell: synthetischer 440-Hz-Sinus, Eingang 1280 Float-Werte, Ausgang 160 endliche Werte.
- Embedding: deterministische Null-Eingabe, 2432 Float-Werte, Ausgang 96 endliche Werte.
- Okay-Nabu-Klassifikator: deterministische Null-Eingabe, 1536 Float-Werte, Ausgang ein endlicher Wert.
- Dies prüft getrennte Modellaufrufe. Es ist weder ein Nachweis korrekter kompletter Feature-Verkettung noch ein Aktivierungswort-Treffer, ein Mikrofontest oder eine Messung der TV-Rechenzeit.

Das ausgewählte Modell ist `ok_nabu_v0.1.tflite` aus `OHF-Voice/linux-voice-assistant`, Commit `5b980d0609e59a7baa0d3c8d05dde4c8698f3420`, Unterordner `wakewords/openWakeWord`. SHA256: `2982cecde4ee81cc7a2573d2602a7d54f0669425c94a7b64af77e0ff92b03a18`; zugehörige Metadaten nennen Schwelle 0,7. Keine Gleichsetzung mit den microWakeWord-Modellen im übergeordneten Ordner.

### Reproduzieren

Im Projektverzeichnis:

```sh
python3 tools/prepare_wake_toolchain.py --qemu
python3 tools/build_wake_runtime.py
python3 tools/check_wake_runtime.py --emulate
```

Voraussetzungen auf dem Host: Python mit `tarfile`-Datenfilter, apt-get, dpkg-deb, CMake, Ninja, readelf. Kein sudo erforderlich. Vorher müssen die drei oben dokumentierten Modelle mit ihren Prüfsummen unter `.local/wake-research/` liegen. `build_wake_runtime.py` benötigt die von `prepare_wake_toolchain.py` erzeugten Quellen/Toolchain. Der Build läuft mit maximal sechs parallelen Jobs. Quellen, heruntergeladene Pakete, Modelle und Laufzeit sind generierte lokale Dateien, kein Git-Inhalt. Modell-/Runtime-Lizenzen bei einer späteren Verteilung mitliefern und beachten.

`src/diagnostics/wake-native/synthetic.cc` ist der lokale ARM-C-API-Prüfer. `src/diagnostics/wake-native/Program.cs` ist der entsprechende .NET-3.1-P/Invoke-Prüfer für den TV, mit festem Argument `--synthetic` und 30-Sekunden-Watchdog. Keine ALSA-Aufrufe, kein Mikrofon, kein Netzwerk, keine App-Steuerung. Der .NET-Build ist erfolgreich; P/Invoke-Ausführung auf Tizen steht noch aus.

Der TV-Test muss vorher gemäß AGENTS.md freigegeben werden. Die Dateien kommen nur temporär über den vorhandenen Stage-Endpunkt in das SDK-Tools-Verzeichnis, nicht als installierte App. Start mit diesem Arbeitsverzeichnis und lokalem `LD_LIBRARY_PATH`. Anschließend Exitcode/Modelldaten prüfen und eigene temporäre Dateien entfernen. Wiedergabezustand vorher erfassen und danach bestätigen lassen. Die Laufzeit auf dem TV laden ist der nächste Schritt; die Mikrofonerkennung folgt erst nach erfolgreicher Modellprüfung.

## Erster freigegebener TV-Ladeversuch

Der .NET-Test wurde bei vom Nutzer bestätigter laufender YouTube-Wiedergabe einmal gestartet. Ergebnis: `DllNotFoundException` beim ersten C-API-Aufruf, Exitcode 1. Daher wurden auf dem TV noch keine Modelle ausgeführt. Die Bibliothek war vorhanden; der Systemloader und libdl/libpthread sind vorhanden. `dotnet` trägt Dateicapabilities, sodass nicht vorausgesetzt werden darf, dass `LD_LIBRARY_PATH` wie bei einem normalen Prozess wirkt. Die konkrete Ladeursache ist noch nicht geklärt.

Die Testdateien wurden entfernt; beide PCM-Geräte meldeten `closed`, HyperTizen blieb PID 16775 und verbunden. Im Prüfer wurde für einen getrennt freizugebenden nächsten Versuch ein absoluter `dlopen`-Ladecheck mit `dlerror` ergänzt. Dieser öffnet ebenfalls kein Audio und soll den tatsächlichen Ladefehler statt der allgemeinen .NET-Meldung liefern. Build erfolgreich, noch nicht auf TV wiederholt.

Der Stage-Endpunkt akzeptiert keine `.tflite`-Dateiendung. Für diesen Test wurden Modelldaten mit zusätzlicher `.dll`-Endung übertragen und anschließend lokal auf dem TV umbenannt. Keine Änderung des Helpers und keine Ausführung dieser Modelldateien als Programme.

Der separat genehmigte direkte Ladecheck schlug ebenfalls mit Null-Handle fehl; `dlerror` lieferte keinen Text. Der Systemloader ist vorhanden. Die hochgeladene Bibliothek trägt die SMACK-Markierung `User::App::Shared`, die vorhandene Speex-Bibliothek `_`; die lesende SDK-Shell meldet `System`. Das beweist noch keine SMACK-Ablehnung. Alle eigenen Dateien wurden erneut entfernt. Für einen nächsten freizugebenden Versuch wurde ein Vergleich mit System-Speex, Prozessmarkierung und errno vorbereitet. Ein temporäres eigenes Testverzeichnis unter `/tmp` soll als weiterer normaler Ladeort geprüft werden, ohne Systemlabels oder globale Rechte zu ändern. Dieser Versuch wurde noch nicht gestartet.

Der freigegebene `/tmp`-Vergleich erreichte den Prüfer nicht: Der .NET-Starter meldete `The specified file does not exist`, Exitcode 255, obwohl die SDK-Shell die Dateien auflistete. Auch nach Korrektur der eigenen Verzeichnismodi auf 0755 und absolutem DLL-Pfad wurde kein Prüfer gestartet. Die zusätzliche Startkorrektur wiederholte daher keinen bereits ausgeführten Modelllauf. Dies deutet auf einen anderen Dateisystem-/Sicherheitskontext des .NET-Starters hin, beweist die Ursache jedoch nicht. Keine globalen SMACK-Regeln, Mounts oder Systemrechte wurden geändert. Eigene Testdateien und das temporäre Verzeichnis wurden entfernt; beide PCM-Geräte `closed`, HyperTizen weiter verbunden unter PID 16775.

Als nächster Ansatz ist der unterstützte App-Paket-Kontext (eigene native Bibliothek im signierten Paket) bzw. eine gezielte Prüfung des vom dotnet-Prozess sichtbaren Pfads erforderlich. Weitere Einzelversuche in wechselnden Verzeichnissen sind ohne diese Klärung nicht sinnvoll. Die erfolgreiche lokale ARM-Emulation ersetzt den noch offenen Tizen-Ladenachweis nicht.

## Separates signiertes Diagnosepaket vorbereitet

`python3 tools/build_wake_package.py` baut und signiert `dist/HyperTizen-Native-Model-Test.tpk`. Paket-ID `org.example.htwake`, App-ID `org.example.htwake.Probe`, Version 0.1.0, Profil `tv-samsung`, API 6.0, .NET Core 3.1. Es ersetzt weder Starthelfer noch UI und enthält keinen Autostart.

Aufbau nach Tizen.NET-Layout: verwalteter Prüfer in `bin`, ARM-Laufzeit in `lib`, Modelle in `res/models`, Herkunft/Lizenzhinweise in `res/licenses`. Das Paket hat keine expliziten Privilegien, insbesondere keine Mikrofon- oder Netzwerkberechtigung. Es verwendet ausschließlich synthetische Eingaben und hat einen 30-Sekunden-Watchdog. Die UI-App ist als `nodisplay=true` deklariert; eine Unterbrechung der Wiedergabe durch Start/Plattform kann trotzdem erst am Gerät ausgeschlossen werden.

Der Paketmodus bestimmt Pfade relativ zum tatsächlichen Assembly-Verzeichnis, lädt die eigene Bibliothek über einen absoluten .NET-DllImportResolver und schreibt technische Ergebnisse in `wake-native-result.log` im privaten App-Datenverzeichnis, dessen Pfad über `app_get_data_path` abgefragt wird. Der direkte Konsolenmodus bleibt getrennt und verlangt weiterhin `--synthetic`. Dieses Paket prüft nur Modellladen und einzelne Aufrufe, keine vollständige Wake-Word-Kette oder Mikrofonerkennung.

Die Signatur verwendet die vorhandenen privaten Author- und TV-Distributor-Zertifikate, ohne Passwörter in Kommandoargumente oder Dateien im Quellbaum einzubauen. Das signierte Paket bleibt Git-ignoriert. Prüfungen erfolgreich: ZIP-Integrität, separate Paketidentität, kein Privilege-Eintrag, erwartete Zertifikatsidentitäten, alle Dateidigest-Werte und interne Signatureigenschaften sowie kryptographische RSA-SHA512-Prüfung beider Signaturen. Der öffentliche Prüfer liegt in `src/diagnostics/package-verify`; er verarbeitet nur lokal extrahierte Paketdateien und öffentliche Zertifikate, keine privaten Schlüssel. Die XML-Kanonisierung wird mit .NET wie beim Tizen-Signer ausgeführt.

Zusätzlich prüft das Buildwerkzeug, dass keine bekannten lokalen Zugriffsschlüssel oder Zertifikatspasswörter in den Nutzdateien vorkommen. Paketprüfsumme und Dateigröße werden lokal in `.local/wake-build/package-manifest.json` gespeichert. Die Installierbarkeit, App-Datenpfadfreigabe und tatsächliche native Ausführung auf dem TV sind noch ungeprüft. Vor Installation/Start gelten weiterhin die ausdrücklichen Zustimmungsvorgaben aus AGENTS.md.

Referenzen zum Paketformat:
- https://developer.samsung.com/smarttv/develop/tizen-net-tv/getting-started/creating-net-tv-applications.html
- https://github.com/Samsung/build-task-tizen/blob/master/doc/tizen.net.sdk-packaging-tpk.md

## Freigegebener Paket-Installationsversuch

Der Nutzer bestätigte laufendes YouTube und genehmigte Installation plus einen synthetischen Test. Übertragung mit SHA256-Abgleich erfolgreich. Der Paketmanager-Aufruf `pkgcmd -i -t tpk -p <Testpaket> -q` wurde ausgeführt und meldete für `org.example.htwake` bei 80 Prozent `error=-22`, `end=fail`, `Security error [-22]`; Prozess-Exitcode 234. Die Test-App wurde nicht gestartet. Diese Geräteablehnung ist unabhängig von der erfolgreichen lokalen kryptographischen Prüfung; sie belegt nicht, welcher Teil der Tizen-Zertifikats-/Paketpolitik die Installation ablehnt.

Ein vorheriger Versuch, das bestehende lokale SDB-JavaScript über den TV-Node-Starter aufzurufen, wurde mit `the file is NOT signed` zurückgewiesen und führte keine Installation aus. Es wurde daraufhin der normale Paketmanager verwendet; keine Sicherheitsregeln oder Signaturprüfungen verändert. Die verfügbare dlog-Ausgabe lieferte keine detaillierte Begründung zum Paket. Paketmanagerzustand zeigte kein erfolgreich installiertes Testpaket.

Die übertragenen TPK-/Installerskript-/Logdateien wurden entfernt, die technischen Ausgaben sind privat gesichert. HyperTizen blieb verbunden unter PID 16775. Der nächste offene Punkt ist die konkrete Sicherheitsablehnung der nativen Paketinstallation, nicht Modellleistung oder Wake-Word-Erkennung. Vor weiteren Installations-/Startversuchen erneut Zustimmung einholen. Nicht als erfolgreich installierte oder ausgeführte native Laufzeit darstellen.

## Einordnung von `-22` und Vergleichspakete

Lokale, lesende Analyse ohne TV-Zugriff. In den öffentlichen Tizen-Quellen ist `-22` `PKGCMD_ERRCODE_SECURITY_ERROR`. Signatur- und Zertifikatsfehler haben eigene Codes (−10 bis −14). In `app-installers` liefert `StepCheckSignature` nur `CERT_ERROR`/`SIGNATURE_ERROR`, während `StepRegisterSecurity` (Anmeldung beim security-manager: SMACK-Labels, Pfade, Cynara) `SECURITY_ERROR` zurückgibt. Das spricht dafür, dass die Signaturprüfung bestanden und die Sicherheitsanmeldung gescheitert ist. Samsungs TV-Fork kann zusätzliche Prüfungen mit demselben Code enthalten; die Ursache ist damit nicht bewiesen.

Zertifikatsvergleich der öffentlichen Zertifikate aus den Paketen: Alle drei Pakete verwenden denselben SDK-Test-Autor (abgelaufen 2019, bei den installierten Apps dennoch akzeptiert). Der Starthelfer trägt den gerätegebundenen Samsung-Distributor „VD DEVELOPER Partner CA“ (gültig bis 10/2027). UI und das abgelehnte Testpaket tragen den Tizen-Public-Test-Distributor (abgelaufen 2022). Beide funktionierenden Pakete sind WGTs und wurden mit `vd_appinstall` installiert. Das Testpaket ist das erste TPK und wurde über `pkgcmd` aus dem SDK-Kontext installiert.

`python3 tools/build_wake_package.py [--variant model|minimal|all] [--distributor ui|helper|all]` baut die Vergleichsmatrix (Standard: alle vier):

| Datei | Paket-ID | Inhalt | Distributor |
| --- | --- | --- | --- |
| `HyperTizen-Native-Model-Test-ui.tpk` | org.example.htwake | Prüfer, eigene TFLite-Laufzeit, drei Modelle | SDK-Test |
| `HyperTizen-Native-Model-Test-helper.tpk` | org.example.htwake | wie oben | Samsung-Partner (gerätegebunden) |
| `HyperTizen-Package-Test-ui.tpk` | org.example.htmin | nur verwalteter Prüfer, keine `.so`, keine Modelle | SDK-Test |
| `HyperTizen-Package-Test-helper.tpk` | org.example.htmin | wie oben | Samsung-Partner |

Die Minimalvariante (`MINIMAL_TEST`) ermittelt nur den App-Datenpfad und schreibt Prozessidentität und `PASS` in `wake-native-result.log`. Sie trennt „TPK/.NET-App wird generell abgelehnt“ von „eigene native Bibliothek wird abgelehnt“. Alle Varianten sind ohne Privilegien, Autostart oder Audio und haben dieselbe lokale Signatur-, Digest- und Geheimnisprüfung. Prüfsummen stehen in `.local/wake-build/package-manifest.json`. Keines der Pakete wurde auf dem TV installiert; Installation, Installationsweg (`vd_appinstall` oder `pkgcmd`) und Start brauchen eine neue Freigabe.

### Ursache von `-22` im Installer-Log bestätigt

Lesende Prüfung am TV bei laufendem YouTube; HyperTizen blieb unverändert verbunden. `/var/log/appfw/app-installers/app-installers.log` ist für den SDK-Benutzer lesbar. Für `org.example.htwake` steht dort:

- `Privilege level: PUBLIC` und `Privilege level checked`: Signaturen und Test-Distributor wurden **akzeptiert**.
- `AppDir("/var/lib/empty/apps_rw")`, `Request Type: Install`, Kopie nach `/var/lib/empty/apps_rw/org.example.htwake`, App-Registrierung erfolgreich.
- Danach `security_registration.cc:159: Unexpected path: "/var/lib/empty/apps_rw/org.example.htwake"`, Abbruch und Datenbankbereinigung.

`pkgcmd` installiert für den aufrufenden Benutzer. Das ist hier der SDK-Benutzer (UID 901) mit Heimatverzeichnis `/var/lib/empty`. Der security-manager lehnt diesen Installationsort ab. `--uid` wirkt laut `pkgcmd -h` nur auf Aktivierung/Deaktivierung, `--global` verlangt Administratorrechte. Die Ablehnung betrifft damit den Installationsweg, nicht Zertifikat, native Bibliothek oder Modelle.

Gegenbeispiel auf demselben TV: Das originale HyperTizen-.NET-TPK `io.gh.reisxd.HyperTizen` wurde über Samsungs Web-App-Dienst (`/opt/share/webappservice/temp/..._tpk/`) mit Privilegstufe PUBLIC nach `/opt/usr/apps` installiert. Der Weg über `vd_appinstall` (sdbd-Sonderbefehl `0 vd_appinstall <paket-id> <pfad>`), der auch für die WGTs genutzt wird, ist deshalb der naheliegende nächste Installationsweg. Dass `vd_appinstall` dieses Testpaket annimmt, ist noch nicht geprüft.

### Installationswerkzeug über `vd_appinstall` (vorbereitet, nicht ausgeführt)

`src/diagnostics/sdb-install/` ist ein .NET-3.1-Programm für `/usr/bin/dotnet` auf dem TV. Es spricht dasselbe minimale SDB-Protokoll wie `src/helper/service/adb.js` (CNXN, OPEN, WRTE/OKAY, CLSE, kein AUTH) gegen `127.0.0.1:26101` und öffnet genau einen Dienst: `shell:0 vd_appinstall <paket-id> <pfad>`. Erlaubt sind nur `org.example.htwake` und `org.example.htmin` sowie `.tpk`-Dateien direkt in `/home/owner/share/tmp/sdk_tools/`. Watchdog 150 s, kein App-Start, keine Deinstallation. `--selftest` prüft Paketaufbau, Prüfsumme, Befehlscodes und die Erlaubnisliste lokal; `--handshake` baut nur die Verbindung auf. Lokal geprüft: Selbsttest und Handshake gegen einen simulierten sdbd. Der vollständige Installationsstream wurde nur am Protokollaufbau, nicht gegen echtes sdbd getestet. Die Ausgabe von `vd_appinstall` wird roh protokolliert; `MARKER_INSTALL_COMPLETED` ist nur ein Hinweis. Maßgeblich sind danach `pkginfo` und das Installer-Log.

`tools/wake_install_test.py stage|install|result|cleanup <datei.tpk>` steuert den Ablauf vom Rechner. `install` verlangt `--approved` und startet den Installer im Hintergrund mit eigenem Log. Nachweise liegen privat unter `.private/backups/wake-vdinstall-*`. Die Test-App wird dabei nicht gestartet. Ein späteres Entfernen des Testpakets ist noch nicht vorbereitet.

### Installation über `vd_appinstall` erfolgreich

Freigegebene einmalige Installation von `HyperTizen-Native-Model-Test-ui.tpk` (SHA256 `2ecc97bc…1dd5`) bei laufendem YouTube, über `tools/wake_install_test.py` und `SdbInstall`. Ausgabe: Fortschritt 0–100 %, `app_id[org.example.htwake] install completed`, `spend time for wascmd is [2973]ms`, Exitcode 0. Installationshistorie `Install|SUCCESS`. `pkginfo`: Typ tpk, Version 0.1.0, `root_path /opt/usr/apps/org.example.htwake`. Die Dateien gehören `tizenglobalapp`; `bin`, `lib` und `res` tragen das SMACK-Label `User::Pkg::org.example.htwake::RO`, `lib/libtensorflowlite_c.so` ist enthalten. Derselbe Test-Distributor (PUBLIC) wie beim gescheiterten `pkgcmd`-Versuch: Die Ursache von `-22` war damit der Installationsweg im SDK-Benutzerkontext.

Die App wurde nicht gestartet; es lief kein zugehöriger Prozess. Die übertragenen Installer-/Paketdateien und das Log wurden entfernt. HyperTizen blieb unverändert verbunden. Das Testpaket bleibt installiert (unsichtbar, ohne Autostart). Noch offen: freigegebener Start im App-Kontext, Lesbarkeit des App-Datenlogs, tatsächliches Laden der Bibliothek und Modellinferenz.

### Startvorbereitung (nicht ausgeführt)

Lesend am TV: Der App-Datenordner `/home/owner/apps_rw/org.example.htwake/data` (Label `User::Pkg::org.example.htwake`) ist für den SDK-Kontext auflistbar; das Ergebnislog des Prüfers sollte dort lesbar sein. `app_launcher -S` listet laufende Apps (ohne Vordergrundangabe); YouTube läuft als `com.samsung.tv.cobalt-yt`. `pkginfo --listpkg` überschreitet das 12-s-Limit von `sdk-exec`; `timeout` ist auf dem TV nicht vorhanden.

`SdbInstall --launch <app-id>` startet über `0 was_execute` (wie `open-ui` im Starthelfer) ausschließlich `org.example.htwake.Probe`, `org.example.htmin.Probe` oder – nur für eine ausdrücklich freigegebene Wiederherstellung – `com.samsung.tv.cobalt-yt`. Lokal geprüft: Erlaubnisliste und der vollständige Stream (CNXN, OPEN, OKAY, WRTE, CLSE) gegen einen simulierten sdbd.

`tools/wake_install_test.py launch --approved` überträgt nur das Werkzeug, erfasst HyperTizen-Status und laufende Apps (YouTube-PID) und startet die Test-App einmal. `launch-result` liest das App-Log, vergleicht laufende Apps und Capture-Status und entfernt das Werkzeug. `restore --approved` holt YouTube nur bei Verdrängung zurück. Ob `was_execute` eine fensterlose `nodisplay`-App ohne Auswirkung auf die Vordergrund-App startet, ist ungeprüft.

### Erster nativer Modelllauf auf dem TV bestanden

Einmaliger freigegebener Start bei laufendem YouTube. Ein erster Startversuch kam nicht über den SDB-Handshake hinaus (`sdbd closed`, kein App-Start): sdbd nimmt keine zweite Verbindung an, solange die eigene `sdk-exec`-Sitzung offen ist. Das Werkzeug wird deshalb wie bei der Installation verzögert im Hintergrund gestartet.

`was_execute`: `app_id[org.example.htwake] launched`, 619 ms. App-Log `wake-native-result.log` (für den SDK-Kontext lesbar):

| Prüfung | Ergebnis |
| --- | --- |
| Prozessidentität | `User::Pkg::org.example.htwake` |
| `dlopen` eigene `libtensorflowlite_c.so` | geladen, errno 0 |
| TFLite-Version | 2.15.0 |
| Mel | Eingabe 1×1280 (440-Hz-Sinus), Ausgabe 1×1×5×32, endlich, 7,9 ms |
| Embedding | Eingabe 1×76×32×1 (Nullen), Ausgabe 1×1×1×96, endlich, 36,3 ms |
| Okay Nabu | Eingabe 1×16×96 (Nullen), Ausgabe 1×1, endlich, 0,3 ms |
| Ergebnis | `PASS synthetic native runtime; no audio devices opened` |

Danach lief kein Testprozess mehr. YouTube (`com.samsung.tv.cobalt-yt`) behielt dieselbe PID, HyperTizen blieb unter PID 16775 verbunden, das übertragene Werkzeug wurde entfernt. Die Zeiten sind Einzelaufrufe, jeweils der erste und damit inklusive Initialisierung; eine Dauerlast-/Echtzeitmessung steht aus. Weiterhin nicht belegt: korrekte Feature-Verkettung gegenüber der Referenzimplementierung, echte Wake-Erkennung, Mikrofonbetrieb und Dauerbetrieb.

## Featurekette: C#-Implementierung gegen openWakeWord-Referenz

`src/diagnostics/wake-native/WakeEngine.cs` bildet `AudioFeatures._streaming_features` und `Model.predict` aus openwakeword 0.6.0 für 80-ms-Blöcke (1280 Samples, 16 kHz, int16) nach: Mel-Modell auf den letzten 1760 Samples (5 Frames beim ersten, danach 8 Frames je Block), Transformation `x/10+2`, Mel-Puffer beginnt mit 76×32 Einsen, Embedding auf den letzten 76 Mel-Frames, Okay-Nabu-Klassifikator auf den letzten 16 Embeddings, Score 0 für die ersten fünf Blöcke. Puffer sind auf das tatsächlich Gelesene begrenzt (76 Mel-Frames, 16 Embeddings, 1760 Samples). Abweichung zur Referenz: Die Referenz beginnt ihre Embedding-Historie mit Zufallswerten; die Engine mit Nullen. Scores sind daher erst ab Block 15 (16 eigene Embeddings) vergleichbar.

Referenz: `tools/wake_reference.py` führt `model.py`/`utils.py` aus dem offiziellen Wheel `openwakeword-0.6.0-py3-none-any.whl` (SHA256 `6f423a4e3ae9dd0e3cd12b50ff8abf69679f687b4ab349d7c82c021c0e2abc9d`, `utils.py` identisch mit der zuvor gesicherten Fassung) unverändert aus. Ersetzt wird nur `tflite_runtime.interpreter` durch eine ctypes-Brücke auf dieselbe TFLite-2.15-C-API (x86-64-Build über `python3 tools/build_wake_runtime.py --host`, gleiche Optionen wie für ARM). Lokale venv `.local/wake-ref/venv` mit numpy, tqdm, requests; keine Systempakete.

`python3 tools/wake_compare.py` erzeugt ein deterministisches 8-s-Signal (Rauschen, Chirp, stimmähnliche Harmonische, digitale Stille, lauteres Rauschen; SHA256 `23d9d0a2…7680`), lässt Referenz und Engine laufen und vergleicht blockweise. Ergebnis über 100 Blöcke: Mel-Formen identisch, max. Abweichung Mel 4,8·10⁻⁷, Embedding 1,9·10⁻⁶, Score ab Block 15 2,9·10⁻¹¹ (Rundung; die Referenz hält den Mel-Puffer in float64). Höchster Score 0,001: Das Signal enthält kein Aktivierungswort. Ein Positivtest mit echter Sprache steht aus.

Rechner (x86-64, ohne XNNPACK, ein Thread): 4,3 ms pro 80-ms-Block (p95 5,1 ms), davon Embedding 4,2 ms; Last 0,057 eines Kerns.

### Vorbereiteter Messlauf auf dem TV

Testpaket `org.example.htwake` Version 0.2.0 (`HyperTizen-Native-Model-Test-ui.tpk`) enthält zusätzlich `res/test/signal.pcm` (das synthetische Signal, keine Aufnahme). Nach der Modellprüfung streamt die App das Signal viermal (400 Blöcke, 32 s Audio) durch die Kette und schreibt pro Block der ersten Runde `CHECK <block> <score> <embedding-summe>` sowie `CHAIN_SUMMARY` mit p50/p95/max je Block, Durchschnittszeiten pro Modell, CPU-Zeit, Echtzeitlast und Spitzen-RSS. Watchdog 90 s. `wake_install_test.py launch-result` vergleicht die `CHECK`-Werte mit dem Rechnerlauf (`.local/wake-ref/run/host-benchmark.txt`). Nicht ausgeführt; Update-Installation und Start brauchen Freigabe.

### Messlauf auf dem TV (Version 0.2.0)

Freigegebene Update-Installation (`Update|SUCCESS`, Version 0.2.0) und ein Start bei laufendem YouTube. Ergebnis der App:

| Messung | TV (ARMv7, ein Thread) | Rechner (x86-64) |
| --- | --- | --- |
| pro 80-ms-Block, Median / p95 / Max | 43,2 / 56,0 / 83,1 ms | 4,3 / 5,1 / 7,6 ms |
| Mel / Embedding / Klassifikator (Mittel) | 2,9 / 41,3 / 0,25 ms | 0,19 / 4,16 / 0,01 ms |
| CPU-Last relativ zur Echtzeit | 0,49 Kern | 0,057 Kern |
| Spitzen-RSS | 29 MB | 54 MB (.NET 8) |

Kontrollwerte TV gegen Rechner über 100 Blöcke: Score ab Block 15 max. 1,2·10⁻⁹, Summe der 96 Embedding-Werte max. 0,0025 (relativ etwa 2·10⁻⁵; Rundung ARM gegen x86). Der ARM-Lauf rechnet damit dieselbe Kette.

Während des 18-s-Laufs: HyperTizen-Aufnahme ohne Intervalle über 100 ms, ohne Fehler und Neuverbindungen; Anteil der Intervalle über 50 ms 51 % (Grundwert bisher etwa 58 %). YouTube behielt dieselbe PID. Der Testprozess endete selbst, das Werkzeug wurde entfernt.

Einordnung: Die Kette läuft auf dem TV in Echtzeit, belegt aber etwa einen halben Kern; 95 % der Blöcke bleiben unter 56 ms bei 80 ms Budget. Das Embedding-Modell dominiert. Die Laufzeit ist ohne XNNPACK gebaut; ein NEON-optimierter Build oder ein seltener ausgewertetes Embedding sind mögliche Optimierungen, aber noch nicht geprüft. Kein Mikrofon, keine echte Sprache, kein Dauerbetrieb.

## XNNPACK-Laufzeit (vorbereitet, nicht auf dem TV)

`python3 tools/build_wake_runtime.py --xnnpack` baut dieselbe TFLite-2.15-C-API zusätzlich mit XNNPACK nach `.local/wake-build/arm-build-xnnpack`; `--host --xnnpack` entsprechend für x86-64. Die Laufzeit ohne XNNPACK bleibt unverändert als Rückfall. Nötige Anpassungen für GCC 10/softfp:

- `CMAKE_POLICY_VERSION_MINIMUM=3.5` zusätzlich als Umgebungsvariable, weil XNNPACK Hilfsprojekte (z. B. PSimd) in eigenen CMake-Läufen lädt.
- `XNNPACK_ENABLE_ARM_FP16_SCALAR/FP16_VECTOR/BF16/DOTPROD/I8MM=OFF`: nur Float-Modelle.
- Die aarch32-Assemblerkernel sind nötig (die XNNPACK-Konfiguration verweist fest darauf; ohne sie scheitert das Linken) und enthalten Dotprod-Dateien. Der GCC-Treiber verwirft `+dotprod` bei explizitem `-mfpu`; deshalb `CMAKE_ASM_FLAGS=-Wa,-march=armv8.2-a+dotprod`. Welche Kernel laufen, entscheidet XNNPACK zur Laufzeit per CPU-Erkennung.

Die C-API wendet XNNPACK nicht automatisch an. `synthetic.cc` (per `dlsym`) und `WakeEngine` (per P/Invoke, mit Rückfall bei fehlendem Export) hängen `TfLiteXNNPackDelegateCreate(NULL)` (Standardoptionen, ein Thread) ausdrücklich an – nur für Embedding und Klassifikator. Beim Mel-Modell bereitet sich der Delegat bereits beim Anlegen des Interpreters vor, bevor die Eingabe auf 1280/1760 Samples gesetzt ist („BytesRequired number of elements overflowed“). Das Mel-Modell macht auf dem TV nur etwa 3 von 43 ms aus.

Prüfungen: `check_wake_runtime.py --xnnpack --emulate` – ARMv7 soft-float, glibc ≤ 2.29, gleiche Abhängigkeiten; emulierter ARM-Lauf aller drei Modelle endlich, XNNPACK für Embedding und Klassifikator aktiv. Die Laufzeit ohne XNNPACK besteht weiterhin (`xnnpack=off`). `wake_compare.py --xnnpack` (Engine mit XNNPACK gegen unveränderte Referenz): Mel 4,8·10⁻⁷, Embedding 5,8·10⁻⁵, Score ab Block 15 2,0·10⁻⁹ – bestanden. Rechner: 2,3 statt 4,3 ms pro Block.

Testpaket `HyperTizen-Native-Model-Test-ui-xnnpack.tpk`, Version 0.3.0, gleiche Paket-ID, gleicher Messlauf; `CHAIN_SUMMARY` meldet den Delegatstatus. Update-Installation und Start auf dem TV stehen aus und brauchen Freigabe.

### XNNPACK-Messlauf auf dem TV (Version 0.3.0)

Freigegebene Update-Installation (`Update|SUCCESS`, Version 0.3.0) und ein Start bei laufendem YouTube.

| Messung | ohne XNNPACK (0.2.0) | mit XNNPACK (0.3.0) |
| --- | --- | --- |
| pro 80-ms-Block, Median / p95 / Max | 43,2 / 56,0 / 83,1 ms | 13,5 / 16,7 / 31,0 ms |
| Mel / Embedding / Klassifikator (Mittel) | 2,9 / 41,3 / 0,25 ms | 2,8 / 10,7 / 0,19 ms |
| CPU-Last relativ zur Echtzeit | 0,49 Kern | 0,16 Kern |
| Spitzen-RSS | 29 MB | 32 MB |

`CHAIN_SUMMARY` meldet `xnnpack=embedding=on,classifier=on`. Kontrollwerte TV gegen Rechner (ohne XNNPACK): Score ab Block 15 max. 2,0·10⁻⁹, Embedding-Summe max. 0,0022. Der einzelne erste Embedding-Aufruf der Modellprüfung dauerte 46,8 ms (Initialisierung des Delegaten); im Strom 10,7 ms.

Während des 5,6-s-Laufs: HyperTizen ohne Aufnahmeintervalle über 100 ms, ohne Fehler und Neuverbindungen; YouTube mit derselben PID; kein Testprozess mehr aktiv; Werkzeug entfernt. Das Testpaket `org.example.htwake` 0.3.0 bleibt installiert (unsichtbar, ohne Autostart). Ein Entfernen ist noch nicht vorbereitet; `pkgcmd -u` im SDK-Kontext ist wegen des Benutzerkontexts voraussichtlich ungeeignet.

## Positivtest mit synthetischer Sprache (ohne TV)

`tools/wake_tts_test.py` lässt die lokale Piper-Engine von Home Assistant (`tts.piper`, REST `tts_get_url`, keine Wiedergabe auf einem Mediaplayer) Testsätze als WAV erzeugen; Cloud-Engines (Google, OpenAI) wurden bewusst nicht verwendet. Home Assistant erkennt dabei nichts – die Erkennung läuft ausschließlich in `WakeEngine`. Umwandlung lokal mit ffmpeg auf 16 kHz Mono, je 1 s Stille davor und danach.

| Satz (Piper) | Score |
| --- | --- |
| de: „Okay Nabu, wie spät ist es?“ | **0,966** (Referenz identisch, 2·10⁻⁸) |
| de: „Okay Nabu, wie wird das Wetter?“ | 0,60 |
| de: „Okay Nabu“, „Okay Nabu.“, „Okay, Nabu!“, „Hey, okay Nabu“, „Okay Nabu, mach das Licht an.“ | 0,003–0,04 |
| en_US / en_GB: „Okay Nabu, what time is it?“ | **0,955 / 0,971** |
| en_US / en_GB: „Okay Nabu“ | 0,55 / 0,22 |
| Gegenproben „Okay“, „Nabu“, „Guten Abend, wie wird das Wetter morgen?“ | ≤ 0,001 |

Das isoliert gesprochene „Okay Nabu“ der Kunststimmen erreicht die Schwelle 0,7 nicht, auch mit bis zu 3 s Nachlauf. Ob das an der Prosodie der Kunststimmen liegt, zeigt erst der Test mit echter Stimme.

## Geführter Mikrofontest mit Erkennung auf dem TV (31.10.2026)

Ablauf (`tools/wake_install_test.py`): Update des Testpakets auf 0.4.0 (XNNPACK); `mic-stage` überträgt EchoProbe; `mic-capture` startet `EchoProbe.dll --guided` mit `HT_WAKE_PCM_DIR=/home/owner/share/tmp/sdk_tools` (andere Verzeichnisse werden abgelehnt). Die bekannten Overlay-Hinweise (0–8 s still, 8–16 s grün „JETZT SPRECHEN“, 16–20 s still) sind an die Aufnahme gekoppelt. Nach Schließen der Geräte und Rücksetzen der Gruppe schreibt EchoProbe die ausgerichtete Roh- und AEC-Spur (je 19,95 s, 16 kHz Mono) nur als temporäre Dateien auf den TV. `launch` startet die Test-App; liegen die Spuren vor, wertet sie sie mit `WakeEngine` aus (`MIC_RESULT`, nur Scores) und überspringt den synthetischen Messlauf. `mic-cleanup` löscht Spuren, EchoProbe und Log. Kein Upload, kein Home Assistant.

Freigegebener Lauf bei laufendem YouTube, gesprochen „Okay Nabu, wie spät ist es?“:

| Spur | max. Score | Zeitpunkt | erkannt (≥ 0,7) |
| --- | --- | --- | --- |
| Mikrofon roh | 0,20 | 11,9 s | nein |
| Echo-unterdrückt (Speex, auf dem TV) | **0,93** | 11,4 s | **ja** |

Sprechphase laut Aufnahme 7,9–15,9 s; Scores ≥ 0,05 nur zwischen 11,3 und 12,1 s, in den Phasen nur mit TV-Ton keiner. AEC-Kennzahlen: TV-only 9,8 dB, Sprechphase 4,0 dB, Erholung 15,6 dB Absenkung; Verzögerung 104 ms. Die Echo-Unterdrückung ist für die Erkennung bei laufendem TV-Ton entscheidend.

Danach: alle temporären Dateien entfernt (geprüft), kein Test- oder EchoProbe-Prozess aktiv, YouTube mit derselben PID, HyperTizen verbunden. Hinweis: HyperTizen lief heute bereits vor dem ersten Eingriff unter neuer PID 23992 (Aufnahmeprozess etwa um 09:58 neu gestartet, TV-Uptime 4,7 h); das steht nicht im Zusammenhang mit diesen Tests.

Einordnung: Ein einzelner Treffer, eine Person, ein Abstand, ein TV-Inhalt. Erkennungsrate, Fehlalarme und Echtzeitbetrieb sind noch offen; AEC und Erkennung arbeiten hier nach der Aufnahme auf gepufferten Daten.

### Testserie und Sprechtext im Overlay (31.10.2026)

Auf Wunsch des Nutzers zeigt das Overlay jetzt den zu sprechenden Text: `HT_SPEAK_PROMPT` (über `wake_install_test.py mic-capture --prompt "…"`, auf Rechner und TV geprüft: höchstens 48 Zeichen aus Buchstaben inkl. Umlaute, Ziffern, Leerzeichen und `,.?!-`). Vorschau „Gleich sagen: »…«“ in den Phasen davor, in der grünen Phase „Sage: »…«“. `NICHTS` erzeugt einen Lauf ohne Sprache: Überschrift „NICHTS SAGEN“, keine grüne Fläche. Ein ungültiger Text bricht vor dem Öffnen des Mikrofons ab.

Alle Läufe bei laufendem YouTube, je ein freigegebener geführter Test, Auswertung in der Test-App 0.4.0 auf dem TV (XNNPACK), Spuren danach gelöscht:

| Lauf | Gesprochen | TV-Ton (Referenz-RMS) | roh max. | AEC max. | erkannt |
| --- | --- | --- | --- | --- | --- |
| 1 | „Okay Nabu, wie spät ist es?“ ×2 | 1416 | 0,20 | **0,93** (11,4 s) | ja |
| 2 | „Okay Nabu“ ×2 | 738 | 0,63 | **0,96** (9,8 s) | ja |
| 3 | „Okay Nabu“, weiter weg/leiser (Overlay-Text) | 1455 | 0,13 | **0,97** (9,8 s) | ja |
| 4 | nichts (Overlay „NICHTS SAGEN“) | 720 | 0,0011 | 0,0011 | nein (korrekt) |

Beobachtungen: In allen Läufen keine Scores ≥ 0,05 außerhalb der eigentlichen Äußerung. Bei zweimal Gesagtem ergab sich jeweils nur ein zusammenhängender Trefferbereich (ca. 0,5–1 s); ob die zweite Äußerung nicht erkannt wurde oder mit der ersten verschmolz, lässt sich aus den Scores allein nicht trennen. Ohne Echo-Unterdrückung wäre keiner der Versuche erkannt worden. HyperTizen (PID 23992) blieb verbunden, YouTube mit derselben PID; nach jedem Lauf keine Testdateien und kein Testprozess mehr auf dem TV.

Grenzen: eine Person, ein Raum, YouTube-Inhalte, 4 Läufe mit zusammen etwa 50 s reinem TV-Ton. Für eine belastbare Fehlalarmrate sind deutlich längere Laufzeiten nötig (Streaming-Betrieb).

### Laden der installierten Laufzeit im SDK-Kontext (31.10.2026)

Frage: Kann ein Prozess im SDK-Kontext (der das Mikrofon öffnen darf) auch die TFLite-Laufzeit laden, sodass Aufnahme, AEC und Erkennung live in einem Prozess laufen? Freigegebener kopfloser Lauf (`WakeNativeProbe.dll --installed`, ohne Fenster und Mikrofon) mit Laufzeit, Modellen und Signal aus `/opt/usr/apps/org.example.htwake`:

```
IDENTITY User
DLOPEN libspeexdsp.so.1 loaded=True
DLOPEN libtensorflowlite_c.so loaded=False … failed to map segment from shared object
```

Der dotnet-Prozess läuft im SDK-Kontext mit dem SMACK-Label `User` (die Shell selbst: `System`). Er kann die Paketdateien lesen, aber die eigene Bibliothek (Label `User::Pkg::org.example.htwake::RO`) nicht ausführbar einblenden. Das erklärt vermutlich auch die früheren Ladefehler aus `sdk_tools`. Die genaue Regel (SMACK-Zugriff oder Mount-Option) ist nicht bestimmt; keine Sicherheitsregeln wurden verändert. Dateien entfernt, kein Prozess aktiv, HyperTizen verbunden.

Folgerung für den Live-Betrieb: Mikrofon (SDK-Kontext, `soundpath`) und Erkennung (App-Kontext) liegen in getrennten Prozessen. Nachgewiesen ist bereits, dass die App Dateien lesen kann, die EchoProbe im SDK-Kontext in `sdk_tools` schreibt. Vorgesehene Architektur:

1. Aufnahmeprozess (SDK-Kontext, aus EchoProbe): Mikrofon und Referenz blockweise, Speex-AEC je 10 ms, schreibt nur die AEC-Spur fortlaufend in einen begrenzten Ringpuffer bzw. eine FIFO in `sdk_tools`; Overlay mit Status/Trefferanzeige.
2. Erkennungsprozess (Test-App): liest die Spur, `WakeEngine` je 80 ms, meldet Treffer/Score über eine kleine Statusdatei zurück.
3. Beide mit Watchdog und harter Laufzeitgrenze; Audio bleibt im RAM bzw. im Ringpuffer auf dem TV und wird am Ende gelöscht.

Alternative (ungeprüft): Mikrofon direkt in der App über die Tizen-Audio-API mit dem öffentlichen Privileg `recorder`; offen, ob der TV dort das Fernfeldmikrofon liefert und wie die digitale Tonreferenz erreichbar wäre.

### Live-Modus (vorbereitet, lokal geprüft)

- `EchoProbe.dll --live` (SDK-Kontext): öffnet Mikrofon und Referenz wie im geführten Test, rechnet die Referenz blockweise mit einem dauerhaften Speex-Resampler (`EchoDsp.StreamResampler`) auf 16 kHz, misst in den ersten 8 s (Overlay „BITTE STILL BLEIBEN“) die Verzögerung wie der Offline-Pfad und richtet die beiden Warteschlangen danach einmalig aus. Danach läuft die Speex-AEC je 10 ms; die echo-unterdrückte Spur wird fortlaufend an `/home/owner/share/tmp/sdk_tools/ht-wake-live.pcm` angehängt. Plan: 0–8 s still, 8–28 s Sprechphase mit Overlay-Text, 28–32 s still; 70-s-Watchdog; Geräte und Gruppe werden danach zurückgesetzt. Selbsttest: Phasengrenzen und Warteschlange.
- Test-App 0.5.0: Existiert die Live-Datei beim Start, liest die App sie mit, während sie wächst (`Follow`), bewertet je 80 ms und meldet `LIVE_HIT` (höchstens einer pro Sekunde, mit Rückstand zur Echtzeit) sowie `LIVE_SUMMARY`. Ende, wenn die Datei 3 s nicht wächst, spätestens nach 60 s.
- Lokal geprüft: Der Piper-Satz „Okay Nabu, wie spät ist es?“ in Echtzeit in eine wachsende Datei geschrieben → `LIVE_HIT` bei 2,00 s Audiozeit, Rückstand ≈ 0 s, 3,8 ms je Block. Auf dem TV noch nicht ausgeführt.
- `tools/wake_install_test.py live --approved --prompt "Okay Nabu"` startet beides nach Ende der `sdk-exec`-Sitzung; `mic-log`, `launch-result`, `mic-cleanup` (löscht auch die Live-Datei) wie gehabt.

#### Erster Live-Lauf auf dem TV (abgebrochen)

Freigegeben bei laufendem YouTube, Test-App 0.5.0 installiert (`Update|SUCCESS`). Der erste Startversuch tat nichts: Ein einzelner `sdk-exec`-Befehl mit 434 Zeichen überschritt das Argumentlimit der Firmware (`NO_CAPTURED_OUTPUT`, kein Prozess, keine Aufnahme); `live` startet EchoProbe und App deshalb mit zwei kurzen Befehlen. Der zweite Versuch: Overlay und Einmessung liefen (`LIVE_ALIGNED lag_ms=155`), unmittelbar danach brach EchoProbe mit `PCM discontinuity 1 -32` ab – Überlauf der Referenz, weil die einmalige Verzögerungsschätzung die Leseschleife länger blockierte als der 100-ms-ALSA-Puffer reicht. Geräte und Gruppe wurden zurückgesetzt; die App folgte nur 2,9 s Audio (keine Treffer, 18 ms je Block parallel zur Aufnahme). Alle temporären Dateien entfernt, kein Prozess aktiv, HyperTizen verbunden, YouTube mit derselben PID.

Korrektur: Im Live-Modus 1-s-ALSA-Puffer für Mikrofon und Referenz (`OpenDevices(..., latencyUs)`); der geführte Test bleibt bei 100 ms. Nicht automatisch wiederholt.

#### Zweiter Live-Lauf (abgebrochen) und Korrektur der Leseschleife

Freigegebene Wiederholung mit 1-s-Puffern: Einmessung erfolgreich (`lag_ms=129.5`, Korrelation 0,54), danach erneut `PCM discontinuity 1 -32`. Der Puffer war also nicht die Ursache. Die AEC selbst ist schnell genug (geführte Läufe: ca. 0,7 s Rechenzeit für 20 s Audio). Ursache: Die Schleife las pro Durchlauf höchstens 960 Referenz-Frames (20 ms bei 48 kHz); sobald ein Durchlauf mit AEC und Dateischreiben länger dauerte, fiel die Referenz bis zum Überlauf zurück. Im geführten Test fiel das nicht auf, weil dort erst nach der Aufnahme gerechnet wird. Die App sah wieder nur 2,9 s (keine Treffer). Danach alles entfernt, kein Prozess aktiv, HyperTizen verbunden, YouTube mit derselben PID.

Korrektur: Pro Durchlauf wird jedes Gerät bis `EAGAIN` geleert (Blöcke bis 100 ms, höchstens 20 Lesevorgänge), die Datei wird nur alle 80 ms geleert, und ein Überlauf meldet seinen Zeitpunkt (`at_ms`). Nicht automatisch wiederholt.

#### Dritter Live-Lauf (abgebrochen): Ausrichtung blockierte die Schleife

Mit leergelesenen Geräten: Einmessung `lag_ms=146.5` (Korrelation −0,46, schwächer als zuvor), dann `PCM discontinuity 1 -32 at_ms=8264` – 240 ms nach Beginn der Ausrichtung. Die einmalige Verzögerungsschätzung (Downsampling und Korrelation über 8 s) blockiert die Leseschleife etwa 0,2 s; der Hardwarepuffer der Referenz ist offenbar kleiner als die angeforderte 1 s. Danach alles entfernt, kein Prozess aktiv, HyperTizen verbunden, YouTube mit derselben PID.

Korrektur: Die Schätzung läuft auf einem Hintergrund-Thread mit einer Kopie der Einmessdaten; die Schleife liest weiter. Ist das Ergebnis da, werden die Warteschlangen mit den bis dahin empfangenen Gesamtzahlen ausgerichtet (beide Ströme beginnen beim Aufnahmestart; die Verschiebung ist zeitunabhängig). `LIVE_ALIGNED` meldet jetzt auch den Zeitpunkt. Nicht automatisch wiederholt.

#### Vierter Live-Lauf: erfolgreich

Freigegeben bei laufendem YouTube, Overlay „Sage: »Okay Nabu«“; laut Nutzer viermal „Okay Nabu“ gesprochen → 3 von 4 live erkannt, keine Treffer außerhalb der Äußerungen.

```
LIVE_ALIGNED lag_ms=113 correlation=0.48 at_ms=8175
LIVE_CLOSED group_restored=True written_s=26.73
LIVE_HIT audio_s=4.56 score=0.866
LIVE_HIT audio_s=7.84 score=0.890
LIVE_HIT audio_s=9.44 score=0.903
LIVE_SUMMARY chunks=334 audio_s=26.72 hits=3 max_score=0.9677 max_behind_s=0.05 p50_ms=21.2 p95_ms=27.2 xnnpack=embedding=on,classifier=on
```

Die Ausrichtung im Hintergrund dauerte 150 ms, ohne Überlauf. Die Spur beginnt mit dem beim Ausrichten vorhandenen Warteschlangeninhalt (etwa 3 s vor 8,2 s Aufnahmezeit); `audio_s` ist auf den Spuranfang bezogen, die Treffer liegen damit etwa bei 9,8/13,0/14,6 s Aufnahmezeit, also in der Sprechphase (8–28 s). Die negativen `behind_s`-Werte der einzelnen Treffer sind ein Artefakt dieses Anfangsrückstands; maßgeblich ist `max_behind_s=0.05`: Die Erkennung lag höchstens 50 ms hinter dem geschriebenen Audio. Pro 80-ms-Block 21 ms (p95 27 ms) parallel zur Aufnahme. Danach alle Dateien entfernt, kein Prozess aktiv, HyperTizen verbunden, YouTube mit derselben PID.

Offen: Ursache des verpassten vierten Versuchs (zu kurze Pause, Lautstärke, TV-Ton oder Debounce von 1 s – aus den Scores allein nicht bestimmbar); Trefferanzeige im Overlay; Spur vor dem Ausrichten nicht mitliefern (Rückstand); längere Läufe für Fehlalarme; danach Übergabe an Home Assistant nach einem Treffer.

### Trefferanzeige im Overlay (vorbereitet)

Auf Wunsch des Nutzers zeigt der Live-Modus Treffer direkt am TV an. Weil Overlay (EchoProbe, SDK-Kontext) und Erkennung (Test-App 0.6.0) in getrennten Prozessen laufen, schreibt die App je Treffer eine Zeile `<audio_s> <score>` nach `/home/owner/share/tmp/sdk_tools/ht-wake-live-hits.txt` (kein Audio). EchoProbe löscht die Datei beim Start, prüft sie alle 100 ms und zeigt je neuer Zeile 1,5 s lang „ERKANNT: »Okay Nabu«“ mit Score auf blauem Grund; danach kehrt der aktuelle Hinweis zurück. Die Anzeige wird über die Ecore-Warteschlange ohne Warten ausgelöst, damit die Leseschleife nicht blockiert (`OVERLAY_HIT` im Log). Fehler beim Lesen der Datei werden als `HITFILE_ERROR` gemeldet und brechen die Aufnahme nicht ab. `mic-cleanup` löscht auch die Trefferdatei. Lokal geprüft: Trefferzeile wird geschrieben.

Am TV (31.10., Test-App 0.6.0, freigegeben bei laufendem YouTube): Nutzer sprach sechsmal „Okay Nabu“ → 6 von 6 live erkannt (0,88–0,97, max. 0,977), kein Fehlalarm; alle sechs als `OVERLAY_HIT` angezeigt, vom Nutzer jedes Mal gesehen; kein `HITFILE_ERROR` – EchoProbe (SDK-Kontext) liest die von der App geschriebene Trefferdatei. Die Spur begann bei etwa 5,26 s Aufnahmezeit; die Anzeige folgte jeweils etwa 0,2 s nach dem Ende des erkannten 80-ms-Blocks (inklusive 100-ms-Abfrage). Erkennung nie hinter Echtzeit (`max_behind_s=0.00`), 22 ms je Block. Einmessung 119 ms bei Korrelation −0,40. Danach alle Dateien entfernt, kein Prozess aktiv, HyperTizen verbunden, YouTube mit derselben PID. Prozessnummern auf dem TV laufen bei 32 768 über; eine niedrige PID ist kein Neustart (Uptime geprüft).

### Längere Live-Läufe und Spur ohne Rückstand (vorbereitet)

- `HT_LIVE_SPEAK_SECONDS` (über `wake_install_test.py live --seconds N`, 10–120 s, Standard 20) verlängert die Sprechphase, z. B. für Fehlalarmläufe mit `--prompt NICHTS`. EchoProbe-Watchdog = Laufzeit + 40 s; die App folgt bis 180 s (Watchdog 200 s). Overlay-Text im Fehlalarmlauf ohne feste Sekundenangabe.
- Nach dem Ausrichten verwirft EchoProbe den Rückstand beider Warteschlangen bis auf 10 ms; die Spur beginnt damit nahe Echtzeit (`LIVE_ALIGNED track_start_ms=…`), Trefferzeiten sind direkt auf diesen Startpunkt bezogen.
- Test-App 0.7.0. Lokal: Build und Selbsttests (inkl. Grenzen 10/120 s) bestanden; auf dem TV noch nicht ausgeführt.

#### Fehlalarmlauf über 2 Minuten (31.10.2026)

Test-App 0.7.0, freigegeben bei laufendem YouTube, `live --prompt NICHTS --seconds 120`, Nutzer sprach nicht. Ergebnis: 123,8 s live verarbeitet (1548 Blöcke), **0 Treffer**, höchster Score 0,0012; Spur begann bei 8,15 s (Rückstand verworfen), höchstens 0,16 s hinter Echtzeit, 22 ms je Block (p95 31 ms). Einmessung 99 ms. Danach alle Dateien entfernt, kein Prozess aktiv, HyperTizen verbunden, YouTube mit derselben PID. Zusammen mit den übrigen Läufen etwa 3 Minuten TV-Ton ohne Fehlalarm – für eine belastbare Rate (z. B. pro Stunde) noch zu kurz.

### Übergabe an Home Assistant nach einem Treffer

Nur wenn `HT_ASSIST_URL` gesetzt ist (`wake_install_test.py live --assist`, Empfänger `tools/assist_test.py receive` muss laufen): Nach dem **ersten** Treffer puffert EchoProbe die nächsten 8 s (roh und AEC, nur RAM), das Overlay zeigt „ERKANNT – JETZT FRAGE STELLEN“, danach geht genau eine Übertragung auf einem Hintergrund-Thread an den einmaligen LAN-Empfänger (nur TV-IP, zufälliger Pfad, 7–9 s). Der Empfänger führt die lokale HA-Pipeline nur von STT bis STT aus (faster-whisper, keine Intents, keine Befehle, keine Sprachausgabe). Ohne URL bleibt alles auf dem TV. Die URL wird mit einem eigenen kurzen Befehl in eine 0600-Datei in `sdk_tools` geschrieben (Argumentlimit) und beim Aufräumen gelöscht. Puffer werden nach dem Senden gelöscht. Lokal gebaut, Selbsttest bestanden; benötigt eine eigene Freigabe für die Audioübertragung.

#### Erster Übergabetest (31.10.2026)

Freigegeben mit konkreten Daten (8 s nach dem ersten Treffer, roh und AEC), Ziel (einmaliger Empfänger auf dem Rechner, dann HA-Pipeline „Vollständiger lokaler Assistent“) und Zweck (nur STT). Ablauf am TV bei laufendem YouTube:

```
LIVE_ALIGNED track_start_ms=8152 lag_ms=88.5
HANDOFF_COLLECTING seconds=8
OVERLAY_HIT audio_s=3.76 score=0.76 at_ms=12096
HANDOFF_UPLOAD seconds=8.0
ASSIST_UPLOAD_ACCEPTED
OVERLAY_HIT audio_s=18.24 score=0.89 at_ms=26509
LIVE_CLOSED group_restored=True written_s=23.85
LIVE_SUMMARY hits=2 max_score=0.9728 max_behind_s=0.17 p50_ms=21.2
```

Erkannter Text (faster-whisper de, nur STT, keine Intents/Befehle/TTS): AEC-Spur **„Wie spät ist das?“** (gesprochen war sinngemäß „Wie spät ist es?“); Rohspur „Ich bin das das. Ja, für ein Haus ist das nicht zu schlecht. …“ – überwiegend TV-Ton. Ohne Echo-Unterdrückung wäre die Frage nicht verwertbar. Der Nutzer sagte zweimal „Okay Nabu“; beide wurden erkannt (2 von 2, kein Fehlalarm). Der zweite Treffer wurde nur angezeigt (eine Übergabe je Lauf). Danach alle Dateien inklusive URL-Datei entfernt, Empfänger geschlossen, kein Prozess aktiv, HyperTizen verbunden, YouTube mit derselben PID. Transkript privat unter `.private/backups/assist-recognition.json`.

Damit ist die gewünschte Reihenfolge erstmals vollständig gezeigt: Wake Word auf dem TV → Trefferanzeige → begrenztes Sprachfenster → Home-Assistant-Spracherkennung. Noch offen für den echten Betrieb: direkter TV→HA-Weg ohne Testempfänger (Token-Handhabung), Ausführung von Befehlen und Antwort (bewusste Entscheidung des Nutzers, lokaler Agent oder Claude), Dauerbetrieb und Autostart.

### Antwortausgabe und Absenkung der laufenden App (lesend geprüft, nicht gebaut)

Lesende Prüfung am TV (31.10.2026, YouTube lief, nichts gestartet): Vorhanden sind `libcapi-media-sound-manager.so.0.6.30` mit `sound_manager_create_stream_ducking`, `…activate_ducking`, `…deactivate_ducking`, `…destroy_stream_ducking`, `sound_manager_create_stream_information`, `sound_manager_acquire_focus`; `libcapi-media-audio-io.so.0.5.38` mit `audio_out_create_new`, `audio_out_prepare`, `audio_out_write`, `audio_out_set_sound_stream_info`, `audio_out_destroy`; `libcapi-media-wav-player.so.0.3.3` mit `wav_player_start_new`/`wav_player_stop`; .NET-Assemblies `Tizen.Multimedia.AudioIO` und `Tizen.Multimedia.MediaPlayer`. Das belegt nur vorhandene Exporte, nicht deren Nutzbarkeit im App-Kontext (Privilegien, Verhalten von YouTube bei Fokus/Ducking, Ausgabe über ARC-Soundbar).

Geplante Stufen, jeweils mit eigener Freigabe:

1. Kurze Piper-Antwort (auf dem Rechner erzeugt, als Datei im Testpaket bzw. über `sdk_tools`) in der Test-App abspielen, ohne Absenkung: Ausgabe über die Soundbar? Läuft YouTube weiter (Audiofokus)?
2. Absenkung nur für die Dauer der Antwort über Sound-Manager-Ducking (Privileg `http://tizen.org/privilege/volume.set` ins Testpaket); Rückkehr garantiert im `finally` und per Watchdog, keine Änderung der System- oder Soundbar-Lautstärke.
3. Prüfen, dass die eigene Antwort über die AEC-Referenz unterdrückt wird und kein Wake Word auslöst.

Risiken: Lautstärke/Audiofokus gelten als potenziell unterbrechend; vorher klären, wie YouTube reagiert (leiser, Pause, Fokusverlust) und wie der vorherige Zustand wiederhergestellt wird.

#### Stufe 1: Antwort abspielen ohne Absenkung (31.10.2026)

Test-App 0.8.0 (`AnswerPlayback.cs`): Liegt die Auslösedatei `ht-wake-play.txt` in `sdk_tools`, spielt die App einmal `res/test/answer.pcm` über `audio_out` (16 kHz Mono S16_LE, Standard-Stream, keine Lautstärke-, Fokus- oder Ducking-Änderung). Die Antwort ist eine auf dem Rechner per lokalem Piper (HA `tts.piper`) erzeugte Ansage „Hallo, hier ist Home Assistant. Das ist ein Test der Sprachausgabe auf dem Fernseher.“ (7,25 s). `wake_install_test.py play --approved` legt die Auslösedatei an und startet die App; `mic-cleanup` löscht sie.

Freigegeben bei laufendem YouTube: `PLAY_STARTED seconds=7.25`, `PLAY_DONE wall_ms=7623`, `PASS answer playback`; YouTube mit derselben PID, HyperTizen verbunden, alles entfernt. Hörbarkeit über die Soundbar und Verhalten von YouTube (weiterlaufend, gemischt) bestätigt der Nutzer separat.

Stufe 2 (Absenkung) offen: Der eigene Ausgabestrom muss dafür einen anderen Stream-Typ bekommen (z. B. Sprachinformation über `sound_manager_create_stream_information` + `audio_out_set_sound_stream_info`), sonst würde das Ducking des Medien-Streams auch die eigene Antwort absenken. Die Enum-Werte und Privilegien (`volume.set`) vorher anhand der Tizen-6-Header prüfen.

#### Stufe 2: Antwort mit Absenkung der laufenden App (31.10.2026)

Nutzer bestätigte zu Stufe 1: Ansage über die Soundbar gehört, YouTube lief weiter. Für Stufe 2 Enum-Werte und Signaturen aus den Tizen-Quellen geprüft (`sound_manager.h`: `SOUND_STREAM_TYPE_MEDIA`=0, `…VOICE_INFORMATION`=5; TizenFX: Ducking `create(target, callback, user, out handle)`, `activate(handle, duration ≤ 3000 ms, ratio < 1.0)`, Privileg `http://tizen.org/privilege/volume.set`).

Test-App 0.9.0: Paket mit genau dem Privileg `volume.set` (vom TV bei Stufe PUBLIC angenommen; das Build prüft, dass sonst keines enthalten ist). Bei Auslöseinhalt `duck`: eigener Ausgabestrom als Sprachinformation (kein Fokus), Medien-Streams mit 500 ms Übergang auf 30 % abgesenkt, 600 ms warten, Ansage, im `finally` Absenkung aufheben und 600 ms Übergang abwarten, alle Handles freigeben. `wake_install_test.py play --approved --duck`.

Freigegeben bei laufendem YouTube: `DUCKING_ACTIVATE rc=0`, `PLAY_STARTED seconds=7.25`, `PLAY_DONE wall_ms=8222`, `DUCKING_DEACTIVATE rc=0`, `PASS answer playback`. Der Ducking-Status-Callback meldete sich nicht (vermutlich mangels eigener Ereignisschleife im Testprogramm). YouTube mit derselben PID, HyperTizen verbunden, alles entfernt. Der Nutzer bestätigte: YouTube wurde hörbar leiser, kehrte danach auf normale Lautstärke zurück und lief weiter. System- und Soundbar-Lautstärke wurden nicht verändert.

## Einrichtung auf dem TV: Home-Assistant-Zugang und Pipeline (vorbereitet)

Entscheidungen des Nutzers (31.10.2026): Auf dem TV wird **nur das Home-Assistant-Token** gespeichert (KI-Schlüssel bleiben in Home Assistant und werden über die Pipeline gewählt); die Einrichtungsseite läuft im **Starthelfer** (Port 8097); nach dem Aktivierungswort darf die gewählte Pipeline **vollständig** laufen (STT → Konversationsagent inkl. Gerätesteuerung → Sprachausgabe).

`src/helper/service/assistant.js`:
- `GET /assistant`: statische Seite ohne Geheimnisse. Der Browser verbindet sich mit dem eingegebenen Token direkt per WebSocket mit Home Assistant und lädt `assist_pipeline/pipeline/list` (bevorzugte Pipeline vorausgewählt, STT/Agent/TTS angezeigt).
- `GET|POST|DELETE /assistant/config`: nur mit Capture- oder Control-Token („TV-Schlüssel“). Eingaben werden streng geprüft (URL, Token-Zeichen, Pipeline-ID). Das Token wird als Übergabedatei geschrieben und sofort vom SDK-Benutzer mit `umask 077` nach `sdk_tools/ht-assistant.json` (0600) kopiert, die Übergabedatei gelöscht; das Token erscheint in keiner Befehlszeile. Der Helper behält nur Metadaten (Adresse, Pipeline, letzte vier Token-Zeichen, Zeit) in `ht-assistant-meta.json`.
- Test `tests/assistant.test.cjs` (in `make test`): Validierung inkl. Injektionsversuchen, Token nur in 0600-Datei, nie in Befehlen, Metadaten und Seite ohne Geheimnisse, Löschen.

Nicht installiert: Das erfordert ein Update des produktiven Starthelfers (kurze Unterbrechung der LED-Aufnahme) und eine eigene Freigabe. Offen: Grenze, dass Anmeldedaten im LAN unverschlüsselt über HTTP laufen (wie bei HA selbst ohne TLS); der direkte Pipeline-Client auf dem TV.

## Direkter Home-Assistant-Client auf dem TV (vorbereitet, am Rechner gegen HA geprüft)

`src/diagnostics/echo/HaAssistant.cs` (in EchoProbe, SDK-Kontext): liest `sdk_tools/ht-assistant.json` (vom Helper hinterlegt), verbindet sich per `ClientWebSocket` mit `/api/websocket`, holt mit `assist_pipeline/pipeline/get` die TTS-Einstellungen der gewählten Pipeline und startet `assist_pipeline/run` von `stt` bis `intent` (Konversationsagent, darf laut Nutzerentscheidung Geräte steuern). Das echo-unterdrückte Audio nach dem ersten Treffer geht in 100-ms-Rahmen als Binärnachrichten an den STT-Handler, bis HA das Sprechende meldet (`stt-vad-end`), spätestens nach 8 s. Die Antwort (`intent_output.response.speech.plain.speech`) wird per `tts_get_url` mit der TTS-Engine der Pipeline als 16-kHz-Mono-WAV erzeugt (auch gestreamte WAV ohne Längenangabe) und mit `AnswerAudio` (gemeinsam mit der Test-App, `common-audio/AnswerAudio.cs`) bei abgesenkter laufender App abgespielt. Eine Anfrage je Lauf; 40-s-Abbruch; Fehler → rotes Symbol.

Overlay: `GuidedOverlay` zeigt `AssistantIcon` unten rechts – Zuhören ab dem Treffer, Denken ab Sprechende, Antworten während der Wiedergabe, Fehler 3 s, danach ausgeblendet.

Am Rechner gegen den echten Home Assistant geprüft (`EchoProbe --ha-host-test`, Token nur per Umgebungsvariable, Pipeline „Vollständiger lokaler Assistent“, synthetische Piper-Frage „Wie spät ist es?“): Ereignisse `run-start … stt-end … intent-end … run-end` vollständig, Antwort-WAV 2,37 s geladen. Die Spracherkennung verstand die Kunststimme falsch („Wie schmelt wisst ihr es?“ → „Entschuldigung, das habe ich nicht verstanden“); mit echter Stimme war die Erkennung zuvor deutlich besser. Auf dem TV noch nicht ausgeführt: benötigt Helper-Update (Einrichtungsseite) und eine Freigabe für den Live-Test mit Home Assistant.

#### Erster Live-Test mit Home Assistant direkt (abgebrochen) und Korrektur

Starthelfer aktualisiert (freigegeben; `tv.py update-helper`): Seite erreichbar, ohne Schlüssel 401, Aufnahme blieb unter derselben PID verbunden (der Aufnahmeprozess war schon etwa 19 Minuten vorher von der Überwachung neu gestartet worden, TV-Uptime 6 h, nicht durch das Update). Der Nutzer richtete die Seite selbst ein: Adresse `http://homeassistant.local:8123`, Pipeline „Zuhause“ (Agent laut Bestand Claude, lokale Intents bevorzugt), Token nur in `ht-assistant.json` (0600, SDK-Benutzer). Die Shell löst `homeassistant.local` über DNS auf.

Live-Test (freigegeben): Treffer 0,84, Symbol und „JETZT FRAGE STELLEN“ erschienen, dann `ASSISTANT_ERROR WebSocketException Unable to connect to the remote server` und bei 20,6 s `PCM discontinuity 0 -32` (Mikrofon-Überlauf). Die App sah die Spur danach nur noch stoßweise (11,4 s, bis 0,98 s Rückstand) – die Leseschleife verhungerte nach dem Start des HA-Clients. Wahrscheinliche Ursache: Erstes Laden/JIT der Netzwerk-, WebSocket- und JSON-Bibliotheken und blockierende Namensauflösung parallel zur Aufnahme auf der ARM-CPU; außerdem konnte der dotnet-Prozess den Namen nicht verbinden.

Korrektur: `HaAssistant.Prepare()` vor dem Start der Geräte – Namensauflösung (Fallback `HT_HA_ADDRESS`, vom Startskript per `getent` aus den nicht-geheimen Metadaten ermittelt), einmal verbinden, anmelden, Pipeline-TTS-Daten laden; das wärmt den Netzwerkcode vor und prüft die Verbindung früh (bei Fehler nur Wake Word, rotes Symbol). Der eigentliche Lauf nutzt diese Daten; bei Fehler endet die Audioübergabe sofort; Schleifenstillstände über 250 ms werden protokolliert (`LOOP_STALL`). Am Rechner mit Hostnamen geprüft: `HA_RESOLVE dns 192.168.69.182`, vollständiger Lauf, STT „Okay, Nabu, wie wird das Wetter?“, Antwort-WAV 2,4 s. Nicht automatisch wiederholt.

#### Zweiter Live-Test mit Home Assistant: Anfrage vollständig, Antwort nicht abgespielt

Freigegeben bei laufendem YouTube, Pipeline „Zuhause“. `HA_RESOLVE fallback 192.168.69.182` (der dotnet-Prozess löst den Namen nicht auf, die Shell-Auflösung griff), `ASSISTANT_PREPARED ms=207`, Treffer 0,90, danach `run-start`, `stt-start`, `stt-vad-start`, `stt-vad-end`, `stt-end`, `intent-start`, 12× `intent-progress` (gestreamte Agentenantwort), `intent-end`, `run-end` – die Anfrage lief also vollständig durch. Genau beim Sprechende (`stt-vad-end`, Wechsel auf „Denken“) stand die Leseschleife 994 ms (`LOOP_STALL`), das Mikrofon lief über, EchoProbe brach ab, bevor die Antwort abgespielt werden konnte. Der Nutzer stellte die Frage, bekam aber keine Antwort.

Wahrscheinliche Ursache: Das Overlay ist ein 1920×1080-Fenster mit Software-Rendering über Wayland-SHM; das Symbol wurde 30-mal je Sekunde neu gezeichnet. Zusammen mit YouTube, Aufnahme, AEC und Erkennung reicht die CPU dann nicht. Korrektur: Symbol 10 Bilder/s; ein Geräteüberlauf nach dem Treffer beendet die Aufnahme geordnet (`CAPTURE_STOPPED_EARLY`), die Anfrage läuft weiter und die Antwort wird trotzdem abgespielt. Nicht automatisch wiederholt.

#### Dritter Live-Test mit Home Assistant: vollständige Kette mit gesprochener Antwort

Freigegeben bei laufendem YouTube, Pipeline „Zuhause“. Ablauf am TV:

```
HA_RESOLVE fallback 192.168.69.182 · ASSISTANT_PREPARED ms=235
OVERLAY_HIT score=0.96 → ASSISTANT_LISTENING
HA_EVENT run-start · stt-start · stt-vad-start · stt-vad-end · stt-end · intent-end · run-end
ASSISTANT_RESULT ms=10676    STT „Wie spät ist das?“
                             Antwort „Es ist gerade 21:14 Uhr am Samstag, dem 31. Oktober 2026, ma tsmukan.“
DUCKING_ACTIVATE rc=0 · DUCKING_STATE ducked=True · PLAY_STARTED seconds=8.44
LOOP_STALL ms=927 at_ms=28233 · CAPTURE_STOPPED_EARLY (beide Geräte, -32)
PLAY_DONE wall_ms=9482 · DUCKING_DEACTIVATE rc=0 · DUCKING_STATE ducked=False
ASSISTANT_SPOKEN ms=20799 · LIVE_CLOSED group_restored=True · ECHO_EXIT=0
```

Der Nutzer bekam die Antwort, sah die Farbwechsel des Symbols (blau → violett → grün) und bestätigte unveränderte YouTube-Wiedergabe. Erstmals vollständig gezeigt: Aktivierungswort auf dem TV → Symbol → Sprachfenster direkt an Home Assistant (ohne Rechner) → Agent → Sprachausgabe am TV mit abgesenkter laufender App. Der Zusatz „ma tsmukan“ stammt aus der Agentenantwort selbst. Gut 10 s vom Treffer bis zur fertigen Antwort (Sprechende, STT, Claude). Während der Wiedergabe stand die Aufnahmeschleife erneut knapp 1 s; die Absicherung beendete die Aufnahme geordnet, ohne die Antwort zu verlieren. Offen: Ursache der Stillstände (CPU-Last durch Overlay-Rendering, Audioausgabe, GC) messen und beseitigen, damit die Aufnahme dauerhaft laufen kann. Danach alles entfernt, kein Prozess aktiv.

### Stillstände der Aufnahmeschleife: getrennter Lese-Thread (vorbereitet)

Befund aus dem letzten Lauf: `LOOP_STALL ms=927 at_ms=28233` endete direkt vor `CUE 2 elapsed_ms=28241` – der Overlay-Wechsel `Cue` wartet bis zu 1 s auf die EFL-Hauptschleife. Grundproblem: Lesen, Resampling, AEC, Dateischreiben, Trefferabfrage und Overlay-Aufrufe liefen in einer Schleife; jede Verzögerung darin ließ die Geräte überlaufen.

Änderung in `LiveStream.cs`:
- `AlsaReader`: eigener Thread (Priorität „Highest“, unter Linux ohne Rechte ggf. wirkungslos), der nur `snd_pcm_readi` beider Geräte ausführt und die Rohdaten in eine Warteschlange legt (Abbruch bei mehr als ~10 s Rückstand). Er meldet eigene Pausen über 150 ms als `READER_STALL` mit GC-Zählern; damit lässt sich unterscheiden, ob der ganze Prozess pausierte (GC/CPU) oder nur die Verarbeitung (`LOOP_STALL`).
- Die Verarbeitung liest nur noch aus der Warteschlange; Fehler des Lesers werden wie bisher behandelt (vor einem Treffer Abbruch, danach geordnetes Ende mit Antwort).
- Overlay-Wechsel im Live-Modus über `GuidedOverlay.Post` ohne Warten.
- Am Ende wird der Lese-Thread gestoppt und abgewartet, bevor die Geräte geschlossen werden.
- Interne Warteschlangen fassen 12 s.

Selbsttest: Leser mit nachgebildeter Lesefunktion (Daten, EAGAIN, Überlauf der Referenz wird gemeldet).

Am TV (31.10.2026, freigegeben, Pipeline „Zuhause“): kein `LOOP_STALL`, kein `READER_STALL`, kein `CAPTURE_STOPPED_EARLY`; Aufnahme lief bis zum Ende (23,85 s Spur), auch während einer 18,5-s-Antwort mit Ducking; Erkennung höchstens 0,09 s hinter Echtzeit, 16 ms je Block. Die Stillstände sind damit behoben.

Achtung, Agentenaktion: STT erkannte „Wohnzimmer nicht raus.“; der Agent (Claude) schaltete daraufhin sechs Lichter im Wohnzimmer aus („Esstisch, Wohnzimmer, Wohnzimmer RGB, Fischis Light, Tv board und Couch Wled“) und meldete das in der gesprochenen Antwort. Der Nutzer bestätigte: Das Ausschalten war gewollt (gesprochen sinngemäß „Wohnzimmer Licht aus“; STT „Wohnzimmer nicht raus.“, der Agent interpretierte es richtig). YouTube lief unverändert. Erster Gerätebefehl per Sprache über das Aktivierungswort auf dem TV.

## Sprachassistent als Dauerdienst mit Autostart (vorbereitet)

- **Sprachdienst** `EchoProbe --service` (`ServiceMode.cs`, SDK-Kontext): Mikrofon und digitale TV-Referenz bleiben offen (eigener Lese-Thread), Verzögerung wird nach 8 s automatisch eingemessen (bei stummem TV Standard ~100 ms), AEC je 10 ms. Die echo-unterdrückte Spur geht in 80-ms-Blöcken über die FIFO `sdk_tools/ht-wake-stream` an die Erkennung; ein eigener Schreib-Thread wartet auf den Leser und verwirft bei Rückstand. Treffer aus `ht-wake-live-hits.txt` (atomar übernommen) öffnen je eine Home-Assistant-Anfrage; weitere Treffer während einer Anfrage und 1,5 s nach der eigenen Antwort werden ignoriert (Schutz vor Selbstauslösung). Kein Hinweistext (`GuidedOverlay.Quiet`), nur das Symbol. Status alle 2 s in `/tmp/hypertizen-voice-status.json` (läuft, PID, eingemessen, Treffer, Anfragen, Fehler); Ende über `/tmp/hypertizen-voice.stop`. Scheitert die Vorab-Verbindung zu HA beim Start, wird sie beim nächsten Treffer erneut versucht.
- **Erkennung** Test-App 1.0.0: Liegt die FIFO vor, liest die App sie dauerhaft (ohne Test-Watchdog), schreibt Treffer und alle 5 s `ht-wake-heartbeat.txt`, öffnet bei Dienstneustart neu und endet bei der Stopp-Datei.
- **Überwachung im Starthelfer** (`voice-controller.js`): gespeicherter Wunsch (`ht-voice-config.json`), stellt EchoProbe aus dem eigenen Paket bereit, startet den Dienst per `runSDK` (mit `HT_HA_ADDRESS` aus `getent`) und die App per `0 was_execute`; prüft alle 10 s Dienst-PID und Herzschlag der App, startet bei Ausfall neu (Backoff bis 60 s); erster Start 20 s nach Helper-Start (nach der Aufnahme). Nach dem Speichern eines neuen HA-Zugangs wird der Dienst neu gestartet.
- **Webseite** `/assistant`: neuer Abschnitt „Sprachdienst“ mit Status (Dienst, Erkennung, eingemessen, Treffer, Anfragen, Fehler; alle 5 s), Ein/Aus und **Absenkung** (an/aus; laufende App auf 15/30/50/70 %). Die Einstellung liegt in `ht-voice-settings.json` (nicht geheim) und gilt ab der nächsten Antwort. Endpunkte `/assistant/service` und `/assistant/settings` mit TV-Schlüssel.
- Tests: `tests/assistant.test.cjs` prüft zusätzlich die Absenkungs-Einstellungen; EchoProbe-Selbsttests bestanden. Installiert (31.10.2026, freigegeben): Test-App 1.0.0 (`Update` erfolgreich) und Starthelfer (`tv.py update-helper`; Aufnahme lief unter derselben PID weiter). `/assistant/service` meldet Überwachung aktiv, Dienst aus (Standard), Absenkung 30 %.

### Dauerdienst in Betrieb (31.10.2026)

Vom Nutzer auf der Seite eingeschaltet (Absenkung von ihm auf 70 % gestellt). Lesende Prüfung etwa 2 Minuten später: Dienst läuft (gestartet durch die Überwachung im ersten Versuch), Erkennung aktiv (Herzschlag aktuell, 1325 Blöcke ≈ 106 s Audio), eingemessen (58,5 ms), 2 Treffer, 2 Anfragen, 0 Fehler. Letzte Anfrage: Antwort nach 12,7 s, 15,2 s gesprochen, Ducking aktiv/aufgehoben (`rc=0`). Prozesse `EchoProbe.dll --service` und `WakeNativeProbe.dll` laufen, FIFO vorhanden (`prw-r--r-- sdk soundpath`). LED-Aufnahme unverändert (PID 8764, verbunden). Damit läuft der Assistent ohne Testfenster: Aktivierungswort jederzeit, mehrere Anfragen nacheinander, Autostart über den Starthelfer.

Offen: Autostart nach einem echten Kaltstart des TV beobachten; Langzeitstabilität (Speicher, CPU, Stillstände) über Stunden; Fehlalarmrate im Alltag; Verhalten bei HDMI-Quellen/anderen Apps; Erkennungsgüte von faster-whisper.

### „Okay Nabu, stopp“ und Folgefragen (vorbereitet, am Rechner gegen HA geprüft)

- **Unterbrechen:** Treffer werden während Zuhören, Denken und Antwort nicht mehr ignoriert. Ein neuer Treffer bricht die laufende Unterhaltung ab (Wiedergabe endet zwischen zwei 100-ms-Blöcken, Ducking wird im `finally` aufgehoben, HA-Anfrage per CancellationToken beendet) und öffnet ein neues Zuhör-Fenster. Die AEC hält die eigene Antwort aus dem Mikrofonsignal. Jede Anfrage hat eine eigene Audio-Warteschlange (`SpeechSink`), damit eine abgebrochene Anfrage die nächste nicht beeinflusst; ein abgebrochener Lauf verändert das Symbol nicht mehr.
- **Stoppwörter lokal:** Der Dienst führt erst nur STT aus (`start_stage=stt`, `end_stage=stt`), prüft den Text lokal auf Stoppwörter (stopp, stop, halt, abbrechen, ruhe, aufhören, hör auf, sei still, schluss, still, pause, ggf. mit vorangestelltem „Okay Nabu“) und sendet nur andere Texte an den Agenten (`start_stage=intent`). „Stopp“ kann damit nie eine Aktion auslösen. Kein erkannter Text (`stt-no-text-recognized`) endet still.
- **Folgefragen:** Die `conversation_id` des Agenten wird 5 Minuten lang weitergegeben. Nach einer Antwort hört der Dienst ohne Aktivierungswort erneut zu – je nach Einstellung „nur wenn der Assistent nachfragt“ (`continue_conversation`, Standard), „nach jeder Antwort“ oder „aus“; höchstens 5 Runden.
- **Webseite:** neue Auswahl „Folgefrage ohne Aktivierungswort“; gespeichert in `ht-voice-settings.json` (`follow_up`), gilt ab der nächsten Antwort.
- Rechner gegen HA (lokaler Agent): STT → Agent → zweite Frage „Welcher Tag ist heute?“ mit derselben Gesprächs-ID beantwortet („Es ist Samstag der 31. Oktober 2026“), Antwort-WAV 5,2 s. Die synthetische Piper-Stimme „Stopp“ wurde als „Was ist das?“ erkannt – mit echter Stimme am TV zu prüfen; der Abbruch der Wiedergabe hängt ohnehin nur am Aktivierungswort.

### Einrichtungsseite ohne wiederholte Token-Eingabe (vorbereitet)

- **HA-Token:** Ist ein Token gespeichert, darf das Feld leer bleiben; dann ändern sich nur Adresse und Pipeline (nicht-geheime `ht-assistant-meta.json`, vom Helper direkt geschrieben). `HaAssistant.TryLoad` liest das Token aus der 0600-Datei des SDK-Benutzers und Adresse/Pipeline aus den Metadaten (Rückfall: ältere kombinierte Datei). Ein leeres Token ohne gespeichertes wird abgelehnt.
- **Pipelines ohne Token im Browser:** `GET /assistant/pipelines` (TV-Schlüssel) lässt `EchoProbe --list-pipelines` im SDK-Kontext mit dem gespeicherten Token `assist_pipeline/pipeline/list` abfragen (Adresse per `getent`). Das Token verlässt den TV dabei nicht. Die DLL wird dafür nur bereitgestellt, wenn sie fehlt – nie über einen laufenden Dienst geschrieben. Ist ein Zugang eingerichtet, lädt die Seite die Pipelines beim Öffnen automatisch und wählt die gespeicherte aus.
- **TV-Schlüssel:** wird nach erfolgreicher Abfrage im Browser (`localStorage`) gespeichert und beim nächsten Öffnen eingesetzt; Knopf „TV-Schlüssel auf diesem Gerät vergessen“. Wer diesen Browser nutzt, kann damit die Einstellungen ändern.
- Test `tests/assistant.test.cjs`: leeres Token behält das gespeicherte, ändert nur die Metadaten; leeres Erst-Token wird abgelehnt.

### Gestaltung der Einrichtungsseite

Terminal-Optik auf Wunsch des Nutzers: dunkler Hintergrund, grüne Monospace-Schrift (nur Systemschriften, nichts wird aus dem Internet geladen), Prompt-Überschrift `root@tv:~$ ha-voice --setup` mit blinkendem Cursor (ruht bei „reduzierte Bewegung“), Abschnitte als Terminalfenster (`auth ~/tv-key`, `status ~/assistant`, `config ~/home-assistant`, `service ~/voice`), Statusanzeigen als farbige Zeilen (`[ OK ]`, `[ -- ]`, `[INFO]`, `[FAIL]`), per DOM erzeugt (kein HTML aus Daten). Der TV-Schlüssel steht oben, „Speichern“ im Home-Assistant-Abschnitt. Lokal per Headless-Chromium geprüft; IDs und Logik unverändert.

### Hängende Erkennung nach Dienstneustart (behoben, am Rechner geprüft)

Nach dem Helper-Update und dem Neustart des Sprachdienstes (freigegeben; Aufnahme lief unter derselben PID weiter, neue Seite und `GET /assistant/pipelines` funktionierten – drei Pipelines über das gespeicherte Token) meldete der Helper die Erkennung als inaktiv. Ursache: Die alte App (PID 17826) sah die Stopp-Datei in `/tmp` nicht (Apps haben vermutlich ein eigenes `/tmp`), öffnete die alte FIFO erneut, bevor der neue Dienst sie ersetzte, und blockierte im `open` ohne Schreiber; `was_execute` startet keine zweite Instanz; ein noch frischer Herzschlag täuschte den Helper zunächst.

Korrektur: Test-App 1.1.0 öffnet die FIFO mit `O_NONBLOCK` und wartet per `poll` (1 s), schreibt dabei weiter den Herzschlag, öffnet nach 2 s ohne Daten oder bei Schreiberende neu und endet über die Stopp-Datei in `sdk_tools/ht-voice.stop` (zusätzlich zu `/tmp`). Der Dienst beachtet beide Stopp-Dateien; der Helper schreibt beide und löscht beim Stopp den Herzschlag. Rechner-Test (`--follow-fifo`): Treffer vor und nach dem Ersetzen der FIFO, sauberes Ende über die Stopp-Datei.

Am TV (31.10.2026, freigegeben): App 1.1.0 installiert (die hängende alte Instanz endete dabei), Helper aktualisiert (Aufnahme lief unter derselben PID weiter), Dienst neu gestartet: Dienst und Erkennung aktiv, eingemessen (65,5 ms). Gezielter Neustart-Test: Beim Stopp endeten Dienst und App, beim Start liefen beide neu an, Erkennung aktiv und eingemessen.

### Lange Antworten (Geschichten): Fehler „answer size“ behoben

Nutzer: „Okay Nabu, erzähle mir eine Geschichte“ führte zu einem Fehler. Log: `SERVICE_RESULT answer_chars=1356 … ms=20833` und `SERVICE_REQUEST_ERROR Exception answer size` (ebenso 806 Zeichen). Ursache: Die Wiedergabe ließ höchstens 30 s Ton zu (Testgrenze); außerdem wurde die ganze Antwort erst vollständig synthetisiert (gut 20 s Wartezeit).

Korrektur: `AnswerAudio.PlayStream` spielt Teile ab, sobald sie eintreffen – eine Ausgabe und eine Absenkung für die ganze Antwort, insgesamt bis 5 Minuten, weiterhin zwischen 100-ms-Blöcken abbrechbar. `HaAssistant.SplitSpeech` teilt die Antwort an Satzenden (erster Teil höchstens 120, weitere höchstens 250 Zeichen; überlange Sätze an Komma/Leerzeichen; nichts geht verloren). Der Dienst rendert die Teile nacheinander per TTS und spielt den ersten, während die nächsten entstehen (`SERVICE_FIRST_AUDIO`). TTS-HTTP-Zeitlimit 60 s, Erkennung+Agent zusammen 90 s. Selbsttest für die Aufteilung. Installiert (31.10.2026, freigegeben): Helper aktualisiert (Aufnahme unter derselben PID), Dienst neu gestartet, Dienst und Erkennung aktiv, eingemessen (65,5 ms).

### „Okay Nabu, stopp“ während einer Antwort: zweite AEC-Stufe mit eigener Wiedergabe (Barge-in)

Nutzer: Geschichte läuft, „stopp“ wirkt nicht. Log: während der Wiedergabe kein einziger Treffer – das Aktivierungswort wurde nicht erkannt. Rechner-Simulation (`EchoProbe --barge-sim`): Mikrofon = Piper-Ansage (200 ms verzögert, 0,8-fach plus Nachhall) + „Okay Nabu, what time is it?“ (allein 0,95). Rohes Mikrofon: **0,004** – die laufende Ansage überdeckt das Wort vollständig. Nach einer Speex-Stufe mit den tatsächlich abgespielten Samples als Referenz: **0,96**.

Umsetzung: `AnswerAudio` stellt die geschriebenen Samples (`PublishReference`) bereit; der Dienst führt nach der TV-AEC eine zweite Speex-Stufe mit dieser Referenz aus (unabhängig davon, über welchen Weg der TV die Antwort ausgibt; ohne Antwort ist die Referenz Stille). Diagnose: während einer Antwort alle 2 s `LEVELS mic/tv_ref/aec_tv/aec_own/played`; die App schreibt den höchsten Score seit dem letzten Herzschlag (`max5s`). Test-App 1.2.0 installiert (31.10.2026, freigegeben), Helper aktualisiert (Aufnahme unter derselben PID), Dienst neu gestartet: Dienst und Erkennung aktiv, eingemessen (53 ms), Herzschlag mit `max5s`. Hinweis: Isoliertes „Okay Nabu, stop“ der Kunststimme erreicht schon ungestört nur 0,002 (bekannte Schwäche synthetischer Stimmen); mit echter Stimme lag „Okay Nabu“ live bei 0,96.

### Abstürze unter Speicherdruck: Wiederaufnahme statt Dienstende

Nach dem Update auf die Barge-in-Stufe scheiterte eine Geschichte-Anfrage: Der Dienst stürzte zweimal kurz nacheinander mit `PCM discontinuity 1 -32` ab (Referenz-Überlauf; zweiter Lauf nach 25 s ohne Nutzeraktivität); die Überwachung startete ihn jeweils neu, der dritte Lauf war stabil. Ursache: Der TV lagerte stark aus (1,8 GB RAM, Swap zu 82 % belegt, Last 16 bei 4 Kernen mit 30–60 % Auslastung). Größte Verbraucher waren Samsung-Dienste, Netflix, HbbTV und AirPlay im Hintergrund; der Sprachdienst selbst belegt rund 37 MB. Unter solchem Druck bekommt der Lese-Thread gelegentlich über 1 s keine Zeit.

Korrektur: Im Dienstmodus beendet ein Überlauf den Dienst nicht mehr. Der Lese-Thread stoppt und startet beide Geräte gemeinsam neu (`snd_pcm_drop/prepare/start`) und meldet eine Neusynchronisation; die Verarbeitung leert die Warteschlangen und richtet mit der bekannten Verzögerung neu aus, sobald beide wieder Daten haben. Laufende Anfragen und Antworten laufen weiter. `ALSA_BUFFER` protokolliert die tatsächlichen Puffergrößen, `READER_RECOVERED` jede Wiederaufnahme; die Seite zeigt „audio-neustarts“. Live- und geführte Tests brechen weiterhin ab. Selbsttest für die Wiederaufnahme.

### Last senken: Sprachdienst und LED-Aufnahme

Messung am TV (31.10.2026, lesend, `top`): Sprachdienst 36 %, LED-Aufnahme 35 %, Wake-Word-App 23 %, YouTube 14 % (je bezogen auf einen Kern); Systemlast 16 vor allem durch Auslagern, Kerne nur zu 35–40 % ausgelastet. Größte Speicherbelegung durch Samsung-Dienste und Hintergrund-Apps (Content-Dienst 90 MB, Netflix 66 MB, AmbientApp 66 MB, HbbTV 62 MB, AirPlay 56 MB); unsere Prozesse je 18–37 MB.

Sprachdienst: zweite AEC-Stufe nur während einer eigenen Antwort und 1,5 s danach; TV-AEC mit 300 ms statt 500 ms Filter (Verzögerung ist ausgerichtet); Resampler-Qualität 3 statt 5 für die Referenz.

LED-Aufnahme (`src/runner/Program.cs`): Die Ausgabe an HyperHDR lief mit 50 Sendungen pro Sekunde, obwohl nur ~15 neue Bilder pro Sekunde entstehen (Statistik: 457 130 gesendet, 168 721 verändert); jede Sendung kodierte PNG, Base64 und JSON neu und schrieb alle 10 Sendungen den Status. Jetzt wird nur bei einem neuen Bild gesendet, ein unverändertes spätestens nach 500 ms wiederholt (HyperHDR-Priorität mit 1000 ms Dauer bleibt erhalten); Mindestabstand 20 ms wie bisher. Mit abgeschalteter HyperHDR-Glättung zeigen die LEDs dasselbe. HDR-Pfad und direkter WLED-Pfad unverändert. Tests (`make test`, `make test-flat`) bestanden.

Installiert (31.10.2026, freigegeben): Helper aktualisiert, LED-Aufnahme neu gestartet (neuer Runner, PID 26737, verbunden; nach dem Start 440 gesendet, 440 davon neu), Sprachdienst neu gestartet (läuft, Erkennung aktiv, eingemessen, 0 Audio-Neustarts). Messung danach mit gleicher Methode: Sprachdienst 36 % → 28 %, LED-Aufnahme 35 % → 24 % eines Kerns. Systemlast unverändert etwa 16 (Auslagern durch Hintergrund-Apps).

Empfehlungen an den Nutzer (nicht von uns ausgeführt): HbbTV und AirPlay in den TV-Einstellungen abschalten, falls ungenutzt; Netflix im Hintergrund schließen; gelegentlich neu starten.

### Stopp greift weiterhin nicht: Pegel und Diagnose auf dem TV

Zweiter Versuch nach Barge-in-Stufe und Lastsenkung (Nutzer etwa 2 m entfernt, Lautstärke wie beim Aufruf): wieder kein Treffer während der Antwort (`max5s=0.001`). Pegel während der Antwort: `mic` 290–550, `tv_ref` 3270–4320, `aec_tv` 58–266, `aec_own` 59–211, `played` 5100–6560. Die eigene Antwort ist also in der TV-Referenz enthalten und wird schon von der ersten Stufe stark entfernt; die zweite Stufe bringt wenig zusätzlich. Ob die Stimme des Nutzers in der Ausgabe fehlt (Unterdrückung bei gleichzeitigem Sprechen) oder gar nicht ankam, ist aus den 2-s-Pegeln nicht zu trennen. Zwei Audio-Überläufe wurden dabei ohne Dienstende abgefangen (`READER_RECOVERED`). `ALSA_BUFFER` zeigt 8192 Frames für beide Geräte (Mikrofon 0,5 s bei 16 kHz, Referenz 0,17 s bei 48 kHz) – deutlich weniger als die angeforderte 1 s.

Der Nutzer lehnte eine Kopie der Aufnahme auf den Rechner ab. Daher Diagnose ausschließlich auf dem TV: Der Dienst hält die letzten 60 s von Mikrofon, TV-AEC-Ausgang und zweiter Stufe im RAM; auf `sdk_tools/ht-voice-diag.request` schreibt er sie temporär und fordert die App an, die sie in einem eigenen Thread mit eigener `WakeEngine` je Spur bewertet, die Dateien sofort löscht und nur Höchstwert, Zeitpunkt, Pegel und Score-Spitzen in `ht-wake-diag.txt` schreibt. Ist `sdk_tools/ht-voice-diag.auto` gesetzt (nur für einen Test), löst der Dienst die Auswertung am Ende jeder Antwort selbst aus, damit der Versuch nicht aus dem Puffer fällt. Test-App 1.3.0.

#### Ergebnis der Diagnose auf dem TV

Kurze Geschichte (1728 Zeichen), Stopp-Versuch während der Antwort. Auswertung der letzten 60 s (nur Scores, Audio sofort gelöscht, Diagnoseschalter danach entfernt):

| Zeitpunkt im Fenster | Ereignis | Mikrofon roh | nach TV-AEC | nach zweiter Stufe |
| --- | --- | --- | --- | --- |
| 26,3 s | „Okay Nabu“ für die Geschichte (vor der Antwort) | 0,955 | 0,975 | 0,975 |
| 45,9 s | erster Stopp-Versuch während der Antwort (normal laut) | < 0,05 | < 0,05 | **0,52** |
| 59,0 s | zweiter Versuch, lauter | 0,955 | 0,97 | 0,97 |

Der lautere Versuch wurde erkannt: `SERVICE_INTERRUPT score=0.91`, `PLAY_CANCELLED`, Ducking aufgehoben, danach STT `SERVICE_TEXT chars=6` → `SERVICE_STOP_WORD` (Stoppwort lokal erkannt, nichts an den Agenten). Der Nutzer bestätigte: „es hat jetzt doch geklappt, wenn ich sehr laut war“. Der normal laute Versuch erreichte nur nach der zweiten Stufe 0,52 – unter der Schwelle 0,7. Die zweite Stufe trägt also zum Erkennen bei; die Schwelle während der eigenen Antwort ist zu hoch für normale Lautstärke.

### Antwortlautstärke und Stopp-Schwelle (App 1.3.1)

- **Lautstärke:** Antworten werden in `AnswerAudio.PlayStream` digital abgeschwächt (`answer_volume` in `ht-voice-settings.json`, Standard 0,75, einstellbar 100/75/50/35 % auf der Einrichtungsseite). Die zweite AEC-Stufe erhält den abgeschwächten Ton als Referenz.
- **Stopp während der Antwort:** Solange die eigene Antwort läuft (inkl. 1,5 s Echo-Nachlauf), legt der Dienst `sdk_tools/ht-wake-answering` an. Die Wake-Word-App prüft die Datei alle 250 ms und senkt die Schwelle dann von 0,7 auf 0,45 (1 s Nachlauf für die FIFO-Verzögerung). Die Diagnose hatte bei normaler Stimme 0,52 ergeben. `STREAM_HIT` protokolliert die verwendete Schwelle. Möglicher Nachteil: etwas häufigere Fehlauslösungen während Antworten.

### Last im Dauerbetrieb (31.10., gemessen über `/proc/<pid>/stat`, 20 s)

Vorher bei laufendem YouTube: EchoProbe-Dienst 74 % eines Kerns, davon **52 % Kernelzeit**; Wake-Word-App (1.3.1) 59 % (fast nur Nutzerzeit, ~1100 Seitenfehler/s); `tzcapturesample` 63 %.

- **EchoProbe:** Leser und Verarbeitung pollten je alle 2 ms (leere nicht blockierende `snd_pcm_readi` beider Geräte). Jetzt schläft der Leser 10 ms zwischen leeren Durchläufen (kleinster ALSA-Puffer ≈ 170 ms), die Verarbeitung wartet auf ein Signal des Lesers (`AlsaReader.DataReady`, höchstens 20 ms).
- **Wake-Word-App 1.3.2:** `WakeEngine` und `Net.Run` legen pro 80-ms-Block keine Arrays mehr an (flache Mel-/Merkmalsfenster, wiederverwendete Ein-/Ausgabepuffer, `float[]`-Überladungen der Kopierfunktionen). `wake_compare.py --xnnpack`: unverändert (Mel 4,8·10⁻⁷, Embedding 5,8·10⁻⁵, Score 2,0·10⁻⁹).

Nachher (App 1.3.2 und neuer Dienst, YouTube läuft, zwei Messungen à 20 s): **EchoProbe 35 % (17 % Nutzer, 17 % Kernel; vorher 74 %)**, Wake-Word-App unverändert ~55 % (Nutzerzeit), `tzcapturesample` ~61 %. Die ~1100 Seitenfehler/s der App blieben: Sie stammen nicht aus den verwalteten Allokationen (am Rechner keine Fehler pro Block), sondern vermutlich aus Speicherdruck (Swap ~84 %, auch Major-Faults), und kosten wenig CPU. Die App-Last ist echte Rechenzeit des Embedding-Modells unter Konkurrenz (Last ~16 auf 4 Kernen); weniger ginge nur mit weniger Rechenaufwand (z. B. int8-Embedding, Genauigkeit zu prüfen). Eine Leserpause von 237 ms nach 56 s (GC/CPU) führte zu einem Referenz-Überlauf, den der Dienst selbst behob (`READER_RECOVERED`, `SERVICE_RESYNC`, neu ausgerichtet). Der Dienst löst etwa drei Gen0-GCs pro Sekunde aus; weniger Allokationen in der Audioschleife wären der nächste Schritt.

### LED-Aufnahme ohne Vollbildkopie (31.10.)

`PpiFrame.ReadRgb` liest LED-Bild (64×36), Leerbildprüfung und Varianz direkt aus den Treiberpuffern; die vollständigen Ebenen (≈780 KB) werden nur noch für HDR und Diagnose-Abzüge kopiert. Bitgleich mit `YuvPlanes.Rgb` (`HyperTizenRunner.dll rgb-test`). Neue Statusfelder `nativeMs`/`convertMs`.

Am TV (YouTube läuft): Dauer je Bild p50 61 → 43 ms, Bildabstand p50 75 → 45 ms (statt ~13 jetzt ~20 Bilder/s), CPU der Aufnahme 61 % → 52 % eines Kerns, also je Bild etwa halb so viel CPU. Eigene Umrechnung nur noch ~2 ms; der Rest ist der Treiberaufruf `ppicapture` (26–55 ms). Weiterer Hebel: Bildrate begrenzen (`capture_fps`).

**Korrektur der CPU-Angaben (31.10.):** Der TV-Kernel zählt mit `USER_HZ`/`CLK_TCK` = **250**, nicht 100. Alle oben aus `/proc/<pid>/stat` abgeleiteten Prozentwerte („% eines Kerns“) sind daher um den Faktor 2,5 zu hoch; die relativen Verbesserungen stimmen. Richtig: EchoProbe 30 % → 14 %, Wake-Word-App ~23 %, LED-Aufnahme 24 % → 20 % eines Kerns (bei ~13 → ~20 Bildern/s). Gesamtauslastung des TV mit laufender Wiedergabe: etwa 24–26 % von 4 Kernen; die drei eigenen Prozesse zusammen ≈ 0,58 Kerne, also gut die Hälfte der gesamten CPU-Last. Die Lastzahl ~16 ist kein CPU-Engpass, sondern wartende Prozesse (Speicherdruck, `reclaimd`, Swap).

### LED-Ausgabe (1.11.)

- Rohes RGB im JSON-Bildbefehl lehnt HyperHDR ab (`"error":"Unsupported image type"`); daher weiter PNG, aber ohne Komprimierung (stored deflate), mit tabellenbasierter CRC und blockweiser Adler-Prüfsumme: 1,8 → 0,39 ms je Bild, pixelgleich (am Rechner mit zlib geprüft). FlatBuffers kommt für SDR nicht in Frage, weil dort die PQ-LUT (Abschnitt 0) wirkt.
- Ausgabe wartet per `SemaphoreSlim` auf neue Bilder statt alle 5 ms zu prüfen; Bestätigungen ohne JSON-Parser (`TryTan`); Statusdatei aus Bild- und Warteschleifen höchstens 1×/s.
- Gemessen (USER_HZ 250 berücksichtigt, YouTube läuft): LED-Aufnahme **≈ 11 % eines Kerns** (vorher ≈ 20 %, davor ≈ 24 % bei nur 13 Bildern/s), ~20 Bilder/s, Ack 3 ms.
- Auffällig in derselben Messung: `enlightenment` (Fenstermanager) 65 % eines Kerns, am Vortag ≈ 3 %. Ursache offen (Bildschirminhalt/YouTube-Oberfläche? Overlay-Fenster des Sprachdienstes besteht seit Dienststart, bestand aber auch am Vortag).
- Gegentest (freigegeben, YouTube Vollbild): `enlightenment` mit Sprachdienst 70 %, ohne Dienst (Overlay-Fenster geschlossen) 63 %, danach wieder mit Dienst 51 % eines Kerns. Das Overlay ist damit nicht die Ursache; YouTube unverändert (gleiche PID).
- Zweiter Gegentest (freigegeben): `enlightenment` mit LED-Aufnahme 63 %, ohne 63 %, wieder mit 62 %. Auch die Aufnahme ist nicht die Ursache; die Last stammt aus dem Samsung-System selbst (seit dem TV-Neustart am 1.11.; am 31.10. abends ≈ 3 %).

### Last nach dem Umbau auf hack-my-tizen (1.11., abends)

Gemessen 1 Minute nach dem Einspielen (USER_HZ 250, 20 s, YouTube läuft): Server 0,4 % / 56 MB, Wake-Word-App 16,1 % /
29 MB, Overlay-Kern 0,2 % / 29 MB, Sprachdienst 11,0 % / 33 MB, HaBridge 0,0 % / 21 MB, LED-Runner 10,5 % / 27 MB –
zusammen 38 % eines Kerns und 195 MB. Die nicht nebenläufige Speicherbereinigung brachte keine messbare Einsparung.
Der Server war direkt nach drei Paket-Installationen (Pakete werden im Speicher geprüft) größer als im Ruhezustand
(vorher 34 MB); eine Messung im eingeschwungenen Zustand steht aus.

### Pegel-Schranke und kürzeres Echo-Filter (1.11., abends)

- **Wake-Word-App 1.5.0:** `WakeGate` überspringt Mel/Embedding/Klassifikator, solange der Pegel (RMS je 80-ms-Block) des
  echo-bereinigten Signals unter der Schwelle `wake_gate` liegt (voice-Einstellung, Standard 40, 0 = immer rechnen).
  Die letzten 28 Blöcke (2,24 s) bleiben in einem Ring; bei Geräusch werden sie zuerst nachgerechnet, was Mel-Fenster
  und 16 Embeddings exakt wie bei Dauerbetrieb wiederherstellt; nach 28 leisen Blöcken pausiert die Kette. Offline
  (`WakeNativeProbe --gate-test`, Sprachprobe mit 5 s Rauschen davor/danach): Scores identisch (Abweichung 0), 56 %
  der Blöcke gerechnet. Heartbeat meldet `active5s` (gerechneter Anteil) und `rms_max5s` zum Einstellen der Schwelle.
- **Sprachdienst:** Echo-Filter der TV-Stufe 2400 statt 4800 Taps (150 statt 300 ms); die gemessene Verzögerung von
  50–120 ms gleicht die Einmessung aus.
