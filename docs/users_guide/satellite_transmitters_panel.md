# Satellite Transmitters

The Satellite Transmitters panel shows the list of transmitters carried by the currently selected satellite. It is similar to the
bottom part of the
[Satellite Details window](satellite_details_window.md)
but is dockable for permanent visibility:

![Satellite Transmitters Panel](../images/satellite_transmitters_panel.png)

Click on the transmitter in the **SatNOGS** section to select it. Move the mouse cursor over the transmitter name to see the details
on the mouse tooltip.

## Signals That Are Not in the Database

Some satellites transmit on frequencies that the SatNOGS database does not list. You can add such a signal to the
satellite, then it is tracked with the Doppler correction, decoded and logged like any other transmitter.

1. Select the satellite that sends the signal.
2. Do one of the following:
    - right-click on the signal on the [frequency scale](frequency_scale.md), away from the satellite names and the green
      rectangle, and click on **Add Transmitter to ...** in the menu;
    - if the receiver is already tuned to the signal as a terrestrial one, right-click on the downlink frequency on the
      [toolbar](frequency_control.md) and use the same command;
    - click on **Add...** in this panel.
3. Check the frequency. It is filled in if the signal was selected on the scale or on the toolbar. If the
   satellite is above the horizon, the Doppler shift is already removed, and the value is rounded to 0.5 kHz.
4. Enter the mode and the baud rate if you know them, and click on **Add**. The new transmitter is selected.

If the satellite already has a transmitter with the same description, the frequency is added to the new one.

If you do not know the parameters of a digital signal, leave the mode at **Unknown** and use
[Discover](telemetry_panel.md) in the Signal Details dialog of the Telemetry panel while the satellite is above the
horizon. It may find the parameters if the signal is of a kind that SkyRoof FF can decode. On an Orbcomm satellite any
signal in the band 137-138 MHz is decoded without any settings.

The transmitters you have added are listed in the **Added by User** section. To change one, select it and click on
**Edit...**, or right-click on it and click on **Edit Transmitter**. If you change the mode or the baud rate, the parameters
saved for it in the Signal Details dialog are deleted, because they belong to the old signal. To delete a transmitter,
right-click on it and click on **Delete Transmitter**. The transmitters from the database cannot be edited or deleted here.

The added transmitters are kept in the file `user-transmitters.json` in the [data folder](data_folder.md) and stay
there when a new satellite database is downloaded.
