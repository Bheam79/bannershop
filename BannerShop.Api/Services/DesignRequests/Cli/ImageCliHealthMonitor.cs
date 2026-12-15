using System.Globalization;
using BannerShop.Api.Services.Email;
using BannerShop.Api.Services.SystemSettings;

namespace BannerShop.Api.Services.DesignRequests.Cli;

public sealed class ImageCliHealthMonitor(
    ImageCliRuntime runtime,
    IServiceScopeFactory scopes,
    TimeProvider clock,
    ILogger<ImageCliHealthMonitor> log) : BackgroundService
{
    internal const string LastAlertDayKey = "image_cli_auth_last_alert_day";
    private static readonly string[] Providers = ["codex", "grok"];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1), clock);
        do
        {
            try
            {
                await CheckAndNotifyAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogWarning("Image CLI health monitoring could not complete ({ErrorType}); will retry.",
                    ex.GetType().Name);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task CheckAndNotifyAsync(CancellationToken ct)
    {
        await Task.WhenAll(Providers.Select(provider => runtime.CheckCredentialHealthAsync(provider, ct)));
        var rejected = new List<string>();
        foreach (var provider in Providers)
        {
            var status = await runtime.StatusAsync(provider, ct);
            if (status.Health == ImageCliCredentialProbe.ReauthRequired && !status.Pending)
                rejected.Add(provider == "codex" ? "Codex" : "Grok");
        }

        if (rejected.Count == 0) return;
        using var scope = scopes.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<ISystemSettingsService>();
        var day = clock.GetUtcNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (await settings.GetValueAsync(LastAlertDayKey, ct) == day) return;

        var names = string.Join(" og ", rejected);
        var email = scope.ServiceProvider.GetRequiredService<IEmailService>();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        await email.SendAsync("michael@sloged.al", $"BannerShop: Koble til {names} på nytt",
            $"<p>Den lagrede innloggingen for {names} virker ikke lenger.</p>" +
            "<p>Åpne BannerShop → Systeminnstillinger (/admin/settings) og koble til kontoen på nytt.</p>",
            timeout.Token);
        // NullEmailService logs suppressed mail but doesn't deliver it.
        if (email is not NullEmailService)
            await settings.SetValueAsync(LastAlertDayKey, day, ct);
    }
}
