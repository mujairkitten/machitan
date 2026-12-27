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

// Part of the Start menu (StartMenuWindow.xaml.cs): the search box, its tabs, file results and actions.
public sealed partial class StartMenuWindow
{
    // ---------------------------------------------------------------- search

    private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_strippingPrefix)
        {
            // New text, new auto-jump decision. A tab the auto-jump picked goes
            // back to Apps first, so a query that now matches an app shows it;
            // a tab Sam picked himself stays. Clearing the box is the normal state.
            _autoJumpDone = false;
            string text = SearchInput.Text.Trim();
            bool prefixed = text.StartsWith("files:", StringComparison.OrdinalIgnoreCase)
                || text.StartsWith("apps:", StringComparison.OrdinalIgnoreCase)
                || text.StartsWith("settings:", StringComparison.OrdinalIgnoreCase);
            if (text.Length == 0 || (_autoJumped && !prefixed))
            {
                _tab = SearchTab.Apps;
                _autoJumped = false;
            }
        }

        ParseQuery();
        ApplyFilter();

        if (_tab == SearchTab.Files)
        {
            _fileTimer.Stop();
            _fileTimer.Start();
        }
        else
        {
            _fileSearch?.Cancel();
        }
    }

    private void OnSearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
        {
            return;
        }

        e.Handled = true;
        ItemCollection items = _tab switch
        {
            SearchTab.Files => FilesList.Items,
            SearchTab.Settings => SettingsList.Items,
            _ => AppsList.Items,
        };
        foreach (object item in items)
        {
            if (item is not FrameworkElement element || element.Visibility != Visibility.Visible)
            {
                continue;
            }

            // The Most used rows sit at the top of the same list, but Enter has always
            // launched the first All apps row, not the first Most used one.
            if (_mostUsedRows is not null && _mostUsedRows.Contains(element))
            {
                continue;
            }

            if (element.Tag is AppEntry app)
            {
                LaunchApp(app, app.LaunchTarget);
                return;
            }

            if (element.Tag is SearchAction action)
            {
                RunSearchAction(action);
                return;
            }

            if (element.Tag is string target)
            {
                LaunchAndClose(target);
                return;
            }
        }
    }

    private void ParseQuery()
    {
        string text = SearchInput.Text.Trim();
        _appsOnly = false;
        if (text.StartsWith("files:", StringComparison.OrdinalIgnoreCase))
        {
            _tab = SearchTab.Files;
            _autoJumped = false;
            _query = text.Substring("files:".Length).Trim();
        }
        else if (text.StartsWith("settings:", StringComparison.OrdinalIgnoreCase))
        {
            _tab = SearchTab.Settings;
            _autoJumped = false;
            _query = text.Substring("settings:".Length).Trim();
        }
        else if (text.StartsWith("apps:", StringComparison.OrdinalIgnoreCase))
        {
            _tab = SearchTab.Apps;
            _autoJumped = false;
            _appsOnly = true;
            _query = text.Substring("apps:".Length).Trim();
        }
        else
        {
            // No prefix: the query runs in whichever tab is selected.
            _query = text;
        }
    }

    /// <summary>A search tab was clicked: the same query runs in that tab.</summary>
    private void OnAppsTabClicked(object sender, RoutedEventArgs e) => SwitchTab(SearchTab.Apps);

    private void OnFilesTabClicked(object sender, RoutedEventArgs e) => SwitchTab(SearchTab.Files);

    private void OnSettingsTabClicked(object sender, RoutedEventArgs e) => SwitchTab(SearchTab.Settings);

    /// <summary>Sam picked a tab himself: the auto-jump does not override it for this query.</summary>
    private void SwitchTab(SearchTab tab)
    {
        _tab = tab;
        _autoJumped = false;
        _autoJumpDone = true;
        _appsOnly = false;
        string text = SearchInput.Text.Trim();
        if (text.StartsWith("files:", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("apps:", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("settings:", StringComparison.OrdinalIgnoreCase))
        {
            // A prefix in the box would snap the tab back on the next keystroke: show the query alone.
            _strippingPrefix = true;
            try
            {
                SearchInput.Text = _query;
            }
            finally
            {
                _strippingPrefix = false;
            }

            return;
        }

        ApplyFilter();
        if (_tab == SearchTab.Files)
        {
            _fileTimer.Stop();
            _fileTimer.Start();
        }
        else
        {
            _fileSearch?.Cancel();
        }
    }

    private const int NoMatch = SearchRank.NoMatch;

    /// <summary>The query prepared for ranking, rebuilt with each filter pass (see ApplyFilter).</summary>
    private SearchRank.Query _rankQuery;

    /// <summary>How well a name fits what was typed (see SearchRank; shared with the bar's search box).</summary>
    private int Rank(string name) => SearchRank.Of(name, in _rankQuery);

    /// <summary>Best fit first; equal fits keep their usual order (pin order, or A to Z).</summary>
    private static int ByRank((int Rank, int Index) a, (int Rank, int Index) b)
    {
        return a.Rank != b.Rank ? a.Rank.CompareTo(b.Rank) : a.Index.CompareTo(b.Index);
    }

    /// <summary>
    /// Shows the pins in their categories and All apps under their letters, or, while
    /// searching, only the matches best first (or the file results), with honest empty states.
    /// </summary>
    private void ApplyFilter()
    {
        _rankQuery = SearchRank.Prepare(_query);

        // A tile sits either in its category or in the search results, never both.
        PinnedPanel.Children.Clear();
        foreach (PinSection section in _pinSections)
        {
            section.TileGrid.Children.Clear();
        }

        bool searching = _query.Length > 0 || _tab != SearchTab.Apps;
        SearchTabs.Visibility = searching ? Visibility.Visible : Visibility.Collapsed;
        UpdateTabLook();
        PinnedHeader.Visibility = searching ? Visibility.Visible : Visibility.Collapsed;
        bool noPins = _pinTiles.Count == 0 && _folderTiles.Count == 0 && _drag is null;
        PinnedGroups.Visibility = searching || noPins ? Visibility.Collapsed : Visibility.Visible;
        PinnedPanel.Visibility = searching ? Visibility.Visible : Visibility.Collapsed;
        if (searching)
        {
            var pins = new List<(int Rank, int Index)>();
            for (int i = 0; i < _pinTiles.Count; i++)
            {
                int rank = Rank(_pinTiles[i].Pin.Name);
                if (rank != NoMatch)
                {
                    pins.Add((rank, i));
                }
            }

            pins.Sort(ByRank);
            foreach (var (_, index) in pins)
            {
                PinnedPanel.Children.Add(_pinTiles[index].Tile);
            }

            var folderMatches = new List<(int Rank, int Index)>();
            for (int i = 0; i < _folderTiles.Count; i++)
            {
                int rank = Rank(_folderTiles[i].Folder.Name);
                if (rank != NoMatch)
                {
                    folderMatches.Add((rank, i));
                }
            }

            folderMatches.Sort(ByRank);
            foreach (var (_, index) in folderMatches)
            {
                PinnedPanel.Children.Add(_folderTiles[index].Tile);
            }
        }
        else
        {
            foreach (PinSection section in _pinSections)
            {
                foreach (int index in section.Tiles)
                {
                    section.TileGrid.Children.Add(_pinTiles[index].Tile);
                }

                foreach (int index in section.FolderTiles)
                {
                    section.TileGrid.Children.Add(_folderTiles[index].Tile);
                }

                section.Empty.Visibility = section.Tiles.Count == 0 && section.FolderTiles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        if (noPins)
        {
            ShowNote(PinnedEmpty, Strings.StartNoPins);
        }
        else if (searching && PinnedPanel.Children.Count == 0)
        {
            ShowNote(PinnedEmpty, Strings.StartNoPinMatch);
        }
        else
        {
            PinnedEmpty.Visibility = Visibility.Collapsed;
        }

        if (searching)
        {
            HideLetterGrid();
            HideFolderView();
        }

        if (_tab == SearchTab.Files)
        {
            AppsHeader.Text = Upper(Strings.SearchFiles);
            AppsList.Visibility = Visibility.Collapsed;
            FilesList.Visibility = Visibility.Visible;
            SettingsList.Visibility = Visibility.Collapsed;
            FilesTimedOutNote.Visibility = Visibility.Collapsed;
            if (_query.Length < 2)
            {
                FilesList.Items.Clear();
                ShowPreview(null);
                ShowAppsNote(Strings.StartFilesHint, showFilesAction: false);
            }
            else
            {
                // Old results belong to the last query or tab: drop them now, the new
                // search fills the list when it lands (RunFileSearchAsync shows the same note).
                FilesList.Items.Clear();
                ShowPreview(null);
                ShowAppsNote(Strings.SearchSearchingFiles, showFilesAction: false);
            }

            return;
        }

        if (_tab == SearchTab.Settings)
        {
            AppsHeader.Text = Upper(Strings.SearchSettings);
            AppsList.Visibility = Visibility.Collapsed;
            FilesList.Visibility = Visibility.Collapsed;
            SettingsList.Visibility = Visibility.Visible;
            ShowPreview(null);
            FilesTimedOutNote.Visibility = Visibility.Collapsed;

            // Every setting that fits, Machitan's and Windows', in Find's ranked order.
            var wantedSettings = new List<UIElement>();
            if (_query.Length > 0)
            {
                foreach ((int _, SearchAction action) in SearchActions.Find(_host, _query))
                {
                    if (action.IsSetting || action.IsMachitanPage)
                    {
                        wantedSettings.Add(ActionRow(action));
                    }
                }
            }

            bool sameSettings = SettingsList.Items.Count == wantedSettings.Count;
            for (int i = 0; sameSettings && i < wantedSettings.Count; i++)
            {
                sameSettings = ReferenceEquals(SettingsList.Items[i], wantedSettings[i]);
            }

            if (!sameSettings)
            {
                SettingsList.Items.Clear();
                foreach (UIElement child in wantedSettings)
                {
                    SettingsList.Items.Add(child);
                }
            }

            if (_query.Length > 0 && wantedSettings.Count == 0)
            {
                ShowAppsNote(Strings.SearchNothingMatches, showFilesAction: false);
            }
            else
            {
                HideAppsNote();
            }

            return;
        }

        ShowPreview(null);
        FilesTimedOutNote.Visibility = Visibility.Collapsed;

        AppsHeader.Text = Upper(_query.Length == 0 ? Strings.StartAllApps : Strings.StartResults);
        AppsList.Visibility = Visibility.Visible;
        FilesList.Visibility = Visibility.Collapsed;
        SettingsList.Visibility = Visibility.Collapsed;

        int shown = 0;
        var wanted = new List<UIElement>();
        if (_query.Length == 0)
        {
            // A to Z under the letters, Most used first (its rows keep the fold state
            // ApplyMostUsedFold gave them).
            foreach (AppRow row in _appRows)
            {
                row.Row.Visibility = Visibility.Visible;
            }

            shown = _appRows.Count;
            if (_mostUsedShown)
            {
                if (_mostUsedHeader is not null)
                {
                    wanted.Add(_mostUsedHeader);
                }

                if (_mostUsedRows is not null)
                {
                    wanted.AddRange(_mostUsedRows);
                }
            }

            wanted.AddRange(_alphaChildren);
        }
        else
        {
            var order = new List<(int Rank, int Index)>(_appRows.Count);
            for (int i = 0; i < _appRows.Count; i++)
            {
                AppRow row = _appRows[i];
                int rank = Rank(row.App.Name);
                bool match = rank != NoMatch;
                row.Row.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
                if (match)
                {
                    shown++;
                    order.Add((rank, i));
                }
            }

            // The actions among them (not with "apps:"), ranked the same way; on equal fits the apps come first.
            // Settings live in their own tab now, so setting and Machitan-page actions
            // stay out of this list; the rest (calculator, lock, power) stay.
            var actionRows = new List<Button>();
            bool settingMatches = false;
            if (!_appsOnly)
            {
                foreach ((int rank, SearchAction action) in SearchActions.Find(_host, _query))
                {
                    if (action.IsSetting || action.IsMachitanPage)
                    {
                        settingMatches = true;
                        continue;
                    }

                    order.Add((rank, _appRows.Count + actionRows.Count));
                    actionRows.Add(ActionRow(action));
                }

                shown += actionRows.Count;
            }

            // A plain query that matched no app and no action jumps once: to
            // Settings when a setting fits, else to Files. Typing again starts
            // the decision over (OnSearchTextChanged); a tab Sam clicked is kept.
            if (shown == 0 && !_appsOnly && !_autoJumpDone && _host.Catalog.IsReady)
            {
                _autoJumpDone = true;
                _autoJumped = true;
                _tab = settingMatches ? SearchTab.Settings : SearchTab.Files;
                ApplyFilter();
                if (_tab == SearchTab.Files)
                {
                    _fileTimer.Stop();
                    _fileTimer.Start();
                }
                else
                {
                    _fileSearch?.Cancel();
                }

                return;
            }

            // Best fit at the top (Enter opens the first one), no letters.
            order.Sort(ByRank);
            foreach (var (_, index) in order)
            {
                wanted.Add(index < _appRows.Count ? (UIElement)_appRows[index].Row : actionRows[index - _appRows.Count]);
            }
        }

        // Rows are moved only when the order changes.
        bool sameOrder = AppsList.Items.Count == wanted.Count;
        for (int i = 0; sameOrder && i < wanted.Count; i++)
        {
            sameOrder = ReferenceEquals(AppsList.Items[i], wanted[i]);
        }

        if (!sameOrder)
        {
            AppsList.Items.Clear();
            foreach (UIElement child in wanted)
            {
                AppsList.Items.Add(child);
            }
        }

        if (!_host.Catalog.IsReady)
        {
            ShowAppsNote(Strings.SearchReadingApps, showFilesAction: false);
        }
        else if (shown == 0)
        {
            // Without "apps:" the actions were searched too. A plain query with no
            // match also offers to search files for the same words.
            bool noApps = _appRows.Count == 0;
            ShowAppsNote(noApps ? Strings.StartNoApps : _appsOnly ? Strings.SearchNoAppMatch : Strings.SearchNothingMatches, showFilesAction: !noApps && !_appsOnly);
        }
        else
        {
            HideAppsNote();
        }
    }

    /// <summary>The selected tab is bold; the others dimmed.</summary>
    private void UpdateTabLook()
    {
        AppsTabText.FontWeight = _tab == SearchTab.Apps ? FontWeights.SemiBold : FontWeights.Normal;
        FilesTabText.FontWeight = _tab == SearchTab.Files ? FontWeights.SemiBold : FontWeights.Normal;
        SettingsTabText.FontWeight = _tab == SearchTab.Settings ? FontWeights.SemiBold : FontWeights.Normal;
        AppsTabText.Opacity = _tab == SearchTab.Apps ? 1 : 0.65;
        FilesTabText.Opacity = _tab == SearchTab.Files ? 1 : 0.65;
        SettingsTabText.Opacity = _tab == SearchTab.Settings ? 1 : 0.65;
    }

    /// <summary>The note under the list (empty states), with the one-click files search while an app search found nothing.</summary>
    private void ShowAppsNote(string text, bool showFilesAction)
    {
        AppsEmpty.Text = text;
        AppsEmptyPanel.Visibility = Visibility.Visible;
        if (showFilesAction)
        {
            string label = Fmt.F(Strings.SearchTryFiles, _query);
            SearchFilesActionText.Text = label;
            AutomationProperties.SetName(SearchFilesAction, label);
            SearchFilesAction.Visibility = Visibility.Visible;
        }
        else
        {
            SearchFilesAction.Visibility = Visibility.Collapsed;
        }
    }

    private void HideAppsNote()
    {
        AppsEmptyPanel.Visibility = Visibility.Collapsed;
        SearchFilesAction.Visibility = Visibility.Collapsed;
    }

    /// <summary>"Search files for this": the same query moves to the Files tab.</summary>
    private void OnSearchFilesActionClicked(object sender, RoutedEventArgs e)
    {
        SwitchTab(SearchTab.Files);
        SearchInput.Focus(FocusState.Programmatic);
    }

    private static void ShowNote(TextBlock note, string text)
    {
        note.Text = text;
        note.Visibility = Visibility.Visible;
    }

    private async Task RunFileSearchAsync()
    {
        _fileSearch?.Cancel();
        if (_tab != SearchTab.Files || _query.Length < 2)
        {
            return;
        }

        var cancel = new CancellationTokenSource();
        _fileSearch = cancel;
        string query = _query;

        FilesList.Items.Clear();
        ShowPreview(null);
        ShowAppsNote(Strings.SearchSearchingFiles, showFilesAction: false);
        FilesTimedOutNote.Visibility = Visibility.Collapsed;

        List<string> files;
        bool timedOut = false;
        try
        {
            // The walk's own limit cannot interrupt a blocked enumeration (a share
            // dropping out mid-walk), so the UI stops waiting after a bound and the
            // late result is dropped.
            Task<List<string>> search = Task.Run(() => FileSearch.Find(query, MaxFileResults, cancel.Token, out timedOut));
            if (await Task.WhenAny(search, Task.Delay(TimeSpan.FromSeconds(4))) == search)
            {
                files = await search;
            }
            else
            {
                cancel.Cancel();
                files = new List<string>();
                timedOut = true;
            }
        }
        catch (Exception ex)
        {
            Log.Warn("File search failed.", ex);
            files = new List<string>();
            timedOut = false;
        }

        // A newer search, or the menu closing, replaces this one.
        if (cancel.IsCancellationRequested || _tab != SearchTab.Files || query != _query)
        {
            return;
        }

        foreach (string file in files)
        {
            FilesList.Items.Add(CreateFileRow(file));
        }

        if (timedOut)
        {
            FilesTimedOutNote.Text = Strings.SearchFilesTimedOut;
            FilesTimedOutNote.Visibility = Visibility.Visible;
        }

        if (files.Count == 0)
        {
            ShowAppsNote(Strings.SearchNoFileMatch, showFilesAction: false);
        }
        else
        {
            HideAppsNote();
            ShowPreview(files[0]);
        }
    }

    /// <summary>The file's preview in place of Pinned (the first result, or the one pointed at); null shows Pinned again.</summary>
    private void ShowPreview(string? path)
    {
        if (path is null)
        {
            _preview.Clear();
            PreviewHost.Visibility = Visibility.Collapsed;
            PinnedContent.Visibility = Visibility.Visible;
            return;
        }

        _preview.Show(path);
        PinnedContent.Visibility = Visibility.Collapsed;
        PreviewHost.Visibility = Visibility.Visible;
    }

    private Button CreateFileRow(string path)
    {
        var glyph = new FontIcon { Glyph = FileGlyph, FontFamily = IconFont, FontSize = 18, Width = RowIconDip };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = Path.GetFileName(path), TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock
        {
            Text = Path.GetDirectoryName(path) ?? string.Empty,
            FontSize = 11,
            Opacity = 0.6,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });

        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        content.Children.Add(glyph);
        content.Children.Add(text);

        Button row = MakeRowButton(content, Path.GetFileName(path), 48);
        AutomationProperties.SetAutomationId(row, "StartFile_" + path);
        row.Tag = path;
        row.Click += (_, _) => LaunchAndClose(path);

        // The pointed (or keyboard-focused) file is the one previewed, with its actions.
        row.PointerEntered += (_, _) => ShowPreview(path);
        row.GotFocus += (_, _) => ShowPreview(path);
        return row;
    }

    /// <summary>An action's row, kept between keystrokes: the same action gets the same row instead of a new one each time.</summary>
    private Button ActionRow(SearchAction action)
    {
        // A calculator answer is new at every keystroke: never kept.
        if (action.IsAnswer)
        {
            return CreateActionRow(action);
        }

        if (!_actionRows.TryGetValue(action, out Button? row))
        {
            row = CreateActionRow(action);
            _actionRows[action] = row;
        }

        return row;
    }

    /// <summary>A search action's row: its icon, its name and what kind it is.</summary>
    private Button CreateActionRow(SearchAction action)
    {
        var glyph = new FontIcon { Glyph = ((char)action.Glyph).ToString(), FontFamily = IconFont, FontSize = 18, Width = RowIconDip };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = action.Name,
            FontWeight = action.IsAnswer ? FontWeights.SemiBold : FontWeights.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        text.Children.Add(new TextBlock
        {
            Text = action.Detail,
            FontSize = 11,
            Opacity = 0.6,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });

        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        content.Children.Add(glyph);
        content.Children.Add(text);

        Button row = MakeRowButton(content, action.Name, 48);
        AutomationProperties.SetAutomationId(row, "StartAction_" + action.Name);
        row.Tag = action;
        row.Click += (_, _) => RunSearchAction(action);
        return row;
    }

    /// <summary>
    /// A search action: Start closes and it is done (the calculator's answer is copied); one that
    /// asks first (shut down, restart, sign out) asks in the strip at the top, as the power menu does.
    /// </summary>
    private void RunSearchAction(SearchAction action)
    {
        if (action.Ask is string question)
        {
            ConfirmPower(new PowerChoice(action.Name, question, action.Run), question);
            return;
        }

        HideMenu();
        action.Run(_hwnd);
    }
}
