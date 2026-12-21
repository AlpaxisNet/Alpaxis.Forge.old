using System.Numerics;
using System.Runtime.InteropServices;
using System;

namespace Alpaxis.Forge.Engine.Crypto;

public sealed partial class BigNumber
{
    /// <summary>Returns -1, 0 or 1 as the left number is below, equal to or above the right one (original 0x4B3630).</summary>
    public static int Compare(BigNumber left, BigNumber right) =>
        left.Length != right.Length ? left.Length.CompareTo(right.Length) > 0 ? 1 : -1 : CompareMagnitude(left, right) * (left.Length < 0 ? -1 : 1);

    /// <summary>Returns the sum (original 0x4B3414).</summary>
    public static BigNumber Add(BigNumber left, BigNumber right) => Combine(left, right, right.Length < 0);

    /// <summary>Returns the left number less the right one (original 0x4B3544).</summary>
    public static BigNumber Subtract(BigNumber left, BigNumber right) => Combine(left, right, right.Length > 0);

    /// <summary>Returns the quotient by a positive divisor, truncated toward zero except that an equal magnitude gives 1 (original 0x4B2804).</summary>
    public static BigNumber Divide(BigNumber dividend, BigNumber divisor) => DivideWithRemainder(dividend, divisor).Quotient;

    /// <summary>Returns the remainder by a positive divisor; it is positive when the dividend's magnitude is the smaller one (original 0x4B2A10).</summary>
    public static BigNumber Remainder(BigNumber dividend, BigNumber divisor) => DivideWithRemainder(dividend, divisor).Modulus;

    private static (BigNumber Quotient, BigNumber Modulus) DivideWithRemainder(BigNumber dividend, BigNumber divisor)
    {
        if (divisor.IsZero) throw new DivideByZeroException();
        if (divisor.Length < 0) throw new ArgumentOutOfRangeException(nameof(divisor));
        BigNumber rest = FromWords(dividend.words.AsSpan(0, dividend.Count), false);
        int order = CompareMagnitude(rest, divisor);
        if (order <= 0) return order < 0 ? (new BigNumber(), rest) : (FromInt32(1), new BigNumber());
        uint[] quotient = new uint[Capacity];
        for (int shift = rest.BitLength - divisor.BitLength; shift >= 0; shift--)
        {
            BigNumber part = divisor.ShiftLeft(shift);
            if (CompareMagnitude(rest, part) < 0) continue;
            rest = Subtract(rest, part);
            quotient[shift >> 5] |= 1u << shift;
        }
        bool negative = dividend.Length < 0;
        return (FromWords(quotient.AsSpan(0, dividend.Count), negative), FromWords(rest.words.AsSpan(0, rest.Count), negative));
    }

    private static int CompareMagnitude(BigNumber left, BigNumber right)
    {
        if (left.Count != right.Count) return left.Count > right.Count ? 1 : -1;
        for (int i = left.Count - 1; i >= 0; i--)
            if (left.words[i] != right.words[i]) return left.words[i] > right.words[i] ? 1 : -1;
        return 0;
    }

    private static BigNumber Combine(BigNumber left, BigNumber right, bool rightNegative)
    {
        bool leftNegative = left.Length < 0;
        if (right.Length == 0) return left.Clone();
        if (left.Length == 0) return FromWords(right.words.AsSpan(0, right.Count), rightNegative);
        BigNumber result = new();
        if (leftNegative == rightNegative)
        {
            int count = Math.Max(left.Count, right.Count);
            ulong carry = 0;
            for (int i = 0; i < count; i++, carry >>= 32) result.words[i] = (uint)(carry += (ulong)left.words[i] + right.words[i]);
            if (carry != 0) result.words[count++] = (uint)carry;
            result.Length = leftNegative ? -count : count;
            return result;
        }
        bool swap = CompareMagnitude(left, right) < 0;
        (BigNumber large, BigNumber small) = swap ? (right, left) : (left, right);
        long borrow = 0;
        for (int i = 0; i < large.Count; i++)
        {
            long value = (long)large.words[i] - small.words[i] - borrow;
            result.words[i] = (uint)value;
            borrow = value < 0 ? 1 : 0;
        }
        result.Length = (swap ? rightNegative : leftNegative) ? -large.Count : large.Count;
        result.Normalize();
        return result;
    }
}

public sealed partial class BigNumber
{
    /// <summary>Makes a number from little-endian magnitude words and a sign.</summary>
    public static BigNumber FromWords(ReadOnlySpan<uint> magnitude, bool negative)
    {
        BigNumber number = new() { Length = negative ? -magnitude.Length : magnitude.Length };
        magnitude.CopyTo(number.words);
        number.Normalize();
        return number;
    }

