using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;

public class Vector3JsonConverter : JsonConverter<Vector3>
{
	public override Vector3 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
	{
		if (reader.TokenType == JsonTokenType.Number)
		{
			float val = (float)reader.GetDouble();
			return new Vector3(val, val, val);
		}
		if (reader.TokenType == JsonTokenType.StartArray)
		{
			float x = 1f, y = 1f, z = 1f;
			int idx = 0;
			while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
			{
				if (reader.TokenType == JsonTokenType.Number)
				{
					float val = (float)reader.GetDouble();
					if (idx == 0) { x = val; y = val; z = val; }
					else if (idx == 1) { y = val; }
					else if (idx == 2) { z = val; }
					idx++;
				}
			}
			return new Vector3(x, y, z);
		}
		if (reader.TokenType == JsonTokenType.StartObject)
		{
			float x = 1f, y = 1f, z = 1f;
			while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
			{
				if (reader.TokenType == JsonTokenType.PropertyName)
				{
					string prop = reader.GetString()?.ToLowerInvariant();
					reader.Read();
					float val = (float)reader.GetDouble();
					if (prop == "x") x = val;
					else if (prop == "y") y = val;
					else if (prop == "z") z = val;
				}
			}
			return new Vector3(x, y, z);
		}
		return Vector3.One;
	}

	public override void Write(Utf8JsonWriter writer, Vector3 value, JsonSerializerOptions options)
	{
		writer.WriteStartArray();
		writer.WriteNumberValue(value.X);
		writer.WriteNumberValue(value.Y);
		writer.WriteNumberValue(value.Z);
		writer.WriteEndArray();
	}
}

public class AbilityData
{
	public int Id { get; set; }
	public string Name { get; set; } = "";
	public string Description { get; set; } = "";
	public string RawDescription { get; set; } = "";
	public string Icon { get; set; } = "";
	public float Range { get; set; } = 3.0f;
	public float CastTime { get; set; } = 0.5f;
	public bool RequiresTarget { get; set; } = true;
	public bool IsChanneling { get; set; } = false;

	public AbilityData Clone() => (AbilityData)MemberwiseClone();
}
