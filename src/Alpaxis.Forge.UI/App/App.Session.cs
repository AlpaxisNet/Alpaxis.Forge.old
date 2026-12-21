using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.UI.App;

/// <summary>One open tab as the session stores it.</summary>
public sealed class SessionTab
{
	/// <summary>The type of the document.</summary>
	[JsonPropertyName("kind")]
	public DocKind Kind { get; set; }

	/// <summary>The title.</summary>
	[JsonPropertyName("title")]
	public string Title { get; set; } = "";

	/// <summary>The file, when the document has one.</summary>
	[JsonPropertyName("path")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
	public string? Path { get; set; }

	/// <summary>The content, for a document that is not read back from its file.</summary>
	[JsonPropertyName("data")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
	public byte[]? Data { get; set; }

	/// <summary>Whether the document has unsaved changes.</summary>
	[JsonPropertyName("dirty")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
	public bool Dirty { get; set; }

	/// <summary>The zoom of a level.</summary>
	[JsonPropertyName("zoom")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
	public double Zoom { get; set; }

	/// <summary>The horizontal pan of a level.</summary>
	[JsonPropertyName("panX")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
	public int PanX { get; set; }

	/// <summary>The vertical pan of a level.</summary>
	[JsonPropertyName("panY")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
	public int PanY { get; set; }
}

/// <summary>The open tabs, stored so that the next start can reopen them.</summary>
public sealed class SessionData
{
	/// <summary>The tabs in order.</summary>
	[JsonPropertyName("tabs")]
	public List<SessionTab> Tabs { get; set; } = [];

	/// <summary>The index of the active tab.</summary>
	[JsonPropertyName("active")]
	public int Active { get; set; }

	/// <summary>Whether play mode was on.</summary>
	[JsonPropertyName("playing")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
	public bool Playing { get; set; }

	/// <summary>The counter that names new documents.</summary>
	[JsonPropertyName("newCounter")]
	public int NewCounter { get; set; }

	/// <summary>The state of the particle emulator.</summary>
	[JsonPropertyName("particle")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public JsonElement? Particle { get; set; }
}

/// <summary>The JSON shape of the session, described at build time.</summary>
[JsonSerializable(typeof(SessionData))]
internal sealed partial class SessionJson : JsonSerializerContext
{
}

public sealed partial class ForgeEditor
{
	private const string SessionStore = "session.json";
	private byte[]? _sessionSaved;
	private int _sessionTabs;
	private int _sessionActive;
	private bool _sessionPlaying;
	private DateTime _sessionAt;
	private bool _resumePlay;
	private bool _sessionRestoring;

	/// <summary>Lets the particle emulator say what to keep of its state; leaves the value alone when it has none.</summary>
	partial void ParticleSnapshot(ref JsonElement? snapshot);

	/// <summary>Gives the particle emulator the state it kept.</summary>
	partial void RestoreParticle(JsonElement snapshot);

	private SessionData SessionSnapshot()
	{
		var session = new SessionData { Playing = PlayMode, NewCounter = NewCounter };
		JsonElement? particle = null;
		ParticleSnapshot(ref particle);
		session.Particle = particle;
		for (var index = 0; index < Docs.Count; index++)
		{
			var doc = Docs[index];
			var tab = new SessionTab { Kind = doc.Kind, Title = doc.Title };
			if (doc.Level is { } level)
			{
				tab.Title = level.Name;
				tab.Path = level.Path == "" ? null : level.Path;
				tab.Dirty = level.Dirty;
				tab.Zoom = level.Zoom;
				tab.PanX = level.PanX;
				tab.PanY = level.PanY;
				if (level.GMap is null || level.Path == "")
					tab.Data = level.Data();
			}
			else if (doc.Gani is { } animation)
			{
				tab.Path = doc.GaniPath == "" ? null : doc.GaniPath;
				tab.Dirty = doc.GaniDirty;
				tab.Data = animation.Encode();
			}
			else if (doc.Kind == DocKind.Motion)
			{
				tab.Data = MotionSetup();
			}
			else if (doc.Kind == DocKind.Script)
			{
				continue;
			}
			if (index == Active)
				session.Active = session.Tabs.Count;
			session.Tabs.Add(tab);
		}
		return session;
	}

	/// <summary>Records the open tabs so the next start can reopen them.</summary>
	public void SaveSession()
	{
		if (_sessionRestoring)
			return;
		var data = JsonSerializer.SerializeToUtf8Bytes(SessionSnapshot(), SessionJson.Default.SessionData);
		if (_sessionSaved is not null && _sessionSaved.AsSpan().SequenceEqual(data))
			return;
		if (Host.WriteStore(SessionStore, data))
			_sessionSaved = data;
	}

	private void FinishSessionFrame(DateTime now)
	{
		if (_resumePlay)
		{
			_resumePlay = false;
			TogglePlay();
		}
		var changed = Docs.Count != _sessionTabs || Active != _sessionActive || PlayMode != _sessionPlaying;
		if (!changed && now - _sessionAt < TimeSpan.FromSeconds(5))
			return;
		_sessionTabs = Docs.Count;
		_sessionActive = Active;
		_sessionPlaying = PlayMode;
		_sessionAt = now;
		SaveSession();
	}

	private void RestoreSession()
	{
		if (Host.ReadStore(SessionStore) is not { Length: > 0 } data)
			return;
		SessionData? session;
		try
		{
			session = JsonSerializer.Deserialize(data, SessionJson.Default.SessionData);
		}
		catch (JsonException)
		{
			return;
		}
		if (session is null)
			return;
		if (session.Particle is { } particle)
			RestoreParticle(particle);
		_sessionRestoring = true;
		Fire(async () =>
		{
			try
			{
				await RestoreTabs(session).ConfigureAwait(true);
			}
			finally
			{
				_sessionRestoring = false;
			}
		});
	}

	private async System.Threading.Tasks.Task RestoreTabs(SessionData session)
	{
		{
			var previous = Docs.ToList();
			var previousActive = Active;
			Docs.Clear();
			Active = -1;
			var active = -1;
			for (var index = 0; index < session.Tabs.Count; index++)
			{
				if (!await RestoreTab(session.Tabs[index]).ConfigureAwait(true))
					continue;
				if (index == session.Active)
					active = Docs.Count - 1;
			}
			if (Docs.Count == 0)
			{
				Docs.AddRange(previous);
				Active = previousActive;
				return;
			}
			Active = active;
			if (active < 0)
				Active = Docs.Count - 1;
			else
				_resumePlay = session.Playing && Docs[active].Level is not null;
			NewCounter = Math.Max(NewCounter, session.NewCounter);
		}
	}

	private async System.Threading.Tasks.Task<bool> RestoreTab(SessionTab tab)
	{
		switch (tab.Kind)
		{
			case DocKind.Level:
				LevelDocument level;
				try
				{
					if (tab.Data is null)
					{
						level = await LevelDocument.OpenAsync(Assets, Art, Storage, tab.Path ?? "").ConfigureAwait(true) ?? throw new System.IO.FileNotFoundException(tab.Path);
					}
					else
					{
						var name = string.IsNullOrEmpty(tab.Path) ? tab.Title : tab.Path;
						level = string.IsNullOrEmpty(tab.Path) && GoPath.Ext(name).Equals(".gmap", StringComparison.OrdinalIgnoreCase) ? LoadBundledLevel(GoPath.Join("levels", name), tab.Data) : LevelDocument.Load(Assets, Art, tab.Data, name);
					}
				}
				catch (Exception failure) when (failure is System.IO.IOException or UnauthorizedAccessException or LevelFormatException or ArgumentException)
				{
					return false;
				}
				level.Path = tab.Path ?? "";
				level.Name = tab.Title;
				level.Dirty = tab.Dirty && tab.Data is not null;
				level.Zoom = tab.Zoom;
				level.PanX = tab.PanX;
				level.PanY = tab.PanY;
				OpenDocument(new Doc { Kind = DocKind.Level, Title = tab.Title, Level = level });
				return true;
			case DocKind.Gani:
				try
				{
					OpenGani(tab.Title.TrimStart('*'), tab.Data ?? [], tab.Path ?? "");
				}
				catch (Exception failure) when (failure is ArgumentException or FormatException or InvalidOperationException)
				{
					return false;
				}
				Docs[^1].Title = tab.Title;
				Docs[^1].GaniDirty = tab.Dirty;
				return true;
			case DocKind.Particle or DocKind.LevelGen or DocKind.GmapGen or DocKind.Setshape or DocKind.Beautify:
				OpenDocument(new Doc { Kind = tab.Kind, Title = tab.Title });
				return true;
			case DocKind.Motion when Host is IMotionHost:
				OpenDocument(new Doc { Kind = tab.Kind, Title = tab.Title });
				if (tab.Data is not null)
					UseMotionSetup(tab.Data);
				return true;
			default:
				return false;
		}
	}
}
