# Reception Log Panel

The Reception Log panel shows when and which satellites have been received. It is not a QSO log: nothing has to be
entered, and the entries do not go to the QSO log or to any online service.

To open the panel, click on **View / Reception Log** in the main menu. The log is kept even if the panel is closed.

## What Is Logged

SkyRoof makes one entry for each transmitter in each pass of the satellite. Only the satellite that is
[selected](satellite_selector.md) is logged, and only while it is above the horizon. An entry is made when:

- something is **decoded**: telemetry frames, images, voice messages or Orbcomm packets in the
  [Telemetry](telemetry_panel.md) panel, or messages in the [FT4 Console](ft4_console_panel.md). These panels
  must be open;
- there is a **signal** in the passband of the receiver for at least 5 seconds within a minute, even if nothing
  is decoded. This needs an SDR.

A signal that is not decoded may be a local one. If its frequency does not follow the Doppler shift of the satellite,
the entry is removed. This takes from half a minute to a few minutes, longer if the satellite is low. A local signal
that covers many frequencies, or is present only for a short time, may stay in the log. Several satellites may also
use the same frequency, then the entry has the name of the selected one.

Signals played back with the [Recorder](recorder_panel.md) and those received in the Terrestrial mode are not logged.

## The Table

- **Start** - when the signal was received first, in UTC or local time, as selected on the [clock](clock.md);
- **Duration** - the time between the first and the last reception, in minutes and seconds;
- **Satellite**, **Transmitter**, **Downlink** - what was received, the frequency is in MHz without the Doppler shift;
- **Elevation** - the highest elevation of the satellite at which it was received;
- **Signal** - the best level of the signal above the noise, empty if it was not measured;
- **Received** - what was decoded, or "signal" if nothing was.

The latest entry is on top. Hover the mouse over an entry to see more details. Select a satellite in the box above the
table to see only its entries.

To delete an entry, right-click on it and click on **Delete Entry**, or press the Del key.

## The File

The log is saved in the file **ReceptionLog.csv** in the [data folder](data_folder.md), once a minute and at exit. Click
on **Show File** to find it. The file can be opened in Excel and other programs, all times in it are in UTC. SkyRoof
cannot save the log while another program keeps the file locked, it tries again every minute.

## Settings

The settings are in the **Reception Log** section of the [Settings](settings_window.md) window:

- **Enabled** - turns the log on and off;
- **Log Undecoded Signals** - if off, only what is decoded is logged;
- **Minimum Signal, dB** - how strong an undecoded signal must be to be logged. Increase it if there are
  entries for signals that you do not see on the waterfall.
