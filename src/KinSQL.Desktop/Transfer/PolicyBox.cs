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
    public PolicyBox(bool isScript, bool canUndo)
    {
        var t = Texts.Current;
        Spacing = 6;
        _all = new RadioButton { Name = "AllBox", Content = t.AllOrNothing, IsChecked = canUndo, IsEnabled = canUndo };
        var good = new RadioButton { Name = "GoodBox", Content = isScript ? t.StopAtError : t.LeaveWrongRows, IsChecked = !canUndo };
        Children.AddRange([Ui.Text(t.IfSomethingFails, "bold"), _all, good]);
        if (!canUndo) Children.Add(Ui.Text(isScript ? t.ScriptCannotUndo : t.TableCannotUndo, "muted"));
    }

    public ImportPolicy Policy => _all.IsChecked == true ? ImportPolicy.AllOrNothing : ImportPolicy.KeepGood;
}
