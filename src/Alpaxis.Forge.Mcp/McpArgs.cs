using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace Alpaxis.Forge.Mcp;

/// <summary>The validated arguments of a tool call: converted to the types the schema names, defaults filled in.</summary>
public sealed class McpArgs
{
	private readonly JsonObject _values;

	/// <summary>Wraps an object.</summary>
	/// <param name="values">The arguments.</param>
	public McpArgs(JsonObject values) => _values = values;

	/// <summary>The arguments as a JSON object.</summary>
	public JsonObject Json => _values;

	/// <summary>Whether the argument was given.</summary>
	public bool Has(string key) => _values.ContainsKey(key);

	/// <summary>A string argument, or an empty string.</summary>
	public string Str(string key) => _values[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";

	/// <summary>A number argument, or 0.</summary>
	public double Num(string key) => _values[key] is JsonValue v && v.GetValueKind() == JsonValueKind.Number && v.TryGetValue<double>(out var n) ? n : 0;

	/// <summary>A number argument truncated to a whole number, or 0.</summary>
	public int Int(string key) => (int)Num(key);

	/// <summary>The argument, or the other value when it was not given.</summary>
	public int IntOr(string key, int other) => Has(key) ? Int(key) : other;

	/// <summary>The argument, or the other value when it was not given.</summary>
	public double NumOr(string key, double other) => Has(key) ? Num(key) : other;

	/// <summary>A boolean argument, or false.</summary>
	public bool Bool(string key) => _values[key] is JsonValue v && v.TryGetValue<bool>(out var b) && b;

	/// <summary>The argument, or the other value when it was not given.</summary>
	public bool BoolOr(string key, bool other) => Has(key) ? Bool(key) : other;

	/// <summary>An array argument; empty when there is none.</summary>
	public IReadOnlyList<JsonNode?> List(string key) => _values[key] is JsonArray array ? [.. array] : [];

	/// <summary>An object argument; empty when there is none.</summary>
	public McpArgs Obj(string key) => new(_values[key] as JsonObject ?? []);

	/// <summary>The objects of an array argument.</summary>
	public IReadOnlyList<McpArgs> Objects(string key)
	{
		var items = new List<McpArgs>();
		foreach (var item in List(key))
		{
			if (item is JsonObject obj)
				items.Add(new McpArgs(obj));
		}
		return items;
	}

	/// <summary>The strings of an array argument.</summary>
	public IReadOnlyList<string> Strings(string key)
	{
		var items = new List<string>();
		foreach (var item in List(key))
		{
			if (item is JsonValue v && v.TryGetValue<string>(out var s))
				items.Add(s);
		}
		return items;
	}

	/// <summary>Copies an argument into a typed value described by a source-generated JSON type.</summary>
	/// <typeparam name="T">The type.</typeparam>
	/// <param name="key">The argument.</param>
	/// <param name="type">The JSON type information.</param>
	public T? Decode<T>(string key, JsonTypeInfo<T> type)
	{
		try
		{
			return _values[key] is { } node ? node.Deserialize(type) : default;
		}
		catch (JsonException failure)
		{
			throw McpToolError.Failf("{0}: {1}", key, failure.Message);
		}
	}
}

/// <summary>Checks tool arguments against the JSON schema of the tool, as far as the schemas in the catalog use it.</summary>
internal static class McpValidation
{
	/// <summary>The name of a node's type in the words of an error message.</summary>
	public static string TypeName(JsonNode? value)
	{
		switch (value)
		{
			case null:
				return "null";
			case JsonArray:
				return "array";
			case JsonObject:
				return "object";
		}
		switch (value.GetValueKind())
		{
			case JsonValueKind.String:
				return "string";
			case JsonValueKind.True or JsonValueKind.False:
				return "boolean";
			case JsonValueKind.Number:
				var number = value.GetValue<double>();
				return number == Math.Truncate(number) ? "integer" : "number";
		}
		return "number";
	}

	private static double? NumberOf(JsonNode? value) => value is JsonValue v && v.GetValueKind() == JsonValueKind.Number && v.TryGetValue<double>(out var n) ? n : null;

	/// <summary>Formats a number the way an error message shows it.</summary>
	public static string Format(double value)
	{
		if (value == Math.Truncate(value) && Math.Abs(value) < 1e21)
			return value.ToString("0", CultureInfo.InvariantCulture);
		return value.ToString("R", CultureInfo.InvariantCulture);
	}

	/// <summary>Validates a value against a schema; returns the converted value or the message of the first failure.</summary>
	public static (JsonNode? Value, string? Error) Validate(JsonObject schema, JsonNode? value, string path)
	{
		var types = new List<string>();
		switch (schema["type"])
		{
			case JsonValue v when v.TryGetValue<string>(out var single):
				types.Add(single);
				break;
			case JsonArray list:
				foreach (var entry in list)
				{
					if (entry is JsonValue e && e.TryGetValue<string>(out var name))
						types.Add(name);
				}
				break;
		}
		string? failure = null;
		foreach (var type in types)
		{
			var (converted, error) = ValidateAs(type, schema, value, path);
			if (error is null)
				return (converted, null);
			failure ??= error;
		}
		return (value, failure);
	}