    /// <summary>Returns the word holding the bit, masked to that bit (original 0x4B2284).</summary>
    public uint TestBit(int bit) => words[Math.Abs(bit) >> 5] & (1u << bit);

    /// <summary>Counts trailing zero bits as the original does: each full word counts 31, and bit 31 does not end the scan (original 0x4B2530).</summary>
    public int TrailingZeroCount()
    {
        if (Count == 0) return 0;
        int index = 0, bit = 0;
        for (; index < Count; index++)
        {
            uint mask = 1;
            for (bit = 0; bit < 32 && (words[index] & mask) == 0; bit++) mask += mask;
            if (bit < 31) break;
        }
        return bit + index * 31;
    }

    /// <summary>Returns the number with its magnitude shifted left, or right for a negative shift (original 0x4B22AC).</summary>
    public BigNumber ShiftLeft(int shift)
    {
        if (shift < 0) return ShiftRight(-shift);
        BigNumber result = Clone();
        int count = Count, whole = shift >> 5, rest = shift & 31;
        if (shift == 0 || count == 0) return result;
        if (count + whole + 1 > Capacity) throw new OverflowException();
        if (rest == 0)
        {
            Array.Copy(words, 0, result.words, whole, count);
            Array.Clear(result.words, 0, whole);
            result.Length += Length < 0 ? -whole : whole;
            return result;
        }
        int target = count + whole;
        uint carry = 0;
        for (int i = count - 1; i >= 0; i--)
        {
            result.words[target--] = carry | (words[i] >> (32 - rest));
            carry = words[i] << rest;
        }
        for (; target >= 0; target--, carry = 0) result.words[target] = carry;
        result.Length = (result.words[count + whole] != 0 ? count + whole + 1 : count + whole) * Sign;
        return result;
    }

    /// <summary>Returns the number with its magnitude shifted right, or left for a negative shift (original 0x4B23E8).</summary>
    public BigNumber ShiftRight(int shift)
    {
        if (shift < 0) return ShiftLeft(-shift);
        BigNumber result = Clone();
        int count = Count, whole = shift >> 5, rest = shift & 31;
        if (shift == 0 || count == 0) return result;
        if (count <= whole) return new BigNumber();
        int kept = count - whole;
        if (rest == 0)
        {
            Array.Copy(words, whole, result.words, 0, kept);
            Array.Clear(result.words, kept, whole);
            result.Length += Length < 0 ? whole : -whole;
            return result;
        }
        for (int i = 0; i < kept - 1; i++) result.words[i] = (words[whole + i] >> rest) | (words[whole + i + 1] << (32 - rest));
        result.words[kept - 1] = words[count - 1] >> rest;
        Array.Clear(result.words, kept, whole);
        if (result.words[kept - 1] == 0) kept--;
        result.Length = Length > 0 ? kept : -kept;
        return result;
    }

    /// <summary>Returns the product; an operand multiplied by itself is squared (original 0x4B27EC and 0x4B257C).</summary>
    public static BigNumber Multiply(BigNumber left, BigNumber right) =>
        ReferenceEquals(left, right) ? left.Square() : left.Length == 0 || right.Length == 0 ? new BigNumber() : Product(left, right, left.Sign * right.Sign);

    /// <summary>Returns the square, which keeps the sign of the number as the original does (original 0x4B26C8).</summary>
    public BigNumber Square() => IsZero ? Clone() : Product(this, this, Sign);

    private static BigNumber Product(BigNumber left, BigNumber right, int sign)
    {
        int total = left.Count + right.Count;
        if (total > Capacity) throw new OverflowException();
        BigNumber result = new();
        for (int i = 0; i < right.Count; i++)
        {
            ulong carry = 0;
            for (int j = 0; j < left.Count; j++)
            {
                ulong value = (ulong)left.words[j] * right.words[i] + result.words[i + j] + carry;
                result.words[i + j] = (uint)value;
                carry = value >> 32;
            }
            result.words[i + left.Count] = (uint)carry;
        }
        int last = total - 1;
        while (last >= 0 && result.words[last] == 0) last--;
        result.Length = (last + 1) * sign;
        return result;
    }

    private BigNumber Clone()
    {
        BigNumber copy = new() { Length = Length };
        words.CopyTo(copy.words, 0);
        return copy;
    }
}

public sealed partial class BigNumber
{
    /// <summary>True for a number in use whose lowest bit is set (original 0x4B21C4).</summary>
    public bool IsOdd => Length != 0 && (words[0] & 1) != 0;

    private BigNumber Negate() => FromWords(words.AsSpan(0, Count), Length > 0);

    private BigNumber Magnitude() => FromWords(words.AsSpan(0, Count), false);

