using System;
using System.Text.Json.Nodes;

namespace Alpaxis.Forge.Mcp;

/// <summary>A JSON-RPC error, as it goes on the wire.</summary>
/// <param name="Code">The error code.</param>
/// <param name="Message">What went wrong.</param>
internal sealed record RpcError(int Code, string Message)
{
	/// <summary>The error as a JSON object.</summary>
	public JsonObject ToJson() => new() { ["code"] = Code, ["message"] = Message };

	/// <summary>Reads an error object; a malformed one becomes an internal error.</summary>
	public static RpcError FromJson(JsonNode? node)
	{
		if (node is JsonObject obj)
		{
			var code = obj["code"] is JsonValue c && c.TryGetValue<double>(out var number) ? (int)number : Rpc.InternalError;
			var message = obj["message"] is JsonValue m && m.TryGetValue<string>(out var text) ? text : "";
			return new RpcError(code, message);
		}
		return new RpcError(Rpc.InternalError, "");
	}
}

/// <summary>The answer to a request: a result or an error.</summary>
/// <param name="Result">The result, when there is no error.</param>
/// <param name="Error">The error.</param>
internal readonly record struct RpcOutcome(JsonNode? Result, RpcError? Error)
{
	/// <summary>An answer that carries a result.</summary>
	public static RpcOutcome Ok(JsonNode? result) => new(result, null);

	/// <summary>An answer that carries an error.</summary>
	public static RpcOutcome Fail(int code, string message) => new(null, new RpcError(code, message));
}

/// <summary>Constants and helpers of the JSON-RPC layer.</summary>
internal static class Rpc
{
	/// <summary>The message could not be parsed.</summary>
	public const int ParseError = -32700;

	/// <summary>The message is not a request.</summary>
	public const int InvalidRequest = -32600;

	/// <summary>The method does not exist.</summary>
	public const int MethodNotFound = -32601;

	/// <summary>The parameters are wrong.</summary>
	public const int InvalidParams = -32602;

	/// <summary>The server failed.</summary>
	public const int InternalError = -32603;

	/// <summary>Protocol revisions this server can speak, newest first.</summary>
	public static readonly string[] ProtocolVersions = ["2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"];

	/// <summary>Sent until the frontend has registered its own instructions.</summary>
	public const string FallbackInstructions = "Alpaxis Forge is an editor suite for online content. Its tools become available once the Forge window has finished loading.";

	/// <summary>Builds a response message.</summary>
	public static JsonObject Response(JsonNode? id, JsonNode? result, RpcError? error)
	{
		var response = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone() };
		if (error is not null)
			response["error"] = error.ToJson();
		else
			response["result"] = result?.DeepClone() ?? new JsonObject();
		return response;
	}

	/// <summary>Whether a request carries no id and so needs no answer.</summary>
	public static bool IsNotification(JsonObject request) => request["id"] is null;

	/// <summary>The string a node holds, or an empty string.</summary>
	public static string Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";

	/// <summary>Formats a time span the way people read it: 2m0s, 30s, 1.5s, 250ms.</summary>
	public static string Duration(TimeSpan span)
	{
		if (span < TimeSpan.FromSeconds(1))
			return ((long)span.TotalMilliseconds).ToString(System.Globalization.CultureInfo.InvariantCulture) + "ms";
		if (span < TimeSpan.FromMinutes(1))
			return span.TotalSeconds.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "s";
		var hours = (long)span.TotalHours;
		var text = (hours > 0 ? hours.ToString(System.Globalization.CultureInfo.InvariantCulture) + "h" : "") + span.Minutes.ToString(System.Globalization.CultureInfo.InvariantCulture) + "m" + (span.Seconds + span.Milliseconds / 1000.0).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "s";
		return text;
	}
}
