using System.Buffers.Binary;
using System.IO;
using System.Text;
using System;

namespace Alpaxis.Forge.Engine.Crypto;

/// <summary>The Delphi runtime's random generator, which the key code draws from.</summary>
public sealed class DelphiRandom
{
    private uint seed;

    public DelphiRandom(uint seed) => this.seed = seed;

    /// <summary>Returns a value below the limit.</summary>
    public uint Next(uint limit)
    {
        seed = seed * 0x8088405 + 1;
        return (uint)(((ulong)limit * seed) >> 32);
    }
}

/// <summary>The prime generator component (original 0x4B8094). The generator stands for the runtime's, which the caller seeds.</summary>
public sealed class PrimeGenerator(DelphiRandom random)
{
    /// <summary>Draws the candidates when assigned.</summary>
    public RandomGenerator? RandomGenerator { get; set; }

    /// <summary>Supplies a prime in place of the searched one; null or zero searches.</summary>
    public Func<int, BigNumber?>? Supplier { get; set; }

    public event Action? Generating;
    public event Action<BigNumber>? CandidateDrawn;
    public event Action? Generated;

    /// <summary>The Miller-Rabin rounds used for a prime of this many bits (original 0x4B7EF4).</summary>
    public static int Rounds(int bits) => bits switch
    {
        >= 1300 => 2, >= 850 => 3, >= 650 => 4, >= 550 => 5, >= 450 => 6, >= 400 => 7,
        >= 350 => 8, >= 300 => 9, >= 250 => 12, >= 200 => 15, >= 150 => 18, _ => 27,
    };

    /// <summary>Tests the magnitude: trial division for one word, otherwise the probable prime test (original 0x4B7FF8).</summary>
    public static bool IsPrime(BigNumber number, DelphiRandom random, int rounds)
    {
        if (number.Length < 0) number = BigNumber.FromWords(number.Words.Slice(0, -number.Length), false);
        return number.Length == 1 ? BigNumber.IsPrime(number.Words[0]) : number.IsOdd && number.IsProbablePrime(random, rounds);
    }

    /// <summary>Returns a prime of the bit count (original 0x4B803C and 0x4B7F98).</summary>
    public BigNumber Generate(int bits)
    {
        Generating?.Invoke();
        BigNumber? number = Supplier?.Invoke(bits);
        if (number == null || number.IsZero)
        {
            int rounds = Rounds(bits);
            do
            {
                number = RandomGenerator?.Generate(bits) ?? BigNumber.Random(random, bits, true, true);
                CandidateDrawn?.Invoke(number);
            }
            while (!IsPrime(number, random, rounds));
        }
        Generated?.Invoke();
        return number;
    }
}

/// <summary>The random number component (original 0x4B7E04). The generator stands for the runtime's, which the caller seeds.</summary>
public sealed class RandomGenerator(DelphiRandom random)
{
    /// <summary>Supplies a number in place of the drawn one; null or zero draws.</summary>
    public Func<int, BigNumber?>? Supplier { get; set; }

    public event Action? Generating;
    public event Action? Generated;

    /// <summary>Returns an odd number of the bit count with its top bit set (original 0x4B7E68 and 0x4B7E7C).</summary>
    public BigNumber Generate(int bits)
    {
        Generating?.Invoke();
        BigNumber? number = Supplier?.Invoke(bits);
        if (number == null || number.IsZero) number = BigNumber.Random(random, bits, true, true);
        Generated?.Invoke();
        return number;
    }
}

