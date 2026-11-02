# hmt-plugin-voice: Sprachassistent auf dem TV

Plugin für den hack-my-tizen-Server (Repository **hack-my-tizen-server**, Schnittstellen in `docs/ARCHITECTURE.md`
dort). Es macht den TV zum Sprachassistenten für Home Assistant: Aktivierungswort auf dem TV, dann Spracherkennung,
KI-Agent und Antwort über die gewählte Home-Assistant-Pipeline.

- **Mikrofon und Echo-Unterdrückung:** Der Sprachdienst nimmt Mikrofon und TV-Ton auf und entfernt den TV-Ton
  (Speex-AEC, 300 ms Filter) sowie die eigene Antwort.
- **Aktivierungswort:** openWakeWord läuft vollständig auf dem TV in einer eigenen App (`org.example.htwake`,
  TFLite mit XNNPACK). Zur Wahl stehen Okay Nabu, Hey Jarvis, Alexa, Hey Mycroft und Hey Rhasspy, außerdem ein
  eigenes `.tflite`-Modell als Upload.
- **Antwort:**
  - Die Antwort wird satzweise schon gesprochen, während der Agent noch schreibt.
  - Die laufende App wird währenddessen abgesenkt.
  - Folgefragen gehen ohne Aktivierungswort.
  - „… stopp“ beendet Antwort, Zuhören oder Klingelbild.
- **Setup-Seite:** Auf dem Tab des Plugins stehen die Zeiten der letzten 10 Anfragen: Sprechende,
  Spracherkennung, KI, Werkzeuge, erster Ton. Inhalte werden dort nicht angezeigt.
- **Home Assistant:** Die Adresse kommt vom Plugin homeassistant, das Token über den Secret-Broker des Servers.

## Aufbau