    /// <summary>Returns the greatest common divisor by the binary method; two zeros give 1 (original 0x4B3064).</summary>
    public static BigNumber GreatestCommonDivisor(BigNumber left, BigNumber right)
    {
        if (left.IsZero) return right.IsZero ? FromInt32(1) : right.Clone();
        if (right.IsZero) return left.Clone();
        BigNumber u = left.Magnitude(), v = right.Magnitude();
        int shift = Math.Min(u.TrailingZeroCount(), v.TrailingZeroCount());
        u = u.ShiftRight(shift);
        v = v.ShiftRight(shift);
        BigNumber t = u.IsOdd ? v.Negate() : u.Clone();
        while (!t.IsZero)
        {
            t = t.ShiftRight(t.TrailingZeroCount());
            if (t.Length > 0)
            {
                u = t;
                t = Subtract(t, v);
            }
            else
            {
                v = t.Negate();
                t = Add(t, u);
            }
        }
        return u.ShiftLeft(shift);
    }

    /// <summary>Raises the value to the exponent under the modulus with Barrett reduction (original 0x4B31CC).</summary>
    public static BigNumber ModPow(BigNumber value, BigNumber exponent, BigNumber modulus)
    {
        BigNumber reciprocal = Divide(FromInt32(1).ShiftLeft(2 * Subtract(modulus, FromInt32(1)).BitLength), modulus);
        BigNumber power = value.Clone(), result = FromInt32(1);
        int bits = exponent.BitLength;
        for (int bit = 0; ;)
        {
            if (exponent.TestBit(bit) != 0) result = Reduce(Multiply(power, result), reciprocal, modulus);
            if (++bit >= bits) return result;
            power = Reduce(power.Square(), reciprocal, modulus);
        }
    }

    private static BigNumber Reduce(BigNumber value, BigNumber reciprocal, BigNumber modulus)
    {
        int bits = reciprocal.BitLength - 1;
        BigNumber rest = value.Magnitude();
        BigNumber estimate = Multiply(reciprocal, rest.ShiftRight(bits - 1)).ShiftRight(bits + 1);
        rest = Subtract(rest, Multiply(modulus, estimate));
        while (Compare(rest, modulus) >= 0) rest = Subtract(rest, modulus);
        return value.Length < 0 ? Add(rest.Negate(), modulus) : rest;
    }

    /// <summary>Finds the inverse of the value under the modulus; false when they share a factor (original 0x4B324C).</summary>
    public static bool TryModInverse(BigNumber value, BigNumber modulus, out BigNumber inverse)
    {
        BigNumber high = value.Clone(), low = modulus.Clone(), previous = new(), current = FromInt32(1);
        int sign = 1;
        for (; !low.IsZero; sign = -sign)
        {
            BigNumber quotient = Divide(high, low), rest = Remainder(high, low);
            (high, low) = (low, rest);
            (current, previous) = (previous, Add(Multiply(previous, quotient), current));
        }
        if (sign < 0) current = Subtract(modulus, current);
        bool found = high.IsOne;
        inverse = found ? Remainder(current, modulus) : value.Clone();
        return found;
    }

    /// <summary>Returns the number plus a signed integer (original 0x4B3500).</summary>
    public BigNumber AddInt32(int value) => IsZero ? FromInt32(value) : Add(FromInt32(value), this);

    /// <summary>The Fermat check of the prime generator: 210 to the exponent under the modulus is 1 (original 0x4B3754).</summary>
    public static bool PassesFermat(BigNumber modulus, BigNumber exponent) => ModPow(FromInt32(210), exponent, modulus).IsOne;
}

public sealed partial class BigNumber
{
    /// <summary>Draws the words of a number of the given bit count; the caller seeds the generator (original 0x4B3698).</summary>
    public static BigNumber Random(DelphiRandom random, int bits, bool setTopBit, bool odd)
    {
        int count = (bits + 31) / 32, top = (bits - 1) % 32;
        BigNumber number = new() { Length = count };
        for (int i = 0; i < count; i++) number.words[i] = random.Next(uint.MaxValue);
        if (top != 0) number.words[count - 1] = (number.words[count - 1] | (setTopBit ? 1u << top : 0)) & (uint.MaxValue >> (31 - top));
        else if (setTopBit) number.words[count - 1] = 1;
        if (odd) number.words[0] |= 1;
        return number;
    }

    /// <summary>One Miller-Rabin round, where minusOne is the number less one and equals odd shifted left by twos (original 0x4B3780).</summary>
    private static bool PassesRound(BigNumber number, BigNumber minusOne, BigNumber witness, BigNumber odd, int twos)
    {
        BigNumber x = ModPow(witness, odd, number);
        if (x.IsOne || Compare(x, minusOne) == 0) return true;
        for (int i = twos - 1; i > 0; i--)
        {
            x = Remainder(x.Square(), number);
            if (Compare(x, minusOne) == 0) return true;
            if (x.IsOne) return false;
        }
        return false;
    }

