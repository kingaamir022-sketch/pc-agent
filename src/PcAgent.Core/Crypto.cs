using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PcAgent.Core;

/// <summary>
/// Envelope + pairing crypto exactly per PROTOCOL.md sections 1-2.
/// ChaCha20-Poly1305 (BCL), ciphertext wire form has the 16-byte tag appended.
/// </summary>
public static class EnvelopeCrypto
{
    public const int MaxEnvelopeBytes = 12 * 1024 * 1024;
    public const int MaxScreenshotPlaintextBytes = 8 * 1024 * 1024;

    // ---- raw ChaCha20-Poly1305 (tag appended) ----

    public static byte[] EncryptRaw(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce,
        ReadOnlySpan<byte> aad, ReadOnlySpan<byte> plaintext)
    {
        using var cipher = new ChaCha20Poly1305(key);
        var ct = new byte[plaintext.Length];
        var tag = new byte[16];
        cipher.Encrypt(nonce, plaintext, ct, tag, aad);
        var combined = new byte[ct.Length + tag.Length];
        ct.CopyTo(combined, 0);
        tag.CopyTo(combined, ct.Length);
        return combined;
    }

    public static byte[] DecryptRaw(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce,
        ReadOnlySpan<byte> aad, ReadOnlySpan<byte> ciphertextWithTag)
    {
        if (ciphertextWithTag.Length < 16)
            throw new CryptographicException("Ciphertext too short.");
        int ctLen = ciphertextWithTag.Length - 16;
        var pt = new byte[ctLen];
        using var cipher = new ChaCha20Poly1305(key);
        cipher.Decrypt(nonce, ciphertextWithTag[..ctLen],
            ciphertextWithTag[ctLen..], pt, aad);
        return pt;
    }

    // ---- envelope ----

    // Origin is inside both AAD and MAC: flipping chat<->voice anywhere in
    // transit (relay or device side) breaks authentication and the agent
    // rejects the envelope without executing anything.
    private static string Aad(Envelope e) => $"{e.V}|{e.Kind}|{e.Id}|{e.DeviceId}|{e.Origin ?? ""}|{e.Ts}";
    private static string MacMessage(Envelope e) =>
        $"{e.V}|{e.Kind}|{e.Id}|{e.DeviceId}|{e.Origin ?? ""}|{e.Ts}|{e.Nonce}|{e.Ciphertext}";

    public static byte[] ComputeMac(byte[] sharedSecret, Envelope e)
    {
        using var hmac = new HMACSHA256(sharedSecret);
        return hmac.ComputeHash(Encoding.ASCII.GetBytes(MacMessage(e)));
    }

    public static Envelope Encrypt(string kind, string id, string deviceId,
        string plaintextJson, byte[] sharedSecret, long? ts = null, string origin = "chat")
    {
        if (sharedSecret.Length != 32)
            throw new ArgumentException("sharedSecret must be 32 bytes.", nameof(sharedSecret));
        var nonce = RandomNumberGenerator.GetBytes(12);
        var env = new Envelope
        {
            V = 1,
            Kind = kind,
            Id = id,
            DeviceId = deviceId,
            Origin = origin ?? "",
            Ts = ts ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            Nonce = Convert.ToBase64String(nonce),
        };
        var ct = EncryptRaw(sharedSecret, nonce,
            Encoding.ASCII.GetBytes(Aad(env)), Encoding.UTF8.GetBytes(plaintextJson));
        env.Ciphertext = Convert.ToBase64String(ct);
        env.Mac = Convert.ToBase64String(ComputeMac(sharedSecret, env));
        return env;
    }

    /// <summary>Verifies MAC (constant-time) before decrypting. Throws on any tamper.</summary>
    public static string Decrypt(Envelope env, byte[] sharedSecret)
    {
        if (env.V != 1) throw new CryptographicException($"Unsupported envelope version {env.V}.");
        if (sharedSecret.Length != 32)
            throw new ArgumentException("sharedSecret must be 32 bytes.", nameof(sharedSecret));
        byte[] providedMac;
        try { providedMac = Convert.FromBase64String(env.Mac ?? ""); }
        catch (FormatException) { throw new CryptographicException("Malformed MAC."); }
        var expectedMac = ComputeMac(sharedSecret, env);
        if (!CryptographicOperations.FixedTimeEquals(providedMac, expectedMac))
            throw new CryptographicException("MAC verification failed.");
        byte[] nonce, ct;
        try
        {
            nonce = Convert.FromBase64String(env.Nonce ?? "");
            ct = Convert.FromBase64String(env.Ciphertext ?? "");
        }
        catch (FormatException) { throw new CryptographicException("Malformed base64 in envelope."); }
        if (nonce.Length != 12) throw new CryptographicException("Nonce must be 12 bytes.");
        var pt = DecryptRaw(sharedSecret, nonce, Encoding.ASCII.GetBytes(Aad(env)), ct);
        return Encoding.UTF8.GetString(pt);
    }

