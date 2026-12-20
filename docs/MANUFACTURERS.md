# Manufacturers

`src/Ddt4All.Manufacturers` holds everything that differs between car makers; it has no UI dependency.

- `ManufacturerProfile`: name, module table, identification DIDs, DTC mask and format, timeouts, simulator. `ManufacturerRegistry.All` is the list in the sidebar.
- `ModuleDiagnostics`: scan (3E 00, core modules get a slower second try), identification (22), VIN, faults (19 02), clear (14 FF FF FF, repeated in session 10 03 when refused with 22/33/7E/7F, then 10 01; KWP2000 units see below), freeze frames (19 04 / 19 06).
- `ModuleEcuFactory`: turns a module into an ordinary read-only `EcuFile` + `EcuLayout`, so Screens, Requests, Graphs and the Data Editor work unchanged.
- `ModuleBus`: one lock per adapter for "address module + send", so pages that poll different modules cannot mix up control units.

In the app, `IManufacturerService` holds the selection. The catalog, scan and diagnostics services are wrapped: for Renault they call the original services, for the others the module layer. Service 14 counts as a write (expert mode) for every maker except Renault, which keeps the behaviour of the Python original.

**To add a maker:** add a `ManufacturerId`, derive from `ManufacturerProfile`, write a simulator, and add the profile to `ManufacturerRegistry.All`.

Tried on a real car so far: finding and reading the units of a 2010 VW Passat, older ones over TP2.0 included. Everything else has only been run against the simulators. Ford has only been run against its simulator.

The sources and licences of texts and live values are in [THIRD-PARTY.md](THIRD-PARTY.md).

## VW group

### Units from before UDS

