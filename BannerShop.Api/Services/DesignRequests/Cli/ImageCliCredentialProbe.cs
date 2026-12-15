using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BannerShop.Api.Services.DesignRequests.Cli;

internal static partial class ImageCliCredentialProbe
{
    public const string Unchecked = "unchecked";
    public const string Healthy = "healthy";
    public const string ReauthRequired = "reauthRequired";
    public const string Unavailable = "unavailable";

    // "login status" can report a saved token even after server-side withdrawal.
    // A tiny text-only turn exercises the live session and the CLI's own refresh path.
    public static async Task<string> CheckAsync(string provider, string root, ProcessStartInfo start, CancellationToken ct)
    {
        const string prompt = "Reply with OK. Do not use any tools.";
        if (provider == "codex")
        {
            foreach (var arg in new[] { "exec", "--json", "--ephemeral", "--ignore-user-config", "--ignore-rules",
                "--skip-git-repo-check", "--sandbox", "read-only", "--color", "never",
                "-c", "cli_auth_credentials_store=\"file\"",
                "-c", "features.shell_tool=false", "-c", "features.unified_exec=false",
                "-c", "features.multi_agent=false", "-c", "features.multi_agent_v2=false",
                "-c", "web_search=\"disabled\"", "-c", "features.image_generation=false", prompt })
                start.ArgumentList.Add(arg);
        }
        else
        {
            await File.WriteAllTextAsync(Path.Combine(root, "home", "config.toml"),
                "[cli]\nuse_leader = false\n", ct);
            foreach (var arg in new[] { "--no-subagents", "--disable-web-search", "--no-plan",
                "--tools", "", "--deny", "*", "--permission-mode", "dontAsk", "--max-turns", "1",
                "--system-prompt-override", "This is a text-only connectivity check.",
                "--output-format", "json", "--single", prompt }) start.ArgumentList.Add(arg);
        }

        var grokOutput = new StringBuilder();
        var completed = false;
        var rejected = false;
        void ReadDiagnostic(string line)
        {
            if (AuthenticationFailure().IsMatch(line)) rejected = true;
        }
        void ReadOutput(string line)
        {
            ReadDiagnostic(line);
            if (provider == "codex")
                completed |= IsCompleted(line, "type", "turn.completed");
            // Grok writes a single JSON object, which may be pretty-printed.
            else if (grokOutput.Length <= 16_384)
                grokOutput.Append(line.AsSpan(0, Math.Min(line.Length, 16_385 - grokOutput.Length))).AppendLine();
        }

        try
        {
            var exitCode = await ImageCliRuntime.ExecuteForExitCodeAsync(start, null, ReadOutput, ReadDiagnostic, ct);
            // Ignore intermediate auth diagnostics if refreshing the token allowed the turn to complete.
            if (exitCode == 0 && (completed || (provider == "grok"
                && IsCompleted(grokOutput.ToString(), "stopReason", "end_turn", requireText: true))))
                return Healthy;
        }
        catch (OperationCanceledException) when (rejected)
        {
            // Some CLI failures emit an auth error but don't exit promptly in headless mode.
        }
        return rejected ? ReauthRequired : Unavailable;
    }

    private static bool IsCompleted(string json, string property, string expected, bool requireText = false)
    {
        if (!json.AsSpan().TrimStart().StartsWith("{")) return false;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty(property, out var value)
                && value.ValueKind == JsonValueKind.String && value.GetString() == expected
                && (!requireText || (doc.RootElement.TryGetProperty("text", out var text)
                    && text.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(text.GetString())));
        }
        catch (JsonException) { return false; }
    }

    // A timeout, unrecognized CLI error, or generic 403/429/5xx doesn't prove a token was revoked.
    [GeneratedRegex(@"\b(?:401\s+Unauthorized|(?:HTTP|status(?: code)?[:=]?)\s*401|invalid_grant|invalid_token|(?:refresh_)?token_(?:expired|invalidated|reused|revoked)|unauthenticated|AuthorizationRequired|bad[- ]credentials|not (?:logged in|signed in|authenticated)|(?:access|refresh) token (?:has been |has |was |is )?(?:invalid|expired|revoked|already used))\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex AuthenticationFailure();
}
