using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Mothership.Collector.Configuration;

/// <summary>
/// Fails startup on unsafe or incomplete IMAP settings. Plain IMAP is allowed only in
/// Development, so any other environment name (including a typo) fails closed.
/// </summary>
public class ImapOptionsValidator(IHostEnvironment hostEnvironment) : IValidateOptions<ImapOptions>
{
    private const int Sha256HexLength = 64;
    private const int MaxAccountIdLength = 32;

    public ValidateOptionsResult Validate(string? name, ImapOptions settings)
    {
        var failures = new List<string>();

        if (!IsAccountId(settings.AccountId))
            failures.Add($"Imap__AccountId must be 1 to {MaxAccountIdLength} lowercase ASCII letters and digits.");
        if (string.IsNullOrWhiteSpace(settings.Host))
            failures.Add("Imap__Host is required.");
        if (settings.Port is < 1 or > 65535)
            failures.Add("Imap__Port must be between 1 and 65535.");
        if (string.IsNullOrWhiteSpace(settings.Username))
            failures.Add("Imap__Username is required.");
        if (string.IsNullOrWhiteSpace(settings.Password))
            failures.Add("Imap__Password is required.");
        if (HasEdgeWhitespaceOrControl(settings.Username))
            failures.Add("Imap__Username must not start or end with whitespace or control characters.");
        if (HasEdgeWhitespaceOrControl(settings.Password))
            failures.Add("Imap__Password must not start or end with whitespace or control characters.");
        if (settings.PollingIntervalSeconds < 1)
            failures.Add("Imap__PollingIntervalSeconds must be at least 1.");
        if (settings.MaxMessageBytes < 1)
            failures.Add("Imap__MaxMessageBytes must be at least 1.");

        if (!settings.UseTls && !hostEnvironment.IsDevelopment())
            failures.Add($"Imap__UseTls=false is only allowed in Development (environment is '{hostEnvironment.EnvironmentName}').");

        if (settings.UseTls && !IsSha256Hex(settings.CertificateFingerprint))
            failures.Add($"Imap__CertificateFingerprint must be a SHA-256 fingerprint ({Sha256HexLength} hex characters, no separators) when Imap__UseTls is true.");

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }

    private static bool HasEdgeWhitespaceOrControl(string? value) =>
        value is { Length: > 0 } && (IsWhitespaceOrControl(value[0]) || IsWhitespaceOrControl(value[^1]));

    private static bool IsWhitespaceOrControl(char c) => char.IsWhiteSpace(c) || char.IsControl(c);

    private static bool IsAccountId(string? value) =>
        value is { Length: > 0 and <= MaxAccountIdLength } && value.All(c => char.IsAsciiDigit(c) || char.IsAsciiLetterLower(c));

    private static bool IsSha256Hex(string? value) =>
        value is { Length: Sha256HexLength } && value.All(char.IsAsciiHexDigit);
}
