using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.Assets;

/// <summary>Finds and decodes the program's data files, and the files of the folder the user works in; keeps what it decoded.</summary>
/// <param name="data">The program's own data files.</param>
public sealed class AssetCatalog(IAssetSource data)
{
	private const int WorkspaceLimit = 50000;
	private static readonly TimeSpan MissingMemory = TimeSpan.FromSeconds(5);

	private readonly object _lock = new();
	private readonly Dictionary<string, PixelImage> _images = [];
	private readonly Dictionary<string, (string Error, DateTime At)> _missing = [];
	private readonly Dictionary<string, GifAnimation?> _gifs = [];
	private readonly Dictionary<(string Name, int Size, Rgba Color, bool Tinted), PixelImage?> _icons = [];
	private readonly Dictionary<string, byte[]> _customImages = [];
	private readonly Dictionary<string, DateTime> _watched = [];
	private string _workspace = "";
	private Dictionary<string, string>? _workspaceIndex;
	private List<string> _workspaceFiles = [];
	private bool _cacheRead;

	/// <summary>The folder whose files are searched by name when the program's data has none; empty for none.</summary>
	public string Workspace
	{
		get
		{
			lock (_lock)
				return _workspace;
		}
	}

	/// <summary>Where the list of the workspace files is kept between runs; null keeps none.</summary>
	public FileNameCache? Cache { get; set; }

	/// <summary>The time source, replaceable for tests.</summary>
	public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

	/// <summary>Reads a file of the program's data, else the workspace file of that name, or null.</summary>
	public byte[]? Read(string name) => data.Read(Normalize(name)) ?? ReadWorkspace(name);

	/// <summary>Lists the files of a data folder and of the workspace folders with that path.</summary>
	public IReadOnlyList<string> ListFiles(string folder)
	{
		folder = Normalize(folder).TrimEnd('/');
		var suffix = "/" + folder;
		var found = data.ListFiles(folder).ToList();
		foreach (var file in WorkspaceFiles())
		{
			var parent = Path.GetDirectoryName(file)?.Replace('\\', '/') ?? "";
			if (folder != "" && parent.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
				found.Add(folder + "/" + Path.GetFileName(file));
		}
		return [.. found.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal)];
	}

	/// <summary>Lists the image files of a data folder.</summary>
	public List<string> ListImages(string folder) => [.. ListFiles(folder).Where(file => Path.GetExtension(file).ToLowerInvariant() is ".png" or ".gif" or ".jpg" or ".jpeg" or ".bmp").Order(StringComparer.Ordinal)];

	/// <summary>The font file bytes of a bundled font.</summary>
	public byte[]? FontData(string name) => Read("fonts/" + name);

	/// <summary>The names of the bundled font files, sorted.</summary>
	public List<string> FontNames() => [.. ListFiles("fonts").Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];

	/// <summary>The bundled change log text.</summary>
	public byte[]? Changelog() => Read("changelog.json");

	/// <summary>Chooses the folder whose files resolve by name; an empty name clears it.</summary>
	public void SetWorkspace(string folder)
	{
		lock (_lock)
		{
			_workspace = folder;
			_workspaceIndex = null;
			_workspaceFiles = [];
			_watched.Clear();
			_images.Clear();
			_gifs.Clear();
		}
		ForgetImages("");
	}

	/// <summary>Makes data resolve under a file name; null removes it.</summary>
	public void SetCustomImage(string name, byte[]? content)
	{
		lock (_lock)
		{
			if (content is null)
				_customImages.Remove(name.ToLowerInvariant());
			else
				_customImages[name.ToLowerInvariant()] = content;
		}
		ForgetImages(name);
	}

	/// <summary>The path of the workspace file with the file name of the given path, if there is one.</summary>
	public bool TryFindWorkspaceFile(string name, out string found)
	{
		lock (_lock)
		{
			found = "";
			if (_workspace == "")
				return false;
			EnsureWorkspaceIndex();
			return _workspaceIndex!.TryGetValue(Path.GetFileName(Normalize(name)).ToLowerInvariant(), out found!);
		}
	}

	/// <summary>Reads a file of the workspace by name; null when it is not there.</summary>
	public byte[]? ReadWorkspace(string name)
	{
		var normal = Normalize(name);
		lock (_lock)
		{
			if (_customImages.TryGetValue(Path.GetFileName(normal).ToLowerInvariant(), out var custom))
				return custom;
		}
		if (!TryFindWorkspaceFile(normal, out var found))
			return null;
		var stamp = File.GetLastWriteTimeUtc(found);
		var content = TryReadFile(found);
		lock (_lock)
			_watched[found] = content is null ? default : stamp;
		return content;
	}

