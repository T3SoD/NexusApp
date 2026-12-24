using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using NexusApp.Models;

namespace NexusApp.Views;

/// <summary>
/// MOBIGLAS HUD primitives shared across every page so the app renders one
/// consistent hardlight-HUD language: chamfered panels (top-left + bottom-right
/// bevel), amber corner brackets / reticle framing, glowing color-coded status
/// chips, gradient state progress bars, toggle switches, and the page header.
/// Code-behind pages build their UI by composing these helpers.
/// </summary>
public static partial class Hud
{
    public static Brush Br(string k) => (Brush)Application.Current.FindResource(k);

    /// <summary>
    /// A frozen copy of a brush at the given opacity. Theme brushes bind Color with DynamicResource,
    /// and Clone() keeps that expression so Freeze() throws; CloneCurrentValue() copies the resolved colour.
    /// </summary>
    internal static Brush WithOpacity(Brush source, double opacity)
    {
        var b = source.CloneCurrentValue();
        b.Opacity = opacity;
        if (b.CanFreeze) b.Freeze();
        return b;
    }
    public static FontFamily Font(string k) => (FontFamily)Application.Current.FindResource(k);

    // Resolves either a SolidColorBrush key or a raw Color key to a Color, so callers
    // can pass "AccentBrush" or "AccentColor" without risking an InvalidCastException.
    public static Color Col(string k) => Application.Current.FindResource(k) switch
    {
        SolidColorBrush b => b.Color,
        Color c => c,
        _ => Colors.Transparent,
    };

    // ── Chamfered HUD panel ───────────────────────────────────────────────
    // A Grid whose background+border is a Path that bevels the TL + BR corners
    // (the MOBIGLAS panel silhouette). The geometry re-computes on resize.
    // Optional amber corner brackets and an amber outer glow.
    public static Grid Panel(UIElement content, double chamfer = 12, bool brackets = false,
                             bool glow = false, Brush? bg = null, Brush? border = null,
                             Thickness? padding = null, double bracketSize = 14, Brush? bracketBrush = null,
                             bool clipContent = false)
    {
        bg ??= Br("Bg2NavBrush");
        border ??= Br("NavBorderBrush");
        var frame = new Path { Fill = bg, Stroke = border, StrokeThickness = 1, SnapsToDevicePixels = true };
        if (glow)
            frame.Effect = new DropShadowEffect { Color = Col("AccentBrush"), BlurRadius = 22, ShadowDepth = 0, Opacity = 0.22 };

        var host = new Grid();
        host.Children.Add(frame);

        var cp = new ContentControl
        {
            Content = content, Margin = padding ?? new Thickness(16), Focusable = false,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
        };
        host.Children.Add(cp);

        if (brackets) host.Children.Add(BracketLayer(bracketSize, bracketBrush ?? Br("AccentStrongBrush")));

        host.SizeChanged += (_, _) =>
        {
            frame.Data = ChamferGeometry(host.ActualWidth, host.ActualHeight, chamfer);
            // Clip a flush-edge child (e.g. a status bar) to the bevel so it follows the chamfer.
            if (clipContent) cp.Clip = ChamferGeometry(cp.ActualWidth, cp.ActualHeight, chamfer);
        };
        return host;
    }

