using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Alpaxis.Forge.Desktop;

/// <summary>Plays wave files through the Windows wave output inside the process, each sound mixed with the others.</summary>
internal static class WaveOutput
{
	private const int WaveMapper = -1;
	private const int HeaderDone = 1;
	private const int MostIdle = 8;

	private static readonly int HeaderSize = Marshal.SizeOf<WaveHeader>();
	private static readonly Dictionary<string, Stack<IntPtr>> Idle = [];

	[StructLayout(LayoutKind.Sequential)]
	private struct WaveHeader
	{
		public IntPtr Data;
		public int Length;
		public int Recorded;
		public IntPtr User;
		public int Flags;
		public int Loops;
		public IntPtr Next;
		public IntPtr Reserved;
	}

	[DllImport("winmm.dll")]
	private static extern int waveOutOpen(out IntPtr device, int id, IntPtr format, IntPtr callback, IntPtr instance, int flags);

	[DllImport("winmm.dll")]
	private static extern int waveOutPrepareHeader(IntPtr device, IntPtr header, int size);

	[DllImport("winmm.dll")]
	private static extern int waveOutWrite(IntPtr device, IntPtr header, int size);

	[DllImport("winmm.dll")]
	private static extern int waveOutUnprepareHeader(IntPtr device, IntPtr header, int size);

	[DllImport("winmm.dll")]
	private static extern int waveOutReset(IntPtr device);

	[DllImport("winmm.dll")]
	private static extern int waveOutClose(IntPtr device);

	/// <summary>Starts a sound without waiting for it; a file that is no wave file is ignored.</summary>
	public static void Play(byte[] wav, double rate)
	{
		if (TryRead(wav, out var format, out var start, out var length))
			_ = Task.Run(() => PlayAsync(wav, AtRate(format, rate), start, length));
	}

	/// <summary>Finds the format and the samples of a wave file.</summary>
	internal static bool TryRead(ReadOnlySpan<byte> wav, out byte[] format, out int start, out int length)
	{
		(format, start, length) = ([], 0, 0);
		if (wav.Length < 12 || !wav[..4].SequenceEqual("RIFF"u8) || !wav[8..12].SequenceEqual("WAVE"u8))
			return false;
		for (var at = 12; at + 8 <= wav.Length;)
		{
			var size = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(wav[(at + 4)..]), (uint)(wav.Length - at - 8));
			if (wav.Slice(at, 4).SequenceEqual("fmt "u8) && size >= 16)
			{
				format = new byte[Math.Max(18, size)];
				wav.Slice(at + 8, size).CopyTo(format);
			}
			else if (wav.Slice(at, 4).SequenceEqual("data"u8))
			{
				(start, length) = (at + 8, size);
			}
			at += 8 + size + (size & 1);
		}
		return format.Length > 0 && length > 0;
	}

	private static byte[] AtRate(byte[] format, double rate)
	{
		if (rate is <= 0 or 1)
			return format;
		foreach (var at in new[] { 4, 8 })
			BinaryPrimitives.WriteUInt32LittleEndian(format.AsSpan(at), (uint)Math.Round(BinaryPrimitives.ReadUInt32LittleEndian(format.AsSpan(at)) * rate));
		return format;
	}

	private static async Task PlayAsync(byte[] wav, byte[] format, int start, int length)
	{
		var key = Convert.ToHexString(format);
		var device = Rent(key, format);
		if (device == IntPtr.Zero)
			return;
		var samples = Marshal.AllocHGlobal(length);
		var header = Marshal.AllocHGlobal(HeaderSize);
		Marshal.Copy(wav, start, samples, length);
		Marshal.StructureToPtr(new WaveHeader { Data = samples, Length = length }, header, false);
		var played = waveOutPrepareHeader(device, header, HeaderSize) == 0 && waveOutWrite(device, header, HeaderSize) == 0;
		var limit = DateTime.UtcNow.AddSeconds(length / (double)Math.Max(1u, BinaryPrimitives.ReadUInt32LittleEndian(format.AsSpan(8))) + 5);
		while (played && (Marshal.PtrToStructure<WaveHeader>(header).Flags & HeaderDone) == 0 && DateTime.UtcNow < limit)
			await Task.Delay(15).ConfigureAwait(false);
		var finished = played && (Marshal.PtrToStructure<WaveHeader>(header).Flags & HeaderDone) != 0;
		if (!finished)
			_ = waveOutReset(device);
		_ = waveOutUnprepareHeader(device, header, HeaderSize);
		Return(key, device, finished);
		Marshal.FreeHGlobal(header);
		Marshal.FreeHGlobal(samples);
	}

	private static IntPtr Rent(string key, byte[] format)
	{
		lock (Idle)
			if (Idle.TryGetValue(key, out var idle) && idle.TryPop(out var known))
				return known;
		var described = Marshal.AllocHGlobal(format.Length);
		Marshal.Copy(format, 0, described, format.Length);
		var failed = waveOutOpen(out var device, WaveMapper, described, IntPtr.Zero, IntPtr.Zero, 0) != 0;
		Marshal.FreeHGlobal(described);
		return failed ? IntPtr.Zero : device;
	}

	private static void Return(string key, IntPtr device, bool reusable)
	{
		lock (Idle)
		{
			if (!Idle.TryGetValue(key, out var idle))
				Idle[key] = idle = [];
			if (reusable && idle.Count < MostIdle)
			{
				idle.Push(device);
				return;
			}
		}
		_ = waveOutClose(device);
	}
}
