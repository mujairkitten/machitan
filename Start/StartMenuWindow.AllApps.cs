using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Machitan.Config;
using Machitan.Core;
using Machitan.Interop;
using Machitan.Shell;
using Machitan.Visuals;
using Machitan.Widgets;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using Windows.Storage.Streams;
using Rectangle = Microsoft.UI.Xaml.Shapes.Rectangle;
using VirtualKey = Windows.System.VirtualKey;

namespace Machitan.Start;

// Part of the Start menu (StartMenuWindow.xaml.cs): the All apps list: letters, folders, Most used and app rows.
public sealed partial class StartMenuWindow
{
    // ---------------------------------------------------------------- All apps

    private void OnCatalogChanged()
    {
        RebuildApps();
    }

    /// <summary>
    /// All apps again from the catalog: one row per app, kept in the catalog's order within
    /// each letter, under the letters in Windows' order ("#" first, then A to Z; a letter
    /// with no apps has no heading). Then Most used and the pins, which use the same apps.
    /// </summary>
    private void RebuildApps()
    {
        try
        {
            HideLetterGrid();
            _appRows.Clear();
            _alphaChildren.Clear();
            _letterHeaders.Clear();
            _byPath.Clear();
            _asking = null;

            foreach (AppEntry app in _host.Catalog.Apps)
            {
                AppRow row = CreateAppRow(app);
                _appRows.Add(row);
                _byPath.TryAdd(app.ToPin().Path, app);
            }

            BuildAlphaChildren();
            RebuildMostUsed();
            RebuildPins();
        }
        catch (Exception ex)
        {
            Log.Error("The All apps list could not be built.", ex);
        }
    }

    /// <summary>
    /// All apps again, from the rows and the folders: a letter's heading, then its apps and
    /// folders by name (an app in an All apps folder shows only inside the folder, under its
    /// row while the folder is open; a Pinned folder does not hide its apps here). Rebuilt
    /// when an All apps folder changes or one opens or closes.
    /// </summary>
    private void BuildAlphaChildren()
    {
        _alphaChildren.Clear();
        _folderRowNameBlocks.Clear();

        var inFolder = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (AllAppsFolder folder in _host.AllAppsFolders.Folders)
        {
            foreach (PinnedApp member in folder.Apps)
            {
                inFolder.Add(member.Path);
            }
        }

        var byLetter = new Dictionary<string, List<AppRow>>(StringComparer.Ordinal);
        foreach (AppRow row in _appRows)
        {
            if (inFolder.Contains(row.App.ToPin().Path))
            {
                continue;
            }

            string letter = LetterOf(row.App.Name);
            if (!byLetter.TryGetValue(letter, out List<AppRow>? rows))
            {
                rows = new List<AppRow>();
                byLetter[letter] = rows;
            }

            rows.Add(row);
        }

        var foldersByLetter = new Dictionary<string, List<AllAppsFolder>>(StringComparer.Ordinal);
        foreach (AllAppsFolder folder in _host.AllAppsFolders.Folders)
        {
            string letter = LetterOf(folder.Name);
            if (!foldersByLetter.TryGetValue(letter, out List<AllAppsFolder>? folders))
            {
                folders = new List<AllAppsFolder>();
                foldersByLetter[letter] = folders;
            }

            folders.Add(folder);
        }

        foreach (string letter in Letters)
        {
            bool hasApps = byLetter.TryGetValue(letter, out List<AppRow>? rows);
            bool hasFolders = foldersByLetter.TryGetValue(letter, out List<AllAppsFolder>? folders);
            if (!hasApps && !hasFolders)
            {
                _letterHeaders.Remove(letter);
                continue;
            }

            // Made here too: a new or renamed folder can start a letter no app has.
            if (!_letterHeaders.TryGetValue(letter, out Button? header))
            {
                header = CreateLetterHeader(letter);
                _letterHeaders[letter] = header;
            }

            _alphaChildren.Add(header);

            var entries = new List<(string Name, AppRow? Row, AllAppsFolder? Folder)>();
            if (hasApps)
            {
                foreach (AppRow row in rows!)
                {
                    entries.Add((row.App.Name, row, null));
                }
            }

            if (hasFolders)
            {
                foreach (AllAppsFolder folder in folders!)
                {
                    entries.Add((folder.Name, null, folder));
                }
            }

            entries.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            foreach (var (_, row, folder) in entries)
            {
                if (folder is not null)
                {
                    _alphaChildren.Add(CreateFolderRow(folder));
                    if (_expandedFolders.Contains(folder.Id))
                    {
                        foreach (PinnedApp member in folder.Apps)
                        {
                            AppRow? memberRow = _appRows.Find(r => string.Equals(r.App.ToPin().Path, member.Path, StringComparison.OrdinalIgnoreCase));
                            if (memberRow is not null)
                            {
                                _alphaChildren.Add(memberRow.Row);
                            }
                        }
                    }
                }
                else if (row is not null)
                {
                    _alphaChildren.Add(row.Row);
                }
            }
        }
    }

