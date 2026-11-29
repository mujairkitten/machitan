# ViewModels

How Machitan writes ViewModels (E2-1, adopted 2026-11-27).

Package: CommunityToolkit.Mvvm 8.4.2 (latest stable, verified against nuget.org
2026-11-27). It targets net8.0-windows, which NuGet resolves for
net10.0-windows. One reference in Machitan.csproj; no other new packages.

## The shape

- A ViewModel is a plain C# class for one window, page, or widget. It holds the
  state the UI shows and the actions the UI triggers. It never builds UI and never
  touches Win32, HWNDs, settings.json, or files directly. What it needs comes in
  through the constructor (a store or a service).
- Derive from `ObservableObject` (CommunityToolkit.Mvvm). Do not hand-roll a second
  ObservableObject base.
- State: a private field with `[ObservableProperty]`. The toolkit generates the
  public property and the change notification.
- Actions: a private method with `[RelayCommand]`. The toolkit generates the command.
- The view binds with `{x:Bind}`. `x:Bind` defaults to OneTime: use OneWay or TwoWay
  plus change notifications for anything dynamic. A TextBox two-way binding needs
  `UpdateSourceTrigger=PropertyChanged`.
- Never write `Converter={x:Null}` on an `x:Bind`. It compiles and crashes at runtime.
- Never block the UI thread with `.Result`, `.Wait()`, or `.GetAwaiter().GetResult()`.

## What stays in code-behind

Window management stays where it is: HWNDs, AppBar docking, DWM thumbnails, drag
handling, pointer math, Win32 hooks, and the tray protocol. A ViewModel exposes state
and commands; the window owns the window.

The widget card list is the example of what NOT to wrap: the state already lives in
`WidgetStore` (the model: Items, Add/Remove/Move/Swap, Changed), and the sidebar
builds its cards in code with no XAML to bind to, so a SidebarViewModel would only
repeat the store's API. A ViewModel needs XAML (or a new widget kind) to bind to.

## Where the first real ones go

- New widgets (Widgets batch 2): each widget kind that carries its own state gets a
  ViewModel. First candidate: a Focus timer ViewModel owning the remaining time,
  running/paused state, and rounds, with Start/Pause/Reset as `[RelayCommand]`s.
- Existing pages migrate when they are touched, one page at a time, smallest slice
  first. A full rewrite of a multi-thousand-line code-behind file is not a ViewModel
  task; it is a migration done in steps, each verified by F5 in Visual Studio.

## Rules

- Files are ASCII only. `.cs` files are CRLF with no BOM.
- New user-visible strings go in `Translations/Strings.resx` and `Strings.id.resx`
  (plus `Strings.Designer.cs`), never hardcoded.
- Failures go to `diagnostics.log` and are never fatal. The log never gets song
  titles, artists, notification text, files, lyrics, links, or shelf text.
- No new NuGet packages without asking Sam first.
