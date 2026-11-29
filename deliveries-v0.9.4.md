# Deliveries for v0.9.4

One file for all nine v0.9.4 delivery reports. The separate reports are deleted; this file keeps what matters from each: what changed, which zip carries it, and the F5 checks. Baseline for all of them is commit `b972e8c2`. Nothing is committed or pushed. No dotnet build was possible on this Linux machine, so Sam's VS 2026 F5 is the first real test for every item below. Nothing here claims the code builds clean or is verified.

## Version note

0.9.3 shipped Nov 27, 2026 (GitHub release Machitan Beta v0.9.3, tag v0.9.3, from commit 10c3af27, with the x64 and ARM64 Full and Trimmed installers). The work in this file was delivered Nov 27-28, after that release, so it is 0.9.4 work. The zip filenames still say v0.9.3 because they were named before the ship; the files themselves are unchanged. The CHANGELOG bullets inside the zips sit under the 0.9.3 section; they belong under 0.9.4, and the next delivery will open that section.

## Apply order

1. `machitan-8x3-fixes-v0.9.3.zip`
2. `machitan-start-folders-v0.9.3-fix1.zip` (the first folders zip is superseded, do not apply it)
3. `machitan-settings-revamp-v0.9.3.zip`
4. `machitan-widgets-batch2-v0.9.3.zip`
5. `machitan-widgets-batch2-v0.9.3-fix1.zip`
6. `machitan-widget-fixes-v0.9.3.zip` (this one carries the lyrics fix too, so do not apply `machitan-lyrics-lastwave-v0.9.3.zip` after it)
7. `machitan-widget-fixes-v0.9.3-fix1.zip`

Each zip holds full files, so a later zip supersedes the same files in earlier ones. Do not re-apply an older file after a newer zip. Two single files were delivered along the way and are already folded into the zips above: `StartMenuWindow-v0.9.3-fix1.xaml` (the WMC0011 fix, rename back to `StartMenuWindow.xaml`) and `StartMenuWindow-v0.9.3-fix2.xaml.cs` (the letter-jump fix, rename back to `StartMenuWindow.xaml.cs`). They are only needed if you apply the work piecemeal.

## 1. 8x3 review fixes: `machitan-8x3-fixes-v0.9.3.zip`

The Nov 27, 2026 8x3 review had 13 findings. Verified against the tree first: 12 confirmed, 1 stale (F2-1). Result: 11 fixed, 1 partial (A2-1), 1 scoped (E2-1).

| Finding | Status | What changed |
|---|---|---|
| G2-1 | Fixed | AdminKeys task XML uses a GUID filename under `%LOCALAPPDATA%\Machitan` instead of the predictable `%TEMP%\Machitan\adminkeys-task.xml`. Elevated schtasks call and finally-delete unchanged. `Shell/AdminKeys.cs`. |
| G2-2 | Fixed | Toast image download is https only. `http://` returns null with no network request. The 8 MB cap was already there and is untouched. `Shell/NotificationPictures.cs`. |
| H2-1 | Fixed | Remote toast pictures are gated behind a new setting `AllowRemoteNotificationPictures`, default off. New Privacy row in Settings > Privacy with en + id strings. Local, file, ms-appx and ms-appdata pictures are unaffected. |
| H3-1 | Fixed | `%USERPROFILE%` in log lines is redacted to `~` at the AdminKeys task-made line and the Start-picture preview warning. The BarWindow half of the report did not hold: no path-in-log warning exists in that file. |
| A2-1 | Partial | Start's right column is now two `ListView`s (`AppsList`, `FilesList`) instead of a `ScrollViewer` with three `StackPanel`s. Containers virtualize, so only on-screen rows stay in the visual tree. This is NOT the full DataTemplate conversion: rows are still the same row `UIElement`s as items, so row objects are still made up front and only layout and render cost is saved. A full ItemsSource + DataTemplate conversion is a follow-up for the Windows side. |
| A3-1 | Fixed | One shared `CalendarDayNames` helper serves the Clock widget and the Win+N calendar. No more `LayoutUpdated` hook: it waits on `Loaded` (one-shot) and `SizeChanged`, same 30-attempt bound, same shrink-by-1-until-fits-or-10pt loop. |
| B3-1 | Fixed | `FileSearch.Find` has an `out bool timedOut` overload; only the 3-second limit sets it (cancel and the max-results cap do not). The old signature stays as a wrapper, so the other caller is untouched. Start shows a footer note when results are partial. New string `SearchFilesTimedOut` (en + id). |
| C2-1 | Fixed | A zero-match app search now shows a "Search files for ..." button that runs the same words as a `files:` search. Not shown in `apps:` mode or when there are no apps at all. New string `SearchTryFiles` (en + id). |
| D3-1 | Fixed | Theme styles replace raw sizes where a matching standard value exists: user name 18 to `SubtitleTextBlockStyle` (20, closest standard), headers and Settings title 12 to `CaptionTextBlockStyle` (exact), Power button corner 8 to `OverlayCornerRadius` (exact). Left as-is: user button corner 10 (no standard 10) and the FontIcon sizes 16 and 14 (glyphs, no text style applies). |
| E2-1 | Scoped | CommunityToolkit.Mvvm 8.4.2 added (latest stable, verified on NuGet; resolves for net10.0-windows). `ViewModels/README.md` documents the pattern. No page was extracted: the sidebar builds its UI in code, so a ViewModel would have nothing to bind to, and the state already lives in `WidgetStore`, which is the model. The first real ViewModel is the Focus timer widget from Widgets batch 2. |
| E3-1 | Fixed | `TestLine` (WindowsFlyouts) and `NoteUnpaired` (DynalandWindow) are gone, with their callers and helpers-only code. The day-name duplication is gone too: the flyout now uses the shared `CalendarDayNames` helper. Grep returns zero matches for all removed symbols. |
| F2-1 | Fixed (was stale) | The hardcoded English in XAML was dead defaults: the code already overwrites every one from resx at runtime, so no user-visible bug existed. The literals were removed where the overwrite was verified (Start placeholder and headers, Settings title, the bar menu items). The app name and window titles stay. |
| F3-1 | Fixed | `AutomationProperties.AutomationId` added to the interactive XAML controls in Start and Settings (user and power buttons, search input, both lists, files-search action, Settings nav). The bar menu is built in code, so it has no XAML controls left to tag. |

Keep list, intact: Guardian restore, non-fatal logging, the stores' read-only protection, NotificationService keeping no history, UpdateService SHA-256 verification, and privacy-safe lyrics logging. No new NuGet package except CommunityToolkit.Mvvm 8.4.2 (approved 2026-11-27). No `SHGetFileInfo`. No settings.json wipe.

### Fix 1: WMC0011, Window.Resources (2026-11-27, after Sam's build)

Sam's build reported WMC0011: Unknown member 'Resources' on element 'Window', StartMenuWindow.xaml line 12. Cause: in WinUI 3, Window is not a FrameworkElement and has no Resources property. The fix moves the same brushes and the PlainRowContainer style into `<Grid.Resources>` on the root grid; lookups walk up from the ListView rows, so they resolve the same way. Delivered as `StartMenuWindow-v0.9.3-fix1.xaml` (rename back to StartMenuWindow.xaml). No other file in the patch used Window.Resources.

