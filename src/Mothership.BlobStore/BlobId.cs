using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace Mothership.BlobStore;

/// <summary>
/// Content address of a blob: the SHA-256 of its exact bytes. The string form is
/// <c>sha256:&lt;64 lowercase hex&gt;</c>, which is what events carry. The algorithm prefix
/// lets a later version add another algorithm without breaking old events.
/// </summary>
/// <remarks>
/// A <see cref="BlobId"/> can only hold 64 lowercase hex characters, so a path built
/// from it can never contain separators or <c>..</c>. Parsing is the only way in.
/// </remarks>
public readonly record struct BlobId
{
    private const string Prefix = "sha256:";
    private const int HexLength = 64;

    private BlobId(string hex) => Hex = hex;

    /// <summary>The 64 lowercase hex characters of the SHA-256 hash.</summary>
    public string Hex { get; }

    public static BlobId FromContent(ReadOnlySpan<byte> content) =>
        new(Convert.ToHexStringLower(SHA256.HashData(content)));

    public static BlobId Parse(string value) =>
        TryParse(value, out var id)
            ? id
            : throw new FormatException($"Not a blob id. Expected '{Prefix}' followed by {HexLength} lowercase hex characters.");

    public static bool TryParse([NotNullWhen(true)] string? value, out BlobId id)
    {
        id = default;
        if (value is null || !value.StartsWith(Prefix, StringComparison.Ordinal))
            return false;

        var hex = value[Prefix.Length..];
        if (hex.Length != HexLength || !hex.All(IsLowerHex))
            return false;

        id = new BlobId(hex);
        return true;
    }

    public override string ToString() => Prefix + Hex;

    private static bool IsLowerHex(char c) => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f';
}
