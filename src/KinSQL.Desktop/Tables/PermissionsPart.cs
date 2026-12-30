using Avalonia.Controls;
using KinSQL.Core.Structure;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Shell;

namespace KinSQL.Desktop.Tables;

/// <summary>Who can use a view, and for what.</summary>
internal sealed class PermissionsPart : DockPanel, IPage
{
    private static readonly Texts T = Texts.Current;

    private readonly TableTab _tab;
    private readonly DataList<Grant> _list = new(T.Permissions,
    [
        new(T.Who, "220", grant => Ui.Line(grant.Grantee, "mono bold")),
        new(T.Permissions, "*", grant => Ui.Line(string.Join(", ", grant.Privileges), "mono")),
        new(T.Where, "150", grant => Ui.Line(T.Name(grant.Scope))),
        new(T.CanGrant, "150", grant => Ui.Line(grant.CanGrant ? T.Yes : T.No)),
    ], "mid");
    private readonly ContentControl _message = new() { IsHitTestVisible = false };
    private TableDetails? _read;

    public PermissionsPart(TableTab tab)
    {
        _tab = tab;
        _list.List.Name = "GrantList";
        Children.Add(new Panel { Children = { _list, _message } });
    }

    public void Shown() => _ = ReadAsync();

    private async Task ReadAsync()
    {
        if (_tab.Connection?.Catalog is not { } catalog || _read == _tab.Details) return;
        _message.Content = Ui.Empty(T.Loading);
        try
        {
            var grants = await catalog.GrantsAsync(_tab.Item);
            _read = _tab.Details;
            _list.Show(grants);
            _message.Content = grants.Count > 0 ? null : Ui.Empty(T.NoGrants, T.NoGrantsText);
        }
        catch (Exception error)
        {
            _message.Content = Ui.Empty(T.CouldNotRead(T.Permissions), Errors.Describe(error));
        }
    }
}
