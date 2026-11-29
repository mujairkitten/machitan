using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Xml.Linq;
using Machitan.Core;
using Machitan.Shell;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Machitan.Widgets;

/// <summary>
/// The RSS news widget (Widgets batch 2): headlines from feeds the user adds (none are built in). It fetches each feed, reads RSS 2.0 and Atom, and shows the newest headlines first; a headline opens its link in the browser. The feeds live in the widget's Data, so they are the user's, and the log never sees them (or the headlines). A feed that cannot be read says so and is never fatal. Headlines wrap to the card's width, and the add row is a star-sized box beside an auto-sized Add button (Sam's screenshot: the box used to overflow its column and sit under the button). The count choice is applied at fetch time, so changing it fetches again.
/// </summary>
internal sealed class RssNewsWidget : WidgetView
{
    private const string FeedsKey = "Feeds";
    private const string CountKey = "Count";
    private const string ShowImagesKey = "Images";
    private const string AutoKey = "AutoRefresh";
    private const string IntervalKey = "RefreshMinutes";
    private const int MaxFeeds = 10;

    /// <summary>The media namespace (media:thumbnail, media:content).</summary>
    private const string MediaNamespace = "http://search.yahoo.com/mrss/";

    private readonly DispatcherQueueTimer _tick;
    private bool _busy;
    private bool _shown;
    private int _appliedCount = -1;
    private int _appliedInterval = -1;
    private bool _appliedAuto;
    private List<FeedResult> _feeds = new();
    private StackPanel? _list;
    private TextBlock? _empty;

    internal RssNewsWidget(ShellHost host, WidgetItem item)
        : base(host, item)
    {
        _tick = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _tick.Interval = TimeSpan.FromMinutes(15);
        _tick.IsRepeating = true;
        _tick.Tick += (_, _) => { _ = RefreshAsync(); };
    }

    internal override double DesktopHeightDip => 300;

    internal override bool HasOptions => true;

