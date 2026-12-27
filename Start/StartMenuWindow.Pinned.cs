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

// Part of the Start menu (StartMenuWindow.xaml.cs): pinned tiles, categories and folders.
public sealed partial class StartMenuWindow
{
    // ---------------------------------------------------------------- Pinned

    private void OnPinsChanged()
    {
        // A removed category's folders move to the first one left (its pins went to the next).
        _host.StartFolders.Rehome(GroupIds());
        RebuildPins();
    }

    /// <summary>A Pinned folder changed (added, renamed, removed, or an app moved in or out): the folder tiles and the open folder view again.</summary>
    private void OnFoldersChanged()
    {
        if (_openFolder is not null)
        {
            if (_host.StartFolders.Folder(_openFolder.Id) is StartAppFolder current)
            {
                _openFolder = current;
                BuildFolderView(current);
            }
            else
            {
                HideFolderView();
            }
        }

        RebuildPins();
    }

    /// <summary>An All apps folder changed: the All apps rows again.</summary>
    private void OnAllAppsFoldersChanged()
    {
        BuildAlphaChildren();
        ApplyFilter();
    }

    /// <summary>The pinned categories' ids, in order.</summary>
    private List<string> GroupIds()
    {
        var ids = new List<string>();
        foreach (PinGroup group in _host.StartPins.Groups)
        {
            ids.Add(group.Id);
        }

        return ids;
    }

    /// <summary>
    /// The pinned apps again, category by category in the user's order; each pin under the
    /// category it sits in (see PinStore). A category with no apps keeps its name and a note.
    /// </summary>
    private bool PinsReadOnly => _host.StartPins.IsReadOnlyBecauseOfBadFile;

    private bool FoldersReadOnly => _host.StartFolders.IsReadOnlyBecauseOfBadFile;

    private bool AllAppsFoldersReadOnly => _host.AllAppsFolders.IsReadOnlyBecauseOfBadFile;

    private void RebuildPins()
    {
        _pinTiles.Clear();
        _folderTiles.Clear();
        _pinSections.Clear();
        PinnedGroups.Children.Clear();

        if (_host.StartPins.IsReadOnlyBecauseOfBadFile
            || _host.StartFolders.IsReadOnlyBecauseOfBadFile
            || _host.AllAppsFolders.IsReadOnlyBecauseOfBadFile)
        {
            PinnedGroups.Children.Add(new TextBlock
            {
                Text = Strings.StartReadOnly,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                Opacity = 0.8,
            });
        }

        IReadOnlyList<PinGroup> groups = _host.StartPins.Groups;
        foreach (PinGroup group in groups)
        {
            PinSection section = CreatePinSection(group, groups.Count);
            _pinSections.Add(section);
            PinnedGroups.Children.Add(section.Panel);
        }

        foreach (PinnedApp pin in _host.StartPins.Pins)
        {
            _byPath.TryGetValue(pin.Path, out AppEntry? app);
            PinSection? section = _pinSections.Find(s => string.Equals(s.Group.Id, pin.Group, StringComparison.Ordinal))
                ?? (_pinSections.Count > 0 ? _pinSections[0] : null);
            section?.Tiles.Add(_pinTiles.Count);
            _pinTiles.Add((pin, CreatePinTile(pin, app)));
        }

        foreach (StartAppFolder folder in _host.StartFolders.Folders)
        {
            PinSection? folderSection = _pinSections.Find(s => string.Equals(s.Group.Id, folder.Group, StringComparison.Ordinal))
                ?? (_pinSections.Count > 0 ? _pinSections[0] : null);
            folderSection?.FolderTiles.Add(_folderTiles.Count);
            _folderTiles.Add((folder, CreateFolderTile(folder)));
        }

        ApplyFilter();
    }

    /// <summary>The category's name as shown: the user's, else "Pinned" (the first one before it is renamed).</summary>
    private static string NameOf(PinGroup group) => group.Name ?? Strings.StartPinned;