    /// <summary>The Fermat check followed by up to the given number of Miller-Rabin rounds, at least one (original 0x4B3810).</summary>
    public bool IsProbablePrime(DelphiRandom random, int rounds)
    {
        BigNumber minusOne = AddInt32(-1);
        if (!PassesFermat(this, minusOne)) return false;
        int twos = 1;
        while (minusOne.TestBit(twos) == 0) twos++;
        BigNumber odd = minusOne.ShiftRight(twos);
        bool passed;
        do
        {
            BigNumber witness = Random(random, BitLength, false, false);
            while (Compare(witness, this) >= 0) witness = Subtract(witness, this);
            passed = PassesRound(this, minusOne, witness.AddInt32(1), odd, twos);
        }
        while (passed && --rounds > 0);
        return passed;
    }

    /// <summary>Trial division of a small number (original 0x4B3920).</summary>
    public static bool IsPrime(long value)
    {
        if (value < 3 || (value & 1) == 0) return value == 2;
        for (long divisor = 3; ; divisor += 2)
        {
            long quotient = value / divisor, rest = value - quotient * divisor;
            if (quotient < divisor) return true;
            if (rest == 0) return false;
        }
    }
}

/// <summary>A sign and magnitude integer of up to 1024 little-endian 32-bit words, used by the RSA code.</summary>
public sealed partial class BigNumber
{
    public const int Capacity = 1024;
    private readonly uint[] words = new uint[Capacity];

    /// <summary>The number of words in use, negated for a negative number.</summary>
    public int Length { get; private set; }

    public ReadOnlySpan<uint> Words => words;

    private int Count => Math.Abs(Length);

    public bool IsZero => words.AsSpan(0, Count).IndexOfAnyExcept(0u) < 0;

    public bool IsOne => Length == 1 && words[0] == 1;

    public int Sign => IsZero ? 0 : Length > 0 ? 1 : -1;

    public int BitLength => IsZero ? 0 : (Count - 1) * 32 + 32 - BitOperations.LeadingZeroCount(words[Count - 1]);

    /// <summary>Makes a number from a signed integer (original 0x4B2030).</summary>
    public static BigNumber FromInt32(int value)
    {
        BigNumber number = new();
        if (value == 0) return number;
        number.words[0] = value < 0 ? (uint)-value : (uint)value;
        number.Length = value > 0 ? 1 : -1;
        return number;
    }

    /// <summary>Returns the value of a number of at most one word, wrapping to 32 bits (original 0x4B2068).</summary>
    public int ToInt32() => Count > 1 ? throw new OverflowException() : Length == 0 ? 0 : (Length < 0 ? -1 : 1) * (int)words[0];

    /// <summary>Makes a positive number from little-endian bytes, or big-endian ones when reversed (original 0x4B20C8).</summary>
    public static BigNumber FromBytes(ReadOnlySpan<byte> data, bool reversed)
    {
        int count = (data.Length + 3) / 4;
        if (count > Capacity) throw new OverflowException();
        BigNumber number = new() { Length = data.Length > 0 ? count : -count };
        Span<byte> target = MemoryMarshal.AsBytes(number.words.AsSpan());
        if (reversed) ByteOps.ReverseCopy(data, target);
        else data.CopyTo(target);
        number.Normalize();
        return number;
    }

    /// <summary>Fills the target with the low bytes of the magnitude, in reverse order when asked (original 0x4B216C).</summary>
    public void CopyTo(Span<byte> target, bool reversed)
    {
        ReadOnlySpan<byte> source = MemoryMarshal.AsBytes(words.AsSpan()).Slice(0, target.Length);
        if (reversed) ByteOps.ReverseCopy(source, target);
        else source.CopyTo(target);
    }

    /// <summary>The big-endian hexadecimal digits of a positive number; empty otherwise (original 0x4B39F4).</summary>
    public string ToHex()
    {
        if (Length <= 0) return "";
        byte[] bytes = new byte[Length * 4];
        CopyTo(bytes, true);
        return Convert.ToHexString(bytes);
    }

    /// <summary>Reads hexadecimal digits; unlike the other constructors it keeps leading zero words (original 0x4B3A20).</summary>
    public static BigNumber FromHex(string text)
    {
        BigNumber number = new();
        if (text.Length == 0) return number;
        byte[] bytes = HexText.Decode(text, true);
        if (bytes.Length > Capacity * 4) throw new OverflowException();
        bytes.CopyTo(MemoryMarshal.AsBytes(number.words.AsSpan()));
        number.Length = (bytes.Length + 3) / 4;
        return number;
    }

    private void Normalize()
    {
        int sign = Length < 0 ? -1 : 1, last = Count - 1;
        while (last >= 0 && words[last] == 0) last--;
        Length = (last + 1) * sign;
    }
}
