# Setting Up CAT Control

SkyRoof uses an external program, either skyctld.exe from SkyCAT or rigctld.exe from HamLib, to control the transceiver. In both cases the CAT control commands are sent using the TCP protocol, so the radio may be moved to a remote computer and controlled via the network if desired.

The IC-9700 can also be controlled directly via the network, without an external program and without a USB cable,
see [IC-9700 via the Network](#ic-9700-via-the-network).

## SkyCAT

SkyCAT is specifically designed for the best satellite tracking experience. It has an open architecture where support of the new radio models is added by creating the command definition files with the corresponding commands. Check the [SkyCAT web site](https://ve3nea.github.io/SkyCAT/index.html)
for the list of currently supported radios. If your radio model is not yet supported, either create a command definition file for it using the instructions on the SkyCAT web site, or use rigctld.exe instead (see below).

## Using skycat.exe

If your radio is supported by SkyCAT, use skycatd.exe, a command line program that comes as part of the SkyCAT package. To start using it, follow the
[setup instructions](https://ve3nea.github.io/SkyCAT/skycatd.html) on the SkyCAT web site.

The latest command definition files are available [here](https://github.com/VE3NEA/SkyCAT/tree/master/Rigs).
Update the file for your radio before you proceed.

## Using rigctld.exe

If a SkyCAT command definition file for your transceiver is not yet available, use **rigctld.exe**, a HamLib-based CAT control daemon. Note, however, that some commands may not work properly with rigctld.exe.

1. Download **hamlib-w64-4.5.5.exe** [from GitHub](https://github.com/Hamlib/Hamlib/releases/tag/4.5.5).
Other versions may not work correctly.
2. Run the downloaded file to install HamLib, note the folder where it is installed.
3. Create a shortcut to start **rigctld.exe*, with command line arguments:

    ![Rigctld Shortcut](../images/rigctld_shortcut.png)

    The arguments on the command line must be tailored for your specific radio and COM port settings. Refer to the
    [rigctld documentation](https://hamlib.sourceforge.net/html/rigctld.1.html) for a complete description
    of the arguments.

    Assuming that HamLib is installed in the default location, here is an example string for the shortcut:

    ```cmd
    "C:\Program Files\hamlib-w64-4.5.5\bin\rigctld.exe" -m 3081 -r COM9 -s 115200 
    ```

    In the string above the following arguments are used:

    - **-m 3081** - the radio model; 3081 is the Id of IC-9700 (see the
    [list of id's](https://github.com/Hamlib/Hamlib/wiki/Supported-Radios));
    - **-r COM9** - the COM port used by the radio. In this case, the USB connection to IC-9700 creates two virtual
        COM ports, COM9 and COM10. The port with the lower number is used for CAT;
    - **-s 115200** - use the highest available COM port speed;
    - **-vvvvv** - optional, writes detailed information to the console window. Useful for troubleshooting.

4. Run rigctld.exe using this shortcut before you enable CAT control in SkyRoof.

## Settings

The CAT Control settings in the [Settings dialog](settings_window.md) are the same for skycatd.exe and rigctld.exe.

Click on **Tools / Settings** in the main menu to open the **Settings dialog**:

![Settings Dialog](../images/cat_settings.png)

- **Delay** determines how often SkyRoof sends commands to the radio. The default delay of 100 ms
    is good in most cases. Increase the delay if your radio's CAT interface is slow;
- **Log Traffic** should be set to False and enabled only for debugging;
- **Ignore Dial Knob** - by default, CAT control allows you to change the frequency both in the program and by
    spinning the dial knob. If for some reason this causes trouble, change this setting to True, so that the dial knob rotation is ignored.

The two sections in the Settings, **RX CAT** and **TX CAT**, allow you to use either the same radio for RX and TX, or
two different radios. You can also enable only one of those, or disable both. The recommended configuration is to use an SDR for reception and a transceiver for transmission, in this case RX CAT should be disabled.

To use the same radio for RX and TX, set **Host** and **TCP Port** to the same values in
both sections.

To use two different radios, create a second shortcut for the second radio, and specify a different port number on the command line.
Enter this port number in the settings as well, and run two instances of **rigctld.exe** using both shortcuts.

The settings in the RX and TX sections are:

- **Connection** - **rigctld / skycatd** to use one of these programs, or **IC-9700 network** to connect to the radio
    directly. **Host** and **TCP Port** are not used in the latter case;
- **Host** - should be "127.0.0.1" or "localhost" if skycatd or rigctld is running on the same computer as SkyRoof. It may be changed to a different address for remote control;
- **TCP Port** - 4532 is the default port used by skycatd and rigctld. Use a different port in one of the sections to control different radios for RX and TX;
- **Enabled** - enable or disable CAT. Another way to toggle CAT is to click on the CAT labels on the status bar:

    ![CAT on Statusbar](../images/cat_on_statusbar.png)

- **Show Corrected Frequency** - The SkyRoof can display either the nominal frequency of the satellite transmitter, or the
    frequency with all corrections applied. Another way to toggle this setting is via the right-click menu on the frequency display widget on the toolbar.

## IC-9700 via the Network

SkyRoof can connect to the LAN port of the IC-9700 directly. skycatd.exe, rigctld.exe, the Icom RS-BA1 software, the USB
cable and the virtual COM ports are not needed.

> [!Note]
> The connection, receiver control and audio have been tested with a real IC-9700. Transmitting and the satellite mode
have been tested only with a simulated radio so far. When you use them for the first time, check that the radio returns
to receive when you stop transmitting.

### Settings in the Radio

Connect the radio to your network and open **MENU / SET / Network**:

- set **Network Control** to **ON**;
- set a user name and a password in **Network User1**;
- write down the **IP Address**. It is better to use a fixed address, or to reserve the address in the router;
- **Control Port**, **Serial Port** and **Audio Port** are 50001, 50002 and 50003 by default. These are UDP ports.

Restart the radio if it asks for it.

### Settings in SkyRoof

1. Set **Connection** to **IC-9700 network** in the **RX CAT** and / or **TX CAT** section, and set **Enabled** to **True**.
2. Fill in the **IC-9700 Network** section, it is used for both RX and TX:

    - **Address** - the IP address or the host name of the radio;
    - **Control Port**, **Serial Port**, **Audio Port** - same as in the radio;
    - **User Name** and **Password** - same as in the radio. The password is not shown after you have entered it. It is
        encrypted for your Windows account, so it has to be entered again if you copy the settings to another computer.
        To delete it, use the **Reset** command in the right-click menu;
    - **Receive Audio** - play the audio received by the radio.

### How It Works

- If the radio is used for both RX and TX, SkyRoof turns the satellite mode on: the **Main** band is used for reception,
    the **Sub** band for transmission. If the uplink and downlink are on the same band, it uses Split instead;
- SkyRoof turns off **Dual Watch** and **Auto Repeater**, and does not change the other settings in the menu of the radio;
- the audio of the radio is played only when **RX CAT** uses the network connection. It goes to the **Speaker Audio Device**,
    and is controlled with the **Soundcard** label and the AF gain slider, same as the audio of the SDR. If the SDR
    is also running, you hear both. The audio of the radio is not used by the recorder and by the decoders;
- the radio accepts only one network client at a time. Close RS-BA1, wfview and similar programs before you connect.
    SkyRoof closes its connection when you exit the program, or when you disable both RX CAT and TX CAT;
- if the connection is lost, SkyRoof connects again automatically. It never starts transmitting on its own
    after that. If the network fails while you are transmitting, SkyRoof cannot tell the radio to stop until it
    connects again, so set the **Time-Out Timer** in the radio.

### If It Does Not Connect

Hover over the **RX CAT** or **TX CAT** label on the status bar to see the reason:

- **No answer from the radio** - check the address, the ports, the firewall and the **Network Control** setting in the radio;
- **The radio did not accept the user name or password** - SkyRoof does not try again until you change the settings;
- **The radio is in use by** ... or **The radio is busy** - close the other program. SkyRoof keeps trying. If SkyRoof was not
    closed normally, the radio may need a minute or so to release the old connection;
- **The radio does not reply to the CI-V commands** - the radio is in standby, turn it on.

To see the details, set **Log Traffic** to **True** and look in the log file in the [data folder](data_folder.md). The user
name and password are not written to the log.

## Using CAT with a Transverter

If your transceiver does not understand VHF/UHF frequencies (e.g., a "dumb" HF rig connected
via a transverter, or an HF rig such as the IC-7300), enable the **RX CAT Offset** and / or
**TX CAT Offset** in the **Transverter** section of the Settings. SkyRoof will then send the
IF frequency (e.g., 29.950 MHz) to the radio instead of the satellite RF (e.g., 145.950 MHz).
Modern rigs with built-in XVRT support (e.g., the K3S) do their own conversion internally and
should leave these offsets **disabled**.

When a CAT offset is enabled but no transverter band covers the current frequency, the **RX CAT**
or **TX CAT** label on the status bar turns **yellow** and SkyRoof skips the CAT command rather
than send a frequency the radio cannot tune. Hover over the label to see the explanation.

See [Setting Up Transverter](setting_up_transverter.md).

## Model-Specific Notes

### IC-9700

- set **CI-V USB Port** in the transceiver menu to **Unlink from REMOTE**;
- note that the radio is used in the Dual Watch mode, not in the Sat mode, so the upper frequency on the transceiver screen is uplink, the lower one is downlink. This does not apply to the
  [network connection](#ic-9700-via-the-network), which uses the satellite mode.

## IC-991A

- set **CAT RTS** in the transceiver menu to Disabled.
