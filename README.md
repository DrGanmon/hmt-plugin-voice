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
| `src/wake-package/` | Tizen-Manifeste der Wake-Word-App |
| `src/common-audio/` | Antwortwiedergabe mit Ducking |
| `src/diagnostics/` | Audio-, Fernfeld-, Paket- und Installationsdiagnosen aus der Entwicklung |
| `tools/` | Bau (`build.py`, `build_wake_package.py`), TFLite-Laufzeit, Wake-Word-Referenz und -Vergleich, Assist-Tests |
| `docs/` | Mikrofon, Tonkanäle, AEC, Standby, private Samsung-Schnittstellen, Wake-Word auf dem TV |
| `sdk/` | Submodul **hmt-sdk** (Plugin-Client, Overlay-Symbol, Bau- und Signierwerkzeuge, Commit-Schutz) |

## Bauen und testen

Voraussetzung ist der hack-my-tizen-Arbeitsordner mit `private/`, `local/` und `dist/` (README von hmt-sdk). Die
TFLite-Laufzeit für ARMv7 und die openWakeWord-Modelle liegen unter `local/wake-build/` und `local/wake-research/`
(`docs/WAKE-ON-DEVICE.md`).

```sh
git submodule update --init
python3 sdk/tools/git_guard.py --install   # Commit-Schutz
make build    # Wake-Word-App (dist/…-ui-xnnpack.tpk) und local/plugins/voice-<version>.hmtp
make test     # Selbsttest des gebauten Sprachdienstes
```

Installiert wird das Paket auf `http://<TV-IP>:8097/hmt` (Tab „Kern“ → Plugin installieren). Es bringt die
Wake-Word-App mit. Alle Eingriffe am TV nur nach den Regeln in `AGENTS.md`. Zeitgesteuerte Sprachtests nur mit
sichtbaren Overlay-Hinweisen.