    /// <summary>
    /// One category: its name in capitals with a "..." button (on hover, always on touch
    /// devices; a right-click on the name does the same; a double-click renames), then its
    /// tiles four a row, or a note while it has none.
    /// </summary>
    private PinSection CreatePinSection(PinGroup group, int groupCount)
    {
        string name = NameOf(group);
        var title = new TextBlock
        {
            Text = Upper(name),
            Margin = new Thickness(4, 0, 0, 0),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            CharacterSpacing = 60,
            Opacity = 0.75,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        var more = new Button
        {
            Content = new FontIcon { Glyph = MoreGlyph, FontFamily = IconFont, FontSize = 12 },
            Width = 28,
            Height = 24,
            MinWidth = 0,
            MinHeight = 0,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(SmallRadius),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = _hasTouch ? 1 : 0,
        };
        AutomationProperties.SetName(more, Fmt.F(Strings.StartCategoryOptions, name));
        AutomationProperties.SetAutomationId(more, "StartCategoryMore_" + group.Id);
        ToolTipService.SetToolTip(more, Strings.MoreOptions);

        var header = new Grid { Height = 28, Background = new SolidColorBrush(Colors.Transparent) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(more, 1);
        header.Children.Add(title);
        header.Children.Add(more);

        var grid = new VariableSizedWrapGrid
        {
            ItemWidth = TileWidthDip + 4,
            ItemHeight = TileHeightDip + 4,
            MaximumRowsOrColumns = 4,
            Orientation = Orientation.Horizontal,
        };

        var empty = new TextBlock
        {
            Text = Strings.StartEmptyCategory,
            Margin = new Thickness(4, 2, 4, 6),
            FontSize = 12,
            Opacity = 0.6,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
        };

        var panel = new StackPanel { Spacing = 4 };
        panel.Children.Add(header);
        panel.Children.Add(grid);
        panel.Children.Add(empty);

        var section = new PinSection(group, panel, header, title, grid, empty);
        more.Click += (_, _) => ShowCategoryMenu(section, groupCount, more, new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight });
        header.ContextRequested += (_, e) =>
        {
            e.Handled = true;
            ShowCategoryMenu(section, groupCount, header, e.TryGetPosition(header, out Windows.Foundation.Point at)
                ? new FlyoutShowOptions { Position = at }
                : new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft });
        };
        title.DoubleTapped += (_, e) =>
        {
            e.Handled = true;
            if (!PinsReadOnly)
            {
                BeginRename(section);
            }
        };

        // "..." button: hover only (and while it has keyboard focus); always on touch devices.
        header.PointerEntered += (_, _) => more.Opacity = 1;
        header.PointerExited += (_, _) => more.Opacity = _hasTouch || more.FocusState != FocusState.Unfocused ? 1 : 0;
        more.GotFocus += (_, _) => more.Opacity = 1;
        more.LostFocus += (_, _) => more.Opacity = _hasTouch ? 1 : 0;
        return section;
    }

    /// <summary>A category's menu: rename, a new category below it, move it up or down, remove it (its apps move, nothing is unpinned).</summary>
    private void ShowCategoryMenu(PinSection section, int groupCount, FrameworkElement target, FlyoutShowOptions options)
    {
        try
        {
            string id = section.Group.Id;
            int index = _pinSections.IndexOf(section);
            var menu = new MenuFlyout { ShouldConstrainToRootBounds = false };
            menu.Items.Add(MenuItem(Strings.StartRenameCategory, RenameGlyph, () => BeginRename(section), enabled: !PinsReadOnly));
            menu.Items.Add(MenuItem(Strings.StartNewCategory, AddGlyph, () => AddCategory(id, null), enabled: !PinsReadOnly));
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(MenuItem(Strings.StartMoveUp, UpGlyph, () => _host.StartPins.MoveGroup(id, -1), enabled: !PinsReadOnly && index > 0));
            menu.Items.Add(MenuItem(Strings.StartMoveDown, DownGlyph, () => _host.StartPins.MoveGroup(id, 1), enabled: !PinsReadOnly && index >= 0 && index < groupCount - 1));
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(MenuItem(Strings.StartRemoveCategory, RemoveGlyph, () =>
            {
                if (_host.StartPins.RemoveGroup(id))
                {
                    Log.Info("Start: a category was removed; its apps moved to the one next to it.");
                }
            }, enabled: !PinsReadOnly && groupCount > 1));
            ShowPopup(menu, target, options);
        }
        catch (Exception ex)
        {
            Log.Error("Start: a category's menu could not be opened.", ex);
        }
    }

    /// <summary>A new category below <paramref name="afterId"/>, named "New category" and ready to rename; the pin moves into it when given.</summary>
    private void AddCategory(string afterId, PinnedApp? pin)
    {
        string id = _host.StartPins.AddGroup(Strings.StartNewCategory, afterId);
        if (pin is not null)
        {
            _host.StartPins.MoveToGroup(pin.Path, id);
        }

        // The list was built again on each change; the new category's name becomes a text box.
        PinSection? section = _pinSections.Find(s => string.Equals(s.Group.Id, id, StringComparison.Ordinal));
        if (section is not null)
        {
            BeginRename(section);
        }
    }

