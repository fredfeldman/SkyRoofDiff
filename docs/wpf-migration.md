# Migration to WPF

SkyRoof has been moved from Windows Forms to WPF with the controls and themes of
[UILibrary](https://github.com/fredfeldman/UILibrary). The work was done in eight stages,
this file tells what changed in each of them.

## Stage 1: main window (done)

- `Forms/MainWindow.xaml` replaces `MainForm`: title bar, menus, docking and status bar are WPF.
- `UiDockHost` replaces DockPanelSuite. The 13 side panels are dock panes, the waterfall is the center.
- Panels that were still Windows Forms were shown through `WinFormsHost`. None is left after stage 7.
- The layout is saved in `Ui.DockLayout`. The old `Ui.DockingLayoutString` is read once, to open the same
  panels, and is left in the file for the older versions.

Known limits:

- The waterfall can be hidden but not floated, because the center of `UiDockHost` is not a pane.
- A panel that creates windows or shows `WaitBox` in its constructor processes messages. `PanelSlot` is
  protected against being entered twice for this reason, new code must be too.

## Stage 2: panels with lists and text (done)

- Group, Transmitters, Passes, Satellite Details, Auto Selection, Recorder and QSO Entry are WPF panels. The
  dialog that edits the auto-selection schedule followed in stage 6.
- The property grid of Satellite Details is a table with groups, its values can be selected and copied.
- The UTC field of QSO Entry is a text box (`UtcTextBox`), the drop-down calendar is gone.
- `WaveformWidget` is a WPF element.

Shared parts, all in `UiLibrary`:

- `WpfPanel`: base class of the panels. Its `OnClosing` replaces the `FormClosing` event.
- `PanelStyles.xaml`: row heights, tables, titles and links, merged into the resources of each panel.
- `PanelTable`: table whose rows are picked, not selected. Change its rows inside `ChangeRows`, otherwise the
  arrow keys stop working after a refresh.

## Stage 3: toolbar (done)

- `MainToolbar` and its widgets are WPF: satellite selector, photo, frequency, gain, rotator and clock. The
  dialogs that they open followed in stage 6.
- `CAT/FrequencyControl` (`ctx.FrequencyControl`) holds the CAT, Doppler and transverter logic that was in
  `FrequencyWidget`. It has no user interface, the widget listens to its events.
- Each control of `FrequencyWidget` changes only its own setting. Before, any change made in the Terrestrial or
  No Uplink state replaced the saved corrections of the satellite with zeros.
- `ToolbarStyles.xaml` in `UiLibrary` has the sizes and styles of the toolbar, merged into each widget.
- The CAT and rotator engines post their events to the `SynchronizationContext` that is current when they are
  created. The Windows Forms toolbar used to install one, now the constructor of `MainWindow` does it first thing.

## Stage 4: drawn panels (done)

- Timeline, Sky View, QSO Scheduler and FT4 Console are WPF. The windows that they open followed in
  stage 6.
- What was painted with GDI+ is drawn in `OnRender`: `TimelinePanel`, `SkyPlotWidget`, the bars of the FT4 Console
  and its message list. `WpfDrawing` has the shared helpers, `DrawingToolTip` shows the tooltip of a thing that is
  drawn, not a control.
- `AudioWaterfallWidget` writes one line at a time to a `WriteableBitmap` used as a ring buffer. One line is one
  pixel of the display.
- A WPF element is not painted again on its own. `MainWindow` tells the QSO Scheduler once a second to update the
  wait times, and `RefreshTimeDisplay` tells the panels when the clock changes between UTC and local time.
- Events of the decoder, the sender and the soundcard come from other threads. They go through
  `Dispatcher.BeginInvoke`, and do nothing if the panel has been closed in the meantime.
- The volume of the FT4 transmitter is set when the panel opens. Before, it stayed at zero until the TX Gain slider
  was moved if the saved gain was the default one, -30 dB.

## Stage 5: Telemetry (done)

- `TelemetryPanel` is WPF. The dialogs that it opens, Signal Details, Denoise Image and the AMSAT report, followed in
  stage 6. They get the area to be centered over, not a control.
- The decoder is in the `Telemetry` folder and has no user interface, except that it owns the Signal Details dialog
  while it is open:
  - `TelemetrySession` runs the decoding pipeline of the selected transmitter, saves what is received, and has the
    state shown in the header. It posts the events of the decoding thread to the thread of the user interface, they
    do nothing after the panel is closed. An image that is being received at that moment is still saved.
  - `TelemetryTree` has the passes and what was received in them. The panel shows its flat list `Rows` in a list
    box, not in a `TreeView`: a pass may have thousands of fragments, and only the visible rows are created.
  - `TelemetryFiles` writes the images, voice and frames, and combines the image with those of the previous passes.
  - `AudioClipPlayer` plays the voice messages and the lines of the FM transcript.
- Received JPEG files are decoded with GDI+ on purpose, they are often damaged. See `TelemetryImages`.
- The text no longer jumps to the top when more is received, and a selection in it is kept. A transcript follows the
  speech unless it is scrolled up. Selecting text with the mouse does not play it.
- Names that do not fit in the list are cut off and shown in a tooltip, there is no horizontal scroll bar.

## Stage 6: dialogs (done)

- All dialogs are WPF, derived from `DialogWindow`. It merges `PanelStyles.xaml` and `DialogStyles.xaml`, so the XAML
  of a dialog must not replace `Window.Resources`. `ShowDialog` finds the owner itself. `TopLeft` or `CenterOver` place
  the dialog at a point or over an area, in pixels.
- The file and folder dialogs are those of the system.
- `PropertyTable` replaces `PropertyGrid` in Settings and SDR Devices. It shows any object with the same attributes, type
  converters and `Reset...` and `ShouldSerialize...` methods as before, so a new setting needs only its property.
  `PropertyRow` reads and writes the values and decides which editor a value gets. A setting of a new kind that is not
  text, a list of choices, a check box, a color, flags or a list of objects needs a new `PropertyKind` and a template.
- `CollectionDialog` edits a list of objects, such as the transverter bands, on a copy of the list.
- The names of the settings in `SettingsDialog`, such as `SkyRoof.UserSettings.Call`, are the class and the property.
  Some of those in `grid_PropertyValueChanged` do not exist any more, `SkyRoof.Ft4ConsoleSettings.EnableTransmit` for
  one, so these values are not checked. This was so before the conversion too.
- `TreeItem` is a node of the trees in the Satellites and Groups and the Auto Selection Schedule dialogs.
- A window with `SizeToContent` that WPF does not position itself has to be measured twice, see `DialogWindow`.

## Stage 7: OpenGL (done)

- Waterfall and Earth View are WPF. `WaterfallSlidersWidget`, shown in a popup, replaces the window with the sliders.
  `FrequencyScale` is drawn in `OnRender`.
- `OpenglView` is the base class of what is drawn with OpenGL: `WaterfallControl` and `EarthControl`. A derived class
  draws in `DrawScene`. The view has its own OpenGL context, call `gl.MakeCurrent()` before using it anywhere else.
- The picture is drawn to a surface shared with Direct3D (`SharedSurface`, `WGL_NV_DX_interop`) that WPF shows as an
  image. If the driver cannot share, the picture is copied through the memory (`BitmapSurface`).
- All side panels can now be collapsed to the edge of the window.
- Only the `SharpGL` package is needed, `SharpGL.WinForms` and `SharpGL.SceneGraph` are gone.

The surface was chosen after a test, processor load in % of one core on a GeForce RTX 3060 Ti:

| Picture | Frames/s | Hosted window | Shared surface | Copy |
|---|---|---|---|---|
| 1900 x 900 | 16 | 9.7 | 11.9 | 17.8 |
| 3800 x 1700 | 16 | 10.0 | 13.4 | 37.5 |
| 3800 x 1700 | 60 | 15.9 | 21.2 | 86.6 |

A hosted window is slightly faster, but it covers the menus and panes of WPF that overlap it. Not tried yet: a real
receiver, graphics cards of other makers, Remote Desktop.

## Stage 8: clean-up (done)

- `UseWindowsForms` is gone from the project, and no Windows Forms assembly is loaded. The code that styled the old
  controls and hosted them in WPF is deleted, with the images that only they used and `Vendor/FlagEditor`.
- `Theme` stays, reduced to the colors with a meaning of their own, such as the band tints. All other colors come
  from UILibrary. In the System mode it reads the color mode of Windows from the registry.
- `ScreenInfo` replaces `Screen` and `Cursor.Position`. WPF knows only the size of the primary screen.
- Message boxes and file dialogs are those of the system, called through WPF.
- The project file imports `System.Drawing` everywhere, `System.Windows` only where a file asks for it, because the
  two have many names in common.
- The `NAudio` package brings `NAudio.WinForms` with it. It is excluded in the project file and in the installer.

## How a panel was converted

1. Write a class derived from `WpfPanel` with the same name and the same public methods, so that its callers do
   not change. The code in `FormClosing` moves to `OnClosing`.
2. Keep the pane id, the class name, so that saved layouts stay valid.
3. Check both themes, closing and opening, floating, several widths, and the saved column widths and splitters.

A floating pane is still a logical child of the main window. `PanelPane` is a focus scope for this reason, without
it an unhandled WPF command goes back and forth between the two windows until the stack overflows.

## To decide

- **Wine.** Windows Forms works under Wine better than WPF does. Stage 1 has not been tried under Wine. Test it
  before the next release, users on Linux may have to stay on the last Windows Forms version.
- **Source of UILibrary.** It is GPL-3.0-or-later, so everybody who receives the dll must be able to get the
  source of the same version. The commit is in `Vendor/UILibrary/README.md`, its repository has to be
  accessible to them.