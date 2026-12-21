using System.Buffers.Binary;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using System;

namespace Alpaxis.Forge.Engine.Crypto;

/// <summary>Byte helpers of the cryptography code.</summary>
public static class ByteOps
{
    /// <summary>Compares the left buffer with as many bytes of the right one as unsigned values, returning -1, 0 or 1 (original 0x4B1D54).</summary>
    public static int Compare(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right) => Math.Sign(left.SequenceCompareTo(right.Slice(0, left.Length)));

    /// <summary>Copies the source into the target in reverse order (original 0x4B1D88).</summary>
    public static void ReverseCopy(ReadOnlySpan<byte> source, Span<byte> target)
    {
        for (int i = 0; i < source.Length; i++) target[i] = source[source.Length - i - 1];
    }
}

/// <summary>The checksum the client takes over parts of its own program.</summary>
public static class CodeChecksum
{
    private const uint Polynomial = 0xEDB88320;

    /// <summary>The covered address ranges, in the order they are summed.</summary>
    public static readonly IReadOnlyList<(uint Start, uint End)> Ranges = new (uint, uint)[] { (0x528144, 0x5423C8), (0x56B0D4, 0x584750), (0x54F950, 0x55FE3C), (0x4EAEF8, 0x503170), (0x543CA4, 0x54F268), (0x560694, 0x5692C4), (0x524698, 0x5276FC), (0x4B8D70, 0x4B9474), (0x4BEF30, 0x4C0AE4) };

    /// <summary>Continues a reflected CRC-32 over the bytes without inverting (original 0x58B170).</summary>
    public static uint Continue(uint value, ReadOnlySpan<byte> data)
    {
        foreach (byte next in data)
        {
            value ^= next;
            for (int bit = 0; bit < 8; bit++) value = (value & 1) != 0 ? (value >> 1) ^ Polynomial : value >> 1;
        }
        return value;
    }

    /// <summary>The finished CRC-32 of the first range, carried on unfinished through the others (original 0x50C91C).</summary>
    public static uint Compute(Func<uint, int, byte[]> read)
    {
        uint value = ~Continue(uint.MaxValue, read(Ranges[0].Start, (int)(Ranges[0].End - Ranges[0].Start)));
        for (int index = 1; index < Ranges.Count; index++) value = Continue(value, read(Ranges[index].Start, (int)(Ranges[index].End - Ranges[index].Start)));
        return value;
    }
}

/// <summary>The hexadecimal text conversions of the cryptography code.</summary>
public static class HexText
{
    /// <summary>The bytes a text of this length decodes to (original 0x4B1CF8).</summary>
    public static int ByteCount(string text) => (text.Length >> 1) + (text.Length & 1);

    /// <summary>Decodes the digits; an odd length is padded with a zero, in front when the bytes are reversed (original 0x4B1B68).</summary>
    public static byte[] Decode(string text, bool reversed)
    {
        if (text.Length % 2 != 0) text = reversed ? "0" + text : text + "0";
        byte[] bytes = Convert.FromHexString(text);
        if (reversed) Array.Reverse(bytes);
        return bytes;
    }
}

/// <summary>The client's SHA-1, which leaves out the padding block when the length is a multiple of 64.</summary>
public static class Sha1
{
    private const int BlockSize = 64;

    /// <summary>Returns the 20-byte digest of the data (original 0x4B3E88 and 0x4B3DC0).</summary>
    public static byte[] Hash(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty) return Convert.FromHexString("DA39A3EE5E6B4B0D3255BFEF95601890AFD80709");
        Span<uint> state = stackalloc uint[] { 0x67452301, 0xEFCDAB89, 0x98BADCFE, 0x10325476, 0xC3D2E1F0 };
        int offset = 0;
        for (; data.Length >= offset + BlockSize; offset += BlockSize) Compress(state, data.Slice(offset, BlockSize));
        if (data.Length > offset)
        {
            int rest = data.Length - offset;
            Span<byte> block = stackalloc byte[BlockSize];
            data.Slice(offset).CopyTo(block);
            block[rest] = 0x80;
            if (BlockSize - (rest + 1) < 8)
            {
                Compress(state, block);
                block.Clear();
            }
            BinaryPrimitives.WriteInt64BigEndian(block.Slice(BlockSize - 8), (long)data.Length * 8);
            Compress(state, block);
        }
        byte[] digest = new byte[20];
        for (int i = 0; i < state.Length; i++) BinaryPrimitives.WriteUInt32BigEndian(digest.AsSpan(i * 4), state[i]);
        return digest;
    }

    private static void Compress(Span<uint> state, ReadOnlySpan<byte> block)
    {
        Span<uint> words = stackalloc uint[80];
        for (int i = 0; i < 16; i++) words[i] = BinaryPrimitives.ReadUInt32BigEndian(block.Slice(i * 4));
        for (int i = 16; i < words.Length; i++) words[i] = BitOperations.RotateLeft(words[i - 3] ^ words[i - 8] ^ words[i - 14] ^ words[i - 16], 1);
        uint a = state[0], b = state[1], c = state[2], d = state[3], e = state[4];
        for (int i = 0; i < words.Length; i++)
        {
            (uint mix, uint constant) = (i / 20) switch
            {
                0 => ((b & c) | (~b & d), 0x5A827999u),
                1 => (b ^ c ^ d, 0x6ED9EBA1u),
                2 => ((b & c) | (b & d) | (c & d), 0x8F1BBCDCu),
                _ => (b ^ c ^ d, 0xCA62C1D6u),
            };
            uint next = mix + BitOperations.RotateLeft(a, 5) + e + words[i] + constant;
            (a, b, c, d, e) = (next, a, BitOperations.RotateLeft(b, 30), c, d);
        }
        state[0] += a;
        state[1] += b;
        state[2] += c;
        state[3] += d;
        state[4] += e;
    }
}

/// <summary>The SHA-1 digest component, which keeps the digest of the last data given to it (original 0x4B8150).</summary>
public sealed class Sha1Digest
{
    private byte[] digest = new byte[20];

    public event Action? Computing;
    public event Action? Computed;

    /// <summary>Original 0x4B81E0.</summary>
    public ReadOnlySpan<byte> Value => digest;

    /// <summary>Hashes the data and keeps the result (original 0x4B80F4 and 0x4B81B4).</summary>
    public void Compute(ReadOnlySpan<byte> data)
    {
        Computing?.Invoke();
        digest = Sha1.Hash(data);
        Computed?.Invoke();
    }

    /// <summary>Hashes the single byte characters of the text (original 0x4B812C).</summary>
    public void Compute(string text) => Compute(Encoding.Latin1.GetBytes(text));
}
