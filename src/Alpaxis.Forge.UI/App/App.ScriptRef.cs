using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Scripts;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

/// <summary>What a row of the reference window's list is.</summary>
internal enum RefRowKind
{
	/// <summary>A heading.</summary>
	Heading,

	/// <summary>A note.</summary>
	Note,

	/// <summary>An error.</summary>
	Error,

	/// <summary>The row that opens the folder list.</summary>
	Folders,

	/// <summary>A function of the reference.</summary>
	Function,

	/// <summary>A line found in a folder.</summary>
	Match,
}

/// <summary>What the right side of the reference window shows.</summary>
internal enum RefDetail
{
	/// <summary>The introduction.</summary>
	Intro,

	/// <summary>A function.</summary>
	Function,

	/// <summary>A file found in a folder.</summary>
	File,

	/// <summary>The list of folders.</summary>
	Folders,
}

/// <summary>One row of the list in the reference window.</summary>
internal sealed record RefRow(RefRowKind Kind, string Label, string Sub = "", RefFunction? Function = null, TextMatch? Match = null);

/// <summary>The state of the reference window.</summary>
internal sealed class ScriptRefState
{
	public bool Open;
	public bool Placed;
	public bool Focus;
	public bool FolderSearch;
	public PointI Pos;
	public PointI Grab;
	public bool Dragging;
	public string Seen = "";
	public DateTime Due;
	public int Run;
	public int FileRun;
	public int Scroll;
	public List<RefRow> Rows = [];
	public List<RefFunction>? Api;
	public bool Loading;
	public bool Failed;
	public RefDetail Detail;
	public RefFunction Function = new();
	public TextMatch Match = new("", 0, "");
	public CodeEditorState? Code;
	public CodeEditorState? Description;
	public CodeEditorState? Folders;
	public string Note = "";
}

public sealed partial class ForgeEditor
{
	private const string ReferenceApi = "https://api.gscript.dev";

	private readonly ScriptRefState _ref = new();

	/// <summary>Opens the reference window and starts a search with what it holds.</summary>
	private void OpenReference()
	{
		_ref.Open = true;
		_ref.Focus = true;
		RunReferenceSearch();
	}

	private CodeEditorState NewReferenceViewer(string code, bool highlight)
	{
		var state = NewCodeState(code, 1.35, 2, 10, "monospace");
		state.LineNumbers = false;
		state.Wrap = highlight;
		if (highlight)
			state.Tokens = ScriptHighlighter.Highlight(code);
		state.ReadOnly = true;
		return state;
	}

	private void ShowReferenceFunction(RefFunction function)
	{
		var s = _ref;
		s.Detail = RefDetail.Function;
		s.Function = function;
		s.Code = null;
		s.Description = new CodeEditorState { Size = 12, LineHeight = 1.2, LineNumbers = false, GutterGap = 0, Wrap = true, ReadOnly = true };
		s.Description.SetText(function.Description);
		if (function.Example != "")
			s.Code = NewReferenceViewer(function.Example, true);
	}