    /// <summary>One folder in All apps: its name and how many apps it holds; a click opens it in place, the "..." renames or removes it.</summary>
    private Grid CreateFolderRow(AllAppsFolder folder)
    {
        bool open = _expandedFolders.Contains(folder.Id);
        var chevron = new FontIcon
        {
            Glyph = open ? ExpandedGlyph : FoldedGlyph,
            FontFamily = IconFont,
            FontSize = 10,
            Opacity = 0.8,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var content = new Grid { ColumnSpacing = 12, HorizontalAlignment = HorizontalAlignment.Stretch };
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = new FontIcon
        {
            Glyph = ((char)FolderGlyph).ToString(),
            FontFamily = IconFont,
            FontSize = 16,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.8,
        };
        Grid.SetColumn(icon, 0);
        content.Children.Add(icon);
        var texts = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        var nameBlock = new TextBlock
        {
            Text = folder.Name,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        texts.Children.Add(nameBlock);
        _folderRowNameBlocks[folder.Id] = nameBlock;
        texts.Children.Add(new TextBlock
        {
            Text = Fmt.F(Strings.StartFolderCount, folder.Apps.Count),
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.7,
        });
        Grid.SetColumn(texts, 1);
        content.Children.Add(texts);
        Grid.SetColumn(chevron, 2);
        content.Children.Add(chevron);

        Button main = MakeRowButton(content, folder.Name, 40);
        AutomationProperties.SetAutomationId(main, "StartAllFolder_" + folder.Id);
        main.Click += (_, _) => ToggleFolder(folder.Id);

        var more = new Button
        {
            Content = new FontIcon { Glyph = MoreGlyph, FontFamily = IconFont, FontSize = 14 },
            Width = 32,
            Height = 32,
            MinWidth = 0,
            MinHeight = 0,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(SmallRadius),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = _hasTouch ? 1 : 0,
        };
        AutomationProperties.SetName(more, Fmt.F(Strings.MoreOptionsFor, folder.Name));
        AutomationProperties.SetAutomationId(more, "StartAllFolderMore_" + folder.Id);
        ToolTipService.SetToolTip(more, Strings.MoreOptions);

        var row = new Grid { Tag = folder };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(more, 1);
        row.Children.Add(main);
        row.Children.Add(more);

        more.Click += (_, _) => ShowFolderMenu(folder, more, new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight });
        main.ContextRequested += (_, e) =>
        {
            e.Handled = true;
            ShowFolderMenu(folder, main, e.TryGetPosition(main, out Windows.Foundation.Point at)
                ? new FlyoutShowOptions { Position = at }
                : new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft });
        };

        // "..." button: hover only (and while it has keyboard focus); always on touch devices.
        row.PointerEntered += (_, _) => more.Opacity = 1;
        row.PointerExited += (_, _) => more.Opacity = _hasTouch || more.FocusState != FocusState.Unfocused ? 1 : 0;
        more.GotFocus += (_, _) => more.Opacity = 1;
        more.LostFocus += (_, _) => more.Opacity = _hasTouch ? 1 : 0;
        return row;
    }

    private void ToggleFolder(string id)
    {
        if (_expandedFolders.Contains(id))
        {
            _expandedFolders.Remove(id);
        }
        else
        {
            _expandedFolders.Add(id);
        }

        BuildAlphaChildren();
        ApplyFilter();
    }

