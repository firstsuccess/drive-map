using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;

namespace Monja;

internal sealed class AccountSession : IDisposable
{
    private static readonly HttpClient Http = new(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
        { Timeout = Timeout.InfiniteTimeSpan };
    private readonly string path = Path.Combine(Data.Root, $"account-{Guid.NewGuid():N}.conf");
    private readonly string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private Process? child;
    private int port;
    private byte[]? baseline;
    private AccountSession() { }

    internal static async Task<AccountSession> Start(CancellationToken cancellation)
    {
        var session = new AccountSession();
        try
        {
            var start = await Rclone.ConfiguredAt(session.path, "rcd", "--rc-addr", "127.0.0.1:0");
            session.baseline = File.ReadAllBytes(Rclone.Config);
            Data.Write(session.path, session.baseline);
            start.Environment["RCLONE_RC_USER"] = "monja";
            start.Environment["RCLONE_RC_PASS"] = session.password;
            var ready = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            session.child = Process.Start(start) ?? throw new UserError("RcloneError");
            session.child.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is null) { ready.TrySetException(new UserError("RcloneError")); return; }
                var match = Regex.Match(e.Data, @"Serving remote control on http://127\.0\.0\.1:(\d+)");
                if (match.Success) ready.TrySetResult(int.Parse(match.Groups[1].Value));
            };
            session.child.OutputDataReceived += (_, _) => { };
            session.child.BeginErrorReadLine();
            session.child.BeginOutputReadLine();
            session.port = await ready.Task.WaitAsync(TimeSpan.FromSeconds(8), cancellation);
            return session;
        }
        catch { session.Dispose(); throw; }
    }

    internal async Task<JsonObject> Call(string command, object? parameters, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        using var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}/{command}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.ASCII.GetBytes("monja:" + password)));
        request.Content = JsonContent.Create(parameters ?? new { });
        using var response = await Http.SendAsync(request, timeout.Token);
        if (!response.IsSuccessStatusCode) throw new UserError("AccountRequestFailed");
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(timeout.Token))?.AsObject() ?? [];
    }

    internal Task<JsonObject> Step(string name, string? type, Dictionary<string, string> parameters,
        string? state, string? result, CancellationToken cancellation)
    {
        var options = new { nonInteractive = true, @continue = state is not null, state = state ?? "", result = result ?? "" };
        return type is null
            ? Call("config/update", new { name, parameters, opt = options }, cancellation)
            : Call("config/create", new { name, type, parameters, opt = options }, cancellation);
    }

    internal async Task<JsonObject> Authorize(string name, string state, Action<Uri> openBrowser, CancellationToken cancellation)
    {
        using var scope = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        var step = Step(name, null, new() { ["config_auth_no_browser"] = "true" }, state, "true", scope.Token);
        try
        {
            using var startTimeout = CancellationTokenSource.CreateLinkedTokenSource(scope.Token);
            startTimeout.CancelAfter(TimeSpan.FromSeconds(20));
            while (!step.IsCompleted)
            {
                var status = await Call("config/oauthstatus", null, startTimeout.Token);
                if (status["status"]?.ToString() == "running")
                {
                    var login = await ProviderLogin(status["authUrl"]?.ToString(), startTimeout.Token);
                    openBrowser(login);
                    break;
                }
                await Task.WhenAny(step, Task.Delay(150, startTimeout.Token));
                startTimeout.Token.ThrowIfCancellationRequested();
            }
            return await step;
        }
        finally
        {
            if (!step.IsCompleted || scope.IsCancellationRequested)
            {
                await scope.CancelAsync();
                using var stopTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                try { await Call("config/oauthstop", null, stopTimeout.Token); }
                catch (Exception) { /* Session disposal also stops rclone. */ }
                try { await step; }
                catch (Exception) { /* Preserve the original failure or cancellation. */ }
            }
        }
    }

    private static async Task<Uri> ProviderLogin(string? address, CancellationToken cancellation)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var relay) || relay.Scheme != Uri.UriSchemeHttp ||
            relay.Host != "127.0.0.1" || relay.Port != 53682 || relay.AbsolutePath != "/auth" ||
            relay.UserInfo.Length != 0)
            throw new UserError("AccountRequestFailed");
        using var response = await Http.GetAsync(relay, HttpCompletionOption.ResponseHeadersRead, cancellation);
        if (response.StatusCode != HttpStatusCode.TemporaryRedirect ||
            response.Headers.Location is not { IsAbsoluteUri: true, Scheme: "https" } provider ||
            provider.IsLoopback || provider.UserInfo.Length != 0)
            throw new UserError("AccountRequestFailed");
        return provider;
    }

    internal void Commit()
    {
        if (!Rclone.Encrypted(path) || baseline is null)
            throw new UserError("AccountConfigChanged");
        Data.Write(Rclone.Config, File.ReadAllBytes(path), baseline);
        Stop();
    }

    private void Stop()
    {
        if (child is null) return;
        if (!child.HasExited) { child.Kill(); child.WaitForExit(); }
        child.Dispose();
        child = null;
    }

    public void Dispose()
    {
        Stop();
        try { File.Delete(path); File.Delete(path + ".old"); }
        catch (IOException) { /* The staged copy is encrypted. */ }
    }
}
