#:package SkiaSharp@3.119.4
#:property ManagePackageVersionsCentrally=false
#:property RestorePackagesWithLockFile=false
#:property PublishAot=false

// Makes the images of the icon from its drawing, assets/icons/kinsql.svg, which is the same one at every size.
// It only has to run when the drawing changes: dotnet run tools/release/icons.cs
using System.Buffers.Binary;
using System.Globalization;
using System.Xml.Linq;
using SkiaSharp;

const string folder = "assets/icons";
var drawing = XDocument.Load($"{folder}/kinsql.svg").Root!;

foreach (var size in (int[])[24, 32, 40, 48, 64, 96, 128, 512]) File.WriteAllBytes($"{folder}/kinsql-{size}.png", Draw(size));
File.WriteAllBytes($"{folder}/kinsql.ico", Icon([16, 20, 24, 32, 40, 48, 64, 128, 256]));
File.WriteAllBytes($"{folder}/kinsql.icns", MacIcon());

byte[] Draw(int size, double margin = 0)
{
    using var surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
    var canvas = surface.Canvas;
    canvas.Clear(SKColors.Transparent);
    var side = size * (1 - 2 * margin);
    canvas.Translate((float)(size * margin), (float)(size * margin));
    canvas.Scale((float)(side / Number(drawing, "width")));
    foreach (var part in drawing.Elements()) DrawPart(canvas, part);
    using var image = surface.Snapshot();
    using var data = image.Encode(SKEncodedImageFormat.Png, 100);
    return data.ToArray();
}

// Only what the drawing has: a square with round corners, and a group of polygons that is moved and scaled.
void DrawPart(SKCanvas canvas, XElement part)
{
    switch (part.Name.LocalName)
    {
        case "rect":
            using (var paint = Fill(part)) canvas.DrawRoundRect(Number(part, "x"), Number(part, "y"), Number(part, "width"), Number(part, "height"), Number(part, "rx"), Number(part, "rx"), paint);
            break;
        case "g":
            var numbers = Numbers(((string)part.Attribute("transform")!).Replace("translate(", "").Replace("scale(", "").Replace(")", ""));
            canvas.Save();
            canvas.Translate(numbers[0], numbers[1]);
            canvas.Scale(numbers[2]);
            foreach (var inside in part.Elements()) DrawPart(canvas, inside);
            canvas.Restore();
            break;
        case "polygon":
            var points = Numbers((string)part.Attribute("points")!).Chunk(2).Select(pair => new SKPoint(pair[0], pair[1])).ToArray();
            using (var paint = Fill(part))
            using (var path = new SKPath())
            {
                path.AddPoly(points, true);
                canvas.DrawPath(path, paint);
            }
            break;
        default: throw new NotSupportedException(part.Name.LocalName);
    }
}

byte[] Icon(int[] sizes)
{
    var images = sizes.Select(size => Draw(size)).ToArray();
    using var file = new MemoryStream();
    using var writer = new BinaryWriter(file);
    foreach (var number in (int[])[0, 1, sizes.Length]) writer.Write((short)number);
    var at = 6 + 16 * sizes.Length;
    for (var i = 0; i < sizes.Length; i++)
    {
        writer.Write((byte)sizes[i]);
        writer.Write((byte)sizes[i]);
        writer.Write((short)0);
        writer.Write((short)1);
        writer.Write((short)32);
        writer.Write(images[i].Length);
        writer.Write(at);
        at += images[i].Length;
    }
    foreach (var image in images) writer.Write(image);
    return file.ToArray();
}

// In macOS the icons have air around them.
byte[] MacIcon()
{
    (string Type, int Size)[] kinds = [("ic11", 32), ("ic12", 64), ("ic07", 128), ("ic13", 256), ("ic08", 256), ("ic14", 512), ("ic09", 512), ("ic10", 1024)];
    using var file = new MemoryStream();
    foreach (var (type, size) in kinds) Write(type, Draw(size, 100.0 / 1024));
    var inside = file.ToArray();
    file.SetLength(0);
    Write("icns", inside);
    return file.ToArray();

    void Write(string type, byte[] content)
    {
        var length = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, content.Length + 8);
        file.Write(System.Text.Encoding.ASCII.GetBytes(type));
        file.Write(length);
        file.Write(content);
    }
}

static SKPaint Fill(XElement part) => new() { IsAntialias = true, Color = SKColor.Parse((string)part.Attribute("fill")!) };
static float Number(XElement part, string name) => float.Parse((string)part.Attribute(name)!, CultureInfo.InvariantCulture);
static float[] Numbers(string text) => [.. text.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Select(number => float.Parse(number, CultureInfo.InvariantCulture))];
