using Avalonia;
using KinSQL.Core.Admin;

namespace KinSQL.Desktop.Tools;

/// <summary>Gives a place to each table: what is referenced on the left, and what depends on it on the right.</summary>
internal static class DiagramLayout
{
    public const double Width = 236;
    public const double HeadHeight = 34;
    public const double FieldHeight = 26;

    /// <summary>With more columns, a table would be longer than the screen. The keys are always seen.</summary>
    public const int MostFields = 14;

    private const double ColumnGap = 219;
    private const double RowGap = 40;
    private const double GroupGap = 84;

    public static double HeightOf(ModelTable table) => HeadHeight + FieldHeight * (table.Columns.Count > MostFields ? MostFields + 1 : table.Columns.Count);

    public static Dictionary<string, Point> Arrange(SchemaModel model)
    {
        var tables = model.Tables.ToDictionary(table => table.Name);
        var parents = tables.Keys.ToDictionary(name => name, _ => new List<string>());
        var near = tables.Keys.ToDictionary(name => name, _ => new List<string>());
        foreach (var link in model.Links)
        {
            if (link.Table == link.Target.Table || !tables.ContainsKey(link.Table) || !tables.ContainsKey(link.Target.Table)) continue;
            parents[link.Table].Add(link.Target.Table);
            near[link.Table].Add(link.Target.Table);
            near[link.Target.Table].Add(link.Table);
        }

        var levels = new Dictionary<string, int>();
        var open = new HashSet<string>();
        foreach (var name in tables.Keys) FindLevel(name);

        // The ones that are joined go together, and the ones that are alone at the end.
        var groups = new List<List<string>>();
        var seen = new HashSet<string>();
        foreach (var name in tables.Keys)
        {
            if (!seen.Add(name)) continue;
            var group = new List<string> { name };
            for (var i = 0; i < group.Count; i++) group.AddRange(near[group[i]].Where(seen.Add));
            groups.Add(group);
        }
        var blocks = groups.Where(group => group.Count > 1).OrderByDescending(group => group.Count).ThenByDescending(group => group.Sum(name => HeightOf(tables[name]))).Select(ArrangeGroup).ToList();
        blocks.AddRange(groups.Where(group => group.Count == 1).Select(group => (new Dictionary<string, Point> { [group[0]] = default }, new Size(Width, HeightOf(tables[group[0]])))));

        // In lines, until they are about as wide as a screen of the size that all of them need.
        var most = blocks.Count == 0 ? 0 : Math.Max(blocks.Max(block => block.Item2.Width), Math.Sqrt(blocks.Sum(block => (block.Item2.Width + GroupGap) * (block.Item2.Height + GroupGap)) * 1.5));
        var places = new Dictionary<string, Point>();
        double x = 0, y = 0, line = 0;
        foreach (var (block, size) in blocks)
        {
            if (x > 0 && x + size.Width > most) (x, y, line) = (0, y + line + GroupGap, 0);
            foreach (var (name, place) in block) places[name] = new(place.X + x, place.Y + y);
            x += size.Width + GroupGap;
            line = Math.Max(line, size.Height);
        }
        return places;

        // Without recursion, because a chain of tables can be long.
        void FindLevel(string first)
        {
            var stack = new Stack<string>([first]);
            while (stack.TryPeek(out var name))
            {
                if (levels.ContainsKey(name)) stack.Pop();
                else if (open.Add(name))
                {
                    foreach (var parent in parents[name]) if (!levels.ContainsKey(parent) && !open.Contains(parent)) stack.Push(parent);
                }
                else
                {
                    // The ones that have no level yet close a circle, so they do not count.
                    levels[name] = parents[name].Where(levels.ContainsKey).Select(parent => levels[parent] + 1).DefaultIfEmpty(0).Max();
                    stack.Pop();
                }
            }
        }

        (Dictionary<string, Point>, Size) ArrangeGroup(List<string> group)
        {
            var block = new Dictionary<string, Point>();
            var all = group.Sum(name => HeightOf(tables[name]) + RowGap);
            // A table that hundreds of others use would make a column of hundreds.
            var highest = Math.Max(1100, Math.Sqrt(all * (Width + ColumnGap)) * 0.9);
            double left = 0, bottom = 0, right = 0;
            var order = new Dictionary<string, double>();
            foreach (var level in group.GroupBy(name => levels[name]).OrderBy(level => level.Key))
            {
                // Next to what they are joined to, so that the lines cross less.
                var sorted = level.OrderBy(name => parents[name].Where(order.ContainsKey).Select(parent => order[parent]).DefaultIfEmpty(double.MaxValue).Average()).ThenBy(name => name, StringComparer.OrdinalIgnoreCase);
                double top = 0;
                foreach (var name in sorted)
                {
                    var height = HeightOf(tables[name]);
                    if (top > 0 && top + height > highest)
                    {
                        left += Width + ColumnGap / 2;
                        top = 0;
                    }
                    block[name] = new(left, top);
                    order[name] = top;
                    top += height + RowGap;
                    bottom = Math.Max(bottom, top - RowGap);
                }
                right = left + Width;
                left += Width + ColumnGap;
            }
            return (block, new(right, bottom));
        }
    }

    /// <summary>The columns that are drawn: if there are too many, the keys first.</summary>
    public static IReadOnlyList<ModelColumn> FieldsOf(ModelTable table) =>
        table.Columns.Count <= MostFields ? table.Columns : [.. table.Columns.OrderByDescending(column => column.IsPrimary).ThenByDescending(column => column.IsForeign).Take(MostFields)];
}
