using Avalonia;
using Avalonia.Controls;

namespace KinSQL.Desktop.Design;

/// <summary>
/// Something on the left and what can be done with it on the right. In the bars of a page, when there is no room for both, the second
/// one goes below, so nothing is covered in a small window or with big letters. It has exactly two children, in that order.
/// </summary>
internal sealed class Spread : Panel
{
    private const double Gap = 12;
    // With less than this, a name that is cut says nothing.
    private const double Smallest = 260;
    private const double Edge = 10;

    /// <summary>It is a bar of a page, and it can be higher. A row of a list cannot.</summary>
    public static readonly StyledProperty<bool> CanWrapProperty = AvaloniaProperty.Register<Spread, bool>(nameof(CanWrap));

    static Spread() => AffectsMeasure<Spread>(CanWrapProperty);

    public Spread() { }

    public Spread(Control left, Control right) => Children.AddRange([left, right]);

    public bool CanWrap { get => GetValue(CanWrapProperty); set => SetValue(CanWrapProperty, value); }

    private Control Left => Children[0];
    private Control Right => Children[1];
    private bool _wraps;

    protected override Size MeasureOverride(Size available)
    {
        Left.Measure(Size.Infinity);
        Right.Measure(Size.Infinity);
        var gap = Right.DesiredSize.Width > 0 ? Gap : 0;
        var room = available.Width - Right.DesiredSize.Width - gap;
        _wraps = CanWrap && Left.DesiredSize.Width > room && room < Smallest;
        if (_wraps)
        {
            Left.Measure(available.WithHeight(double.PositiveInfinity));
            Right.Measure(available.WithHeight(double.PositiveInfinity));
            return new(Math.Max(Left.DesiredSize.Width, Right.DesiredSize.Width), Left.DesiredSize.Height + Right.DesiredSize.Height + 3 * Edge);
        }
        Left.Measure(new(Math.Max(0, room), available.Height));
        return new(Left.DesiredSize.Width + gap + Right.DesiredSize.Width, Math.Max(Left.DesiredSize.Height, Right.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size final)
    {
        if (_wraps)
        {
            Left.Arrange(new(0, Edge, final.Width, Left.DesiredSize.Height));
            Right.Arrange(new(0, final.Height - Edge - Right.DesiredSize.Height, final.Width, Right.DesiredSize.Height));
            return final;
        }
        var width = Math.Min(Right.DesiredSize.Width, final.Width);
        Right.Arrange(new(final.Width - width, 0, width, final.Height));
        Left.Arrange(new(0, 0, Math.Max(0, final.Width - width - (width > 0 ? Gap : 0)), final.Height));
        return final;
    }
}

/// <summary>A page that is never lower than what it needs: in a low window it is scrolled.</summary>
internal sealed class LowPage : ScrollViewer
{
    private readonly double _smallest;

    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    public LowPage(Control page, double smallest) => (Content, _smallest) = (page, smallest);

    protected override Size MeasureOverride(Size available)
    {
        if (Content is Control page && double.IsFinite(available.Height)) page.Height = Math.Max(_smallest, available.Height - page.Margin.Top - page.Margin.Bottom);
        return base.MeasureOverride(available);
    }
}
