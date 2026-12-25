# SkyRoof

This is a fork of [SkyRoof](https://github.com/VE3NEA/SkyRoof) by VE3NEA, based on version 1.60. See
[Changes in This Fork](#changes-in-this-fork) for the differences.

For the original project, please see:

- [SkyRoof Website](https://ve3nea.github.io/SkyRoof)
- [SkyRoof Discussion Group](https://groups.google.com/g/skyroof)

<center><br><br>

![SkyRoof](docs/images/skyroof_icon.png)

</center>

## Changes in This Fork

The website, the discussion group and the installers of the original project do not cover these changes.

**User interface**

- the whole user interface is converted from Windows Forms to WPF, with the controls and the dark and light
  themes of [UILibrary](https://github.com/fredfeldman/UILibrary), see [the migration notes](docs/wpf-migration.md);
- the waterfall is in the center of the window, it can be hidden but no longer floats. The side panels can be collapsed
  to the edge of the window;
- the window layout is saved in a new setting. The panels that were open in the original version are opened again,
  but their positions are not kept;
- easier keyboard entry in the QSO Entry panel: Enter saves the QSO, and the focus returns to the callsign;
- names for screen readers on the sliders, lists and fields.

**Radios**

- [BladeRF support](docs/users_guide/setting_up_sdr.md), receive only;
- the HackRF gain is now set correctly above 65 dB.

**Telemetry**

- [Orbcomm decoder](docs/users_guide/telemetry_panel.md#orbcomm) for the 137-138 MHz downlink. It shows the signal
  quality, the position reported by the satellite, the list of channels and the packet statistics. Tested with
  signals received from the satellites. The messages of the subscribers are only counted, never shown or saved;
- [reception log](docs/users_guide/reception_log_panel.md): when and which satellites were received, separate from
  the QSO log.

**Fixes**

- the waterfall scale could be up to 1.5 MHz off after the SDR was started;
- the waterfall stopped while a slider was being dragged, and showed old signals at wrong frequencies after
  the SDR was retuned;
- the SDR could stop when the spectrum analyzer was replaced, and a block of samples could be lost when
  the FT4 or telemetry decoder was;
- changing a control of the frequency widget in the Terrestrial or No Uplink state no longer resets the saved
  corrections of the satellite.

## Building The Solution

To build SkyRoof, open the solution in Visual Studio 2026 and click on Build in the menu.
