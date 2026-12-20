using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Alpaxis.Forge.Mcp;

/// <summary>One piece of a tool result: text or an image.</summary>
public sealed class McpPart
{
	/// <summary>The kind of the part: "text" or "image".</summary>
	public string Type { get; init; } = "text";

	/// <summary>The text, for a text part.</summary>
	public string Text { get; init; } = "";

	/// <summary>The base64 data, for an image part.</summary>
	public string Data { get; init; } = "";

	/// <summary>The media type, for an image part.</summary>
	public string MimeType { get; init; } = "";

	/// <summary>A text part.</summary>
	public static McpPart FromText(string text) => new() { Type = "text", Text = text };

	/// <summary>An image part.</summary>
	/// <param name="data">The picture file, as bytes.</param>
	/// <param name="mimeType">The media type, such as image/png.</param>
	public static McpPart FromImage(byte[] data, string mimeType) => new() { Type = "image", Data = Convert.ToBase64String(data), MimeType = mimeType };

	internal JsonObject ToJson()
	{
		var part = new JsonObject { ["type"] = Type };
		if (Text != "")
			part["text"] = Text;
		if (Data != "")
			part["data"] = Data;
		if (MimeType != "")
			part["mimeType"] = MimeType;
		return part;
	}
}

/// <summary>A complete MCP tool result.</summary>
public sealed class McpResult
{
	/// <summary>Whether the tool failed.</summary>
	public bool IsError { get; init; }

	/// <summary>The parts.</summary>
	public List<McpPart> Content { get; init; } = [];

	/// <summary>A result that is already in its wire form; it is sent as it is.</summary>
	public JsonNode? Raw { get; init; }

	/// <summary>A failed result with a message for the calling agent.</summary>
	public static McpResult Failure(string message) => new() { IsError = true, Content = [McpPart.FromText(message)] };

	/// <summary>A result of one text.</summary>
	public static McpResult Text(string text) => new() { Content = [McpPart.FromText(text)] };

	/// <summary>Builds a result from strings, JSON values and parts: strings and parts are kept, other values become their JSON text.</summary>
	public static McpResult Parts(params object?[] values)
	{
		var result = new McpResult();
		foreach (var value in values)
		{
			switch (value)
			{
				case null:
					break;
				case McpPart part:
					result.Content.Add(part);
					break;
				case string text:
					result.Content.Add(McpPart.FromText(text));
					break;
				default:
					string data;
					try
					{
						data = McpJson.Plain(value);
					}
					catch (Exception failure) when (failure is NotSupportedException or JsonException)
					{
						data = failure.Message;
					}
					result.Content.Add(McpPart.FromText(data));
					break;
			}
		}
		return result;
	}

	/// <summary>The result as it goes on the wire.</summary>
	public JsonNode ToJson()
	{
		if (Raw is not null)
			return Raw.DeepClone();
		var content = new JsonArray();
		foreach (var part in Content)
			content.Add((JsonNode)part.ToJson());
		var result = new JsonObject();
		if (IsError)
			result["isError"] = true;
		result["content"] = content;
		return result;
	}
}

/// <summary>An expected failure whose message is meant for the calling agent.</summary>
public sealed class McpToolError : Exception
{
	/// <summary>Creates the failure.</summary>
	/// <param name="message">What the agent should read.</param>
	public McpToolError(string message)
		: base(message)
	{
	}

	/// <summary>Creates a failure from a format with invariant-culture arguments.</summary>
	/// <param name="format">The format.</param>
	/// <param name="arguments">The values.</param>
	public static McpToolError Failf(string format, params object?[] arguments) => new(string.Format(CultureInfo.InvariantCulture, format, arguments));
}

/// <summary>JSON helpers for tool results.</summary>
public static class McpJson
{
	/// <summary>Writes a node as compact JSON text without escaping quotes, markup or non-ASCII characters inside strings more than JSON needs.</summary>
	/// <param name="node">The node.</param>
	public static string ToWireString(this JsonNode node)
	{
		using var buffer = new MemoryStream();
		using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
			node.WriteTo(writer);
		return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
	}

	/// <summary>Turns a value into a JSON node: nodes, numbers, strings, booleans, dictionaries with string keys and sequences of those.</summary>
	/// <param name="value">The value.</param>
	public static JsonNode? ToNode(object? value)
	{
		switch (value)
		{
			case null:
				return null;
			case JsonNode node:
				return node.DeepClone();
			case JsonElement element:
				return JsonNode.Parse(element.GetRawText());
			case string text:
				return JsonValue.Create(text);
			case bool flag:
				return JsonValue.Create(flag);
			case int number:
				return JsonValue.Create(number);
			case long number:
				return JsonValue.Create(number);
			case double number:
				return JsonValue.Create(number);
			case float number:
				return JsonValue.Create(number);
			case decimal number:
				return JsonValue.Create(number);
			case short number:
				return JsonValue.Create(number);
			case byte number:
				return JsonValue.Create(number);
			case uint number:
				return JsonValue.Create(number);
			case ulong number:
				return JsonValue.Create(number);
			case Enum item:
				return JsonValue.Create(item.ToString());
			case IDictionary dictionary:
			{
				var obj = new JsonObject();
				foreach (DictionaryEntry entry in dictionary)
					obj[entry.Key.ToString() ?? ""] = ToNode(entry.Value);
				return obj;
			}
			case IEnumerable sequence:
			{
				var array = new JsonArray();
				foreach (var item in sequence)
					array.Add(ToNode(item));
				return array;
			}
			default:
				throw new NotSupportedException("a " + value.GetType().Name + " cannot be turned into JSON here: return a JsonNode, a string, a number, a dictionary or a list");
		}
	}

	/// <summary>Writes a value as compact JSON text without escaping markup or non-ASCII characters.</summary>
	/// <param name="value">The value, as <see cref="ToNode(object?)"/> accepts it.</param>
	public static string Plain(object? value)
	{
		var node = ToNode(value);
		using var buffer = new MemoryStream();
		using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
		{
			if (node is null)
				writer.WriteNullValue();
			else
				node.WriteTo(writer);
		}
		return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
	}
}
