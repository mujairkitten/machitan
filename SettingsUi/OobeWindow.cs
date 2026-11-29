using System;
using Machitan.Config;
using Machitan.Core;
using Machitan.Interop;
using Machitan.Shell;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace Machitan.SettingsUi;

/// <summary>
/// The first-run setup (shown when no settings exist yet; Settings > About shows it again):
/// four pages, every choice writing a real setting at once. Welcome, the look (theme and
/// taskbar mode), then the weather place and the widget sidebar, and a thank-you with a link
/// to the repo. A plain window, centred on the bar monitor's work area; nothing in it is fake.
/// </summary>
internal sealed class OobeWindow : Window
{
    private const double WidthDip = 560;
    private const double HeightDip = 480;

    /// <summary>Machitan's repo, linked from the thank-you page.</summary>
    private const string RepoUrl = "https://github.com/mujairkitten/machitan";

    private readonly ShellHost _host;
    private readonly Grid _root;
    private readonly StackPanel _body;
    private readonly Button _back;
    private readonly Button _next;
    private readonly Button _done;
    private int _page;

    internal OobeWindow(ShellHost host)
    {
        _host = host;
        Title = Strings.OobeTitle;
        AppIcon.Apply(AppWindow);

        // Mica, as the Settings window does it (SettingsWindow.xaml).
        SystemBackdrop = new MicaBackdrop();

        _body = new StackPanel { Spacing = 12, Padding = new Thickness(20, 16, 20, 8) };
        var scroller = new ScrollViewer
        {
            Content = _body,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };

        _back = new Button { Content = Strings.OobeBack };
        AutomationProperties.SetName(_back, Strings.OobeBack);
        _back.Click += (_, _) => ShowPage(_page - 1);
        _next = new Button { Content = Strings.OobeNext };
        AutomationProperties.SetName(_next, Strings.OobeNext);
        _next.Click += (_, _) => ShowPage(_page + 1);
        _done = new Button { Content = Strings.OobeDone };
        AutomationProperties.SetName(_done, Strings.OobeDone);
        _done.Click += (_, _) => Close();

        var nav = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Padding = new Thickness(20, 8, 20, 16),
        };
        nav.Children.Add(_back);
        nav.Children.Add(_next);
        nav.Children.Add(_done);

        _root = new Grid();
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.Children.Add(scroller);
        Grid.SetRow(nav, 1);
        _root.Children.Add(nav);
        Content = _root;

        // 560x480 DIP, centred on the bar monitor's work area (AppWindow sizes are physical pixels).
        nint hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        uint dpi = User32.GetDpiForWindow(hwnd);
        double scale = (dpi == 0 ? 96 : dpi) / 96.0;
        int width = (int)Math.Round(WidthDip * scale);
        int height = (int)Math.Round(HeightDip * scale);
        AppWindow.Resize(new SizeInt32(width, height));
        nint bar = _host.BarHandle;
        if (bar != 0 && User32.TryGetWorkArea(bar, out RECT work))
        {
            int x = work.Left + ((work.Right - work.Left) - width) / 2;
            int y = work.Top + ((work.Bottom - work.Top) - height) / 2;
            AppWindow.Move(new PointInt32(x, y));
        }