public sealed partial class RsaCryptography
{
    /// <summary>Makes a key of the given byte length, drawing the public exponent too unless a one word one is set (original 0x4B7720).</summary>
    public void GenerateKeys(int bytes)
    {
        PrimeGenerator generator = PrimeGenerator ?? throw new CryptographyException("RSA must have PrimeGenerator component property assigned to generate keys");
        int bits = bytes * 8, first = (bits + 1) >> 1;
        while (true)
        {
            if (Key.SmallPublicExponent == 0)
            {
                Key.PublicExponent = generator.Generate(bits);
                PublicExponentGenerated?.Invoke();
            }
            BigNumber p = generator.Generate(first), pLess = p.AddInt32(-1);
            if (!BigNumber.GreatestCommonDivisor(Key.PublicExponent, pLess).IsOne) continue;
            BigNumber q, qLess;
            do
            {
                q = generator.Generate(bits - first);
                qLess = q.AddInt32(-1);
            }
            while (!BigNumber.GreatestCommonDivisor(Key.PublicExponent, qLess).IsOne);
            Key.Modulus = BigNumber.Multiply(q, p);
            bool found = BigNumber.TryModInverse(Key.PublicExponent, BigNumber.Multiply(qLess, pLess), out BigNumber inverse);
            Key.PrivateExponent = inverse;
            if (found) break;
        }
        PrimesGenerated?.Invoke();
        KeysGenerated?.Invoke();
    }

    /// <summary>Reads the d, e and n lines of a key list; missing or empty ones leave the number as it is (original 0x4B7988).</summary>
    public void LoadKeys(Stream source)
    {
        MemoryStream copy = new();
        source.CopyTo(copy);
        string text = Encoding.Latin1.GetString(copy.ToArray());
        int end = text.IndexOf('\0');
        string[] lines = (end < 0 ? text : text[..end]).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        string Value(string name)
        {
            string? line = Array.Find(lines, l => l.StartsWith(name + "=", StringComparison.OrdinalIgnoreCase));
            return line == null ? "" : line[(name.Length + 1)..];
        }
        if (Value("d") is { Length: > 0 } d) Key.PrivateExponentHex = d;
        if (Value("e") is { Length: > 0 } e) Key.PublicExponentHex = e;
        if (Value("n") is { Length: > 0 } n) Key.ModulusHex = n;
    }

    /// <summary>Writes the d, e and n lines, leaving out empty numbers (original 0x4B7AC4).</summary>
    public void SaveKeys(Stream target)
    {
        StringBuilder text = new();
        foreach ((string name, string value) in new[] { ("d", Key.PrivateExponentHex), ("e", Key.PublicExponentHex), ("n", Key.ModulusHex) })
            if (value.Length > 0) text.Append(name).Append('=').Append(value).Append("\r\n");
        target.Write(Encoding.Latin1.GetBytes(text.ToString()));
    }
}

/// <summary>The padding of the RSA component's encryption.</summary>
public enum RsaScheme
{
    Pkcs1,
    Oaep,
}

/// <summary>An error raised by the cryptography components.</summary>
public sealed class CryptographyException(string message) : Exception(message);

/// <summary>Reports a block and its position, in the input before it is processed or in the output before it is written.</summary>
public delegate void BlockEvent(ReadOnlyMemory<byte> block, long position);

/// <summary>The RSA component (original 0x4B5EF8 and 0x4B5F9C). The generator stands for the runtime's, which the caller seeds.</summary>
public sealed partial class RsaCryptography(DelphiRandom random)
{
    private const int Pkcs1MinimumBits = 0x59;
    private Sha1Digest? signingDigest;
    private byte[] seed = [];

    public RsaKey Key { get; } = new();

    public RsaScheme Scheme { get; set; }

    public string Label { get; set; } = "";

    public Sha1Digest? EncryptionDigest { get; set; }

    public Sha1Digest? SigningDigest
    {
        get => signingDigest;
        set
        {
            signingDigest = value;
            Key.HasDigest = value != null;
        }
    }

    public PrimeGenerator? PrimeGenerator { get; set; }

    /// <summary>Always false: this component ignores the setting (original 0x4B5F98 and 0x4B7D68).</summary>
    public bool CipherInPlace { get => false; set { } }

    public MemoryStream CipherStream { get; } = new();

    public MemoryStream PlainStream { get; } = new();

    public MemoryStream Signature { get; } = new();

    public event BlockEvent? EncryptingBlock;
    public event BlockEvent? EncryptedBlock;
    public event BlockEvent? DecryptingBlock;
    public event BlockEvent? DecryptedBlock;
    public event Action? Verifying;
    public event Action? Verified;
    public event Action? PublicExponentGenerated;
    public event Action? PrimesGenerated;
    public event Action? KeysGenerated;

