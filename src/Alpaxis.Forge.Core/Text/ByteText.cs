using System;
using System.Collections.Generic;
using System.Text;

namespace Alpaxis.Forge.Text;

/// <summary>Converts file bytes to strings and back without losing any byte: valid UTF-8 becomes text, every other byte becomes a lone low surrogate that encodes back to itself.</summary>
public static class ByteText
{
	private const char EscapeBase = '\uDC00';

	/// <summary>The character a stray byte of 0x80 or more becomes.</summary>
	public static char Escape(byte value) => (char)(EscapeBase + value);

	/// <summary>Decodes bytes; bytes that are not valid UTF-8 are kept as escapes.</summary>
	public static string Decode(ReadOnlySpan<byte> bytes)
	{
		var builder = new StringBuilder(bytes.Length);
		var rest = bytes;
		while (!rest.IsEmpty)
		{
			var status = Rune.DecodeFromUtf8(rest, out var rune, out var consumed);
			if (status == System.Buffers.OperationStatus.Done)
			{
				builder.Append(rune.ToString());
				rest = rest[consumed..];
				continue;
			}
			builder.Append(Escape(rest[0]));
			rest = rest[1..];
		}
		return builder.ToString();
	}

	/// <summary>Encodes a string, turning the escapes back into their bytes.</summary>
	public static byte[] Encode(string text)
	{
		var bytes = new List<byte>(text.Length);
		Span<byte> buffer = stackalloc byte[4];
		for (var index = 0; index < text.Length; index++)
		{
			var character = text[index];
			if (character is >= '\uDC80' and <= '\uDCFF' && (index == 0 || !char.IsHighSurrogate(text[index - 1])))
			{
				bytes.Add((byte)(character - EscapeBase));
				continue;
			}
			if (char.IsHighSurrogate(character) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
			{
				var count = new Rune(character, text[index + 1]).EncodeToUtf8(buffer);
				bytes.AddRange(buffer[..count].ToArray());
				index++;
				continue;
			}
			var single = Rune.TryCreate(character, out var rune) ? rune : Rune.ReplacementChar;
			bytes.AddRange(buffer[..single.EncodeToUtf8(buffer)].ToArray());
		}
		return [.. bytes];
	}
}
