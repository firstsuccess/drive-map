using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Monja;

if (args is ["--verify-encoding-readonly", string profilePath])
{
    Data.Root = profilePath;
    foreach (var profile in (await Rclone.Remotes()).Values.Where(profile => profile.Type == "onedrive"))
    {
        var drive = new Drive { Account = profile.Id, ReadOnly = true, EncodingMode = OneDriveEncoding.Enhanced };
        var verificationLog = new AppLog(new Options { LogEnabled = false });
        await new Mount(drive, verificationLog).VerifyEnhancedTarget();
        Console.WriteLine($"PASS {profile.Service} root");
        using var children = JsonDocument.Parse(await Rclone.Capture(await Rclone.Configured(false,
            "lsjson", "--dirs-only", "--onedrive-encoding", OneDriveEncoding.EnhancedOptions, "--", drive.Remote)));
        var sample = children.RootElement.EnumerateArray().Select(item => item.GetProperty("Name").GetString()!)
            .FirstOrDefault(name => name.StartsWith('＊')) ??
            children.RootElement.EnumerateArray().Select(item => item.GetProperty("Name").GetString()!)
                .FirstOrDefault(name => name.Any(c => c > 127));
        if (sample is not null)
        {
            await new Mount(drive with { Folder = sample }, verificationLog).VerifyEnhancedTarget();
            Console.WriteLine($"PASS {profile.Service} Unicode subfolder");
        }
    }
    return;
}

if (args is ["--encoding"])
{
    var legacy = JsonSerializer.Deserialize<Drive>("{}")!;
    Require(legacy.EncodingMode == OneDriveEncoding.Legacy, "Missing drive mode defaults to Legacy");
    Require(legacy.CacheForEncoding == legacy.Cache, "Legacy cache path");
    var enhanced = legacy with { EncodingMode = OneDriveEncoding.Enhanced, SharedBackend = "onedrive" };
    var saved = JsonSerializer.Deserialize<Drive>(JsonSerializer.Serialize(enhanced))!;
    Require(saved.EncodingMode == OneDriveEncoding.Enhanced, "Saved drive retains Enhanced");
    Require(saved.CacheForEncoding != legacy.Cache && saved.Cache == legacy.Cache, "Separate future cache without changing active cache");
    var template = SharedDrive.From(enhanced, null, default);
    var imported = JsonSerializer.Deserialize<SharedDrive>(JsonSerializer.Serialize(template))!.ToDrive();
    Require(imported.EncodingMode == OneDriveEncoding.Enhanced, "Template retains Enhanced");
    Require(JsonSerializer.Deserialize<SharedDrive>("{}")!.ToDrive().EncodingMode == OneDriveEncoding.Legacy,
        "Older template defaults to Legacy");
    Mount.EncodingEntry[] before = [new("*AI", "folder-id", true), new("data.txt", "file-id", false)];
    Require(Mount.EncodingListingsMatch(before, [new("＊AI", "folder-id", true), before[1]]),
        "Fullwidth spelling can change while the existing IDs stay the same");
    Require(!Mount.EncodingListingsMatch(before, [new("＊AI", "other-id", true), before[1]]),
        "An item resolving to another ID blocks Enhanced");
    Require(!Mount.EncodingListingsMatch(before, [new("DATA.TXT", "folder-id", true), before[1]]),
        "A case-insensitive name collision blocks Enhanced");
    Console.WriteLine("PASS encoding settings and cache compatibility");
    return;
}