    /// <summary>The OAEP seed as hexadecimal; empty draws a new one on the next encryption (original 0x4B7D70 and 0x4B7DB0).</summary>
    public string SeedHex { get => Convert.ToHexString(seed); set => seed = HexText.Decode(value, false); }

    /// <summary>The fewest key bytes the scheme works with (original 0x4B7C88).</summary>
    public int MinimumKeyBytes => Scheme switch { RsaScheme.Pkcs1 => 12, RsaScheme.Oaep => OaepMinimumBits / 8 + 1, _ => 0 };

    /// <summary>Original 0x4B7CBC.</summary>
    public static int MaximumKeyBytes => 0x200;

    private int OaepMinimumBits => (EncryptionDigest!.Value.Length + 1) * 16 + 1;

    /// <summary>Encrypts into the cleared <see cref="CipherStream"/> (original 0x4B6094, 0x4B649C and 0x4B6D14).</summary>
    public void Encrypt(ReadOnlyMemory<byte> data)
    {
        CipherStream.SetLength(0);
        if (!Prepare(out bool oaep, out int size, out int length)) return;
        int most = size - (oaep ? 2 * EncryptionDigest!.Value.Length + 1 : 10);
        byte[] block = new byte[length];
        for (int offset = 0, chunk; offset < data.Length; offset += chunk)
        {
            chunk = Math.Min(data.Length - offset, most);
            ReadOnlyMemory<byte> part = data.Slice(offset, chunk);
            EncryptingBlock?.Invoke(part, offset);
            if (oaep) RsaPadding.OaepEncrypt(part.Span, block, size, EncryptionDigest!, Label, ref seed, random);
            else RsaPadding.Pkcs1Encrypt(part.Span, block, size, random);
            BigNumber.ModPow(BigNumber.FromBytes(block.AsSpan(0, size), true), Key.PublicExponent, Key.Modulus).CopyTo(block, true);
            EncryptedBlock?.Invoke(block, CipherStream.Position);
            CipherStream.Write(block);
        }
    }

    /// <summary>Decrypts whole blocks into the cleared <see cref="PlainStream"/> (original 0x4B6148, 0x4B685C and 0x4B6F6C).</summary>
    public void Decrypt(ReadOnlyMemory<byte> data)
    {
        PlainStream.SetLength(0);
        if (!Prepare(out bool oaep, out int size, out int length)) return;
        byte[] block = new byte[length];
        for (int offset = 0; offset < data.Length; offset += length)
        {
            ReadOnlyMemory<byte> part = data.Slice(offset, length);
            DecryptingBlock?.Invoke(part, offset);
            BigNumber.ModPow(BigNumber.FromBytes(part.Span, true), Key.PrivateExponent, Key.Modulus).CopyTo(block.AsSpan(0, size), true);
            ReadOnlySpan<byte> plain;
            bool found = oaep ? RsaPadding.TryOaepDecrypt(block, size, EncryptionDigest!, Label, out plain) : RsaPadding.TryPkcs1Decrypt(block, size, out plain);
            if (!found) throw new CryptographyException("RSA decode error");
            byte[] output = plain.ToArray();
            DecryptedBlock?.Invoke(output, PlainStream.Position);
            PlainStream.Write(output);
        }
    }

    /// <summary>Signs the data into the cleared <see cref="Signature"/> (original 0x4B63E4 and 0x4B71D4).</summary>
    public void Sign(ReadOnlySpan<byte> data)
    {
        Signature.SetLength(0);
        int bits = RequireBits(Pkcs1MinimumBits, "Pkcs1");
        int size = (bits - 1) / 8;
        byte[] block = new byte[(bits + 7) / 8];
        RsaPadding.Pkcs1Sign(data, block, size, SigningDigest!);
        BigNumber.ModPow(BigNumber.FromBytes(block.AsSpan(0, size), true), Key.PrivateExponent, Key.Modulus).CopyTo(block, true);
        Signature.Write(block);
    }

    /// <summary>Replaces the signature with a file's contents (original 0x4B6420).</summary>
    public void LoadSignature(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        Signature.SetLength(0);
        Signature.Write(bytes);
        Signature.Position = 0;
    }

