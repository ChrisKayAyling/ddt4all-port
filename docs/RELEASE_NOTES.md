**New: older VW group cars** (roughly 2004-2012, such as the Passat B6 and B7). Their engine, ABS, airbag and other units often speak the older KWP2000 protocol, carried by VW TP2.0, and were missing from the scan.

- The scan now also looks for these units: automatically when the engine or ABS does not answer, and always with "all modules". This adds about half a minute to a minute.
- Part number, software version and the unit's own name are read, and so are its fault codes.
- Scan results are now written to the log.

**The support for older VW units is new and untested on a real car.** It has only been run against a simulator. Clearing faults is switched off for these units until reading has proved itself; for all other units it still needs expert mode and a confirmation.

If a unit is still missing: set the log level to Trace in Settings, connect and scan again. The log can contain the VIN, so do not post it publicly.