    public static Geometry ChamferGeometry(double w, double h, double c)
    {
        if (w <= 1 || h <= 1) return Geometry.Empty;
        c = Math.Min(c, Math.Min(w, h) / 2);
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new Point(c, 0.5), true, true);
            ctx.LineTo(new Point(w - 0.5, 0.5), true, false);          // top
            ctx.LineTo(new Point(w - 0.5, h - c), true, false);        // right
            ctx.LineTo(new Point(w - c, h - 0.5), true, false);        // BR bevel
            ctx.LineTo(new Point(0.5, h - 0.5), true, false);          // bottom
            ctx.LineTo(new Point(0.5, c), true, false);                // left
            ctx.LineTo(new Point(c, 0.5), true, false);                // TL bevel
        }
        g.Freeze();
        return g;
    }

    // L-shaped corner brackets as a non-interactive overlay. The panel chamfers the
    // top-left + bottom-right corners, so by default brackets sit only on the two SQUARE
    // corners (top-right + bottom-left) where they read cleanly. Pass squareOnly:false for
    // a full four-corner frame on a non-chamfered surface.
    public static Grid BracketLayer(double size, Brush brush, double thick = 1.5, double inset = 2, bool squareOnly = true)
    {
        var layer = new Grid { IsHitTestVisible = false, Margin = new Thickness(inset) };
        layer.Children.Add(Bracket(size, thick, brush, HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, thick, thick, 0)));
        layer.Children.Add(Bracket(size, thick, brush, HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(thick, 0, 0, thick)));
        if (!squareOnly)
        {
            layer.Children.Add(Bracket(size, thick, brush, HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(thick, thick, 0, 0)));
            layer.Children.Add(Bracket(size, thick, brush, HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(0, 0, thick, thick)));
        }
        return layer;
    }

    private static Border Bracket(double size, double thick, Brush brush, HorizontalAlignment h, VerticalAlignment v, Thickness t) => new()
    {
        Width = size, Height = size, HorizontalAlignment = h, VerticalAlignment = v,
        BorderBrush = brush, BorderThickness = t,
    };

    // ── Interactive chamfered card ────────────────────────────────────────
    // Like Panel, but built for clickable list rows: the chamfer Path is returned via `frame` so the
    // caller can recolor Fill/Stroke for hover/select, and a bracket layer is returned via `brackets`
    // (collapsed by default) to reveal on select. Geometry recomputes on resize.
    public static Grid CardFrame(UIElement content, out Path frame, out Grid brackets,
                                 double chamfer = 10, Thickness? padding = null)
    {
        frame = new Path { Fill = Br("Bg2NavBrush"), Stroke = Br("NavBorderBrush"), StrokeThickness = 1, SnapsToDevicePixels = true };
        var host = new Grid();
        host.Children.Add(frame);
        host.Children.Add(new ContentControl
        {
            Content = content, Margin = padding ?? new Thickness(13, 12, 12, 12), Focusable = false,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
        });
        brackets = BracketLayer(10, Br("AccentStrongBrush"));
        brackets.Visibility = Visibility.Collapsed;
        host.Children.Add(brackets);
        var f = frame;
        host.SizeChanged += (_, _) => f.Data = ChamferGeometry(host.ActualWidth, host.ActualHeight, chamfer);
        return host;
    }

    // ── Hover-highlight: swap a color on MouseEnter/MouseLeave ───────────────
    // Wires the two-statement "highlight color on hover, rest color otherwise" idiom shared by the
    // app's simplest list/card rows, so the pair lives once instead of being hand-duplicated at every
    // call site. apply(true) runs on MouseEnter, apply(false) on MouseLeave; the caller keeps full
    // control over which property changes (Fill, Foreground, Background, ...).
    public static void Hoverable(FrameworkElement host, Action<bool> apply)
    {
        host.MouseEnter += (_, _) => apply(true);
        host.MouseLeave += (_, _) => apply(false);
    }

    // ── Reticle: a 4-corner amber target frame (brighter/larger brackets) over a Grid ──
    public static void AttachReticle(Grid host, double size = 14)
        => host.Children.Add(BracketLayer(size, Br("AccentBrush"), 2, 2));

    // ── Status LED "alive" pulse: a slow looping opacity breathe while on, static (full) while off ──
    // Used by the GAME SESSION / BLUEPRINTS pills so a green (live) LED gently flashes; off LEDs stay solid.
    public static void PulseDot(UIElement dot, bool on)
    {
        // Reduce animations: hold the LED solid instead of breathing.
        if (on && !Motion.Reduced)
        {
            var anim = new System.Windows.Media.Animation.DoubleAnimation(1.0, 0.3, new Duration(TimeSpan.FromMilliseconds(Motion.BreatheMs)))
            {
                AutoReverse = true,
                RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever,
                EasingFunction = Motion.Breathe,
            };
            dot.BeginAnimation(UIElement.OpacityProperty, anim);
        }
        else
        {
            dot.BeginAnimation(UIElement.OpacityProperty, null);
            dot.Opacity = 1.0;
        }
    }

    // ── Status chip: tinted bg + colored border + glowing leading dot + mono label ──
    public static Border StatusChip(WorkOrderStatus status)
    {
        var (c, label) = status switch
        {
            WorkOrderStatus.Mining         => (Color.FromRgb(0x3B, 0x82, 0xF6), "MINING"),
            WorkOrderStatus.Refining       => (Color.FromRgb(0xFF, 0x9D, 0x4D), "REFINING"),
            WorkOrderStatus.ReadyToCollect => (Color.FromRgb(0x66, 0xE6, 0xA6), "READY"),
            _                              => (Color.FromRgb(0x7F, 0x8C, 0x8D), "COMPLETE"),
        };
        return Chip(c, label);
    }

    // Generic color-coded chip with a glowing dot.
    public static Border Chip(Color c, string label)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var dot = new Ellipse
        {
            Width = 6, Height = 6, Fill = new SolidColorBrush(c), Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Effect = new DropShadowEffect { Color = c, BlurRadius = 7, ShadowDepth = 0, Opacity = 0.9 },
        };
        row.Children.Add(dot);
        row.Children.Add(new TextBlock { Text = label, FontFamily = Font("MonoFont"), FontSize = 9, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(c), VerticalAlignment = VerticalAlignment.Center });
        return new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x1F, c.R, c.G, c.B)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, c.R, c.G, c.B)),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3),
            Padding = new Thickness(7, 2, 8, 2), HorizontalAlignment = HorizontalAlignment.Left, Child = row,
        };
    }

    // ── State progress bar: faint track + gradient fill color-coded by state + glow ──
    // Gray is the flat "Complete" treatment: a solid (non-gradient) fill with no glow, matching the
    // mock's dimmed-out completed-card look (formerly its own hand-built CompleteBar in MainWindow).
    public enum BarState { Cyan, Green, Amber, Blue, Gray }

    public static UIElement StateBar(double frac, BarState state = BarState.Cyan, double height = 6)
    {
        frac = Math.Max(0, Math.Min(1, frac));
        var c = state switch
        {
            BarState.Green => Color.FromRgb(0x66, 0xE6, 0xA6),
            BarState.Amber => Color.FromRgb(0xFF, 0xB2, 0x3E),
            BarState.Blue  => Color.FromRgb(0x5F, 0xA8, 0xFF),
            BarState.Gray  => Color.FromRgb(0x7F, 0x8C, 0x8D),
            _              => Color.FromRgb(0x7F, 0xE9, 0xE0),
        };
        var track = new Border { Height = height, CornerRadius = new CornerRadius(height / 2), Background = new SolidColorBrush(Color.FromArgb(0x1C, c.R, c.G, c.B)) };
        Brush fillBrush = state == BarState.Gray ? new SolidColorBrush(c) : new LinearGradientBrush(Color.FromArgb(0xCC, c.R, c.G, c.B), c, 0);
        var fill = new Border
        {
            Height = height, CornerRadius = new CornerRadius(height / 2), Background = fillBrush,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        // Gray (Complete) is deliberately flat: no glow, mirroring the dimmed-out completed-card look.
        if (state != BarState.Gray)
            fill.Effect = new DropShadowEffect { Color = c, BlurRadius = 8, ShadowDepth = 0, Opacity = 0.55 };
        var grid = new Grid();
        grid.Children.Add(track);
        var host = new Grid { HorizontalAlignment = HorizontalAlignment.Stretch };
        host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0001, frac), GridUnitType.Star) });
        host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0001, 1 - frac), GridUnitType.Star) });
        Grid.SetColumn(fill, 0); host.Children.Add(fill);
        grid.Children.Add(host);
        return grid;
    }

    // ── Row card: flat (non-chamfered) chrome for the dossier's hand-built price/yield/found-in/
    // value-summary rows - a Bg2Nav-on-NavBorder rounded rect around whatever content grid the
    // caller builds, so the six literal chrome values (margin/padding/radius/bg/border/thickness)
    // live once instead of at four independent call sites.
    public static Border RowCard(UIElement content, double marginBottom = 4) => new()
    {
        Margin = new Thickness(0, 0, 0, marginBottom),
        Padding = new Thickness(12, 7, 12, 7),
        CornerRadius = new CornerRadius(6),
        Background = Br("Bg2NavBrush"),
        BorderBrush = Br("NavBorderBrush"),
        BorderThickness = new Thickness(1),
        Child = content,
    };

    // ── Page header: leading glow dash + eyebrow + display title + subtitle + right action slot ──
    public static UIElement Header(string eyebrow, string title, string subtitle, UIElement? action = null)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 18) };
        var left = new StackPanel();

        var eb = new StackPanel { Orientation = Orientation.Horizontal };
        eb.Children.Add(new Border
        {
            Width = 16, Height = 2, Background = Br("AccentBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
            Effect = new DropShadowEffect { Color = Col("AccentBrush"), BlurRadius = 7, ShadowDepth = 0, Opacity = 0.8 },
        });
        eb.Children.Add(new TextBlock { Text = eyebrow, FontFamily = Font("UiFont"), FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = Br("AccentBrush"), VerticalAlignment = VerticalAlignment.Center });
        left.Children.Add(eb);

        left.Children.Add(new TextBlock { Text = title, FontFamily = Font("DisplayFont"), FontSize = 26, FontWeight = FontWeights.Bold, Foreground = Br("FgBrush"), Margin = new Thickness(0, 4, 0, 0) });
        if (!string.IsNullOrEmpty(subtitle))
            left.Children.Add(new TextBlock { Text = subtitle, FontFamily = Font("UiFont"), FontSize = 12.5, Foreground = Br("FgDimBrush"), Margin = new Thickness(0, 4, 0, 0) });
        g.Children.Add(left);

        if (action != null)
        {
            if (action is FrameworkElement fe) { fe.HorizontalAlignment = HorizontalAlignment.Right; fe.VerticalAlignment = VerticalAlignment.Top; }
            g.Children.Add(action);
        }
        return g;
    }

    // ── Amber notice strip ────────────────────────────────────────────────
    // Shared chrome for the amber notice strips (Operations' relaunch / consent / update /
    // updated-to strips, and the market data consent host above the decoder, codex and
    // tracker pages): icon box + eyebrow + wrapping body + optional action buttons +
    // optional dismiss. Geometry and colors are the approved relaunch-strip values; only
    // the words differ. danger paints the same chrome red, for a feature that is blocked.
    internal static FrameworkElement NoticeStrip(string eyebrow, string bodyText, IEnumerable<Button> actions, Action? onDismiss,
                                                 bool danger = false)
    {
        var accent = Br(danger ? "DangerBrush" : "AccentBrush");
        var line = danger ? new SolidColorBrush(Color.FromArgb(0x6B, 0xFF, 0x6B, 0x6B)) : Br("AccentStrongBrush");
        var iconFill = danger ? Color.FromArgb(0x0F, 0xFF, 0x6B, 0x6B) : Color.FromArgb(0x0F, 0xFF, 0xB2, 0x3E);
        var panelFill = danger ? Color.FromArgb(0x14, 0xFF, 0x6B, 0x6B) : Color.FromArgb(0x14, 0xFF, 0xB2, 0x3E);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // icon
        grid.ColumnDefinitions.Add(new ColumnDefinition());                             // eyebrow + message
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // action + dismiss buttons

        // Glyph in a 30x30 amber-line box (mock .rs-icon: 1px amber-line border, radius 4,
        // bg rgba(255,178,62,0.06)); the 17px viewbox glyph is centered inside it.
        var icon = new Border
        {
            Width = 30, Height = 30, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(4, 0, 14, 0),
            BorderBrush = line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
            Background = new SolidColorBrush(iconFill),
            Child = new Viewbox
            {
                Width = 17, Height = 17,
                Child = new Path
                {
                    Data = Geometry.Parse("M21,12 A9,9 0 1 1 18,5.3 M21,4 L21,9 L16,9"),
                    Stroke = accent, StrokeThickness = 1.7, Fill = Brushes.Transparent,
                    Width = 24, Height = 24, Stretch = Stretch.Uniform,
                },
            },
        };
        Grid.SetColumn(icon, 0); grid.Children.Add(icon);

        var body = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        body.Children.Add(new TextBlock
        {
            Text = eyebrow, FontFamily = Font("DisplayFont"), FontSize = 10, FontWeight = FontWeights.Bold,
            Foreground = accent, Margin = new Thickness(0, 0, 0, 5),
        });
        body.Children.Add(new TextBlock
        {
            Text = bodyText, FontFamily = Font("UiFont"), FontSize = 12.5, Foreground = Br("FgBrush"),
            TextWrapping = TextWrapping.Wrap, MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left,
        });
        Grid.SetColumn(body, 1); grid.Children.Add(body);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        foreach (var b in actions) { b.Margin = new Thickness(14, 0, 0, 0); buttons.Children.Add(b); }
        if (onDismiss != null)
        {
            var dismiss = StripButton("Dismiss");
            dismiss.Click += (_, _) => onDismiss();
            buttons.Children.Add(dismiss);
        }
        Grid.SetColumn(buttons, 2); grid.Children.Add(buttons);

        var panel = Panel(grid, chamfer: 12, padding: new Thickness(14, 12, 14, 12),
                          bg: new SolidColorBrush(panelFill),
                          border: line);
        // Left edge accent in the strip colour (mock .relaunch-strip::before: 2px bar, 10px top/bottom inset, radius 2, amber glow).
        panel.Children.Add(new Border
        {
            Width = 2, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Stretch,
            Margin = new Thickness(0, 10, 0, 10), CornerRadius = new CornerRadius(2),
            Background = accent, IsHitTestVisible = false,
            Effect = new DropShadowEffect { Color = Col(danger ? "DangerColor" : "AccentColor"), BlurRadius = 8, ShadowDepth = 0, Opacity = 0.8 },
        });
        System.Windows.Automation.AutomationProperties.SetName(panel, eyebrow);
        panel.Margin = new Thickness(0, 0, 0, 16);
        return panel;
    }

    // The strips' shared action button (the approved relaunch-strip dismiss geometry).
    internal static Button StripButton(string label) => new()
    {
        Content = label,
        Style = (Style)Application.Current.FindResource("NexusButton"),
        Padding = new Thickness(13, 6, 13, 6),
        Margin = new Thickness(14, 0, 0, 0),
        VerticalAlignment = VerticalAlignment.Top,
    };

    // ── Toggle switch: amber slider track + glowing knob (click flips IsOn) ──
    public sealed class ToggleSwitch : Button
    {
        private readonly Border _track;
        private readonly Border _knob;
        private readonly TranslateTransform _knobT = new();
        private bool _isOn;

        public bool IsOn
        {
            get => _isOn;
            set { if (_isOn == value) return; _isOn = value; Apply(); OnToggled?.Invoke(value); }
        }
        public Action<bool>? OnToggled;

        /// <summary>Set the visual state WITHOUT firing OnToggled - for re-syncing a mirrored toggle
        /// from shared state, so it never re-triggers the underlying start/stop action.</summary>
        public void SetOnSilently(bool on) { _isOn = on; Apply(); }

        public ToggleSwitch(bool isOn = false)
        {
            _isOn = isOn;
            Background = Brushes.Transparent; BorderThickness = new Thickness(0); Cursor = System.Windows.Input.Cursors.Hand;
            Focusable = true; Padding = new Thickness(0);

            _track = new Border { Width = 38, Height = 20, CornerRadius = new CornerRadius(10) };
            _knob = new Border
            {
                Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Margin = new Thickness(3, 0, 3, 0),
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left,
                RenderTransform = _knobT,
            };
            var g = new Grid();
            g.Children.Add(_track);
            g.Children.Add(_knob);

            Template = null;
            Content = g;
            // Buttons keep their chrome template; strip it to just the content.
            var tmpl = new ControlTemplate(typeof(Button));
            var presenter = new System.Windows.FrameworkElementFactory(typeof(ContentPresenter));
            tmpl.VisualTree = presenter;
            Template = tmpl;

            Click += (_, _) => IsOn = !_isOn;
            Apply();
        }

        private void Apply()
        {
            _track.Background = _isOn ? Br("AccentBrush") : Br("Bg3Brush");
            _track.BorderBrush = _isOn ? Br("AccentBrush") : Br("NavBorderBrush");
            _track.BorderThickness = new Thickness(1);
            // Slide the knob between ends (track 38 - knob 14 - margins 3/3 = 18px travel) instead of snapping.
            double knobX = _isOn ? 18 : 0;
            if (Motion.Reduced) { _knobT.BeginAnimation(TranslateTransform.XProperty, null); _knobT.X = knobX; }
            else _knobT.BeginAnimation(TranslateTransform.XProperty,
                new System.Windows.Media.Animation.DoubleAnimation(knobX, new Duration(TimeSpan.FromMilliseconds(Motion.HoverMs)))
                { EasingFunction = Motion.SlideOut });
            _knob.Background = _isOn ? Br("OnAccentBrush") : Br("FgDimBrush");
            _track.Effect = _isOn ? new DropShadowEffect { Color = Col("AccentBrush"), BlurRadius = 10, ShadowDepth = 0, Opacity = 0.6 } : null;
        }
    }
}