`VagOlder` holds the addresses, `ElmTransport.VwTp.cs` the TP2.0 channel ([protocol description](https://jazdw.net/tp20)). After the UDS scan the quick scan continues with these when 01 or 03 is missing; a full scan always does.

1. KWP2000 over ISO-TP on 7E0/7E8 and 7E1/7E9: any answer to `1A 9B`.
2. TP2.0 on every logical address 01-7F: channel setup on CAN id 200. Only some logical addresses match the VCDS number ([PyVCDS](https://github.com/MartijnD92/PyVCDS) lists seven of them), so the others carry the name the unit reports.

Identification is `1A 9B` (or `1A 91`), faults `18 02 FF 00` (or `18 00 FF 00`), session `10 89`. Clearing is `14 FF 00`, repeated once after `10 89` when the unit refuses. The adapter must acknowledge each frame within about 100 ms, so we ask for one frame per acknowledgement, and fall back to 15 frames and 1 s for units that ignore that. To see every frame, set the log level to Trace.

**Fault numbers.** `18 02` gives VW's five-digit numbers. From 16384 on they stand for P-codes (16384 = P0000, 17408 = P1000). `18 00` gives powertrain codes as P-codes, which are converted to the same numbering. The low half of the status byte says what is wrong (open circuit, short circuit, implausible signal and so on) and is added to the text.

**Measuring blocks.** `21 nn` returns up to four fields of three bytes: formula number and two values. `KwpMeasuringValue` decodes them, so value and unit come from the control unit, but what a field means does not. The definition offers blocks 001-125 as "Block 012 value 3". Only block 001 of the ABS has names (wheel speed front left, front right, rear left, rear right): that is the usual layout, but we found no documentation for each ABS version. Check it by turning one wheel. A field that does not report km/h is not plotted as a wheel speed.

### UDS units

Codes of UDS units: generic ones and P1xxx have texts. For other maker codes only the kind of fault (third byte) is shown.

500 kbit/s, 11-bit ids, ISO-TP, frames padded to 8 bytes with 55. Answers come on request + 6A, or request + 8 for the 7Ex units. "Common" modules are in the quick scan.

CAN ids come from the ODIS-derived list [vag-uds-ids](https://github.com/ConnorHowell/vag-uds-ids), compared for part of the modules with [opendbc](https://github.com/commaai/opendbc), [VW_Flash](https://github.com/bri3d/VW_Flash) and the [OVMS](https://github.com/openvehicles/Open-Vehicle-Monitoring-System-3) e-Up module. C6 is from OVMS only. The list has names but no two-digit addresses; those follow the usual VCDS numbering and are less certain for the rarer modules.

| Address | Module | Request | Answer | Common |
|---|---|---|---|---|
| 01 | Engine electronics | 7E0 | 7E8 | yes |
| 02 | Transmission electronics | 7E1 | 7E9 | yes |
| 03 | ABS brakes | 713 | 77D | yes |
| 05 | Access / start authorisation | 732 | 79C |  |
| 06 | Seat memory, passenger side | 74D | 7B7 |  |
| 08 | Climate control | 746 | 7B0 | yes |
| 09 | Central electronics | 70E | 778 | yes |
| 0E | Media player 1 | 770 | 7DA |  |
| 10 | Parking aid / park assist | 70A | 774 | yes |
| 11 | Engine electronics 2 | 7E2 | 7EA |  |
| 13 | Adaptive cruise control | 757 | 7C1 |  |
| 14 | Wheel damper electronics | 772 | 7DC |  |
| 15 | Airbag | 715 | 77F | yes |
| 16 | Steering column electronics | 70C | 776 | yes |
| 17 | Instrument cluster | 714 | 77E | yes |
| 18 | Auxiliary / parking heater | 76A | 7D4 |  |
| 19 | CAN gateway | 710 | 77A | yes |
| 1B | Active steering | 716 | 780 |  |
| 1C | Position sensing | 750 | 7BA |  |
| 20 | High beam assist | 730 | 79A |  |
| 20-2 | High beam assist (alternative id) | 748 | 7B2 |  |
| 22 | All-wheel drive | 70F | 779 |  |
| 22-2 | All-wheel drive (alternative id) | 71D | 787 |  |
| 25 | Immobiliser | 711 | 77B |  |
| 26 | Electric roof | 72D | 797 |  |
| 28 | Rear climate control | 71A | 784 |  |
| 2B | Steering column lock | 731 | 79B |  |
| 34 | Level control | 755 | 7BF |  |
| 36 | Seat memory, driver side | 74C | 7B6 |  |
| 37 | Navigation | 76C | 7D6 |  |
| 3C | Lane change assist | 74E | 7B8 |  |
| 42 | Door electronics, driver side | 74A | 7B4 | yes |
| 44 | Steering assist | 712 | 77C | yes |
| 46 | Central module, comfort system | 70D | 777 |  |
| 47 | Sound system | 76F | 7D9 |  |
| 51 | Electric drive | 7E6 | 7EE |  |
| 52 | Door electronics, passenger side | 74B | 7B5 | yes |
| 53 | Parking brake | 752 | 7BC |  |
| 55 | Headlight range control | 754 | 7BE |  |
| 56 | Radio | 718 | 782 |  |
| 57 | TV tuner | 76D | 7D7 |  |
| 5F | Information electronics | 773 | 7DD | yes |
| 61 | Battery regulation | 728 | 792 |  |
| 62 | Door electronics, rear left | 73E | 7A8 |  |
| 65 | Tyre pressure monitoring | 70B | 775 |  |
| 69 | Trailer function | 747 | 7B1 |  |
| 6C | Rear view camera | 769 | 7D3 |  |
| 6D | Boot lid electronics | 723 | 78D |  |
| 72 | Door electronics, rear right | 73F | 7A9 |  |
| 75 | Telematics | 767 | 7D1 |  |
| 77 | Telephone | 76B | 7D5 |  |
| 81 | Gear shift control | 753 | 7BD |  |
| 82 | Head-up display | 71B | 785 |  |
| 84 | Night vision | 727 | 791 |  |
| 8B | Adaptive cruise control 2 | 756 | 7C0 |  |
| 8C | Hybrid / traction battery management | 7E5 | 7ED |  |
| A5 | Front sensors driver assistance | 74F | 7B9 |  |
| A9 | Structure-borne sound actuator | 71C | 786 |  |
| AD | Brake system sensors | 762 | 7CC |  |
| BD | High-voltage charge management | 765 | 7CF |  |
| C6 | High-voltage charger | 744 | 7AE |  |

Identification: F187 part number, F189 software version, F191 / F1A3 hardware, F197 system name, F18C serial number, F190 VIN, F19E / F1A2 ASAM/ODX file, F17C FAZIT, F1AA, F1AD engine code, 0600 coding, F186 session. Live data of engine and gearbox: F400 + OBD PID with the SAE J1979 scaling. Other modules: `VagLiveValues`, identifiers that several models share. ABS wheel speeds are 1800-1803, or all four in 03E8 ("combined") on some newer cars; most models scale them by 1/10 km/h, some differently, so compare with the speedometer. A module that does not support a value shows it as an error.

## BMW

500 kbit/s. The tester sends on 6F1 with the module address as first data byte; module xx answers on 6xx with F1 as first byte. Frames are padded with FF. DTC mask 0C (pending + confirmed), FF with "Include history". The airbag (01) is read even when the scan missed it.

| Address | Module |
|---|---|
| 00 | JBE / Body (older) |
| 01 | ACSM - Airbag |
| 02 | SZL - Steering column |
| 0D | KAFAS - Camera |
| 0E | SVT - Servotronic |
| 10 | ZGW - Central gateway |
| 12 | DME - Engine |
| 13 | DME2 - Engine (2nd) |
| 17 | EKPS - Fuel pump |
| 18 | EGS - Transmission |
| 19 | LMV / VTG |
| 1C | ICM - Chassis mgmt |
| 20 | RDC - Tyre pressure |
| 21 | FRR - Radar / ACC |
| 22 | HSR - Rear steer |
| 29 | DSC - Stability |
| 2A | EMF - Parking brake |
| 2E | PDC / PMA - Park |
| 30 | EPS - Power steering |
| 31 | EARSH - Active roll |
| 35 | TRSVC - Top view |
| 38 | EDC / VDP - Damping |
| 3B | GWS - Gear selector |
| 40 | FEM / BDC - Body |
| 41 | DDE / Body 2 |
| 44 | LHM - Lights |
| 56 | FZD - Roof |
| 5D | KAFAS 2 |
| 60 | KOMBI - Instruments |
| 61 | Telematics |
| 62 | TCB / ATM - Telematics |
| 63 | HU - Head unit |
| 64 | PDC (alt) |
| 67 | ZBE - iDrive controller |
| 6D | Seat (driver) |
| 6E | Seat (passenger) |
| 71 | AHM - Trailer |
| 72 | FLA / Lights |
| 73 | CID - Display |
| 76 | AMPT - Amplifier |
| 78 | IHKA - Climate |
| 7A | PMA |
| A0 | CID (alt) |

## Ford

How to use it, limits and file formats: [FORD.md](FORD.md). Code: `src/Ddt4All.Manufacturers/Ford`.

11-bit ids, answers on request + 8, frames padded to 8 bytes. A module sits on HS-CAN (500 kbit/s) or MS-CAN (125 kbit/s) depending on model and year, so each has a second entry for the other bus (`726-HS`). `ModuleBus` changes the bus according to `MsCanAccess`; a bus that can't be reached raises `BusUnavailableException`, and the scan reports it as not scanned. Modules are probed with `22 F1 90`. `ModuleSession` gives a job of several requests exclusive access to one module.

"Common" modules are in the quick scan, on both buses. The full scan covers 700-7E7 on both.

| Request | Module | Usual bus | Common |
|---|---|---|---|
| 7E0 | PCM - Engine / powertrain | HS-CAN | yes |
| 7E1 | TCM - Transmission | HS-CAN | yes |
| 760 | ABS - Brakes and stability | HS-CAN | yes |
| 703 | AWD - All-wheel drive | HS-CAN | yes |
| 7D2 | GFM - Gateway / front module | HS-CAN | yes |
| 726 | BCM - Body control | MS-CAN |  |
| 720 | IPC - Instrument cluster | MS-CAN |  |
| 7D0 | APIM - SYNC | MS-CAN |  |
| 706 | IPMA - Front camera | HS-CAN |  |
| 714 | HSWM - Heated steering wheel | HS-CAN |  |
| 724 | SCCM - Steering column | HS-CAN |  |
| 727 | ACM - Audio | HS-CAN |  |
| 730 | PSCM - Power steering | HS-CAN |  |
| 733 | HVAC - Climate | HS-CAN |  |
| 736 | PAM - Parking aid | HS-CAN |  |
| 737 | RCM - Airbag | HS-CAN |  |
| 754 | TCU - Telematics | HS-CAN |  |
| 783 | DSP - Amplifier | HS-CAN |  |
| 7A7 | FCIM - Front controls | HS-CAN |  |
| 7B1 | IPMB - Camera processing | HS-CAN |  |
| 7C5 | SECM - Steering effort | HS-CAN |  |
| 7D5 | DACMC - Digital audio | HS-CAN |  |