	/// <summary>Reads a file; null when another program holds it or it is gone.</summary>
	public static byte[]? TryReadFile(string path)
	{
		try
		{
			return File.ReadAllBytes(path);
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	/// <summary>Forgets the workspace files read so far whose modified time changed, and returns their file names.</summary>
	public List<string> PollChanges()
	{
		List<KeyValuePair<string, DateTime>> watched;
		lock (_lock)
			watched = [.. _watched];
		var changed = new List<string>();
		foreach (var (path, stamp) in watched)
		{
			var now = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : stamp;
			if (now == stamp)
				continue;
			var name = Path.GetFileName(path);
			lock (_lock)
			{
				_watched[path] = now;
				foreach (var key in _gifs.Keys.Where(key => string.Equals(Path.GetFileName(key), name, StringComparison.OrdinalIgnoreCase)).ToList())
					_gifs.Remove(key);
			}
			ForgetImages(name);
			changed.Add(name);
		}
		return changed;
	}

	/// <summary>Every file below the workspace folder.</summary>
	public List<string> WorkspaceFiles()
	{
		lock (_lock)
		{
			if (_workspace == "")
				return [];
			EnsureWorkspaceIndex();
			return [.. _workspaceFiles];
		}
	}

	/// <summary>Drops the decoded pictures with a file name so they load again; an empty name drops only the memory of misses.</summary>
	public void ForgetImages(string name)
	{
		lock (_lock)
		{
			_missing.Clear();
			foreach (var key in _images.Keys.ToList())
				if (name != "" && string.Equals(Path.GetFileName(key), name, StringComparison.OrdinalIgnoreCase))
					_images.Remove(key);
		}
	}

	/// <summary>Decodes and keeps a picture; a path without an extension resolves to the first matching file. Null when there is none.</summary>
	public PixelImage? Image(string name)
	{
		name = Normalize(name);
		lock (_lock)
		{
			if (_images.TryGetValue(name, out var cached))
				return cached;
			if (_missing.TryGetValue(name, out var miss) && Clock() - miss.At < MissingMemory)
				return null;
		}
		var extension = Path.GetExtension(name).ToLowerInvariant();
		var candidates = extension == "" ? new[] { name + ".png", name + ".gif", name + ".jpg", name + ".bmp" } : extension == ".png" ? [name, Path.ChangeExtension(name, ".gif")] : [name];
		foreach (var candidate in candidates)
		{
			var bytes = data.Read(candidate) ?? ReadWorkspace(candidate);
			if (bytes is null)
				continue;
			var picture = ImageCodec.Decode(bytes);
			if (picture is null)
				continue;
			picture.Retained = true;
			lock (_lock)
			{
				_images[name] = picture;
				_missing.Remove(name);
			}
			return picture;
		}
		lock (_lock)
			_missing[name] = ($"image \"{name}\" not found", Clock());
		return null;
	}

	/// <summary>Tells whether a picture exists.</summary>
	public bool ImageExists(string name) => Image(name) is not null;

	/// <summary>The bundled application icon, or a blank 32 by 32 picture.</summary>
	public PixelImage Favicon() => Image("favicon.png") ?? new PixelImage(32, 32);

	/// <summary>Decodes an animated GIF with its frames composited.</summary>
	public GifAnimation? Gif(string name)
	{
		name = Normalize(name);
		lock (_lock)
		{
			if (_gifs.TryGetValue(name, out var cached))
				return cached;
		}
		var bytes = data.Read(name) ?? ReadWorkspace(name);
		var frames = bytes is null ? [] : ImageCodec.DecodeAnimation(bytes);
		foreach (var (frame, _) in frames)
			frame.Retained = true;
		var animation = frames.Count == 0 ? null : new GifAnimation([.. frames.Select(frame => frame.Frame)], [.. frames.Select(frame => frame.DelayMilliseconds)]);
		lock (_lock)
			_gifs[name] = animation;
		return animation;
	}

	/// <summary>Tells whether a name is a GIF file.</summary>
	public static bool IsGif(string name) => name.EndsWith(".gif", StringComparison.OrdinalIgnoreCase);

	/// <summary>A bundled icon scaled to a square size; null when it does not exist.</summary>
	public PixelImage? Icon(string name, int size)
	{
		size = Math.Max(1, size);
		var key = (name, size, default(Rgba), false);
		lock (_lock)
		{
			if (_icons.TryGetValue(key, out var cached))
				return cached;
		}
		var baseName = Path.GetFileName(name.Replace('\\', '/'));
		if (baseName.EndsWith(".svg", StringComparison.Ordinal))
			baseName = baseName[..^4];
		PixelImage? scaled = null;
		if (data.Read("icons-png/" + baseName + ".png") is { } bytes && ImageCodec.Decode(bytes) is { } source)
			scaled = ScaleNearest(source, size, size);
		if (scaled is not null)
			scaled.Retained = true;
		lock (_lock)
			_icons[key] = scaled;
		return scaled;
	}

	/// <summary>A bundled icon whose colour is replaced and whose shape is kept.</summary>
	public PixelImage? IconTinted(string name, int size, Rgba color)
	{
		color = color with { A = 0 };
		var key = (name, size, color, true);
		lock (_lock)
		{
			if (_icons.TryGetValue(key, out var cached))
				return cached;
		}
		var source = Icon(name, size);
		if (source is null)
			return null;
		var tinted = new PixelImage(source.Width, source.Height, new byte[source.Width * source.Height * 4], true);
		for (var y = 0; y < source.Height; y++)
		{
			for (var x = 0; x < source.Width; x++)
			{
				var offset = (y * source.Width + x) * 4;
				var alpha = source.Pixels[offset + 3];
				tinted.Pixels[offset] = (byte)((ushort)(color.R * alpha) / 255);
				tinted.Pixels[offset + 1] = (byte)((ushort)(color.G * alpha) / 255);
				tinted.Pixels[offset + 2] = (byte)((ushort)(color.B * alpha) / 255);
				tinted.Pixels[offset + 3] = alpha;
			}
		}
		tinted.Retained = true;
		lock (_lock)
			_icons[key] = tinted;
		return tinted;
	}

	/// <summary>Scales a picture to a size taking the nearest source pixel of each destination pixel.</summary>
	public static PixelImage ScaleNearest(PixelImage source, int width, int height) => ScaleNearest(source, source.Bounds, width, height);

	/// <summary>Scales a part of a picture to a size taking the nearest source pixel of each destination pixel.</summary>
	public static PixelImage ScaleNearest(PixelImage source, Alpaxis.Forge.Geometry.RectI part, int width, int height)
	{
		var result = new PixelImage(width, height, new byte[width * height * 4], true);
		for (var y = 0; y < height; y++)
		{
			var sourceY = (int)((2UL * (ulong)y + 1) * (ulong)part.Dy / (2UL * (ulong)height));
			for (var x = 0; x < width; x++)
			{
				var sourceX = (int)((2UL * (ulong)x + 1) * (ulong)part.Dx / (2UL * (ulong)width));
				result.Set(x, y, source.At(part.Min.X + sourceX, part.Min.Y + sourceY));
			}
		}
		return result;
	}

	private static string Normalize(string name)
	{
		name = name.Replace('\\', '/').TrimStart('/');
		return name.StartsWith("data/", StringComparison.Ordinal) ? name[5..] : name;
	}

	private void EnsureWorkspaceIndex()
	{
		if (_workspaceIndex is not null)
			return;
		var kept = _cacheRead ? null : Cache?.Load(_workspace);
		_cacheRead = true;
		UseWorkspaceFiles(kept is { Count: > 0 } ? [.. kept.Select(entry => entry.File)] : ScanFolder(_workspace));
		if (Cache is { } cache && Directory.Exists(_workspace))
			new Thread(() => RefreshCache(cache, _workspace, _workspaceFiles, kept is { Count: > 0 })) { IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();
	}

	private void UseWorkspaceFiles(List<string> files)
	{
		_workspaceFiles = files;
		_workspaceIndex = [];
		foreach (var file in files)
			_workspaceIndex.TryAdd(Path.GetFileName(file).ToLowerInvariant(), file);
	}

	/// <summary>Looks at the folder again when its list came from the cache, then writes the cache.</summary>
	private void RefreshCache(FileNameCache cache, string folder, List<string> files, bool scan)
	{
		bool Current()
		{
			lock (_lock)
				return _workspaceFiles == files;
		}
		try
		{
			if (scan)
			{
				var found = ScanFolder(folder);
				lock (_lock)
				{
					if (_workspaceFiles != files)
						return;
					UseWorkspaceFiles(found);
				}
				if (!found.SequenceEqual(files))
					ForgetImages("");
				files = found;
			}
			cache.Save(folder, files, Current);
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException)
		{
			return;
		}
	}

	private static List<string> ScanFolder(string root)
	{
		var files = new List<string>();
		if (!Directory.Exists(root))
			return files;
		var pending = new Stack<string>();
		pending.Push(root);
		while (pending.Count > 0 && files.Count < WorkspaceLimit)
		{
			var folder = pending.Pop();
			foreach (var entry in Directory.EnumerateFileSystemEntries(folder).Order(StringComparer.Ordinal))
			{
				if (Directory.Exists(entry))
				{
					if (!Path.GetFileName(entry).StartsWith('.'))
						pending.Push(entry);
					continue;
				}
				if (files.Count >= WorkspaceLimit)
					break;
				files.Add(entry);
			}
		}
		return files;
	}
}
