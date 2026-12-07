using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;

namespace IncoConnector.Desktop;

internal enum StartupChoice { Close, First, Second }

internal static class StartupIssueDialog
{
    internal static StartupChoice Show(string heading, string message, Exception failure,
        string? firstAction = null, string? secondAction = null, Window? owner = null)
    {
        var assembly = typeof(StartupIssueDialog).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString();
        var report = $"Inco Connector {version}{Environment.NewLine}{failure}";
        var choice = StartupChoice.Close;
        var window = new Window
        {
            Title = heading, Width = 660, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = owner is { IsVisible: true } ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen
        };
        if (owner is { IsVisible: true }) window.Owner = owner;

        var content = new StackPanel { Margin = new Thickness(22) };
        window.Content = content;
        content.Children.Add(new TextBlock { Text = heading, FontSize = 21, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        content.Children.Add(new TextBlock { Text = message, Margin = new Thickness(0, 8, 0, 12), TextWrapping = TextWrapping.Wrap });
        content.Children.Add(new TextBox
        {
            Text = report, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Height = 122,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(6)
        });
        var buttons = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        content.Children.Add(buttons);
        if (firstAction is not null) AddAction(firstAction, StartupChoice.First);
        if (secondAction is not null) AddAction(secondAction, StartupChoice.Second);
        var copy = new Button { Content = "Copy details", Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 4) };
        copy.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(report);
                copy.Content = "Details copied";
            }
            catch (ExternalException) { copy.Content = "Select details and press Ctrl+C"; }
        };
        buttons.Children.Add(copy);
        var close = AddAction("Close", StartupChoice.Close);
        close.IsCancel = true;
        window.ShowDialog();
        return choice;

        Button AddAction(string label, StartupChoice value)
        {
            var button = new Button { Content = label, Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 4) };
            button.Click += (_, _) => { choice = value; window.Close(); };
            buttons.Children.Add(button);
            return button;
        }
    }
}
