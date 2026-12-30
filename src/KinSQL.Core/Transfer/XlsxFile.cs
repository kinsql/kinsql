using System.Buffers;
using System.Buffers.Text;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using KinSQL.Core.Results;

namespace KinSQL.Core.Transfer;

/// <summary>
/// A workbook of Excel. What would lose something as a number or as a date is written as a text, so the
/// file says the same as the database. Texts are never formulas.
/// </summary>
public sealed class XlsxFile : RowFile
{
    /// <summary>The limits of Excel. With more rows, they go on in another sheet.</summary>
    internal const int MaxRows = 1_048_576;
    private const int MaxText = 32_767;
    private const int DateStyle = 1, TimeStyle = 2, HeaderStyle = 3;

    private readonly ZipArchive _zip;
    private readonly bool _header;
    private readonly int _maxRows;
    private Stream? _sheet;
    private int _sheets;
    private int _row;

    public XlsxFile(string path, bool header = true, int maxRows = MaxRows) : base(path)
    {
        (_header, _maxRows) = (header, maxRows);
        _zip = new ZipArchive(Whole, ZipArchiveMode.Create, leaveOpen: true);
    }

    protected override Stream Body => _sheet!;

    protected override void WriteStart()
    {
        if (Columns.Count > 16_384) throw new NotSupportedException("Excel does not admit more than 16,384 columns");
        StartSheet();
    }