### F5 checks

1. Clean build, 0 warnings (the new package restores on build).
2. Toggle "Shortcuts in apps running as administrator": no `adminkeys-task.xml` in `%TEMP%`; the task is still made.
3. Settings > Privacy: the remote-pictures row is off by default; turn it on, restart Machitan, confirm it stays on.
4. Dynaland notifications with remote pictures: off means no web fetch; on means pictures load.
5. Start on a 100+ app machine: smooth scrolling, Live Visual Tree shows only visible rows.
6. `files:` search on a slow or large folder: the "Search stopped early" note appears when it stops early.
7. Zero-match app search: the "Search files for ..." button appears and runs the `files:` search.
8. Letter jump, Most used fold and unfold, drag from All apps into Pinned, the "..." menu, the uninstall question: all still work inside the new ListView rows.
9. Clock widget and Win+N calendar: day names on one line (the new trigger is reasoned, not runtime-proven).
10. Text scaling under Ease of Access; Accessibility Insights confirms the new AutomationIds.
11. Switch language to Indonesian: the two new strings show translated; bar menu, Start headers and buttons, Settings title all in Indonesian.
12. Sidebar still opens, shows its cards, and reorder works (E2-1 changed nothing at runtime, but confirm).

## 2. Start app folders + calendar midnight fix: `machitan-start-folders-v0.9.3-fix1.zip`

This zip supersedes the first folders zip (`machitan-start-folders-v0.9.3.zip`). That one had a single shared folder model: putting an app in a folder hid it from the flat All apps list. Sam corrected that: the two sets are separate. Do not apply the first zip; this one replaces it outright.

### The model: two separate sets

- **Pinned folders** (`start-folders.json`, `Shell/StartFolderStore.cs`): folders of pinned apps. A folder is a tile in Pinned (its first four apps as small icons) at the end of its category; a click opens it in the pinned box (back button, name, its apps as tiles). An app in a Pinned folder still shows in All apps, flat, as if nothing happened.
- **All apps folders** (`all-apps-folders.json`, new `Shell/AllAppsFolderStore.cs`): folders of apps in All apps only. A folder is a row under its name's letter (folder glyph, name, how many apps, a chevron); a click opens it in place, its apps listed under it. An app in an All apps folder is hidden from the flat A-Z list but is still pinned where it was, still in Most used, and still found by search.
- The two are not linked: an app can sit in one Pinned folder and one All apps folder at once, or in neither, or in either one. Each set keeps its own single-membership rule (adding an app to a folder moves it out of any other folder in the same set).
- Both stores share the pins' safety rule: an unreadable file is never overwritten, saving stops for the run, a timestamped `.unreadable-` copy is kept. Both log counts only, never folder names or app paths.

### Making and managing them

