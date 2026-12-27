using System.Security.Cryptography;
using System.Text;

namespace Cloudwall.Shared.Net;

/// <summary>
/// Proves that a player is the one who used a name before. The secret half stays on their computer. The server only gets
/// the public half, and has something new signed each time, so nobody who listens in can use what they heard.
/// </summary>
public sealed class PlayerKey : IDisposable
{
    /// <summary>How many bytes the public half and a signature have.</summary>
    public const int Size = 64;
    public const int NonceSize = 32, SaltSize = 16, ProofSize = 32;
    private const int Rounds = 100_000;

    private readonly ECDsa _pair;
    public byte[] Public { get; }

    private PlayerKey(ECDsa pair)
    {
        _pair = pair;
        var q = pair.ExportParameters(false).Q;
        Public = [.. q.X!, .. q.Y!];
        if (Public.Length != Size)
            throw new CryptographicException("Not a key of the kind that this game uses.");
    }

    public static PlayerKey Create() => new(ECDsa.Create(ECCurve.NamedCurves.nistP256));

    /// <summary>Reads the key of this computer, or makes one if there is none yet. A damaged one is left alone, because it may still be saved from a copy.</summary>
    public static PlayerKey Load(string path)
    {
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            using var made = Create();
            // Written elsewhere first, so that two games that start together never see half a file.
            string draft = $"{path}.{Guid.NewGuid():N}";
            File.WriteAllText(draft, Convert.ToBase64String(made._pair.ExportPkcs8PrivateKey()));
            try
            {
                File.Move(draft, path);
            }
            catch (IOException) when (File.Exists(path))
            {
                File.Delete(draft);
            }
        }
        var pair = ECDsa.Create();
        try
        {
            pair.ImportPkcs8PrivateKey(Convert.FromBase64String(File.ReadAllText(path).Trim()), out _);
            return new PlayerKey(pair);
        }
        catch (Exception e) when (e is FormatException or CryptographicException)
        {
            pair.Dispose();
            throw new InvalidDataException($"The file that proves who you are is damaged: {path}. Put a copy back, or delete it to start with a new one.", e);
        }
    }

    public byte[] Sign(ReadOnlySpan<byte> words) => _pair.SignData(words, HashAlgorithmName.SHA256);

    public static bool Signed(ReadOnlySpan<byte> key, ReadOnlySpan<byte> words, ReadOnlySpan<byte> signature)
    {
        if (key.Length != Size || signature.Length != Size)
            return false;
        try
        {
            using var pair = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = key[..32].ToArray(), Y = key[32..].ToArray() } });
            return pair.VerifyData(words, signature, HashAlgorithmName.SHA256);
        }
        catch (Exception e) when (e is CryptographicException or PlatformNotSupportedException or ArgumentException)
        {
            // Not a point on the curve. Which of these it is depends on the system, and none may stop the server.
            return false;
        }
    }

    /// <summary>What both sides agree is being proven: this name, with this key, for this one time.</summary>
    public static byte[] Words(ReadOnlySpan<byte> nonce, string name, ReadOnlySpan<byte> key) => [.. "Cloudwall join 1\n"u8, .. nonce, (byte)key.Length, .. key, .. Encoding.UTF8.GetBytes(name)];

    /// <summary>What a password becomes before it is used. Slow on purpose, so that guessing one from what was heard takes long.</summary>
    public static byte[] Stretch(string password, ReadOnlySpan<byte> salt) => Rfc2898DeriveBytes.Pbkdf2(password.Trim().Normalize(), salt, Rounds, HashAlgorithmName.SHA256, ProofSize);

    /// <summary>Shows that someone knows the password, without telling it.</summary>
    public static byte[] Prove(byte[] stretched, ReadOnlySpan<byte> words) => HMACSHA256.HashData(stretched, words);

    public void Dispose() => _pair.Dispose();
}
