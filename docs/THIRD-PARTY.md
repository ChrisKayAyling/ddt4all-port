# Third-party data

| What | Where in this project | Source | Licence |
|---|---|---|---|
| Texts of generic fault codes (P0, P2, P3, U0, U3) | `src/Ddt4All.Manufacturers/Data/dtc-generic.json` | [OBDex](https://github.com/foerbsnavi/OBDex) | data CC0 1.0 |
| Texts of VW P1xxx codes (capitalisation changed) | `src/Ddt4All.Manufacturers/Data/dtc-vag.json` | [dtc-database](https://github.com/Wal33D/dtc-database) | MIT, below |
| Identifiers and scaling of VW group live values | `src/Ddt4All.Manufacturers/Vag/VagLiveValues.cs` | [OBDb](https://github.com/OBDb), by its contributors; selected and renamed | [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/) |
| Formulas of VW measuring blocks | `src/Ddt4All.Core/Codec/KwpMeasuringValue.cs` | [KLineKWP1281Lib](https://github.com/domnulvlad/KLineKWP1281Lib), [blafusel.de](https://www.blafusel.de/) | GPL-3.0 |
| Ford live values per model | `src/Ddt4All.Manufacturers/Ford/Definitions/Pids/` | [OBDb](https://github.com/OBDb), by its contributors; converted to compact JSON | [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/) |
| Ford option names of SYNC 3 and SYNC 4 | `src/Ddt4All.Manufacturers/Ford/Definitions/Coding/apim-*.json` | [apim-asbuilt-decode](https://github.com/consp/apim-asbuilt-decode) | GPL-3.0 |
| Ford option names of the other modules | `src/Ddt4All.Manufacturers/Ford/Definitions/Coding/cyan-*.json` | [CyanLabs As-Built Database](https://cyanlabs.net/asbuilt-db/), credit to the CyanLabs community | free to use |

Online service, used only on request: the VIN decoder [NHTSA vPIC](https://vpic.nhtsa.dot.gov/).

The texts of VW's five-digit numbers were written for this project. The numbers and part designations were checked against public lists; no label files or texts of commercial diagnostic software were copied.

## dtc-database

MIT License

Copyright (c) 2024 Wal33D (Waleed Judah)

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
