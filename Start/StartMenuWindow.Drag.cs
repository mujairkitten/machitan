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

// Part of the Start menu (StartMenuWindow.xaml.cs): dragging into Pinned.
public sealed partial class StartMenuWindow
{
    // ---------------------------------------------------------------- dragging into Pinned

    /// <summary>A press on a pinned tile or an All apps row that becomes a drag once the pointer moves far enough (DIP, in Root).</summary>
    private sealed record StartPress(PinnedApp Pin, AppEntry? App, Button Source, FrameworkElement Piece, bool FromPins, uint PointerId, Windows.Foundation.Point At);

    /// <summary>A running drag: what is dragged, its copy under the pointer, and the line where it would go.</summary>
    private sealed class StartDrag
    {
        internal StartDrag(StartPress press, Border ghost, Rectangle marker)
        {
            Press = press;
            Ghost = ghost;
            Marker = marker;
        }

        internal StartPress Press { get; }

        internal Border Ghost { get; }

        internal Rectangle Marker { get; }
    }

    /// <summary>
    /// Lets a tile or row be dragged with the mouse (touch and pen scroll the lists and tap as
    /// before; there, "Move to" and "Pin to Start" do the same). Buttons handle presses
    /// themselves, so their pointer events are heard even when handled.
    /// </summary>
    private void AttachDrag(Button source, FrameworkElement piece, PinnedApp pin, AppEntry? app, bool fromPins)
    {
        source.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) => OnDragPressed(source, piece, pin, app, fromPins, e)), true);
        source.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler((_, e) => OnDragPointerMoved(source, e)), true);
        source.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, e) => OnDragPressEnded(source, e)), true);
        source.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, e) => OnDragPressEnded(source, e)), true);
    }

    private void OnDragPressed(Button source, FrameworkElement piece, PinnedApp pin, AppEntry? app, bool fromPins, PointerRoutedEventArgs e)
    {
        if (_drag is not null || !_open || e.Pointer.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Mouse)
        {
            return;
        }

        Microsoft.UI.Input.PointerPoint point = e.GetCurrentPoint(Root);
        if (point.Properties.IsLeftButtonPressed)
        {
            _press = new StartPress(pin, app, source, piece, fromPins, e.Pointer.PointerId, point.Position);
        }
    }

    private void OnDragPointerMoved(Button source, PointerRoutedEventArgs e)
    {
        if (_press is not { } press || _drag is not null || !ReferenceEquals(press.Source, source) || press.PointerId != e.Pointer.PointerId)
        {
            return;
        }

        Windows.Foundation.Point now = e.GetCurrentPoint(Root).Position;
        if (Math.Abs(now.X - press.At.X) < DragStartDip && Math.Abs(now.Y - press.At.Y) < DragStartDip)
        {
            return;
        }

        _press = null;
        BeginDrag(press, e.Pointer);
    }

    private void OnDragPressEnded(Button source, PointerRoutedEventArgs e)
    {
        // Let go before moving far: an ordinary click.
        if (_press is { } press && ReferenceEquals(press.Source, source) && press.PointerId == e.Pointer.PointerId)
        {
            _press = null;
        }
    }

    /// <summary>
    /// The drag starts: the button lets go of the pointer (so it does not click when the mouse
    /// is let go), and from here the drag follows the mouse itself, read on a timer as the
    /// bar's drags are (Windows does not always let Start hold the pointer). Search is cleared
    /// so the categories show, the moved tile fades in its place, and a copy of it follows the
    /// pointer. The boxes' cut is lifted meanwhile, so the copy shows between them.
    /// </summary>
    private void BeginDrag(StartPress press, Pointer pointer)
    {
        try
        {
            press.Source.ReleasePointerCapture(pointer);
            _ = Root.CapturePointer(pointer);

            if (SearchInput.Text.Length > 0)
            {
                SearchInput.Text = string.Empty;
                ParseQuery();
                ApplyFilter();
            }

            // With nothing pinned yet, the first category and its note show, to drop into.
            PinnedEmpty.Visibility = Visibility.Collapsed;
            PinnedGroups.Visibility = Visibility.Visible;

            var marker = new Rectangle
            {
                Width = 3,
                RadiusX = 1.5,
                RadiusY = 1.5,
                Fill = new SolidColorBrush(_host.Accent.Current),
                Visibility = Visibility.Collapsed,
            };
            Border ghost = MakeGhost(press);
            DragCanvas.Children.Add(marker);
            DragCanvas.Children.Add(ghost);
            _drag = new StartDrag(press, ghost, marker);
            if (press.FromPins)
            {
                press.Piece.Opacity = DimmedOpacity;
            }

            _cutter.Suspend();
            if (_dragTimer is null)
            {
                _dragTimer = DispatcherQueue.CreateTimer();
                _dragTimer.Interval = TimeSpan.FromMilliseconds(16);
                _dragTimer.IsRepeating = true;
                _dragTimer.Tick += (_, _) => OnDragTick();
            }

            _dragTimer.Start();
            UpdateDrag();
            Log.Info("Start drag: " + press.Pin.Name + (press.FromPins ? " picked up." : " picked up from All apps."));
        }
        catch (Exception ex)
        {
            Log.Error("Start drag: the drag could not start.", ex);
            EndDrag(apply: false);
        }
    }

    /// <summary>The copy under the pointer: the app's icon and name, as its tile shows them.</summary>
    private Border MakeGhost(StartPress press)
    {
        var content = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(2, 8, 2, 2) };
        content.Children.Add(CreateIcon(
            press.App?.Key ?? press.Pin.Path,
            press.App,
            press.App is null && press.Pin.AppId is null ? press.Pin.Path : null,
            TileIconDip));
        content.Children.Add(new TextBlock
        {
            Text = press.Pin.Name,
            FontSize = 12,
            MaxLines = 2,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        });

        return new Border
        {
            Child = content,
            Width = TileWidthDip,
            Height = TileHeightDip,
            CornerRadius = new CornerRadius(MediumRadius),
            Background = new SolidColorBrush(_dark ? ColorHelper.FromArgb(0xF0, 0x2C, 0x2C, 0x2C) : ColorHelper.FromArgb(0xF0, 0xFA, 0xFA, 0xFA)),
            BorderBrush = new SolidColorBrush(_dark ? ColorHelper.FromArgb(0x30, 0xFF, 0xFF, 0xFF) : ColorHelper.FromArgb(0x20, 0x00, 0x00, 0x00)),
            BorderThickness = new Thickness(1),
            IsHitTestVisible = false,
        };
    }

    /// <summary>Each tick: Escape puts it back; the mouse button let go drops it; otherwise the copy and the line follow the pointer.</summary>
    private void OnDragTick()
    {
        if (_drag is null)
        {
            _dragTimer?.Stop();
            return;
        }

        try
        {
            if ((User32.GetAsyncKeyState(User32.VK_ESCAPE) & 0x8000) != 0)
            {
                EndDrag(apply: false);
            }
            else if (!IsMouseButtonDown())
            {
                EndDrag(apply: true);
            }
            else
            {
                UpdateDrag();
            }
        }
        catch (Exception ex)
        {
            Log.Error("Start drag: the drag failed; put back.", ex);
            EndDrag(apply: false);
        }
    }

    /// <summary>The primary mouse button, read from the hardware (with swapped buttons, the right one).</summary>
    private static bool IsMouseButtonDown()
    {
        int key = User32.GetSystemMetrics(User32.SM_SWAPBUTTON) != 0 ? User32.VK_RBUTTON : User32.VK_LBUTTON;
        return (User32.GetAsyncKeyState(key) & 0x8000) != 0;
    }

    private void OnRootDragMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_drag is not null)
        {
            UpdateDrag();
        }
    }

    private void OnRootDragReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_drag is not null)
        {
            EndDrag(apply: true);
        }
    }

    /// <summary>The mouse pointer in Start's window, in DIP from its top-left (as XAML lays out), or null.</summary>
    private Windows.Foundation.Point? CursorInWindow()
    {
        if (!User32.GetCursorPos(out POINT cursor))
        {
            return null;
        }

        double scale = Root.XamlRoot?.RasterizationScale ?? Scale();
        PointInt32 window = AppWindow.Position;
        return new Windows.Foundation.Point((cursor.X - window.X) / scale, (cursor.Y - window.Y) / scale);
    }

    /// <summary>A point in the window (DIP) as seen from <paramref name="element"/>'s top-left.</summary>
    private static Windows.Foundation.Point From(UIElement element, Windows.Foundation.Point inWindow)
    {
        Windows.Foundation.Point origin = element.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(0, 0));
        return new Windows.Foundation.Point(inWindow.X - origin.X, inWindow.Y - origin.Y);
    }

    private void UpdateDrag()
    {
        if (_drag is not { } drag || CursorInWindow() is not Windows.Foundation.Point cursor)
        {
            return;
        }

        Windows.Foundation.Point at = From(DragCanvas, cursor);
        Canvas.SetLeft(drag.Ghost, at.X - (TileWidthDip / 2));
        Canvas.SetTop(drag.Ghost, at.Y - (TileHeightDip / 2));
        ScrollNearEdge(cursor);

        // On a tile, the drop makes a folder (or adds to one): no slot line.
        if (FindDropTile(cursor, drag.Press.Pin.Path).Section is not null)
        {
            drag.Marker.Visibility = Visibility.Collapsed;
            drag.Ghost.Opacity = 1;
            return;
        }

        (PinSection? section, int slot, _) = FindDrop(drag, cursor);
        drag.Ghost.Opacity = section is null ? 0.6 : 0.95;
        ShowMarker(drag, section, slot);
    }

    /// <summary>While the pointer is near the pinned box's top or bottom, the box scrolls.</summary>
    private void ScrollNearEdge(Windows.Foundation.Point cursor)
    {
        Windows.Foundation.Point at = From(PinnedScroller, cursor);
        double height = PinnedScroller.ActualHeight;
        if (at.X < 0 || at.X > PinnedScroller.ActualWidth || PinnedScroller.ScrollableHeight <= 0)
        {
            return;
        }

        double step = at.Y > -DragScrollEdgeDip && at.Y < DragScrollEdgeDip ? -DragScrollStepDip
            : at.Y > height - DragScrollEdgeDip && at.Y < height + DragScrollEdgeDip ? DragScrollStepDip
            : 0;
        if (step != 0)
        {
            PinnedScroller.ChangeView(null, Math.Clamp(PinnedScroller.VerticalOffset + step, 0, PinnedScroller.ScrollableHeight), null, true);
        }
    }

    /// <summary>
    /// Where a drop at the pointer would go: the category under it (above the first: the
    /// first; below the last: the last), the slot among its tiles as laid out now (four a row;
    /// below the last row: the end), and the place among its other pins (an app already in it
    /// leaves its own place). Nothing outside the pinned box.
    /// </summary>
    private (PinSection? Section, int Slot, int Index) FindDrop(StartDrag drag, Windows.Foundation.Point cursor)
    {
        if (_pinSections.Count == 0 || PinnedContent.Visibility != Visibility.Visible || PinnedGroups.Visibility != Visibility.Visible)
        {
            return (null, 0, 0);
        }

        Windows.Foundation.Point inBox = From(PinnedBox, cursor);
        if (inBox.X < 0 || inBox.Y < 0 || inBox.X > PinnedBox.ActualWidth || inBox.Y > PinnedBox.ActualHeight)
        {
            return (null, 0, 0);
        }

        PinSection section = _pinSections[^1];
        foreach (PinSection candidate in _pinSections)
        {
            if (From(candidate.Panel, cursor).Y < candidate.Panel.ActualHeight + 5)
            {
                section = candidate;
                break;
            }
        }

        const double ItemWidth = TileWidthDip + 4;
        const double ItemHeight = TileHeightDip + 4;
        int count = section.Tiles.Count;
        int rows = (count + 3) / 4;
        Windows.Foundation.Point inGrid = From(section.TileGrid, cursor);
        int slot;
        if (count == 0 || inGrid.Y >= rows * ItemHeight)
        {
            slot = count;
        }
        else
        {
            int row = Math.Clamp((int)Math.Floor(inGrid.Y / ItemHeight), 0, rows - 1);
            int column = Math.Clamp((int)Math.Round(inGrid.X / ItemWidth), 0, 4);
            slot = Math.Min((row * 4) + column, count);
        }

        int own = section.Tiles.FindIndex(i => string.Equals(_pinTiles[i].Pin.Path, drag.Press.Pin.Path, StringComparison.OrdinalIgnoreCase));
        int index = own >= 0 && slot > own ? slot - 1 : slot;
        return (section, slot, index);
    }

    /// <summary>
    /// The pin tile or folder tile under the pointer, if any (not the dragged pin itself):
    /// dropping there makes a folder (on a pin) or adds to it (on a folder). Nothing outside
    /// the pinned box, and nothing while the box is hidden.
    /// </summary>
    private (PinSection? Section, PinnedApp? Pin, StartAppFolder? Folder) FindDropTile(Windows.Foundation.Point cursor, string excludePath)
    {
        if (_pinSections.Count == 0 || PinnedContent.Visibility != Visibility.Visible || PinnedGroups.Visibility != Visibility.Visible)
        {
            return (null, null, null);
        }

        Windows.Foundation.Point inBox = From(PinnedBox, cursor);
        if (inBox.X < 0 || inBox.Y < 0 || inBox.X > PinnedBox.ActualWidth || inBox.Y > PinnedBox.ActualHeight)
        {
            return (null, null, null);
        }

        PinSection section = _pinSections[^1];
        foreach (PinSection candidate in _pinSections)
        {
            if (From(candidate.Panel, cursor).Y < candidate.Panel.ActualHeight + 5)
            {
                section = candidate;
                break;
            }
        }

        const double ItemWidth = TileWidthDip + 4;
        const double ItemHeight = TileHeightDip + 4;
        Windows.Foundation.Point inGrid = From(section.TileGrid, cursor);
        int column = (int)Math.Floor(inGrid.X / ItemWidth);
        int row = (int)Math.Floor(inGrid.Y / ItemHeight);
        if (column < 0 || column > 3 || row < 0)
        {
            return (null, null, null);
        }

        double inCellX = inGrid.X - (column * ItemWidth);
        double inCellY = inGrid.Y - (row * ItemHeight);
        if (inCellX >= TileWidthDip || inCellY >= TileHeightDip)
        {
            return (null, null, null);
        }

        int slot = (row * 4) + column;
        int total = section.Tiles.Count + section.FolderTiles.Count;
        if (slot >= total)
        {
            return (null, null, null);
        }

        if (slot < section.Tiles.Count)
        {
            PinnedApp pin = _pinTiles[section.Tiles[slot]].Pin;
            if (string.Equals(pin.Path, excludePath, StringComparison.OrdinalIgnoreCase))
            {
                return (null, null, null);
            }

            return (section, pin, null);
        }

        StartAppFolder folder = _folderTiles[section.FolderTiles[slot - section.Tiles.Count]].Folder;
        return (section, null, folder);
    }

    /// <summary>The accent line at the slot (after the last tile of a full row, at the end; on the note of an empty category).</summary>
    private void ShowMarker(StartDrag drag, PinSection? section, int slot)
    {
        if (section is null)
        {
            drag.Marker.Visibility = Visibility.Collapsed;
            return;
        }

        const double ItemWidth = TileWidthDip + 4;
        const double ItemHeight = TileHeightDip + 4;
        int count = section.Tiles.Count;
        int row;
        int column;
        if (count == 0)
        {
            row = 0;
            column = 0;
        }
        else if (slot == count && slot % 4 == 0)
        {
            row = (slot / 4) - 1;
            column = 4;
        }
        else
        {
            row = slot / 4;
            column = slot % 4;
        }

        FrameworkElement origin = count == 0 ? section.Empty : section.TileGrid;
        Windows.Foundation.Point corner = origin.TransformToVisual(DragCanvas)
            .TransformPoint(new Windows.Foundation.Point(column * ItemWidth, row * ItemHeight));
        drag.Marker.Height = count == 0 ? Math.Max(section.Empty.ActualHeight, 20) : ItemHeight - 16;
        Canvas.SetLeft(drag.Marker, corner.X - 1.5);
        Canvas.SetTop(drag.Marker, corner.Y + (count == 0 ? 0 : 8));
        drag.Marker.Visibility = Visibility.Visible;
    }

    /// <summary>
    /// The drag ends: the copy and line go, the tile comes back, the cut returns. Let go over
    /// the pinned box (<paramref name="apply"/>), the app goes to that place (a pinned app
    /// moves; an app from All apps is pinned there and stays in All apps); otherwise, or with
    /// Escape, nothing changes.
    /// </summary>
    private void EndDrag(bool apply)
    {
        if (_drag is not { } drag)
        {
            return;
        }

        PinSection? section = null;
        int index = 0;
        (PinSection? tileSection, PinnedApp? tilePin, StartAppFolder? tileFolder) = (null, null, null);
        if (apply && CursorInWindow() is Windows.Foundation.Point cursor)
        {
            (tileSection, tilePin, tileFolder) = FindDropTile(cursor, drag.Press.Pin.Path);
            if (tileSection is null)
            {
                (section, _, index) = FindDrop(drag, cursor);
            }
        }

        _drag = null;
        _dragTimer?.Stop();
        try
        {
            DragCanvas.Children.Clear();
            drag.Press.Piece.Opacity = 1;
            Root.ReleasePointerCaptures();
            if (_open)
            {
                _cutter.Resume();
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Start drag: Start could not be put back as it was.", ex);
        }

        // Let go on Machitan's own desktop (Replace Explorer): the app becomes a desktop
        // icon there; its Start entry stays.
        if (apply && TryDropOnDesktop(drag.Press))
        {
            Log.Info("Start drag: " + drag.Press.Pin.Name + " put on the desktop.");
            ApplyFilter();
            return;
        }

        if (tileSection is not null)
        {
            if (tileFolder is not null)
            {
                // Onto a folder: the app joins it (and leaves Pinned, and any folder it was in).
                _host.StartPins.Unpin(drag.Press.Pin.Path);
                bool added = _host.StartFolders.AddApp(tileFolder.Id, drag.Press.Pin);
                Log.Info("Start drag: " + drag.Press.Pin.Name + (added ? " added to a folder." : " put back."));
                return;
            }

            if (tilePin is not null)
            {
                // Onto another pin: a new folder with both.
                CreateFolderFromPins(tilePin, drag.Press.Pin);
                return;
            }
        }

        if (section is not null && _host.StartPins.PlaceInGroup(drag.Press.Pin, section.Group.Id, index))
        {
            TakeFromFolder(drag.Press.Pin.Path);
            Log.Info("Start drag: " + drag.Press.Pin.Name + (drag.Press.FromPins ? " moved." : " pinned."));
            return;
        }

        Log.Info("Start drag: put back.");
        ApplyFilter();
    }

    /// <summary>
    /// The drag ended over Machitan's own desktop window: the app is added to the desktop
    /// icons at the pointer (its Start entry is untouched). False when there is no own
    /// desktop or the pointer is not on one.
    /// </summary>
    private bool TryDropOnDesktop(StartPress press)
    {
        OwnDesktop? desktop = _host.OwnDesktop;
        if (desktop is null || !User32.GetCursorPos(out POINT at))
        {
            return false;
        }

        // The desktop is under the whole screen: the pointer must be outside Start itself.
        PointInt32 origin = AppWindow.Position;
        if (at.X >= origin.X && at.X < origin.X + AppWindow.Size.Width
            && at.Y >= origin.Y && at.Y < origin.Y + AppWindow.Size.Height)
        {
            return false;
        }

        DesktopWindow? window = desktop.WindowAt(at.X, at.Y);
        if (window is null)
        {
            return false;
        }

        RECT bounds = window.MonitorBounds;
        DesktopIcon? icon = _host.DesktopIcons.Add(
            press.Pin.LaunchTarget, window.Device, press.Pin.Name,
            Math.Max(0, at.X - bounds.Left - 28), Math.Max(0, at.Y - bounds.Top - 14));
        if (icon is null)
        {
            Log.Warn("Start drag: the desktop is full; " + press.Pin.Name + " was not added.");
            return false;
        }

        return true;
    }
}
