**New: Ford next to Renault, VW group and BMW.** Pick Ford at the top of the sidebar.

**Ford has only been tested on the built-in simulator, never on a real car or adapter. That includes coding and clearing faults.** Read first, and check an option against your car before you write it.

- **Scan, VIN, fault codes and clearing** for modules on both Ford CAN buses (HS-CAN and MS-CAN).
- **Live data and graphs**: standard engine values on every car, and extra values for 28 Ford and Lincoln model ranges. Choose the model on the Connect page, or look it up online from the VIN (it is sent only after you confirm).
- **Coding**: change module options by name, open, save and compare as-built files, or write raw values. Writing needs expert mode and a confirmation, saves a backup first and reads the value back.
- **Service**: battery monitoring reset (reported by the community, not verified) and module restarts, with a preview that sends nothing. You can add your own procedures.
- **Capture**: record what another program, such as your own FORScan, asks your adapter, and turn it into a procedure.

Adapters for MS-CAN: OBDLink EX works automatically with its own profile. For a vLinker FS choose "Switched by the adapter" on the Connect page. With an ELM327 that has an HS/MS switch, the app tells you when to move it. Other adapters reach only the modules on HS-CAN.

Limits:

- No security access, programming or DoIP for Ford. Modules that ask for security access refuse the write.
- Option names of modules other than SYNC can be approximate, because their layout is inferred from the source.
- The new Ford pages are in English only for now.

Guide and file formats: docs/FORD.md. Sources and licences: docs/THIRD-PARTY.md.