    /// <summary>Checks readiness and verifies, reporting before and after (original 0x4B6228).</summary>
    public bool Verify(ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature)
    {
        if (SigningDigest == null) throw new CryptographyException("RSA must have SigningDigest component property assigned to sign/verify data");
        if (!Key.ReadyToVerify) throw new CryptographyException("Not ready to verify signature, must have valid public key");
        Verifying?.Invoke();
        bool result = VerifyBuffer(data, signature);
        Verified?.Invoke();
        return result;
    }

    /// <summary>Verifies a file's contents (original 0x4B636C).</summary>
    public bool VerifyFile(string path, ReadOnlySpan<byte> signature) => Verify(File.ReadAllBytes(path), signature);

    /// <summary>Digests the data and accepts any signature: the client's code skips every check (original 0x4B6408 and 0x4B73A8).</summary>
    public bool VerifyBuffer(ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature)
    {
        SigningDigest!.Compute(data);
        return true;
    }

    private bool Prepare(out bool oaep, out int size, out int length)
    {
        oaep = Scheme == RsaScheme.Oaep;
        size = length = 0;
        if (Scheme is not (RsaScheme.Pkcs1 or RsaScheme.Oaep)) return false;
        if (oaep && EncryptionDigest == null) throw new CryptographyException("RSA must have EncryptionDigest component property assigned to operate on OAEP scheme");
        int bits = oaep ? RequireBits(OaepMinimumBits, "OAEP") : RequireBits(Pkcs1MinimumBits, "Pkcs1");
        size = (bits - 1) / 8;
        length = (bits + 7) / 8;
        return true;
    }

    private int RequireBits(int minimum, string scheme)
    {
        int bits = Key.Modulus.BitLength;
        return bits >= minimum ? bits : throw new CryptographyException($"RSA key too short ({bits} bits). {scheme} encryption scheme needs at least {minimum} bits");
    }
}

/// <summary>The key numbers of the RSA component and the questions asked of them.</summary>
public sealed class RsaKey
{
    internal BigNumber PrivateExponent { get; set; } = new();

    internal BigNumber PublicExponent { get; set; } = new();

    internal BigNumber Modulus { get; set; } = new();

    /// <summary>Whether a digest is attached, which signing and verifying need.</summary>
    public bool HasDigest { get; set; }

    /// <summary>Both the public exponent and the modulus are positive (original 0x4B61F0).</summary>
    public bool HasPublicKey => PublicExponent.Length > 0 && Modulus.Length > 0;

    /// <summary>Both the private exponent and the modulus are positive (original 0x4B620C).</summary>
    public bool HasPrivateKey => PrivateExponent.Length > 0 && Modulus.Length > 0;

    /// <summary>Original 0x4B642C.</summary>
    public bool ReadyToSign => HasDigest && HasPrivateKey;

    /// <summary>Original 0x4B6454.</summary>
    public bool ReadyToVerify => HasDigest && HasPublicKey;

    /// <summary>The words of the modulus in bits (original 0x4B7D5C).</summary>
    public int ModulusBits => Modulus.Length << 5;

    /// <summary>The public exponent as hexadecimal (original 0x4B7BD4 and 0x4B7C04).</summary>
    public string PublicExponentHex { get => PublicExponent.ToHex(); set => PublicExponent = BigNumber.FromHex(value); }

    /// <summary>The private exponent as hexadecimal (original 0x4B7BBC and 0x4B7C30).</summary>
    public string PrivateExponentHex { get => PrivateExponent.ToHex(); set => PrivateExponent = BigNumber.FromHex(value); }

    /// <summary>The modulus as hexadecimal (original 0x4B7BEC and 0x4B7C5C).</summary>
    public string ModulusHex { get => Modulus.ToHex(); set => Modulus = BigNumber.FromHex(value); }

    /// <summary>A public exponent of one word, 0 for a longer one; setting a value that is not prime fails (original 0x4B7CC4 and 0x4B7CE4).</summary>
    public int SmallPublicExponent
    {
        get => PublicExponent.Length > 1 ? 0 : PublicExponent.ToInt32();
        set
        {
            if (value == SmallPublicExponent) return;
            if (value != 0 && !BigNumber.IsPrime((uint)value)) throw new ArgumentException("The public exponent must be prime.", nameof(value));
            PublicExponent = BigNumber.FromInt32(value);
        }
    }
}

