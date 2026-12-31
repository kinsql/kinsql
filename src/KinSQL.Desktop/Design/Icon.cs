using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace KinSQL.Desktop.Design;

/// <summary>Draws an icon with the color of the text around it.</summary>
public sealed class Icon : Control
{
    private const double Drawn = 24;
    private const double Stroke = 1.75;

    private static readonly ConcurrentDictionary<IconKind, Geometry> Shapes = [];

    public static readonly StyledProperty<IconKind> KindProperty = AvaloniaProperty.Register<Icon, IconKind>(nameof(Kind));
    public static readonly StyledProperty<double> SizeProperty = AvaloniaProperty.Register<Icon, double>(nameof(Size), 14);
    public static readonly StyledProperty<bool> IsFilledProperty = AvaloniaProperty.Register<Icon, bool>(nameof(IsFilled));
    public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<Icon>();

    static Icon()
    {
        AffectsRender<Icon>(KindProperty, IsFilledProperty, ForegroundProperty, SizeProperty);
        AffectsMeasure<Icon>(SizeProperty);
    }

    public IconKind Kind { get => GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public double Size { get => GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
    public bool IsFilled { get => GetValue(IsFilledProperty); set => SetValue(IsFilledProperty, value); }
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    public override void Render(DrawingContext context) => Draw(context, Kind, new Rect(Bounds.Size), Foreground, IsFilled, Size);

    /// <summary>For the controls that draw everything by themselves.</summary>
    public static void Draw(DrawingContext context, IconKind kind, Rect where, IBrush? brush, bool isFilled = false, double size = 14)
    {
        if (kind == IconKind.None || brush == null) return;
        var shape = Shapes.GetOrAdd(kind, k => StreamGeometry.Parse(IconPaths.All[(int)k]));
        var scale = size / Drawn;
        using var moved = context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(where.X + (where.Width - size) / 2, where.Y + (where.Height - size) / 2));
        context.DrawGeometry(isFilled ? brush : null, new Pen(brush, Stroke, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), shape);
    }
}

/// <summary>What the buttons of the window have, as thin as the ones that Windows draws in the other applications.</summary>
public sealed class WindowGlyph : Control
{
    private const double Size = 10;

    private static readonly Dictionary<IconKind, Geometry> Shapes = new()
    {
        [IconKind.Minus] = StreamGeometry.Parse("M0,5.5H10"),
        [IconKind.Square] = StreamGeometry.Parse("M1.5,.5H8.5A1,1 0 0 1 9.5,1.5V8.5A1,1 0 0 1 8.5,9.5H1.5A1,1 0 0 1 .5,8.5V1.5A1,1 0 0 1 1.5,.5Z"),
        [IconKind.Restore] = StreamGeometry.Parse("M1.5,2.5H6.5A1,1 0 0 1 7.5,3.5V8.5A1,1 0 0 1 6.5,9.5H1.5A1,1 0 0 1 .5,8.5V3.5A1,1 0 0 1 1.5,2.5ZM2.7,.5H7.5A2,2 0 0 1 9.5,2.5V7.3"),
        [IconKind.X] = StreamGeometry.Parse("M.3,.3L9.7,9.7M9.7,.3L.3,9.7"),
    };

    public static readonly StyledProperty<IconKind> KindProperty = AvaloniaProperty.Register<WindowGlyph, IconKind>(nameof(Kind));
    public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<WindowGlyph>();

    static WindowGlyph() => AffectsRender<WindowGlyph>(KindProperty, ForegroundProperty);

    public IconKind Kind { get => GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    public override void Render(DrawingContext context)
    {
        if (Shapes.TryGetValue(Kind, out var shape)) context.DrawGeometry(null, new Pen(Foreground, 1), shape);
    }
}
