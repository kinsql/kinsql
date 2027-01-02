using CommunityToolkit.Mvvm.ComponentModel;
using KinSQL.Core.Connections;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Queries;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Tables;

namespace KinSQL.Desktop.Stored;

/// <summary>A routine, a trigger, a sequence or an event, only to look at it.</summary>
public sealed partial class StoredTab : StructureTab
{
    private CancellationTokenSource? _reading;
    private bool _isClosed;

    public StoredTab(ITabHost host, Connection connection, StoredObject item) : base(host, connection) => (Item, Title, Schema) = (item, item.Label, item.Schema);

    public StoredObject Item { get; }
    public override IconKind Icon => IconOf(Item.Kind);

    /// <summary>What is known of it. It is null until it is read, or if it is not there.</summary>
    [ObservableProperty] public partial StoredDetails? Details { get; private set; }
    [ObservableProperty] public partial bool IsLoading { get; private set; }

    /// <summary>The server answered, and it does not have it.</summary>
    [ObservableProperty] public partial bool IsMissing { get; private set; }

    /// <summary>Why it could not be read.</summary>
    [ObservableProperty] public partial string Problem { get; private set; } = "";

    /// <summary>Reads it again each time: somebody else can have changed it.</summary>
    public async Task LoadAsync()
    {
        if (IsLoading || _isClosed || Connection is not { } connection) return;
        using var reading = _reading = new CancellationTokenSource();
        (IsLoading, Problem) = (true, "");
        try
        {
            if (!connection.IsConnected && !await Host.ConnectAsync(connection)) Problem = T.NotConnectedYet;
            else if (connection.Catalog is { } catalog)
            {
                Details = await catalog.InspectStoredAsync(Item, reading.Token);
                IsMissing = Details == null;
            }
        }
        catch (Exception error)
        {
            // What was read before could be old, and nothing would say so.
            Details = null;
            Problem = Errors.Describe(error);
        }
        finally
        {
            _reading = null;
            IsLoading = false;
        }
    }

    public void StopReading() => _reading?.Cancel();

    public override Task CloseSessionAsync()
    {
        StopReading();
        return base.CloseSessionAsync();
    }

    public override Task CloseAsync()
    {
        _isClosed = true;
        return base.CloseAsync();
    }

    public static IconKind IconOf(StoredKind kind) => kind switch
    {
        StoredKind.Procedure => IconKind.SquareTerminal,
        StoredKind.Trigger => IconKind.Zap,
        StoredKind.Sequence => IconKind.Hash,
        StoredKind.Event => IconKind.Clock,
        _ => IconKind.SquareFunction,
    };
}
