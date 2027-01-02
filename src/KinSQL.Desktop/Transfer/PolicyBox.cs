using Avalonia.Controls;
using KinSQL.Core.Transfer;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;

namespace KinSQL.Desktop.Transfer;

/// <summary>What to do with an error.</summary>
internal sealed class PolicyBox : StackPanel
{
    private readonly RadioButton _all;

    /// <param name="canUndo">If not, only what goes well can be kept.</param>
    /// <param name="keepsGood">What keeping it is called, if it is not as usual.</param>
    public PolicyBox(bool isScript, bool canUndo, string? keepsGood = null)
    {
        var t = Texts.Current;
        Spacing = 6;
        _all = new RadioButton { Name = "AllBox", Content = t.AllOrNothing, IsChecked = canUndo, IsEnabled = canUndo };
        var good = new RadioButton { Name = "GoodBox", Content = keepsGood ?? (isScript ? t.StopAtError : t.LeaveWrongRows), IsChecked = !canUndo };
        _all.IsCheckedChanged += (_, _) => Changed?.Invoke();
        Children.AddRange([Ui.Text(isScript ? t.IfAStatementFails : t.IfSomethingFails, "bold"), _all, good]);
        if (!canUndo) Children.Add(Ui.Note("warn", IconKind.TriangleAlert, t.PartCanStay, isScript ? t.ScriptCannotUndo : t.TableCannotUndo));
    }

    /// <summary>Another one was chosen.</summary>
    public Action? Changed { get; init; }

    public ImportPolicy Policy => _all.IsChecked == true ? ImportPolicy.AllOrNothing : ImportPolicy.KeepGood;
}