/// <summary>The block layouts of the RSA component; each works on the first <c>size</c> bytes of a block.</summary>
internal static class RsaPadding
{
    private const int Hash = 20;

    /// <summary>Type 2, non-zero random bytes, a zero and the data (original 0x4B75C0).</summary>
    public static void Pkcs1Encrypt(ReadOnlySpan<byte> data, Span<byte> block, int size, DelphiRandom random)
    {
        int count = size - data.Length - 2;
        block[0] = 2;
        for (int i = 1; i <= count; i++)
        {
            uint value;
            do value = random.Next(0xFF);
            while (value == 0);
            block[i] = (byte)value;
        }
        block[count + 1] = 0;
        data.CopyTo(block[(count + 2)..]);
    }

    /// <summary>Finds the data of a type 2 block (original 0x4B7650).</summary>
    public static bool TryPkcs1Decrypt(ReadOnlySpan<byte> block, int size, out ReadOnlySpan<byte> data)
    {
        data = default;
        if (block[0] != 2) return false;
        int i = 1;
        while (block[i] != 0 && size > i) i++;
        if (size <= i) return false;
        data = block.Slice(i + 1, size - i - 1);
        return true;
    }

    /// <summary>Type 1, bytes of 0xFF, a zero and the digest of the data (original 0x4B76A4).</summary>
    public static void Pkcs1Sign(ReadOnlySpan<byte> data, Span<byte> block, int size, Sha1Digest digest)
    {
        digest.Compute(data);
        int count = size - Hash - 2;
        block[0] = 1;
        if (count > 0) block.Slice(1, count).Fill(0xFF);
        block[count + 1] = 0;
        digest.Value.CopyTo(block[(count + 2)..]);
    }

    /// <summary>The masked seed and data block of OAEP; a seed of the digest's length is reused, otherwise one is drawn (original 0x4B66F0).</summary>
    public static void OaepEncrypt(ReadOnlySpan<byte> data, Span<byte> block, int size, Sha1Digest digest, string label, ref byte[] seed, DelphiRandom random)
    {
        digest.Compute(label);
        digest.Value.CopyTo(block[Hash..]);
        int zeros = size - data.Length - 2 * Hash - 1;
        block.Slice(2 * Hash, zeros).Clear();
        block[2 * Hash + zeros] = 1;
        data.CopyTo(block[(2 * Hash + zeros + 1)..]);
        if (seed.Length != Hash)
        {
            seed = new byte[Hash];
            for (int i = 0; i < Hash; i++) seed[i] = (byte)random.Next(0xFF);
        }
        seed.CopyTo(block);
        Mask(block[..Hash], block[Hash..size], digest);
        Mask(block[Hash..size], block[..Hash], digest);
    }

    /// <summary>Unmasks an OAEP block in place and finds its data (original 0x4B6AB4).</summary>
    public static bool TryOaepDecrypt(Span<byte> block, int size, Sha1Digest digest, string label, out ReadOnlySpan<byte> data)
    {
        data = default;
        Mask(block[Hash..size], block[..Hash], digest);
        Mask(block[..Hash], block[Hash..size], digest);
        digest.Compute(label);
        if (ByteOps.Compare(digest.Value, block[Hash..]) != 0) return false;
        int i = 2 * Hash;
        while (i < size && block[i] == 0) i++;
        if (i >= size || block[i] != 1) return false;
        data = block.Slice(i + 1, size - i - 1);
        return true;
    }

    /// <summary>Combines the target with the mask generated from the source and a big-endian counter (original 0x4B6BC4).</summary>
    private static void Mask(ReadOnlySpan<byte> source, Span<byte> target, Sha1Digest digest)
    {
        byte[] input = new byte[source.Length + 4];
        source.CopyTo(input);
        for (int counter = 0, position = 0; position < target.Length; counter++)
        {
            BinaryPrimitives.WriteInt32BigEndian(input.AsSpan(source.Length), counter);
            digest.Compute(input);
            for (int i = 0; i < Hash && position < target.Length; i++) target[position++] ^= digest.Value[i];
        }
    }
}
