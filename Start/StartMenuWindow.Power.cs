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

// Part of the Start menu (StartMenuWindow.xaml.cs): the user strip, power menu, folder buttons and update badge.
public sealed partial class StartMenuWindow
{
    // ---------------------------------------------------------------- user strip and power

    private void LoadUser()
    {
        string name = UserInfo.DisplayName();
        string[] words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        _firstName = words.Length > 0 ? words[0] : name;
        UserName.Text = Greeting();
        AvatarInitials.Text = words.Length switch
        {
            0 => "?",
            1 => words[0][..1].ToUpper(CultureInfo.CurrentUICulture),
            _ => (words[0][..1] + words[^1][..1]).ToUpper(CultureInfo.CurrentUICulture),
        };
        AutomationProperties.SetName(AvatarButton, name);
        _ = LoadAvatarAsync();
    }

    /// <summary>"Good evening, Sam": by the time of day now (as Indonesian has it: pagi, siang, sore, malam), with the first name.</summary>
    private string Greeting()
    {
        int hour = DateTime.Now.Hour;
        string format = hour >= 4 && hour < 11 ? Strings.StartGreetMorning
            : hour >= 11 && hour < 15 ? Strings.StartGreetMidday
            : hour >= 15 && hour < 18 ? Strings.StartGreetAfternoon
            : Strings.StartGreetEvening;
        return Fmt.F(format, _firstName);
    }

    private static string Upper(string text) => text.ToUpper(CultureInfo.CurrentUICulture);

    private static FontIcon MenuGlyph(int glyph) => new() { Glyph = ((char)glyph).ToString(), FontFamily = IconFont };

    private static MenuFlyoutItem MenuItem(string text, int glyph, Action onClick, bool enabled = true)
    {
        var item = new MenuFlyoutItem { Text = text, Icon = MenuGlyph(glyph), IsEnabled = enabled };
        item.Click += (_, _) => onClick();
        return item;
    }

    private async Task LoadAvatarAsync()
    {
        try
        {
            string? path = await Task.Run(() => UserInfo.AccountPicturePath());
            if (path is null)
            {
                // No picture set: the initials stay.
                return;
            }

            AvatarBrush.ImageSource = await LoadBitmapAsync(await File.ReadAllBytesAsync(path), 112);
            AvatarInitials.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            Log.Warn("The account picture could not be shown.", ex);
        }
    }

    /// <summary>The picture and name: Windows' Settings at Accounts > Your info.</summary>
    private void OnUserClicked(object sender, RoutedEventArgs e)
    {
        HideMenu();
        Launcher.Start("ms-settings:yourinfo");
    }

    /// <summary>
    /// The power menu: always Lock first; the entries chosen in Settings > Start that this PC
    /// offers right now; then, always, Exit Machitan (it cannot be turned off, so Machitan can
    /// always be closed from Start).
    /// </summary>
    private void OnPowerClicked(object sender, RoutedEventArgs e)
    {
        if (PowerPanel.Children.Count > 0)
        {
            ResetPowerPanel();
            return;
        }

        var menu = new MenuFlyout { ShouldConstrainToRootBounds = false };

        // No question, as Win+L asks none; Start goes first, so it is not there after unlocking.
        var lockItem = new MenuFlyoutItem { Text = Strings.PowerLock, Icon = MenuGlyph(PowerActions.LockGlyph) };
        lockItem.Click += (_, _) =>
        {
            HideMenu();
            if (User32.LockWorkStation())
            {
                Log.Info("Start: Lock chosen from the power menu.");
            }
            else
            {
                Log.Warn("Start: Windows did not lock the PC (error " + System.Runtime.InteropServices.Marshal.GetLastPInvokeError() + ").");
            }
        };
        menu.Items.Add(lockItem);

        List<PowerChoice> choices = PowerActions.Choices(_host.Settings.Current);
        foreach (PowerChoice choice in choices)
        {
            var item = new MenuFlyoutItem { Text = choice.Label };
            if (choice.Glyph != 0)
            {
                item.Icon = MenuGlyph(choice.Glyph);
            }

            item.Click += (_, _) =>
            {
                if (choice.Ask is string question)
                {
                    ConfirmPower(choice, question);
                }
                else
                {
                    choice.Run(_hwnd);
                    HideMenu();
                }
            };
            menu.Items.Add(item);
        }

        if (choices.Count == 0)
        {
            menu.Items.Add(new MenuFlyoutItem { Text = Strings.StartPowerNothing, IsEnabled = false });
        }

        // No question, as on the bar's own menu; Machitan's exit closes Start itself.
        menu.Items.Add(new MenuFlyoutSeparator());
        var exit = new MenuFlyoutItem { Text = Strings.BarExit, Icon = MenuGlyph(PowerActions.ExitGlyph) };
        exit.Click += (_, _) =>
        {
            Log.Info("Start: Exit Machitan chosen from the power menu.");
            _host.Shutdown();
        };
        menu.Items.Add(exit);

        ShowPopup(menu, PowerButton, new FlyoutShowOptions { Placement = FlyoutPlacementMode.TopEdgeAlignedRight });
    }