| Pfad | Inhalt |
|---|---|
| `plugin.json` | Manifest: Prozess, Einstellungen, Upload für eigene Modelle, Wake-Word-App |
| `src/service/` | Sprachdienst (C#): Aufnahme, AEC, HA-Client (`HaAssistant.cs`), Gesprächsablauf (`ServiceMode.cs`), Plugin-Anbindung und Zeiten (`VoicePlugin.cs`) |
| `src/wake-app/` | Wake-Word-App: openWakeWord-Kette (`WakeEngine.cs`), Modellauswahl, Heartbeat |
| `src/wake-package/` | Tizen-Manifeste der Wake-Word-App, Modellliste mit Quellen und Prüfsummen (`models.json`) |
| `src/common-audio/` | Antwortwiedergabe mit Ducking |
| `src/diagnostics/` | Audio-, Fernfeld-, Paket- und Installationsdiagnosen aus der Entwicklung |
| `tools/` | Bau (`build.py`, `build_wake_package.py`), TFLite-Laufzeit, Wake-Word-Referenz und -Vergleich, Assist-Tests |
| `docs/` | Mikrofon, Tonkanäle, AEC, Standby, private Samsung-Schnittstellen, Wake-Word auf dem TV |
| `sdk/` | Submodul **hmt-sdk** (Plugin-Client, Overlay-Symbol, Bau- und Signierwerkzeuge, Commit-Schutz) |

## Abhängigkeiten

- **hmt-sdk** als Submodul `sdk/` (Plugin-Client, Overlay-Symbol, Bau- und Signierwerkzeuge).
- **Zur Laufzeit:**
  - hack-my-tizen-server (API 1, mit Overlay-Kern);
  - das Plugin **homeassistant**: Abhängigkeit im Manifest, von dort kommen HA-Adresse und Token
    (`uses_secrets: homeassistant/token`);
  - Home Assistant mit einer Assist-Pipeline (Spracherkennung, Agent, Sprachausgabe).
- **Im Paket enthalten:** die Wake-Word-App `org.example.htwake` (TPK); der Server installiert sie mit.

## Voraussetzungen zum Bauen

- Linux x64, **Python 3** mit `cryptography`, **Node.js** (Paketprüfung).
- **.NET SDK** (getestet 8.0.427) unter `local/toolchain/dotnet/` oder im PATH, NuGet-Cache unter `local/nuget/` mit den
  .NET-3.1-Referenzpaketen; der Bau läuft offline (`sdk/config/NuGet.offline.config`).
- **Arbeitsordner** mit `private/`, `local/` und `dist/` (README von hmt-sdk).
- **Plugin-Signierschlüssel** `private/signing/plugin-signing.pem`, einmalig mit
  `python3 sdk/tools/build_plugin.py --init-key` angelegt. Der Server muss mit dem passenden öffentlichen Schlüssel
  gebaut sein, sonst lehnt er das Paket ab.
- Für die Paketprüfung beim Bau: `hack-my-tizen-server` im Arbeitsordner daneben (sonst `SKIP verify`).
- **Tizen-Signatur für die Wake-Word-App:** Autorzertifikat und UI-Distributorzertifikat samt Kennwortdateien,
  eingetragen in `private/settings.json` (wie beim Server, siehe dessen README).
- **TFLite-C-Laufzeit für ARMv7** (TensorFlow Lite 2.15 mit XNNPACK) unter `local/build/wake-native-xnnpack/`.
  Sie wird einmalig gebaut, mit einer isolierten Debian-Cross-Toolchain, ohne Systeminstallation
  (`docs/WAKE-ON-DEVICE.md`):

  ```sh
  python3 tools/prepare_wake_toolchain.py --qemu
  python3 tools/build_wake_runtime.py --xnnpack
  python3 tools/check_wake_runtime.py --xnnpack
  ```
- **Modelle:** Die Modelle lädt der Bau selbst (`tools/fetch_wake_models.py`):
  - Quellen, SHA256 und Lizenzangaben stehen in `src/wake-package/models.json`;
  - die Dateien landen unverändert in `local/wake-models/`;
  - eine falsche Prüfsumme bricht den Bau ab;
  - ins Paket kommt dazu eine Quellenliste (`res/licenses/MODEL-SOURCES.txt`).
- **Testsignal** `local/wake-ref/run/signal.pcm` aus `python3 tools/wake_compare.py`. Es ist synthetisch, keine
  Aufnahme.

## Bauen und testen

```sh
git submodule update --init
python3 sdk/tools/git_guard.py --install   # Commit-Schutz
make build    # dist/HyperTizen-Native-Model-Test-ui-xnnpack.tpk und local/plugins/voice-<version>.hmtp
make test     # Selbsttest des gebauten Sprachdienstes
```

`make build` baut immer zuerst die Wake-Word-App, damit das Paket nie eine ältere App enthält. Installiert wird das
Paket auf `http://<TV-IP>:8097/hmt` (Tab „Kern“ → Plugin installieren); es bringt die Wake-Word-App mit. Alle
Eingriffe am TV nur nach den Regeln in `AGENTS.md`. Zeitgesteuerte Sprachtests nur mit sichtbaren Overlay-Hinweisen.

## Herkunft und Lizenzen Dritter

- **openWakeWord** (<https://github.com/dscripka/openWakeWord>, Code Apache-2.0): `src/wake-app/WakeEngine.cs`
  bildet dessen Merkmalskette nach (Mel → Embedding → Klassifikator, Version 0.6.0).
- **Modelle** (nicht im Repository, vom Bau unverändert geladen, im gebauten Paket enthalten):
  - Die vortrainierten openWakeWord-Modelle (u. a. Hey Jarvis, Alexa, Hey Mycroft) stehen laut openWakeWord unter
    **CC BY-NC-SA 4.0**: nicht kommerziell, Weitergabe nur unter gleicher Lizenz.
  - Okay Nabu und Hey Rhasspy stammen aus <https://github.com/OHF-Voice/linux-voice-assistant> (Apache-2.0). Eine
    eigene Lizenzangabe für die Modelle gibt es dort nicht.
  - Das gebaute TPK/Plugin-Paket darf deshalb nicht kommerziell weitergegeben werden.
- **TensorFlow Lite 2.15** (Apache-2.0): Quellen lädt `tools/prepare_wake_toolchain.py` (mit Prüfsumme), der Bau
  ändert nur Compiler-Einstellungen, keinen Quellcode. Die Laufzeit liegt im Paket, Lizenztext in `res/licenses/`.
- **SpeexDSP** (BSD): Echo-Unterdrückung über die Systembibliothek des TV (`libspeexdsp.so.1`), nicht im Paket.

## Lizenz

**Apache-2.0** (`LICENSE`, Hinweise in `NOTICE`). Das eingebundene hmt-sdk steht unter MIT. Das Plugin-Paket und die
Wake-Word-App enthalten die Lizenztexte und `NOTICE`.

**Achtung:** Die Lizenz gilt für den Code dieses Repositories. Die vom Bau geladenen Modelle haben eigene Lizenzen
(siehe oben, mehrere CC BY-NC-SA 4.0). Gebaute Pakete dürfen deshalb nicht kommerziell weitergegeben werden.