        ShowPage(0);
    }

    private void ShowPage(int page)
    {
        _page = Math.Clamp(page, 0, 3);
        _body.Children.Clear();
        if (_page == 0)
        {
            ShowWelcome();
        }
        else if (_page == 1)
        {
            ShowLook();
        }
        else if (_page == 2)
        {
            ShowWeatherAndBoard();
        }
        else
        {
            ShowThanks();
        }

        _back.IsEnabled = _page > 0;
        _next.Visibility = _page < 3 ? Visibility.Visible : Visibility.Collapsed;
        _done.Visibility = _page == 3 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowWelcome()
    {
        var title = new TextBlock
        {
            Text = Strings.OobeTitle,
            FontSize = 28,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        };
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        var welcome = new TextBlock
        {
            Text = Strings.OobeWelcome,
            FontSize = 14,
            TextWrapping = TextWrapping.Wrap,
        };
        _body.Children.Add(title);
        _body.Children.Add(welcome);
    }

    private void ShowLook()
    {
        ShellSettings current = _host.Settings.Current;
        _body.Children.Add(Section(Strings.OobeLook));
        _body.Children.Add(RadioChoice(
            Strings.SetTheme,
            new[] { Strings.OobeDark, Strings.OobeLight, Strings.SetAccentAutomatic },
            (int)current.Theme,
            picked => _host.Settings.Update(s => s.Theme = (ThemeMode)picked, "first-run setup")));
        _body.Children.Add(RadioChoice(
            Strings.OobeTaskbar,
            new[] { Strings.SetModeSegmented, Strings.SetModeJoined, Strings.SetModeClassic },
            (int)current.TaskbarMode,
            picked => _host.Settings.Update(s => s.TaskbarMode = (TaskbarMode)picked, "first-run setup")));
    }

    private void ShowWeatherAndBoard()
    {
        ShellSettings current = _host.Settings.Current;
        _body.Children.Add(Section(Strings.SetWeather));

        var box = new TextBox
        {
            PlaceholderText = Strings.SetPlaceBox,
            Width = 280,
            Text = current.WeatherPlaceName,
            IsEnabled = current.WeatherUseManualPlace,
        };
        AutomationProperties.SetName(box, Strings.SetWeatherPlace);
        var find = new Button { Content = Strings.SetFind, IsEnabled = current.WeatherUseManualPlace };
        AutomationProperties.SetName(find, Strings.SetFind);
        var status = new TextBlock { FontSize = 12, Opacity = 0.7, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetName(status, Strings.SetPlaceInUseName);
        status.Text = current.WeatherUseManualPlace ? current.WeatherPlaceName : string.Empty;

        async void FindPlace()
        {
            string query = box.Text;
            find.IsEnabled = false;
            status.Text = Fmt.F(Strings.SetLookingUp, query.Trim());
            try
            {
                (WeatherPlace? place, string problem) = await WeatherService.FindPlaceAsync(query);
                if (place is WeatherPlace found)
                {
                    _host.Settings.Update(s =>
                    {
                        s.WeatherUseManualPlace = true;
                        s.WeatherPlaceName = found.Name;
                        s.WeatherLatitude = found.Latitude;
                        s.WeatherLongitude = found.Longitude;
                    }, "first-run setup");
                    box.Text = found.Name;
                    status.Text = found.Name;
                }
                else
                {
                    status.Text = problem;
                }
            }
            catch (Exception ex)
            {
                status.Text = Strings.SetPlaceSearchFailed;
                Log.Error("First-run setup: the weather place search failed.", ex);
            }
            finally
            {
                find.IsEnabled = true;
            }
        }

        find.Click += (_, _) => FindPlace();
        box.AddHandler(
            UIElement.KeyDownEvent,
            new Microsoft.UI.Xaml.Input.KeyEventHandler((_, e) =>
            {
                if (e.Key == Windows.System.VirtualKey.Enter && find.IsEnabled)
                {
                    e.Handled = true;
                    FindPlace();
                }
            }),
            handledEventsToo: true);

        var place = RadioChoice(
            Strings.SetWeatherPlace,
            new[] { Strings.OobeWindowsPlace, Strings.OobePlace },
            current.WeatherUseManualPlace ? 1 : 0,
            picked =>
            {
                bool manual = picked == 1;
                _host.Settings.Update(s => s.WeatherUseManualPlace = manual, "first-run setup");
                box.IsEnabled = manual;
                find.IsEnabled = manual;
                if (!manual)
                {
                    status.Text = string.Empty;
                }
            });
        _body.Children.Add(place);

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(box);
        row.Children.Add(find);
        _body.Children.Add(row);
        _body.Children.Add(status);

        _body.Children.Add(Section(Strings.SetPageBoard));
        var sidebar = new ToggleSwitch
        {
            Header = Strings.SetSidebarShow,
            IsOn = current.SidebarOn,
        };
        AutomationProperties.SetName(sidebar, Strings.SetSidebarShow);
        sidebar.Toggled += (_, _) => _host.Settings.Update(s => s.SidebarOn = sidebar.IsOn, "first-run setup");
        _body.Children.Add(sidebar);
        _body.Children.Add(new TextBlock
        {
            Text = Strings.OobeSidebarNote,
            FontSize = 12,
            Opacity = 0.7,
            TextWrapping = TextWrapping.Wrap,
        });
    }

    private void ShowThanks()
    {
        var title = new TextBlock
        {
            Text = Strings.OobeThanks,
            FontSize = 28,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        };
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        var thanks = new TextBlock
        {
            Text = Strings.OobeThanksText,
            FontSize = 14,
            TextWrapping = TextWrapping.Wrap,
        };
        var repo = new HyperlinkButton { Content = Strings.OobeRepo };
        AutomationProperties.SetName(repo, Strings.OobeRepo);
        repo.Click += (_, _) => Launcher.Start(RepoUrl);
        _body.Children.Add(title);
        _body.Children.Add(thanks);
        _body.Children.Add(repo);
    }

    private static TextBlock Section(string text)
    {
        var header = new TextBlock { Text = text, FontSize = 18, FontWeight = FontWeights.SemiBold };
        AutomationProperties.SetHeadingLevel(header, AutomationHeadingLevel.Level2);
        return header;
    }

    /// <summary>One choice among a few, writing the picked index at once.</summary>
    private static RadioButtons RadioChoice(string header, string[] labels, int selected, Action<int> picked)
    {
        var buttons = new RadioButtons { Header = header };
        foreach (string label in labels)
        {
            buttons.Items.Add(new RadioButton { Content = label, MinWidth = 0 });
        }

        buttons.SelectedIndex = Math.Clamp(selected, 0, labels.Length - 1);
        AutomationProperties.SetName(buttons, header);
        buttons.SelectionChanged += (_, _) =>
        {
            int index = buttons.SelectedIndex;
            if (index >= 0 && index < labels.Length)
            {
                picked(index);
            }
        };
        return buttons;
    }
}
