using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using KinSQL.Core.Sql;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Shell;

namespace KinSQL.Desktop.Queries;

/// <summary>A line for each parameter: its value, its type, and whether it is NULL or confidential.</summary>
internal sealed class ParametersForm : UserControl
{
    private static readonly Texts T = Texts.Current;
    private static readonly ParameterType[] Types = Enum.GetValues<ParameterType>();

    private readonly SqlDialect _dialect;
    private readonly List<Line> _lines;

    public ParametersForm(ParametersRequest request)
    {
        _dialect = request.Dialect;
        _lines = [.. request.Known.Select((value, i) => new Line(value, i))];
        // The heads are in the same grid, so that they are over what they name.
        var grid = new Grid { ColumnDefinitions = new("Auto,12,*,8,160,12,Auto,12,Auto") };
        grid.RowDefinitions.Add(new(GridLength.Auto));
        grid.Children.AddRange([Ui.Text(T.ParameterName, "small muted"), Ui.Text(T.ParameterValue, "small muted").At(2), Ui.Text(T.ParameterType, "small muted").At(4)]);
        for (var i = 0; i < _lines.Count; i++)
        {
            grid.RowDefinitions.Add(new(GridLength.Auto));
            var line = _lines[i];
            grid.Children.AddRange([line.Label.At(0, i + 1), line.Box.At(2, i + 1), line.Choice.At(2, i + 1), line.Kind.At(4, i + 1), line.Null.At(6, i + 1), line.Secret.At(8, i + 1)]);
        }
        Content = Ui.Column(14, grid, Ui.Text(T.ParametersHelp, "small muted"));
    }

    public IReadOnlyList<ParameterValue> Values => _lines.ConvertAll(line => line.Value);

    /// <returns>What is wrong, or null. The keyboard goes to it.</returns>
    public string? Check()
    {
        foreach (var line in _lines)
        {
            var value = line.Value;
            if (_dialect.Check(value) is not { } problem) continue;
            line.Box.Focus();
            return problem == ValueProblem.TooManyDigits ? T.TooManyDigits(value.Name) : T.WrongValue(value.Name, value.Type);
        }
        return null;
    }

    /// <summary>A text can have several lines, and one that is pasted must not lose any. The key Enter alone accepts the dialog.</summary>
    private sealed class ValueBox : TextBox
    {
        protected override Type StyleKeyOverride => typeof(TextBox);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None) return;
            base.OnKeyDown(e);
        }
    }

    private sealed class Line
    {
        private readonly string _name;
        // What was confidential before cannot be seen now by taking the mark away.
        private bool _isRemembered;

        public Line(ParameterValue value, int number)
        {
            _name = value.Name;
            _isRemembered = value is { IsSecret: true, Text.Length: > 0 };
            Label = Ui.Line($":{_name}", "mono bold");
            Label.MaxWidth = 170;
            Label.Margin = new(0, 5);
            ToolTip.SetTip(Label, _name);
            Box = new ValueBox { Name = $"ParameterBox{number}", Text = value.Text, AcceptsReturn = true, MaxHeight = 96, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 5) }.With("mono");
            Box.Named($":{_name}, {T.ParameterValue}");
            Choice = Ui.Choice(["true", "false"], bool.TryParse(value.Text, out var isTrue) && !isTrue ? 1 : 0);
            (Choice.Name, Choice.HorizontalAlignment, Choice.VerticalAlignment) = ($"ParameterChoice{number}", HorizontalAlignment.Stretch, VerticalAlignment.Center);
            Choice.Named($":{_name}, {T.ParameterValue}");
            Kind = Ui.Choice([.. Types.Select(T.Name)], Array.IndexOf(Types, value.Type), _ => Show());
            (Kind.Name, Kind.HorizontalAlignment, Kind.VerticalAlignment) = ($"ParameterType{number}", HorizontalAlignment.Stretch, VerticalAlignment.Center);
            Kind.Named($":{_name}, {T.ParameterType}");
            Null = Ui.Check("NULL", value.Text == null, _ => Show());
            Null.Name = $"ParameterNull{number}";
            Null.Named($":{_name}, NULL");
            ToolTip.SetTip(Null, T.NullTip);
            Secret = Ui.Check(T.Confidential, value.IsSecret, isSecret =>
            {
                if (!isSecret && _isRemembered) Box.Text = "";
                _isRemembered = false;
                Show();
            });
            Secret.Name = $"ParameterSecret{number}";
            Secret.Named($":{_name}, {T.Confidential}");
            ToolTip.SetTip(Secret, T.ConfidentialTip);
            Show();
        }

        public TextBlock Label { get; }
        public TextBox Box { get; }
        public ComboBox Choice { get; }
        public ComboBox Kind { get; }
        public CheckBox Null { get; }
        public CheckBox Secret { get; }

        private ParameterType Type => Types[Math.Max(0, Kind.SelectedIndex)];

        public ParameterValue Value => new(_name, Type,
            Null.IsChecked == true ? null : Type == ParameterType.Boolean ? Choice.SelectedIndex == 1 ? "false" : "true" : Box.Text ?? "", Secret.IsChecked == true);

        private void Show()
        {
            var isNull = Null.IsChecked == true;
            Choice.IsVisible = Type == ParameterType.Boolean;
            Box.IsVisible = !Choice.IsVisible;
            Box.IsEnabled = Choice.IsEnabled = !isNull;
            Box.PasswordChar = Secret.IsChecked == true ? '●' : '\0';
            Box.PlaceholderText = isNull ? "NULL" : T.HowToWrite(Type);
        }
    }
}
