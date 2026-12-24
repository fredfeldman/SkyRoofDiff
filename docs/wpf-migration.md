# Migration to WPF

SkyRoof is being moved from Windows Forms to WPF with the controls and themes of
[UILibrary](https://github.com/fredfeldman/UILibrary). The work is done in stages. The app builds, runs and
can be released after every stage.

## Stage 1: main window (done)

- `Forms/MainWindow.xaml` replaces `MainForm`: title bar, menus, docking and status bar are WPF.
- `UiDockHost` replaces DockPanelSuite. The 13 side panels are dock panes, the waterfall is the center.
- The toolbar, the 14 panels and all dialogs are still Windows Forms. The toolbar and the panels are shown
  through `WinFormsHost`.
- The layout is saved in `Ui.DockLayout`. The old `Ui.DockingLayoutString` is read once, to open the same
  panels, and is left in the file for the older versions.

Known limits until the panels are WPF:

- Windows Forms content is always drawn on top of WPF content, so a pane cannot be collapsed to the edge of
  the window (`PanelPane.CanCollapse`).
- The waterfall can be hidden but not floated, because the center of `UiDockHost` is not a pane.
- A panel that creates windows or shows `WaitBox` in its constructor processes messages. `PanelSlot` is
  protected against being entered twice for this reason, new code must be too.

## How a panel is converted

1. Write a WPF `UserControl` with the same name and the same public methods, so that its callers do not change.
2. Let `PanelSlot` accept WPF content as well as a `DockedPanel`. This is needed only once, for the first panel.
   The code in `FormClosing` moves to a close method called by the slot.
3. Keep the pane id, the class name, so that saved layouts stay valid.
4. Set `CanCollapse = true` for the pane when all panels on that side are WPF.
5. Check both themes, closing and opening, floating, and the saved column widths and splitters.

## Later stages

The order goes from simple to complex, and each stage removes one kind of Windows Forms dependency.

| Stage | What | Notes |
|---|---|---|
| 2 | Panels with lists and text: Group, Transmitters, Passes, Satellite Details, Auto Selection, Recorder, QSO Entry | Replaces the owner-drawn virtual list views with templates, and the read-only property grid |
| 3 | Toolbar widgets: satellite selector, photo, frequency, gain, rotator, clock | `FrequencyWidget` also holds CAT and Doppler logic, move that out first |
| 4 | Drawn panels: Timeline, Sky View, QSO Scheduler, FT4 Console | GDI+ painting becomes `OnRender` or `WriteableBitmap` |
| 5 | Telemetry | The largest panel, about 3200 lines. Separate the decoding sessions from the display first |
| 6 | Dialogs | Settings and SDR Devices depend on `PropertyGrid` with type converters and editors, WPF has no equivalent. Either keep that one control hosted or write settings pages |
| 7 | OpenGL: waterfall and Earth View | SharpGL needs a window of its own. Either keep it hosted or render to a shared surface, to be decided after a performance test |
| 8 | Clean-up | Remove `UseWindowsForms`, `UiStyle`, `UiPainters`, `UiToolStripRenderer`, `Theme` and the hosting classes |

## To decide

- **Wine.** Windows Forms works under Wine better than WPF does. Stage 1 has not been tried under Wine. Test it
  before the next release, users on Linux may have to stay on the last Windows Forms version.
- **Source of UILibrary.** It is GPL-3.0-or-later, so everybody who receives the dll must be able to get the
  source of the same version. The commit is in `Vendor/UILibrary/README.md`, its repository has to be
  accessible to them.