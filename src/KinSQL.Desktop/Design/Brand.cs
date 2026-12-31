using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;

namespace KinSQL.Desktop.Design;

/// <summary>The drawings of the brand.</summary>
internal static class Brand
{
    /// <summary>The K, in a square of 64 that it fills from 5 to 64.</summary>
    public static readonly Geometry Mark = StreamGeometry.Parse("M5,5 19,5 19,23 28,32 19,41 19,59 5,59Z M32,26 50,5 64,5 43,30 36,30Z M32,38 36,34 43,34 64,59 50,59Z");

    /// <summary>The letters of KinSQL after the K: where each one is, and its shape upside down as fonts have them.</summary>
    public static readonly (double X, string Shape)[] Letters =
    [
        (82, "M140 0V1440H381V772L956 1440H1252L633 734L1294 0H988L381 672V0Z"),
        (113.056, "M160 1244V1465H401V1244ZM160 0V1080H401V0Z"),
        (126.52, "M887 0V520Q887 571 880.0 633.0Q873 695 847.5 752.5Q822 810 771.5 847.0Q721 884 635 884Q589 884 544.0 869.0Q499 854 462.5 817.5Q426 781 404.0 717.5Q382 654 382 555L239 616Q239 754 292.5 866.0Q346 978 450.0 1044.5Q554 1111 706 1111Q826 1111 904.0 1071.0Q982 1031 1028.0 969.0Q1074 907 1096.0 837.0Q1118 767 1124.5 704.5Q1131 642 1131 603V0ZM138 0V1080H353V745H382V0Z"),
        (156.544, "M673 -30Q515 -30 388.5 25.0Q262 80 180.5 182.5Q99 285 77 426L327 464Q359 336 458.5 266.0Q558 196 688 196Q765 196 833.0 220.0Q901 244 943.5 290.0Q986 336 986 403Q986 433 976.0 458.5Q966 484 946.5 504.0Q927 524 896.5 540.5Q866 557 826 569L454 679Q406 693 350.5 716.5Q295 740 245.5 781.5Q196 823 164.5 887.5Q133 952 133 1047Q133 1186 203.5 1280.5Q274 1375 393.5 1422.0Q513 1469 659 1468Q807 1467 923.0 1417.5Q1039 1368 1117.0 1274.0Q1195 1180 1227 1047L968 1002Q952 1078 906.5 1131.5Q861 1185 795.5 1213.0Q730 1241 656 1243Q584 1244 522.5 1221.5Q461 1199 423.5 1157.0Q386 1115 386 1059Q386 1006 418.0 972.5Q450 939 497.5 919.5Q545 900 594 887L852 815Q905 801 971.0 777.0Q1037 753 1098.0 710.0Q1159 667 1198.5 597.0Q1238 527 1238 419Q1238 307 1191.5 222.5Q1145 138 1066.0 82.0Q987 26 885.5 -2.0Q784 -30 673 -30Z"),
        (188.104, "M1267 -30 856 379 1007 530 1416 121ZM749 -30Q533 -30 379.0 64.5Q225 159 142.5 328.0Q60 497 60 720Q60 943 142.5 1112.0Q225 1281 379.0 1375.5Q533 1470 749 1470Q965 1470 1119.5 1375.5Q1274 1281 1356.5 1112.0Q1439 943 1439 720Q1439 497 1356.5 328.0Q1274 159 1119.5 64.5Q965 -30 749 -30ZM749 197Q894 196 990.5 261.0Q1087 326 1135.5 444.0Q1184 562 1184 720Q1184 878 1135.5 994.5Q1087 1111 990.5 1176.0Q894 1241 749 1243Q604 1244 508.0 1179.0Q412 1114 363.5 996.0Q315 878 315 720Q315 562 363.0 445.5Q411 329 507.5 264.0Q604 199 749 197Z"),
        (224.08, "M160 0V1440H401V226H1037V0Z"),
    ];
}

/// <summary>The icon of the application: the same images that the system shows, so both are equal.</summary>
internal sealed class AppIcon : Control
{
    private static readonly int[] Sizes = [24, 32, 40, 48, 64, 96, 128];
    private static readonly Dictionary<int, Bitmap> Images = [];

    public AppIcon() : this(24) { }

    public AppIcon(double size) => Width = Height = size;

    private int _shown;

    /// <summary>The one with as many pixels as the screen needs, or more: never fewer. It counts the scale of the system and the one of the preferences.</summary>
    private int Needed() => TopLevel.GetTopLevel(this) is { } window && this.TransformToVisual(window) is { } place ? SizeFor(Bounds.Width * place.M11 * window.RenderScaling) : Sizes[0];

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        LayoutUpdated += OnLayoutUpdated;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        LayoutUpdated -= OnLayoutUpdated;
        base.OnDetachedFromVisualTree(e);
    }

    // To change the scale moves it, but does not draw it again.
    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
        if (Needed() != _shown) InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        _shown = Needed();
        var image = ImageOf(_shown);
        using var smooth = context.PushRenderOptions(new() { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality });
        context.DrawImage(image, new Rect(image.Size), new Rect(Bounds.Size));
    }

    internal static int SizeFor(double pixels) => Array.Find(Sizes, size => size >= Math.Round(pixels)) is var size and > 0 ? size : Sizes[^1];

    private static Bitmap ImageOf(int size)
    {
        if (Images.TryGetValue(size, out var image)) return image;
        using var file = AssetLoader.Open(new Uri($"avares://KinSQL/Assets/kinsql-{size}.png"));
        return Images[size] = new Bitmap(file);
    }
}

