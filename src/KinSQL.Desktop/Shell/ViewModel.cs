using CommunityToolkit.Mvvm.ComponentModel;
using KinSQL.Desktop.Localization;

namespace KinSQL.Desktop.Shell;

/// <summary>What a screen shows, without knowing the screen.</summary>
public abstract class ViewModel : ObservableObject
{
    public Texts T => Texts.Current;
}
