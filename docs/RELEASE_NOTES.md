**VW / Audi / Skoda / Seat: clearing on older units, fault descriptions, and live graphs beyond the engine.**

- **Clearing faults on older units** (KWP2000, such as engine and ABS of the Passat B6 and B7) is now possible. As for all units it needs expert mode and a confirmation that names the modules, and the faults are read again afterwards.
- **Fault descriptions**: 8,584 generic codes, 528 VW P1xxx codes and 161 common five-digit VW numbers, for example "00283: Wheel speed sensor, front left (G47)". The kind of fault (open circuit, implausible signal and so on) is shown as well where the unit reports it.
- **Live data and graphs for more modules**: open the ABS module, go to Graphs and pick "wheel" to plot all four wheel speeds. Newer cars also get values for climate control, instrument cluster, gateway (battery), steering, gearbox and all-wheel drive. Older units offer their measuring blocks 001-125 on the Screens and Graphs pages.

**Clearing, the texts and the new live values are untested on a real car**; they have only been run against a simulator. Write down or photograph the faults before you clear them.

Limits:

- VW's complete text database is not public, so many codes of the body and comfort modules still have no description. You can add your own, see the README. Sources and licences: docs/THIRD-PARTY.md.
- Measuring blocks of older units report value and unit but not what the value means. Only the ABS wheel speeds (block 001) have names, in the usual order; check it once by turning a single wheel.
- Some newer models scale the wheel speeds differently. Compare with the speedometer.
