# Widgets for v0.9.4

Five items from Sam's Nov 29, 2026 batch (three screenshots: Dynaland previews, RSS news, System usage). Baseline is commit `b972e8c2`, with the earlier v0.9.4 work already in the tree (8x3 fixes, folders, Settings revamp, batch 2, widget fixes, lyrics fix, i-line cleanup). Nothing is committed or pushed. No dotnet build was possible on this Linux machine, so Sam's VS 2026 F5 is the first real test for every item below. Nothing here claims the code builds clean or is verified.

## Apply order

1. `machitan-8x3-fixes-v0.9.3.zip`
2. `machitan-start-folders-v0.9.3-fix1.zip` (the first folders zip is superseded, do not apply it)
3. `machitan-settings-revamp-v0.9.3.zip`
4. `machitan-widgets-batch2-v0.9.3.zip`
5. `machitan-widgets-batch2-v0.9.3-fix1.zip`
6. `machitan-widget-fixes-v0.9.3.zip` (this one carries the lyrics fix too, so do not apply `machitan-lyrics-lastwave-v0.9.3.zip` after it)
7. `machitan-widget-fixes-v0.9.3-fix1.zip`
8. `machitan-i1-cleanup-v0.9.4.zip`
9. `machitan-widgets-v0.9.4.zip` (this zip)

Each zip holds full files, so a later zip supersedes the same files in earlier ones. Do not re-apply an older file after a newer zip.

## 1. To-do list widget (v094-1)

Sam asked for it; his ranking had it as nice-to-have, now it is wanted. Kept simple: no drag reorder, no due dates.

What changed: a new kind `TodoList` (`Shell/WidgetStore.cs`, appended to `WidgetKinds.Known`, last in the Add menu) and the wiring in `Widgets/WidgetViews.cs` (glyph 0xE9D5 CheckList, cases in `Create`, `NameOf` and `GlyphOf`). `Widgets/TodoListWidget.cs` (new) follows the batch 2 pattern: the tasks live in the widget's Data (key "Tasks", one per line, "[x] " done, "[ ] " not done), so they survive a restart. An add row on top (a box and an Add button; Enter adds), each task a row with a tick box and an X. Done tasks are struck through. An empty list says "No tasks yet. Add one above." The box keeps the keyboard after adding, and gets it when the widget is added (the note widget's `FocusFirst` pattern). 5 new strings (en + id). `README.md` lists it; `STATUS.md` and `CHANGELOG.md` have the entries.

F5 checks:
1. Build, 0 warnings expected.
2. Add a To-do list: it says no tasks yet, with a box and an Add button.
3. Type a task, Enter: it appears; type another and click Add: it appears too.
4. Tick a task: it is struck through; untick it: the line comes back.
5. Click a task's X: it goes away. Close and reopen Machitan: the tasks are still there.
6. Add it from the sidebar's Add menu (last in the list) and drag it to the desktop and back.

## 2. Dynaland card previews, redrawn (v094-2)

