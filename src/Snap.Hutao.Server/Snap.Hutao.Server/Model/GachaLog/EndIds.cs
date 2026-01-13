// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.Metadata;
using System.Globalization;

namespace Snap.Hutao.Server.Model.GachaLog;

[JsonConverter(typeof(EndIdsConverter))]
public sealed class EndIds : Dictionary<string, long>
{
    public static readonly FrozenSet<GachaConfigType> QueryTypes = FrozenSet.ToFrozenSet(
    [
        GachaConfigType.NewBie,
        GachaConfigType.Standard,
        GachaConfigType.ActivityAvatar,
        GachaConfigType.ActivityWeapon,
        GachaConfigType.ActivityCity,
    ]);

    public void Add(GachaConfigType type, long id)
    {
        Add($"{type:D}", id);
    }

    public IEnumerable<KeyValuePair<GachaConfigType, long>> EnumerateAsNewest()
    {
        foreach ((string type, long endId) in this)
        {
            GachaConfigType configType = Enum.Parse<GachaConfigType>(type);
            long exactEndId = endId == 0 ? long.MaxValue : endId;
            yield return new(configType, exactEndId);
        }
    }
}

file class EndIdsConverter : JsonConverter<EndIds>
{
    public override EndIds? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType is not JsonTokenType.StartObject)
        {
            throw new JsonException("Expected JSON object.");
        }

        EndIds result = new();
        while (reader.Read())
        {
            if (reader.TokenType is JsonTokenType.EndObject)
            {
                return result;
            }

            if (reader.TokenType is not JsonTokenType.PropertyName)
            {
                throw new JsonException("Expected property name.");
            }

            string key = reader.GetString()!;

            reader.Read();

            long value;
            switch (reader.TokenType)
            {
                case JsonTokenType.String:
                    {
                        string raw = reader.GetString()!;
                        if (!long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                        {
                            throw new JsonException($"Invalid long value: {raw}");
                        }

                        break;
                    }

                case JsonTokenType.Number:
                    value = reader.GetInt64();
                    break;
                default:
                    throw new JsonException($"Unsupported token type: {reader.TokenType}");
            }

            result[key] = value;
        }

        throw new JsonException("Unexpected end of JSON.");
    }

    public override void Write(Utf8JsonWriter writer, EndIds value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();

        foreach (KeyValuePair<string, long> pair in value)
        {
            writer.WritePropertyName(pair.Key);
            writer.WriteStringValue(pair.Value.ToString(CultureInfo.InvariantCulture));
        }

        writer.WriteEndObject();
    }
}