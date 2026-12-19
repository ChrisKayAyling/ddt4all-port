# CK Unified Diag

Formerly DDT4All.NET. Code, executable, `ddt4all` command and settings folder keep their old names, so existing settings and updates keep working.

Cross-platform (Windows, Linux, macOS) C# / .NET 9 / Avalonia port of [ddt4all](https://github.com/cedricp/ddt4all), built for speed.
Talks to ELM327-family / OBDLink / VLinker / VGate adapters (serial, Bluetooth, WiFi), DoIP and USB CAN.

Features: ECU browser + auto-scan, live-data screens, graphs, request console, DTC read/clear, CAN sniffer, ECU data editor, 13 Renault plugins, 14 languages (partial), built-in ECU simulator for trying it without hardware.

## Manufacturers

Pick the manufacturer in the box at the top of the sidebar. The choice is remembered; Renault is the default and works as before.

| Manufacturer | ECU definitions | What works |
|---|---|---|
| **Renault / Dacia / Nissan** | `ecu.zip` | Everything, including plugins and writing in expert mode |
| **VW / Audi / Skoda / Seat** | built-in table of 61 modules | Scan, identification, VIN, fault codes, freeze frames, engine live data and graphs, terminal |
| **BMW (F / G series)** | built-in table of 43 modules, full scan of 00-7F | Scan, VIN, fault codes with history option, clearing, terminal (port of the "BMW Diag" Python tool) |

The same pages are used for all of them. *Connect > Scan vehicle* finds the fitted modules, *DTCs > Read all modules* reads every one of them, and a click on a fault reads its freeze frame. Clearing faults needs expert mode and a confirmation; the modules are read again afterwards because some faults come straight back. With simulation mode on, the simulator plays a car of the selected manufacturer.

**Not tested on a real car yet:** the VW group and BMW support has only been run against the built-in simulators. Try reading before you clear anything.

![VW group fault codes with freeze frame](docs/screenshots/57-vag-dtcs-freeze-frame.png)

More pictures of the flow: `docs/screenshots/50-*` to `60-*` (all taken with the simulator).

Limits:

- VW group, cars from before UDS (roughly 2004-2012): control units that speak KWP2000 over TP2.0 or ISO-TP are found, identified and read for faults. This is new and has **not been tried on a real car**. Clearing is switched off for these units, and their fault numbers are shown without text outside the powertrain. The quick scan looks for them when the engine or ABS did not answer, "all modules" always does.
- VW group: 11-bit identifiers only. K-line (KWP1281, KWP2000), 29-bit addressing (MEB and other recent platforms), DoIP, coding, adaptations and anything behind SFD or security access are not supported. A few models use other CAN ids for some modules (the e-Up for 44 and AD, for example); those modules are not found.
- BMW: CAN on the OBD port only, no E series K-line and no ENET/DoIP. No live data.
- Fault texts: generic SAE codes are described. Manufacturer specific VW codes and all BMW codes are shown as codes, because those text databases are not public. You can add your own texts in `dtc_descriptions_vag.json` / `dtc_descriptions_bmw.json` in the settings folder (Windows: `%APPDATA%\DDT4All.NET`, Linux: `~/.config/DDT4All.NET`):

```json
{ "480A14": "DSC: my description", "P0299": "Underboost" }
```

Module addresses, CAN ids and their sources: [docs/MANUFACTURERS.md](docs/MANUFACTURERS.md).

## Documentation

Install: see [docs/INSTALL.md](docs/INSTALL.md). Build: [docs/BUILDING.md](docs/BUILDING.md). Architecture: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

**Safety:** same warnings as upstream. Expert mode can write to a live vehicle's ECUs; only use it if you understand what you are doing.
Licensed GPL-3.0-or-later (derived from ddt4all).
