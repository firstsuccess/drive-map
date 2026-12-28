using System.Text.Json.Nodes;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Monja;

internal sealed class AccountWindow : Window
{
    private readonly AccountSession session;
    private readonly List<Provider> providers;
    private readonly IReadOnlyDictionary<string, AccountProfile> accounts;
    private readonly Func<string, bool> referenced;
    private readonly Func<string, bool> mounted;
    private readonly CancellationTokenSource cancel = new();
    private readonly DockPanel layout = new() { Margin = new Thickness(10) };
    private readonly StackPanel buttons = new() { Orientation = Orientation.Horizontal };
    private readonly TextBlock status = new() { Margin = new Thickness(6), TextWrapping = TextWrapping.Wrap };
    private readonly ContentControl body = new();
    private bool running;
    private bool closeRequested;
    private bool committed;
    private string? name;
    private AccountProfile? newAccount;
    private JsonObject? original;
    private string action = "";
    private static string T(string key) => Texts.Get(key);

    private sealed record Provider(string Type, string Label, JsonArray Options, string Preset = "", string Service = "")
    {
        public override string ToString() => Label;
    }

    private AccountWindow(Window owner, AccountSession session, JsonArray list,
        IReadOnlyDictionary<string, AccountProfile> accounts, Func<string, bool> referenced, Func<string, bool> mounted)
    {
        this.session = session;
        this.accounts = accounts;
        this.referenced = referenced;
        this.mounted = mounted;
        Owner = owner;
        Title = T("Accounts");
        Width = 820;
        Height = 650;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        DockPanel.SetDock(buttons, Dock.Bottom);
        DockPanel.SetDock(status, Dock.Bottom);
        layout.Children.Add(buttons);
        layout.Children.Add(status);
        layout.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = layout;
        providers = list.OfType<JsonObject>()
            .Where(p => Rclone.Supported(Value(p, "Name")) && !Flag(p, "Hide"))
            .Select(p => new Provider(Value(p, "Name"), Value(p, "Description"), p["Options"]?.AsArray() ?? []))
            .ToList();
        Closing += (_, e) =>
        {
            if (!running || committed) return;
            e.Cancel = true;
            closeRequested = true;
            cancel.Cancel();
        };
        Closed += (_, _) => cancel.Dispose();
    }

    internal static async Task<bool> Manage(Window owner, IReadOnlyDictionary<string, AccountProfile> accounts,
        Func<string, bool> referenced, Func<string, bool> mounted, string? reauthorize = null)
    {
        using var startup = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var session = await AccountSession.Start(startup.Token);
        var payload = await session.Call("config/providers", null, startup.Token);
        var window = new AccountWindow(owner, session, payload["providers"]!.AsArray(), accounts, referenced, mounted);
        window.Menu(reauthorize);
        return window.ShowDialog() == true;
    }

