# Third-party data

| What | Where in this project | Source | Licence |
|---|---|---|---|
| Texts of generic fault codes (P0, P2, P3, U0, U3) | `src/Ddt4All.Manufacturers/Data/dtc-generic.json` | [OBDex](https://github.com/foerbsnavi/OBDex) | data CC0 1.0 |
| Texts of VW P1xxx codes (capitalisation changed) | `src/Ddt4All.Manufacturers/Data/dtc-vag.json` | [dtc-database](https://github.com/Wal33D/dtc-database) | MIT, below |
| Identifiers and scaling of VW group live values | `src/Ddt4All.Manufacturers/Vag/VagLiveValues.cs` | [OBDb](https://github.com/OBDb), by its contributors; selected and renamed | [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/) |
| Formulas of VW measuring blocks | `src/Ddt4All.Core/Codec/KwpMeasuringValue.cs` | [KLineKWP1281Lib](https://github.com/domnulvlad/KLineKWP1281Lib), [blafusel.de](https://www.blafusel.de/) | GPL-3.0 |

The texts of VW's five-digit numbers were written for this project. The numbers and part designations were checked against public lists; no label files or texts of commercial diagnostic software were copied.

## dtc-database

MIT License

Copyright (c) 2024 Wal33D (Waleed Judah)

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
