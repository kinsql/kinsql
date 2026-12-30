using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using KinSQL.Core.Admin;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;

namespace KinSQL.Desktop.Tools;

/// <summary>Draws the tables of a schema and what joins them. Only what is seen is drawn, so a thousand tables cost the same as ten.</summary>
internal sealed class DiagramCanvas : Control
{
    private const double Smallest = 0.03;
    private const double Biggest = 2;
    /// <summary>With less, the columns cannot be read, and only the names of the tables are drawn.</summary>
    private const double Readable = 0.45;
    private const double Dots = 22;

    private static readonly Texts T = Texts.Current;
    private static readonly Typeface Bold = new(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);
    private static readonly Typeface Mono = new(new FontFamily("avares://KinSQL/Assets/Fonts#DM Mono"));

    private readonly Dictionary<(string Text, string Color, double Size), FormattedText> _texts = [];
    private readonly Dictionary<string, IBrush> _brushes = [];
    private Dictionary<string, ModelTable> _tables = [];
    private Dictionary<string, Point> _places = [];
    private IReadOnlyList<ModelLink> _links = [];
    private Point _offset = new(44, 54);
    private Point? _pressed;
    private Point _start;
    private string? _moving;
    private bool _moved;

    public DiagramCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
        Name = "Diagram";
        AutomationProperties.SetName(this, T.DiagramHelp);
        ActualThemeVariantChanged += (_, _) =>
        {
            _texts.Clear();
            _brushes.Clear();
            InvalidateVisual();
        };
    }

    public ModelLink? Link { get; private set; }
    public ModelTable? Table { get; private set; }
    public double Zoom { get; private set; } = 1;
    internal IReadOnlyDictionary<string, Point> Places => _places;

    /// <summary>What is selected changed.</summary>
    public event Action? Chosen;
    public event Action? Zoomed;
    public event Action<ModelTable>? Opened;

    public void Show(SchemaModel model)
    {
        _tables = model.Tables.ToDictionary(table => table.Name);
        _links = [.. model.Links.Where(link => _tables.ContainsKey(link.Table) && _tables.ContainsKey(link.Target.Table))];
        _places = DiagramLayout.Arrange(model);
        _texts.Clear();
        (Table, Link) = (null, null);
        _hasPlace = false;
        InvalidateVisual();
    }

    private bool _hasPlace;

    public void Select(ModelLink? link, ModelTable? table)
    {
        if (Link == link && Table == table) return;
        (Link, Table) = (link, table);
        InvalidateVisual();
        Chosen?.Invoke();
    }

    private Rect BoxOf(string name) => new(_places[name], new Size(DiagramLayout.Width, DiagramLayout.HeightOf(_tables[name])));

    private Rect All()
    {
        var all = default(Rect);
        foreach (var name in _places.Keys) all = all == default ? BoxOf(name) : all.Union(BoxOf(name));
        return all;
    }

    /// <summary>Shows all the tables, as big as they fit.</summary>
    public void Fit(double smallest = Smallest)
    {
        if (_places.Count == 0 || Bounds.Width < 1) return;
        var all = All();
        var zoom = Math.Clamp(Math.Min((Bounds.Width - 88) / all.Width, (Bounds.Height - 108) / all.Height), smallest, 1);
        Zoom = zoom;
        // If it does not fit, its first tables are seen.
        _offset = new(all.Width * zoom > Bounds.Width - 60 ? 44 : Math.Max(44, Math.Min(all.Width * zoom < Bounds.Width * 0.5 ? 44 : double.MaxValue, (Bounds.Width - all.Width * zoom) / 2)), 54);
        _offset -= new Point(all.X * zoom, all.Y * zoom);
        InvalidateVisual();
        Zoomed?.Invoke();
    }

    public void ZoomTo(double zoom, Point? around = null)
    {
        zoom = Math.Clamp(zoom, Smallest, Biggest);
        var center = around ?? new Point(Bounds.Width / 2, Bounds.Height / 2);
        _offset = center - (center - _offset) * (zoom / Zoom);
        Zoom = zoom;
        InvalidateVisual();
        Zoomed?.Invoke();
    }

    /// <summary>Puts a table in the middle, at a size that can be read.</summary>
    public void Reveal(string name)
    {
        if (!_tables.ContainsKey(name)) return;
        if (Zoom < Readable) Zoom = 0.8;
        _offset = new Point(Bounds.Width / 2, Bounds.Height / 2) - BoxOf(name).Center * Zoom;
        _hasPlace = true;
        InvalidateVisual();
        Zoomed?.Invoke();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        InvalidateVisual();
    }

    // What the mouse and the keys do

    private Point ToModel(Point place) => (place - _offset) / Zoom;

    private string? TableAt(Point place) => _places.Keys.LastOrDefault(name => BoxOf(name).Contains(place));

    private ModelLink? LinkAt(Point place)
    {
        var near = 6 / Zoom;
        foreach (var link in _links)
        {
            var path = PathOf(link);
            for (var i = 1; i < path.Length; i++)
            {
                if (new Rect(path[i - 1], path[i]).Normalize().Inflate(near).Contains(place)) return link;
            }
        }
        return null;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed && !point.Properties.IsMiddleButtonPressed) return;
        Focus();
        _pressed = point.Position;
        _moved = false;
        _moving = point.Properties.IsMiddleButtonPressed ? null : TableAt(ToModel(point.Position));
        _start = _moving == null ? _offset : _places[_moving];
        e.Pointer.Capture(this);
        e.Handled = true;
        if (e.ClickCount == 2 && _moving != null) Opened?.Invoke(_tables[_moving]);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_pressed is not { } from)
        {
            Cursor = new Cursor(TableAt(ToModel(e.GetPosition(this))) != null ? StandardCursorType.Hand : StandardCursorType.Arrow);
            return;
        }
        var by = e.GetPosition(this) - from;
        // A hand that shakes does not move anything.
        if (!_moved && Math.Abs(by.X) + Math.Abs(by.Y) < 5) return;
        _moved = true;
        if (_moving == null) _offset = _start + by;
        else _places[_moving] = _start + by / Zoom;
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_pressed == null) return;
        _pressed = null;
        e.Pointer.Capture(null);
        if (_moved) return;
        if (_moving != null) Select(null, _tables[_moving]);
        else if (LinkAt(ToModel(e.GetPosition(this))) is { } link) Select(link, null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _pressed = null;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta)) ZoomTo(Zoom * Math.Pow(1.15, e.Delta.Y), e.GetPosition(this));
        else Move(e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? new(e.Delta.Y * 60, 0) : new(e.Delta.X * 60, e.Delta.Y * 60));
        e.Handled = true;
    }

    private void Move(Point by)
    {
        _offset += by;
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift)) return;
        switch (e.Key)
        {
            case Key.Left: Move(new(60, 0)); break;
            case Key.Right: Move(new(-60, 0)); break;
            case Key.Up: Move(new(0, 60)); break;
            case Key.Down: Move(new(0, -60)); break;
            case Key.PageUp: Move(new(0, Bounds.Height * 0.8)); break;
            case Key.PageDown: Move(new(0, -Bounds.Height * 0.8)); break;
            case Key.Add or Key.OemPlus: ZoomTo(Zoom * 1.25); break;
            case Key.Subtract or Key.OemMinus: ZoomTo(Zoom / 1.25); break;
            case Key.Home: Fit(); break;
            case Key.Enter when Table is { } table: Opened?.Invoke(table); break;
            default: return;
        }
        e.Handled = true;
    }

    // Drawing

    private IBrush Brush(string token)
    {
        if (_brushes.TryGetValue(token, out var known)) return known;
        return _brushes[token] = this.TryFindResource(token, ActualThemeVariant, out var found) && found is IBrush brush ? brush : Brushes.Gray;
    }

    private FormattedText Text(string text, string color, double size, bool isBold = false, double most = 0)
    {
        if (_texts.TryGetValue((text, color, size), out var known)) return known;
        // With many tables, the ones that were seen before are not kept for ever.
        if (_texts.Count > 5000) _texts.Clear();
        var made = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, isBold ? Bold : Mono, size, Brush(color)) { MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        if (most > 0) made.MaxTextWidth = most;
        return _texts[(text, color, size)] = made;
    }

    public override void Render(DrawingContext context)
    {
        if (!_hasPlace && Bounds.Width > 1)
        {
            _hasPlace = true;
            // It has to be readable when it is opened, even if not all of it is seen.
            Dispatcher.UIThread.Post(() => Fit(0.6));
        }
        context.FillRectangle(Brush("SurfaceSubtle"), new(Bounds.Size));
        DrawDots(context);
        using var moved = context.PushTransform(Matrix.CreateScale(Zoom, Zoom) * Matrix.CreateTranslation(_offset.X, _offset.Y));
        var seen = new Rect(ToModel(default), ToModel(new(Bounds.Width, Bounds.Height)));
        foreach (var link in _links)
        {
            if (!IsLit(link)) DrawLink(context, link, seen, "InkMuted");
        }
        foreach (var link in _links)
        {
            if (IsLit(link)) DrawLink(context, link, seen, "AccentInk");
        }
        foreach (var name in _places.Keys)
        {
            if (seen.Intersects(BoxOf(name))) DrawTable(context, _tables[name]);
        }
    }

    private bool IsLit(ModelLink link) => link == Link || (Table is { } table && (link.Table == table.Name || link.Target.Table == table.Name));

    private void DrawDots(DrawingContext context)
    {
        var step = Dots * Zoom;
        while (step < 14) step *= 2;
        var brush = Brush("Line");
        for (var x = (_offset.X % step + step) % step; x < Bounds.Width; x += step)
        {
            for (var y = (_offset.Y % step + step) % step; y < Bounds.Height; y += step) context.FillRectangle(brush, new(x - 0.7, y - 0.7, 1.4, 1.4));
        }
    }

    private double RowOf(string table, string column)
    {
        var fields = DiagramLayout.FieldsOf(_tables[table]);
        for (var i = 0; i < fields.Count; i++)
        {
            if (fields[i].Name.Equals(column, StringComparison.OrdinalIgnoreCase)) return _places[table].Y + DiagramLayout.HeadHeight + DiagramLayout.FieldHeight * (i + 0.5);
        }
        return _places[table].Y + DiagramLayout.HeadHeight / 2;
    }

    /// <summary>From the referenced table to the one that depends on it, with straight corners.</summary>
    private Point[] PathOf(ModelLink link)
    {
        Rect from = BoxOf(link.Target.Table), to = BoxOf(link.Table);
        double start = RowOf(link.Target.Table, link.Target.Columns[0]), end = RowOf(link.Table, link.Columns[0]);
        // Two lines between the same columns do not go one over the other.
        var part = 0.3 + (uint)StringHash(link.Name) % 9 * 0.05;
        if (to.Left > from.Right)
        {
            var middle = to.Left - Math.Min(219, to.Left - from.Right) * (1 - part);
            return [new(from.Right, start), new(middle, start), new(middle, end), new(to.Left, end)];
        }
        if (to.Right < from.Left)
        {
            var middle = to.Right + Math.Min(219, from.Left - to.Right) * part;
            return [new(from.Left, start), new(middle, start), new(middle, end), new(to.Right, end)];
        }
        var side = Math.Max(from.Right, to.Right) + 26 + part * 40;
        return [new(from.Right, start), new(side, start), new(side, end), new(to.Right, end)];
    }

    // The one of .NET is another in each run, and the lines would change of place.
    private static int StringHash(string text) => text.Aggregate(17, (hash, letter) => unchecked(hash * 31 + letter));

    private void DrawLink(DrawingContext context, ModelLink link, Rect seen, string color)
    {
        var path = PathOf(link);
        if (!seen.Intersects(new Rect(path[0], path[3]).Normalize().Union(new Rect(path[1], path[2]).Normalize()).Inflate(12))) return;
        var pen = new Pen(Brush(color), 1.5 / Math.Min(1, Math.Max(Zoom, 0.3)));
        for (var i = 1; i < path.Length; i++) context.DrawLine(pen, path[i - 1], path[i]);
        if (Zoom < Readable) return;
        var (first, last) = (path[1].X > path[0].X ? 1 : -1, path[2].X < path[3].X ? -1 : 1);
        context.DrawLine(pen, path[0] + new Point(9 * first, -6), path[0] + new Point(9 * first, 6));
        if (link.IsUnique) context.DrawLine(pen, path[3] + new Point(9 * last, -6), path[3] + new Point(9 * last, 6));
        else
        {
            context.DrawLine(pen, path[3] + new Point(13 * last, -7), path[3]);
            context.DrawLine(pen, path[3] + new Point(13 * last, 7), path[3]);
        }
        var (one, many) = (Text("1", "Ink2", 11), Text(link.IsUnique ? "1" : "N", "Ink2", 11));
        context.DrawText(one, path[0] + new Point(first > 0 ? 19 : -19 - one.Width, -22));
        context.DrawText(many, path[3] + new Point(last > 0 ? 25 : -25 - many.Width, -24));
    }

    private void DrawTable(DrawingContext context, ModelTable table)
    {
        var box = BoxOf(table.Name);
        var isOn = Table == table || Link?.Table == table.Name;
        var line = new Pen(Brush(isOn ? "AccentInk" : "Line"), 1);
        context.DrawRectangle(Brush("Surface"), null, box, 5, 5);
        using (context.PushClip(new RoundedRect(box, 5)))
        {
            var head = box.WithHeight(DiagramLayout.HeadHeight);
            context.FillRectangle(Brush(isOn ? "NavSelected" : "SurfaceApp"), head);
            if (Zoom < Readable)
            {
                // A bigger name is the only thing that can still be read.
                var title = Text(table.Name, "Ink", 22, true, box.Width - 16);
                context.DrawText(title, new(box.X + 10, box.Y + 4));
            }
            else
            {
                Icon.Draw(context, IconKind.PanelsTopLeft, new(box.X + 12, box.Y + 10, 14, 14), Brush(isOn ? "AccentInk" : "Ink2"));
                var title = Text(table.Name, "Ink", 13, true, box.Width - 48);
                context.DrawText(title, new(box.X + 36, box.Y + (DiagramLayout.HeadHeight - title.Height) / 2));
                DrawFields(context, table, box);
            }
            context.DrawLine(new Pen(Brush("Line"), 1), head.BottomLeft, head.BottomRight);
        }
        context.DrawRectangle(null, line, box.Deflate(0.5), 5, 5);
    }

    private void DrawFields(DrawingContext context, ModelTable table, Rect box)
    {
        var fields = DiagramLayout.FieldsOf(table);
        var soft = new Pen(Brush("LineSoft"), 1);
        var y = box.Y + DiagramLayout.HeadHeight;
        for (var i = 0; i < fields.Count; i++, y += DiagramLayout.FieldHeight)
        {
            var field = fields[i];
            var isLit = Link is { } link && ((link.Table == table.Name && Has(link.Columns, field.Name)) || (link.Target.Table == table.Name && Has(link.Target.Columns, field.Name)));
            if (isLit) context.FillRectangle(Brush("AccentSoft"), new(box.X, y, box.Width, DiagramLayout.FieldHeight));
            if (field.IsPrimary || field.IsForeign)
            {
                var key = Text(field.IsPrimary ? "PK" : "FK", field.IsPrimary || isLit ? "AccentInk" : "Ink2", 10);
                context.DrawRectangle(Brush(field.IsPrimary || isLit ? "AccentSoft" : "NeutralSoft"), null, new Rect(box.X + 9, y + 4.5, key.Width + 8, 17), 3, 3);
                context.DrawText(key, new(box.X + 13, y + (DiagramLayout.FieldHeight - key.Height) / 2));
            }
            var type = Text(field.Type, "InkMuted", 10.5, most: 110);
            context.DrawText(type, new(box.Right - 9 - type.Width, y + (DiagramLayout.FieldHeight - type.Height) / 2));
            var name = Text(field.Name, isLit ? "AccentInk" : "Ink", 11.5);
            using (context.PushClip(new Rect(box.X + 39, y, Math.Max(0, box.Width - 39 - 16 - type.Width), DiagramLayout.FieldHeight))) context.DrawText(name, new(box.X + 39, y + (DiagramLayout.FieldHeight - name.Height) / 2));
            if (i > 0) context.DrawLine(soft, new(box.X, y), new(box.Right, y));
        }
        if (fields.Count < table.Columns.Count)
        {
            var more = Text(T.MoreColumns(table.Columns.Count - fields.Count), "InkMuted", 10.5);
            context.DrawLine(soft, new(box.X, y), new(box.Right, y));
            context.DrawText(more, new(box.X + 39, y + (DiagramLayout.FieldHeight - more.Height) / 2));
        }

        static bool Has(IReadOnlyList<string> names, string name) => names.Contains(name, StringComparer.OrdinalIgnoreCase);
    }
}