- **Pinned:** drag a pinned app onto another pin, or "..." next to a pin, then "Add to folder", then "New folder" or a folder already there. A new folder opens at once with its name ready to rename. Dragging a pin onto a folder tile adds it to that folder.
- **All apps:** "..." next to an app (in All apps or Most used), then "Add to folder", then "New folder" or a folder already there. A new folder opens in place with its name ready to rename; a search is cleared first so its row is on screen. Adding an app to an All apps folder does not unpin it and does not touch Pinned.
- **Taking apps out.** "..." on a member offers "Remove from folder" instead of "Pin to Start": out of a Pinned folder the app goes back to Pinned at the end of the folder's category; out of an All apps folder it is back in the flat list by itself. Dragging a pin into a Pinned slot also takes it out of its Pinned folder.
- **Removing a folder.** Its "..." menu, in Pinned or in All apps: its apps go back where they were (Pinned at the end of the folder's category, or the flat All apps list) and the folder goes. A folder with no apps left is gone at once.
- **Rename.** Pinned folders rename in the open folder's header; All apps folders rename in place in their row (Enter or clicking away keeps it, Escape keeps the old one, an empty name keeps the old one).
- **Categories.** A Pinned folder belongs to one pinned category. Removing that category moves its folders to the first category left. A hand-edited file with a gone category is fixed the same way when Start opens. All apps folders have no category.

### Left out on purpose

- All apps folders are made and managed from the "..." menu only: dragging an app row onto another app row, or onto a folder row, does not make or fill one yet.
- An All apps folder row does not show in search results; its member apps do. A Pinned folder tile does show in search, as before.
- Folder tiles are not draggable yet. The bar's search results still offer "Pin to Start" on a folder member: pinning one there puts it in Pinned as well as its folder. Start's own menus do not offer that.
- Expanding a folder in All apps rebuilds that list's rows, so the list may shift a little. The Win+N calendar left open across midnight stays on the old day until it is closed and opened again (it is rebuilt on every open; only the widget is long-lived).

### Calendar widget at midnight

Cause: the widget's 1-second timer does run at midnight, and `OnNewDay` did call `SetDisplayDate` for the new day. But `CalendarView` marks today when it builds a month, and moving the display date inside the same month does not rebuild it, so the old day stayed highlighted. The clock's own date text did roll over; only the month's highlighted day was stuck. Fix (`Widgets/ClockWidgets.cs`): on a new day the widget builds a fresh `CalendarView` (same settings, same day-name fitting, display date set to today) and swaps it into the card. A fresh control always marks the right day.

### Letter jump (delivered earlier as fix2, now in the CHANGELOG too)

`JumpToLetter` called the one-argument `ScrollIntoView`, whose default alignment brings the letter header on screen at the bottom edge, leaving its apps below the edge. It now passes `ScrollIntoViewAlignment.Leading`, so the heading lands at the top.

### F5 checks

1. Clean build, 0 warnings (one new file, one new store, no new strings).
2. Drag a pinned app onto another pin: a folder is made with both, opens at once, name ready to rename. Type a name, Enter: the tile shows it. Check the app still shows in All apps, flat.
3. Right-click an app in All apps, "Add to folder", "New folder": a one-app folder opens in place, ready to rename. Check the app is still pinned where it was.
4. Add a second app to that All apps folder from its menu: it leaves the flat list and shows under the folder row; click the row again to close it.
5. Put the same app in a Pinned folder too: it sits in both at once, and still shows in All apps flat unless it is also in an All apps folder.
6. "..." on a member app: "Remove from folder" is there instead of "Pin to Start". Remove it from the All apps folder: it is back in the flat list. Remove it from the Pinned folder: it is back in Pinned at the end of the folder's category.
7. Right-click a folder row, "Remove folder": its apps are back in the flat list, the folder is gone. Right-click a folder tile, "Remove folder": its apps are back in Pinned, the folder is gone.
8. Remove the last app from a folder: the folder is gone at once.
9. Switch language to Indonesian: "Add to folder", "New folder", "Remove folder", "Remove from folder", the "N apps" count and the rename box all show translated.
10. Leave the clock and calendar widget up past midnight: the new day is highlighted and the month is right. (To test without waiting: change the clock past midnight, or restart after the date changes.)
11. Letter jump: jump to "P": the P heading is at the top with its apps under it, no scrolling needed.
12. Close and reopen Start while a folder is open: Start opens on the main view, not the folder. Check `%AppData%\Machitan` has both `start-folders.json` and `all-apps-folders.json` after making one of each.

## 3. Settings revamp: `machitan-settings-revamp-v0.9.3.zip`

The approved revamp from the Settings Designer, applied to the real build, plus language switching that takes effect at once. Baseline is the repo at `b972e8c2`, with the 8x3 fixes, the letter-jump fix, the calendar fix and the folders split already in the tree.

### Compact is gone from the Mode dropdown

The Mode row on Settings > Taskbar is now a card picker with three cards: Segmented, Joined, Classic. Compact is not offered. The note "Compact is not built yet; it shows as Segmented." is removed. `TaskbarMode.Compact` stays in the enum. A saved Compact is mapped to Segmented in `ShellSettings.Normalize()`. The bar's own code still maps Compact to Segmented as before, unchanged.

### Accent colour is Automatic or Custom

The Accent colour row on Settings > General is now a dropdown with two options plus a colour picker below it. Automatic means Windows' current accent colour. Custom means a colour the user picks. The picker is the WinUI `ColorPicker` (box spectrum, no alpha, hex input on). The picked colour is stored in a new setting, `AccentCustomColor` (a `#RRGGBB` string), saved in settings.json by `SettingsStore` and validated in `Normalize()` (anything that is not 7 characters starting with `#` plus hex digits is dropped). While Custom is picked with no valid colour stored, the accent falls back to Windows' accent. The picker saves through the same 250 ms debounce the sliders use, and a slider still settling is applied first so its change is not lost. The picker is only visible while Custom is picked.

Migration: the old `AccentSource` values are gone. The enum is now `Automatic = 0` and `Custom = 2`. Value 1 is deliberately unused (it was WindowsAccent, which now means Automatic). A saved "From the wallpaper" or "Windows' accent colour" fails the text read and falls back to Automatic. A saved numeric 0 also becomes Automatic, and a saved numeric 1 is unknown and falls back to Automatic. No special-case migration code was needed. The wallpaper accent path is removed from `AccentService` entirely: no watcher, no wallpaper sampling, no "from wallpaper" origin. Automatic reads Windows' accent (`UISettings.GetColorValue`) and follows Windows' accent changes, as before. The wallpaper sampler itself still exists for Dynaland's track colour, untouched. `WallpaperWatcher` stays because `DuoRingWindow` uses it.

### Every automatic option is now called "Automatic"

Language: "Windows' language" is now "Automatic". Theme: "System" is now "Automatic". Weather place: "Windows' location" is now "Automatic". Ring transparency: "Auto" is now "Automatic". Nine new strings were added (see below). Three old option strings are kept in resx but unused in code, as a record of the old options: `SetModeCompact`, `SetAccentFromWallpaper`, `SetAccentFromWindows`. Both resx files and the Designer now have 733 entries each (was 724).

Nine new strings (English / Indonesian): `SetAccentAutomatic` ("Automatic" / "Otomatis"), `SetAccentCustom` ("Custom" / "Kustom"), `SetAccentCustomColor` ("Custom colour" / "Warna kustom"), `SetAccentNote` ("Automatic is the accent colour Windows is using now. Custom is a colour you pick." / "Otomatis adalah warna aksen yang dipakai Windows sekarang. Kustom adalah warna yang Anda pilih."), `SetAppearance` ("Appearance" / "Tampilan"), `SetLeavesThisPc` ("What leaves this PC" / "Yang keluar dari PC ini"), `SetSelected` ("Selected" / "Dipilih"), `SetStaysOnThisPc` ("What stays on this PC" / "Yang tetap di PC ini"), `SetWhatItShows` ("What it shows" / "Yang ditampilkan").

### Copy trimmed, options regrouped

Descriptions are plain factual sentences, one fact per sentence. General: the Language row sits alone in its own card, with no restart note. Below it, an Appearance section holds Theme, Accent colour, Acrylic, Opacity and "Reduced motion" (renamed from "Turn off animations"; its note is removed). Then the Startup section, unchanged. Taskbar: the Mode card picker, the Split note ("Pinned apps on top, open apps below. An open pinned app shows in both."), the Peek note and the Search note come from the new strings. The Tray label is now "Tray in the taskbar" (was "Tray on the bar"). Indicators: the two Corner rows are card pickers. Location and Transparency use the renamed "Automatic". Notes trimmed: the ring transparency note, the manual transparency note, the sidebar height/edge/width/show notes. Sidebar: the sidebar toggle note is removed. Dynaland: the enable toggle sits alone in its own card. An Appearance section holds Position, Shape, Notch shape (notch only), Transparency, Width and Size. A What it shows section holds the six toggles: camera and mic dots, volume and brightness, new notifications, charger, copy and cut, synced lyrics. Privacy: a What leaves this PC section holds Weather, Synced lyrics, "Fetch notification pictures from the web" and Updates. A What stays on this PC section holds the status ring, the shelf, widgets, the diagnostics log and the Open folder button.

### Card pickers with drawn previews

Theme, taskbar Mode, both Indicators corners, and Dynaland Position, Shape and Notch shape are now card pickers instead of dropdowns. Each card is 148 DIP wide with a drawn preview 128 by 66 above its label, in a centred row below the row label. Clicking a card picks it; Space and Enter work too, since the cards are Buttons. The selected card gets an accent border and an accent-tinted background, and its item status reads "Selected" (or "Dipilih") for screen readers. The selection repaints when settings change and when the accent colour changes. The previews are drawn with XAML shapes, theme-aware (dark and light neutrals): Theme (a dark rect, a light rect, a half dark half light rect), Mode (three pills, one pill, a full-width bar), Corner (a square outline with an accent dot in the picked corner), Dynaland Position (a frame with a pill at the top or bottom; Opposite the bar also shows a bar strip at the bottom), Dynaland Shape (a notch hanging from the top edge, or a floating island pill), Notch shape (the default notch, or a trapezoid, wider at the top edge). The cards are plain Buttons with manual single-select state, not a RadioButton retemplate, to avoid unverifiable template work without a build. The Notch shape row keeps its "notch only" enable rule: when the shape is Island, its cards dim and stop responding, through the existing `EnabledWhen` helper.

### Language takes effect at once

The Language row no longer says it takes effect on restart. The note is gone. `Core/Languages.cs` gained `ApplyLive(code)`, which sets the culture and raises a new static `Languages.Changed` event. `Apply("")` now resets to the culture the process started with (captured on first call), instead of returning early. `ShellHost` keeps the applied language in `_appliedLanguage` and calls `ApplyLive` from a `Settings.Changed` handler only when the Language setting actually changed. The Settings window subscribes to `Languages.Changed` and rebuilds itself in place: the title, the sidebar labels, the search box and the current page are all re-read from the string table, and the current page stays selected. It unsubscribes when the window closes.

Coverage, stated plainly: Settings window fully live. Bar right-click menu live (it is filled when it opens). Start live on next open. Dynaland NOT live: its pages are built once in the constructor and its pill text refreshes only when its state changes, so it keeps the old language until Machitan restarts. Sidebar and desktop widgets NOT live: their headers and existing widget cards keep the old language until restart. Widget card menus are built when opened, so those follow.

### F5 checks

1. Build clean, 0 warnings. (This is the first real test. The files were checked statically only.)
2. Settings > Taskbar > Mode shows three cards (Segmented, Joined, Classic). No Compact. Pick each one; the bar changes at once.
3. Settings > General > Accent colour shows Automatic and Custom. Automatic follows Windows' accent. Pick Custom: the colour picker appears below the dropdown. Pick a colour: the accent changes at once across the app. Switch back to Automatic: Windows' accent returns. Close and reopen Settings with Custom picked: the picker shows the picked colour.
4. Each card picker: Theme (Dark, Light, Automatic), Mode, both Indicators corners (Top left, Top right, Bottom left, Bottom right), Dynaland Position, Shape, Notch shape. Clicking a card picks it; the selected card has the accent border. Notch shape dims when Shape is Island.
5. Each renamed Automatic option: Language (Automatic, English, Bahasa Indonesia), Theme (Automatic), weather Location (Automatic, A place I choose), ring Transparency (Automatic, Manual).
6. Language switch without restart: in Settings, pick Bahasa Indonesia. The Settings window changes language at once, on the page you are on. Open Start: its labels are in Indonesian. Switch back to English or Automatic: same, at once. Dynaland, the sidebar and desktop widgets keep the old language until restart; that is the known gap, not a bug in the switch.
7. Indonesian strings: with Bahasa Indonesia picked, check the new strings read right (Appearance is "Tampilan", the two Privacy sections, the Accent note, "Selected" reads "Dipilih" to a screen reader).
8. The removed notes are gone: no restart note on Language, no Compact note on Mode, no note on "Reduced motion" or on the sidebar toggle.
9. A saved Compact still loads: if an old settings.json holds Compact, the bar shows Segmented and the Mode picker shows Segmented selected. (Only if you still have such a file; do not hand-edit settings.json to test this.)
10. A saved "From the wallpaper" or "Windows' accent colour" still loads: the Accent dropdown shows Automatic.

## 4. Widgets batch 2: `machitan-widgets-batch2-v0.9.3.zip`

Four more widgets, from the Nov 26, 2026 handoff note: Focus timer (Pomodoro), System usage, Photo gallery, RSS news. Each is optional and only present when the user adds it. This zip's files are full files, so they carry the 8x3 fixes, the letter-jump fix, the calendar fix, the folders split and the Settings revamp in the files they touch; the revamp zip is still needed for the files this zip does not touch (for example `SettingsWindow.xaml`, `ShellSettings.cs`, `Languages.cs`, `AccentService.cs`).

### Focus timer / Pomodoro (v093-29)

The first real ViewModel, following the scoped-adoption note in `ViewModels/README.md` (CommunityToolkit.Mvvm 8.4.2, Sam-approved Nov 27, 2026). `ViewModels/FocusTimerViewModel.cs` (new): the state. `Remaining` (TimeSpan), `Phase` ("Work"/"Break"), `IsRunning`, `Progress` (0..1), `SessionsCompleted`. `Configure(workMinutes, breakMinutes)` clamps both to 1..180, restarts at the Work phase and keeps the sessions done. `[RelayCommand]` Start/Pause/Reset. `Tick()` is called once a second by the view: it counts down, and at zero a finished work phase counts a session and switches to Break, a finished break switches back to Work, paused. The ViewModel never builds UI and never touches files or settings; the lengths come in through the constructor. `Widgets/FocusTimerWidget.cs` (new): the view. A big countdown `mm:ss` (a 60-minute phase shows "60:00", never "00:00"), the phase ("Work", "Break", plus " - Pause" when paused mid-phase), a ProgressBar, a Start/Pause toggle button and a Reset button calling the ViewModel's generated commands, and the sessions line ("{0} sessions done"). A 1-second DispatcherQueueTimer calls `Tick()` while the widget is shown; the countdown pauses while hidden, as the clock stops ticking then. 170 DIP tall on the desktop. The fixed work/break choice lists from this batch were replaced by typed lengths in the widget-fixes batch (section 6); the ViewModel itself did not change.

### System usage (v093-30)

No new NuGet packages: WMI (System.Management 10.0.14, already referenced) for CPU and memory, DriveInfo for the disk. `Widgets/SystemUsageWidget.cs` (new): CPU %, memory % and disk % with a bar each, refreshed every 2 seconds while shown. CPU is the average `LoadPercentage` over `Win32_Processor`; memory is `(1 - FreePhysicalMemory / TotalVisibleMemorySize)` from `Win32_OperatingSystem`; the disk is one drive's fill from DriveInfo (the Windows drive to start with). WMI runs off the UI thread (Task.Run, a `_busy` guard, failures return nulls, never throw); a WMI number is read with a `Convert.ToDouble` helper, so it works whatever integer type Windows gives. When Windows cannot be read at all, the whole widget says "System usage is not available right now" instead of showing numbers; a single dead counter shows "n/a". Its choices (Customize): the drive (built at open time from the ready drives, with their volume labels) and the alignment. 150 DIP tall on the desktop. The bars were fixed and the numbers after the percents added in the widget-fixes batch (section 6); the free-space line is gone.

### Photo gallery (v093-31)

`Widgets/PhotoGalleryWidget.cs` (new): one picture at a time from a folder Sam picks (Pictures by default), with previous and next (wrapping round), "{0} of {1}" and the file name. The folder is stored in the widget's Data (key "Folder"). The list is read off the UI thread (top level only, .jpg/.jpeg/.png/.bmp/.gif/.webp/.tif/.tiff, sorted by name); the picture loads at 800 px wide and only when the file changes; the current picture is kept across reloads when it is still there. A folder that is gone says "This folder is gone"; one with no pictures says "No pictures in this folder yet". Nothing is made up. Its choices (Customize): the folder (a text box, saved when it loses focus; empty means Pictures) and a "Choose a folder" button (a FolderPicker starting at Pictures, owned by the widget's window), and the alignment. It reloads each time it is shown. 240 DIP tall on the desktop. The multi-image pick from the widget-fixes batch (section 6) sits on top of this.

