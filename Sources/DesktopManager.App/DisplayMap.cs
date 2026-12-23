using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;

namespace DesktopManager.App;

internal sealed record DisplayTile(MonitorTopologyItem Item, MonitorPosition Bounds, int Number, int? Scale, int? Hertz) {
    internal string Label => Item.TopologyName;
    internal int Width => Bounds.Right - Bounds.Left;
    internal int Height => Bounds.Bottom - Bounds.Top;
    internal string Resolution => $"{Width} × {Height}";
    internal string Position => $"{Bounds.Left}, {Bounds.Top}";
    internal string ScaleText => Scale.HasValue ? $"{Scale}%" : "Unknown";

    internal static IReadOnlyList<DisplayTile> Read(Monitors service) {
        var items = service.GetMonitorTopology(refresh: true).Items;
        var snapshots = service.GetMonitorSnapshots();
        return items.Select((item, index) => {
            var monitor = item.Monitor;
            var dpi = snapshots.FirstOrDefault(s => s.DeviceName == monitor.DeviceName)?.DpiX;
            int? hz = null;
            try {
                hz = monitor.ReadSnapshotMode().RefreshRate;
            } catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception) {
                // A virtual display may have no reported mode.
            }
            return new DisplayTile(item, monitor.Position, index + 1, dpi.HasValue ? (int)Math.Round(dpi.Value * 100d / 96) : null, hz);
        }).Where(t => t.Width > 0 && t.Height > 0).ToArray();
    }
}

internal sealed partial class DisplayMap : Grid {
    private static readonly uint[] LightColors = [0x208747, 0x1168BB, 0x8048B9, 0xC05613, 0x08777C, 0xAD4076];
    private static readonly uint[] DarkColors = [0x87CF63, 0x52ABFF, 0xC28BFF, 0xFFAB42, 0x5CDED4, 0xFC75AC];
    private readonly Canvas _surface = new();
    private IReadOnlyList<DisplayTile> _items = Array.Empty<DisplayTile>();
    private bool _compact;
    private bool Dark => ActualTheme == ElementTheme.Dark;
    private DisplayTile? _selected;
    private double _scale;
    private Windows.Foundation.Point _origin;
    private Border? _moving;
    internal event Action<DisplayTile>? Selected;
    internal event Action<DisplayTile, int, int>? Proposed;

    public DisplayMap() {
        Children.Add(_surface);
        SizeChanged += (_, _) => Render();
        ActualThemeChanged += (_, _) => Render();
    }

    internal static SolidColorBrush Brush(uint rgb, byte opacity = 255) =>
        new(ColorHelper.FromArgb(opacity, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));

    internal static SolidColorBrush Accent(DisplayTile tile, bool dark = false) =>
        Brush((dark ? DarkColors : LightColors)[(tile.Number - 1) % LightColors.Length]);

    internal void Show(IReadOnlyList<DisplayTile> items, DisplayTile? selected, bool compact = false) {
        _items = items;
        _selected = selected;
        _compact = compact;
        Render();
    }