    private void Menu(string? reauthorize)
    {
        var fields = new Fields();
        var choices = AccountProfile.Choices(accounts.Values);
        var account = fields.Choice("Account", choices,
            choices.FirstOrDefault(c => c.Profile.Id == reauthorize) ?? choices.FirstOrDefault());
        string? SelectedId() => (account.SelectedItem as AccountChoice)?.Profile.Id;
        Show(fields.Panel);
        Add("AddAccount", () => { ChooseProvider(); return Task.CompletedTask; });
        Add("Edit", async () => await Existing(SelectedId(), "Edit"));
        Add("Reauthorize", async () => await Existing(SelectedId(), "Reauthorize"));
        Add("TestConnection", () => Test(SelectedId()));
        Add("Delete", async () =>
        {
            string selected = Selection(SelectedId());
            if (mounted(selected)) throw new UserError("DisconnectForAccount");
            if (referenced(selected)) throw new UserError("AccountInUse");
            if (MessageBox.Show(this, T("DeleteAccountConfirm"), Title, MessageBoxButton.OKCancel,
                MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
            await session.Call("config/delete", new { name = selected }, cancel.Token);
            Save();
        });
        CloseButton();
    }

    private void ChooseProvider()
    {
        var fields = new Fields();
        var nameInput = fields.Text("AccountName", "");
        var primary = new (string Type, string Label, string Preset)[]
        {
            ("onedrive", "OneDrivePersonal", ""), ("onedrive", "OneDriveBusiness", ""),
            ("onedrive", "SharePoint Online", ""), ("onedrive", "Microsoft Teams", ""),
            ("drive", "Google Drive", ""), ("drive", "GoogleShared", ""),
            ("box", "Box", ""), ("dropbox", "Dropbox", ""), ("sftp", "SFTP", ""),
            ("ftp", "FTP", ""), ("ftp", "FTPS", "explicit_tls"), ("smb", "SMB", ""),
            ("s3", "Amazon S3", "AWS"), ("azureblob", "Azure Blob Storage", "")
        };
        var choices = primary.Select(p => providers.FirstOrDefault(x => x.Type == p.Type) is Provider provider
            ? provider with { Label = T(p.Label), Preset = p.Preset, Service = p.Label } : null).OfType<Provider>().ToList();
        var other = new Provider("", T("OtherService"), []);
        choices.Add(other);
        var service = new ComboBox { ItemsSource = choices, SelectedIndex = 0 };
        var backend = new ComboBox { ItemsSource = providers.OrderBy(p => p.Label), SelectedIndex = 0 };
        fields.Add("Service", service);
        var more = new Fields();
        more.Add("OtherService", backend);
        fields.Panel.Children.Add(more.Panel);
        more.Panel.Visibility = Visibility.Collapsed;
        service.SelectionChanged += (_, _) => more.Panel.Visibility =
            ReferenceEquals(service.SelectedItem, other) ? Visibility.Visible : Visibility.Collapsed;
        Show(fields.Panel);
        Provider SelectionFromForm()
        {
            string proposed = nameInput.Text.Trim();
            if (proposed.Length is 0 or > 128 || proposed.Any(char.IsControl)) throw new UserError("InvalidAccountName");
            var provider = (Provider)(ReferenceEquals(service.SelectedItem, other) ? backend.SelectedItem : service.SelectedItem);
            string serviceName = provider.Service.Length == 0 ? provider.Type : provider.Service;
            newAccount = newAccount is null
                ? AccountProfile.Create(provider.Type, proposed, serviceName)
                : newAccount with { Type = provider.Type, Login = proposed, Service = serviceName };
            name = newAccount.Id;
            action = "AddAccount";
            return provider;
        }
        Add("Next", async () =>
        {
            var provider = SelectionFromForm();
            var metadata = provider.Options.OfType<JsonObject>();
            if (metadata.Any(option => Value(option, "Name") == "token") &&
                !metadata.Any(option => Flag(option, "Required") && Value(option, "Name") != "token"))
                await Advance(provider.Type, [], null, null);
            else Options(provider, null);
        });
        Add("Advanced", () =>
        {
            Options(SelectionFromForm(), null);
            return Task.CompletedTask;
        });
        var custom = Add("CustomOAuthApp", () =>
        {
            var provider = SelectionFromForm();
            var settings = new Fields();
            var help = new TextBlock { Text = T("CustomOAuthHelp"), TextWrapping = TextWrapping.Wrap };
            settings.Panel.Children.Add(help);
            var client = settings.Text("OAuthClientId", "");
            PasswordBox? secret = null;
            if (provider.Options.OfType<JsonObject>().Any(o => Value(o, "Name") == "client_secret"))
            {
                secret = new PasswordBox();
                settings.Add("OAuthClientSecret", secret);
            }
            Show(settings.Panel);
            Add("Next", async () =>
            {
                if (string.IsNullOrWhiteSpace(client.Text)) throw new UserError("RequiredField");
                var values = new Dictionary<string, string> { ["client_id"] = client.Text.Trim() };
                if (!string.IsNullOrWhiteSpace(secret?.Password)) values["client_secret"] = secret.Password;
                await Advance(provider.Type, values, null, null);
            });
            CloseButton();
            return Task.CompletedTask;
        });
        void UpdateCustomButton()
        {
            var candidate = (ReferenceEquals(service.SelectedItem, other) ? backend.SelectedItem : service.SelectedItem) as Provider;
            custom.Visibility = candidate?.Options.OfType<JsonObject>().Any(o => Value(o, "Name") == "client_id") == true
                ? Visibility.Visible : Visibility.Collapsed;
        }
        service.SelectionChanged += (_, _) => UpdateCustomButton();
        backend.SelectionChanged += (_, _) => UpdateCustomButton();
        UpdateCustomButton();
        CloseButton();
    }

    private async Task Existing(string? selected, string operation)
    {
        name = Selection(selected);
        action = operation;
        if (mounted(name)) throw new UserError("DisconnectForAccount");
        if (operation == "Edit" && referenced(name)) throw new UserError("AccountInUse");
        original = await session.Call("config/get", new { name }, cancel.Token);
        if (operation == "Reauthorize")
        {
            var fields = new Fields();
            fields.Text("Account", accounts[name].Login, false);
            Show(fields.Panel);
            Add("AuthorizeBrowser", () => Advance(null, [], null, null));
            CloseButton();
            return;
        }
        var provider = providers.FirstOrDefault(p => p.Type == accounts[name].Type) ?? throw new UserError("AccountRequestFailed");
        Options(provider, original);
    }

    private void Options(Provider provider, JsonObject? existing)
    {
        var basic = new Fields();
        var advanced = new Fields();
        var inputs = new List<(string Key, Func<string> Read, string Initial, bool Required, bool Hidden)>();
        var parameters = new Dictionary<string, string>();
        if (provider.Preset == "explicit_tls") parameters["explicit_tls"] = "true";
        if (provider.Preset == "AWS") parameters["provider"] = "AWS";
        foreach (var option in provider.Options.OfType<JsonObject>())
        {
            string key = Value(option, "Name");
            if (key is "" or "token" || parameters.ContainsKey(key) || Flag(option, "NoPrefix") ||
                Value(option, "Hide") is not ("" or "0")) continue;
            string defaultValue = Value(option, "DefaultStr");
            bool hidden = Secret(option);
            string initial = hidden ? "" : existing?[key]?.ToString() ?? defaultValue;
            var target = Flag(option, "Advanced") || key is "client_id" or "client_secret" or "tenant" ? advanced : basic;
            bool required = Flag(option, "Required");
            var read = Editor(target, option, key, initial, required);
            inputs.Add((key, read, initial, required, hidden));
        }
        basic.Panel.Children.Add(new Expander { Header = T("Advanced"), Content = advanced.Panel,
            Margin = new Thickness(0, 8, 0, 0) });
        Show(basic.Panel);
        Add("Next", async () =>
        {
            foreach (var (key, read, initial, required, hidden) in inputs)
            {
                string value = read();
                if (required && string.IsNullOrWhiteSpace(value) && string.IsNullOrEmpty(existing?[key]?.ToString()))
                    throw new UserError("RequiredField");
                if (value != initial || existing is null && required && !hidden) parameters[key] = value;
            }
            await Advance(existing is null ? provider.Type : null, parameters, null, null);
        });
        CloseButton();
    }

    private async Task Advance(string? type, Dictionary<string, string> values, string? state, string? answer,
        bool authorize = false)
    {
        if (type is not null && newAccount is { } profile)
        {
            values[AccountProfile.LoginKey] = profile.Login;
            values[AccountProfile.ServiceKey] = profile.Service;
        }
        status.Text = T("AccountWorking");
        var output = authorize
            ? await session.Authorize(name!, state!, address => System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true })?.Dispose(), cancel.Token)
            : await session.Step(name!, type, values, state, answer, cancel.Token);
        string next = Value(output, "State");
        bool error = Value(output, "Error").Length != 0;
        if (next.Length == 0)
        {
            if (error) throw new UserError("AccountRequestFailed");
            if (action == "Reauthorize" && original is not null && referenced(name!))
            {
                var updated = await session.Call("config/get", new { name }, cancel.Token);
                original.Remove("token");
                updated.Remove("token");
                if (!JsonNode.DeepEquals(original, updated)) throw new UserError("AccountTargetChanged");
            }
            Show(new TextBlock { Text = T("AccountReady"), Margin = new Thickness(15), TextWrapping = TextWrapping.Wrap });
            Add("TestConnection", () => Test(name));
            Add("Save", () => { Save(); return Task.CompletedTask; });
            CloseButton();
            return;
        }
        if (output["Option"] is not JsonObject question) throw new UserError("AccountRequestFailed");
        var fields = new Fields();
        string key = Value(question, "Name");
        bool oauth = next.Contains("oauth-islocal", StringComparison.OrdinalIgnoreCase) || key == "config_is_local";
        Func<string> read = oauth ? () => "true" :
            Editor(fields, question, key, Secret(question) ? "" : Value(question, "DefaultStr"),
                Flag(question, "Required"), true);
        if (oauth) fields.Panel.Children.Add(new TextBlock { Text = T("BrowserHelp"), TextWrapping = TextWrapping.Wrap });
        Show(fields.Panel);
        if (error) status.Text = T("AccountRequestFailed");
        Add(oauth ? "AuthorizeBrowser" : "Next", async () =>
        {
            string value = read();
            if (Flag(question, "Required") && string.IsNullOrWhiteSpace(value)) throw new UserError("RequiredField");
            await Advance(null, [], next, value, oauth);
        });
        CloseButton();
    }

