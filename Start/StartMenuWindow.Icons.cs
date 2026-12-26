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

// Part of the Start menu (StartMenuWindow.xaml.cs): icons and launching.
public sealed partial class StartMenuWindow
{
    // ---------------------------------------------------------------- icons

    /// <summary>
    /// The app's real icon: from the catalog (shortcut icon or store logo), else from the pinned
    /// exe, else the first letter of the name. Images are cached for the run.
    /// </summary>
    private FrameworkElement CreateIcon(string cacheKey, AppEntry? app, string? exePath, double sizeDip)
    {
        var image = new Image
        {
            Width = sizeDip,
            Height = sizeDip,
            Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };

        if (_icons.TryGetValue(cacheKey, out ImageSource? cached))
        {
            image.Source = cached;
            return image;
        }

        try
        {
            if (app?.Icon is IconPixels pixels)
            {
                image.Source = Remember(cacheKey, ToBitmap(pixels));
                return image;
            }

            if (app?.LogoBytes is byte[] bytes)
            {
                _ = SetLogoAsync(image, cacheKey, bytes);
                return image;
            }

            if (exePath is not null && File.Exists(exePath)
                && IconReader.FromExecutable(exePath, ListIconPixels) is IconPixels exeIcon)
            {
                image.Source = Remember(cacheKey, ToBitmap(exeIcon));
                return image;
            }
        }
        catch (Exception ex)
        {
            Log.Warn("An app icon could not be shown.", ex);
        }

        string name = app?.Name ?? Path.GetFileNameWithoutExtension(cacheKey);
        return new TextBlock
        {
            Text = name.Length > 0 ? name.Substring(0, 1).ToUpperInvariant() : "?",
            Width = sizeDip,
            FontSize = sizeDip * 0.62,
            FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
    }

    private async Task SetLogoAsync(Image image, string cacheKey, byte[] bytes)
    {
        try
        {
            if (!_icons.TryGetValue(cacheKey, out ImageSource? source))
            {
                source = Remember(cacheKey, await LoadBitmapAsync(bytes, ListIconPixels));
            }

            image.Source = source;
        }
        catch (Exception ex)
        {
            Log.Warn("A store-app logo could not be shown.", ex);
        }
    }

    private ImageSource Remember(string cacheKey, ImageSource source)
    {
        _icons[cacheKey] = source;
        return source;
    }

    internal static async Task<BitmapImage> LoadBitmapAsync(byte[] bytes, int decodePixels)
    {
        var bitmap = new BitmapImage
        {
            DecodePixelWidth = decodePixels,
            DecodePixelType = DecodePixelType.Physical,
        };

        using var memory = new InMemoryRandomAccessStream();
        await memory.WriteAsync(bytes.AsBuffer());
        memory.Seek(0);
        await bitmap.SetSourceAsync(memory);
        return bitmap;
    }

    internal static WriteableBitmap ToBitmap(IconPixels pixels)
    {
        var bitmap = new WriteableBitmap(pixels.Width, pixels.Height);
        using (Stream stream = bitmap.PixelBuffer.AsStream())
        {
            stream.Write(pixels.Bgra, 0, pixels.Bgra.Length);
        }

        bitmap.Invalidate();
        return bitmap;
    }

    // ---------------------------------------------------------------- launching

    private void LaunchAndClose(string target)
    {
        HideMenu();
        Launcher.Start(target);
    }

    /// <summary>An app from the app list (or a pin of one): counted for Most used (only while it is on), then started.</summary>
    private void LaunchApp(AppEntry app, string target)
    {
        _host.Usage.Note(app.Key);
        LaunchAndClose(target);
    }
}