### RSS news (v093-32)

`Widgets/RssNewsWidget.cs` (new): the feeds live in the widget's Data (key "Feeds", newline-joined addresses, at most 10); none are built in. Each feed is fetched (HttpClient, 15 s timeout, User-Agent `Machitan/0.1`) and read with XDocument: RSS 2.0 (`channel/item`: title, link, pubDate) and Atom (`feed/entry`: title, link rel=alternate href, updated/published), newest first when dates exist, otherwise in feed order, up to 5 headlines per feed (its choice: 3/5/10). The fetches run in parallel; refresh on show, every 15 minutes, and after adding or removing. A headline is a HyperlinkButton that opens its link in the browser (`Launcher.Start`). The add row is in the widget itself, below the headlines: an address box and an Add button (Enter adds; only http/https, duplicates ignored). Each feed header has a remove X. A feed that cannot be read keeps its header (its address's host when it has no title) and says "Could not read this feed" under it; other feeds are unaffected. The log never sees the feed addresses or the headlines. 300 DIP tall on the desktop. The width, overlap, wrapping, per-feed count and refresh fixes are in the widget-fixes batch (section 6).

### Wiring

`Shell/WidgetStore.cs`: four new kind constants (`FocusTimer`, `SystemUsage`, `PhotoGallery`, `Rss`) and all four appended to `WidgetKinds.Known`, in that order after Note. `Widgets/WidgetViews.cs`: four new glyph constants (Focus timer 0xE916 Stopwatch, System usage 0xE9D9 SpeedHigh, Photo gallery 0xE8B9 Pictures, RSS 0xE8C4) and four new cases each in `Create`, `NameOf` and `GlyphOf`. No other file needed a change to show them: the sidebar's Add menu iterates `WidgetKinds.Known`. `SettingsUi/SettingsWindow.xaml.cs`: the Privacy page's "What leaves this PC" card gains a TextRow (`Strings.WgRss`, `Strings.SetPrivacyRss`) after the Updates row. `STATUS.md`: v093-28 is marked green (Sam confirmed widget dragging + scrolling Now playing title works, Nov 26 handoff note), and four new entries follow it: v093-29 Focus timer, v093-30 System usage, v093-31 Photo gallery, v093-32 RSS news. `CHANGELOG.md`: one new bullet under 0.9.3 Added, after the widget-sidebar bullet, covering all four widgets and the Privacy text. `README.md`: the Widgets paragraph now lists the four new widgets. 34 new strings, in all three string files, all three at 767 entries (was 733).

