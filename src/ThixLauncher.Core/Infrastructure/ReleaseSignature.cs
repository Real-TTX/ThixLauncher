using System.Security.Cryptography;
using System.Text;

namespace ThixLauncher.Core.Infrastructure;

/// <summary>
/// The signature of a release of a personal app (docs/PERSONAL-APPS.md §4.7): the CI of the private repository signs the statement
/// "thix-release-v1 / app / channel / version / platform / file / sha256" with the private release key (ECDSA P-256, ES256, IEEE P1363,
/// base64url) and writes it into the manifest of the channel; the store hands it on unchanged. The launcher builds the statement from its
/// own values and checks it with a public key compiled in here (<see cref="Keys"/>): a taken-over store cannot make the launcher run a
/// package nobody signed. Without a key nothing personal is installed. Keys are made with <c>node tools/release-signing.js new</c>.
/// </summary>
internal static class ReleaseSignature
{
    /// <summary>The first line of every statement.</summary>
    public const string Version = "thix-release-v1";

    /// <summary>The length of a signature (64 bytes, base64url without padding).</summary>
    public const int SignatureLength = 86;

    /// <summary>The length of a key id (an RFC 7638 thumbprint: 32 bytes, base64url without padding).</summary>
    public const int KeyIdLength = 43;

    /// <summary>
    /// The public release keys: key id (RFC 7638 thumbprint) → x, y (base64url, 32 bytes each), lines from
    /// <c>node tools/release-signing.js new</c> (docs/PERSONAL-APPS.md §9.3). For a new key add its line next to the old one, ship that
    /// launcher, then sign with the new key; remove the old line only when no release signed with it is in use any more.
    /// </summary>
    public static IReadOnlyDictionary<string, (string X, string Y)> Keys { get; } = new Dictionary<string, (string X, string Y)>(StringComparer.Ordinal)
    {
        // The release key of the owner, made on 2 December 2026.
        ["T24IS5yxzGDcUT5w3DoTzc8QdPFoSjA63Ne8q7xMVCE"] = ("4yUktr1pUvPdFvPu8WPqxFWeDaQapyOAQ0w4BLHlx7A", "pB4BTLNzlfox10iolv1C02qqSpXzTmjwMUsCcvRQs20"),
    };

    /// <summary>Tests, the self test and the snapshots trust these keys instead of <see cref="Keys"/> (null = the compiled keys).</summary>
    internal static IReadOnlyDictionary<string, (string X, string Y)>? KeysForTests { get; set; }

    /// <summary>The keys in force.</summary>
    public static IReadOnlyDictionary<string, (string X, string Y)> Trusted => KeysForTests ?? Keys;

    /// <summary>The statement a signature covers: the seven lines joined with "\n", UTF-8, without a line break at the end.</summary>
    public static byte[] Statement(string appId, string channel, string version, string platform, string fileName, string sha256) =>
        Encoding.UTF8.GetBytes(string.Join('\n', Version, appId, channel, version, platform, fileName, sha256));

    /// <summary>
    /// True when <paramref name="signature"/> is a valid signature of the statement by the trusted key <paramref name="keyId"/>. An
    /// unknown key, a malformed value or a wrong signature is false; never throws.
    /// </summary>
    public static bool Verify(string appId, string channel, string version, string platform, string fileName, string sha256, string? signature, string? keyId)
    {
        if (signature is null || keyId is null || !IsBase64Url(signature, SignatureLength) || !IsBase64Url(keyId, KeyIdLength) ||
            !Trusted.TryGetValue(keyId, out var key))
        {
            return false;
        }

        try
        {
            var x = FromBase64Url(key.X);
            var y = FromBase64Url(key.Y);
            if (x.Length != 32 || y.Length != 32 || Thumbprint(key.X, key.Y) != keyId)
            {
                return false;
            }

            using var ecdsa = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = x, Y = y } });
            var bytes = FromBase64Url(signature);
            return bytes.Length == 64 && ecdsa.VerifyData(Statement(appId, channel, version, platform, fileName, sha256), bytes,
                HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>The key id of a P-256 key: the RFC 7638 thumbprint – SHA-256 of {"crv":"P-256","kty":"EC","x":…,"y":…}, base64url.</summary>
    public static string Thumbprint(string x, string y) =>
        ToBase64Url(SHA256.HashData(Encoding.UTF8.GetBytes($"{{\"crv\":\"P-256\",\"kty\":\"EC\",\"x\":\"{x}\",\"y\":\"{y}\"}}")));

    /// <summary>Signs a statement with a private key (only the sample store, the tests and the self test: the real key never reaches the launcher).</summary>
    public static string Sign(ECDsa key, string appId, string channel, string version, string platform, string fileName, string sha256) =>
        ToBase64Url(key.SignData(Statement(appId, channel, version, platform, fileName, sha256), HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation));

    /// <summary>The public key of <paramref name="key"/> as key id → (x, y), the form of <see cref="Keys"/>.</summary>
    public static KeyValuePair<string, (string X, string Y)> PublicKeyOf(ECDsa key)
    {
        var point = key.ExportParameters(false).Q;
        var x = ToBase64Url(point.X!);
        var y = ToBase64Url(point.Y!);
        return new KeyValuePair<string, (string X, string Y)>(Thumbprint(x, y), (x, y));
    }

    /// <summary>A base64url text without padding of exactly <paramref name="length"/> characters.</summary>
    public static bool IsBase64Url(string value, int length) =>
        value.Length == length && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    public static string ToBase64Url(ReadOnlySpan<byte> bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Decodes base64url without padding; throws <see cref="FormatException"/> for anything else.</summary>
    public static byte[] FromBase64Url(string value)
    {
        if (value.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) || value.Length % 4 == 1)
        {
            throw new FormatException("not base64url");
        }

        var text = value.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(text + new string('=', (4 - text.Length % 4) % 4));
    }
}
