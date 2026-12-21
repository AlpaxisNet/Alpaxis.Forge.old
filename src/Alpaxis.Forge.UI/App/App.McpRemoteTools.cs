using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Mcp;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const int McpRcDisabled = -32001;
	private const int McpRcDeclined = -32002;
	private const int McpRcOutOfScope = -32003;
	private const int McpRcUnavailable = -32602;
	private const int McpRcMaxDownloads = 200;
	private const int McpRcMaxReadBytes = 8 * 1024 * 1024;
	private const string McpRcStagePrefix = "forge-upload-";
	private const string McpRcStageMarker = ".forge-upload";

	private static readonly TimeSpan McpRcWait = TimeSpan.FromMinutes(16);

	private static readonly Dictionary<string, string> McpRcPermissions = new() { ["read"] = "\"Allow read-only tools\"", ["write"] = "\"Allow file and script writes\"", ["server"] = "\"Allow server and game mutations\"" };

	private static readonly Regex McpRcToolRe = new(@"^rc_[a-z0-9_]+\z", RegexOptions.CultureInvariant);

	private static readonly Regex McpRcDriveRe = new(@"^[A-Za-z]:", RegexOptions.CultureInvariant);

	private static readonly Regex McpRcLevelRe = new(@"\.(nw|graal|zelda)\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

	/// <summary>What Remote Control answered to a call.</summary>
	/// <param name="Raw">The result as it came, or an empty one.</param>
	/// <param name="Text">The text parts of the result, joined.</param>
	/// <param name="Code">The error code of a refusal, or 0.</param>
	/// <param name="Error">The message for the agent when the call failed, else empty.</param>
	private sealed record McpRcAnswer(JsonNode Raw, string Text, int Code, string Error)
	{
		/// <summary>The text of the answer read as JSON, or null when it is none.</summary>
		public JsonNode? Json()
		{
			try
			{
				return JsonNode.Parse(Text);
			}
			catch (JsonException)
			{
				return null;
			}
		}
	}

	/// <summary>A file on its way to a server.</summary>
	private sealed class McpRcFile
	{
		/// <summary>The local path.</summary>
		public string Path { get; init; } = "";

		/// <summary>The file name.</summary>
		public string Name { get; init; } = "";

		/// <summary>The size in bytes.</summary>
		public long Size { get; init; }

		/// <summary>The server folder it goes to.</summary>
		public string Folder { get; set; } = "";

		/// <summary>The server path it goes to.</summary>
		public string To { get; set; } = "";

		/// <summary>What would happen or happened to it.</summary>
		public string State { get; set; } = "";

		/// <summary>A remark about it.</summary>
		public string Message { get; set; } = "";

		/// <summary>Describes the file for a result.</summary>
		public SortedDictionary<string, object?> Describe()
		{
			var output = McpAppMap();
			output["file"] = McpAppSlash(Path);
			output["to"] = To;
			output["bytes"] = Size;
			output["outcome"] = State;
			if (Message != "")
				output["message"] = Message;
			return output;
		}
	}

	/// <summary>A server folder an account may write to, with the pattern of names it takes.</summary>
	/// <param name="Folder">The folder, ending in a slash.</param>
	/// <param name="Names">The pattern of file names.</param>
	private sealed record McpRcFolder(string Folder, string Names);

	/// <summary>Explains a refusal of Remote Control in the words the agent needs.</summary>
	private static string McpRcExplain(string tool, int code, string message)
	{
		if (code == McpRcDisabled)
			return string.Format(CultureInfo.InvariantCulture, "{0}: {1}. Only the user can turn it on: \"Enable local MCP integration\" in Remote Control under Options > MCP.", tool, message);
		if (code == McpRcDeclined)
			return string.Format(CultureInfo.InvariantCulture, "The request was declined in Remote Control ({0}: {1}). Nothing was changed. Do not repeat it or try another way round: tell the user and ask what they want.", tool, message);
		if (code == McpRcOutOfScope)
			return string.Format(CultureInfo.InvariantCulture, "{0}: {1}. Remote Control only lets agents work on the server named in its MCP options.", tool, message);
		if (code == McpRcUnavailable && message.Contains("unavailable or disabled by mcp scope", StringComparison.OrdinalIgnoreCase))
			return string.Format(CultureInfo.InvariantCulture, "{0}: {1}. The tool exists only while its permission is ticked in Remote Control under Options > MCP, which only the user can do; remote_status lists the tools that are available.", tool, message);
		return tool + ": " + message;
	}

	/// <summary>Runs one of Remote Control's tools; a failure is in the answer, not thrown.</summary>
	private async Task<McpRcAnswer> McpRcTry(string tool, JsonNode? arguments)
	{
		if (McpServerOfHost is null)
			throw McpToolError.Failf("The Remote Control bridge is not running.");
		var encoded = (arguments ?? new JsonObject()).ToJsonString();
		using var cancel = new CancellationTokenSource(McpRcWait);
		JsonNode? reply;
		try
		{
			reply = JsonNode.Parse(await McpServerOfHost.RemoteCallJsonAsync(tool, encoded, cancel.Token).ConfigureAwait(true));
		}
		catch (JsonException)
		{
			throw McpToolError.Failf("{0}: Remote Control gave an unreadable answer.", tool);
		}
		if (reply is JsonObject { } body && body["error"] is JsonObject error)
		{
			var code = McpAppInt(error["code"]);
			return new McpRcAnswer(new JsonObject { ["content"] = new JsonArray() }, "", code, McpRcExplain(tool, code, McpAppIsString(error["message"]) ? error["message"]!.GetValue<string>() : ""));
		}
		var raw = (reply as JsonObject)?["result"] as JsonObject ?? new JsonObject { ["content"] = new JsonArray() };
		var texts = new List<string>();
		if (raw["content"] is JsonArray content)
		{
			foreach (var part in content)
			{
				if (part is JsonObject entry && McpAppText(entry["type"]) == "text" && McpAppIsString(entry["text"]))
					texts.Add(entry["text"]!.GetValue<string>());
			}
		}
		var text = string.Join('\n', texts);
		if (raw["isError"] is JsonValue flag && flag.TryGetValue<bool>(out var failed) && failed)
			return new McpRcAnswer(raw, text, 0, tool + ": " + McpAppDefault(text, "Remote Control reported a failure"));
		return new McpRcAnswer(raw, text, 0, "");
	}

	/// <summary>Runs one of Remote Control's tools and throws when it fails.</summary>
	private async Task<McpRcAnswer> McpRc(string tool, JsonNode? arguments)
	{
		var answer = await McpRcTry(tool, arguments).ConfigureAwait(true);
		if (answer.Error != "")
			throw new McpToolError(answer.Error);
		return answer;
	}

	/// <summary>Checks that the bridge is on and reaches Remote Control.</summary>
	private async Task<McpRemoteStatus> McpRcBridge()
	{
		if (McpServerOfHost is null)
			throw McpToolError.Failf("The Remote Control bridge is not running.");
		var status = await McpServerOfHost.RemoteStatusAsync(true).ConfigureAwait(true);
		if (!status.Enabled)
			throw McpToolError.Failf("The Remote Control bridge is turned off. Only the user can turn it on: in Forge, the MCP button in the title bar, under Remote Control.");
		if (!status.Connected)
			throw McpToolError.Failf("Remote Control cannot be reached: {0}.", McpAppDefault(status.Error, "it did not answer"));
		return status;
	}

	/// <summary>Checks that Remote Control offers a tool.</summary>
	private static void McpRcNeed(McpRemoteStatus status, string tool, string permission)
	{
		if (!status.Tools.Contains(tool))
			throw McpToolError.Failf("Remote Control does not offer {0}. The user has to tick {1} in Remote Control under Options > MCP.", tool, McpRcPermissions[permission]);
	}

	/// <summary>Chooses the server a call is about.</summary>
	private async Task<string> McpRcPickServer(string server)
	{
		var answer = await McpRc("rc_list_connections", null).ConfigureAwait(true);
		var connections = (answer.Json() as JsonArray)?.Select(McpAppText).ToList() ?? [];
		if (connections.Count == 0)
			throw McpToolError.Failf("Remote Control is not connected to a server. The user connects in Remote Control (or rc_connect_server, when the Login permission is ticked).");
		if (server != "")
		{
			var found = connections.FindIndex(name => string.Equals(name, server, StringComparison.OrdinalIgnoreCase));
			if (found >= 0)
				return connections[found];
			throw McpToolError.Failf("Remote Control is not connected to \"{0}\". Connected: {1}.", server, string.Join(", ", connections));
		}
		if (connections.Count > 1)
			throw McpToolError.Failf("Remote Control is connected to several servers: {0}. Say which one with server.", string.Join(", ", connections));
		return connections[0];
	}

	/// <summary>Writes a path with forward slashes.</summary>
	private static string McpRcSlashes(string value) => value.Replace('\\', '/');

	/// <summary>Whether a server path could escape its folder or name a drive.</summary>
	private static bool McpRcUnsafe(string value)
	{
		var name = McpRcSlashes(value).TrimStart('/');
		return McpRcDriveRe.IsMatch(name) || name.Split('/').Any(part => part.EndsWith('.') || part.EndsWith(' ') || part.Contains(':', StringComparison.Ordinal));
	}

	/// <summary>A server folder name with a slash at its end.</summary>
	private static string McpRcFolderName(string value) => McpRcSlashes(value).Trim('/') + "/";

	/// <summary>Whether a file name fits a pattern with * and ? in it.</summary>
	private static bool McpRcWildcard(string pattern, string name)
	{
		var expression = Regex.Escape(pattern).Replace("\\*", ".*", StringComparison.Ordinal).Replace("\\?", ".", StringComparison.Ordinal);
		return Regex.IsMatch(name, "^" + expression + "\\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
	}

	/// <summary>Chooses the server folder a file goes to.</summary>
	private static string McpRcDestination(string name, List<McpRcFolder> folders, string wanted)
	{
		var listed = McpAppDefault(string.Join(", ", folders.Select(folder => folder.Folder + folder.Names)), "nothing");
		if (wanted != "")
		{
			var folder = McpRcFolderName(wanted);
			foreach (var entry in folders)
			{
				if (string.Equals(entry.Folder, folder, StringComparison.OrdinalIgnoreCase) && McpRcWildcard(entry.Names, name))
					return entry.Folder;
			}
			throw McpToolError.Failf("The account may not write {0} to {1}. Writable: {2}.", name, folder, listed);
		}
		static int Literal(McpRcFolder folder) => folder.Names.Replace("*", "", StringComparison.Ordinal).Replace("?", "", StringComparison.Ordinal).Length;
		var best = -1;
		var chosen = new List<string>();
		foreach (var entry in folders)
		{
			if (!McpRcWildcard(entry.Names, name))
				continue;
			var literal = Literal(entry);
			if (literal > best)
			{
				best = literal;
				chosen = [entry.Folder];
			}
			else if (literal == best && !chosen.Contains(entry.Folder))
			{
				chosen.Add(entry.Folder);
			}
		}
		if (chosen.Count == 0)
			throw McpToolError.Failf("No folder the account may write to takes {0}. Writable: {1}.", name, listed);
		if (chosen.Count > 1)
			throw McpToolError.Failf("{0} could go to {1}. Say which with folder.", name, string.Join(" or ", chosen));
		return chosen[0];
	}

	/// <summary>The names of the levels a map file lists.</summary>
	private static List<string> McpRcMembers(byte[] data)
	{
		var names = new List<string>();
		try
		{
			foreach (var row in GMap.Parse(data).Grid())
			{
				foreach (var name in row)
				{
					if (name != "" && !names.Contains(name))
						names.Add(name);
				}
			}
		}
		catch (Exception failure) when (failure is not OutOfMemoryException)
		{
			return [];
		}
		return names;
	}

	/// <summary>Reads the files a call names, and the levels of the maps among them.</summary>
	private static (List<McpRcFile> Found, List<string> Notes) McpRcCollect(IReadOnlyList<string> paths, bool includeMembers)
	{
		var found = new List<McpRcFile>();
		var notes = new List<string>();
		void Add(string target, string why)
		{
			if (!Path.IsPathRooted(target))
				throw McpToolError.Failf("files must be an absolute path.");
			target = Path.GetFullPath(target);
			if (!File.Exists(target))
			{
				if (why != "")
					why = " (" + why + ")";
				throw McpToolError.Failf("No such file: {0}{1}. Save it first (level_save, gani_save).", target, why);
			}
			var info = new FileInfo(target);
			var same = found.FindIndex(file => string.Equals(file.Name, info.Name, StringComparison.OrdinalIgnoreCase));
			if (same >= 0)
			{
				if (found[same].Path != target)
					throw McpToolError.Failf("Two files are named {0}: {1} and {2}. A server folder holds one of each name.", info.Name, found[same].Path, target);
				return;
			}
			found.Add(new McpRcFile { Path = target, Name = info.Name, Size = info.Length });
		}
		foreach (var target in paths)
		{
			Add(target, "");
			if (!includeMembers || !string.Equals(Path.GetExtension(target), ".gmap", StringComparison.OrdinalIgnoreCase))
				continue;
			byte[] data;
			try
			{
				data = File.ReadAllBytes(target);
			}
			catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
			{
				throw McpToolError.Failf("Could not read {0}: {1}", target, failure.Message);
			}
			var members = McpRcMembers(data);
			if (members.Count == 0)
				notes.Add(Path.GetFileName(target) + " does not list its levels, so none were added: name them in files.");
			foreach (var member in members)
				Add(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(target)) ?? "", member), "a level of " + Path.GetFileName(target));
		}
		return (found, notes);
	}

	/// <summary>Writes a number in base 36.</summary>
	private static string McpRcBase36(long value)
	{
		const string Digits = "0123456789abcdefghijklmnopqrstuvwxyz";
		if (value == 0)
			return "0";
		var text = new StringBuilder();
		while (value > 0)
		{
			text.Insert(0, Digits[(int)(value % 36)]);
			value /= 36;
		}
		return text.ToString();
	}

	/// <summary>Copies files to a staging folder that Remote Control may read.</summary>
	private static string McpRcStage(string root, List<McpRcFile> planned)
	{
		var folder = Path.Combine(root, McpRcStagePrefix + McpRcBase36(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
		var basePath = Path.Combine(folder, "files");
		try
		{
			McpAppWriteFile(Path.Combine(folder, McpRcStageMarker), Encoding.UTF8.GetBytes("Files Forge is handing to Remote Control. Safe to delete.\n"));
			foreach (var file in planned)
			{
				var target = Path.Combine(basePath, file.To.Replace('/', Path.DirectorySeparatorChar));
				if (McpRcUnsafe(file.To) || !Path.GetFullPath(target).StartsWith(basePath + Path.DirectorySeparatorChar, StringComparison.Ordinal))
					throw McpToolError.Failf("{0} would be staged outside the staging folder", file.To);
				McpAppWriteFile(target, File.ReadAllBytes(file.Path));
			}
		}
		catch (Exception failure) when (failure is McpToolError or IOException or UnauthorizedAccessException)
		{
			McpRcUnstage(folder);
			throw McpToolError.Failf("The files could not be staged: {0}", failure.Message);
		}
		return folder;
	}

	/// <summary>Deletes a staging folder, refusing any folder not created for that purpose.</summary>
	private static void McpRcUnstage(string folder)
	{
		try
		{
			var marker = Path.Combine(folder, McpRcStageMarker);
			if (Path.GetFileName(folder).StartsWith(McpRcStagePrefix, StringComparison.Ordinal) && Directory.Exists(folder) && File.Exists(marker) && (File.GetAttributes(folder) & FileAttributes.ReparsePoint) == 0)
				Directory.Delete(folder, true);
		}
		catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
		{
		}
	}

	/// <summary>Lists the files of a server folder, or the folders of the server when no folder is given.</summary>
	private async Task<(JsonNode? Listed, string Error)> McpRcListFiles(JsonObject arguments)
	{
		var answer = await McpRcTry("rc_list_files", arguments).ConfigureAwait(true);
		return (answer.Json(), answer.Error);
	}

	/// <summary>Reads a file of a server, with the size it reports.</summary>
	private async Task<(byte[] Data, double? Size)> McpRcReadRemote(string target, string server)
	{
		var answer = await McpRc("rc_read_file", new JsonObject { ["path"] = target, ["encoding"] = "base64", ["server"] = server }).ConfigureAwait(true);
		var read = answer.Json() as JsonObject;
		if (read?["base64"] is not JsonValue encoded || !encoded.TryGetValue<string>(out var text))
			throw McpToolError.Failf("rc_read_file: no content came back for {0}", target);
		byte[] data;
		try
		{
			data = Convert.FromBase64String(text);
		}
		catch (FormatException)
		{
			throw McpToolError.Failf("rc_read_file: the content of {0} could not be decoded", target);
		}
		double? size = read["size"] is JsonValue number && number.TryGetValue<double>(out var value) ? value : null;
		return (data, size);
	}

	/// <summary>Compares the files to send with what the server has.</summary>
	private async Task McpRcCompare(string server, List<McpRcFile> planned, bool canRead)
	{
		var listings = new Dictionary<string, JsonArray>();
		foreach (var file in planned)
		{
			if (!listings.TryGetValue(file.Folder, out var entries))
			{
				var (listed, error) = await McpRcListFiles(new JsonObject { ["folder"] = file.Folder, ["server"] = server }).ConfigureAwait(true);
				if (error != "")
					throw new McpToolError(error);
				entries = (listed as JsonObject)?["files"] as JsonArray ?? [];
				listings[file.Folder] = entries;
			}
			JsonObject? match = null;
			foreach (var entry in entries)
			{
				if (entry is JsonObject item && !(item["directory"] is JsonValue flag && flag.TryGetValue<bool>(out var isDirectory) && isDirectory) && string.Equals(McpAppText(item["name"]), file.Name, StringComparison.OrdinalIgnoreCase))
				{
					match = item;
					break;
				}
			}
			if (match is null)
			{
				file.State = "new";
				continue;
			}
			file.To = file.Folder + McpAppText(match["name"]);
			file.State = "changed";
			double? size = match["size"] is JsonValue number && number.TryGetValue<double>(out var value) ? value : null;
			if (size is null || (long)size.Value != file.Size)
			{
				if (size is not null)
					file.Message = string.Format(CultureInfo.InvariantCulture, "the server's copy is {0} bytes", (long)size.Value);
			}
			else if (!canRead || file.Size > McpRcMaxReadBytes)
			{
				file.Message = "same size as the server's copy; the contents were not compared";
			}
			else
			{
				var (remote, _) = await McpRcReadRemote(file.To, server).ConfigureAwait(true);
				byte[]? local = null;
				try
				{
					local = File.ReadAllBytes(file.Path);
				}
				catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
				{
				}
				if (local is not null && remote.AsSpan().SequenceEqual(local))
					file.State = "unchanged";
			}
		}
	}

	/// <summary>Registers the tools that reach the live servers through Remote Control.</summary>
	private void McpRcRegisterTools(McpRegistry registry)
	{
		McpAppUnlockedAsync(registry, "remote_status", async args =>
		{
			if (McpServerOfHost is null)
				throw McpToolError.Failf("The Remote Control bridge is not running.");
			var status = await McpServerOfHost.RemoteStatusAsync(true).ConfigureAwait(true);
			var report = McpAppMap();
			report["enabled"] = status.Enabled;
			report["connected"] = status.Connected;
			report["tools"] = status.Tools;
			if (!status.Enabled)
			{
				report["message"] = "The bridge is turned off. Only the user can turn it on: in Forge, the MCP button in the title bar, under Remote Control.";
				return report;
			}
			if (!status.Connected)
			{
				report["message"] = string.Format(CultureInfo.InvariantCulture, "Remote Control cannot be reached: {0}.", McpAppDefault(status.Error, "it did not answer"));
				return report;
			}
			var tool = args.Str("tool");
			if (tool != "")
			{
				var definition = McpServerOfHost.RemoteTool(tool);
				if (definition == "")
					throw McpToolError.Failf("Remote Control offers no tool named \"{0}\" right now. Available: {1}.", tool, McpAppDefault(string.Join(", ", status.Tools), "none"));
				report["tool"] = JsonNode.Parse(definition);
			}
			var asks = "Remote Control asks its user before a change, except script types they set to always allow; a call waits for that answer.";
			foreach (var (name, key) in new[] { ("rc_status", "remote_control"), ("rc_list_connections", "servers") })
			{
				if (!status.Tools.Contains(name))
					continue;
				var answer = await McpRc(name, null).ConfigureAwait(true);
				report[key] = answer.Json();
			}
			if (report.TryGetValue("remote_control", out var control) && control is JsonObject controlObject && controlObject["approvals"] is JsonValue approvals && approvals.TryGetValue<bool>(out var on) && !on)
				asks = "Approvals are OFF in Remote Control: nothing asks its user, and every change takes effect at once. Confirm each change with the user yourself before you make it.";
			report["message"] = "Every rc_* tool acts on a live server. Name the server in each call and read before you write. " + asks + " Read the guide \"remote-control\" (app_get_guide) first.";
			return report;
		});
		McpAppUnlockedAsync(registry, "remote_call", async args =>
		{
			var tool = args.Str("tool");
			if (!McpRcToolRe.IsMatch(tool))
				throw McpToolError.Failf("\"{0}\" is not a Remote Control tool: their names start with rc_. remote_status lists them.", tool);
			await McpRcBridge().ConfigureAwait(true);
			var answer = await McpRc(tool, args.Obj("arguments").Json.DeepClone()).ConfigureAwait(true);
			return new McpResult { Raw = answer.Raw };
		});
		McpAppUnlockedAsync(registry, "remote_upload", McpRcUpload);
		McpAppUnlockedAsync(registry, "remote_download", McpRcDownload);
	}

	/// <summary>Sends files to a live server and has it reload the levels among them.</summary>
	private async Task<object?> McpRcUpload(McpArgs args)
	{
		var paths = args.Strings("files");
		if (paths.Count == 0)
			throw McpToolError.Failf("Give at least one file.");
		var status = await McpRcBridge().ConfigureAwait(true);
		McpRcNeed(status, "rc_list_files", "read");
		McpRcNeed(status, "rc_import", "write");
		var (planned, notes) = McpRcCollect(paths, args.BoolOr("include_members", true));
		var server = await McpRcPickServer(args.Str("server")).ConfigureAwait(true);
		var answer = await McpRc("rc_session_info", new JsonObject { ["server"] = server }).ConfigureAwait(true);
		var session = answer.Json() as JsonObject;
		if (session?["authenticated"] is JsonValue authenticated && authenticated.TryGetValue<bool>(out var loggedIn) && !loggedIn)
			throw McpToolError.Failf("Remote Control is not logged in to {0}.", server);
		var limit = session?["maxUploadFileSize"] is JsonValue maximum && maximum.TryGetValue<double>(out var maximumSize) ? (long)maximumSize : 0;
		answer = await McpRc("rc_list_files", new JsonObject { ["server"] = server }).ConfigureAwait(true);
		var folders = new List<McpRcFolder>();
		foreach (var entry in ((answer.Json() as JsonObject)?["folders"] as JsonArray) ?? [])
		{
			if (entry is not JsonObject item)
				continue;
			var writable = item["writable"] is JsonValue flag && flag.TryGetValue<bool>(out var canWrite) && canWrite;
			var folder = McpAppText(item["folder"]);
			if (item["folder"] is null)
				folder = "";
			if (writable && !McpRcUnsafe(folder))
			{
				var pattern = McpRcSlashes(McpAppDefault(McpAppIsString(item["pattern"]) ? item["pattern"]!.GetValue<string>() : "", folder + "*"));
				folders.Add(new McpRcFolder(McpRcFolderName(folder), McpAppDefault(pattern[(pattern.LastIndexOf('/') + 1)..], "*")));
			}
		}
		foreach (var file in planned)
		{
			if (limit > 0 && file.Size > limit)
				throw McpToolError.Failf("{0} is {1} bytes; {2} accepts files up to {3} bytes.", file.Name, file.Size, server, limit);
			file.Folder = McpRcDestination(file.Name, folders, args.Str("folder"));
			file.To = file.Folder + file.Name;
		}
		await McpRcCompare(server, planned, status.Tools.Contains("rc_read_file")).ConfigureAwait(true);
		var all = new List<object?>();
		var pending = new List<McpRcFile>();
		foreach (var file in planned)
		{
			all.Add(file.Describe());
			if (file.State != "unchanged")
				pending.Add(file);
		}
		var result = McpAppMap();
		if (args.Bool("dry_run"))
		{
			result["server"] = server;
			result["dry_run"] = true;
			result["would_send"] = pending.Count;
			result["files"] = all;
			result["notes"] = notes;
			result["next"] = pending.Count > 0 ? "Call again without dry_run to send. Remote Control then asks its user to allow it." : "The server already has these files.";
			return result;
		}
		if (pending.Count == 0)
		{
			result["server"] = server;
			result["sent"] = 0;
			result["files"] = all;
			result["notes"] = notes;
			result["message"] = "The server already has these files; nothing was sent.";
			return result;
		}
		answer = await McpRc("rc_status", null).ConfigureAwait(true);
		var roots = ((answer.Json() as JsonObject)?["localRoots"] as JsonArray)?.Select(McpAppText).ToList() ?? [];
		if (roots.Count == 0 || !Path.IsPathRooted(roots[0]))
			throw McpToolError.Failf("Remote Control allows agents no local folder (its option \"MCP file roots\" is empty), so files cannot be handed to it. The user sets that in Remote Control under Options > MCP.");
		var staging = McpRcStage(roots[0], pending);
		try
		{
			answer = await McpRc("rc_import", new JsonObject { ["localFolder"] = McpAppSlash(staging), ["changedOnly"] = false, ["kinds"] = new JsonArray("file"), ["server"] = server, ["timeoutSeconds"] = 120 }).ConfigureAwait(true);
		}
		finally
		{
			McpRcUnstage(staging);
		}
		var sent = answer.Json() as JsonObject;
		var items = sent?["items"] as JsonArray ?? [];
		var done = new List<object?>();
		var levels = new List<string>();
		var changed = 0;
		var failed = 0;
		var backups = false;
		foreach (var file in planned)
		{
			if (file.State == "unchanged")
			{
				done.Add(file.Describe());
				continue;
			}
			file.State = "unknown";
			file.Message = "";
			JsonNode? backup = null;
			foreach (var node in items)
			{
				if (node is not JsonObject item)
					continue;
				var name = McpAppText(item["item"]);
				if (string.Equals(name, file.To, StringComparison.OrdinalIgnoreCase) || string.Equals(name, "files/" + file.To, StringComparison.OrdinalIgnoreCase))
				{
					file.State = McpAppDefault(McpAppIsString(item["outcome"]) ? item["outcome"]!.GetValue<string>() : "", "unknown");
					file.Message = McpAppIsString(item["message"]) ? item["message"]!.GetValue<string>() : "";
					backup = item["backup"];
				}
			}
			var output = file.Describe();
			var hasBackup = backup is not null && !(McpAppIsString(backup) && backup.GetValue<string>() == "") && !(backup is JsonValue flag && flag.TryGetValue<bool>(out var on) && !on);
			if (hasBackup)
				output["backup"] = backup!.DeepClone();
			switch (file.State)
			{
				case "created":
				case "replaced":
					changed++;
					backups = backups || hasBackup;
					if (McpRcLevelRe.IsMatch(file.To))
						levels.Add(file.To[(file.To.LastIndexOf('/') + 1)..]);
					break;
				case "failed":
				case "unknown":
					failed++;
					break;
			}
			done.Add(output);
		}
		var okFlag = sent?["ok"] is JsonValue okValue && okValue.TryGetValue<bool>(out var ok) ? ok : true;
		result["server"] = server;
		result["ok"] = okFlag && failed == 0;
		result["sent"] = changed;
		result["failed"] = failed;
		result["files"] = done;
		if (levels.Count > 0 && args.BoolOr("update_levels", true))
		{
			if (!status.Tools.Contains("rc_update_levels"))
			{
				notes.Add(string.Format(CultureInfo.InvariantCulture, "The levels were sent but the server was not asked to reload them: rc_update_levels needs {0} ticked in Remote Control. Players see the old levels until the server reloads them.", McpRcPermissions["server"]));
			}
			else
			{
				var reply = await McpRcTry("rc_update_levels", new JsonObject { ["levels"] = new JsonArray(levels.Select(level => (JsonNode?)JsonValue.Create(level)).ToArray()), ["server"] = server }).ConfigureAwait(true);
				if (reply.Error == "")
					result["reloaded"] = levels;
				else if (reply.Code == McpRcDeclined)
					notes.Add("The files were sent, but reloading the levels was declined in Remote Control. Do not ask again: tell the user the levels are on the server and still need a reload.");
				else
					notes.Add("The files were sent but the levels were not reloaded: " + reply.Error);
			}
		}
		if (failed > 0)
			notes.Add("Some files were not sent; the others were. The server can refuse a file without saying so: confirm with rc_list_files.");
		if (backups)
			notes.Add("Replaced files were backed up by Remote Control: rc_backups lists them, rc_restore_backup puts one back.");
		result["notes"] = notes;
		return result;
	}

	/// <summary>Fetches files from a live server into a local folder, and opens the levels among them when asked.</summary>
	private async Task<object?> McpRcDownload(McpArgs args)
	{
		var to = args.Str("to");
		var wanted = args.Strings("files");
		var folder = args.Str("folder");
		var query = args.Str("query");
		if (!Path.IsPathRooted(to))
			throw McpToolError.Failf("to must be an absolute path.");
		if (wanted.Count == 0 && folder == "")
			throw McpToolError.Failf("Say what to fetch: files, or a folder with a query.");
		if (folder != "" && query == "")
			throw McpToolError.Failf("Give a query with folder, e.g. \"*.nw\", so a whole server folder is not copied by accident.");
		var status = await McpRcBridge().ConfigureAwait(true);
		McpRcNeed(status, "rc_read_file", "read");
		var server = await McpRcPickServer(args.Str("server")).ConfigureAwait(true);
		var targets = new List<string>();
		var sizes = new Dictionary<string, double>();
		foreach (var value in wanted)
		{
			var target = McpRcSlashes(value).TrimStart('/');
			if (!target.Contains('/', StringComparison.Ordinal) || target.EndsWith('/'))
				throw McpToolError.Failf("\"{0}\" is not a server path: give folder/name, e.g. \"levels/start.nw\".", target);
			targets.Add(target);
		}
		if (folder != "")
		{
			McpRcNeed(status, "rc_list_files", "read");
			var (listed, error) = await McpRcListFiles(new JsonObject { ["folder"] = McpRcFolderName(folder), ["query"] = query, ["server"] = server }).ConfigureAwait(true);
			if (error != "")
				throw new McpToolError(error);
			foreach (var node in ((listed as JsonObject)?["files"] as JsonArray) ?? [])
			{
				if (node is not JsonObject entry || (entry["directory"] is JsonValue flag && flag.TryGetValue<bool>(out var isDirectory) && isDirectory))
					continue;
				var path = McpAppIsString(entry["path"]) ? entry["path"]!.GetValue<string>() : "";
				var target = McpAppDefault(path, McpRcFolderName(folder) + McpAppText(entry["name"]));
				targets.Add(target);
				if (entry["size"] is JsonValue size && size.TryGetValue<double>(out var length))
					sizes[target] = length;
			}
		}
		var unique = new List<string>();
		var names = new Dictionary<string, string>();
		foreach (var target in targets)
		{
			var baseName = target[(target.LastIndexOf('/') + 1)..];
			var name = baseName.ToLowerInvariant();
			if (names.TryGetValue(name, out var other))
			{
				if (other != target)
					throw McpToolError.Failf("{0} and {1} would both be saved as {2}. Fetch them into different folders.", other, target, baseName);
				continue;
			}
			names[name] = target;
			unique.Add(target);
		}
		if (unique.Count == 0)
		{
			var what = folder != "" ? McpRcFolderName(folder) + query : "the given files";
			throw McpToolError.Failf("Nothing on {0} matches {1}.", server, what);
		}
		if (unique.Count > McpRcMaxDownloads)
			throw McpToolError.Failf("That is {0} files; fetch at most {1} at a time by narrowing the query.", unique.Count, McpRcMaxDownloads);
		var done = new List<object?>();
		var saved = new List<string>();
		foreach (var target in unique)
		{
			var baseName = target[(target.LastIndexOf('/') + 1)..];
			var local = Path.Combine(to, baseName);
			if (McpRcUnsafe(baseName) || baseName.Contains('\\', StringComparison.Ordinal))
			{
				var failure = McpAppMap();
				failure["from"] = target;
				failure["outcome"] = "failed";
				failure["message"] = "That is not a file name.";
				done.Add(failure);
				continue;
			}
			if (File.Exists(local) && !args.Bool("overwrite"))
			{
				var kept = McpAppMap();
				kept["from"] = target;
				kept["file"] = McpAppSlash(local);
				kept["outcome"] = "kept";
				kept["message"] = "A local file of this name exists; pass overwrite: true to replace it.";
				done.Add(kept);
				continue;
			}
			try
			{
				var (data, stated) = await McpRcReadRemote(target, server).ConfigureAwait(true);
				var known = sizes.TryGetValue(target, out var size);
				if (stated is { } statedSize && !(known && data.Length >= McpRcMaxReadBytes && data.Length < size))
				{
					size = statedSize;
					known = true;
				}
				if (known && data.Length != size)
					throw McpToolError.Failf("rc_read_file: only {0} of {1} bytes of {2} came back (Remote Control returns at most {3} bytes per answer). Nothing was saved.", data.Length, (long)size, target, McpRcMaxReadBytes);
				McpAppWriteFile(local, data);
				saved.Add(local);
				var entry = McpAppMap();
				entry["from"] = target;
				entry["file"] = McpAppSlash(local);
				entry["bytes"] = data.Length;
				entry["outcome"] = "saved";
				done.Add(entry);
			}
			catch (McpToolError failure)
			{
				if (failure.Message.StartsWith("The request was declined", StringComparison.Ordinal))
					throw;
				var entry = McpAppMap();
				entry["from"] = target;
				entry["outcome"] = "failed";
				entry["message"] = failure.Message;
				done.Add(entry);
			}
		}
		var result = McpAppMap();
		result["server"] = server;
		result["folder"] = McpAppSlash(Path.GetFullPath(to));
		result["saved"] = saved.Count;
		result["files"] = done;
		if (!args.Bool("open"))
			return result;
		var order = new List<string>();
		var members = new HashSet<string>();
		foreach (var file in saved)
		{
			if (!string.Equals(Path.GetExtension(file), ".gmap", StringComparison.OrdinalIgnoreCase))
				continue;
			order.Add(file);
			try
			{
				foreach (var name in McpRcMembers(File.ReadAllBytes(file)))
					members.Add(name.ToLowerInvariant());
			}
			catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
			{
			}
		}
		var levels = saved.Where(file => McpRcLevelRe.IsMatch(file) && !members.Contains(Path.GetFileName(file).ToLowerInvariant())).ToList();
		var opened = new List<object?>();
		foreach (var file in order.Concat(levels))
		{
			if (_mcpAppRegistry is null)
				continue;
			var answer = await _mcpAppRegistry.CallAsync("level_open", new JsonObject { ["path"] = file }).ConfigureAwait(true);
			if (answer.Content.Count == 0)
				continue;
			if (answer.IsError)
			{
				var failure = McpAppMap();
				failure["file"] = McpAppSlash(file);
				failure["error"] = answer.Content[0].Text;
				opened.Add(failure);
				continue;
			}
			JsonNode? parsed = null;
			try
			{
				parsed = JsonNode.Parse(answer.Content[0].Text);
			}
			catch (JsonException)
			{
			}
			var info = (parsed as JsonObject)?["opened"] as JsonObject;
			var already = (parsed as JsonObject)?["already_open"] is JsonValue flag && flag.TryGetValue<bool>(out var isOpen) && isOpen;
			if (already && info is not null)
			{
				info["already_open"] = true;
				info["note"] = "This file was already open, and the editor still shows what it had before the download. Close it (level_close) and open it again to work on the downloaded version.";
			}
			opened.Add(info);
		}
		result["opened"] = opened;
		return result;
	}
}