    internal override FrameworkElement Build()
    {
        _list = new StackPanel { Spacing = 8 };
        _empty = new TextBlock
        {
            Text = Strings.WgRssNone,
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.8,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var content = new Grid();
        content.Children.Add(_list);
        content.Children.Add(_empty);
        var scroller = new ScrollViewer
        {
            Content = content,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };

        // The add-a-feed row stays at the bottom, below the headlines; the refresh button
        // sits in the card's header row (HeaderAction), before the "..." button.
        var panel = new Grid();
        panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.Children.Add(scroller);
        Grid addRow = AddRow();
        Grid.SetRow(addRow, 1);
        panel.Children.Add(addRow);
        _appliedCount = Count();
        _appliedInterval = IntervalMinutes();
        _appliedAuto = AutoOn();
        _ = RefreshAsync();
        return panel;
    }

    internal override void SetShown(bool shown)
    {
        _shown = shown;
        if (shown)
        {
            _ = RefreshAsync();
            if (AutoOn())
            {
                _tick.Start();
            }
        }
        else
        {
            _tick.Stop();
        }
    }

    internal override FrameworkElement BuildOptions()
    {
        return OptionsPanel(
            Switch(Strings.WgRssImages, ShowImagesKey, false),
            Choice(Strings.WgRssCount, CountKey, "5",
                ("3", "3"),
                ("5", "5"),
                ("10", "10")),
            Switch(Strings.WgRssAutoRefresh, AutoKey, true),
            Choice(Strings.WgRssInterval, IntervalKey, "15",
                ("5", Fmt.F(Strings.WgMinutes, 5)),
                ("15", Fmt.F(Strings.WgMinutes, 15)),
                ("30", Fmt.F(Strings.WgMinutes, 30)),
                ("60", Fmt.F(Strings.WgMinutes, 60))));
    }

    private protected override void ApplyOptions()
    {
        // The count and the refresh settings are applied where they act (the fetch and the
        // timer); a change to them fetches again, a change to the images alone just redraws.
        int count = Count();
        int interval = IntervalMinutes();
        bool auto = AutoOn();
        _tick.Interval = TimeSpan.FromMinutes(interval);
        if (auto)
        {
            if (_shown)
            {
                _tick.Start();
            }
        }
        else
        {
            _tick.Stop();
        }

        if (count != _appliedCount || interval != _appliedInterval || auto != _appliedAuto)
        {
            _appliedCount = count;
            _appliedInterval = interval;
            _appliedAuto = auto;
            _ = RefreshAsync();
        }

        Show();
    }

    /// <summary>The refresh button, in the card's header row, before the "..." button (made fresh each time the host asks for it).</summary>
    internal override FrameworkElement? HeaderAction()
    {
        var refresh = new Button
        {
            Content = new FontIcon { Glyph = "\uE72C", FontSize = 14 },
            Width = 32,
            Height = 28,
            Padding = new Thickness(0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(4),
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(refresh, Strings.WgRssRefresh);
        ToolTipService.SetToolTip(refresh, Strings.WgRssRefresh);
        refresh.Click += (_, _) => { _ = RefreshAsync(); };
        return refresh;
    }

    /// <summary>The feed addresses, in the order they were added (at most 10).</summary>
    private List<string> FeedUrls()
    {
        var urls = new List<string>();
        foreach (string line in Option(FeedsKey, string.Empty).Split('\n'))
        {
            string url = line.Trim();
            if (url.Length > 0)
            {
                urls.Add(url);
            }
        }

        return urls;
    }

    private void SaveFeeds(List<string> urls)
    {
        Host.WidgetItems.SetData(Item.Id, FeedsKey, string.Join("\n", urls));
    }

    private async Task RefreshAsync()
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        try
        {
            List<string> urls = FeedUrls();
            if (urls.Count == 0)
            {
                _feeds = new List<FeedResult>();
                Show();
                return;
            }

            int perFeed = Count();
            Task<FeedResult>[] tasks = urls.Select(url => FetchAsync(url, perFeed)).ToArray();
            FeedResult[] results = await Task.WhenAll(tasks);
            _feeds = results.ToList();
            Show();
        }
        finally
        {
            _busy = false;
        }
    }

    private int Count()
    {
        return int.TryParse(Option(CountKey, "5"), out int count) ? Math.Clamp(count, 1, 10) : 5;
    }

    private int IntervalMinutes()
    {
        return int.TryParse(Option(IntervalKey, "15"), out int minutes) ? Math.Clamp(minutes, 5, 60) : 15;
    }

    private bool AutoOn()
    {
        return OptionOn(AutoKey, true);
    }

    private bool ShowImages()
    {
        return OptionOn(ShowImagesKey, false);
    }

    /// <summary>One feed's headlines; a failed feed keeps its header and says so (never fatal).</summary>
    private async Task<FeedResult> FetchAsync(string url, int perFeed)
    {
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            client.DefaultRequestHeaders.UserAgent.TryParseAdd("Machitan/0.1");
            string body = await client.GetStringAsync(url);
            XDocument doc = XDocument.Parse(body);
            var items = new List<(string Title, string Link, DateTimeOffset? When, string Image)>();
            string title = string.Empty;
            if (doc.Root is not null && doc.Root.Name.LocalName == "rss")
            {
                XElement? channel = doc.Root.Element("channel");
                if (channel is null)
                {
                    return new FeedResult(url, string.Empty, items, Failed: true);
                }

                title = (channel.Element("title")?.Value ?? string.Empty).Trim();
                foreach (XElement entry in channel.Elements("item"))
                {
                    string headline = (entry.Element("title")?.Value ?? string.Empty).Trim();
                    string link = (entry.Element("link")?.Value ?? string.Empty).Trim();
                    if (headline.Length == 0 || link.Length == 0)
                    {
                        continue;
                    }

                    items.Add((headline, link, ParseDate(entry.Element("pubDate")?.Value), ImageOf(entry)));
                }
            }
            else if (doc.Root is not null && doc.Root.Name.LocalName == "feed")
            {
                title = (doc.Root.Element(Atom("title"))?.Value ?? string.Empty).Trim();
                foreach (XElement entry in doc.Root.Elements(Atom("entry")))
                {
                    string headline = (entry.Element(Atom("title"))?.Value ?? string.Empty).Trim();
                    string link = Link(entry);
                    if (headline.Length == 0 || link.Length == 0)
                    {
                        continue;
                    }

                    items.Add((headline, link, ParseDate(entry.Element(Atom("updated"))?.Value ?? entry.Element(Atom("published"))?.Value), ImageOf(entry)));
                }
            }
            else
            {
                return new FeedResult(url, string.Empty, items, Failed: true);
            }

            var ordered = items
                .OrderByDescending(item => item.When.HasValue)
                .ThenByDescending(item => item.When ?? DateTimeOffset.MinValue)
                .Take(perFeed)
                .ToList();
            return new FeedResult(url, title, ordered, Failed: false);
        }
        catch (Exception)
        {
            return new FeedResult(url, string.Empty, new List<(string Title, string Link, DateTimeOffset? When, string Image)>(), Failed: true);
        }
    }

    /// <summary>An Atom element (its namespace is the Atom one).</summary>
    private static XName Atom(string local)
    {
        return XName.Get(local, "http://www.w3.org/2005/Atom");
    }

    /// <summary>A media element (media:thumbnail, media:content).</summary>
    private static XName Media(string local)
    {
        return XName.Get(local, MediaNamespace);
    }

    /// <summary>The entry's link (its rel="alternate" one, or any link with a href).</summary>
    private static string Link(XElement entry)
    {
        foreach (XElement link in entry.Elements(Atom("link")))
        {
            string rel = link.Attribute("rel")?.Value ?? "alternate";
            if (rel == "alternate")
            {
                return (link.Attribute("href")?.Value ?? string.Empty).Trim();
            }
        }

        return (entry.Element(Atom("link"))?.Attribute("href")?.Value ?? string.Empty).Trim();
    }

    /// <summary>A headline's picture, when the feed gives one (media:thumbnail, media:content, an image enclosure, or an Atom image link); empty otherwise.</summary>
    private static string ImageOf(XElement entry)
    {
        XElement? thumb = entry.Element(Media("thumbnail"));
        if (thumb is not null && HttpImage(thumb.Attribute("url")?.Value) is string thumbUrl)
        {
            return thumbUrl;
        }

        foreach (XElement content in entry.Elements(Media("content")))
        {
            string medium = content.Attribute("medium")?.Value ?? string.Empty;
            string type = content.Attribute("type")?.Value ?? string.Empty;
            if ((medium == "image" || type.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                && HttpImage(content.Attribute("url")?.Value) is string contentUrl)
            {
                return contentUrl;
            }
        }

        foreach (XElement enclosure in entry.Elements("enclosure"))
        {
            string type = enclosure.Attribute("type")?.Value ?? string.Empty;
            if (type.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
                && HttpImage(enclosure.Attribute("url")?.Value) is string enclosureUrl)
            {
                return enclosureUrl;
            }
        }

        foreach (XElement link in entry.Elements(Atom("link")))
        {
            string rel = link.Attribute("rel")?.Value ?? string.Empty;
            string type = link.Attribute("type")?.Value ?? string.Empty;
            if (rel == "enclosure" && type.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
                && HttpImage(link.Attribute("href")?.Value) is string linkUrl)
            {
                return linkUrl;
            }
        }

        return string.Empty;
    }

    /// <summary>The address when it is an http(s) address, else null.</summary>
    private static string? HttpImage(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return null;
        }

        string url = address.Trim();
        return Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? url
            : null;
    }

    private static DateTimeOffset? ParseDate(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return DateTimeOffset.TryParse(text.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset when) ? when : null;
    }

    private void Show()
    {
        if (_list is null || _empty is null)
        {
            return;
        }

        _list.Children.Clear();
        if (_feeds.Count == 0)
        {
            _empty.Visibility = Visibility.Visible;
            _empty.Text = Strings.WgRssNone;
            return;
        }

        _empty.Visibility = Visibility.Collapsed;
        bool images = ShowImages();
        foreach (FeedResult feed in _feeds)
        {
            string title = feed.Title.Length > 0 ? feed.Title : FeedHost(feed.Url);
            var header = new Grid { ColumnSpacing = 4 };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var name = new TextBlock
            {
                Text = title,
                FontWeight = FontWeights.SemiBold,
                FontSize = 13,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var remove = new Button
            {
                Content = new FontIcon { Glyph = "\uE711", FontSize = 11 },
                Padding = new Thickness(6, 4, 6, 4),
                MinWidth = 28,
                MinHeight = 24,
            };
            AutomationProperties.SetName(remove, Strings.WgRssRemove);
            remove.Click += (_, _) => RemoveFeed(feed.Url);
            header.Children.Add(name);
            Grid.SetColumn(remove, 1);
            header.Children.Add(remove);
            _list.Children.Add(header);

            if (feed.Failed)
            {
                _list.Children.Add(new TextBlock
                {
                    Text = Strings.WgRssFailed,
                    FontSize = 12,
                    Opacity = 0.7,
                    TextWrapping = TextWrapping.Wrap,
                });
                continue;
            }

            foreach (var item in feed.Items)
            {
                string headline = item.Title;
                string link = item.Link;
                var text = new TextBlock
                {
                    Text = headline,
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 13,
                };
                var button = new HyperlinkButton
                {
                    Content = text,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Padding = new Thickness(0),
                    FontSize = 13,
                };
                AutomationProperties.SetName(button, headline);
                button.Click += (_, _) => { _ = Launcher.Start(link); };
                if (!images || item.Image.Length == 0)
                {
                    _list.Children.Add(button);
                    continue;
                }

                var row = new Grid { ColumnSpacing = 8 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var thumb = new Image
                {
                    Width = 48,
                    Height = 48,
                    Stretch = Stretch.UniformToFill,
                    VerticalAlignment = VerticalAlignment.Top,
                };
                thumb.ImageFailed += (_, _) => { thumb.Visibility = Visibility.Collapsed; };
                try
                {
                    thumb.Source = new BitmapImage(new Uri(item.Image)) { DecodePixelWidth = 96 };
                }
                catch (Exception)
                {
                    thumb.Visibility = Visibility.Collapsed;
                }

                row.Children.Add(thumb);
                Grid.SetColumn(button, 1);
                row.Children.Add(button);
                _list.Children.Add(row);
            }
        }
    }

    private static string FeedHost(string url)
    {
        try
        {
            return new Uri(url).Host;
        }
        catch (Exception)
        {
            return url;
        }
    }

    private void RemoveFeed(string url)
    {
        List<string> urls = FeedUrls();
        urls.Remove(url);
        SaveFeeds(urls);
        _ = RefreshAsync();
    }

    /// <summary>The add-a-feed row, in the widget itself (not in Customize): an address and an Add button. The box has no minimum width, so in a narrow card it shrinks instead of sitting under the button.</summary>
    private Grid AddRow()
    {
        var box = new TextBox
        {
            PlaceholderText = Strings.WgRssFeedHint,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinWidth = 0,
        };
        AutomationProperties.SetName(box, Strings.WgRssFeedHint);
        var add = new Button { Content = Strings.WgRssAdd };
        AutomationProperties.SetName(add, Strings.WgRssAdd);
        void Add()
        {
            string url = box.Text.Trim();
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                return;
            }

            List<string> urls = FeedUrls();
            if (urls.Contains(url, StringComparer.OrdinalIgnoreCase))
            {
                box.Text = string.Empty;
                return;
            }

            urls.Add(url);
            if (urls.Count > MaxFeeds)
            {
                urls.RemoveRange(MaxFeeds, urls.Count - MaxFeeds);
            }

            SaveFeeds(urls);
            box.Text = string.Empty;
            _ = RefreshAsync();
        }

        add.Click += (_, _) => Add();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                Add();
            }
        };
        var row = new Grid { Margin = new Thickness(0, 8, 0, 0), ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(box);
        Grid.SetColumn(add, 1);
        row.Children.Add(add);
        return row;
    }

    private sealed record FeedResult(string Url, string Title, List<(string Title, string Link, DateTimeOffset? When, string Image)> Items, bool Failed);
}
