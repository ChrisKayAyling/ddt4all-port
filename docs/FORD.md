# Ford

Ported from the FordDiag tool: scan, faults, live data, coding, service procedures and capture. **Only run against the built-in simulator so far, never on a real car or adapter.** Unofficial; not affiliated with Ford or FORScan.

## Adapter and the two buses

Ford cars have two CAN buses on the OBD socket: HS-CAN (500 kbit/s, pins 6/14) and MS-CAN (125 kbit/s, pins 3/11). Choose on *Connect > Ford vehicle > MS-CAN access* how your adapter reaches the second one:

| Adapter | Setting |
|---|---|
| OBDLink EX | By adapter type (automatic with the OBDLink EX profile) |
| vLinker FS | Switched by the adapter |
| ELM327 with an HS/MS switch | Switch on the adapter; you are asked when to move it. Connect with the switch on HS-CAN. |
| any other | Not available; only modules on HS-CAN are found |

Do not choose "Switched by the adapter" for an adapter without MS-CAN: it would talk at the wrong speed on the main bus and disturb it.

The scan looks for every common module on both buses, because the bus depends on model and year. DoIP is not supported for Ford.

## Vehicle model and live values

The engine offers standard OBD values on every car. Choosing a vehicle model adds its own values (OBDb project, 28 sets) to Screens and Graphs. Values OBDb marks as experimental are hidden unless you tick the box. The VIN is decoded offline. *Look up online* asks the free decoder of the US road safety authority (NHTSA) for the model; the VIN is sent only after you confirm.

## Coding

*Read from module*, change options by name, *Write changes to module*. Writing needs expert mode and a confirmation that lists the changes. The module is read again first, at least 12 V is required when the adapter reports the voltage, the old value is saved in `ford/backups` in the data folder, and the new value is read back. *Raw DID access* lists the backups and can put one back.

Check the name of an option against your car before you write it:

- The definitions of modules other than the APIM infer the width of each line from the source, so their layout can be approximate.
- That block N is data identifier `DE00 + N - 1` is documented for the APIM and assumed for the others.
- Security access (27), programming and flashing are not supported. Modules that ask for security access refuse the write.

## Service and Capture

A procedure shows its conditions, warnings and the exact bytes; *Preview* sends nothing. *Run* needs expert mode and a confirmation, and its closing steps are sent even after a failure or Stop. Built in are the battery monitoring reset (reported by the community, not verified) and module restarts. No actuator tests are included because no open source publishes the identifiers.

*Capture* sits between another program (such as your own FORScan) and your adapter, passes every byte on unchanged and records what was asked. Put a marker before each action, then turn that section into a procedure for the Service page. Disconnect this app first: it can't share the adapter.

## Your own files

Put `*.json` files into these folders below the settings folder (Windows: `%APPDATA%\DDT4All.NET`, Linux: `~/.config/DDT4All.NET`). A file whose `id` matches a built-in entry replaces it. Broken files are skipped and named in the log. Files written for FordDiag work unchanged.

### ford/service: procedures

```json
{ "procedures": [ {
    "id": "fan-test", "name": "Cooling fan on", "kind": "outputTest",
    "category": "Engine", "module": "7E0",
    "description": "...", "conditions": ["Engine off"], "warnings": ["Keep hands clear of the fan."],
    "minVoltage": 12.0, "confidence": "user", "source": "where you got the bytes",
    "steps":   [ { "hex": "10 03", "desc": "Extended session" },
                 { "hex": "2F F0 01 03 64", "expect": "6F F0 01 03", "desc": "Fan 100 %", "hold": 5 } ],
    "cleanup": [ { "hex": "2F F0 01 00", "desc": "Return control to the module" }, { "hex": "10 01", "desc": "Default session" } ]
} ] }
```

`kind` is `service` or `outputTest`. Without `module` the user picks one. `hold` is in seconds; tester present is sent meanwhile. `expect` is the start of the positive answer (default: service id + 40). The identifiers above are an example, not real Ford values.

### ford/pids: live values

Same shape as `src/Ddt4All.Manufacturers/Ford/Definitions/Pids/*.json`: `commands` with `hdr` (request id), `did` (4 hex digits) and `signals` with `len` in bits, optional `bix` (bit index, most significant first, after `62 DID`), `mul`, `div`, `add`, `min`, `max`, `unit`, `signed`, `map`.

### ford/definitions: option names

Same shape as `src/Ddt4All.Manufacturers/Ford/Definitions/Coding/*.json`: blocks with fields (`byte`, `bit` = offset of the lowest bit in the field's last byte, `size` in bits, `kind`, `options`).