    /// <summary>The letter an app name is listed under: its first letter without accents, A to Z, else "#".</summary>
    private static string LetterOf(string name)
    {
        foreach (char c in name.Normalize(NormalizationForm.FormD))
        {
            if (char.IsWhiteSpace(c))
            {
                continue;
            }

            char upper = char.ToUpperInvariant(c);
            return upper is >= 'A' and <= 'Z' ? upper.ToString() : "#";
        }

        return "#";
    }

    /// <summary>A letter's heading in All apps: a click opens the letters' grid, to jump to another letter.</summary>
    private Button CreateLetterHeader(string letter)
    {
        var header = new Button
        {
            Content = new TextBlock { Text = letter, FontSize = 13, FontWeight = FontWeights.SemiBold },
            Height = 30,
            MinWidth = 36,
            MinHeight = 0,
            Margin = new Thickness(0, 6, 0, 0),
            Padding = new Thickness(10, 0, 10, 0),
            CornerRadius = new CornerRadius(SmallRadius),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Left,
            Opacity = 0.8,
        };
        AutomationProperties.SetName(header, Fmt.F(Strings.StartLetterName, letter));
        AutomationProperties.SetAutomationId(header, "StartLetter_" + letter);
        ToolTipService.SetToolTip(header, Strings.StartJumpToLetter);
        header.Click += (_, _) => ShowLetterGrid(letter);
        return header;
    }

    /// <summary>
    /// The letters' grid in place of the list, as in Windows' Start: "#" and A to Z, four a
    /// row; letters with no apps are greyed. A click jumps to that letter; Escape goes back.
    /// </summary>
    private void ShowLetterGrid(string current)
    {
        LetterGrid.Children.Clear();
        LetterGrid.RowDefinitions.Clear();
        LetterGrid.ColumnDefinitions.Clear();
        const int Columns = 4;
        int rowCount = (Letters.Length + Columns - 1) / Columns;
        for (int i = 0; i < Columns; i++)
        {
            LetterGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        for (int i = 0; i < rowCount; i++)
        {
            LetterGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(44) });
        }

        Button? focus = null;
        for (int i = 0; i < Letters.Length; i++)
        {
            string letter = Letters[i];
            var button = new Button
            {
                Content = letter,
                FontSize = 16,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                CornerRadius = new CornerRadius(MediumRadius),
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                IsEnabled = _letterHeaders.ContainsKey(letter),
            };
            AutomationProperties.SetName(button, Fmt.F(Strings.StartAppsWithLetter, letter));
            AutomationProperties.SetAutomationId(button, "StartLetterPick_" + letter);
            Grid.SetRow(button, i / Columns);
            Grid.SetColumn(button, i % Columns);
            button.Click += (_, _) => JumpToLetter(letter);
            LetterGrid.Children.Add(button);
            if (letter == current)
            {
                focus = button;
            }
        }

