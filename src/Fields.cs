using System.Windows;
using System.Windows.Controls;

namespace Monja;

internal class Fields
{
    internal StackPanel Panel { get; } = new() { Margin = new Thickness(15), MaxWidth = 740,
        HorizontalAlignment = HorizontalAlignment.Stretch };

    internal void Add(string key, Control control, bool enabled = true)
    {
        var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.Children.Add(new Label { Content = new TextBlock { Text = Texts.Get(key), TextWrapping = TextWrapping.Wrap },
            Target = control, VerticalContentAlignment = VerticalAlignment.Center });
        control.MinHeight = 25;
        control.VerticalContentAlignment = VerticalAlignment.Center;
        control.IsEnabled = enabled;
        Grid.SetColumn(control, 1);
        row.Children.Add(control);
        Panel.Children.Add(row);
    }

    internal TextBox Text(string key, string value, bool enabled = true)
    {
        var control = new TextBox { Text = value, Padding = new Thickness(4, 0, 4, 0) };
        Add(key, control, enabled);
        return control;
    }

    internal CheckBox Check(string key, bool value)
    {
        var control = new CheckBox { IsChecked = value };
        Add(key, control, true);
        return control;
    }

    internal ComboBox Choice<T>(string key, T[] values, T? value, bool enabled = true) where T : class
    {
        var control = new ComboBox { ItemsSource = values, SelectedItem = value };
        Add(key, control, enabled);
        return control;
    }
}

internal sealed class Form
{
    private readonly Fields fields = new();
    private readonly Window window;
    private readonly StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };

    internal Form(Window owner, string title)
    {
        var panel = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(buttons);
        panel.Children.Add(new ScrollViewer { Content = fields.Panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        window = new Window { Owner = owner, Title = Texts.Get(title), Content = panel, Width = 690, Height = 700,
            MinWidth = 540, MinHeight = 410, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
    }

    internal static Button MakeButton(string key) => new() { Content = Texts.Get(key), Margin = new Thickness(3),
        Padding = new Thickness(11, 5, 11, 5), MinHeight = 29 };
    internal TextBox Text(string key, string value, bool enabled = true) => fields.Text(key, value, enabled);
    internal CheckBox Check(string key, bool value) => fields.Check(key, value);
    internal ComboBox Choice<T>(string key, T[] values, T? value, bool enabled = true) where T : class =>
        fields.Choice(key, values, value, enabled);

    internal void Browse(Func<Window, Task> action, bool enabled)
    {
        var button = MakeButton("BrowseFolders");
        button.IsEnabled = enabled;
        button.HorizontalAlignment = HorizontalAlignment.Right;
        button.Click += async (_, _) =>
        {
            window.IsEnabled = false;
            try { await action(window); }
            catch (Exception e) { MessageBox.Show(window, Texts.Get(e is UserError error ? error.Message : "Failed"),
                window.Title, MessageBoxButton.OK, MessageBoxImage.Warning); }
            finally { window.IsEnabled = true; }
        };
        fields.Panel.Children.Add(button);
    }

    internal void Save(Action action) => SaveAsync(() => { action(); return Task.CompletedTask; });

    internal void SaveAsync(Func<Task> action)
    {
        var save = MakeButton("Save");
        save.IsDefault = true;
        save.Click += async (_, _) =>
        {
            window.IsEnabled = false;
            try { await action(); window.DialogResult = true; }
            catch (Exception e) { MessageBox.Show(window, Texts.Get(e is UserError ue ? ue.Message : "Failed"),
                window.Title, MessageBoxButton.OK, MessageBoxImage.Warning); }
            finally { window.IsEnabled = true; }
        };
        var cancel = MakeButton("Cancel");
        cancel.IsCancel = true;
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);
    }

    internal void ShowDialog() => window.ShowDialog();
}