    /// <summary>
    /// The category's name becomes a text box (all selected): Enter or clicking away keeps the
    /// new name, Escape keeps the old one; an empty name gives back the default ("Pinned").
    /// </summary>
    private void BeginRename(PinSection section)
    {
        if (_query.Length > 0 || _tab != SearchTab.Apps)
        {
            return;
        }

        string before = NameOf(section.Group);
        var box = new TextBox
        {
            Text = before,
            MaxLength = CategoryNameMax,
            FontSize = 12,
            MinHeight = 0,
            Padding = new Thickness(6, 3, 6, 3),
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(box, Strings.StartCategoryName);
        AutomationProperties.SetAutomationId(box, "StartCategoryName");
        Grid.SetColumnSpan(box, 2);
        section.Title.Visibility = Visibility.Collapsed;
        section.Header.Children.Add(box);

        bool done = false;
        void Finish(bool keep)
        {
            if (done)
            {
                return;
            }

            done = true;
            string typed = box.Text.Trim();
            section.Header.Children.Remove(box);
            section.Title.Visibility = Visibility.Visible;
            if (keep && typed != before)
            {
                _host.StartPins.RenameGroup(section.Group.Id, typed);
            }
        }

        box.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter || e.Key == VirtualKey.Escape)
            {
                e.Handled = true;
                Finish(e.Key == VirtualKey.Enter);
            }
        };

        // Clicking away keeps the name, once the box has had the keyboard (a menu that just
        // closed hands the focus back first, so the box takes it a moment later).
        bool focused = false;
        box.GotFocus += (_, _) => focused = true;
        box.LostFocus += (_, _) =>
        {
            if (focused)
            {
                Finish(true);
            }
        };