/// <summary>The symbol and the name.</summary>
internal sealed class Lockup : Control
{
    private const double DrawnWidth = 243.97;
    private const double DrawnHeight = 54;

    private static readonly Lazy<(Geometry Shape, double X)[]> Letters = new(() => Array.ConvertAll(Brand.Letters, letter => ((Geometry)StreamGeometry.Parse(letter.Shape), letter.X)));

    public static readonly StyledProperty<IBrush?> InkProperty = AvaloniaProperty.Register<Lockup, IBrush?>(nameof(Ink));
    public static readonly StyledProperty<IBrush?> MarkProperty = AvaloniaProperty.Register<Lockup, IBrush?>(nameof(Mark));

    static Lockup() => AffectsRender<Lockup>(InkProperty, MarkProperty);

    public Lockup(double width)
    {
        (Width, Height) = (width, width * DrawnHeight / DrawnWidth);
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        this.Paint(InkProperty, "Ink").Paint(MarkProperty, "Mark").Named("KinSQL");
    }

    public IBrush? Ink { get => GetValue(InkProperty); set => SetValue(InkProperty, value); }
    public IBrush? Mark { get => GetValue(MarkProperty); set => SetValue(MarkProperty, value); }

    public override void Render(DrawingContext context)
    {
        var scale = Bounds.Width / DrawnWidth;
        using var sized = context.PushTransform(Matrix.CreateTranslation(-5, -5) * Matrix.CreateScale(scale, scale));
        context.DrawGeometry(Mark, null, Brand.Mark);
        foreach (var (shape, x) in Letters.Value)
        {
            using var placed = context.PushTransform(Matrix.CreateScale(0.024, -0.024) * Matrix.CreateTranslation(x, 47));
            context.DrawGeometry(Ink, null, shape);
        }
    }
}

/// <summary>SQL seen from far away, with a K where a JOIN would be.</summary>
internal sealed class BrandPattern : Control
{
    private const double LineHeight = 22;
    private const double BlockWidth = 230;
    private const double BlockHeight = 198;

    // How far each line starts, and its words: how wide they are, and whether they are keywords.
    private static readonly (int Indent, (int Width, bool IsStrong)[] Words)[] Lines =
    [
        (0, [(36, true), (62, false), (60, false)]),
        (0, [(24, true), (74, false), (12, true), (8, false)]),
        (56, [(52, false), (14, true), (6, false)]),
        (56, [(14, true), (36, false), (6, false), (64, false)]),
        (0, [(32, true), (44, false), (6, false), (6, true)]),
        (15, [(20, true), (62, false), (6, false), (30, true)]),
        (0, [(34, true), (14, true), (38, false), (24, false)]),
    ];

    public static readonly StyledProperty<IBrush?> StrongProperty = AvaloniaProperty.Register<BrandPattern, IBrush?>(nameof(Strong));
    public static readonly StyledProperty<IBrush?> SoftProperty = AvaloniaProperty.Register<BrandPattern, IBrush?>(nameof(Soft));
    public static readonly StyledProperty<IBrush?> MarkProperty = AvaloniaProperty.Register<BrandPattern, IBrush?>(nameof(Mark));

    static BrandPattern() => AffectsRender<BrandPattern>(StrongProperty, SoftProperty, MarkProperty);

    public BrandPattern()
    {
        ClipToBounds = true;
        this.Paint(StrongProperty, "PatternStrong").Paint(SoftProperty, "PatternSoft").Paint(MarkProperty, "Mark");
    }

    public IBrush? Strong { get => GetValue(StrongProperty); set => SetValue(StrongProperty, value); }
    public IBrush? Soft { get => GetValue(SoftProperty); set => SetValue(SoftProperty, value); }
    public IBrush? Mark { get => GetValue(MarkProperty); set => SetValue(MarkProperty, value); }

    public override void Render(DrawingContext context)
    {
        var middle = (int)(Bounds.Height / (2 * BlockHeight));
        for (var row = -1; row <= Bounds.Height / BlockHeight; row++)
        {
            for (var column = 0; column * BlockWidth < Bounds.Width; column++)
            {
                var y = Bounds.Height / 2 - 77 + (row - middle + 1) * BlockHeight + (column % 2 == 1 ? 88 : 0);
                DrawBlock(context, 28 + column * BlockWidth, y, hasMark: row == middle - 1 && column == 0);
            }
        }
    }

    private void DrawBlock(DrawingContext context, double left, double top, bool hasMark)
    {
        for (var i = 0; i < Lines.Length; i++)
        {
            var (indent, words) = Lines[i];
            var x = left + (hasMark || indent != 56 ? indent : i == 2 ? 0 : 15);
            foreach (var (width, isStrong) in words)
            {
                context.FillRectangle((isStrong ? Strong : Soft) ?? Brushes.Transparent, new Rect(x, top + i * LineHeight, width, 10));
                x += width + 9;
            }
        }
        if (!hasMark) return;
        using var placed = context.PushTransform(Matrix.CreateScale(0.8, 0.8) * Matrix.CreateTranslation(left - 4, top + 39));
        context.DrawGeometry(Mark, null, Brand.Mark);
    }
}
