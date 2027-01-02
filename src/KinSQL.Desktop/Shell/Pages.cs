using Avalonia.Controls;

namespace KinSQL.Desktop.Shell;

/// <summary>A page that wants to know when it is seen.</summary>
internal interface IPage
{
    /// <summary>It is seen now, for the first time or again.</summary>
    void Shown();
}

/// <summary>Makes what each kind of tab shows.</summary>
internal static class Pages
{
    public static Control Create(DocumentTab tab, MainWindow window) => tab switch
    {
        PageTab { Kind: PageKind.Connections } page => new Connections.ConnectionsPage(page, window),
        PageTab { Kind: PageKind.History } page => new Queries.HistoryPage(page, window),
        PageTab { Kind: PageKind.Preferences } page => new PreferencesPage(page, window),
        PageTab { Kind: PageKind.Diagram } page => new Tools.DiagramPage(page, window),
        PageTab { Kind: PageKind.Processes } page => new Tools.ProcessesPage(page, window),
        PageTab { Kind: PageKind.Roles, Connection: not null } page => new Tools.RolesPage(page, window),
        PageTab { Kind: PageKind.Backups, Connection: not null } page => new Tools.BackupsPage(page, window),
        PageTab { Kind: PageKind.Statistics } page => new Tools.StatisticsPage(page, window),
        Tables.TableTab table => new Tables.TablePage(table, window),
        Stored.StoredTab stored => new Stored.StoredPage(stored, window),
        Tables.NewTableTab table => new Tables.NewTablePage(table, window),
        _ => throw new NotSupportedException(tab.GetType().Name),
    };
}