	private void ShowReferenceFile(TextMatch match)
	{
		var s = _ref;
		s.Detail = RefDetail.File;
		s.Match = match;
		s.Code = NewReferenceViewer("Loading...", false);
		s.FileRun++;
		var run = s.FileRun;
		Fire(async () =>
		{
			byte[]? data = null;
			string? failure = null;
			try
			{
				data = await Storage.ReadAsync(match.Path).ConfigureAwait(true);
				if (data is null)
					failure = "open " + match.Path + ": no such file or directory";
			}
			catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException or ArgumentException)
			{
				failure = error.Message;
			}
			if (run != s.FileRun || s.Detail != RefDetail.File)
				return;
			if (failure is not null)
			{
				s.Code = NewReferenceViewer(failure, false);
				return;
			}
			var lines = Encoding.UTF8.GetString(data!).Split('\n');
			var from = Math.Max(0, match.Line - 15);
			var text = new StringBuilder();
			for (var index = from; index < Math.Min(lines.Length, match.Line + 45); index++)
				text.Append(string.Create(CultureInfo.InvariantCulture, $"{index + 1,5}  ")).Append(lines[index].TrimEnd('\r')).Append('\n');
			s.Code = NewReferenceViewer(text.ToString(), false);
		});
	}

	private void ShowReferenceFolders()
	{
		_ref.Detail = RefDetail.Folders;
		_ref.Note = "";
		_ref.Folders = new CodeEditorState { Size = 12, LineHeight = 1.2, LineNumbers = false, GutterGap = 0, Wrap = true };
		_ref.Folders.SetText(string.Join("\n", ScriptFolders));
	}

	private void SaveReferenceFolders()
	{
		var folders = new List<string>();
		foreach (var raw in (_ref.Folders?.Text ?? "").Split('\n'))
		{
			var line = raw.Trim();
			if (line != "" && !folders.Contains(line))
				folders.Add(line);
		}
		ScriptFolders = folders;
		SaveSettings();
		_ref.Note = folders.Count switch
		{
			0 => "No folders are searched.",
			1 => "Saved 1 folder.",
			_ => string.Create(CultureInfo.InvariantCulture, $"Saved {folders.Count} folders."),
		};
		RunReferenceSearch();
	}

	private void RunReferenceSearch()
	{
		var s = _ref;
		s.Run++;
		s.Scroll = 0;
		s.Due = default;
		var query = s.Seen.Trim();
		if (s.FolderSearch)
		{
			RunReferenceFolderSearch(s.Run, query);
			return;
		}
		if (query == "")
		{
			s.Rows = [new RefRow(RefRowKind.Note, "Type a function name or a topic: showimg, timeout, setshape2, string functions, ...")];
			return;
		}
		if (s.Api is not null)
		{
			ShowReferenceMatches(query);
			return;
		}
		s.Rows = [new RefRow(RefRowKind.Note, "Searching...")];
		LoadReference();
	}

	/// <summary>Fetches the function list once for the reference window and the script editors.</summary>
	private void LoadReference()
	{
		var s = _ref;
		if (s.Api is not null || s.Loading || (s.Failed && !s.Open))
			return;
		s.Loading = true;
		Fire(async () =>
		{
			List<RefFunction>? list = null;
			var failed = false;
			try
			{
				list = ScriptReference.Parse(await Host.FetchAsync(ReferenceApi).ConfigureAwait(true));
			}
			catch (Exception error) when (error is InvalidOperationException or JsonException or System.IO.IOException or TaskCanceledException or System.Net.Http.HttpRequestException)
			{
				failed = true;
			}
			s.Loading = false;
			s.Api = list;
			s.Failed = failed;
			if (!s.Open || s.FolderSearch)
				return;
			if (failed)
			{
				s.Rows = [new RefRow(RefRowKind.Heading, "Functions: api.gscript.dev could not be reached"), new RefRow(RefRowKind.Note, "Nothing found.")];
				return;
			}
			RunReferenceSearch();
		});
	}

	private void ShowReferenceMatches(string query)
	{
		var matches = ScriptReference.Search(_ref.Api!, query);
		var rows = new List<RefRow> { new(RefRowKind.Heading, string.Create(CultureInfo.InvariantCulture, $"Functions (api.gscript.dev): {matches.Count}")) };
		foreach (var function in matches.Take(30))
			rows.Add(new RefRow(RefRowKind.Function, function.Signature(), function.Scope, function));
		if (matches.Count == 0)
			rows.Add(new RefRow(RefRowKind.Note, "Nothing found."));
		else if (string.Equals(matches[0].Name, query, StringComparison.OrdinalIgnoreCase))
			ShowReferenceFunction(matches[0]);
		_ref.Rows = rows;
	}

	private void RunReferenceFolderSearch(int run, string query)
	{
		var s = _ref;
		var choose = new RefRow(RefRowKind.Folders, "Choose folders...");
		if (ScriptFolders.Count == 0)
		{
			s.Rows = [choose];
			ShowReferenceFolders();
			return;
		}
		if (query == "")
		{
			s.Rows = [choose];
			return;
		}
		s.Rows = [new RefRow(RefRowKind.Note, "Searching...")];
		var folders = ScriptFolders.ToList();
		var words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
		Fire(async () =>
		{
			var found = new List<RefRow>();
			var failed = new List<RefRow>();
			foreach (var folder in folders)
			{
				List<TextMatch> matches;
				try
				{
					matches = await ScriptSearch.WordsAsync(Storage, folder, words, [], 60 - found.Count).ConfigureAwait(true);
				}
				catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException or ArgumentException)
				{
					failed.Add(new RefRow(RefRowKind.Error, folder + ": " + error.Message));
					continue;
				}
				foreach (var match in matches)
				{
					var parts = match.Path.Replace('\\', '/').Split('/');
					found.Add(new RefRow(RefRowKind.Match, match.Text.Trim(), string.Create(CultureInfo.InvariantCulture, $"{string.Join("/", parts.Skip(Math.Max(0, parts.Length - 2)))}:{match.Line}"), null, match));
				}
				if (found.Count >= 60)
					break;
			}
			if (run != s.Run)
				return;
			s.Rows = [choose, .. failed, .. found];
			if (found.Count == 0)
				s.Rows.Add(new RefRow(RefRowKind.Note, "Nothing found."));
		});
	}
}
