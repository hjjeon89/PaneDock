using System.Reflection;
using System.Windows;
using System.Windows.Input;
using PaneDock.App.Controls;

namespace PaneDock.App;

public partial class FeatureGuideWindow : Window
{
    public event Action? ShortcutHelpRequested;

    public FeatureGuideWindow()
    {
        InitializeComponent();
        var version = typeof(FeatureGuideWindow).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        VersionBadge.Text = string.IsNullOrWhiteSpace(version) ? "PaneDock" : $"V{version}";
        FeatureGroupsList.ItemsSource = FeatureGuideCatalog.Groups;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
        else if (e.Key == Key.F1 && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            RequestShortcutHelp();
        }
    }

    private void OpenShortcuts_Click(object sender, RoutedEventArgs e) =>
        RequestShortcutHelp();

    private void RequestShortcutHelp()
    {
        Close();
        ShortcutHelpRequested?.Invoke();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