if (args is ["--languages"])
{
    Require(Texts.Languages.Length == 15 && Texts.LanguageNames.Length == 15, "Language catalog");
    foreach (string language in Texts.Languages)
    {
        Texts.Set(language);
        foreach (string line in File.ReadAllLines(Path.Combine("src", "Languages", "en.txt")))
        {
            string[] entry = line.Split('=', 2);
            if (entry.Length != 2) continue;
            string text = Texts.Get(entry[0]);
            Require(!string.IsNullOrWhiteSpace(text), language + " missing " + entry[0]);
            string[] expected = System.Text.RegularExpressions.Regex.Matches(entry[1], @"\{\d+\}")
                .Select(match => match.Value).Order().ToArray();
            string[] actual = System.Text.RegularExpressions.Regex.Matches(text, @"\{\d+\}")
                .Select(match => match.Value).Order().ToArray();
            Require(expected.SequenceEqual(actual), language + " placeholders " + entry[0]);
        }
    }
    foreach (var sample in new[] { ("zh-HK", "zh-TW"), ("zh-CN", "zh-CN"), ("pt-PT", "pt-BR"),
                 ("fr-CA", "fr"), ("ko-KR", "ko"), ("ar-SA", "en") })
        Require(Texts.ForCulture(System.Globalization.CultureInfo.GetCultureInfo(sample.Item1)) == sample.Item2,
            "Culture selection " + sample.Item1);
    var languageReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var thread = new Thread(() =>
    {
        try
        {
            Data.Root = Path.Combine(Path.GetTempPath(), "Monja-languages-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Data.Root);
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var window = new MainWindow();
            window.ContentRendered += (_, _) =>
            {
                try
                {
                    var build = typeof(MainWindow).GetMethod("Build",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                    var settings = typeof(MainWindow).GetMethod("SettingsPanel",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                    foreach (string language in Texts.Languages)
                    {
                        Texts.Set(language);
                        build.Invoke(window, null);
                        var panel = (UIElement)settings.Invoke(window, null)!;
                        panel.Measure(new Size(740, 10000));
                        Require(window.Title == Texts.Get("Product"), language + " window title");
                    }
                    languageReady.TrySetResult();
                }
                catch (Exception error) { languageReady.TrySetException(error); }
                finally { app.Shutdown(); }
            };
            app.Run(window);
        }
        catch (Exception error) { languageReady.TrySetException(error); }
    });
    thread.SetApartmentState(ApartmentState.STA);
    thread.IsBackground = true;
    thread.Start();
    await languageReady.Task.WaitAsync(TimeSpan.FromSeconds(30));
    Console.WriteLine("PASS 15 languages, placeholder matching, culture detection and WPF layout construction");
    return;
}

if (args is ["--templates"])
{
    using var templateConfig = JsonDocument.Parse("""
        {"remote":{"site_url":"https://example.sharepoint.com/sites/team","drive_id":"library-123",
        "token":"{\"access_token\":\"SENTINEL_ACCESS\",\"refresh_token\":\"SENTINEL_REFRESH\"}",
        "password":"SENTINEL_PASSWORD","api_key":"SENTINEL_API","client_secret":"SENTINEL_CLIENT",
        "private_key":"SENTINEL_PRIVATE","cookie":"SENTINEL_COOKIE","auth_code":"SENTINEL_CODE"}}
        """);
    var drive = new Drive { Account = "remote", Letter = "P", Label = "経理财务", Folder = "資料/项目", Uploads = 9 };
    var account = new AccountProfile("remote", "onedrive", "PERSONAL_LOGIN", "SharePoint Online");
    var entry = SharedDrive.From(drive, account, templateConfig.RootElement.GetProperty("remote"));
    var bytes = DriveTemplate.Export([entry, entry with { SourceId = Guid.NewGuid(), Letter = "Q" }], templateConfig.RootElement);
    string json = System.Text.Encoding.UTF8.GetString(bytes);
    Require(!json.Contains("SENTINEL") && !json.Contains("PERSONAL_LOGIN"), "Export leaked authentication or login data");
    Require(json.Contains("example.sharepoint.com") && json.Contains("library-123"), "SharePoint target missing");
    string path = Path.Combine(Path.GetTempPath(), $"monja-template-{Guid.NewGuid():N}.json");
    try
    {
        File.WriteAllBytes(path, bytes);
        var read = DriveTemplate.Read(path);
        Require(read.Drives.Length == 2 && read.Drives[0] == entry, "Multi-drive Unicode round trip");
        var imported = read.Drives[0].ToDrive();
        Require(imported.Id != drive.Id && imported.SharedSourceId == drive.Id && imported.Account == "" &&
            imported.Uploads == 9 && imported.CacheRoot == Path.Combine(Data.Root, "cache"), "Safe imported drive identity and settings");
        Require(DriveTemplate.FindExisting([imported], read.Drives[0].SourceId) == imported,
            "Repeat import should match the existing local drive");
    }
    finally { File.Delete(path); }
    try
    {
        DriveTemplate.Export([entry with { Folder = "files/SENTINEL_ACCESS" }], templateConfig.RootElement);
        throw new Exception("A known token embedded in a permitted field was exported");
    }
    catch (UserError error) when (error.Message == "TemplateInvalid") { }
    Console.WriteLine("PASS template export secret exclusion, contaminated field rejection and safe multi-drive round trip");
    return;
}

if (args is ["--initial-config-password"])
{
    Monja.Program.Main(args);
    return;
}
if (args is ["--activate-instance", string activationProfile])
{
    Data.Root = activationProfile;
    Monja.Program.Main([]);
    return;
}

Data.Root = Path.Combine(Path.GetTempPath(), "Monja-test-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(Data.Root);
Console.WriteLine($"Test data: {Data.Root}");
var original = new Options { LogFolder = Path.Combine(Data.Root, "logs"), LogMB = 1, LogDays = 1 };
var log = new AppLog(original);
var originalDrive = new Drive { Label = "日本語 简体 空白" };
original.Drives.Add(originalDrive);
Data.Save(original);
Require(Data.Load().Drives.Single() == originalDrive, "Settings round trip");
foreach (string lang in Texts.Languages)
{
    Texts.Set(lang);
    Require(Texts.Get("Pending").Length > 40, "Missing localization");
}
Texts.Set("en");

Directory.CreateDirectory(log.Folder);
File.WriteAllText(log.FilePath, "expired fixture");
File.SetLastWriteTimeUtc(log.FilePath, DateTime.UtcNow.AddDays(-2));
log.Write("INFO", "-", "日本語 简体");
Require(log.Recent().Single().Contains("日本語 简体"), "UTF-8 log or expiration failed");
for (int i = 0; i < 400; i++) log.Write("INFO", "-", new string('x', 3000));
Require(Directory.GetFiles(log.Folder).Sum(path => new FileInfo(path).Length) <= 1024 * 1024, "Log rotation limit");
original.LogFolder = log.FilePath;
log.Write("WARN", "-", "Fallback test");
Require(log.Fallback && log.Recent().Single().Contains("Fallback test"), "Unwritable log fallback");
Console.WriteLine("PASS settings, localization, log expiry, rotation and fallback");

Require(File.Exists(Rclone.Exe), "Copy rclone into the test executable's rclone directory.");
Console.WriteLine((await Rclone.Version()).Split('\n')[0]);
await Rclone.Remotes();
string config = Path.Combine(Data.Root, "rclone.conf");
Require(File.ReadAllText(config).Contains("RCLONE_ENCRYPT_V0:"), "Config encryption missing");
await Rclone.Capture(await Rclone.Configured(false, "config", "create", "fixture", "local", "--non-interactive"));
Require((await Rclone.Remotes())["fixture"] is { Type: "local", Login: "fixture" }, "Legacy account cannot round-trip");
string local = Path.Combine(Data.Root, "storage");
Directory.CreateDirectory(local);
string file = "資料 例子.txt";
File.WriteAllText(Path.Combine(local, file), "test");
string listed = await Rclone.Capture(await Rclone.Configured(false, "lsjson", local));
Require(JsonDocument.Parse(listed).RootElement[0].GetProperty("Name").GetString() == file, "Unicode listing");
Console.WriteLine("PASS DPAPI, rclone encryption and Unicode listing");

var baseline = File.ReadAllBytes(config);
using (var staged = await AccountSession.Start(default))
{
    var providers = await staged.Call("config/providers", null, default);
    Require(providers["providers"]!.AsArray().Any(p => p?["Name"]?.ToString() == "onedrive"), "OneDrive provider metadata");
    foreach (string backend in new[] { "onedrive", "drive", "box", "dropbox" })
    {
        string account = backend + "@example.invalid";
        Require(Rclone.ValidName(account), "Email-style account name");
        var question = await staged.Step(account, backend, [], null, null, default);
        Require(!string.IsNullOrEmpty(question["State"]?.ToString()) && question["Option"] is not null,
            backend + " OAuth question");
        string state = question["State"]!.ToString();
        if (state.Contains("oauth-islocal", StringComparison.Ordinal))
        {
            var nextQuestion = await staged.Step(account, null, [], state, "false", default);
            Require(nextQuestion["Option"] is not null && !string.IsNullOrEmpty(nextQuestion["State"]?.ToString()),
                backend + " OAuth follow-up question");
        }
    }
}
using (var staged = await AccountSession.Start(default))
{
    const string clientId = "00000000-0000-4000-8000-000000000001";
    var question = await staged.Step("directlogin", "onedrive", new() { ["client_id"] = clientId }, null, null, default);
    using var cancelLogin = new CancellationTokenSource(TimeSpan.FromSeconds(10));
    Uri? login = null;
    try
    {
        await staged.Authorize("directlogin", question["State"]!.ToString(), address =>
        {
            login = address;
            cancelLogin.Cancel();
        }, cancelLogin.Token);
    }
    catch (OperationCanceledException) when (login is not null) { }
    Require(login is { Scheme: "https", Host: "login.microsoftonline.com" }, "Direct Microsoft sign-in URL");
    Require(login!.Query.Contains("client_id=" + clientId, StringComparison.Ordinal), "Registered OAuth client ID was not used");
}
Require(File.ReadAllBytes(config).SequenceEqual(baseline), "Cancel changed live config");
using (var staged = await AccountSession.Start(default))
{
    var result = await staged.Step("savedfixture", "local", [], null, null, default);
    Require(string.IsNullOrEmpty(result["State"]?.ToString()), "Local config has unexpected extra question");
    staged.Commit();
}
Require((await Rclone.Remotes())["savedfixture"].Type == "local", "Committed config could not reload");
const string sharedLogin = "work+shared@example.invalid";
await Rclone.Capture(await Rclone.Configured(false, "config", "create", "work@example.invalid", "local", "--non-interactive"));
var separateAccounts = new[]
{
    AccountProfile.Create("onedrive", sharedLogin, "OneDriveBusiness"),
    AccountProfile.Create("onedrive", sharedLogin, "Microsoft Teams"),
    AccountProfile.Create("drive", sharedLogin, "Google Drive"),
    AccountProfile.Create("drive", sharedLogin, "Google Drive")
};
using (var staged = await AccountSession.Start(default))
{
    foreach (var account in separateAccounts)
        await staged.Step(account.Id, account.Type, new()
        {
            [AccountProfile.LoginKey] = account.Login,
            [AccountProfile.ServiceKey] = account.Service
        }, null, null, default);
    staged.Commit();
}
var reloadedAccounts = await Rclone.Remotes();
Require(separateAccounts.All(account => reloadedAccounts[account.Id] == account), "Same login accounts must persist independently");
Require(AccountProfile.Choices(separateAccounts).Select(choice => choice.Label).Distinct().Count() == separateAccounts.Length,
    "Same login connections must be distinguishable in the picker");
Console.WriteLine("PASS legacy account and separate same-login profiles for OneDrive, Teams and Google Drive");
using (var staged = await AccountSession.Start(default))
{
    await staged.Step("conflictingfixture", "local", [], null, null, default);
    await Rclone.Capture(await Rclone.Configured(false, "config", "create", "concurrentfixture", "local", "--non-interactive"));
    try
    {
        staged.Commit();
        throw new Exception("A concurrent config change was overwritten");
    }
    catch (UserError e) when (e.Message == "AccountConfigChanged") { }
}
var afterConflict = await Rclone.Remotes();
Require(afterConflict.ContainsKey("concurrentfixture") && !afterConflict.ContainsKey("conflictingfixture"),
    "Concurrent config change should be preserved");
Console.WriteLine("PASS OneDrive, Google Drive, Box and Dropbox questions, cancellation isolation and encrypted commit");
Console.WriteLine("PASS direct Microsoft sign-in URL with the configured OAuth client ID");

var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var ui = new Thread(() =>
{
    try
    {
        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var window = new MainWindow();
        using var activation = Monja.Program.OpenActivationEvent();
        using var instance = Monja.Program.OpenInstanceLock();
        Require(instance is not null, "Test instance lock");
        var listener = Monja.Program.WatchActivation(activation, window);
        window.ContentRendered += async (_, _) =>
        {
            var phase = 0;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            timer.Tick += (_, _) =>
            {
                var wizard = application.Windows.OfType<AccountWindow>().FirstOrDefault();
                if (wizard is null) return;
                var controls = VisualDescendants(wizard).ToArray();
                Button? Find(string key) => controls.OfType<Button>().FirstOrDefault(b => Equals(b.Content, Texts.Get(key)));
                void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (phase == 0 && Find("AddAccount") is Button add)
                {
                    phase++;
                    Click(add);
                }
                else if (phase == 1 && Find("Next") is Button next)
                {
                    var provider = controls.OfType<ComboBox>().FirstOrDefault(c =>
                        c.Items.Cast<object>().Any(i => i.ToString() == "Microsoft Teams"));
                    var input = controls.OfType<TextBox>().FirstOrDefault(t => t.IsVisible);
                    if (provider is null || input is null) return;
                    provider.SelectedItem = provider.Items.Cast<object>().Single(i => i.ToString() == "Microsoft Teams");
                    input.Text = "work@example.invalid";
                    phase++;
                    Click(next);
                }
                else if (phase == 2 && Find("AuthorizeBrowser") is not null)
                {
                    phase++;
                    wizard.Close();
                }
            };
            timer.Start();
            try
            {
                await AccountWindow.Manage(window, reloadedAccounts, _ => false, _ => false);
                Require(phase == 3, "Teams wizard failed to accept a login already used by a legacy connection");
                window.Close();
                Require(!window.IsVisible, "Close button should hide the window to the notification area");
                await Relaunch(window);
                window.WindowState = WindowState.Minimized;
                await Relaunch(window);
            }
            catch (Exception e) { ready.TrySetException(e); }
            finally { timer.Stop(); application.Shutdown(); }
        };
        application.Run(window);
        listener.Unregister(null);
        ready.TrySetResult();
    }
    catch (Exception e) { ready.TrySetException(e); }
});
ui.SetApartmentState(ApartmentState.STA);
ui.IsBackground = true;
ui.Start();
await ready.Task.WaitAsync(TimeSpan.FromSeconds(20));
Console.WriteLine("PASS WPF startup and Teams browser authorization with an already-used login");
Console.WriteLine("PASS close-to-taskbar, minimize and cross-process shortcut restoration");
if (args is ["--ui-only"]) return;

Require(Mount.Occupied(Path.GetPathRoot(Environment.SystemDirectory)![..1]), "Existing drive conflict");
Require(!new CacheState(1, 0, 0, 0, false).Idle &&
        !new CacheState(0, 1, 0, 0, false).Idle &&
        !new CacheState(0, 0, 1, 0, false).Idle, "Pending upload safety predicate");

if (Rclone.WinFsp() is null)
{
    Console.WriteLine("SKIP live mount tests: WinFsp is missing.");
    return;
}

var letters = Enumerable.Range('D', 23).Select(c => ((char)c).ToString()).Where(c => !Mount.Occupied(c)).Take(10).ToArray();
Require(letters.Length == 10, "10 letters required for mount smoke test");
var profiles = letters.Select((letter, index) => new Drive
{
    Local = true, Folder = Path.Combine(Data.Root, "remote-" + index), Letter = letter,
    Label = "資料 例子 " + index, Free = "0", Delay = "30s", ReadOnly = index == 9, Network = index == 8
}).ToArray();
var sessions = new List<Mount>();
try
{
    foreach (var profile in profiles)
    {
        Directory.CreateDirectory(profile.Folder);
        File.WriteAllText(Path.Combine(profile.Folder, file), "seed");
        var mount = new Mount(profile, log);
        sessions.Add(mount);
        await mount.Connect("INFO");
        Require(File.ReadAllText(Path.Combine(profile.MountPoint + "\\", file)) == "seed", "Mapped read failed");
        var mountedDrive = new DriveInfo(profile.MountPoint);
        if (profile.Network)
            Require(mountedDrive.DriveType == DriveType.Network, "Network drive mode");
        else
            Require(mountedDrive.VolumeLabel == profile.Label, "Unicode volume label");
        Require(await mount.ReadCache() is not null, "RC cache stats unavailable");
    }
    Require(sessions.All(mount => mount.Mounted), "10 concurrent drives");
    using (var staged = await AccountSession.Start(default))
    {
        await staged.Step("addedwhilemounted", "local", [], null, null, default);
        staged.Commit();
    }
    Require((await Rclone.Remotes())["addedwhilemounted"].Type == "local", "Account added with active mounts");
    Require(sessions.All(mount => mount.Mounted) &&
        File.ReadAllText(Path.Combine(profiles[0].MountPoint + "\\", file)) == "seed",
        "Mounted drives must remain available after account addition");
    try
    {
        await File.WriteAllTextAsync(Path.Combine(profiles[9].MountPoint + "\\", "read-only.txt"), "write");
        throw new Exception("Read-only drive accepted a write");
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }

    var first = profiles[0];
    var firstMount = sessions[0];
    string queuedName = "未送信 测试.txt";
    string queued = Path.Combine(first.MountPoint + "\\", queuedName);
    await File.WriteAllTextAsync(queued, "pending upload");
    CacheState? pending = null;
    for (int i = 0; i < 20; i++)
    {
        pending = await firstMount.ReadCache();
        if (pending is { Queued: > 0 }) break;
        await Task.Delay(250);
    }
    Require(pending is { Queued: > 0 }, "Pending upload missing from VFS stats");
    try
    {
        await firstMount.Disconnect(false);
        throw new Exception("Normal disconnect accepted a pending write");
    }
    catch (UserError e) when (e.Message == "Pending") { }
    var owner = JsonDocument.Parse(File.ReadAllText(Path.Combine(first.Cache, "owner.json"))).RootElement;
    using (var child = Process.GetProcessById(owner.GetProperty("Pid").GetInt32()))
    {
        child.Kill();
        await child.WaitForExitAsync();
    }
    await Task.Delay(2000);
    var recovered = new Mount(first with { Delay = "1s" }, log);
    sessions.Add(recovered);
    await recovered.Connect("INFO");
    string destination = Path.Combine(first.Folder, queuedName);
    for (int i = 0; i < 20 && !File.Exists(destination); i++) await Task.Delay(1000);
    Require(File.ReadAllText(destination) == "pending upload", "Pending cache recovery");
    Console.WriteLine("PASS 10 mounts, authenticated RC, cache separation, Unicode labels, read-only, pending protection and recovery");
}
finally
{
    foreach (var mount in sessions)
        if (mount.Alive) await mount.Disconnect(true);
}

static void Require(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

static async Task Relaunch(Window window)
{
    var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
    start.ArgumentList.Add("--activate-instance");
    start.ArgumentList.Add(Data.Root);
    using var child = Process.Start(start)!;
    await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
    for (int i = 0; i < 40 && (!window.IsVisible || window.WindowState == WindowState.Minimized); i++) await Task.Delay(50);
    Require(child.ExitCode == 0 && window.WindowState != WindowState.Minimized && window.IsVisible,
        "Second launch should restore the existing window");
}

static IEnumerable<DependencyObject> VisualDescendants(DependencyObject parent)
{
    for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
    {
        var child = VisualTreeHelper.GetChild(parent, index);
        yield return child;
        foreach (var descendant in VisualDescendants(child)) yield return descendant;
    }
}
