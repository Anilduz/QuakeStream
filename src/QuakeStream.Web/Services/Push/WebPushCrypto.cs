using System.Buffers.Binary;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace QuakeStream.Web.Services.Push;

/// <summary>Application server (VAPID) key pair, P-256, as base64url strings.</summary>
public sealed record VapidKeys(string PublicKey, string PrivateKey)
{
    public static VapidKeys Create()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var p = key.ExportParameters(true);
        return new VapidKeys(Base64Url.EncodeToString(WebPushCrypto.Uncompressed(p.Q)), Base64Url.EncodeToString(p.D!));
    }
}

/// <summary>
/// Web Push without a third-party library: message encryption (RFC 8291, aes128gcm) and the
/// VAPID authorization header (RFC 8292), using only the platform's crypto.
/// </summary>
public static class WebPushCrypto
{
    private const int RecordSize = 4096;

    /// <summary>Encrypts <paramref name="plaintext"/> for one subscription; returns the request body.</summary>
    public static byte[] Encrypt(byte[] plaintext, string p256dh, string auth)
    {
        var uaPublic = Base64Url.DecodeFromChars(p256dh);
        var authSecret = Base64Url.DecodeFromChars(auth);
        if (uaPublic.Length != 65 || uaPublic[0] != 0x04 || authSecret.Length < 16)
        {
            throw new ArgumentException("Invalid subscription keys.");
        }

        using var asKey = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var asPublic = Uncompressed(asKey.ExportParameters(false).Q);
        using var uaKey = ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = uaPublic[1..33], Y = uaPublic[33..65] },
        });
        var ecdhSecret = asKey.DeriveRawSecretAgreement(uaKey.PublicKey);
        var salt = RandomNumberGenerator.GetBytes(16);

        var (cek, nonce) = DeriveKeys(ecdhSecret, authSecret, uaPublic, asPublic, salt);

        // One record: content, then the 0x02 "last record" delimiter.
        var padded = new byte[plaintext.Length + 1];
        plaintext.CopyTo(padded, 0);
        padded[^1] = 0x02;
        if (padded.Length + 16 > RecordSize - 86)
        {
            throw new ArgumentException("Payload too large for one record.");
        }

        var cipher = new byte[padded.Length];
        var tag = new byte[16];
        using (var gcm = new AesGcm(cek, 16))
        {
            gcm.Encrypt(nonce, padded, cipher, tag);
        }

        // Header: salt (16) | record size (4) | key id length (1) | key id (sender public key, 65).
        var body = new byte[16 + 4 + 1 + asPublic.Length + cipher.Length + tag.Length];
        var span = body.AsSpan();
        salt.CopyTo(span);
        BinaryPrimitives.WriteUInt32BigEndian(span[16..], RecordSize);
        span[20] = (byte)asPublic.Length;
        asPublic.CopyTo(span[21..]);
        cipher.CopyTo(span[(21 + asPublic.Length)..]);
        tag.CopyTo(span[(21 + asPublic.Length + cipher.Length)..]);
        return body;
    }

    /// <summary>Content-encryption key and nonce shared by sender and receiver (RFC 8291 §3.4).</summary>
    public static (byte[] Cek, byte[] Nonce) DeriveKeys(byte[] ecdhSecret, byte[] authSecret, byte[] uaPublic, byte[] asPublic, byte[] salt)
    {
        var prkKey = HMACSHA256.HashData(authSecret, ecdhSecret);
        var keyInfo = Concat(Encoding.ASCII.GetBytes("WebPush: info\0"), uaPublic, asPublic, [0x01]);
        var ikm = HMACSHA256.HashData(prkKey, keyInfo);
        var prk = HMACSHA256.HashData(salt, ikm);
        var cek = HMACSHA256.HashData(prk, Concat(Encoding.ASCII.GetBytes("Content-Encoding: aes128gcm\0"), [0x01]))[..16];
        var nonce = HMACSHA256.HashData(prk, Concat(Encoding.ASCII.GetBytes("Content-Encoding: nonce\0"), [0x01]))[..12];
        return (cek, nonce);
    }

    /// <summary><c>Authorization</c> header value for a push service origin, valid for 12 hours.</summary>
    public static string VapidAuthorization(VapidKeys keys, string audience, string subject, DateTimeOffset now)
    {
        var header = Base64Url.EncodeToString("{\"typ\":\"JWT\",\"alg\":\"ES256\"}"u8);
        var claims = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
        {
            ["aud"] = audience,
            ["exp"] = now.AddHours(12).ToUnixTimeSeconds(),
            ["sub"] = subject,
        }));
        var publicKey = Base64Url.DecodeFromChars(keys.PublicKey);
        using var key = ECDsa.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            D = Base64Url.DecodeFromChars(keys.PrivateKey),
            Q = new ECPoint { X = publicKey[1..33], Y = publicKey[33..65] },
        });
        // JWS ES256 wants r|s (IEEE P1363), which is .NET's default signature format.
        var signature = key.SignData(Encoding.ASCII.GetBytes($"{header}.{claims}"), HashAlgorithmName.SHA256);
        return $"vapid t={header}.{claims}.{Base64Url.EncodeToString(signature)}, k={keys.PublicKey}";
    }

    internal static byte[] Uncompressed(ECPoint q) => Concat([0x04], q.X!, q.Y!);

    private static byte[] Concat(params byte[][] parts)
    {
        var result = new byte[parts.Sum(p => p.Length)];
        var offset = 0;
        foreach (var p in parts)
        {
            p.CopyTo(result, offset);
            offset += p.Length;
        }

        return result;
    }
}
