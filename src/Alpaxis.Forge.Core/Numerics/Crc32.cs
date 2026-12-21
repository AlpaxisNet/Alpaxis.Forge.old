using System;
using System.Linq;

namespace Alpaxis.Forge.Numerics;

/// <summary>The CRC-32 checksum used by PNG and ZIP files.</summary>
public static class Crc32
{
	private static readonly uint[] Table = [.. Enumerable.Range(0, 256).Select(start => Enumerable.Range(0, 8).Aggregate((uint)start, (value, _) => (value & 1) != 0 ? 0xedb88320 ^ (value >> 1) : value >> 1))];

	/// <summary>The checksum of the data.</summary>
	public static uint Of(ReadOnlySpan<byte> data)
	{
		var crc = 0xffffffffu;
		foreach (var value in data)
			crc = Table[(crc ^ value) & 0xff] ^ (crc >> 8);
		return ~crc;
	}
}
