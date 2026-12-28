using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Monja;

internal sealed record SharedDrive
{
    public Guid SourceId { get; init; }
    public string Backend { get; init; } = "";
    public string Service { get; init; } = "";
    public string RemoteName { get; init; } = "";
    public string SiteUrl { get; init; } = "";
    public string LibraryId { get; init; } = "";
    public string SharedDriveId { get; init; } = "";
    public string Folder { get; init; } = "";
    public string EncodingMode { get; init; } = OneDriveEncoding.Legacy;
    public bool Local { get; init; }
    public string Letter { get; init; } = "";
    public string Label { get; init; } = "";
    public bool Auto { get; init; }
    public bool ReadOnly { get; init; }
    public bool Network { get; init; }
    public string Mode { get; init; } = "";
    public string Max { get; init; } = "";
    public string Age { get; init; } = "";
    public string Free { get; init; } = "";
    public string DirectoryAge { get; init; } = "";
    public string Delay { get; init; } = "";
    public string Ahead { get; init; } = "";
    public string Poll { get; init; } = "";
    public int Uploads { get; init; }
    public int Streams { get; init; }
    public string Bandwidth { get; init; } = "";

    internal static SharedDrive From(Drive drive, AccountProfile? account, JsonElement config)
    {
        string Option(string key) => config.ValueKind == JsonValueKind.Object &&
            config.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? "" : "";
        string site = account?.Type == "onedrive" ? Option("site_url") : "";
        if (!SafeSite(site)) site = "";
        return new SharedDrive
        {
            SourceId = drive.SharedSourceId ?? drive.Id,
            Backend = drive.Local ? "local" : account?.Type ?? drive.SharedBackend,
            Service = account?.Service ?? drive.SharedService,
            RemoteName = account is not null && account.Id.StartsWith("monja-", StringComparison.Ordinal)
                ? account.Id : drive.SharedRemoteName,
            SiteUrl = site.Length > 0 ? site : drive.SharedSiteUrl,
            LibraryId = account?.Type == "onedrive" ? SafeId(Option("drive_id")) : drive.SharedLibraryId,
            SharedDriveId = account?.Type == "drive" ? SafeId(Option("team_drive")) : drive.SharedDriveId,
            Folder = drive.Folder,
            EncodingMode = drive.EncodingMode,
            Local = drive.Local,
            Letter = drive.Letter,
            Label = drive.Label,
            Auto = drive.Auto,
            ReadOnly = drive.ReadOnly,
            Network = drive.Network,
            Mode = drive.Mode,
            Max = drive.Max,
            Age = drive.Age,
            Free = drive.Free,
            DirectoryAge = drive.DirectoryAge,
            Delay = drive.Delay,
            Ahead = drive.Ahead,
            Poll = drive.Poll,
            Uploads = drive.Uploads,
            Streams = drive.Streams,
            Bandwidth = drive.Bandwidth,
        };
    }

    internal Drive ToDrive() => new()
    {
        SharedSourceId = SourceId,
        SharedBackend = Backend,
        SharedService = Service,
        SharedRemoteName = RemoteName,
        SharedSiteUrl = SiteUrl,
        SharedLibraryId = LibraryId,
        SharedDriveId = SharedDriveId,
        Folder = Folder,
        EncodingMode = EncodingMode,
        Local = Local,
        Letter = Letter,
        Label = Label,
        Auto = Auto,
        ReadOnly = ReadOnly,
        Network = Network,
        Mode = Mode,
        Max = Max,
        Age = Age,
        Free = Free,
        DirectoryAge = DirectoryAge,
        Delay = Delay,
        Ahead = Ahead,
        Poll = Poll,
        Uploads = Uploads,
        Streams = Streams,
        Bandwidth = Bandwidth,
    };

    internal static string SafeId(string value) => Regex.IsMatch(value, @"^[A-Za-z0-9_!-]{1,256}$") ? value : "";

    internal static bool SafeSite(string value) => value.Length == 0 ||
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == "https" &&
        uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0 &&
        uri.Host.EndsWith(".sharepoint.com", StringComparison.OrdinalIgnoreCase);

