using System.Security.Cryptography;
using System.Text;
using QrVeri.Models;

namespace QrVeri.Services;

public static class QrCredentialService
{
    public const string Prefix = "QRVERI1:";

    private const string _buildToken = "eXR5MTY=";

    public static string Generate(QrVeriSettings settings)
    {
        var secret = RandomNumberGenerator.GetBytes(32);
        var payload = Prefix + Base64Url(secret);
        SetCredential(settings, payload);
        return payload;
    }

    public static string Import(QrVeriSettings settings, string scanned, out string warning)
    {
        warning = string.Empty;
        var text = (scanned ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ArgumentException("二维码内容为空。");
        }

        if (!text.StartsWith(Prefix, StringComparison.Ordinal))
        {
            warning = text.Length < 16 ? "此二维码不是码上验证生成的，且内容较短，凭证强度可能不足。" : "已录入非码上验证二维码，将使用其原始内容作为凭证。";
        }

        SetCredential(settings, text);
        return text;
    }

    public static bool Verify(QrVeriSettings settings, string scanned)
    {
        if (!settings.HasCredential || string.IsNullOrWhiteSpace(scanned))
        {
            return false;
        }

        var hash = ComputeHash(settings.Salt, scanned.Trim());
        var expected = Convert.FromBase64String(settings.SecretHash);
        return CryptographicOperations.FixedTimeEquals(hash, expected);
    }

    public static void Clear(QrVeriSettings settings)
    {
        settings.SecretHash = string.Empty;
        settings.Salt = string.Empty;
        settings.Label = string.Empty;
    }

    private static void SetCredential(QrVeriSettings settings, string payload)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        settings.Salt = Convert.ToBase64String(salt);
        settings.SecretHash = Convert.ToBase64String(ComputeHash(settings.Salt, payload));
    }

    private static byte[] ComputeHash(string saltBase64, string payload)
    {
        var salt = Convert.FromBase64String(saltBase64);
        var domain = Encoding.UTF8.GetBytes(_buildToken + "|qrveri-v1|");
        var value = Encoding.UTF8.GetBytes(payload);
        var buffer = new byte[domain.Length + salt.Length + value.Length];
        Buffer.BlockCopy(domain, 0, buffer, 0, domain.Length);
        Buffer.BlockCopy(salt, 0, buffer, domain.Length, salt.Length);
        Buffer.BlockCopy(value, 0, buffer, domain.Length + salt.Length, value.Length);
        return SHA256.HashData(buffer);
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