    private void StartSheet()
    {
        _sheet = _zip.CreateEntry($"xl/worksheets/sheet{++_sheets}.xml", CompressionLevel.Fastest).Open();
        _row = 0;
        Write("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">""");
        // The names stay on the screen.
        if (_header) Write("""<sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews>""");
        Write("<sheetData>");
        if (!_header) return;
        _row++;
        Write("<row>");
        foreach (var column in Columns) WriteText(Encoding.UTF8.GetBytes(column.Name), HeaderStyle);
        Write("</row>");
    }

    private void EndSheet()
    {
        Write("</sheetData></worksheet>");
        Flush();
        _sheet!.Dispose();
    }

    protected override void WriteRow(CellReader cells, long row)
    {
        if (_row == _maxRows)
        {
            EndSheet();
            StartSheet();
        }
        _row++;
        Output.Write("<row>"u8);
        foreach (var column in Columns)
        {
            cells.Next();
            if (cells.IsNull) Output.Write("<c/>"u8);
            else if (cells.IsBinary)
            {
                if (cells.Value.Length * 2 + 2 > MaxText) throw TooLong(row, column);
                Output.Write("<c t=\"inlineStr\"><is><t>0x"u8);
                WriteHex(cells.Value);
                Output.Write("</t></is></c>"u8);
            }
            else if (column.IsNumber && IsExact(cells.Value)) WriteNumber(cells.Value, 0);
            else if (column.IsDate && ToSerial(cells.Value) is { } date) WriteNumber(Encoding.ASCII.GetBytes(date.Serial.ToString("R", CultureInfo.InvariantCulture)), date.HasTime ? TimeStyle : DateStyle);
            else
            {
                if (cells.Value.Length > MaxText && Encoding.UTF8.GetCharCount(cells.Value) > MaxText) throw TooLong(row, column);
                WriteText(cells.Value, 0);
            }
        }
        Output.Write("</row>"u8);
    }

    private static NotSupportedException TooLong(long row, ResultColumn column) =>
        new($"Row {row + 1}, column {column.Name}: Excel does not admit more than {MaxText} characters in a cell. CSV and JSON do");

    private void WriteNumber(ReadOnlySpan<byte> value, int style)
    {
        Write(style == 0 ? "<c><v>" : $"<c s=\"{style}\"><v>");
        Output.Write(value);
        Output.Write("</v></c>"u8);
    }

    /// <summary>Excel keeps 15 digits, and changes the other ones to zeros.</summary>
    private static bool IsExact(ReadOnlySpan<byte> value)
    {
        var digits = 0;
        foreach (var c in value)
        {
            if (c == '.' || c == '-') continue;
            if (c is < (byte)'0' or > (byte)'9') return false;
            if (digits > 0 || c != '0') digits++;
        }
        // With zeros at the left it is a code, and they would be lost.
        var start = value.StartsWith("-"u8) ? value[1..] : value;
        return digits <= 15 && start is not [(byte)'0', >= (byte)'0' and <= (byte)'9', ..] && Utf8Parser.TryParse(value, out decimal _, out var read) && read == value.Length;
    }

    /// <summary>The days since 1900, as Excel counts them. It is null if it is not a date that it can show whole.</summary>
    private static (double Serial, bool HasTime)? ToSerial(ReadOnlySpan<byte> value)
    {
        if (value.Length is not (10 or 19)) return null;
        var text = Encoding.ASCII.GetString(value).Replace('T', ' ');
        if (!DateTime.TryParseExact(text, value.Length == 10 ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return null;
        // For Excel, 1900 had a 29 of February.
        return date < new DateTime(1900, 3, 1) ? null : (date.ToOADate(), value.Length == 19);
    }

    private void WriteText(ReadOnlySpan<byte> value, int style)
    {
        Write(style == 0 ? "<c t=\"inlineStr\"><is><t xml:space=\"preserve\">" : $"<c t=\"inlineStr\" s=\"{style}\"><is><t xml:space=\"preserve\">");
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            switch (c)
            {
                // It would be read as the code of a character.
                case (byte)'_' when value[i..] is [_, (byte)'x', var a, var b, var d, var e, (byte)'_', ..] && char.IsAsciiHexDigit((char)a) && char.IsAsciiHexDigit((char)b) && char.IsAsciiHexDigit((char)d) && char.IsAsciiHexDigit((char)e):
                    Output.Write("_x005F_"u8);
                    break;
                case (byte)'&': Output.Write("&amp;"u8); break;
                case (byte)'<': Output.Write("&lt;"u8); break;
                case (byte)'>': Output.Write("&gt;"u8); break;
                // XML does not admit them, and this is how Excel writes them.
                case < 32 and not (byte)'\t' and not (byte)'\n': Write($"_x{c:X4}_"); break;
                default: Output.Write([c]); break;
            }
        }
        Output.Write("</t></is></c>"u8);
    }

    protected override void WriteEnd()
    {
        EndSheet();
        var numbers = Enumerable.Range(1, _sheets).ToArray();
        const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main", Office = "http://schemas.openxmlformats.org/officeDocument/2006/relationships", Package = "http://schemas.openxmlformats.org/package/2006";
        Add("xl/workbook.xml", $"""<workbook xmlns="{Main}" xmlns:r="{Office}"><sheets>{string.Concat(numbers.Select(i => $"""<sheet name="{(i == 1 ? "Data" : $"Data {i}")}" sheetId="{i}" r:id="rId{i}"/>"""))}</sheets></workbook>""");
        Add("xl/_rels/workbook.xml.rels", $"""<Relationships xmlns="{Package}/relationships">{string.Concat(numbers.Select(i => $"""<Relationship Id="rId{i}" Type="{Office}/worksheet" Target="worksheets/sheet{i}.xml"/>"""))}<Relationship Id="rId{_sheets + 1}" Type="{Office}/styles" Target="styles.xml"/></Relationships>""");
        Add("xl/styles.xml", $"""
            <styleSheet xmlns="{Main}"><numFmts count="2"><numFmt numFmtId="164" formatCode="yyyy\-mm\-dd"/><numFmt numFmtId="165" formatCode="yyyy\-mm\-dd\ hh:mm:ss"/></numFmts>
            <fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts>
            <fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border/></borders>
            <cellStyleXfs count="1"><xf/></cellStyleXfs><cellXfs count="4"><xf/><xf numFmtId="164" applyNumberFormat="1"/><xf numFmtId="165" applyNumberFormat="1"/><xf fontId="1" applyFont="1"/></cellXfs></styleSheet>
            """);
        Add("_rels/.rels", $"""<Relationships xmlns="{Package}/relationships"><Relationship Id="rId1" Type="{Office}/officeDocument" Target="xl/workbook.xml"/></Relationships>""");
        const string Type = "application/vnd.openxmlformats-officedocument.spreadsheetml";
        Add("[Content_Types].xml", $"""<Types xmlns="{Package}/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="{Type}.sheet.main+xml"/><Override PartName="/xl/styles.xml" ContentType="{Type}.styles+xml"/>{string.Concat(numbers.Select(i => $"""<Override PartName="/xl/worksheets/sheet{i}.xml" ContentType="{Type}.worksheet+xml"/>"""))}</Types>""");
        // It writes the list of what the file has, and after it nothing is left to write.
        _zip.Dispose();
        _sheet = Whole;
    }

    private void Add(string name, string text)
    {
        using var entry = _zip.CreateEntry(name, CompressionLevel.Fastest).Open();
        entry.Write(Encoding.UTF8.GetBytes($"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>{text}"""));
    }
}