    internal bool Valid() =>
        (EncodingMode == OneDriveEncoding.Legacy ||
            EncodingMode == OneDriveEncoding.Enhanced && !Local && Backend == "onedrive") &&
        SourceId != Guid.Empty && Letter is { Length: 1 } && Letter[0] is >= 'D' and <= 'Z' &&
        Label is { Length: <= 32 } && !Label.Any(c => char.IsControl(c) || "\\/:*?\"<>|".Contains(c)) &&
        Folder is { Length: <= 2048 } && !Folder.Any(char.IsControl) &&
        !Folder.Contains("://", StringComparison.Ordinal) && (Local ? Path.IsPathFullyQualified(Folder) : !Folder.Contains(':')) &&
        Mode is "off" or "minimal" or "writes" or "full" && Uploads > 0 && Streams >= 0 &&
        new[] { Max, Age, Free, DirectoryAge, Delay, Ahead, Poll, Bandwidth }
            .All(value => value is { Length: <= 64 } && Regex.IsMatch(value, @"^[A-Za-z0-9.:_-]*$")) &&
        Backend is { Length: <= 64 } && Service is { Length: <= 128 } && !Service.Any(char.IsControl) &&
        RemoteName is { Length: <= 64 } &&
        (RemoteName.Length == 0 || Regex.IsMatch(RemoteName, @"^monja-[a-f0-9]{32}$")) &&
        SiteUrl is { Length: <= 2048 } && SafeSite(SiteUrl) &&
        LibraryId is not null && SafeId(LibraryId) == LibraryId &&
        SharedDriveId is not null && SafeId(SharedDriveId) == SharedDriveId;
}

internal sealed record DriveTemplate(string Product, int FormatVersion, DateTimeOffset CreatedAt,
    string ApplicationVersion, SharedDrive[] Drives)
{
    internal const string ProductName = "Monja Drive Mapper";
    internal static Drive? FindExisting(IEnumerable<Drive> drives, Guid sourceId) =>
        drives.FirstOrDefault(d => d.SharedSourceId == sourceId || d.Id == sourceId);
    private static readonly JsonSerializerOptions Format = new()
    {
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    internal static byte[] Export(SharedDrive[] drives, JsonElement remoteConfig = default)
    {
        var template = new DriveTemplate(ProductName, 1, DateTimeOffset.UtcNow,
            typeof(DriveTemplate).Assembly.GetName().Version!.ToString(3), drives);
        if (drives.Any(d => !d.Valid())) throw new UserError("TemplateInvalid");
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(template, Format);
        if (remoteConfig.ValueKind == JsonValueKind.Object)
        {
            string readable = JsonSerializer.Serialize(template, new JsonSerializerOptions
            {
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            });
            foreach (var remote in remoteConfig.EnumerateObject())
            foreach (var setting in remote.Value.EnumerateObject())
            {
                if (!Regex.IsMatch(setting.Name, "token|secret|password|(^|_)pass($|_)|key|cookie|credential|auth_code",
                        RegexOptions.IgnoreCase) || setting.Value.ValueKind != JsonValueKind.String) continue;
                string value = setting.Value.GetString() ?? "";
                if (ContainsSecret(value)) throw new UserError("TemplateInvalid");
                if (!value.StartsWith('{')) continue;
                try
                {
                    using var nested = JsonDocument.Parse(value);
                    foreach (var member in nested.RootElement.EnumerateObject())
                        if (!member.Name.Equals("token_type", StringComparison.OrdinalIgnoreCase) &&
                            member.Value.ValueKind == JsonValueKind.String && ContainsSecret(member.Value.GetString() ?? ""))
                            throw new UserError("TemplateInvalid");
                }
                catch (JsonException) { }
            }
            bool ContainsSecret(string value) => value.Length >= 6 && readable.Contains(
                JsonSerializer.Serialize(value, new JsonSerializerOptions
                {
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                })[1..^1], StringComparison.Ordinal);
        }
        return payload;
    }

    internal static DriveTemplate Read(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            if (stream.Length > 4_000_000) throw new UserError("TemplateInvalid");
            var template = JsonSerializer.Deserialize<DriveTemplate>(stream, Format);
            return template is { Product: ProductName, FormatVersion: 1, Drives: not null }
                ? template : throw new UserError("TemplateInvalid");
        }
        catch (JsonException) { throw new UserError("TemplateInvalid"); }
    }

    internal static bool TargetsMatch(Drive drive, AccountProfile account, JsonElement config)
    {
        if (drive.SharedSourceId is null) return true;
        if (drive.SharedBackend.Length > 0 && drive.SharedBackend != account.Type) return false;
        bool Matches(string key, string expected) => expected.Length == 0 ||
            config.ValueKind == JsonValueKind.Object && config.TryGetProperty(key, out var value) &&
            string.Equals(value.GetString(), expected, StringComparison.OrdinalIgnoreCase);
        return Matches("drive_id", drive.SharedLibraryId) && Matches("team_drive", drive.SharedDriveId) &&
            (drive.SharedLibraryId.Length > 0 || Matches("site_url", drive.SharedSiteUrl));
    }
}

