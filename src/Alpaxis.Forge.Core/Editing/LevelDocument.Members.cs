using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Storage;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Editing;

public sealed partial class LevelDocument
{
	private static (Level Level, List<GMapCell> Cells) NewMapLevel(GMap map)
	{
		var cells = new List<GMapCell>();
		var columns = 0;
		var rows = 0;
		var grid = map.Grid();
		for (var y = 0; y < grid.Count; y++)
		{
			for (var x = 0; x < grid[y].Count; x++)
				if (grid[y][x] != "")
					cells.Add(new GMapCell { Name = grid[y][x], X = x, Y = y });
			columns = Math.Max(columns, grid[y].Count);
			rows = y + 1;
		}
		columns = Math.Max(Math.Max(columns, map.Width), 1);
		rows = Math.Max(Math.Max(rows, map.Height), 1);
		var level = new Level { Width = columns * MemberSize, Height = rows * MemberSize, TilesetName = "pics1.png", SourceFormat = "nw" };
		level.EnsureLayer(2);
		if (map.HasTerrain)
		{
			level.TilesetType = 5;
			level.TilesetName = "picso.png";
		}
		if (map.Tileset() is { Length: > 0 } tileset)
			level.TilesetName = tileset;
		return (level, cells);
	}

	/// <summary>Reads the member levels not loaded yet from beside the map, or else by file name from the working folder.</summary>
	public async Task LoadMembersAsync(IForgeStorage storage, CancellationToken cancel = default)
	{
		if (GMap is null || Path == "")
			return;
		var found = new Dictionary<string, string>();
		var contents = new Dictionary<string, Level>();
		var fresh = !Members.Any(member => member.Level is not null);
		foreach (var member in Members.Where(member => member.Level is null))
		{
			var path = GoPath.Join(GoPath.Dir(Path), member.File());
			if (!await storage.ExistsAsync(path, cancel).ConfigureAwait(false) && Assets.TryFindWorkspaceFile(member.File(), out var indexed))
				path = indexed;
			var data = await storage.ReadAsync(path, cancel).ConfigureAwait(false);
			if (data is null)
				continue;
			try
			{
				contents[member.Name] = LevelFormat.Decode(data, path);
				found[member.Name] = path;
			}
			catch (LevelFormatException)
			{
			}
		}
		Merge(member => contents.GetValueOrDefault(member.Name));
		var firstLoaded = Members.FindIndex(member => member.Level is not null);
		if (fresh && firstLoaded >= 0 && GMap.Tileset() == "" && !GMap.HasTerrain && Members[firstLoaded].Level is { } sub && sub.TilesetName != TilesetName)
		{
			TilesetName = sub.TilesetName;
			Level.TilesetName = sub.TilesetName;
			TilesetType = sub.TilesetType;
			Level.TilesetType = sub.TilesetType;
			LoadTileset();
		}
		for (var index = 0; index < Members.Count; index++)
		{
			var member = Members[index];
			if (found.TryGetValue(member.Name, out var path) && path != "")
			{
				member.Path = path;
				member.Saved = LevelFormat.Encode(Member(index)!);
			}
		}
		_source = Path;
	}

	/// <summary>Cuts one loaded member level out of the merged map level; null when it is not loaded.</summary>
	public Level? Member(int index)
	{
		if (index < 0 || index >= Members.Count || Members[index].Level is null)
			return null;
		var member = Members[index];
		var sub = member.Level!.ShallowCopy();
		sub.Width = MemberSize;
		sub.Height = MemberSize;
		sub.TilesetName = Level.TilesetName;
		sub.Layers = [];
		sub.Objects = [];
		var originX = member.X * MemberSize;
		var originY = member.Y * MemberSize;
		for (var layer = 0; layer < Level.Layers.Count; layer++)
		{
			sub.EnsureLayer(layer);
			for (var y = 0; y < MemberSize; y++)
				for (var x = 0; x < MemberSize; x++)
					sub.SetTile(layer, x, y, Level.GetTile(layer, originX + x, originY + y));
		}
		foreach (var item in Level.Objects)
		{
			if (Owner(item) != index)
				continue;
			var moved = item.Clone();
			moved.X -= originX;
			moved.Y -= originY;
			sub.AddObject(moved);
		}
		return sub;
	}

	private void Merge(Func<GMapCell, Level?> load)
	{
		for (var index = 0; index < Members.Count; index++)
		{
			var member = Members[index];
			if (member.Level is not null)
				continue;
			var sub = load(member);
			if (sub is null)
				continue;
			member.Level = sub;
			for (var layer = 0; layer < Math.Min(3, sub.Layers.Count); layer++)
			{
				for (var y = 0; y < MemberSize; y++)
				{
					for (var x = 0; x < MemberSize; x++)
					{
						var tile = sub.GetTile(layer, x, y);
						if (tile >= 0)
							Level.SetTile(layer, member.X * MemberSize + x, member.Y * MemberSize + y, tile);
					}
				}
			}
			foreach (var item in sub.Objects)
			{
				var placed = item.Clone();
				placed.X += member.X * MemberSize;
				placed.Y += member.Y * MemberSize;
				placed.Home = index + 1;
				placed.HomeX = placed.X;
				placed.HomeY = placed.Y;
				Level.AddObject(placed);
			}
		}
		Touch();
	}

	private int Owner(LevelObject item)
	{
		if (item.Home > 0 && item.X == item.HomeX && item.Y == item.HomeY)
			return item.Home - 1;
		for (var index = 0; index < Members.Count; index++)
		{
			var member = Members[index];
			var x = item.X - member.X * MemberSize;
			var y = item.Y - member.Y * MemberSize;
			if (member.Level is not null && x >= 0 && x < MemberSize && y >= 0 && y < MemberSize)
				return index;
		}
		return item.Home - 1;
	}

	private async Task<byte[]> SaveMapAsync(IForgeStorage storage, CancellationToken cancel)
	{
		var members = Members.Select(member => member.Copy()).ToList();
		var saved = Members;
		Members = members;
		try
		{
			for (var index = 0; index < members.Count; index++)
			{
				var member = members[index];
				var sub = Member(index);
				if (sub is null)
					continue;
				var data = LevelFormat.Encode(sub);
				var target = GoPath.Join(GoPath.Dir(Path), member.File());
				if (Path == _source && member.Path != "")
				{
					if (member.Saved is not null && data.AsSpan().SequenceEqual(member.Saved))
						continue;
					target = member.Path;
				}
				await storage.WriteAsync(target, data, cancel).ConfigureAwait(false);
				member.Path = target;
				member.Saved = data;
			}
			var map = GMap!.SaveText();
			var old = await storage.ReadAsync(Path, cancel).ConfigureAwait(false);
			if (old is null || !old.AsSpan().SequenceEqual(map))
				await storage.WriteAsync(Path, map, cancel).ConfigureAwait(false);
			_source = Path;
			Dirty = false;
			return map;
		}
		catch
		{
			Members = saved;
			throw;
		}
	}
}
