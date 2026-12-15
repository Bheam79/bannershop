using System.Text.Json;
using BannerShop.Api.Controllers.Admin;
using BannerShop.Api.Services.DesignRequests.Cli;
using BannerShop.Api.Services.Email;
using BannerShop.Api.Services.SystemSettings;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

internal static class CredentialHealthChecks
{
    public static async Task RunAsync(string root, ServiceProvider services, ImageCliRuntime runtime)
    {
        if (OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("This fixture requires Linux.");
        using var scope = services.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<ISystemSettingsService>();
        var clock = new FixtureClock();
        var email = (FixtureEmail)scope.ServiceProvider.GetRequiredService<IEmailService>();
        var scopes = services.GetRequiredService<IServiceScopeFactory>();
        ImageCliHealthMonitor Monitor() => new(runtime, scopes, clock, NullLogger<ImageCliHealthMonitor>.Instance);
        using var monitor = Monitor();
        var controller = new AdminImageCliController(runtime);

        foreach (var provider in new[] { "codex", "grok" })
        {
            var executable = Path.Combine(root, provider);
            await File.WriteAllTextAsync(executable, "#!/usr/bin/python3\n" + """
                import os, sys, json, pathlib
                codex = pathlib.Path(sys.argv[0]).name == 'codex'
                home = pathlib.Path(os.environ['CODEX_HOME' if codex else 'GROK_HOME'])
                assert not ({'OPENAI_API_KEY', 'XAI_API_KEY'} & os.environ.keys())
                auth = home / 'auth.json'
                data = json.loads(auth.read_text())
                token = data['tokens']['access_token'] if codex else data['https://grok.com']['key']
                if token == 'revoked-fixture-token':
                    if codex:
                        print('{"type":"turn.failed","error":{"message":"401 Unauthorized: token_invalidated"}}')
                        sys.exit(1)
                    # A CLI can emit an auth error even when it exits with code zero.
                    print('{"type":"error","message":"403 unauthenticated:bad-credentials; revoked-fixture-token"}')
                    sys.exit(0)
                if token == 'outage-fixture-token':
                    print('HTTP 503 Service Unavailable', file=sys.stderr)
                    sys.exit(1)
                if token == 'expired-fixture-token':
                    print('HTTP 401 Unauthorized before refreshing', file=sys.stderr)
                    data['tokens']['access_token'] = 'healthy-fixture-token'
                    auth.write_text(json.dumps(data))
                if codex:
                    assert 'exec' in sys.argv and '--json' in sys.argv
                    assert 'features.image_generation=false' in sys.argv and 'features.shell_tool=false' in sys.argv
                    print('{"type":"turn.completed","usage":{"input_tokens":1,"output_tokens":1}}')
                else:
                    assert sys.argv[sys.argv.index('--tools')+1] == ''
                    assert '--no-subagents' in sys.argv and '--disable-web-search' in sys.argv
                    print(json.dumps({'text':'OK','stopReason':'end_turn'}, indent=2))
                """ + "\n");
            File.SetUnixFileMode(executable, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        async Task SetCredential(string name, string mode) =>
            await settings.SetValueAsync(ImageCliRuntime.CredentialKey(name), name == "codex"
                ? JsonSerializer.Serialize(new { tokens = new { access_token = mode + "-fixture-token" } })
                : JsonSerializer.Serialize(new Dictionary<string, object> { ["https://grok.com"] = new { key = mode + "-fixture-token" } }));

        async Task<ImageCliLoginStatus> Status(string name) =>
            (ImageCliLoginStatus)((OkObjectResult)await controller.Status(name, default)).Value!;

        await monitor.CheckAndNotifyAsync(default);
        Check(email.Sent.Count == 0 && !(await Status("codex")).IsConfigured, "unconfigured providers do not trigger alerts");

        await SetCredential("codex", "revoked");
        await SetCredential("grok", "healthy");
        // Establish that the same saved credential really fails when presented to the CLI.
        try
        {
            await runtime.WithCredentialsAsync("codex", async (_, start, ct) =>
            {
                await ImageCliRuntime.ExecuteAsync(start, null, null, ct);
                return true;
            }, default);
            throw new Exception("Fixture should have rejected the saved token.");
        }
        catch (InvalidOperationException) { }

        await monitor.CheckAndNotifyAsync(default);
        var codex = await Status("codex");
        Check(codex.IsConfigured && codex.Health == "reauthRequired" && codex.CheckedAtUtc is not null,
            "admin reports a revoked Codex credential as needing reauthentication instead of only showing a saved account");
        Check((await Status("grok")).Health == "healthy", "Codex failure does not interfere with a healthy Grok connection");
        Check(email.Sent.Count == 1 && email.Sent[0].To == "michael@sloged.al"
            && email.Sent[0].Subject.Contains("Codex") && !email.Sent[0].Subject.Contains("Grok")
            && email.Sent[0].Body.Contains("/admin/settings"), "one actionable email names only the rejected provider");
        Check(!JsonSerializer.Serialize(codex).Contains("fixture-token") && !email.Sent[0].Body.Contains("fixture-token"),
            "status and emails do not expose tokens or raw diagnostics");
        using (var restarted = Monitor()) await restarted.CheckAndNotifyAsync(default);
        Check(email.Sent.Count == 1, "same-day suppression survives monitor restart");

        clock.Now = clock.Now.AddDays(1);
        await SetCredential("codex", "expired");
        await SetCredential("grok", "revoked");
        await monitor.CheckAndNotifyAsync(default);
        Check((await Status("codex")).Health == "healthy"
            && (await settings.GetValueAsync(ImageCliRuntime.CredentialKey("codex")))!.Contains("healthy-fixture-token"),
            "an expired but refreshable token stays healthy and the CLI's rotation is saved");
        Check((await Status("grok")).Health == "reauthRequired" && email.Sent.Count == 2
            && email.Sent[1].Subject.Contains("Grok") && !email.Sent[1].Subject.Contains("Codex"),
            "Grok auth errors are detected even with exit 0 and reminders renew the next UTC day");

        clock.Now = clock.Now.AddDays(1);
        await SetCredential("codex", "revoked");
        email.FailNext = true;
        try { await monitor.CheckAndNotifyAsync(default); }
        catch (IOException) { }
        Check(email.Sent.Count == 2, "failed email delivery does not count as sent");
        await monitor.CheckAndNotifyAsync(default);
        Check(email.Sent.Count == 3 && email.Sent[2].Subject.Contains("Grok") && email.Sent[2].Subject.Contains("Codex"),
            "a delivery retry combines both failed providers in one email");

        clock.Now = clock.Now.AddDays(1);
        await SetCredential("codex", "healthy");
        await SetCredential("grok", "healthy");
        await monitor.CheckAndNotifyAsync(default);
        await SetCredential("grok", "outage");
        await monitor.CheckAndNotifyAsync(default);
        Check((await Status("codex")).Health == "healthy" && (await Status("grok")).Health == "unavailable"
            && email.Sent.Count == 3, "healthy and temporarily unreachable providers do not send reauthentication reminders");
    }

    private static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception("FAIL: " + label);
        Console.WriteLine("PASS: " + label);
    }

    private sealed class FixtureClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    internal sealed class FixtureEmail : IEmailService
    {
        public List<(string To, string Subject, string Body)> Sent { get; } = [];
        public bool FailNext { get; set; }

        public Task SendAsync(string to, string subject, string bodyHtml, CancellationToken ct)
        {
            if (FailNext)
            {
                FailNext = false;
                throw new IOException("Simulated SMTP failure");
            }
            Sent.Add((to, subject, bodyHtml));
            return Task.CompletedTask;
        }
    }
}
