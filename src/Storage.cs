using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace Monja;

internal static class Program
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    internal static string StartupCommand => $"\"{Environment.ProcessPath}\" --logon";

    [STAThread]
    internal static void Main(string[] args)
    {
        if (args is ["--initial-config-password"])
        {
            using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
            output.WriteLine(Environment.GetEnvironmentVariable("MONJA_INITIAL_PASSWORD"));
            return;
        }
        try
        {
            if (args is ["--enable-autostart"])
            {
                if (!File.Exists(Path.Combine(Data.Root, "settings.json"))) SetAutostart(true);
                return;
            }
            Directory.CreateDirectory(Data.Root);
            using var activation = OpenActivationEvent();
            using var instance = OpenInstanceLock();
            if (instance is null)
            {
                if (args is not ["--logon"]) activation.Set();
                return;
            }
            var app = new System.Windows.Application();
            var window = new MainWindow(args is ["--logon"]);
            var listener = WatchActivation(activation, window);
            try { app.Run(window); }
            finally { listener.Unregister(null); }
        }
        catch
        {
            System.Windows.MessageBox.Show(Texts.Get("StartupError"), "Monja Drive Mapper");
        }
    }

    internal static void SetAutostart(bool enabled)
    {
        using var run = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) run.SetValue("MonjaDriveMapper", StartupCommand);
        else run.DeleteValue("MonjaDriveMapper", false);
    }

    internal static EventWaitHandle OpenActivationEvent()
    {
        string profile = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Data.Root.ToUpperInvariant())));
        return new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\MonjaDriveMapper." + profile);
    }

    internal static RegisteredWaitHandle WatchActivation(EventWaitHandle activation, MainWindow window) =>
        ThreadPool.RegisterWaitForSingleObject(activation, (_, _) =>
            window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(window.ShowWindow)),
            null, Timeout.Infinite, false);

    internal static FileStream? OpenInstanceLock()
    {
        try { return new FileStream(Path.Combine(Data.Root, "instance.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None); }
        catch (IOException error) when ((error.HResult & 0xffff) == 32) { return null; }
    }
}

internal static class Texts
{
    internal static readonly string[] Languages = ["en", "ja", "zh-CN", "zh-TW", "ko", "fr", "de",
        "es", "pt-BR", "ru", "th", "vi", "id", "ms", "mn"];
    internal static readonly string[] LanguageNames = ["English", "日本語", "简体中文", "繁體中文", "한국어",
        "Français", "Deutsch", "Español", "Português (Brasil)", "Русский", "ไทย", "Tiếng Việt",
        "Bahasa Indonesia", "Bahasa Melayu", "Монгол"];
    private static Dictionary<string, string> english = [];
    private static Dictionary<string, string> current = [];
    internal static string Default => ForCulture(CultureInfo.CurrentUICulture);

    internal static string ForCulture(CultureInfo culture)
    {
        if (culture.TwoLetterISOLanguageName == "zh")
        {
            string name = culture.Name;
            return name.Contains("Hant", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith("-TW", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith("-HK", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith("-MO", StringComparison.OrdinalIgnoreCase) ? "zh-TW" : "zh-CN";
        }
        if (culture.TwoLetterISOLanguageName == "pt") return "pt-BR";
        return Languages.Contains(culture.TwoLetterISOLanguageName) ? culture.TwoLetterISOLanguageName : "en";
    }

    internal static void Set(string language)
    {
        english = Read("en");
        current = language == "en" ? english : Read(language);
    }

    internal static string Get(string key)
    {
        if (english.Count == 0) Set(Default);
        return current.GetValueOrDefault(key) ?? english.GetValueOrDefault(key) ?? key;
    }

    private static Dictionary<string, string> Read(string language)
    {
        using var stream = typeof(Texts).Assembly.GetManifestResourceStream($"MonjaDriveMapper.Languages.{language}.txt");
        if (stream is null) return [];
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Split('\n').Select(line => line.TrimEnd('\r').Split('=', 2))
            .Where(parts => parts.Length == 2).ToDictionary(parts => parts[0], parts => parts[1]);
    }
}

internal static class OneDriveEncoding
{
    internal const string Legacy = "Legacy";
    internal const string Enhanced = "Enhanced";
    internal const string EnhancedOptions =
        "Slash,Del,Ctl,LeftSpace,LeftTilde,RightSpace,RightPeriod,InvalidUtf8,Dot";

    internal static bool IsKnown(string? mode) => mode is Legacy or Enhanced;
}

internal sealed record Drive
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid? SharedSourceId { get; init; }
    public string SharedBackend { get; init; } = "";
    public string SharedService { get; init; } = "";
    public string SharedRemoteName { get; init; } = "";
    public string SharedSiteUrl { get; init; } = "";
    public string SharedLibraryId { get; init; } = "";
    public string SharedDriveId { get; init; } = "";
    public string Account { get; init; } = "";
    public string EncodingMode { get; init; } = OneDriveEncoding.Legacy;
    public string Folder { get; init; } = "";
    public bool Local { get; init; }
    public string Letter { get; init; } = "Z";
    public string Label { get; init; } = "";
    public bool Auto { get; init; }
    public bool ReadOnly { get; init; }
    public bool Network { get; init; }
    public string CacheRoot { get; init; } = Path.Combine(Data.Root, "cache");
    public string Mode { get; init; } = "full";
    public string Max { get; init; } = "10G";
    public string Age { get; init; } = "30d";
    public string Free { get; init; } = "10G";
    public string DirectoryAge { get; init; } = "4m";
    public string Delay { get; init; } = "5s";
    public string Ahead { get; init; } = "";
    public string Poll { get; init; } = "";
    public int Uploads { get; init; } = 4;
    public int Streams { get; init; } = 4;
    public string Bandwidth { get; init; } = "off";
    internal string Name => Label.Length == 0 ? (Local ? Texts.Get("LocalFolder") : Account) : Label;
    internal string Remote => Local ? Folder.Replace('\\', '/') : Account + ":" + Folder;
    internal string MountPoint => Letter + ":";
    internal string Cache => Path.Combine(CacheRoot, Id.ToString("N"));
    // The mount uses Cache until Enhanced is enabled and validated for its target.
    internal string CacheForEncoding => EncodingMode == OneDriveEncoding.Enhanced
        ? Path.Combine(CacheRoot, Id.ToString("N") + "-onedrive-enhanced-v1")
        : Cache;
}

internal sealed record Options
{
    public List<Drive> Drives { get; init; } = [];
    public string Language { get; set; } = Texts.Default;
    public bool Minimize { get; set; }
    public bool ToTray { get; set; } = true;
    public bool OpenAfter { get; set; }
    public bool Retry { get; set; }
    public bool LogEnabled { get; set; } = true;
    public string LogFolder { get; set; } = Path.Combine(AppContext.BaseDirectory, "log");
    public string LogName { get; set; } = "log.txt";
    public int LogDays { get; set; } = 30;
    public int LogMB { get; set; } = 100;
    public string LogLevel { get; set; } = "INFO";
}

internal static class Data
{
    internal static string Root { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MonjaDriveMapper");
    private static string Settings => Path.Combine(Root, "settings.json");
    internal static Options Load() => File.Exists(Settings)
        ? JsonSerializer.Deserialize<Options>(File.ReadAllText(Settings)) ?? throw new IOException()
        : new Options();
    internal static void Save(Options options) => Write(Settings, JsonSerializer.SerializeToUtf8Bytes(options,
        new JsonSerializerOptions { WriteIndented = true }));
    internal static void SaveBackup(Options options) => Write(
        Path.Combine(Root, $"settings-before-import-{Guid.NewGuid():N}.json"),
        JsonSerializer.SerializeToUtf8Bytes(options));

    internal static void Write(string path, byte[] bytes, byte[]? expected = null)
    {
        string temporary = path + ".tmp";
        using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            file.Write(bytes);
            file.Flush(true);
        }
        if (expected is not null && !File.ReadAllBytes(path).AsSpan().SequenceEqual(expected))
        {
            File.Delete(temporary);
            throw new UserError("AccountConfigChanged");
        }
        File.Move(temporary, path, true);
    }
}

internal sealed class AppLog(Options options)
{
    private readonly object gate = new();
    private static readonly string[] Levels = ["DEBUG", "INFO", "WARN", "ERROR"];
    internal bool Fallback { get; private set; }
    internal string Folder => Fallback ? Path.Combine(Data.Root, "log") : options.LogFolder;
    internal string FilePath => Path.Combine(Folder, options.LogName);

    internal void Write(string level, string id, string message)
    {
        lock (gate)
        {
            if (!options.LogEnabled || Array.IndexOf(Levels, level) < Array.IndexOf(Levels, options.LogLevel)) return;
            string line = $"{DateTimeOffset.Now:O}\t{level}\t{id}\t{message}\n";
            try { Append(line); }
            catch
            {
                Fallback = true;
                try { Append(line); } catch { /* Logging must never interrupt a mount. */ }
            }
        }
    }

    private void Append(string line)
    {
        Directory.CreateDirectory(Folder);
        string previous = FilePath + ".1";
        foreach (string file in new[] { FilePath, previous })
            if (options.LogDays > 0 && File.Exists(file) &&
                File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-options.LogDays))
                File.Delete(file);
        long half = options.LogMB * 1024L * 1024 / 2;
        if (half > 0 && File.Exists(previous) && new FileInfo(previous).Length > half) File.Delete(previous);
        if (half > 0 && File.Exists(FilePath) && new FileInfo(FilePath).Length + Encoding.UTF8.GetByteCount(line) > half)
        {
            if (new FileInfo(FilePath).Length <= half) File.Move(FilePath, previous, true);
            else File.Delete(FilePath);
        }
        File.AppendAllText(FilePath, line, Encoding.UTF8);
    }

    internal string[] Recent()
    {
        lock (gate)
            return new[] { FilePath + ".1", FilePath }.Where(File.Exists)
                .SelectMany(File.ReadLines).TakeLast(1500).ToArray();
    }

    internal void Clear()
    {
        lock (gate)
        {
            File.Delete(FilePath);
            File.Delete(FilePath + ".1");
        }
    }

    internal void Reset() { lock (gate) Fallback = false; }
}

internal sealed record AccountProfile(string Id, string Type, string Login, string Service)
{
    internal const string LoginKey = "monja_login_name";
    internal const string ServiceKey = "monja_service";
    internal string ServiceName => Texts.Get(Service);
    internal static AccountProfile Create(string type, string login, string service) =>
        new("monja-" + Guid.NewGuid().ToString("N"), type, login, service);

    internal static AccountChoice[] Choices(IEnumerable<AccountProfile> accounts) => accounts
        .GroupBy(account => $"{account.Login} · {account.ServiceName}", StringComparer.CurrentCultureIgnoreCase)
        .SelectMany(group => group.OrderBy(account => account.Id).Select((account, index) =>
            new AccountChoice(account, group.Count() == 1 ? group.Key : $"{group.Key} ({index + 1})")))
        .OrderBy(choice => choice.Label, StringComparer.CurrentCultureIgnoreCase).ToArray();
}

internal sealed record AccountChoice(AccountProfile Profile, string Label)
{
    public override string ToString() => Label;
}

internal static class Rclone
{
    internal static string Exe => Path.Combine(AppContext.BaseDirectory, "rclone", "rclone.exe");
    internal static string Config => Path.Combine(Data.Root, "rclone.conf");
    private static string Key => Path.Combine(Data.Root, "config.dpapi");
    internal static string? WinFsp()
    {
        foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
        {
            using var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var key = hive.OpenSubKey(@"SOFTWARE\WinFsp");
            if (key?.GetValue("InstallDir") is string directory)
            {
                string dll = Path.Combine(directory, "bin", "winfsp-x64.dll");
                if (File.Exists(dll)) return FileVersionInfo.GetVersionInfo(dll).FileVersion;
            }
        }
        return null;
    }

    private static ProcessStartInfo Start(bool console, params string[] args)
    {
        var start = new ProcessStartInfo(Exe)
        {
            UseShellExecute = false, CreateNoWindow = !console,
            RedirectStandardError = !console, RedirectStandardOutput = !console,
            StandardOutputEncoding = console ? null : Encoding.UTF8,
            StandardErrorEncoding = console ? null : Encoding.UTF8
        };
        foreach (string key in start.Environment.Keys.Where(k =>
                     k.StartsWith("RCLONE_", StringComparison.OrdinalIgnoreCase)).ToArray())
            start.Environment.Remove(key);
        foreach (string arg in args) start.ArgumentList.Add(arg);
        return start;
    }

    internal static bool ValidName(string name) =>
        Regex.IsMatch(name, @"^[\p{L}\p{N}][\p{L}\p{N} @_.-]{0,127}$");

    internal static bool Encrypted(string path) => File.Exists(path) && File.ReadLines(path)
        .Take(4).Any(line => line == "RCLONE_ENCRYPT_V0:");

    private static async Task<string> Password()
    {
        if (!File.Exists(Key))
        {
            if (File.Exists(Config)) throw new UserError("ConfigProtection");
            Data.Write(Key, ProtectedData.Protect(RandomNumberGenerator.GetBytes(32), null, DataProtectionScope.CurrentUser));
        }
        string password = Convert.ToHexString(ProtectedData.Unprotect(File.ReadAllBytes(Key), null, DataProtectionScope.CurrentUser));
        if (!File.Exists(Config))
        {
            var start = Start(false, "--config", Config, "--password-command",
                $"\"{Environment.ProcessPath!.Replace('\\', '/')}\" --initial-config-password", "config", "encryption", "set");
            start.Environment["MONJA_INITIAL_PASSWORD"] = password;
            await Capture(start);
        }
        if (!Encrypted(Config)) throw new UserError("ConfigProtection");
        return password;
    }

    internal static async Task<ProcessStartInfo> Configured(bool console, params string[] args)
        => await ConfiguredAt(Config, args);

    internal static async Task<ProcessStartInfo> ConfiguredAt(string path, params string[] args)
    {
        var start = Start(false, ["--config", path, "--ask-password=false", .. args]);
        start.Environment["RCLONE_CONFIG_PASS"] = await Password();
        return start;
    }

    internal static async Task<string> Capture(ProcessStartInfo start)
    {
        using var process = Process.Start(start) ?? throw new UserError("Failed");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(30));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill();
            throw new UserError("Failed");
        }
        await stderr;
        if (process.ExitCode != 0) throw new UserError("RcloneError");
        return await stdout;
    }

    internal static Task<string> Version() => Capture(Start(false, "version"));

    internal static async Task<JsonDocument> ReadRemoteConfig() =>
        JsonDocument.Parse(await Capture(await Configured(false, "config", "dump")));

    internal static async Task<Dictionary<string, AccountProfile>> Remotes()
    {
        using var config = await ReadRemoteConfig();
        return config.RootElement.EnumerateObject()
            .Where(p => ValidName(p.Name) && p.Value.TryGetProperty("type", out var type) && Supported(type.GetString()))
            .ToDictionary(p => p.Name, p =>
            {
                string type = p.Value.GetProperty("type").GetString()!;
                string login = p.Value.TryGetProperty(AccountProfile.LoginKey, out var storedLogin)
                    ? storedLogin.GetString() ?? p.Name : p.Name;
                string service = p.Value.TryGetProperty(AccountProfile.ServiceKey, out var storedService)
                    ? storedService.GetString() ?? type : type == "onedrive" ? "OneDrive" : type;
                return new AccountProfile(p.Name, type, login, service);
            });
    }

    internal static bool Supported(string? type) => type is not (null or "" or "webdav" or "nextcloud" or "owncloud" or
        "alias" or "combine" or "union" or "crypt" or "chunker" or "cache" or "hasher" or "compress");
}

internal sealed class UserError(string key) : Exception(key);