	private static (JsonNode? Value, string? Error) ValidateAs(string kind, JsonObject schema, JsonNode? value, string path)
	{
		switch (kind)
		{
			case "integer" or "number":
			{
				var article = kind == "integer" ? "an integer" : "a number";
				if (value is JsonValue text && text.GetValueKind() == JsonValueKind.String && text.TryGetValue<string>(out var s)
					&& double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && double.IsFinite(parsed))
				{
					value = JsonValue.Create(parsed);
				}
				if (NumberOf(value) is not { } n)
					return (value, path + " must be " + article + ", got " + TypeName(value));
				if (kind == "integer" && n != Math.Truncate(n))
					return (value, path + " must be a whole number, got " + Format(n));
				if (NumberOf(schema["minimum"]) is { } low && n < low)
					return (value, path + " must be at least " + Format(low) + ", got " + Format(n));
				if (NumberOf(schema["maximum"]) is { } high && n > high)
					return (value, path + " must be at most " + Format(high) + ", got " + Format(n));
				break;
			}
			case "boolean":
			{
				if (value is JsonValue text && text.GetValueKind() == JsonValueKind.String && text.TryGetValue<string>(out var s))
				{
					if (s == "true")
						value = JsonValue.Create(true);
					else if (s == "false")
						value = JsonValue.Create(false);
				}
				if (value is not JsonValue flag || flag.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False))
					return (value, path + " must be true or false, got " + TypeName(value));
				break;
			}
			case "string":
			{
				if (value is JsonValue v)
				{
					switch (v.GetValueKind())
					{
						case JsonValueKind.String:
							break;
						case JsonValueKind.Number:
							value = JsonValue.Create(FormatPlain(v.GetValue<double>()));
							break;
						case JsonValueKind.True:
							value = JsonValue.Create("true");
							break;
						case JsonValueKind.False:
							value = JsonValue.Create("false");
							break;
						default:
							return (value, path + " must be a string, got " + TypeName(value));
					}
				}
				else
				{
					return (value, path + " must be a string, got " + TypeName(value));
				}
				break;
			}
			case "array":
			{
				if (value is not JsonArray list)
					return (value, path + " must be an array, got " + TypeName(value));
				if (schema["items"] is JsonObject items)
				{
					var converted = new JsonArray();
					for (var index = 0; index < list.Count; index++)
					{
						var (item, error) = Validate(items, list[index], path + "[" + index.ToString(CultureInfo.InvariantCulture) + "]");
						if (error is not null)
							return (value, error);
						converted.Add(item?.DeepClone());
					}
					value = converted;
				}
				break;
			}
			case "object":
			{
				if (value is not JsonObject obj)
					return (value, path + " must be an object, got " + TypeName(value));
				if (schema["properties"] is JsonObject)
					return ValidateObject(schema, obj, path);
				break;
			}
			case "null":
				if (value is not null)
					return (value, path + " must be null");
				break;
		}
		if (schema["enum"] is JsonArray allowed)
		{
			var found = false;
			foreach (var item in allowed)
			{
				if (JsonNode.DeepEquals(item, value))
				{
					found = true;
					break;
				}
			}
			if (!found)
			{
				var names = new List<string>();
				foreach (var item in allowed)
					names.Add(McpJson.Plain(item));
				return (value, path + " must be one of " + string.Join(", ", names) + "; got " + McpJson.Plain(value));
			}
		}
		return (value, null);
	}

	/// <summary>Formats a number without an exponent, as a string argument shows it.</summary>
	private static string FormatPlain(double value)
	{
		if (value == Math.Truncate(value) && Math.Abs(value) < 1e21)
			return value.ToString("0", CultureInfo.InvariantCulture);
		var text = value.ToString("R", CultureInfo.InvariantCulture);
		if (text.Contains('E', StringComparison.Ordinal))
			text = ((decimal)value).ToString(CultureInfo.InvariantCulture);
		return text;
	}

	private static (JsonNode? Value, string? Error) ValidateObject(JsonObject schema, JsonObject value, string path)
	{
		var result = new JsonObject();
		var prefix = path != "" ? path + "." : "";
		var properties = schema["properties"] as JsonObject ?? [];
		var keys = new List<string>();
		foreach (var (key, _) in value)
			keys.Add(key);
		keys.Sort(StringComparer.Ordinal);
		foreach (var key in keys)
		{
			if (value[key] is null)
				continue;
			if (properties[key] is not JsonObject property)
			{
				if (schema["additionalProperties"] is JsonValue extra && extra.GetValueKind() == JsonValueKind.False)
				{
					var valid = new List<string>();
					foreach (var (name, _) in properties)
						valid.Add(name);
					valid.Sort(StringComparer.Ordinal);
					if (valid.Count == 0)
						valid.Add("(none)");
					return (value, "Unknown argument \"" + prefix + key + "\". Valid arguments: " + string.Join(", ", valid));
				}
				result[key] = value[key]!.DeepClone();
				continue;
			}
			var (converted, error) = Validate(property, value[key], prefix + key);
			if (error is not null)
				return (value, error);
			result[key] = converted?.DeepClone();
		}
		if (schema["required"] is JsonArray required)
		{
			foreach (var name in required)
			{
				var key = Rpc.Str(name);
				if (!result.ContainsKey(key))
				{
					var note = "";
					if (properties[key] is JsonObject property && Rpc.Str(property["description"]) is { Length: > 0 } description)
						note = " (" + description + ")";
					return (value, "Missing required argument \"" + prefix + key + "\"" + note);
				}
			}
		}
		foreach (var (key, raw) in properties)
		{
			if (raw is JsonObject property && property.ContainsKey("default") && !result.ContainsKey(key))
				result[key] = property["default"]?.DeepClone();
		}
		return (result, null);
	}
}
