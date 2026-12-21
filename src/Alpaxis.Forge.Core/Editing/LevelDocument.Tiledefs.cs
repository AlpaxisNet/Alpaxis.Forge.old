using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Editing;

public sealed partial class LevelDocument
{
	private static readonly Dictionary<string, PixelImage> OverlayCanvases = [];

	[GeneratedRegex(@"addtiledef\s*(?:\(\s*[""']([^""']+)[""']\s*,\s*|([^\s,(]+)\s*,\s*)([^,);]+)\s*,\s*(\d+)", RegexOptions.ECMAScript | RegexOptions.IgnoreCase)]
	private static partial Regex TiledefPattern();

	[GeneratedRegex(@"addtiledef2\s*\(\s*[""']([^""']+)[""']\s*,\s*[""']([^""']+)[""']\s*,\s*(\d+)\s*,\s*(\d+)", RegexOptions.ECMAScript | RegexOptions.IgnoreCase)]
	private static partial Regex Tiledef2Pattern();

	/// <summary>Lists the addtiledef and addtiledef2 calls of the level's NPCs.</summary>
	public List<ScriptTiledef> ScriptTiledefs()
	{
		var name = Name.ToLowerInvariant();
		if (name.EndsWith(".nw", StringComparison.Ordinal))
			name = name[..^3];
		bool Matches(string prefix)
		{
			var lower = prefix.ToLowerInvariant();
			if (lower.EndsWith(".nw", StringComparison.Ordinal))
				lower = lower[..^3];
			return lower is "this.level" or "this.level.name" or "this.gmap" or "this.gmap.name" || name.StartsWith(lower, StringComparison.Ordinal);
		}
		var found = new List<ScriptTiledef>();
		for (var index = 0; index < Level.Objects.Count; index++)
		{
			var item = Level.Objects[index];
			if (item.Type != LevelObjectKind.Npc)
				continue;
			foreach (Match match in TiledefPattern().Matches(item.Code))
			{
				var prefix = match.Groups[3].Value.Trim().Replace("\"", "", StringComparison.Ordinal).Replace("'", "", StringComparison.Ordinal);
				found.Add(new ScriptTiledef { Image = (match.Groups[1].Value + match.Groups[2].Value).Trim(), Prefix = prefix, Visible = true, Object = index, Applies = Matches(prefix) });
			}
			foreach (Match match in Tiledef2Pattern().Matches(item.Code))
			{
				var prefix = match.Groups[2].Value.Trim();
				found.Add(new ScriptTiledef { Image = match.Groups[1].Value.Trim(), Prefix = prefix, Overlay = true, X = GoNumber.Atoi(match.Groups[3].Value), Y = GoNumber.Atoi(match.Groups[4].Value), Visible = true, Object = index, Applies = prefix == "" || Matches(prefix) });
			}
		}
		return found;
	}

	/// <summary>Rebuilds the tileset from the managed and scripted definitions; returns whether a definition took effect and the images that could not be loaded.</summary>
	public (bool Applied, List<string> Missing) ApplyTiledefs()
	{
		var own = _ownTileset;
		if (own == "")
			own = TilesetName;
		if (own == "")
			own = "pics1.png";
		var baseImage = "";
		var overlays = new List<Tiledef>();
		void Add(Tiledef definition)
		{
			if (definition.Overlay)
				overlays.Add(definition);
			else if (baseImage == "")
				baseImage = definition.Image;
		}
		foreach (var definition in Tiledefs)
			if (definition.Visible)
				Add(definition);
		foreach (var definition in ScriptTiledefs())
			if (definition.Applies)
				Add(definition);
		if (baseImage == "" && overlays.Count == 0)
		{
			if (_ownTileset != "")
			{
				TilesetName = own;
				Level.TilesetName = own;
				_ownTileset = "";
				if (Assets.Image(GoPath.Join("images", own)) is { } picture)
					Tileset = picture;
				Touch();
			}
			return (false, []);
		}
		var name = baseImage == "" ? own : baseImage;
		var image = Assets.Image(GoPath.Join("images", name));
		if (image is null)
			return (false, [name]);
		var missing = new List<string>();
		if (overlays.Count > 0)
		{
			var key = new StringBuilder(image.Id.ToString(CultureInfo.InvariantCulture));
			var images = new List<PixelImage>();
			var positions = new List<PointI>();
			foreach (var overlay in overlays)
			{
				var over = Assets.Image(GoPath.Join("images", overlay.Image));
				if (over is null)
				{
					missing.Add(overlay.Image);
					continue;
				}
				images.Add(over);
				positions.Add(new PointI(overlay.X, overlay.Y));
				key.Append('|').Append(over.Id.ToString(CultureInfo.InvariantCulture)).Append(',').Append(overlay.X.ToString(CultureInfo.InvariantCulture)).Append(',').Append(overlay.Y.ToString(CultureInfo.InvariantCulture));
			}
			if (OverlayCanvases.TryGetValue(key.ToString(), out var cached))
			{
				image = cached;
			}
			else
			{
				var canvas = new PixelImage(image.Width, image.Height);
				Compositor.DrawSource(canvas, canvas.Bounds, image, image.Bounds.Min);
				for (var index = 0; index < images.Count; index++)
					Compositor.DrawOver(canvas, RectI.From(0, 0, images[index].Width, images[index].Height).Add(positions[index]), images[index], images[index].Bounds.Min);
				OverlayCanvases[key.ToString()] = canvas;
				image = canvas;
			}
		}
		_ownTileset = own;
		if (baseImage != "")
		{
			TilesetName = baseImage;
			Level.TilesetName = baseImage;
		}
		Tileset = image;
		Touch();
		return (true, missing);
	}
}
