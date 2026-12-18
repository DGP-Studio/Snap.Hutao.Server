// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Snap.Hutao.Server.Model.AbyssBackup;
using Snap.Hutao.Server.Model.AbyssBackup.Payload;
using Snap.Hutao.Server.Model.Entity.AbyssBackup;

namespace Snap.Hutao.Server.Service.AbyssBackup;

internal static class AbyssPayload
{
    private const int SchemaVersion = 1;
    private const int MaxPayloadBytes = 1024 * 1024;
    private const int MaxExtensionBytes = 16 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        MaxDepth = 32,
    };

    // Include optional properties here so nulls in known columns never become extension data.
    private static readonly JsonSerializerOptions Shape = new(Options) { DefaultIgnoreCondition = JsonIgnoreCondition.Never };

    public static AbyssRecord Parse(AbyssUploadItem item)
    {
        if (item.Payload.ValueKind != JsonValueKind.Object || Encoding.UTF8.GetByteCount(item.Payload.GetRawText()) > MaxPayloadBytes)
        {
            throw new JsonException();
        }

        int budget = 4096;
        try
        {
            Validate(item.Payload, 0, ref budget);
        }
        catch (InvalidOperationException ex)
        {
            // JsonElement defers decoding escaped UTF-16 until the property name is read.
            throw new JsonException("Invalid Unicode in backup JSON.", ex);
        }

        object source = item.Kind switch
        {
            AbyssKind.SpiralAbyss => item.Payload.Deserialize<SpiralAbyss>(Options)!,
            AbyssKind.RoleCombat => item.Payload.Deserialize<RoleCombatData>(Options)!,
            AbyssKind.HardChallenge => item.Payload.Deserialize<HardChallengeData>(Options)!,
            _ => throw new JsonException(),
        };

        AbyssRecord record = new() { Kind = item.Kind, ScheduleId = item.ScheduleId, SchemaVersion = SchemaVersion };
        int remaining = MaxExtensionBytes;
        JsonElement known = JsonSerializer.SerializeToElement(source, Shape);
        CollectExtensions(item.Payload, known, string.Empty, record.Extensions, ref remaining);
        switch (source)
        {
            case SpiralAbyss spiral:
                SpiralMapper.Store(record, spiral);
                break;
            case RoleCombatData theater:
                TheaterMapper.Store(record, theater);
                break;
            case HardChallengeData hard:
                HardChallengeMapper.Store(record, hard);
                break;
            default:
                throw new JsonException();
        }

        if (record.Battles.Count > 128 || record.Battles.Any(b => b.Avatars.Count > 16 || b.DurationSeconds < 0))
        {
            throw new JsonException();
        }

        record.ContentHash = SHA256.HashData(CanonicalBytes(Combine(source, record.Extensions)));
        return record;
    }

    public static JsonElement Restore(AbyssRecord record)
    {
        if (record.SchemaVersion != SchemaVersion)
        {
            throw new InvalidDataException("Unsupported abyss record version.");
        }

        object source = record.Kind switch
        {
            AbyssKind.SpiralAbyss => SpiralMapper.Restore(record),
            AbyssKind.RoleCombat => TheaterMapper.Restore(record),
            AbyssKind.HardChallenge => HardChallengeMapper.Restore(record),
            _ => throw new InvalidDataException(),
        };
        JsonElement restored = Combine(source, record.Extensions);
        if (!SHA256.HashData(CanonicalBytes(restored)).AsSpan().SequenceEqual(record.ContentHash))
        {
            throw new InvalidDataException("Abyss record failed integrity validation.");
        }

        return restored;
    }

    internal static string CanonicalKey(RoleCombatSplendourBuffLevelEffect effect)
    {
        return Encoding.UTF8.GetString(CanonicalBytes(JsonSerializer.SerializeToElement(effect, Options)));
    }

    private static void Validate(JsonElement element, int depth, ref int budget)
    {
        if (depth > 28)
        {
            throw new JsonException();
        }

        if (element.ValueKind == JsonValueKind.Array)
        {
            budget -= element.GetArrayLength();
            if (budget < 0)
            {
                throw new JsonException();
            }

            foreach (JsonElement child in element.EnumerateArray())
            {
                Validate(child, depth + 1, ref budget);
            }
        }
        else if (element.ValueKind == JsonValueKind.Object)
        {
            // The desktop client reads JSON case-insensitively. A second spelling could
            // otherwise be restored as an extension and override a validated field.
            HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (!names.Add(property.Name) || names.Count > 256)
                {
                    throw new JsonException();
                }

                Validate(property.Value, depth + 1, ref budget);
            }
        }
    }

    private static void CollectExtensions(JsonElement input, JsonElement shape, string path, List<AbyssExtension> extensions, ref int remaining, bool linkMap = false)
    {
        if (input.ValueKind == JsonValueKind.Array)
        {
            int i = 0;
            using JsonElement.ArrayEnumerator elements = shape.EnumerateArray();
            foreach (JsonElement child in input.EnumerateArray())
            {
                // Only mapped lists reach this walk. Unknown subtrees are stored intact.
                if (child.ValueKind == JsonValueKind.Null || !elements.MoveNext())
                {
                    throw new JsonException();
                }

                CollectExtensions(child, elements.Current, $"{path}/{i}", extensions, ref remaining);
                i++;
            }
        }
        else if (input.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in input.EnumerateObject())
            {
                string childPath = path + "/" + property.Name.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);
                if (shape.TryGetProperty(property.Name, out JsonElement known))
                {
                    CollectExtensions(property.Value, known, childPath, extensions, ref remaining, property.Name == "links");
                    continue;
                }

                // Non-canonical dictionary keys (e.g. "02") must not be reattached
                // alongside their normalized numeric key ("2") during restore.
                if (linkMap || shape.EnumerateObject().Any(p => string.Equals(p.Name, property.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    throw new JsonException();
                }

                string value = property.Value.GetRawText();
                remaining -= Encoding.UTF8.GetByteCount(childPath) + Encoding.UTF8.GetByteCount(value);
                if (remaining < 0 || extensions.Count >= 128)
                {
                    throw new JsonException();
                }

                extensions.Add(new() { Path = childPath, Value = value });
            }
        }
    }

    private static JsonElement Combine(object source, List<AbyssExtension> extensions)
    {
        if (extensions.Count == 0)
        {
            return JsonSerializer.SerializeToElement(source, Options);
        }

        JsonNode root = JsonSerializer.SerializeToNode(source, Options)!;
        foreach (AbyssExtension extension in extensions)
        {
            if (!extension.Path.StartsWith('/'))
            {
                throw new InvalidDataException("Invalid abyss extension path.");
            }

            string[] segments = extension.Path[1..].Split('/').Select(s => s.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal)).ToArray();
            JsonNode parent = root;
            foreach (string segment in segments[..^1])
            {
                parent = parent switch
                {
                    JsonArray list when int.TryParse(segment, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int slot)
                        && slot < list.Count && list[slot] is JsonNode child => child,
                    JsonObject obj when obj[segment] is JsonNode child => child,
                    _ => throw new InvalidDataException("Missing abyss extension parent."),
                };
            }

            if (parent is not JsonObject target || target.ContainsKey(segments[^1]))
            {
                throw new InvalidDataException("Conflicting abyss extension.");
            }

            target.Add(segments[^1], JsonNode.Parse(extension.Value));
        }

        return JsonSerializer.SerializeToElement(root, Options);
    }

    private static byte[] CanonicalBytes(JsonElement element)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream, new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            WriteCanonical(element, writer);
        }

        return stream.ToArray();
    }

    private static void WriteCanonical(JsonElement element, Utf8JsonWriter writer)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (JsonProperty property in element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonical(property.Value, writer);
                }

                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (JsonElement item in element.EnumerateArray())
                {
                    WriteCanonical(item, writer);
                }

                writer.WriteEndArray();
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }
}