        AppsList.Visibility = Visibility.Collapsed;
        FilesList.Visibility = Visibility.Collapsed;
        SettingsList.Visibility = Visibility.Collapsed;
        LetterGrid.Visibility = Visibility.Visible;
        focus?.Focus(FocusState.Programmatic);
    }

    private void HideLetterGrid()
    {
        if (LetterGrid.Visibility == Visibility.Visible)
        {
            LetterGrid.Visibility = Visibility.Collapsed;
            AppsList.Visibility = _tab == SearchTab.Apps ? Visibility.Visible : Visibility.Collapsed;
            FilesList.Visibility = _tab == SearchTab.Files ? Visibility.Visible : Visibility.Collapsed;
            SettingsList.Visibility = _tab == SearchTab.Settings ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// <summary>Back to the list, scrolled so the letter's heading is at the top (and focused, for the keyboard).</summary>
    private void JumpToLetter(string letter)
    {
        HideLetterGrid();
        if (!_letterHeaders.TryGetValue(letter, out Button? header))
        {
            return;
        }

        try
        {
            // Leading puts the heading at the top, so the letter's apps are below it
            // on screen; Default would stop with the heading at the bottom edge. The
            // container is then realized, so it can take keyboard focus.
            AppsList.ScrollIntoView(header, ScrollIntoViewAlignment.Leading);
            AppsList.UpdateLayout();
            if (AppsList.ContainerFromItem(header) is ListViewItem container)
            {
                container.Focus(FocusState.Programmatic);
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Start: could not jump to the letter " + letter + ".", ex);
        }
    }

    /// <summary>
    /// Most used (Settings > Start, off by default): the apps opened most from Start, at most
    /// five, above A to Z; its heading folds them away (remembered). On but nothing counted yet:
    /// the heading and a note. Hidden while searching.
    /// </summary>
    private void RebuildMostUsed()
    {
        _mostUsedRows = null;
        _mostUsedChevron = null;
        _mostUsedHeader = null;
        _mostUsedOn = _host.Settings.Current.StartMostUsed;
        _mostUsedShown = _mostUsedOn && _host.Catalog.IsReady;
        if (!_mostUsedShown)
        {
            return;
        }

        var byKey = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (AppEntry app in _host.Catalog.Apps)
        {
            byKey.TryAdd(app.Key, app);
        }

        var rows = new List<UIElement>();
        foreach (string key in _host.Usage.Top(MostUsedCount))
        {
            if (byKey.TryGetValue(key, out AppEntry? app))
            {
                // Its own ids: the same app also has a row in All apps.
                AppRow used = CreateAppRow(app);
                AutomationProperties.SetAutomationId(used.Main, "StartMostUsedApp_" + app.Key);
                AutomationProperties.SetAutomationId(used.More, "StartMostUsedMore_" + app.Key);
                rows.Add(used.Row);
            }
        }

        if (rows.Count == 0)
        {
            rows.Add(new TextBlock
            {
                Text = Strings.StartMostUsedEmpty,
                Margin = new Thickness(8, 0, 8, 4),
                FontSize = 12,
                Opacity = 0.7,
                TextWrapping = TextWrapping.Wrap,
            });
        }

        var chevron = new FontIcon { FontFamily = IconFont, FontSize = 10, Opacity = 0.8, VerticalAlignment = VerticalAlignment.Center };
        var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        title.Children.Add(new TextBlock { Text = Strings.StartMostUsed, FontSize = 13, FontWeight = FontWeights.SemiBold, Opacity = 0.8 });
        title.Children.Add(chevron);
        var header = new Button
        {
            Content = title,
            Height = 30,
            MinHeight = 0,
            Padding = new Thickness(10, 0, 10, 0),
            CornerRadius = new CornerRadius(SmallRadius),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        AutomationProperties.SetName(header, Strings.StartMostUsed);
        AutomationProperties.SetAutomationId(header, "StartMostUsed");
        header.Click += (_, _) =>
        {
            bool fold = !_host.Settings.Current.StartMostUsedCollapsed;
            _host.Settings.Update(s => s.StartMostUsedCollapsed = fold, "Start");
        };

        _mostUsedRows = rows;
        _mostUsedChevron = chevron;
        _mostUsedHeader = header;
        ApplyMostUsedFold();
    }

    /// <summary>Most used folded away or not, as remembered; the arrow and its name follow.</summary>
    private void ApplyMostUsedFold()
    {
        if (_mostUsedRows is null || _mostUsedChevron is null || _mostUsedHeader is null)
        {
            return;
        }

        bool folded = _host.Settings.Current.StartMostUsedCollapsed;
        foreach (UIElement row in _mostUsedRows)
        {
            row.Visibility = folded ? Visibility.Collapsed : Visibility.Visible;
        }

        _mostUsedChevron.Glyph = folded ? FoldedGlyph : ExpandedGlyph;
        ToolTipService.SetToolTip(_mostUsedHeader, folded ? Strings.StartExpand : Strings.StartCollapse);
        AutomationProperties.SetHelpText(_mostUsedHeader, folded ? Strings.StartExpand : Strings.StartCollapse);
    }

    private AppRow CreateAppRow(AppEntry app)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        content.Children.Add(CreateIcon(app.Key, app, null, RowIconDip));
        content.Children.Add(new TextBlock
        {
            Text = app.Name,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });

        Button main = MakeRowButton(content, app.Name, 40);
        AutomationProperties.SetAutomationId(main, "StartApp_" + app.Key);
        main.Click += (_, _) => LaunchApp(app, app.LaunchTarget);

        var more = new Button
        {
            Content = new FontIcon { Glyph = MoreGlyph, FontFamily = IconFont, FontSize = 14 },
            Width = 32,
            Height = 32,
            MinWidth = 0,
            MinHeight = 0,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(SmallRadius),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = _hasTouch ? 1 : 0,
        };
        AutomationProperties.SetName(more, Fmt.F(Strings.MoreOptionsFor, app.Name));
        AutomationProperties.SetAutomationId(more, "StartAppMore_" + app.Key);
        ToolTipService.SetToolTip(more, Strings.MoreOptions);

        var row = new Grid { Tag = app };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(more, 1);
        row.Children.Add(main);
        row.Children.Add(more);

        var appRow = new AppRow(app, row, main, more);
        more.Click += (_, _) => ShowAppMenu(appRow, more, new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight });
        main.ContextRequested += (_, e) =>
        {
            e.Handled = true;
            ShowAppMenu(appRow, main, e.TryGetPosition(main, out Windows.Foundation.Point at)
                ? new FlyoutShowOptions { Position = at }
                : new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft });
        };

        // Dragged into Pinned: pinned there, and still listed here.
        AttachDrag(main, row, app.ToPin(), app, fromPins: false);

        // "..." button: hover only (and while it has keyboard focus); always on touch devices.
        row.PointerEntered += (_, _) => more.Opacity = 1;
        row.PointerExited += (_, _) => more.Opacity = _hasTouch || more.FocusState != FocusState.Unfocused ? 1 : 0;
        more.GotFocus += (_, _) => more.Opacity = 1;
        more.LostFocus += (_, _) => more.Opacity = _hasTouch ? 1 : 0;

        return appRow;
    }

    private void ShowAppMenu(AppRow row, FrameworkElement target, FlyoutShowOptions options)
    {
        try
        {
            MenuFlyout menu = _actions.AppMenu(row.App, () => AskUninstall(row), ListIconPixels / 2);
            string path = row.App.ToPin().Path;
            if (_host.AllAppsFolders.FolderOf(path) is not null)
            {
                // In an All apps folder: the pin toggle becomes "Remove from folder" (back to the flat list).
                // (The menu's first item is always the pin toggle; see ResultActions.AppMenu.)
                menu.Items[0] = MenuItem(Strings.StartRemoveFromFolder, FolderGlyph, () => RemoveFromAllAppsFolder(path));
            }
            else
            {
                menu.Items.Insert(1, AddToAllAppsFolderMenu(row.App.ToPin()));
            }

            ShowPopup(menu, target, options);
        }
        catch (Exception ex)
        {
            Log.Error("Start: the menu for " + row.App.Name + " could not be opened.", ex);
        }
    }

    /// <summary>The store-app uninstall question, in place of the row (one row at a time).</summary>
    private void AskUninstall(AppRow row)
    {
        if (_asking is AppRow other)
        {
            EndQuestion(other);
        }

        _asking = row;
        Grid question = _actions.UninstallQuestion(row.App, () => EndQuestion(row));
        Grid.SetColumnSpan(question, 2);
        row.Question = question;
        row.Main.Visibility = Visibility.Collapsed;
        row.More.Visibility = Visibility.Collapsed;
        row.Row.Children.Add(question);
    }

    /// <summary>From a pinned tile: the question goes on the app's All apps row, shown unfiltered.</summary>
    private void AskUninstallFromPin(AppEntry app)
    {
        AppRow? row = _appRows.Find(r => ReferenceEquals(r.App, app));
        if (row is null)
        {
            return;
        }

        if (SearchInput.Text.Length > 0)
        {
            SearchInput.Text = string.Empty;
            ParseQuery();
            ApplyFilter();
        }

        HideLetterGrid();
        AskUninstall(row);
        row.Row.StartBringIntoView();
    }

    private void EndQuestion(AppRow row)
    {
        if (row.Question is FrameworkElement question)
        {
            row.Row.Children.Remove(question);
        }

        row.Question = null;
        row.Main.Visibility = Visibility.Visible;
        row.More.Visibility = Visibility.Visible;
        if (ReferenceEquals(_asking, row))
        {
            _asking = null;
        }
    }

    /// <summary>A full-width row: content on the left, no tile at rest, a background on hover.</summary>
    private static Button MakeRowButton(UIElement content, string name, double height)
    {
        var button = new Button
        {
            Content = content,
            Height = height,
            MinHeight = 0,
            Padding = new Thickness(8, 0, 8, 0),
            CornerRadius = new CornerRadius(MediumRadius),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(button, name);
        return button;
    }
}
