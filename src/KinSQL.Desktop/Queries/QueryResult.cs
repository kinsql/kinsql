using CommunityToolkit.Mvvm.ComponentModel;
using KinSQL.Core.Results;
using KinSQL.Desktop.Results;
using KinSQL.Desktop.Shell;

namespace KinSQL.Desktop.Queries;

/// <summary>What one statement of a tab gave.</summary>
public sealed partial class QueryResult(int number, string sql) : ViewModel, IDisposable
{
    public int Number { get; } = number;
    public string Sql { get; } = sql;
    public string Title => $"{Number}";
    /// <summary>The start of the statement, to know which one it is.</summary>
    public string Summary { get; } = string.Join(' ', sql[..Math.Min(sql.Length, 200)].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    [ObservableProperty] public partial ResultStore? Store { get; set; }
    [ObservableProperty] public partial string Message { get; set; } = "";
    [ObservableProperty] public partial bool HasProblem { get; set; }

    /// <summary>Where the user left the grid.</summary>
    internal GridPlace? Place { get; set; }

    public void Dispose()
    {
        var store = Store;
        Store = null;
        store?.Dispose();
    }
}
