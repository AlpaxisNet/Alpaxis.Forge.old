using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly string[] OpenExtensions = [".nw", ".graal", ".zelda", ".gmap", ".gani"];

	/// <summary>The folder files are looked for in: the working folder the user chose, or the program's own.</summary>
	public string CurrentPath() => Assets.Workspace != "" ? Assets.Workspace : Host.CurrentFolder;

	/// <summary>The animation document of the active tab, or null.</summary>
	public Doc? ActiveGaniDoc() => Active >= 0 && Active < Docs.Count && Docs[Active] is { Kind: DocKind.Gani, Gani: not null } doc ? doc : null;

	/// <summary>Opens a level or animation from a path as a new tab, or switches to its tab when it is open.</summary>
	public async Task OpenPathAsync(string path)
	{
		var open = Docs.FindIndex(doc => doc.GaniPath == path || (doc.Level is not null && doc.Level.Path == path));
		if (path != "" && open >= 0)
		{
			Active = open;
			return;
		}
		if (GoPath.Ext(path).Equals(".gani", StringComparison.OrdinalIgnoreCase))
		{
			var data = await Storage.ReadAsync(path).ConfigureAwait(true) ?? throw new System.IO.FileNotFoundException(path);
			OpenGani(GoPath.Base(path), data, path);
			return;
		}
		var level = await LevelDocument.OpenAsync(Assets, Art, Storage, path).ConfigureAwait(true) ?? throw new System.IO.FileNotFoundException(path);
		level.CenterView(1100, 700);
		AddLevelTab(level);
	}

	/// <summary>Opens an animation from bytes as a new tab.</summary>
	public void OpenGani(string name, byte[] data, string path)
	{
		var animation = Animation.Parse(data);
		OpenDocument(new Doc { Kind = DocKind.Gani, Title = name, Gani = animation, GaniPath = path, GaniView = NewGaniView(animation) });
	}

	/// <summary>Opens a file the user picked.</summary>
	public async Task OpenFileDataAsync(string name, string path, byte[] data)
	{
		var extension = GoPath.Ext(name).ToLowerInvariant();
		ShowDefaults = false;
		if (path != "" && OpenExtensions.Contains(extension))
		{
			var opened = Docs.Count;
			try
			{
				await OpenPathAsync(path).ConfigureAwait(true);
			}
			catch (Exception failure) when (failure is System.IO.IOException or UnauthorizedAccessException or LevelFormatException)
			{
				_status = "Open failed: " + failure.Message;
				return;
			}
			if (ActiveLevel() is { } level && Docs.Count > opened)
			{
				level.Zoom = 2;
				level.CenterPending = true;
			}
			_status = "Opened " + name;
			return;
		}
		if (extension == ".gani")
		{
			OpenGani(name, data, "");
			_status = "Opened " + name;
			return;
		}
		try
		{
			var level = LevelDocument.Load(Assets, Art, data, name);
			level.Zoom = 2;
			level.CenterPending = true;
			AddLevelTab(level);
			_status = "Opened " + name;
			return;
		}
		catch (LevelFormatException)
		{
		}
		var animation = Animation.Parse(data);
		OpenDocument(new Doc { Kind = DocKind.Gani, Title = name, Gani = animation, GaniView = new GaniView() });
		_status = "Opened " + name;
	}

	private void OpenNativeFile() => Fire(async () =>
	{
		var picked = await Host.PickFileAsync(".nw", ".graal", ".zelda", ".gmap", ".gani", ".npc", ".txt").ConfigureAwait(true);
		if (picked is not null)
			await OpenFileDataAsync(picked.Name, picked.Path, picked.Content).ConfigureAwait(true);
	});

	private string _folderProgress = "";

	private void ChooseWorkingDirectory() => Fire(async () =>
	{
		string? folder;
		try
		{
			folder = await Host.PickFolderAsync(progress =>
			{
				_status = _folderProgress = progress;
				Host.RequestFrame();
			}).ConfigureAwait(true);
		}
		finally
		{
			_folderProgress = "";
		}
		if (string.IsNullOrEmpty(folder))
			return;
		SetWorkingDirectory(folder);
		_status = "Working directory: " + (Host.CanChooseFolder ? folder : GoPath.Base(folder));
	});

	/// <summary>Saves the active document through the system dialog, naming it after the choice.</summary>
	private void SaveAsActive() => Fire(async () =>
	{
		var name = "untitled.nw";
		byte[] data;
		LevelDocument? level = null;
		Doc? gani = null;
		if (ActiveGaniDoc() is { Gani: { } animation } doc)
		{
			gani = doc;
			name = GoPath.Base(doc.Title);
			if (name is "" or "untitled" || name.StartsWith('*'))
				name = "untitled.gani";
			data = !doc.GaniDirty && animation.Raw.Length > 0 ? animation.Raw : animation.Encode();
		}
		else if (ActiveLevel() is { } active)
		{
			level = active;
			if (active.Name != "")
				name = GoPath.Base(active.Name);
			else if (active.Path != "")
				name = GoPath.Base(active.Path);
			name = name.TrimStart('*');
			if (name == "")
				name = "untitled.nw";
			data = active.Data();
		}
		else
		{
			return;
		}
		var saved = await Host.SaveFileAsync(name, data).ConfigureAwait(true);
		if (saved is null)
			return;
		var baseName = GoPath.Base(saved.Name);
		if (level is not null)
		{
			level.Name = baseName;
			level.Path = saved.Path;
			level.Dirty = false;
			SyncDocTitles();
		}
		if (gani is not null)
		{
			gani.Title = baseName;
			gani.GaniPath = saved.Path;
			gani.GaniDirty = saved.Path == "";
		}
		_status = "Saved " + baseName;
	});

	private void SaveActive()
	{
		if (Active >= 0 && Active < Docs.Count && Docs[Active].Kind == DocKind.Motion)
		{
			Fire(SaveMotionSetupAsync);
			return;
		}
		if (ActiveScript(out var scriptOwner) is { } scriptDoc)
		{
			SaveScriptDoc(scriptOwner!, scriptDoc);
			return;
		}
		if (ActiveGaniDoc() is { } gani)
		{
			if (gani.GaniPath == "")
			{
				SaveAsActive();
				return;
			}
			Fire(async () =>
			{
				await SaveGaniDocAsync(gani).ConfigureAwait(true);
				_status = "Saved " + GoPath.Base(gani.GaniPath);
			});
			return;
		}
		var level = ActiveLevel();
		if (level is null)
			return;
		if (level.Path == "")
		{
			SaveAsActive();
			return;
		}
		Fire(async () =>
		{
			await level.SaveAsync(Storage).ConfigureAwait(true);
			_status = "Saved " + level.Name;
			SyncDocTitles();
		});
	}

	private void SaveAll() => Fire(async () =>
	{
		var failed = new List<string>();
		foreach (var doc in Docs.ToList())
		{
			try
			{
				if (doc.Level is { Path: not "" } level)
					await level.SaveAsync(Storage).ConfigureAwait(true);
				else if (doc.Gani is not null && doc.GaniPath != "")
					await SaveGaniDocAsync(doc).ConfigureAwait(true);
			}
			catch (Exception failure) when (failure is System.IO.IOException or UnauthorizedAccessException)
			{
				failed.Add(failure.Message);
			}
		}
		_status = failed.Count > 0 ? "Save failed: " + string.Join("; ", failed) : "Saved all documents";
		SyncDocTitles();
	});

	/// <summary>Writes an animation document to its path.</summary>
	public async Task<byte[]> SaveGaniDocAsync(Doc doc)
	{
		if (doc.Gani is null || doc.GaniPath == "")
			throw new InvalidOperationException("gani has no path");
		var data = !doc.GaniDirty && doc.Gani.Raw.Length > 0 ? doc.Gani.Raw : doc.Gani.Encode();
		await Storage.WriteAsync(doc.GaniPath, data).ConfigureAwait(true);
		doc.GaniDirty = false;
		doc.Title = GoPath.Base(doc.GaniPath);
		return data;
	}

	private void SyncDocTitles()
	{
		foreach (var doc in Docs)
		{
			if (doc.Level is null)
				continue;
			if (doc.Level.Name != "")
			{
				doc.Title = doc.Level.Title;
			}
			else
			{
				doc.Title = doc.Title.TrimStart('*');
				if (doc.Level.Dirty)
					doc.Title = "*" + doc.Title;
			}
		}
	}

	/// <summary>Writes the script of an NPC to a file named after its image.</summary>
	public void ExportNpc()
	{
		var level = ActiveLevel();
		if (level is null)
			return;
		var index = -1;
		if (Selection.Active)
		{
			var (x1, y1, x2, y2) = Selection.Normalized();
			for (var i = 0; i < level.Level.Objects.Count; i++)
			{
				var item = level.Level.Objects[i];
				var at = level.Placed(item);
				if (item.Type == LevelObjectKind.Npc && (int)at.X >= x1 && (int)at.X <= x2 && (int)at.Y >= y1 && (int)at.Y <= y2)
				{
					index = i;
					break;
				}
			}
		}
		if (index < 0)
			index = level.Level.Objects.FindIndex(item => item.Type == LevelObjectKind.Npc);
		if (index < 0)
		{
			_status = "No NPC to export";
			return;
		}
		var npc = level.Level.Objects[index];
		var image = GoPath.Base(npc.Image);
		var extension = GoPath.Ext(image);
		var name = extension == "" ? image : image[..^extension.Length];
		if (name is "" or ".")
			name = "npc";
		var path = GoPath.Join(CurrentPath(), name + ".npc");
		Fire(async () =>
		{
			try
			{
				await Storage.WriteAsync(path, ByteText.Encode(npc.Code)).ConfigureAwait(true);
				_status = "Exported " + GoPath.Base(path);
			}
			catch (Exception failure) when (failure is System.IO.IOException or UnauthorizedAccessException)
			{
				_status = "NPC export failed: " + failure.Message;
			}
		});
	}
}