### Fix 1: batch 2 build errors (CS0108, CS0117, CS0119)

Sam's build (Nov 28, 2026) reported three diagnostics. `Widgets/RssNewsWidget.cs`: the helper `private static string Host(string url)` hid the base `WidgetView.Host` property, so `Host.WidgetItems.SetData(...)` in `SaveFeeds` (line 123) read as the method, not the property; the helper is renamed to `FeedHost` at its definition and its one call site. `Window.GetWindowForElement` does not exist in WinUI 3: `WidgetView` gains `OwnerHwnd` (0 until set) and `SetOwnerHwnd(nint hwnd)`; `SidebarWindow` and `DesktopWidgetWindow` call `view.SetOwnerHwnd(Hwnd)` after `view.Build()`; the gallery's `ChooseFolderAsync` returns early when `OwnerHwnd == 0` and passes `OwnerHwnd` to `InitializeWithWindow.Initialize`. The handle is set at Build time in both hosts, and again when a widget moves between the sidebar and the desktop, so the picker is always parented to the window the widget is actually in. Delivered as `machitan-widgets-batch2-v0.9.3-fix1.zip`, applied on top of the batch 2 zip.

### F5 checks

Build first (0 warnings expected). Then, per widget:

Focus timer:
1. Add a Focus timer: it shows 25:00 and "Work", 0 sessions done.
2. Start: it counts down; pause: it stops; resume: it goes on; reset: back to 25:00.
3. Let a work phase run out (or set the work length to 15 and wait): the sessions count goes up and it switches to Break, paused.
4. Customize: type 15 for work: it restarts at 15:00; the sessions done stay. Type 60: it shows "60:00", never "00:00". (The fixed 15/25/45/60 and 5/10/15 choices are gone since the widget-fixes batch; the chime checks are in section 6.)
5. Hide the sidebar (or switch away) while it runs, then show it again: it should not have advanced much while hidden.

System usage:
1. Add a System usage widget: three bars with percents, close to Task Manager's.
2. Wait: the numbers move every 2 seconds.
3. Customize: pick another drive: the Disk row follows it, with its used/total numbers after the percent (the free-space line is gone since the widget-fixes batch).

Photo gallery:
1. Add a Photo gallery: it shows a picture from your Pictures folder, with "1 of N" and its name.
2. Previous/next: it steps through them, wrapping round from the last back to the first.
3. Customize: "Choose a folder" opens a folder picker; pick another folder with pictures: it shows those instead.
4. Pick an empty folder: it says there are no pictures yet, and does not crash. Point it at a folder that is gone: it says the folder is gone.
5. Close and reopen Machitan: the picked folder is still there.

