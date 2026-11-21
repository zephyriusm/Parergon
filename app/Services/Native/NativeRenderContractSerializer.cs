using System.Text.Json;
using System.Text.Json.Serialization;
using Parergon.App.Models.Native;

namespace Parergon.App.Services.Native;

/// <summary>
/// Serializes the versioned managed-to-native render request as UTF-8 JSON.
/// </summary>
public sealed class NativeRenderContractSerializer
{
    private static readonly JsonSerializerOptions SerializerOptions = CreateSerializerOptions();

    public NativeRenderRequest Deserialize(ReadOnlySpan<byte> utf8Json)
    {
        var request = JsonSerializer.Deserialize<NativeRenderRequest>(utf8Json, SerializerOptions);
        return request ?? throw new JsonException("The native render request cannot be null.");
    }

    public string Serialize(NativeRenderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return JsonSerializer.Serialize(request, SerializerOptions);
    }

    public byte[] SerializeUtf8(NativeRenderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return JsonSerializer.SerializeToUtf8Bytes(request, SerializerOptions);
    }

    /// <summary>
    /// Serializes the current resolved composition object consumed by the Native
    /// Preview ABI. It intentionally omits export input/output wrappers.
    /// </summary>
    public byte[] SerializeCompositionUtf8(NativeCompositionPlan composition)
    {
        ArgumentNullException.ThrowIfNull(composition);

        return JsonSerializer.SerializeToUtf8Bytes(composition, SerializerOptions);
    }

    private static JsonSerializerOptions CreateSerializerOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            WriteIndented = true,
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));

        return options;
    }
}
