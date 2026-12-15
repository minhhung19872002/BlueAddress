using System.Security.Cryptography;
using System.Text;
using BlueAddress.Application.Common;

namespace BlueAddress.Infrastructure.Security;

/// <summary>AES-256-GCM application-level encryption for CCCD / phone, plus HMAC-SHA256 for exact-match search.</summary>
public class PiiProtector : IPiiProtector
{
    private readonly byte[] _key;
    private readonly byte[] _hmacKey;

    public PiiProtector(string base64Key)
    {
        var master = string.IsNullOrWhiteSpace(base64Key) ? SHA256.HashData("dev-only-insecure-key"u8.ToArray()) : DeriveKey(base64Key);
        _key = HKDF.DeriveKey(HashAlgorithmName.SHA256, master, 32, info: "blueaddress-pii-enc"u8.ToArray());
        _hmacKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, master, 32, info: "blueaddress-pii-hash"u8.ToArray());
    }

    private static byte[] DeriveKey(string s)
    {
        try { var b = Convert.FromBase64String(s); if (b.Length >= 32) return b; } catch { /* fall through */ }
        return SHA256.HashData(Encoding.UTF8.GetBytes(s));
    }

    public string? Encrypt(string? plain)
    {
        if (string.IsNullOrEmpty(plain)) return null;
        var nonce = RandomNumberGenerator.GetBytes(12);
        var pt = Encoding.UTF8.GetBytes(plain);
        var ct = new byte[pt.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(_key, 16);
        aes.Encrypt(nonce, pt, ct, tag);
        return "v1:" + Convert.ToBase64String([.. nonce, .. tag, .. ct]);
    }

    public string? Decrypt(string? cipher)
    {
        if (string.IsNullOrEmpty(cipher) || !cipher.StartsWith("v1:")) return cipher;
        var all = Convert.FromBase64String(cipher[3..]);
        var nonce = all[..12]; var tag = all[12..28]; var ct = all[28..];
        var pt = new byte[ct.Length];
        using var aes = new AesGcm(_key, 16);
        aes.Decrypt(nonce, ct, tag, pt);
        return Encoding.UTF8.GetString(pt);
    }

    public string? Hash(string? plain)
    {
        if (string.IsNullOrWhiteSpace(plain)) return null;
        var norm = new string(plain.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        return Convert.ToHexString(HMACSHA256.HashData(_hmacKey, Encoding.UTF8.GetBytes(norm)));
    }
}