        _renameTimer?.Stop();
        DispatcherQueueTimer later = DispatcherQueue.CreateTimer();
        _renameTimer = later;
        later.Interval = TimeSpan.FromMilliseconds(150);
        later.IsRepeating = false;
        later.Tick += (_, _) =>
        {
            if (!done)
            {
                box.Focus(FocusState.Programmatic);
                box.SelectAll();
            }
        };
        later.Start();
    }

    /// <summary>"Move to": the other categories, and a new one for this app.</summary>
    private MenuFlyoutSubItem MoveToMenu(PinnedApp pin)
    {
        var move = new MenuFlyoutSubItem { Text = Strings.StartMoveTo, Icon = MenuGlyph(MoveGlyph), IsEnabled = !PinsReadOnly };
        foreach (PinGroup group in _host.StartPins.Groups)
        {
            string id = group.Id;
            var item = new MenuFlyoutItem
            {
                Text = NameOf(group),
                IsEnabled = !string.Equals(id, pin.Group, StringComparison.Ordinal),
            };
            item.Click += (_, _) => _host.StartPins.MoveToGroup(pin.Path, id);
            move.Items.Add(item);
        }

        move.Items.Add(new MenuFlyoutSeparator());
        move.Items.Add(MenuItem(Strings.StartNewCategory, AddGlyph, () => AddCategory(pin.Group ?? string.Empty, pin)));
        return move;
    }

    /// <summary>"Add to folder": the folders there are, then a new one for this app.</summary>
    private MenuFlyoutSubItem AddToFolderMenu(PinnedApp pin)
    {
        var add = new MenuFlyoutSubItem { Text = Strings.StartAddToFolder, Icon = MenuGlyph(FolderGlyph), IsEnabled = !PinsReadOnly && !FoldersReadOnly };
        foreach (StartAppFolder folder in _host.StartFolders.Folders)
        {
            string id = folder.Id;
            add.Items.Add(MenuItem(folder.Name, FolderGlyph, () =>
            {
                _host.StartPins.Unpin(pin.Path);
                _host.StartFolders.AddApp(id, pin);
            }));
        }

        if (_host.StartFolders.Folders.Count > 0)
        {
            add.Items.Add(new MenuFlyoutSeparator());
        }

        add.Items.Add(MenuItem(Strings.StartNewFolder, AddGlyph, () => CreateFolderForApp(pin)));
        return add;
    }

    /// <summary>"Add to folder" for All apps: the folders there are, then a new one for this app. Pinned is untouched.</summary>
    private MenuFlyoutSubItem AddToAllAppsFolderMenu(PinnedApp pin)
    {
        var add = new MenuFlyoutSubItem { Text = Strings.StartAddToFolder, Icon = MenuGlyph(FolderGlyph), IsEnabled = !AllAppsFoldersReadOnly };
        foreach (AllAppsFolder folder in _host.AllAppsFolders.Folders)
        {
            string id = folder.Id;
            add.Items.Add(MenuItem(folder.Name, FolderGlyph, () => _host.AllAppsFolders.AddApp(id, pin)));
        }

        if (_host.AllAppsFolders.Folders.Count > 0)
        {
            add.Items.Add(new MenuFlyoutSeparator());
        }

        add.Items.Add(MenuItem(Strings.StartNewFolder, AddGlyph, () => CreateAllAppsFolderForApp(pin)));
        return add;
    }

    /// <summary>A new All apps folder with this one app, opened and ready to rename. Pinned is untouched.</summary>
    private void CreateAllAppsFolderForApp(PinnedApp pin)
    {
        string id = _host.AllAppsFolders.CreateFolder(Strings.StartNewFolder, new[] { pin });
        if (_host.AllAppsFolders.Folder(id) is AllAppsFolder folder)
        {
            // The row has to be on screen for the rename box: a search hides it.
            SearchInput.Text = string.Empty;
            _expandedFolders.Add(id);
            BuildAlphaChildren();
            ApplyFilter();
            BeginAllAppsFolderRename(folder);
        }
    }

    /// <summary>A new folder with this one app, in the app's category (or the first), opened and ready to rename.</summary>
    private void CreateFolderForApp(PinnedApp pin)
    {
        string group = GroupOfPin(pin.Path);
        _host.StartPins.Unpin(pin.Path);
        string id = _host.StartFolders.CreateFolder(Strings.StartNewFolder, group, new[] { pin });
        if (_host.StartFolders.Folder(id) is StartAppFolder folder)
        {
            ShowFolderView(folder);
            BeginFolderRename(folder);
        }
    }

    /// <summary>A new folder with both apps, in the target's category; both leave Pinned. Opened and ready to rename.</summary>
    private void CreateFolderFromPins(PinnedApp target, PinnedApp dragged)
    {
        string group = GroupOfPin(target.Path);
        TakeFromFolder(dragged.Path);
        _host.StartPins.Unpin(target.Path);
        _host.StartPins.Unpin(dragged.Path);
        string id = _host.StartFolders.CreateFolder(Strings.StartNewFolder, group, new[] { target, dragged });
        if (_host.StartFolders.Folder(id) is StartAppFolder folder)
        {
            ShowFolderView(folder);
            BeginFolderRename(folder);
        }
    }

    /// <summary>The category a pinned app sits in, or the first one.</summary>
    private string GroupOfPin(string path)
    {
        foreach (PinnedApp pin in _host.StartPins.Pins)
        {
            if (string.Equals(pin.Path, path, StringComparison.OrdinalIgnoreCase) && pin.Group is string group)
            {
                return group;
            }
        }

        return _host.StartPins.Groups.Count > 0 ? _host.StartPins.Groups[0].Id : string.Empty;
    }

    /// <summary>Takes an app out of its folder, if it is in one (a pin or a move to another folder).</summary>
    private void TakeFromFolder(string path)
    {
        if (_host.StartFolders.FolderOf(path) is StartAppFolder folder)
        {
            _host.StartFolders.RemoveApp(folder.Id, path);
        }
    }

    /// <summary>Out of its folder and back to Pinned, at the end of the folder's category.</summary>
    private void RemoveFromFolder(string path)
    {
        StartAppFolder? folder = _host.StartFolders.FolderOf(path);
        if (folder is null)
        {
            return;
        }

        PinnedApp? member = folder.Apps.Find(a => string.Equals(a.Path, path, StringComparison.OrdinalIgnoreCase));
        if (member is null)
        {
            return;
        }

        _host.StartFolders.RemoveApp(folder.Id, path);
        _host.StartPins.PlaceInGroup(member, folder.Group, int.MaxValue);
    }

    /// <summary>Its apps go back to Pinned in the folder's category; the folder goes.</summary>
    private void RemoveFolder(StartAppFolder folder)
    {
        foreach (PinnedApp member in folder.Apps)
        {
            _host.StartPins.PlaceInGroup(member, folder.Group, int.MaxValue);
        }

        _host.StartFolders.RemoveFolder(folder.Id);
    }

    /// <summary>Out of its All apps folder; the app is back in the flat list by itself.</summary>
    private void RemoveFromAllAppsFolder(string path)
    {
        if (_host.AllAppsFolders.FolderOf(path) is AllAppsFolder folder)
        {
            _host.AllAppsFolders.RemoveApp(folder.Id, path);
        }
    }

    /// <summary>Its apps go back to the flat All apps list by themselves; the folder goes.</summary>
    private void RemoveAllAppsFolder(AllAppsFolder folder)
    {
        _host.AllAppsFolders.RemoveFolder(folder.Id);
    }

    private Grid CreatePinTile(PinnedApp pin, AppEntry? app)
    {
        var content = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        content.Children.Add(CreateIcon(app?.Key ?? pin.Path, app, pin.AppId is null ? pin.Path : null, TileIconDip));
        content.Children.Add(new TextBlock
        {
            Text = pin.Name,
            FontSize = 12,
            MaxLines = 2,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        });

        var main = new Button
        {
            Content = content,
            Width = TileWidthDip,
            Height = TileHeightDip,
            MinWidth = 0,
            MinHeight = 0,
            Padding = new Thickness(2, 8, 2, 2),
            CornerRadius = new CornerRadius(MediumRadius),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Top,
        };
        AutomationProperties.SetName(main, pin.Name);
        AutomationProperties.SetAutomationId(main, "StartPin_" + pin.Path);
        main.Click += (_, _) =>
        {
            if (app is not null)
            {
                LaunchApp(app, pin.LaunchTarget);
            }
            else
            {
                LaunchAndClose(pin.LaunchTarget);
            }
        };

        var unpin = new Button
        {
            Content = new FontIcon { Glyph = UnpinGlyph, FontFamily = IconFont, FontSize = 10 },
            Width = 20,
            Height = 20,
            MinWidth = 0,
            MinHeight = 0,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(SmallRadius),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Opacity = _hasTouch ? 1 : 0,
        };
        AutomationProperties.SetName(unpin, Fmt.F(Strings.UnpinXFromStart, pin.Name));
        AutomationProperties.SetAutomationId(unpin, "StartUnpin_" + pin.Path);
        ToolTipService.SetToolTip(unpin, Strings.UnpinFromStart);
        unpin.Click += (_, _) => _host.StartPins.Unpin(pin.Path);

        // Right-click: the same menu as in All apps (for apps still in the app list), then
        // "Move to"; for an app no longer listed, "Move to" and Unpin.
        main.ContextRequested += (_, e) =>
        {
            e.Handled = true;
            try
            {
                MenuFlyout menu;
                if (app is not null)
                {
                    menu = _actions.AppMenu(app, () => AskUninstallFromPin(app), ListIconPixels / 2);
                    menu.Items.Insert(0, new MenuFlyoutSeparator());
                    menu.Items.Insert(0, MoveToMenu(pin));
                    menu.Items.Insert(1, AddToFolderMenu(pin));
                }
                else
                {
                    menu = new MenuFlyout { ShouldConstrainToRootBounds = false };
                    menu.Items.Add(MoveToMenu(pin));
                    menu.Items.Add(AddToFolderMenu(pin));
                    menu.Items.Add(MenuItem(Strings.UnpinFromStart, UnpinMenuGlyph, () => _host.StartPins.Unpin(pin.Path)));
                }

                ShowPopup(menu, main, e.TryGetPosition(main, out Windows.Foundation.Point at)
                    ? new FlyoutShowOptions { Position = at }
                    : new FlyoutShowOptions { Placement = FlyoutPlacementMode.Bottom });
            }
            catch (Exception ex)
            {
                Log.Error("Start: the menu for " + pin.Name + " could not be opened.", ex);
            }
        };

        var tile = new Grid { Width = TileWidthDip, Height = TileHeightDip };
        tile.Children.Add(main);
        tile.Children.Add(unpin);
        AttachDrag(main, tile, pin, app, fromPins: true);

        // Unpin button: hover only (and while it has keyboard focus); always on touch devices.
        tile.PointerEntered += (_, _) => unpin.Opacity = 1;
        tile.PointerExited += (_, _) => unpin.Opacity = _hasTouch || unpin.FocusState != FocusState.Unfocused ? 1 : 0;
        unpin.GotFocus += (_, _) => unpin.Opacity = 1;
        unpin.LostFocus += (_, _) => unpin.Opacity = _hasTouch ? 1 : 0;

        return tile;
    }

    /// <summary>
    /// One folder as a tile: its first four apps as small icons, then its name. A click opens
    /// the folder; a right-click renames or removes it. Not draggable yet.
    /// </summary>
    private Grid CreateFolderTile(StartAppFolder folder)
    {
        var minis = new Grid
        {
            Width = 44,
            Height = 44,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        minis.RowDefinitions.Add(new RowDefinition { Height = new GridLength(22) });
        minis.RowDefinitions.Add(new RowDefinition { Height = new GridLength(22) });
        minis.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
        minis.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });

        int shown = 0;
        foreach (PinnedApp member in folder.Apps)
        {
            if (shown >= 4)
            {
                break;
            }

            _byPath.TryGetValue(member.Path, out AppEntry? app);
            FrameworkElement icon = CreateIcon(app?.Key ?? member.Path, app, member.AppId is null ? member.Path : null, FolderMiniIconDip);
            Grid.SetRow(icon, shown / 2);
            Grid.SetColumn(icon, shown % 2);
            minis.Children.Add(icon);
            shown++;
        }

        var content = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        content.Children.Add(minis);
        content.Children.Add(new TextBlock
        {
            Text = folder.Name,
            FontSize = 12,
            MaxLines = 2,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        });

        var main = new Button
        {
            Content = content,
            Width = TileWidthDip,
            Height = TileHeightDip,
            MinWidth = 0,
            MinHeight = 0,
            Padding = new Thickness(2, 8, 2, 2),
            CornerRadius = new CornerRadius(MediumRadius),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Top,
        };
        AutomationProperties.SetName(main, folder.Name);
        AutomationProperties.SetAutomationId(main, "StartPinFolder_" + folder.Id);
        main.Click += (_, _) => ShowFolderView(folder);
        main.ContextRequested += (_, e) =>
        {
            e.Handled = true;
            ShowFolderMenu(folder, main, e.TryGetPosition(main, out Windows.Foundation.Point at)
                ? new FlyoutShowOptions { Position = at }
                : new FlyoutShowOptions { Placement = FlyoutPlacementMode.Bottom });
        };

        var tile = new Grid { Width = TileWidthDip, Height = TileHeightDip };
        tile.Children.Add(main);
        return tile;
    }

    /// <summary>A folder's menu: rename, remove it (its apps go back to Pinned).</summary>
    private void ShowFolderMenu(StartAppFolder folder, FrameworkElement target, FlyoutShowOptions options)
    {
        try
        {
            var menu = new MenuFlyout { ShouldConstrainToRootBounds = false };
            menu.Items.Add(MenuItem(Strings.StartRenameCategory, RenameGlyph, () => BeginFolderRename(folder), enabled: !FoldersReadOnly));
            menu.Items.Add(MenuItem(Strings.StartRemoveFolder, RemoveGlyph, () => RemoveFolder(folder), enabled: !FoldersReadOnly && !PinsReadOnly));
            ShowPopup(menu, target, options);
        }
        catch (Exception ex)
        {
            Log.Error("Start: a folder's menu could not be opened.", ex);
        }
    }

    /// <summary>An All apps folder's menu: rename, remove it (its apps go back to the flat list).</summary>
    private void ShowFolderMenu(AllAppsFolder folder, FrameworkElement target, FlyoutShowOptions options)
    {
        try
        {
            var menu = new MenuFlyout { ShouldConstrainToRootBounds = false };
            menu.Items.Add(MenuItem(Strings.StartRenameCategory, RenameGlyph, () => BeginAllAppsFolderRename(folder), enabled: !AllAppsFoldersReadOnly));
            menu.Items.Add(MenuItem(Strings.StartRemoveFolder, RemoveGlyph, () => RemoveAllAppsFolder(folder), enabled: !AllAppsFoldersReadOnly));
            ShowPopup(menu, target, options);
        }
        catch (Exception ex)
        {
            Log.Error("Start: a folder's menu could not be opened.", ex);
        }
    }

    /// <summary>One folder open in the pinned box: back, its name, its apps as tiles.</summary>
    private void ShowFolderView(StartAppFolder folder)
    {
        _openFolder = folder;
        BuildFolderView(folder);
        PinnedContent.Visibility = Visibility.Collapsed;
        FolderView.Visibility = Visibility.Visible;
    }

    private void HideFolderView()
    {
        if (_openFolder is null)
        {
            return;
        }

        _openFolder = null;
        _folderNameText = null;
        _folderHeader = null;
        FolderView.Children.Clear();
        FolderView.Visibility = Visibility.Collapsed;
        PinnedContent.Visibility = Visibility.Visible;
    }

    private void BuildFolderView(StartAppFolder folder)
    {
        FolderView.Children.Clear();

        var back = new Button
        {
            Content = new FontIcon { Glyph = ((char)BackGlyph).ToString(), FontFamily = IconFont, FontSize = 12 },
            Width = 28,
            Height = 28,
            MinWidth = 0,
            MinHeight = 0,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(SmallRadius),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(back, Strings.QsBack);
        AutomationProperties.SetAutomationId(back, "StartFolderBack");
        ToolTipService.SetToolTip(back, Strings.QsBack);
        back.Click += (_, _) => HideFolderView();

        var name = new TextBlock
        {
            Text = folder.Name,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        _folderNameText = name;

        var more = new Button
        {
            Content = new FontIcon { Glyph = MoreGlyph, FontFamily = IconFont, FontSize = 12 },
            Width = 28,
            Height = 28,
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
        AutomationProperties.SetAutomationId(more, "StartFolderViewMore");
        ToolTipService.SetToolTip(more, Strings.MoreOptions);
        more.Click += (_, _) => ShowFolderMenu(folder, more, new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight });

        var header = new Grid { Height = 32, ColumnSpacing = 4 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(name, 1);
        Grid.SetColumn(more, 2);
        header.Children.Add(back);
        header.Children.Add(name);
        header.Children.Add(more);
        _folderHeader = header;

        // "..." button: hover only (and while it has keyboard focus); always on touch devices.
        header.PointerEntered += (_, _) => more.Opacity = 1;
        header.PointerExited += (_, _) => more.Opacity = _hasTouch || more.FocusState != FocusState.Unfocused ? 1 : 0;
        more.GotFocus += (_, _) => more.Opacity = 1;
        more.LostFocus += (_, _) => more.Opacity = _hasTouch ? 1 : 0;

        var grid = new VariableSizedWrapGrid
        {
            ItemWidth = TileWidthDip + 4,
            ItemHeight = TileHeightDip + 4,
            MaximumRowsOrColumns = 4,
            Orientation = Orientation.Horizontal,
        };
        foreach (PinnedApp member in folder.Apps)
        {
            _byPath.TryGetValue(member.Path, out AppEntry? app);
            grid.Children.Add(CreateFolderMemberTile(member, app));
        }

        var panel = new Grid { RowSpacing = 8 };
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        panel.Children.Add(header);
        var scroller = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        ScrollbarAutoHide.Attach(scroller);
        scroller.Content = grid;
        Grid.SetRow(scroller, 1);
        panel.Children.Add(scroller);
        FolderView.Children.Add(panel);
    }

    /// <summary>One app inside an open folder: as a pin tile, but its menu takes it out of the folder instead of pinning it.</summary>
    private Grid CreateFolderMemberTile(PinnedApp member, AppEntry? app)
    {
        var content = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        content.Children.Add(CreateIcon(app?.Key ?? member.Path, app, member.AppId is null ? member.Path : null, TileIconDip));
        content.Children.Add(new TextBlock
        {
            Text = member.Name,
            FontSize = 12,
            MaxLines = 2,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        });

        var main = new Button
        {
            Content = content,
            Width = TileWidthDip,
            Height = TileHeightDip,
            MinWidth = 0,
            MinHeight = 0,
            Padding = new Thickness(2, 8, 2, 2),
            CornerRadius = new CornerRadius(MediumRadius),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Top,
        };
        AutomationProperties.SetName(main, member.Name);
        AutomationProperties.SetAutomationId(main, "StartMember_" + member.Path);
        main.Click += (_, _) =>
        {
            if (app is not null)
            {
                LaunchApp(app, member.LaunchTarget);
            }
            else
            {
                LaunchAndClose(member.LaunchTarget);
            }
        };
        main.ContextRequested += (_, e) =>
        {
            e.Handled = true;
            try
            {
                MenuFlyout menu;
                if (app is not null)
                {
                    menu = _actions.AppMenu(app, () => AskUninstallFromPin(app), ListIconPixels / 2);
                    // In a folder: the pin toggle becomes "Remove from folder" (back to Pinned).
                    menu.Items[0] = MenuItem(Strings.StartRemoveFromFolder, FolderGlyph, () => RemoveFromFolder(member.Path), enabled: !FoldersReadOnly && !PinsReadOnly);
                }
                else
                {
                    menu = new MenuFlyout { ShouldConstrainToRootBounds = false };
                    menu.Items.Add(MenuItem(Strings.StartRemoveFromFolder, FolderGlyph, () => RemoveFromFolder(member.Path), enabled: !FoldersReadOnly && !PinsReadOnly));
                }

                ShowPopup(menu, main, e.TryGetPosition(main, out Windows.Foundation.Point at)
                    ? new FlyoutShowOptions { Position = at }
                    : new FlyoutShowOptions { Placement = FlyoutPlacementMode.Bottom });
            }
            catch (Exception ex)
            {
                Log.Error("Start: the menu for " + member.Name + " could not be opened.", ex);
            }
        };

        var tile = new Grid { Width = TileWidthDip, Height = TileHeightDip };
        tile.Children.Add(main);
        return tile;
    }

    /// <summary>
    /// The open folder's name becomes a text box (all selected): Enter or clicking away keeps
    /// the new name, Escape keeps the old one; an empty name keeps the old one too.
    /// </summary>
    private void BeginFolderRename(StartAppFolder folder)
    {
        if (_folderNameText is null || _folderHeader is null || _openFolder is null
            || !string.Equals(_openFolder.Id, folder.Id, StringComparison.Ordinal))
        {
            return;
        }

        string before = folder.Name;

        // Kept here: closing the folder view clears the fields before the box loses focus.
        Grid header = _folderHeader;
        TextBlock nameText = _folderNameText;
        var box = new TextBox
        {
            Text = before,
            MaxLength = CategoryNameMax,
            FontSize = 14,
            MinHeight = 0,
            Padding = new Thickness(6, 3, 6, 3),
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(box, Strings.StartFolderName);
        AutomationProperties.SetAutomationId(box, "StartFolderRename");
        Grid.SetColumn(box, 1);
        nameText.Visibility = Visibility.Collapsed;
        header.Children.Add(box);

        bool done = false;
        void Finish(bool keep)
        {
            if (done)
            {
                return;
            }

            done = true;
            string typed = box.Text.Trim();
            header.Children.Remove(box);
            nameText.Visibility = Visibility.Visible;
            if (keep && typed.Length > 0 && typed != before)
            {
                _host.StartFolders.RenameFolder(folder.Id, typed);
            }
        }

        box.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter || e.Key == VirtualKey.Escape)
            {
                e.Handled = true;
                Finish(e.Key == VirtualKey.Enter);
            }
        };

        // Clicking away keeps the name, once the box has had the keyboard (a menu that just
        // closed hands the focus back first, so the box takes it a moment later).
        bool focused = false;
        box.GotFocus += (_, _) => focused = true;
        box.LostFocus += (_, _) =>
        {
            if (focused)
            {
                Finish(true);
            }
        };

        _renameTimer?.Stop();
        DispatcherQueueTimer later = DispatcherQueue.CreateTimer();
        _renameTimer = later;
        later.Interval = TimeSpan.FromMilliseconds(150);
        later.IsRepeating = false;
        later.Tick += (_, _) =>
        {
            if (!done)
            {
                box.Focus(FocusState.Programmatic);
                box.SelectAll();
            }
        };
        later.Start();
    }

    /// <summary>
    /// An All apps folder row's name becomes a text box (all selected): Enter or clicking
    /// away keeps the new name, Escape keeps the old one; an empty name keeps the old one too.
    /// </summary>
    private void BeginAllAppsFolderRename(AllAppsFolder folder)
    {
        if (!_folderRowNameBlocks.TryGetValue(folder.Id, out TextBlock? nameBlock)
            || nameBlock.Parent is not StackPanel texts)
        {
            return;
        }

        string before = folder.Name;
        var box = new TextBox
        {
            Text = before,
            MaxLength = CategoryNameMax,
            FontSize = 14,
            MinHeight = 0,
            MinWidth = 160,
            Padding = new Thickness(6, 3, 6, 3),
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(box, Strings.StartFolderName);
        AutomationProperties.SetAutomationId(box, "StartAllFolderRename");
        int at = texts.Children.IndexOf(nameBlock);
        nameBlock.Visibility = Visibility.Collapsed;
        texts.Children.Insert(at, box);

        bool done = false;
        void Finish(bool keep)
        {
            if (done)
            {
                return;
            }

            done = true;
            string typed = box.Text.Trim();
            texts.Children.Remove(box);
            nameBlock.Visibility = Visibility.Visible;
            if (keep && typed.Length > 0 && typed != before)
            {
                _host.AllAppsFolders.RenameFolder(folder.Id, typed);
            }
        }

        box.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter || e.Key == VirtualKey.Escape)
            {
                e.Handled = true;
                Finish(e.Key == VirtualKey.Enter);
            }
        };

        // Clicking away keeps the name, once the box has had the keyboard (a menu that just
        // closed hands the focus back first, so the box takes it a moment later).
        bool focused = false;
        box.GotFocus += (_, _) => focused = true;
        box.LostFocus += (_, _) =>
        {
            if (focused)
            {
                Finish(true);
            }
        };

        _renameTimer?.Stop();
        DispatcherQueueTimer later = DispatcherQueue.CreateTimer();
        _renameTimer = later;
        later.Interval = TimeSpan.FromMilliseconds(150);
        later.IsRepeating = false;
        later.Tick += (_, _) =>
        {
            if (!done)
            {
                box.Focus(FocusState.Programmatic);
                box.SelectAll();
            }
        };
        later.Start();
    }
}