    private Func<string> Editor(Fields fields, JsonObject option, string key, string initial, bool required, bool question = false)
    {
        string label = required ? key + " *" : key;
        string help = Value(option, "Help");
        Control input;
        Func<string> read;
        if (Secret(option))
        {
            var password = new PasswordBox();
            input = password;
            read = () => password.Password;
        }
        else if (Value(option, "Type") == "bool")
        {
            var check = new CheckBox { IsChecked = initial.Equals("true", StringComparison.OrdinalIgnoreCase) };
            input = check;
            read = () => check.IsChecked == true ? "true" : "false";
        }
        else if (option["Examples"] is JsonArray examples && examples.Count > 0)
        {
            var choices = examples.OfType<JsonObject>().Select(e => (Value: Value(e, "Value"), Help: Value(e, "Help"))).ToArray();
            var combo = new ComboBox { IsEditable = !Flag(option, "Exclusive"), Text = initial };
            foreach (var choice in choices)
            {
                var item = new ComboBoxItem { Content = choice.Help.Split('\n')[0].Trim(), Tag = choice.Value, ToolTip = choice.Help };
                if (string.IsNullOrEmpty(item.Content?.ToString())) item.Content = choice.Value;
                // Editable choices use their values in the text box, with descriptions available as tooltips.
                if (combo.IsEditable) item.Content = choice.Value;
                combo.Items.Add(item);
                if (choice.Value == initial) combo.SelectedItem = item;
            }
            input = combo;
            read = () => combo.IsEditable ? combo.Text : (combo.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        }
        else
        {
            var text = new TextBox { Text = initial };
            input = text;
            read = () =>
            {
                string value = text.Text;
                if (value.Length > 0 && Value(option, "Type") is "int" or "int64" or "uint" or "uint64" &&
                    !decimal.TryParse(value, System.Globalization.NumberStyles.AllowLeadingSign,
                        System.Globalization.CultureInfo.InvariantCulture, out _))
                    throw new UserError("RequiredField");
                return value;
            };
            if (key.EndsWith("_file", StringComparison.Ordinal) || key.EndsWith("_dir", StringComparison.Ordinal))
            {
                var browse = Form.MakeButton("BrowseFolders");
                browse.HorizontalAlignment = HorizontalAlignment.Right;
                browse.Click += (_, _) =>
                {
                    if (key.EndsWith("_dir", StringComparison.Ordinal))
                    {
                        var dialog = new Microsoft.Win32.OpenFolderDialog();
                        if (dialog.ShowDialog(this) == true) text.Text = dialog.FolderName;
                    }
                    else
                    {
                        var dialog = new Microsoft.Win32.OpenFileDialog();
                        if (dialog.ShowDialog(this) == true) text.Text = dialog.FileName;
                    }
                };
                fields.Add(label, input);
                fields.Panel.Children.Add(browse);
                input.ToolTip = help;
                return read;
            }
        }
        input.ToolTip = help;
        fields.Add(label, input);
        if (help.Length != 0 && (question || required))
            fields.Panel.Children.Add(new TextBlock { Text = help.Split("\n\n")[0], TextWrapping = TextWrapping.Wrap });
        return read;
    }

    private async Task Test(string? selected)
    {
        string remote = Selection(selected);
        status.Text = T("AccountWorking");
        await session.Call("operations/list", new { fs = remote + ":", remote = "", opt = new { dirsOnly = true, noModTime = true } }, cancel.Token);
        status.Text = T("AccountTestPassed");
    }

    private void Save()
    {
        session.Commit();
        committed = true;
        DialogResult = true;
    }
    private static string Selection(string? value) => value ?? throw new UserError("SelectAccount");
    private static bool Secret(JsonObject option) => Flag(option, "IsPassword") || Flag(option, "Sensitive") ||
        Value(option, "Name").Contains("token", StringComparison.OrdinalIgnoreCase);
    private static string Value(JsonObject json, string key) => json[key]?.ToString() ?? "";
    private static bool Flag(JsonObject json, string key) => Value(json, key) == "true";

    private void Show(UIElement content)
    {
        body.Content = content;
        buttons.Children.Clear();
        status.Text = "";
    }

    private Button Add(string key, Func<Task> callback)
    {
        var button = Form.MakeButton(key);
        button.IsDefault = key is "Next" or "AuthorizeBrowser";
        button.Click += async (_, _) =>
        {
            if (running) return;
            running = true;
            status.Foreground = SystemColors.ControlTextBrush;
            body.IsEnabled = false;
            try { await callback(); }
            catch (Exception e) when (!closeRequested)
            {
                status.Foreground = Brushes.Firebrick;
                status.Text = T(e is UserError userError ? userError.Message : "AccountRequestFailed");
            }
            catch (Exception) when (closeRequested) { }
            finally
            {
                body.IsEnabled = true;
                running = false;
                if (closeRequested) Close();
            }
        };
        buttons.Children.Add(button);
        return button;
    }

    private void CloseButton()
    {
        var button = Form.MakeButton("Cancel");
        button.IsCancel = false;
        button.Click += (_, _) => Close();
        buttons.Children.Add(button);
    }
}
