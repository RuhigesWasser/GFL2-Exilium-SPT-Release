using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using SPTarkov.Server.Core.Models.Utils;

namespace Gfl2.CharacterAppearance.Server;

public sealed class EchelonPrepareRequest : IRequestData
{
	public int protocol { get; set; } = 1;

	[JsonConverter(typeof(DemoTierConverter))]
    public int demoTier { get; set; } = 3;

	public string location { get; set; } = "factory4_day";

	public EchelonSlotRequest[]? slots { get; set; }
}

internal sealed class DemoTierConverter : JsonConverter<int>
{
    public override int Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int n) && n == 5) return 5;
        reader.Skip();
        return 3;
    }
    public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options)
        => writer.WriteNumberValue(value == 5 ? 5 : 3);
}
