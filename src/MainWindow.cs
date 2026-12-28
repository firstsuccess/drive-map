using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace Monja;

internal sealed class MainWindow : Window
{
    private readonly Options options = Data.Load();
    private readonly AppLog log;
    private readonly Dictionary<Guid, Mount> mounts = [];
    private readonly Dictionary<Guid, string> errors = [];
    private readonly Dictionary<Guid, DateTime> retryAt = [];
    private readonly Dictionary<string, AccountProfile> accounts = [];
    private readonly Forms.NotifyIcon tray = new() { Icon = System.Drawing.SystemIcons.Application, Visible = true };
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly TabControl tabs = new();
    private readonly TextBlock brand = new() { FontSize = 22, FontWeight = FontWeights.SemiBold,
        VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.White };
    private static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(34, 92, 87));
    private static readonly Brush Canvas = new SolidColorBrush(Color.FromRgb(245, 249, 247));
    private static readonly Brush Tint = new SolidColorBrush(Color.FromRgb(233, 243, 239));
    private readonly TextBlock notice = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 8, 12, 8) };
    private DataGrid drives = null!;
    private DataGrid transfers = null!;
    private DataGrid caches = null!;
    private bool busy;
    private bool exiting;
    private string version = "";
    private static string T(string key) => Texts.Get(key);

    internal MainWindow(bool logon = false)
    {
        log = new AppLog(options);
        Texts.Set(options.Language);
        Width = 1120;
        Height = 690;
        MinWidth = 760;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var root = new DockPanel { Background = Canvas };
        var header = new StackPanel { Orientation = Orientation.Horizontal, Background = Accent };
        header.Children.Add(new Image
        {
            Width = 50, Height = 50, Margin = new Thickness(14, 7, 12, 7),
            Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/MonjaDriveMapper;component/Assets/monja.png"))
        });
        var iconUri = new Uri("pack://application:,,,/MonjaDriveMapper;component/Assets/monja.ico");
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(iconUri);
        using (var stream = Application.GetResourceStream(iconUri).Stream)
        using (var mascot = new System.Drawing.Icon(stream))
            tray.Icon = (System.Drawing.Icon)mascot.Clone();
        header.Children.Add(brand);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        tabs.Background = Canvas;
        tabs.BorderThickness = new Thickness(0);
        DockPanel.SetDock(notice, Dock.Bottom);
        root.Children.Add(notice);
        root.Children.Add(tabs);
        Content = root;
        Build();
        Closing += ClosingWindow;
        Closed += (_, _) => { timer.Stop(); tray.Icon?.Dispose(); tray.Dispose(); };
        Application.Current.SessionEnding += (_, e) =>
        {
            if (!mounts.Values.Any(m => m.Alive)) return;
            e.Cancel = true;
            Dispatcher.BeginInvoke(() => _ = Run(Exit));
        };
        tray.DoubleClick += (_, _) => Dispatcher.Invoke(ShowWindow);
        tray.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) Dispatcher.Invoke(ShowWindow);
        };
        timer.Tick += async (_, _) =>
        {
            if (busy) return;
            await Run(async () =>
            {
                foreach (var drive in options.Drives)
                {
                    if (mounts.TryGetValue(drive.Id, out var mount) && !mount.Alive)
                    {
                        mount.DisposeExited();
                        mounts.Remove(drive.Id);
                        errors[drive.Id] = "UnexpectedExit";
                        retryAt[drive.Id] = DateTime.UtcNow.AddSeconds(30);
                        log.Write("ERROR", drive.Id.ToString(), "rclone exited unexpectedly.");
                    }
                    if (options.Retry && retryAt.TryGetValue(drive.Id, out var time) && time <= DateTime.UtcNow)
                    {
                        log.Write("INFO", drive.Id.ToString(), "Automatic reconnect.");
                        await Connect(drive, true);
                    }
                }
                await Task.WhenAll(mounts.Values.Select(mount => mount.Poll()));
                Refresh();
            }, false);
        };
        Loaded += async (_, _) =>
        {
            if (logon && options.Minimize) Hide();
            log.Write("INFO", "-", "Application started.");
            await Run(async () =>
            {
                if (File.Exists(Rclone.Exe))
                {
                    version = (await Rclone.Version()).Split('\n')[0].Trim();
                    await ReloadAccounts();
                }
                Build();
                foreach (var drive in options.Drives.Where(d => d.Auto)) await Connect(drive);
                ShowDependencyStatus();
            });
            timer.Start();
        };
    }

    private void ShowDependencyStatus()
    {
        if (!File.Exists(Rclone.Exe)) SetNotice(T("MissingRclone"));
        else if (Rclone.WinFsp() is null) SetNotice(T("MissingWinFsp"));
    }

    private void Build()
    {
        int selectedTab = Math.Max(tabs.SelectedIndex, 0);
        Title = T("Product");
        brand.Text = Title;
        tray.Text = Title;
        var oldMenu = tray.ContextMenuStrip;
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add(T("Show"), null, (_, _) => Dispatcher.Invoke(ShowWindow));
        menu.Items.Add(T("ConnectAll"), null, (_, _) => Dispatcher.InvokeAsync(() => Run(ConnectAll)));
        menu.Items.Add(T("DisconnectAll"), null, (_, _) => Dispatcher.InvokeAsync(() => Run(DisconnectAll)));
        menu.Items.Add(T("Exit"), null, (_, _) => Dispatcher.InvokeAsync(() => Run(Exit)));
        tray.ContextMenuStrip = menu;
        oldMenu?.Dispose();

        tabs.Items.Clear();
        drives = Grid(("DriveLetter", "Letter"), ("Label", "Name"), ("Service", "Service"),
            ("Account", "Account"), ("Status", "Status"), ("Queued", "Queued"), ("CacheBytes", "Cache"),
            ("Auto", "Auto"), ("Used", "Used"), ("FreeCloud", "Free"));
        drives.LoadingRow += (_, e) =>
        {
            var row = (DriveRow)e.Row.Item;
            e.Row.Foreground = row.Color;
        };
        drives.MouseDoubleClick += (_, _) => { if (Selected() is Drive d) _ = Run(() => Edit(d, false)); };
        AddTab("Drives", WithToolbar(drives,
            Button("Accounts", Accounts), Button("Add", () => Edit(null, false)),
            Button("Edit", () => WithDrive(d => Edit(d, false))), Button("Duplicate", () => WithDrive(d => Edit(d, true))),
            Button("Connect", () => WithDrive(d => Connect(d))), Button("Explore", () => WithDrive(Explore)),
            Button("RefreshFolders", () => WithDrive(RefreshFolders)), Button("Reconnect", () => WithDrive(Reconnect)),
            Button("Disconnect", () => WithDrive(Disconnect)), Button("ConnectAll", ConnectAll),
            Button("DisconnectAll", DisconnectAll), Button("Reauthorize", () => WithDrive(Reauthorize)),
            Button("Delete", () => WithDrive(Delete)), Button("Exit", Exit)));
        transfers = Grid(("Label", "Drive"), ("Status", "State"), ("File", "Name"), ("Size", "Size"),
            ("Transferred", "Bytes"), ("Progress", "Percent"), ("Speed", "Speed"), ("Retries", "Tries"));
        AddTab("Transfers", transfers);
        caches = Grid(("Label", "Name"), ("CacheDirectory", "Path"), ("CacheBytes", "Bytes"), ("MaxSize", "Limit"),
            ("Queued", "Queued"), ("Uploading", "Uploading"), ("Errors", "Errors"), ("DiskSpace", "Space"));
        var cachePanel = WithToolbar(caches, Button("OpenFolder", OpenCache));
        var cacheNotice = new TextBlock { Text = T("CacheNoticeTitle") + "\n" + T("CacheNoticeText"),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 8, 12, 10),
            Foreground = Brushes.DarkGoldenrod };
        DockPanel.SetDock(cacheNotice, Dock.Bottom);
        cachePanel.Children.Insert(0, cacheNotice);
        AddTab("Cache", cachePanel);
        AddTab("Logs", LogPanel());
        AddTab("Settings", SettingsPanel());
        AddTab("About", AboutPanel());
        tabs.SelectedIndex = selectedTab;
        Refresh();
    }

    private void AddTab(string key, UIElement element) =>
        tabs.Items.Add(new TabItem { Header = T(key), Content = element, Padding = new Thickness(14, 7, 14, 7) });

    private static DataGrid Grid(params (string Header, string Path)[] columns)
    {
        var grid = new DataGrid
        {
            AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Single,
            SelectionUnit = DataGridSelectionUnit.FullRow, CanUserAddRows = false,
            HeadersVisibility = DataGridHeadersVisibility.Column, GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            Margin = new Thickness(10), Background = Brushes.White, AlternatingRowBackground = Canvas,
            HorizontalGridLinesBrush = Tint, BorderBrush = Tint
        };
        foreach (var (header, path) in columns)
            grid.Columns.Add(new DataGridTextColumn { Header = T(header), Binding = new Binding(path), MinWidth = 65,
                Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        return grid;
    }

    private static DockPanel WithToolbar(UIElement body, params UIElement[] controls)
    {
        var panel = new DockPanel();
        var bar = new WrapPanel { Margin = new Thickness(10, 6, 10, 0) };
        DockPanel.SetDock(bar, Dock.Top);
        foreach (var control in controls) bar.Children.Add(control);
        panel.Children.Add(bar);
        panel.Children.Add(body);
        return panel;
    }

    private Button Button(string key, Func<Task> action)
    {
        var button = Form.MakeButton(key);
        button.Background = key is "Accounts" or "Connect" ? Accent : Tint;
        if (key is "Accounts" or "Connect") button.Foreground = Brushes.White;
        button.Click += async (_, _) => await Run(action);
        return button;
    }

    private async Task Run(Func<Task> action, bool update = true)
    {
        if (busy) return;
        busy = true;
        try { await action(); }
        catch (Exception e)
        {
            SetNotice(T(e is UserError error ? error.Message : "Failed"));
            log.Write("ERROR", "-", $"Operation failed ({e.GetType().Name}).");
        }
        finally
        {
            busy = false;
            if (update && !exiting) Refresh();
        }
    }

    private void SetNotice(string text) => notice.Text = text;
    private Drive? Selected() => drives.SelectedItem is DriveRow row ? row.Drive : null;
    private Task WithDrive(Func<Drive, Task> action) =>
        action(Selected() ?? throw new UserError("SelectDrive"));
    private string Service(Drive drive) => drive.Local ? T("LocalFolder") :
        accounts.TryGetValue(drive.Account, out var account) ? account.ServiceName :
        drive.SharedService.Length > 0 ? T(drive.SharedService) : T("Unavailable");
    private string DisplayName(Drive drive) => drive.Label.Length == 0 && !drive.Local &&
        accounts.TryGetValue(drive.Account, out var account) && account.Id != account.Login
        ? account.ServiceName : drive.Name;

    private void Refresh()
    {
        var selected = Selected()?.Id;
        var selectedCache = (caches.SelectedItem as CacheRow)?.Drive.Id;
        drives.ItemsSource = options.Drives.Select(drive =>
        {
            mounts.TryGetValue(drive.Id, out var m);
            bool transferring = (m?.Cache?.Uploading ?? 0) > 0 ||
                Items(m?.Transfers ?? default, "transferring").Any();
            string status = m?.Mounted == true ? (transferring ? "Transferring" : "Connected")
                : m?.Alive == true ? "Connecting" :
                    drive.SharedSourceId is not null && !drive.Local && drive.Account.Length == 0
                    ? "TemplateAuth" : errors.GetValueOrDefault(drive.Id, "Disconnected");
            return new DriveRow(drive, m?.Mounted == true ? m.ActiveLetter + ":" : drive.MountPoint,
                DisplayName(drive), Service(drive), accounts.GetValueOrDefault(drive.Account)?.Login ?? drive.Account, T(status),
                m?.Cache is { Queued: 0 } ? T("QueueEmpty") : Number(m?.Cache?.Queued),
                Bytes(m?.Cache?.Bytes), T(drive.Auto ? "Yes" : "No"),
                Bytes(Number(m?.Capacity ?? default, "used")), Bytes(Number(m?.Capacity ?? default, "free")),
                status is "Connected" or "Transferring" ? Brushes.DarkGreen
                : errors.ContainsKey(drive.Id) ? Brushes.Firebrick : SystemColors.ControlTextBrush);
        }).ToArray();
        drives.SelectedItem = drives.Items.Cast<DriveRow>().FirstOrDefault(r => r.Drive.Id == selected);
        caches.ItemsSource = options.Drives.Select(d =>
        {
            var c = mounts.GetValueOrDefault(d.Id)?.Cache;
            return new CacheRow(d, DisplayName(d), d.Cache, Bytes(c?.Bytes), d.Max, Number(c?.Queued),
                Number(c?.Uploading), Number(c?.Errors),
                c is null ? T("Unavailable") : T(c.OutOfSpace ? "DiskFull" : "Normal"));
        }).ToArray();
        caches.SelectedItem = caches.Items.Cast<CacheRow>().FirstOrDefault(r => r.Drive.Id == selectedCache);
        transfers.ItemsSource = options.Drives.Where(d => mounts.ContainsKey(d.Id)).SelectMany(TransferRows).ToArray();
        if (mounts.Values.Any(m => m.Cache?.OutOfSpace == true)) SetNotice(T("DiskFull"));
        else if (log.Fallback) SetNotice(T("LogFallback"));
    }

    private IEnumerable<TransferRow> TransferRows(Drive drive)
    {
        var mount = mounts[drive.Id];
        foreach (var item in Items(mount.Queue, "queue"))
            yield return new TransferRow(DisplayName(drive), T(Flag(item, "uploading") ? "Uploading" : "Queued"),
                Value(item, "name"), Bytes(Number(item, "size")), "", "", "", Number(Number(item, "tries")));
        foreach (var item in Items(mount.Transfers, "transferring"))
        {
            var size = Number(item, "size");
            var bytes = Number(item, "bytes");
            var speed = Number(item, "speed");
            yield return new TransferRow(DisplayName(drive), T("Transferring"), Value(item, "name"), Bytes(size), Bytes(bytes),
                Number(item, "percentage") is long percent ? $"{percent}%" : "",
                speed is long rate ? Bytes(rate) + "/s" : "", "");
        }
    }

    private static IEnumerable<JsonElement> Items(JsonElement json, string key) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(key, out var array) &&
        array.ValueKind == JsonValueKind.Array ? array.EnumerateArray().ToArray() : [];
    private static string Value(JsonElement json, string key) => json.TryGetProperty(key, out var prop) ? prop.ToString() : "";
    private static bool Flag(JsonElement json, string key) => json.TryGetProperty(key, out var prop) && prop.ValueKind == JsonValueKind.True;
    private static long? Number(JsonElement json, string key) => json.ValueKind == JsonValueKind.Object &&
        json.TryGetProperty(key, out var prop) && prop.ValueKind == JsonValueKind.Number &&
        prop.TryGetDouble(out double number) && number >= 0 && number < long.MaxValue ? (long)number : null;
    private static string Number(long? value) => value?.ToString("N0") ?? T("Unavailable");
    private static string Bytes(long? value) => value switch
    {
        null => T("Unavailable"),
        >= 1073741824 => $"{value / 1073741824d:N2} GiB",
        >= 1048576 => $"{value / 1048576d:N1} MiB",
        >= 1024 => $"{value / 1024d:N1} KiB",
        _ => $"{value:N0} B"
    };

    private async Task ReloadAccounts()
    {
        var updated = await Rclone.Remotes();
        accounts.Clear();
        foreach (var pair in updated) accounts.Add(pair.Key, pair.Value);
    }

    private async Task Accounts()
    {
        if (await AccountWindow.Manage(this, accounts, AccountReferenced, AccountMounted))
            await ReloadAccounts();
    }

    private bool AccountReferenced(string account) => options.Drives.Any(d =>
        !d.Local && string.Equals(d.Account, account, StringComparison.OrdinalIgnoreCase));

    private bool AccountMounted(string account) => mounts.Values.Any(m => m.Alive &&
        string.Equals(m.ActiveAccount, account, StringComparison.OrdinalIgnoreCase));

    private async Task Reauthorize(Drive drive)
    {
        if (drive.Local || !accounts.ContainsKey(drive.Account)) throw new UserError("SelectAccount");
        if (AccountMounted(drive.Account)) throw new UserError("DisconnectForAccount");
        if (await AccountWindow.Manage(this, accounts, AccountReferenced, AccountMounted, drive.Account))
            await ReloadAccounts();
    }

    private async Task Edit(Drive? existing, bool duplicate)
    {
        var original = existing;
        var drive = existing ?? new Drive();
        var form = new Form(this, duplicate ? "Duplicate" : existing is null ? "Add" : "Edit");
        bool fixedCache = !duplicate && existing is not null &&
            (File.Exists(Mount.CacheBinding(existing)) || Directory.Exists(existing.Cache) ||
                Directory.Exists(existing.CacheForEncoding));
        var local = form.Check("LocalFolder", drive.Local);
        using var remoteConfig = drive.SharedSourceId is not null && !drive.Local && accounts.Count > 0
            ? await Rclone.ReadRemoteConfig() : null;
        var accountChoices = AccountProfile.Choices(accounts.Values.Where(profile => DriveTemplate.TargetsMatch(drive, profile,
            remoteConfig is not null && remoteConfig.RootElement.TryGetProperty(profile.Id, out var config) ? config : default)));
        var account = form.Choice("Account", accountChoices, accountChoices.FirstOrDefault(c => c.Profile.Id == drive.Account), !fixedCache);
        var folder = form.Text("RemoteFolder", drive.Folder, !fixedCache);
        local.IsEnabled = !fixedCache;
        form.Browse(async owner =>
        {
            if (local.IsChecked == true)
            {
                var dialog = new OpenFolderDialog();
                if (Directory.Exists(folder.Text)) dialog.InitialDirectory = folder.Text;
                if (dialog.ShowDialog(owner) == true) folder.Text = dialog.FolderName;
                return;
            }
            if (account.SelectedItem is not AccountChoice remote) throw new UserError("SelectAccount");
            var info = await Rclone.Configured(false, "lsjson", "--dirs-only", "--", remote.Profile.Id + ":" + folder.Text.Trim());
            using var listing = JsonDocument.Parse(await Rclone.Capture(info));
            var folders = listing.RootElement.EnumerateArray()
                .Select(item => item.GetProperty("Path").GetString())
                .OfType<string>().Order().ToArray();
            if (folders.Length == 0) throw new UserError("NoFolders");
            var picker = new Form(owner, "BrowseFolders");
            var choice = picker.Choice("RemoteFolder", folders, folders[0]);
            picker.Save(() => folder.Text = string.Join("/", new[] { folder.Text.TrimEnd('/'), (string)choice.SelectedItem }
                .Where(part => part.Length != 0)));
            picker.ShowDialog();
        }, !fixedCache);
        var occupied = options.Drives.Where(d => duplicate || d.Id != existing?.Id).Select(d => d.Letter).ToHashSet();
        var letters = Enumerable.Range('D', 23).Select(c => ((char)c).ToString())
            .Where(c => !occupied.Contains(c) && (!Mount.Occupied(c) || (!duplicate && c == existing?.Letter))).ToArray();
        var letter = form.Choice("DriveLetter", letters, duplicate || existing is null ? letters.FirstOrDefault() : drive.Letter);
        var label = form.Text("Label", drive.Label);
        var auto = form.Check("Auto", drive.Auto && !duplicate);
        var readOnly = form.Check("ReadOnly", drive.ReadOnly);
        var network = form.Check("Network", drive.Network);
        var enhancedEncoding = form.Check("EnhancedEncoding", drive.EncodingMode == OneDriveEncoding.Enhanced);
        void UpdateEncodingVisibility()
        {
            enhancedEncoding.Visibility = local.IsChecked != true &&
                account.SelectedItem is AccountChoice { Profile.Type: "onedrive" }
                ? Visibility.Visible : Visibility.Collapsed;
        }
        local.Checked += (_, _) => UpdateEncodingVisibility();
        local.Unchecked += (_, _) => UpdateEncodingVisibility();
        account.SelectionChanged += (_, _) => UpdateEncodingVisibility();
        UpdateEncodingVisibility();
        var cache = form.Text("CacheDirectory", drive.CacheRoot, !fixedCache);
        var mode = form.Choice("CacheMode", ["full", "writes", "minimal", "off"], drive.Mode, !fixedCache);
        var max = form.Text("MaxSize", drive.Max);
        var age = form.Text("CacheAge", drive.Age);
        var free = form.Text("MinFree", drive.Free);
        var dir = form.Text("DirectoryAge", drive.DirectoryAge);
        var delay = form.Text("WriteBack", drive.Delay);
        var ahead = form.Text("ReadAhead", drive.Ahead);
        var poll = form.Text("Poll", drive.Poll);
        var uploads = form.Text("UploadCount", drive.Uploads.ToString());
        var streams = form.Text("Streams", drive.Streams.ToString());
        var bw = form.Text("Bandwidth", drive.Bandwidth);
        form.SaveAsync(async () =>
        {
            bool isLocal = local.IsChecked == true;
            string name = label.Text.Trim();
            string path = folder.Text.Trim();
            if (letter.SelectedItem is not string selectedLetter || mode.SelectedItem is not string selectedMode ||
                !int.TryParse(uploads.Text, out int up) || up < 1 || !int.TryParse(streams.Text, out int down) || down < 0 ||
                !Path.IsPathFullyQualified(cache.Text) ||
                (name.Length > 32 || name.Any(c => char.IsControl(c) || "\\/:*?\"<>|".Contains(c))) ||
                (isLocal ? !Path.IsPathFullyQualified(path) || !Directory.Exists(path) : account.SelectedItem is not AccountChoice))
                throw new UserError("InvalidDrive");
            var updated = drive with
            {
                Id = duplicate ? Guid.NewGuid() : drive.Id,
                EncodingMode = enhancedEncoding.Visibility == Visibility.Visible && enhancedEncoding.IsChecked == true
                        ? OneDriveEncoding.Enhanced : OneDriveEncoding.Legacy,
                SharedSourceId = duplicate ? null : drive.SharedSourceId,
                Local = isLocal, Account = isLocal ? "" : ((AccountChoice)account.SelectedItem).Profile.Id,
                Folder = path, Letter = selectedLetter, Label = name, Auto = auto.IsChecked == true,
                ReadOnly = readOnly.IsChecked == true, Network = network.IsChecked == true,
                CacheRoot = Path.GetFullPath(cache.Text), Mode = selectedMode, Max = max.Text.Trim(),
                Age = age.Text.Trim(), Free = free.Text.Trim(), DirectoryAge = dir.Text.Trim(),
                Delay = delay.Text.Trim(), Ahead = ahead.Text.Trim(), Poll = poll.Text.Trim(),
                Uploads = up, Streams = down, Bandwidth = bw.Text.Trim()
            };
            bool switching = existing is not null && !duplicate && updated.EncodingMode != existing.EncodingMode;
            if (switching)
            {
                if (!Confirm("EncodingSwitchConfirm")) return;
                if (mounts.TryGetValue(drive.Id, out var active))
                {
                    await active.Disconnect(false);
                    mounts.Remove(drive.Id);
                }
                new Mount(existing!, log).VerifyCacheIdle();
                new Mount(updated, log).VerifyCacheIdle();
            }
            if (updated.EncodingMode == OneDriveEncoding.Enhanced && (switching || existing is null || duplicate))
                await new Mount(updated, log).VerifyEnhancedTarget();
            var list = options.Drives;
            int index = original is null || duplicate ? -1 : list.IndexOf(original);
            if (index < 0) list.Add(updated); else list[index] = updated;
            try { Data.Save(options); }
            catch { if (index < 0) list.Remove(updated); else list[index] = original!; throw; }
            errors.Remove(updated.Id);
            log.Write("INFO", updated.Id.ToString(), "Drive configuration saved.");
        });
        form.ShowDialog();
    }

    private async Task Delete(Drive drive)
    {
        if (!Confirm("DeleteDrive")) return;
        if (mounts.ContainsKey(drive.Id)) await Disconnect(drive);
        if (mounts.ContainsKey(drive.Id)) return;
        int index = options.Drives.IndexOf(drive);
        options.Drives.RemoveAt(index);
        try { Data.Save(options); }
        catch { options.Drives.Insert(index, drive); throw; }
        retryAt.Remove(drive.Id);
        log.Write("INFO", drive.Id.ToString(), "Drive registration removed; cache retained.");
    }

    private async Task Connect(Drive drive, bool retry = false)
    {
        retryAt.Remove(drive.Id);
        if (mounts.TryGetValue(drive.Id, out var existing))
        {
            if (existing.Alive) return;
            existing.DisposeExited();
            mounts.Remove(drive.Id);
        }
        errors.Remove(drive.Id);
        var mount = new Mount(drive, log, DisplayName(drive));
        mounts[drive.Id] = mount;
        SetNotice(T("Connecting") + " " + drive.MountPoint);
        try
        {
            if (!drive.Local && !accounts.ContainsKey(drive.Account)) throw new UserError("SelectAccount");
            await mount.Connect(options.LogLevel);
        }
        catch (Exception e)
        {
            if (!mount.Alive) mounts.Remove(drive.Id);
            string key = e is UserError error ? error.Message : "MountError";
            errors[drive.Id] = key;
            if (retry) retryAt[drive.Id] = DateTime.UtcNow.AddMinutes(1);
            SetNotice(drive.MountPoint + " " + T(key));
            log.Write("ERROR", drive.Id.ToString(), "Drive connection failed.");
            return;
        }
        SetNotice("");
        if (options.OpenAfter) await Explore(drive);
    }

    private async Task Disconnect(Drive drive)
    {
        retryAt.Remove(drive.Id);
        if (!mounts.TryGetValue(drive.Id, out var mount)) return;
        try { await mount.Disconnect(false); }
        catch (UserError e) when (e.Message == "Pending")
        {
            var answer = MessageBox.Show(this, T("Pending"), Title, MessageBoxButton.YesNoCancel, MessageBoxImage.Warning,
                MessageBoxResult.Cancel);
            if (answer == MessageBoxResult.Cancel) return;
            if (answer == MessageBoxResult.Yes)
            {
                SetNotice(T("Waiting"));
                for (int i = 0; i < 12; i++)
                {
                    await Task.Delay(5000);
                    if (await mount.ReadCache() is { Idle: true }) break;
                }
                await mount.Disconnect(false);
            }
            else await mount.Disconnect(true);
        }
        mounts.Remove(drive.Id);
        SetNotice("");
    }

    private async Task Reconnect(Drive drive)
    {
        await Disconnect(drive);
        if (!mounts.ContainsKey(drive.Id)) await Connect(drive);
    }

    private async Task ConnectAll()
    {
        foreach (var drive in options.Drives) await Connect(drive);
    }

    private async Task DisconnectAll()
    {
        foreach (var drive in options.Drives) await Disconnect(drive);
    }

    private Task Explore(Drive drive)
    {
        if (mounts.GetValueOrDefault(drive.Id)?.Mounted != true) throw new UserError("Disconnected");
        // Use the active session letter when connection settings have been edited.
        Open(mounts[drive.Id].ActiveLetter + @":\");
        return Task.CompletedTask;
    }

    private async Task RefreshFolders(Drive drive)
    {
        if (mounts.GetValueOrDefault(drive.Id) is not { Mounted: true } mount) throw new UserError("Disconnected");
        await mount.Call("vfs/refresh");
        SetNotice(T("Refreshed"));
    }

    private Task OpenCache()
    {
        if (caches.SelectedItem is not CacheRow row) throw new UserError("SelectDrive");
        if (!Directory.Exists(row.Path)) throw new UserError("Unavailable");
        Open(row.Path);
        return Task.CompletedTask;
    }

    private UIElement LogPanel()
    {
        var output = new TextBox { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(10), FontFamily = new FontFamily("Consolas") };
        var filter = new TextBox { Width = 155, Margin = new Thickness(4) };
        var level = new ComboBox { Margin = new Thickness(4), MinWidth = 90,
            ItemsSource = new[] { T("All"), "ERROR", "WARN", "INFO", "DEBUG" }, SelectedIndex = 0 };
        var drive = new ComboBox { Margin = new Thickness(4), MinWidth = 120,
            ItemsSource = new[] { T("All") }.Concat(options.Drives.Select(d => d.MountPoint + " " + DisplayName(d))), SelectedIndex = 0 };
        void Read()
        {
            output.Text = string.Join(Environment.NewLine, log.Recent().Where(line =>
                line.Contains(filter.Text, StringComparison.CurrentCultureIgnoreCase) &&
                (level.SelectedIndex < 1 || line.Contains("\t" + level.SelectedItem + "\t", StringComparison.Ordinal)) &&
                (drive.SelectedIndex < 1 || drive.SelectedIndex > options.Drives.Count ||
                    line.Contains("\t" + options.Drives[drive.SelectedIndex - 1].Id + "\t", StringComparison.Ordinal))));
            output.ScrollToEnd();
        }
        var panel = WithToolbar(output, new TextBlock { Text = T("Keyword"), VerticalAlignment = VerticalAlignment.Center },
            filter, level, drive, Button("LoadLogs", () => { Read(); return Task.CompletedTask; }),
            Button("OpenLog", () => { Open(log.FilePath); return Task.CompletedTask; }),
            Button("OpenFolder", () => { Directory.CreateDirectory(log.Folder); Open(log.Folder); return Task.CompletedTask; }),
            Button("ClearLog", () => { if (Confirm("ClearLogConfirm")) { log.Clear(); Read(); } return Task.CompletedTask; }));
        return panel;
    }

    private UIElement SettingsPanel()
    {
        var fields = new Fields();
        var templateButtons = new WrapPanel();
        templateButtons.Children.Add(Button("TemplateExport", ExportTemplate));
        templateButtons.Children.Add(Button("TemplateImport", ImportTemplate));
        fields.Panel.Children.Add(templateButtons);
        string[] names = Texts.LanguageNames;
        var language = fields.Choice("Language", names, names[Math.Max(0, Array.IndexOf(Texts.Languages, options.Language))]);
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        var startup = fields.Check("Startup", key?.GetValue("MonjaDriveMapper") is string);
        var mini = fields.Check("Minimize", options.Minimize);
        var close = fields.Check("ToTray", options.ToTray);
        var open = fields.Check("OpenAfter", options.OpenAfter);
        var retry = fields.Check("AutoRetry", options.Retry);
        var logging = fields.Check("LogEnabled", options.LogEnabled);
        var folder = fields.Text("LogFolder", options.LogFolder);
        var name = fields.Text("LogName", options.LogName);
        var days = fields.Text("LogDays", options.LogDays.ToString());
        var size = fields.Text("LogSize", options.LogMB.ToString());
        var level = fields.Choice("LogLevel", ["ERROR", "WARN", "INFO", "DEBUG"], options.LogLevel);
        fields.Panel.Children.Add(Button("Save", () =>
        {
            if (!Path.IsPathFullyQualified(folder.Text) || string.IsNullOrWhiteSpace(name.Text) ||
                name.Text is "." or ".." || name.Text.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                !int.TryParse(days.Text, out int nDays) || nDays is < 0 or > 100000 ||
                !int.TryParse(size.Text, out int nSize) || nSize < 0)
                throw new UserError("InvalidSettings");
            var updated = options with
            {
                Language = Texts.Languages[language.SelectedIndex], Minimize = mini.IsChecked == true,
                ToTray = close.IsChecked == true, OpenAfter = open.IsChecked == true, Retry = retry.IsChecked == true,
                LogEnabled = logging.IsChecked == true, LogFolder = Path.GetFullPath(folder.Text),
                LogName = name.Text.Trim(), LogDays = nDays, LogMB = nSize, LogLevel = (string)level.SelectedItem
            };
            Data.Save(updated);
            options.Language = updated.Language;
            options.Minimize = updated.Minimize;
            options.ToTray = updated.ToTray;
            options.OpenAfter = updated.OpenAfter;
            options.Retry = updated.Retry;
            options.LogEnabled = updated.LogEnabled;
            options.LogFolder = updated.LogFolder;
            options.LogName = updated.LogName;
            options.LogDays = updated.LogDays;
            options.LogMB = updated.LogMB;
            options.LogLevel = updated.LogLevel;
            Texts.Set(options.Language);
            log.Reset();
            log.Write("INFO", "-", "Application configuration saved.");
            Program.SetAutostart(startup.IsChecked == true);
            Build();
            SetNotice(T("Saved"));
            return Task.CompletedTask;
        }));
        return new ScrollViewer { Content = fields.Panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private async Task ExportTemplate()
    {
        var dialog = new SaveFileDialog { Filter = "JSON (*.json)|*.json", DefaultExt = ".json", FileName = "company-default.json" };
        if (dialog.ShowDialog(this) != true) return;
        var path = Path.GetFullPath(dialog.FileName);
        if (path.StartsWith(Path.TrimEndingDirectorySeparator(Data.Root) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase)) throw new UserError("TemplateInvalid");
        using var config = accounts.Count == 0 ? null : await Rclone.ReadRemoteConfig();
        var entries = options.Drives.Select(drive => SharedDrive.From(drive, accounts.GetValueOrDefault(drive.Account),
            config is not null && config.RootElement.TryGetProperty(drive.Account, out var remote) ? remote : default)).ToArray();
        Data.Write(path, DriveTemplate.Export(entries, config?.RootElement ?? default));
    }

    private async Task ImportTemplate()
    {
        var dialog = new OpenFileDialog { Filter = "JSON (*.json)|*.json" };
        if (dialog.ShowDialog(this) != true) return;
        var template = DriveTemplate.Read(dialog.FileName);
        var existing = options.Drives;
        var seen = new HashSet<Guid>();
        var plannedLetters = new HashSet<string>();
        using var config = accounts.Count == 0 ? null : await Rclone.ReadRemoteConfig();
        var rows = template.Drives.Select(entry =>
        {
            if (entry is null || !entry.Valid() || !seen.Add(entry.SourceId))
                return new TemplateRow(null, T("TemplateInvalid"), "");
            var previous = DriveTemplate.FindExisting(existing, entry.SourceId);
            var prior = previous is null ? null : SharedDrive.From(previous, accounts.GetValueOrDefault(previous.Account),
                config is not null && config.RootElement.TryGetProperty(previous.Account, out var remote) ? remote : default);
            string status = previous is not null
                ? prior == entry ? "TemplateSame" : "TemplateChanged"
                : existing.Any(d => d.Letter == entry.Letter) || Mount.Occupied(entry.Letter) ? "TemplateConflict"
                : entry.Local && !Directory.Exists(entry.Folder) ? "TemplateMissing"
                : plannedLetters.Add(entry.Letter) ? "TemplateNew" : "TemplateConflict";
            return new TemplateRow(entry, T(status), prior is null ? "" : JsonSerializer.Serialize(prior))
                { Apply = status == "TemplateNew", Selectable = status == "TemplateNew" };
        }).ToArray();
        var grid = Grid(("Status", "Status"), ("Service", "Service"), ("DriveLetter", "Letter"),
            ("Label", "Label"), ("RemoteFolder", "Destination"), ("Cache", "Cache"), ("Transfers", "Transfer"),
            ("Account", "Authentication"), ("TemplatePrevious", "Previous"));
        grid.IsReadOnly = false;
        foreach (var column in grid.Columns) column.IsReadOnly = true;
        var check = new FrameworkElementFactory(typeof(CheckBox));
        check.SetBinding(CheckBox.IsCheckedProperty, new Binding(nameof(TemplateRow.Apply)) { Mode = BindingMode.TwoWay });
        check.SetBinding(IsEnabledProperty, new Binding(nameof(TemplateRow.Selectable)));
        grid.Columns.Insert(0, new DataGridTemplateColumn { Header = T("Save"), CellTemplate = new DataTemplate { VisualTree = check } });
        grid.ItemsSource = rows;
        var preview = new Window { Owner = this, Title = T("TemplateImport"), Width = 1200, Height = 550,
            WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var panel = new DockPanel();
        var summary = new TextBlock { Text = string.Format(T("TemplateCount"), rows.Length, rows.Count(r => r.Selectable)), Margin = new Thickness(12) };
        DockPanel.SetDock(summary, Dock.Top);
        panel.Children.Add(summary);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        var apply = Form.MakeButton("Save");
        apply.Click += (_, _) => preview.DialogResult = true;
        var cancel = Form.MakeButton("Cancel");
        cancel.IsCancel = true;
        buttons.Children.Add(apply);
        buttons.Children.Add(cancel);
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(buttons);
        panel.Children.Add(grid);
        preview.Content = panel;
        if (preview.ShowDialog() != true) return;
        var letters = existing.Select(d => d.Letter).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var additions = rows.Where(r => r.Apply && r.Selectable).Select(r => r.Entry!)
            .Where(entry => !Mount.Occupied(entry.Letter) && letters.Add(entry.Letter)).Select(entry => entry.ToDrive()).ToArray();
        if (additions.Length > 0)
        {
            Data.SaveBackup(options);
            Data.Save(options with { Drives = [.. existing, .. additions] });
            existing.AddRange(additions);
        }
        SetNotice(string.Format(T("TemplateImported"), additions.Length));
    }

    private sealed record TemplateRow(SharedDrive? Entry, string Status, string Previous)
    {
        public bool Apply { get; set; }
        public bool Selectable { get; init; }
        public string Service => T(Entry?.Service ?? "");
        public string Letter => Entry?.Letter ?? "";
        public string Label => Entry?.Label ?? "";
        public string Destination => Entry is null ? "" : string.Join(" · ",
            new[] { Entry.SiteUrl, Entry.LibraryId, Entry.SharedDriveId, Entry.Folder }.Where(s => s.Length > 0));
        public string Cache => Entry is null ? "" : $"{Entry.Mode} / {Entry.Max} / {Entry.Age} / {Entry.DirectoryAge}";
        public string Transfer => Entry is null ? "" : $"{Entry.Uploads} / {Entry.Streams} / {Entry.Delay} / {Entry.Bandwidth}";
        public string Authentication => Entry is { Local: false } ? T("TemplateAuth") : "";
    }

    private UIElement AboutPanel()
    {
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = Title + " " + typeof(MainWindow).Assembly.GetName().Version, FontSize = 24 });
        panel.Children.Add(new TextBlock { Text = "Monja Drive Mapper - First Success G.K.", Margin = new Thickness(0, 8, 0, 0) });
        panel.Children.Add(new TextBlock { Text = "Monja Drive Mapper ソースレポジトリ", Margin = new Thickness(0, 8, 0, 0) });
        panel.Children.Add(new TextBlock
        {
            Inlines = { new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run("https://github.com/firstsuccess/drive-map"))
            {
                NavigateUri = new Uri("https://github.com/firstsuccess/drive-map")
            } }
        });
        panel.AddHandler(System.Windows.Documents.Hyperlink.RequestNavigateEvent,
            new System.Windows.Navigation.RequestNavigateEventHandler((_, e) => { Open(e.Uri.AbsoluteUri); e.Handled = true; }));
        panel.Children.Add(new TextBlock { Text = version.Length > 0 ? version : "rclone · " + T("Unavailable"), Margin = new Thickness(0, 10, 0, 0) });
        panel.Children.Add(new TextBlock { Text = "WinFsp · " + (Rclone.WinFsp() ?? T("Unavailable")) });
        panel.Children.Add(new TextBlock { Text = "WinFsp - Windows File System Proxy, Copyright (C) Bill Zissimopoulos" });
        panel.Children.Add(Button("WinFspRepository", () => { Open("https://github.com/winfsp/winfsp"); return Task.CompletedTask; }));
        panel.Children.Add(new TextBlock { Text = "MIT", Margin = new Thickness(0, 10, 0, 10) });
        panel.Children.Add(Button("DownloadRclone", () => { Open("https://rclone.org/downloads/"); return Task.CompletedTask; }));
        panel.Children.Add(Button("DownloadWinFsp", () => { Open("https://winfsp.dev/rel/"); return Task.CompletedTask; }));
        panel.Children.Add(new TextBlock { Text = T("LegalTitle"), FontSize = 18,
            Margin = new Thickness(0, 16, 0, 8), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock { Text = T("LegalText").Replace("\\n", "\n"), TextWrapping = TextWrapping.Wrap });
        return new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    private static void Open(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
    private bool Confirm(string key, MessageBoxImage icon = MessageBoxImage.Warning) =>
        MessageBox.Show(this, T(key), Title, MessageBoxButton.OKCancel, icon, MessageBoxResult.Cancel) == MessageBoxResult.OK;

    internal void ShowWindow()
    {
        if (exiting) return;
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(this);
        var dialog = Application.Current.Windows.OfType<Window>().LastOrDefault(w => w.IsVisible && w.Owner is not null);
        (dialog ?? this).Activate();
    }

    private void ClosingWindow(object? sender, CancelEventArgs args)
    {
        if (exiting) return;
        args.Cancel = true;
        if (options.ToTray) Hide();
        else Dispatcher.BeginInvoke(() => _ = Run(Exit));
    }

    private async Task Exit()
    {
        if (!IsVisible) ShowWindow();
        await DisconnectAll();
        if (mounts.Count != 0) return;
        log.Write("INFO", "-", "Application exited.");
        exiting = true;
        Close();
    }

    private sealed record DriveRow(Drive Drive, string Letter, string Name, string Service, string Account, string Status,
        string Queued, string Cache, string Auto, string Used, string Free, Brush Color);
    private sealed record CacheRow(Drive Drive, string Name, string Path, string Bytes, string Limit,
        string Queued, string Uploading, string Errors, string Space);
    private sealed record TransferRow(string Drive, string State, string Name, string Size, string Bytes,
        string Percent, string Speed, string Tries);
}