    public static string Serialize(Envelope env) => JsonSerializer.Serialize(env, JsonUtil.Options);

    public static Envelope Deserialize(string json)
    {
        if (Encoding.UTF8.GetByteCount(json) > MaxEnvelopeBytes)
            throw new AgentException(ErrorCodes.TooLarge, "Envelope exceeds 12 MiB cap.");
        return JsonSerializer.Deserialize<Envelope>(json, JsonUtil.Options)
               ?? throw new AgentException(ErrorCodes.InvalidCommand, "Envelope JSON is empty.");
    }
}

/// <summary>Encrypted pairing payload wire form (PROTOCOL.md section 1).</summary>
public sealed class PairingPayloadWire
{
    [JsonPropertyName("salt")] public string Salt { get; set; } = "";
    [JsonPropertyName("nonce")] public string Nonce { get; set; } = "";
    [JsonPropertyName("ciphertext")] public string Ciphertext { get; set; } = "";
}

public sealed class PairingPayloadData
{
    [JsonPropertyName("controllerName")] public string ControllerName { get; set; } = "";
    [JsonPropertyName("sharedSecret")] public string SharedSecret { get; set; } = "";
}

public static class PairingCrypto
{
    public const int Pbkdf2Iterations = 310000;
    private static readonly byte[] AadBytes = Encoding.ASCII.GetBytes("pc-agent-pairing-v1");

    /// <summary>Code without dash, uppercase — the PBKDF2 password form.</summary>
    public static string NormalizeCode(string code) =>
        (code ?? "").Replace("-", "").Replace(" ", "").Trim().ToUpperInvariant();

    private static byte[] DeriveKey(string code, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(NormalizeCode(code)), salt,
            Pbkdf2Iterations, HashAlgorithmName.SHA256, 32);

    public static PairingPayloadWire EncryptPayload(string code, PairingPayloadData data)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var key = DeriveKey(code, salt);
        try
        {
            var pt = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(data, JsonUtil.Options));
            var ct = EnvelopeCrypto.EncryptRaw(key, nonce, AadBytes, pt);
            return new PairingPayloadWire
            {
                Salt = Convert.ToBase64String(salt),
                Nonce = Convert.ToBase64String(nonce),
                Ciphertext = Convert.ToBase64String(ct),
            };
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    public static PairingPayloadData DecryptPayload(string code, PairingPayloadWire wire)
    {
        byte[] salt, nonce, ct;
        try
        {
            salt = Convert.FromBase64String(wire.Salt ?? "");
            nonce = Convert.FromBase64String(wire.Nonce ?? "");
            ct = Convert.FromBase64String(wire.Ciphertext ?? "");
        }
        catch (FormatException) { throw new CryptographicException("Malformed pairing payload."); }
        if (salt.Length != 16 || nonce.Length != 12)
            throw new CryptographicException("Malformed pairing payload sizes.");
        var key = DeriveKey(code, salt);
        try
        {
            var pt = EnvelopeCrypto.DecryptRaw(key, nonce, AadBytes, ct);
            var data = JsonSerializer.Deserialize<PairingPayloadData>(
                           Encoding.UTF8.GetString(pt), JsonUtil.Options)
                       ?? throw new CryptographicException("Empty pairing payload.");
            if (Convert.FromBase64String(data.SharedSecret).Length != 32)
                throw new CryptographicException("sharedSecret must be 32 bytes.");
            return data;
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }
}

/// <summary>RSA-2048 device identity + hello signing (PROTOCOL.md section 1).</summary>
public sealed class DeviceIdentity : IDisposable
{
    public string DeviceId { get; }
    public RSA Rsa { get; }

    public DeviceIdentity(string deviceId, RSA rsa)
    {
        DeviceId = deviceId;
        Rsa = rsa;
    }

    public static DeviceIdentity Generate(string? deviceId = null) =>
        new(deviceId ?? Guid.NewGuid().ToString(), RSA.Create(2048));

    public string PublicKeyB64 => Convert.ToBase64String(Rsa.ExportSubjectPublicKeyInfo());

    public string SignHello() => SignHello(Rsa, DeviceId, PublicKeyB64);

    public static string SignHello(RSA rsa, string deviceId, string publicKeyB64)
    {
        var msg = Encoding.ASCII.GetBytes($"pc-agent-hello-v1|{deviceId}|{publicKeyB64}");
        return Convert.ToBase64String(
            rsa.SignData(msg, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
    }

    public static bool VerifyHello(string deviceId, string publicKeyB64, string signatureB64)
    {
        try
        {
            using var rsa = RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKeyB64), out _);
            var msg = Encoding.ASCII.GetBytes($"pc-agent-hello-v1|{deviceId}|{publicKeyB64}");
            return rsa.VerifyData(msg, Convert.FromBase64String(signatureB64),
                HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        }
        catch { return false; }
    }

    public void Dispose() => Rsa.Dispose();
}