    /// <summary>Inline confirmation: the strip asks once more before anything happens.</summary>
    private void ConfirmPower(PowerChoice choice, string question)
    {
        PowerPanel.Children.Clear();
        FolderPanel.Visibility = Visibility.Collapsed;
        PowerPanel.Children.Add(new TextBlock { Text = question, VerticalAlignment = VerticalAlignment.Center });

        Button confirm = MakeTextButton(choice.Label, () => choice.Run(_hwnd));
        AutomationProperties.SetAutomationId(confirm, "StartPowerConfirm");
        ResultActions.PaintAccent(confirm, _host.Accent.Current);

        PowerPanel.Children.Add(confirm);
        Button cancel = MakeTextButton(Strings.Cancel, ResetPowerPanel);
        AutomationProperties.SetAutomationId(cancel, "StartPowerCancel");
        PowerPanel.Children.Add(cancel);
        confirm.Focus(FocusState.Programmatic);
    }

    private void ResetPowerPanel()
    {
        PowerPanel.Children.Clear();
        FolderPanel.Visibility = Visibility.Visible;
    }

    /// <summary>The folder buttons left of the power button, in the order set in Settings; rebuilt when their settings change.</summary>
    private void BuildFolders()
    {
        ShellSettings settings = _host.Settings.Current;
        List<StartFolder> folders = StartFolders.InOrder(settings);
        var look = new System.Text.StringBuilder();
        foreach (StartFolder folder in folders)
        {
            look.Append(folder.Id).Append(folder.On(settings) ? '1' : '0');
        }

        if (look.ToString() == _folderLook)
        {
            return;
        }

        _folderLook = look.ToString();
        FolderPanel.Children.Clear();

        // The update button stays first (see BuildUpdateBadge).
        if (_updateBadge is not null)
        {
            FolderPanel.Children.Add(_updateBadge);
        }
        foreach (StartFolder folder in folders)
        {
            if (!folder.On(settings))
            {
                continue;
            }

            var button = new Button
            {
                Content = StartFolders.Icon(folder, 16),
                Width = 36,
                Height = 32,
                MinWidth = 0,
                MinHeight = 0,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(SmallRadius),
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            AutomationProperties.SetName(button, folder.Name);
            AutomationProperties.SetAutomationId(button, "StartFolderButton_" + folder.Id);
            ToolTipService.SetToolTip(button, folder.Name);
            string? target = folder.Target;
            button.Click += (_, _) =>
            {
                HideMenu();
                if (target is null)
                {
                    _host.OpenSettings();
                }
                else
                {
                    OpenFolder(target);
                }
            };
            FolderPanel.Children.Add(button);
        }
    }

    /// <summary>Settings by its link, File Explorer by name, the folders by their shell names in File Explorer.</summary>
    private static void OpenFolder(string target)
    {
        if (!target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            Launcher.Start(target);
            return;
        }

        try
        {
            var start = new ProcessStartInfo("explorer.exe") { UseShellExecute = true };
            start.ArgumentList.Add(target);
            using Process? explorer = Process.Start(start);
        }
        catch (Exception ex)
        {
            Log.Error("Start: could not open " + target, ex);
        }
    }

    /// <summary>
    /// The top row's update button: "Update: 0.9.3" in the accent colour, first before the folder
    /// buttons, only while a newer Machitan is known (UpdateService: the check at start and once a
    /// day, or Settings > About's). It opens Settings > About, where it is installed after a yes;
    /// nothing else of the update is done from Start.
    /// </summary>
    private void BuildUpdateBadge()
    {
        var badge = new Button
        {
            Height = 28,
            MinHeight = 0,
            Padding = new Thickness(10, 0, 10, 0),
            Margin = new Thickness(0, 0, 6, 0),
            FontSize = 12,
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
        };
        badge.Click += (_, _) =>
        {
            HideMenu();
            _host.OpenSettings(SettingsUi.SettingsPages.About);
        };
        AutomationProperties.SetAutomationId(badge, "StartUpdateBadge");
        _updateBadge = badge;
        FolderPanel.Children.Insert(0, badge);
        ShowUpdateBadge();
    }

    private void ShowUpdateBadge()
    {
        if (_updateBadge is not Button badge)
        {
            return;
        }

        UpdateService updates = _host.Updates;
        bool show = updates.NewerKnown;
        if (show)
        {
            string name = Fmt.F(Strings.UpdStartBadgeName, updates.LatestText);
            badge.Content = Fmt.F(Strings.UpdStartBadge, updates.LatestText);
            AutomationProperties.SetName(badge, name);
            ToolTipService.SetToolTip(badge, name);
            ResultActions.PaintAccent(badge, _host.Accent.Current);
        }

        badge.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private static Button MakeTextButton(string text, Action onClick)
    {
        var button = new Button
        {
            Content = text,
            Height = 30,
            Padding = new Thickness(12, 0, 12, 0),
            CornerRadius = new CornerRadius(SmallRadius),
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(button, text);
        button.Click += (_, _) => onClick();
        return button;
    }
}
