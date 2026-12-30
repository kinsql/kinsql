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