What was wrong: three things. The shapes were small and dark (a #3A3A3A fill on a dark card, so they barely read). The pill floated: Position showed it 8 DIP below the top edge (or above the bottom edge), so it read as a floating pill, not a notch hanging from the edge; the Shape and Notch shape cards had no screen outline at all, so "hangs from the edge" had no edge to hang from. And the shapes were off: the notch's bottom corners used radius 10 on a 26 DIP pill (half would be 13), and the trapezoid was a sharp-cornered polygon (the real one has rounded bottom corners, radius 16 DIP).

What changed (`SettingsUi/SettingsWindow.xaml.cs`, `PreviewArt` only; the cards stay 148 DIP wide, in centred rows): the Dynaland shapes are drawn in a bright grey now (light on the dark card, dark on the light one) and bigger (pill 84x20, notch 88x28, default notch 88x32). Position: the pill hangs from the top edge (Top and Opposite the bar) or sits on the bottom edge (Bottom), with its edge-side corners square and the free corners rounded; Opposite the bar also shows the bar as a strip on the bottom edge. Shape: the notch hangs from the top edge, the island floats below it, both inside a screen outline now. Notch shape: the default notch hangs from the top edge, and the trapezoid is a path now (wider at the top, slanted sides, rounded bottom corners), not a polygon.

F5 checks:
1. Build, 0 warnings expected.
2. Settings > Dynaland > Appearance: the three Position cards show the pill at the top (Opposite the bar, with a strip at the bottom) or at the bottom, big enough to read on the dark card.
3. The Shape cards: the notch hangs from the top edge of its frame, the island floats below it.
4. The Notch shape cards: the trapezoid is wider at the top, with slanted sides and rounded bottom corners (not sharp, not caved in).
5. Pick each card: the selection still follows (accent border), and the real Dynaland follows the pick.

## 3. RSS news: refresh in the header, and the WinPoin pictures (v094-3)

### The refresh button

It sat in its own row below the card header because the header is built by the card (`MakeCard`), not by the widget: the widget's own refresh row could only ever sit under it. The fix is a header-action hook: `WidgetView` gains `HeaderAction()` (null when a widget has none), and both hosts (`SidebarWindow.MakeCard` and `DesktopWidgetWindow`) put it in a new header column before the "..." button; without one the header is as before. `RssNewsWidget` returns its refresh button there now (the same glyph and name, made fresh each time the host asks for it), and its own panel lost the refresh row, so it is the headlines and the add row only. No new strings.

### The pictures question: yes, it is normal for WinPoin

Sam asked: is it normal that no images show even after "Show images" is turned on? Yes, for WinPoin it is normal. The feed (https://winpoin.com/feed/, fetched live Nov 29, 2026) has 10 items and carries no picture in any form: no `media:thumbnail`, no `media:content`, no `enclosure`, no picture in the item text, and no `content:encoded` at all. Its descriptions are plain text excerpts; the only picture in the whole feed is the channel logo (150x150). The widget is not at fault: it reads every picture form a feed can carry (`media:thumbnail`, `media:content`, an image `enclosure`, an Atom image link), and toggling "Show images" does re-show the headlines already fetched (`ApplyOptions` calls `Show()`), so there was nothing to fix in the parser and no parser change was made. Getting WinPoin pictures would mean fetching each article page for its picture: a bigger follow-up, not built. (A parser fallback that reads the first picture out of a feed item's text would not help WinPoin either: its text has no picture in it.)

F5 checks:
1. Build, 0 warnings expected.
2. Add an RSS news widget: the refresh button sits in the card header, before the "..." button, not in a row of its own below it. The same on the desktop.
3. Click it: the feeds fetch again now.
4. With "Show images" on, a feed that carries pictures shows thumbnails; WinPoin still shows none (its feed has none to show).

## 4. System usage: bars that fill the row, and no dash (v094-4)

Root cause, found in the code and measured on Sam's screenshot: the bars were still dots because the `ProgressBar`'s track takes its width from the control's own `Width`, which the widget never set, so it stayed at its smallest size however wide its column was. The WinUI 3 `ProgressBar` template binds its track Rectangle's width to the control's `Width` property (`Width="{TemplateBinding Width}"`, microsoft-ui-xaml, commit `589ced4`). The earlier fix (8 DIP tall, visible track) changed the height and the colours, never the width, so the dot stayed. Measured on the screenshot: the whole bar, track and fill, is about 4 px wide, while the column has room (the value text starts well to its right).

What changed (`Widgets/SystemUsageWidget.cs`): each row is its label and its numbers on one line, with its bar below them, running the full width of the row. The bars are drawn, not a `ProgressBar`: a track Border that fills its row and a fill Border whose width is set from the track's measured width (re-set when the track is resized, so a sidebar drag or full screen keeps them right; only set when it changes, so a refresh does not lay the row out again). The dash is gone: "24% 2,4/2,4 GHz" (same for memory and disk). No new strings.

F5 checks:
1. Build, 0 warnings expected.
2. Add a System usage widget: three bars, each running the full width of its row, with percents close to Task Manager's.
3. Each row shows its numbers after the percent with no dash: CPU in GHz, memory in GB, disk in GB.
4. Drag the sidebar wider (or go full screen): the bars grow with the card.
5. Customize: pick another drive: the Disk row's numbers follow it.

## 5. Focus timer: the chime plays, and it can be a sound you pick (v094-5)

Root cause: the chime was played through the app's own address (`ms-appx:///Assets/chime.wav`), which an unpackaged app does not resolve, and the failure was never reported: `MediaSource.CreateFromUri` does not throw for it, and the MediaPlayer's failure arrives on its `MediaFailed` event, which nothing listened to. Two suspects are ruled out: the file itself is fine (`Assets/chime.wav` is Content in the project, copied next to the exe on build), and the phase event path is fine (the ViewModel's `PhaseEnded`, the widget's subscription, the sound switch on by default).

What changed (`Widgets/FocusTimerWidget.cs`): the chime is now played from the file next to the exe (`Assets/chime.wav` under the exe's folder), with the app's address only as a fallback. A failure is written to diagnostics.log (fixed strings only, no file names) instead of failing silently: `MediaFailed` is listened to once when the player is made, and the catch logs a fixed string (no exception details, since they could carry the picked file's path). Customize gains a sound row: "Choose a sound file" (a file picker for audio files, owned by the widget's window, as the gallery's picker is), a line saying "Bundled chime" or "Custom sound", and "Use bundled chime" to go back. The picked file is kept in the widget's Data (key "SoundFile"); a picked file that is gone falls back to the bundled chime. 4 new strings (en + id). No new packages, no new `DllImport`.

F5 checks:
1. Build, 0 warnings expected.
2. Add a Focus timer, start it, set the work length to 1 minute and wait: when the phase ends, the chime plays and it switches to Break.
3. Customize: turn "Play a sound when a phase ends" off, run a 1-minute phase out: no chime.
4. Customize: "Choose a sound file", pick an audio file: the line says "Custom sound". Run a 1-minute phase out: the picked sound plays.
5. "Use bundled chime": the line says "Bundled chime" again, and the next phase end plays the bundled chime.
6. If it is still silent: check diagnostics.log for "Focus timer: the phase chime did not play." and say so.

## Strings

9 new strings, in all three files, all three at 803 entries (was 794): To-do list 5 (`WgTodo`, `WgTodoAdd`, `WgTodoHint`, `WgTodoNone`, `WgTodoRemove`), Focus timer sound 4 (`WgFocusBundledSound`, `WgFocusChooseSound`, `WgFocusCustomSound`, `WgFocusUseBundled`). Resx entries in ordinal order, both resx parse as XML, Designer properties in case-insensitive order (apart from the pre-existing `SetAppearance`/`SetAppNames` slip, left untouched). BOMs kept.

## CHANGELOG and STATUS

`CHANGELOG.md` opens a new "0.9.4 (in progress)" section. The post-ship Nov 27-28 bullets (8x3 fixes, folders, Settings revamp, batch 2, widget fixes, lyrics fix) are moved out of the 0.9.3 section under 0.9.4, verbatim, and the shipped 0.9.3 content stays where it was; this batch's bullets are added under 0.9.4. `STATUS.md` gains a "## v0.9.4" section with the five entries v094-1 to v094-5, each with its own F5 checks. Left alone: `STATUS.md`'s versions table and "Numbering" paragraph still say 0.9.3 is "Next" and "this is v0.9.2" (stale from before this batch, out of scope here).

## Files in this zip

- `Shell/WidgetStore.cs`
- `Widgets/WidgetViews.cs`
- `Widgets/TodoListWidget.cs` (new)
- `Widgets/SystemUsageWidget.cs`
- `Widgets/RssNewsWidget.cs`
- `Widgets/SidebarWindow.cs`
- `Widgets/DesktopWidgetWindow.cs`
- `Widgets/FocusTimerWidget.cs`
- `SettingsUi/SettingsWindow.xaml.cs`
- `Translations/Strings.resx`
- `Translations/Strings.id.resx`
- `Translations/Strings.Designer.cs`
- `STATUS.md`
- `CHANGELOG.md`
- `README.md`
- `widgets-v0.9.4.md` (this report)

## What was NOT verified

No dotnet build is possible on this Linux machine. Sam's VS 2026 F5 is the first real test for every item here. In particular, unproven until it runs: the To-do list's tick-box and X wiring (copied from the note and RSS patterns, but never run); the trapezoid preview's bottom corners (the arc sweep direction must round them outward, not cave them in) and the bright grey on both themes; the RSS header action in both hosts (including that clicking it does not start a card drag); the System usage fill width on first layout and on resize (it reads the track's measured width, so a layout pass must have run); the Focus chime actually sounding from the file next to the exe, and the sound picker on both hosts; and the exact look of the redrawn previews against the real Dynaland shapes. The WinPoin feed finding was verified live (fetched Nov 29, 2026, 10 items, no picture elements at all).