RSS news:
1. Add an RSS news widget: it says no feeds yet, with an address box below.
2. Add a feed (a news site's RSS address): its headlines appear, newest first, with the feed's name above them.
3. Click a headline: it opens in your browser.
4. Add a bad address: that feed says it could not be read, and the others still show.
5. Customize: change "Headlines per feed" to 3: each feed shows at most 3. (Since the widget-fixes batch, changing it re-fetches.)
6. Remove a feed with its X: it goes away. Close and reopen Machitan: the feeds are still there.
7. Settings > Privacy: the "What leaves this PC" card says what RSS news fetches.

Also: add all four from the sidebar's Add menu, and drag one to the desktop and back (the v093-28 dragging should still work for the new kinds).

Batch 2 fix1 checks: rebuild 0 errors, 0 warnings expected. Photo gallery, Customize, "Choose a folder": the picker opens; pick a folder and it shows those pictures. Drag the gallery to the desktop and pick again there; drag it back and pick once more. RSS news: add a feed and it shows headlines (the header falls back to the feed address's host when the feed has no title).

## 5. Synced lyrics for LastWave tracks, in `machitan-widget-fixes-v0.9.3.zip`

The standalone lyrics zip (`machitan-lyrics-lastwave-v0.9.3.zip`, one file, `Shell/LyricsService.cs`) is superseded: the widget-fixes zip carries the same file with the fix plus the exclusion list (section 6). Do not apply the old lyrics zip after it. The description below is kept because it explains the fix.

### Why lyrics did not show for LastWave

Sam confirmed the synced-lyrics setting (Settings > Dynaland) is already on. The lookup itself was too strict for YouTube Music tracks, in two places, both checked against LastWave's own lyrics code (`lib/features/lyrics/lyrics_repository.dart`) and against live LRCLIB:

1. **Duration.** Machitan only accepted a lyrics record whose length was within 2 seconds of the song. LastWave accepts within 25 seconds, or within 45 seconds when that is inside 18 percent of the track length. YouTube Music tracks often run a few seconds off the album version LRCLIB has, so Machitan found candidates and rejected every one.
2. **Cleaning.** LastWave strips " - Topic" off the artist (YouTube's auto-generated channels are named "Artist - Topic") and strips " - Official Video", " - Official Audio", feat. tails, "Live", "Remaster" and the rest off the title, in brackets and after dashes. Machitan only stripped bracketed parts, so it searched with the dirty title and artist and LRCLIB matched nothing.

LastWave also tries LRCLIB's `/api/get` endpoint first (exact match with track, artist and duration). Machitan only ever used `/api/search`.

### What changed

- **Exact match first.** A new `GetAsync` asks `/api/get` with the cleaned title, artist and length in seconds. A 404 (or any failure there) falls through to the searches below, never out.
- **Cleaning.** New `CleanTitle` (bracketed parts off, then dash-suffixed YouTube noise and feat. tails) and `CleanArtist` (bracketed parts off, then " - Topic" and feat. tails), built on the existing `Clean`. The searches now use the cleaned title and artist.
- **Duration rule.** `Pick` now uses LastWave's rule: a record counts when its length is within 25 s of the song, or within 45 s and 18 percent. Closest still wins. The local .lrc fallback, the file-name search, the per-run cache, and the log (counts only, never titles) are unchanged.

Proof done here (no dotnet build on this machine): cleaning patterns tested against 12 dirty titles/artists ("Blinding Lights (Official Video)", "The Weeknd - Topic", "Song - Official Music Video", "Title feat. X", "Video Games", "1979" and more): all clean to the expected value, and plain titles are untouched. Live LRCLIB, same track both ways: `/api/get` with the dirty title and artist returns 404 (the old behaviour); with the cleaned title and artist it returns the exact record, 200.0 s, 37 synced lines. `/api/search` with the cleaned title and artist returns 200.0 s records among the candidates, so the new duration rule accepts them.

Known tradeoff: with the looser duration rule, a different recording of the same song (a live version a few seconds longer) can win when it is the closest match, and its lines may drift from the playing track. LastWave accepts the same tradeoff. A version gate (live/remix/acoustic must agree) is future work if a wrong version's lines show up.

### F5 checks

1. Clean build, 0 warnings.
2. Synced lyrics on (Settings > Dynaland). Play a LastWave track that has lyrics on LRCLIB: the Dynaland pill shows the line being sung, the open player shows the line and the next line, the Now playing widget shows the lines.
3. Play a WACUP track with lyrics (regression): lines still show, and a track with a local .lrc file still uses it.
4. Play a track with no lyrics on LRCLIB: no crash, the pill shows the title again.
5. diagnostics.log shows "Lyrics: ... lines found (by exact match)." or "(by title and artist)." for the LastWave track.

## 6. Widget fixes: `machitan-widget-fixes-v0.9.3.zip`

Eight items from Sam's Nov 28, 2026, 22:22 WITA batch, plus the lyrics exclusion he added at 22:43 WITA. Custom widgets are not in this batch: Sam ditched the templates too, after the recommendation. The widget SDK stays parked for after 1.0. Nothing in this zip is a new widget kind.

### Photo gallery: choose images (v093-33)

`Widgets/PhotoGalleryWidget.cs`: Customize keeps the folder controls and gains "Choose images" (a `FileOpenPicker`, several files at once, Pictures to start with, the same 8 extensions as the folder scan, owned by the widget's window) and "Clear chosen images", with a line saying how many pictures are chosen ("{0} pictures chosen"). The picked paths live in the widget's Data ("Images", newline-joined). While the list is not empty the gallery shows those pictures (one that is gone is skipped, and the count stays honest); otherwise the folder as before. When every picked picture is gone it says so (`WgPhotoImagesGone`); folder mode keeps its own empty/gone texts. 4 new strings: `WgPhotoChooseImages`, `WgPhotoClearImages`, `WgPhotoChosen`, `WgPhotoImagesGone`.

F5 checks: Add a Photo gallery, Customize, "Choose images": pick three pictures: it shows those three, and the count says 3. "Clear chosen images": it goes back to the folder. Delete one of the picked pictures (or rename it): the gallery skips it and the count drops by one.

### RSS news: fixes and refresh (v093-34)

The real causes, found in the code and measured on Sam's screenshot (268x445), not guessed. Long headlines ran off the card: a `HyperlinkButton` with a text `Content` makes a `TextBlock` that never wraps, so a long headline overflowed the card and clipped at its edge. Each headline is now a wrapping `TextBlock` inside the button. The address box overlapped the Add button: the row had zero `ColumnSpacing`, and the `TextBox` kept WinUI's default minimum width, so in a narrow card it could not shrink below that minimum and drew under the Auto-sized Add button. The screenshot's pixel scan confirms it: at y=250 the TextBox interior runs x=18-204 and the button x=205-253, touching with no gap. The box now has `MinWidth = 0` and the row has `ColumnSpacing = 8`, so the box takes the free width and the button sizes to itself. "Headlines per feed" did nothing: the count was only used at fetch time (`.Take(perFeed)` in `FetchAsync`); changing it only called `Show()`, which re-showed the headlines already fetched and capped. `ApplyOptions` now re-fetches when the count, the interval or the auto-refresh choice changed (tracked in `_appliedCount`, `_appliedInterval`, `_appliedAuto` fields). "Alignment" removed from this widget only. Its `AlignChoice` call and the `Across` lines in `Show()` are gone. Other widgets keep theirs. Manual refresh: a button in the header (glyph `\uE72C`, `WgRssRefresh`) that re-fetches all feeds now. "Show images" (off by default, per the new-features-off rule): a small 48x48 thumbnail from the feed item's `media:thumbnail` / `media:content` / image `enclosure` / Atom image link when it has one (`DecodePixelWidth = 96`, `UniformToFill`; a picture that fails to load hides itself). Automatic refresh: a toggle (on by default, keeping the 15-minute interval) plus an interval choice of 5/15/30/60 minutes (`WgMinutes` labels). A `_shown` field gates the timer, so it only runs while the widget is shown. 5 new strings: `WgRssImages`, `WgRssRefresh`, `WgRssAutoRefresh`, `WgRssInterval`, `WgMinutes`.

F5 checks: Add an RSS news widget: the address box and the Add button sit side by side with a gap, in a narrow card too. Add a feed with long headlines: they wrap onto more lines instead of running off the edge. Customize: set "Headlines per feed" to 3, then to 10: the count per feed follows (it re-fetches). Customize: turn "Show images" on: headlines with a picture show a small thumbnail; turn it off: no thumbnails. The refresh button in the header: it fetches the feeds again now. Turn automatic refresh off: the 15-minute refresh stops. Customize: there is no "Alignment" option any more. Other widgets still have theirs.

### System usage: bars and numbers (v093-35)

The bars were dots because the `ProgressBar` kept its default 4-DIP height and a low-contrast track brush. On the dark card the track was invisible and only a few pixels of accent fill showed. The range and the binding were right (`Minimum = 0`, `Maximum = 100`, `Value = percent`); the gap between the label and the percent is wide, so the column has width. The bars are now 8 DIP tall, with a visible track (the accent at `0x40` alpha) and the accent as the fill (an `AccentColor()` helper reading `SystemAccentColor`, fallback `0xFF0078D4`, the same pattern as `SidebarWindow.AccentColor()`), and the percent column no longer has a fixed width. The "GB free" line is gone. After each percent the numbers show: CPU as current/max speed in GHz with one decimal, from WMI `Win32_Processor` `CurrentClockSpeed`/`MaxClockSpeed` (average current, max of max; "6% - 0.4/5.0 GHz"); memory as used/total in GB with one decimal, from `Win32_OperatingSystem` ("85% - 13.6/16.0 GB"); disk as used/total in whole GB from `DriveInfo`, following the chosen drive ("61% - 312/512 GB"). A counter Windows cannot read shows "n/a". No new strings; 1 string removed (`WgSysFree`, from all three files).

F5 checks: Add a System usage widget: three bars, clearly visible, with percents close to Task Manager's. Each row shows numbers after the percent: CPU in GHz, memory in GB, disk in GB for the chosen drive. Customize: pick another drive: the Disk row's numbers follow it. There is no "GB free" line any more.

### Focus timer: a chime, and lengths you type (v093-36)

Alarm choice: a small bundled WAV played with MediaPlayer. `Assets/chime.wav` is a short two-tone chime (E5 then A5, soft attack, fading out, 0.9 s, 16-bit PCM mono 22050 Hz), made with a script (no AI audio generation, and no image generation anywhere in this batch). `Machitan.csproj` lists it as Content, copied next to Machitan.exe like the icon. The widget keeps one `MediaPlayer` and plays `ms-appx:///Assets/chime.wav` on each phase end. The winmm `PlaySound` fallback was not needed: `MediaPlayer` is a plain `Windows.Media.Playback` API with no packaging requirement, and the widget already runs on the UI thread (the phase event comes from the 1-second `DispatcherQueueTimer`). If F5 ever shows silence, the fallback is still open (winmm `PlaySound` with the `SystemNotification` alias, which would need a `DllImport`; say so if it comes to that). A missing or unreadable sound file only logs (`Log.Warn`, no private content): the timer keeps working. `ViewModels/FocusTimerViewModel.cs`: a `PhaseEnded` event, raised in `Tick()` when a phase ends (work done or break done), after the next phase is set up. The ViewModel still never builds UI and never touches files or settings. `Widgets/FocusTimerWidget.cs`: it listens for the event and plays the chime when the "Play a sound when a phase ends" switch (Customize, on by default) is on. The fixed work/break choice lists are gone; each length is now a number box (1 to 180 minutes, spin buttons inline), saved as it changes (a changed length restarts the countdown at the work phase, the sessions done stay, as before). `WorkMinutes()`/`BreakMinutes()` still parse the same keys, so a saved length carries over. 1 new string: `WgFocusSound`. 1 string removed (`WgFocusMinutes`, from all three files).

F5 checks: Add a Focus timer, start it, set the work length to 1 minute and wait: when the phase ends, a chime plays and it switches to Break. Customize: turn "Play a sound when a phase ends" off, run a 1-minute phase out: no chime. Customize: type 45 for work and 12 for break: it restarts at 45:00; typing 0 or 200 clamps to 1 or 180. The fixed 15/25/45/60 and 5/10/15 choices are gone.

### Full-screen sidebar (v093-37)

`Widgets/SidebarWindow.cs`: the header gains a full-screen button (the 4th button, after the pin; glyph FullScreen `0xE740`, BackToWindow `0xE73F` when full screen, both Segoe Fluent Icons codes, not yet seen on screen; check the icons look right in F5). It fills the monitor's work area (the monitor the sidebar is on, from `User32.TryGetWorkArea(Hwnd, ...)`) and toggles back to where it was. The width follows the drag-width path (`_dragWidth` set to the work-area width in DIP), so the cards reflow through the existing `LayoutCards()` (two columns once the panel is wide enough); the resize grip hides while full screen, and a docked sidebar gives its strip back (`_strip?.Release()`) so maximised windows can use the edge again. Escape leaves full screen (checked before the docked rule, which otherwise keeps Escape). While full screen, the 120 ms poll never auto-hides it (`Poll()` returns early) and `ApplySettings()` skips its sliding re-present (turning the sidebar off still hides it); a sidebar hidden while full screen forgets it (`OnHiding` resets `_fullscreen` and `_dragWidth`), so the next show is at its normal size. `KeepDocked()` needs no change: it already returns early while `_dragWidth` is set, so the 2-second heal timer cannot re-dock it mid-flight. 2 new strings: `SbFull`, `SbExitFull`.

F5 checks: Open the sidebar, press the full-screen button: it fills the screen (not the taskbar's area) and the cards sit two side by side. The button's icon looks like full screen, and like exit-full-screen while full screen. Press Escape: it goes back to its old size and place. The button again does the same. Full screen, then dock/undock or change the sidebar's side in Settings: it stays full screen until you leave it. Full screen on a sliding (not docked) sidebar: the pointer leaving the screen's edge does not hide it.

### Win+W opens the sidebar (v093-38)

Yes to the handoff note's open question. `Shell/HotkeyActions.cs`: `KeyW = 0x57` and a `HotkeyDefinition("Win+W", "Win+W", User32.MOD_WIN, KeyW, host.ToggleSidebar, catchWhenWindowsOwnsIt: true)`, next to Win+N and Win+A, with the same doc-comment note. `RegisterHotKey` is tried first; on error 1409 with the hook active the chord lands in `CaughtByHook` (the hook path, like Win+N and Win+A); the service logs the summary. No `KeyboardService` change was needed. `Shell/ShellHost.cs`: `ToggleSidebar()` calls the sidebar's `ToggleFromCommand()`. `Widgets/SidebarWindow.cs`: `ToggleFromCommand()`: closed, it opens with the keyboard; open and docked, it comes forward (`Activate()` + `WindowActivator.BringToFront(Hwnd)`); open and sliding, it hides. It does nothing when the sidebar is off or not started. No new strings. Saying it plainly: Win+W is owned by Windows (Widgets), so it goes through the keyboard hook when Windows keeps it; if the hook ever is not active it is left to Windows.

F5 checks: Press Win+W: the sidebar opens. Press it again: it closes (sliding) or comes forward (docked). Press Win+W while Windows' Widgets panel would have opened: Machitan's sidebar opens instead, not Windows' panel. diagnostics.log: the hotkey summary says how Win+W was caught (registered, or caught in the hook).

### First-run setup (v093-39)

`SettingsUi/OobeWindow.cs` (new): a plain code-built window, 560x480 DIP, centred on the bar monitor's work area (skipped when `BarHandle` is 0), titled with `OobeTitle`. Three pages with Back, Next and Done: (1) Welcome (`OobeTitle` + `OobeWelcome`); (2) Look: theme (Dark, Light, Automatic) writing `Theme`, and taskbar mode (Segmented, Joined, Classic) writing `TaskbarMode`; (3) Weather and widgets: the weather place (Windows' place, or a place typed in with Find, mirroring Settings' place row, writing `WeatherUseManualPlace`, `WeatherPlaceName`, `WeatherLatitude`, `WeatherLongitude`) and a "Show the sidebar" switch writing `SidebarOn`, with a note about the sidebar (`OobeSidebarNote`). Every choice writes a real setting at once (through `Settings.Update`); nothing in it is fake. Reused strings where they fit: `SetTheme`, `SetWeather`, `SetPageBoard`, `SetSidebarShow`, `SetFind`, `SetPlaceBox`, `SetModeSegmented`/`Joined`/`Classic`, `SetAccentAutomatic`. `Config/SettingsStore.cs`: `IsFirstRun`, true only when `Load()` finds no settings file (defaults are written and saved, as before). Reloads from disk cannot set it (a missing file returns early there). `Shell/ShellHost.cs`: at the end of `Start()`, after the desktop widgets, `if (Settings.IsFirstRun) ShowOobe();`. `ShowOobe()` keeps one window (re-activates it when already open) and never throws: a failure to show it only logs. `SettingsUi/SettingsWindow.xaml.cs`: Settings > About gains a "Setup" section with a "Show setup again" button (with its note), calling `_host.ShowOobe`. 15 new strings: `SetSetup`, `SetShowSetup`, `SetShowSetupNote`, `OobeTitle`, `OobeWelcome`, `OobeLook`, `OobeDark`, `OobeLight`, `OobeTaskbar`, `OobeWindowsPlace`, `OobePlace`, `OobeSidebarNote`, `OobeDone`, `OobeNext`, `OobeBack`.

F5 checks: Quit Machitan, rename `%AppData%\Machitan\settings.json` away (keep the copy), start Machitan: the setup window opens, centred, 560x480. Page 2: pick Light: the app goes light at once. Pick Classic for the taskbar mode: the bar changes. Page 3: type a city, press Find: it becomes the weather place. Turn "Show the sidebar" on: the sidebar appears. Done closes it. Settings > About > "Show setup again" opens it again. Quit and start again with the settings file back: no setup window.

### Synced lyrics: never look up for some sources (v093-40)

Sam (Nov 28, 2026, 22:43 WITA): exclude some sites from the lyrics service, such as Reddit. `Shell/LyricsService.cs`: this file is the fixed one from the lyrics-fix zip (LRCLIB's exact match first, `/api/get`; the title and artist cleaned the way LastWave does it; a length within 25 s, or 45 s within 18%, still counts), plus `IsExcluded(appName, title, artist, excluded)`: true when any entry (one per line, case-insensitive, a part of the app name, the title or the artist). Its behaviour was checked with a port of the same logic (11 cases: app-name match, artist match, title match, a second line matching the browser, case-insensitive both ways, empty and blank-only lists, CRLF line endings, an entry with spaces, a real song untouched). Where the source is known: both lyrics gates already have the whole `MediaSnapshot` (app name from the session's `SourceAppUserModelId`, title, artist), so the check is one line in each `FollowLyrics`, before anything is looked up. An excluded source gets no LRCLIB request and no local .lrc fallback, in Dynaland and in the Now playing widget alike. Switching to an excluded source clears lyrics already showing; changing the list in Settings takes effect at once (both follow settings changes). `Config/ShellSettings.cs`, `Config/SettingsStore.cs`: the `LyricsExcluded` setting (one entry per line; default "reddit"), saved and read like the other string settings. `SettingsUi/SettingsWindow.xaml.cs`: Settings > Dynaland, under the Synced lyrics switch, gains the exclusion list: a box, one entry per line, saved a moment after the last key (the sliders' 250 ms debounce, flushed when the page is left or Settings closes), and kept in step when settings.json is edited by hand while the box is not being typed in. The log never sees the list. One honest limit: a Reddit video played in a browser reports the browser as the app, so "reddit" only matches when the session's title or artist carries it (browsers commonly report the site as the artist). If Sam's Reddit videos show lyrics anyway, the fix is to add the browser's name, or the subreddit, as another line in the list; the F5 checks below will show which. 2 new strings: `SetLyricsExcluded`, `SetLyricsExcludedNote`.

F5 checks: Play a Reddit video (with Synced lyrics on): no lyrics appear in Dynaland's pill or player, and none in the Now playing widget; the title and artist still show, and play/pause still work. Play a real song: its lyrics still show as before. Settings > Dynaland: add a word from a song's title to the list: that song's lyrics stop showing. Take it out again: its lyrics come back. Settings > Dynaland: empty the list: nothing is excluded any more.

### Strings in this batch

`Translations/Strings.resx`, `Strings.id.resx` and `Strings.Designer.cs`: 767 to 794 (29 added, 2 removed). Added: Photo gallery 4, RSS 5, Focus timer 1, sidebar 2, setup 3 + OOBE 12, lyrics exclusion 2. Removed: `WgFocusMinutes` (the fixed choice lists are gone) and `WgSysFree` (the free-space line is gone). Counts in sync at 794/794/794; resx ordinal order holds; both resx parse as XML; Designer case-insensitive order holds apart from the pre-existing `SetAppearance`/`SetAppNames` slip (left untouched). BOMs kept.

### Fix 1: CS0103, AutomationHeadingLevel (2026-11-28, after Sam's build)

Sam's build reported CS0103 x2 in `SettingsUi/OobeWindow.cs`: "The name 'AutomationHeadingLevel' does not exist in the current context", lines 123 and 262. Cause: `AutomationHeadingLevel` lives in `Microsoft.UI.Xaml.Automation.Peers`, not in `Microsoft.UI.Xaml.Automation`. The `AutomationProperties` class (with `SetHeadingLevel`) is in `Microsoft.UI.Xaml.Automation`, so the file's one `Automation` using was enough for the method call but not for the enum type. The repo's own proof: `SettingsUi/SettingsWindow.xaml.cs` uses the exact same `SetHeadingLevel(title, AutomationHeadingLevel.Level1)` call and has both usings (lines 14-15); `OobeWindow.cs` had only the first. Fix: one added line, `using Microsoft.UI.Xaml.Automation.Peers;`, between the `Automation` and `Controls` usings. Nothing else changes. Delivered as `machitan-widget-fixes-v0.9.3-fix1.zip`, applied on top of the widget-fixes zip. F5 check: rebuild, 0 errors, 0 warnings expected.

## What was NOT verified (all of the above)

No dotnet build is possible on this Linux machine. Sam's VS 2026 F5 is the first real test for every delivery here. In particular, unproven until it runs: the CommunityToolkit.Mvvm source generator's output for `FocusTimerViewModel`; the `WinRT.Interop.InitializeWithWindow.Initialize` + `WindowNative.GetWindowHandle` call for the pickers; the WMI queries and the `Convert.ToDouble` helper across the integer types WMI returns; XDocument parsing against real RSS 2.0 and Atom feeds; the 15-minute RSS refresh timer; the `MediaPlayer` + `ms-appx:///Assets/chime.wav` path unpackaged (and whether the chime is audible); the `NumberBox` controls in the Focus timer's Customize; the full-screen glyphs (`0xE740`/`0xE73F`) looking right; Win+W being caught in the hook rather than opening Windows' Widgets; the OOBE window's size, centring and page flow; the `IsFirstRun` trigger on a truly fresh install; the `LyricsExcluded` box saving through the sliders' debounce; the `IsExcluded` match against what Reddit actually reports as app/title/artist; and the exact look of the RSS thumbnails and the taller System usage bars.

## Reports merged into this file

These nine files are deleted (the workspace copies were moved to recoverable trash; delete the same names from your project folder):

- `8x3-fixes-report-v0.9.3.md` (section 1, including the WMC0011 fix)
- `start-folders-and-calendar-fix-v0.9.3.md` (superseded by the fix1 report; section 2)
- `start-folders-and-calendar-fix-v0.9.3-fix1.md` (section 2)
- `settings-revamp-v0.9.3.md` (section 3)
- `widgets-batch2-v0.9.3.md` (section 4)
- `widgets-batch2-fix1.md` (section 4, fix 1)
- `lyrics-lastwave-fix-v0.9.3.md` (section 5; the standalone zip is superseded by the widget-fixes zip)
- `widget-fixes-v0.9.3.md` (section 6)
- `widget-fixes-fix1.md` (section 6, fix 1)

Left alone, not delivery reports: the project's own docs (`README.md`, `CHANGELOG.md`, `STATUS.md`, `THIRD-PARTY-NOTICES.md`, `TRANSLATING.md`, `HANDOFF.md`) and the old i-line history (`CHANGELOG-i1.md`, `HANDOFF-i1.md`).