    private void Render() {
        _moving = null;
        _surface.Children.Clear();
        double width = ActualWidth, height = ActualHeight;
        if (width < 30 || height < 30) {
            return;
        }
        _surface.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, width, height) };
        if (!_compact) {
            // Use one geometry for the alignment grid rather than thousands of UI elements.
            var dots = new GeometryGroup();
            for (double y = 10; y < height; y += 18) {
                for (double x = 10; x < width; x += 18) {
                    dots.Children.Add(new EllipseGeometry { Center = new(x, y), RadiusX = 0.8, RadiusY = 0.8 });
                }
            }
            _surface.Children.Add(new Microsoft.UI.Xaml.Shapes.Path { Data = dots, Fill = Brush(Dark ? 0x343B44u : 0xDBE0E7u), IsHitTestVisible = false });
        }
        if (_items.Count == 0) {
            _surface.Children.Add(new TextBlock { Text = "No connected displays", Margin = new Thickness(12) });
            return;
        }
        int left = _items.Min(d => d.Bounds.Left), top = _items.Min(d => d.Bounds.Top);
        double spanX = (double)_items.Max(d => d.Bounds.Right) - left;
        double spanY = (double)_items.Max(d => d.Bounds.Bottom) - top;
        double padding = _compact ? 6 : 24;
        _scale = Math.Min((width - padding) / spanX, (height - padding) / spanY);
        foreach (var item in _items) {
            double gap = _compact ? 4 : 9;
            double w = Math.Max(5, item.Width * _scale - gap), h = Math.Max(5, item.Height * _scale - gap);
            var card = Tile(item, w, h);
            Canvas.SetLeft(card, (width - spanX * _scale + gap) / 2 + (item.Bounds.Left - left) * _scale);
            Canvas.SetTop(card, (height - spanY * _scale + gap) / 2 + (item.Bounds.Top - top) * _scale);
            _surface.Children.Add(card);
        }
    }

    private Border Tile(DisplayTile tile, double width, double height) {
        bool dark = Dark;
        var accent = Accent(tile, dark);
        var text = Brush(dark ? 0xF5F7FCu : 0x203144u);
        var layout = new Grid();
        bool inset = _compact || (height < 110 && width < 220);
        // Reserve the same space below every title for the optional Primary line.
        bool full = !_compact && height >= 130;
        var info = new StackPanel { VerticalAlignment = full ? VerticalAlignment.Top : VerticalAlignment.Center, Spacing = 3,
            HorizontalAlignment = _compact ? HorizontalAlignment.Left : HorizontalAlignment.Center,
            Margin = inset ? new Thickness(32, 0, 2, 0) : new Thickness(2, full ? (height - 100) / 2 : 2, 2, 2) };
        void Line(string value, double size, SolidColorBrush ink, bool bold = false) {
            info.Children.Add(new TextBlock { Text = value, FontSize = size, Foreground = ink,
                TextAlignment = _compact ? TextAlignment.Left : TextAlignment.Center,
                FontWeight = bold ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis });
        }
        bool strip = height < 64 && width >= 80 && height >= 16;
        if (!strip && width > 105 && height > 38) {
            Line(tile.Label, inset ? 13 : 17, _compact ? text : accent, true);
            if (height >= 64) {
                Line(tile.Resolution, _compact ? 11 : 13, text);
            }
            if (height >= (_compact ? 70 : 100)) {
                Line(_compact ? tile.Position + (tile.Item.Monitor.IsPrimary ? " • Primary" : "") : "Scale " + tile.ScaleText, _compact ? 11 : 13, text);
            }
            if (full && tile.Item.Monitor.IsPrimary) {
                Line("☆  Primary", 12, text, true);
            }
            layout.Children.Add(info);
        }
        var card = new Border {
            Width = width, Height = height, CornerRadius = new CornerRadius(5),
            BorderBrush = accent, BorderThickness = new Thickness(tile == _selected ? 3 : 1.5),
            Background = Brush((dark ? DarkColors : LightColors)[(tile.Number - 1) % LightColors.Length], 31),
            Child = layout
        };
        bool small = strip || height < 38 || width < 50;
        if (strip) {
            var title = new TextBlock { Text = _compact ? tile.Resolution : width >= 155 ? $"{tile.Label} · {tile.Resolution}" : tile.Label,
                Foreground = text, FontSize = width < 110 ? 10 : 11, Margin = new Thickness(height >= 28 ? 30 : 24, 0, 2, 0),
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            layout.Children.Add(title);
        }
        double badge = Math.Clamp(Math.Min(width, height) - 6, 12, 22);
        // On very short strips a filled badge would touch the selection border.
        bool inline = strip && height < 26;
        var button = new Button { Content = tile.Number.ToString(), Foreground = inline ? accent : Brush(dark ? 0x102032u : 0xFFFFFFu),
            Background = inline ? Brush(0, 0) : accent, BorderThickness = new Thickness(0), Padding = new Thickness(0), Width = badge, Height = badge, MinWidth = 0, MinHeight = 0,
            FontSize = badge < 16 ? 10 : 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Margin = strip ? new Thickness(3, 0, 0, 0) : new Thickness(small ? 0 : inset ? 5 : 9),
            HorizontalAlignment = small && !strip ? HorizontalAlignment.Center : HorizontalAlignment.Left,
            VerticalAlignment = small ? VerticalAlignment.Center : VerticalAlignment.Top };
        AutomationProperties.SetName(button, $"Select display {tile.Number}, {tile.Label}");
        layout.Children.Add(button);
        ToolTipService.SetToolTip(card, $"{tile.Number} • {tile.Label} • {tile.Resolution} • {tile.ScaleText} • {tile.Position}");
        button.Click += (_, _) => Selected?.Invoke(tile);
        bool dragged = false;
        card.Tapped += (_, e) => {
            if (!dragged && e.OriginalSource is not Button) {
                Selected?.Invoke(tile);
            }
        };
        if (!_compact && !tile.Item.Monitor.IsPrimary) {
            card.PointerPressed += (_, e) => {
                dragged = false;
                var point = e.GetCurrentPoint(_surface);
                if (point.Properties.IsLeftButtonPressed && card.CapturePointer(e.Pointer)) {
                    _origin = point.Position;
                    _moving = card;
                }
            };
            card.PointerMoved += (_, e) => {
                if (_moving != card) {
                    return;
                }
                var point = e.GetCurrentPoint(_surface).Position;
                double x = point.X - _origin.X, y = point.Y - _origin.Y;
                if (Math.Abs(x) + Math.Abs(y) > 4 || dragged) {
                    dragged = true;
                    card.RenderTransform = new TranslateTransform { X = x, Y = y };
                }
            };
            card.PointerReleased += (_, e) => {
                if (_moving != card) {
                    return;
                }
                _moving = null;
                card.ReleasePointerCapture(e.Pointer);
                if (dragged && card.RenderTransform is TranslateTransform transform) {
                    Proposed?.Invoke(tile, tile.Bounds.Left + (int)Math.Round(transform.X / _scale),
                        tile.Bounds.Top + (int)Math.Round(transform.Y / _scale));
                    e.Handled = true;
                }
            };
            card.PointerCaptureLost += (_, _) => {
                if (_moving == card) {
                    _moving = null;
                    card.RenderTransform = null;
                }
            };
        }
        return card;
    }
}
