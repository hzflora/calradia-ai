using System.Text.Json;
using System.Text.Json.Serialization;
using CalradiaAI.Advisor.Models;

namespace CalradiaAI.Advisor.Serialization;

public static class AdvisorJsonSerializer
{
    public static JsonSerializerOptions DefaultOptions { get; } = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,
            WriteIndented = false
        };
        return options;
    }

    public static string SerializeEnvelope(AdvisorContextEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return JsonSerializer.Serialize(envelope, DefaultOptions);
    }

    public static AdvisorContextEnvelope? DeserializeEnvelope(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        return JsonSerializer.Deserialize<AdvisorContextEnvelope>(json, DefaultOptions);
    }

    public static string SerializeRequest(AdvisorContextRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return JsonSerializer.Serialize(request, DefaultOptions);
    }

    public static AdvisorContextRequest? DeserializeRequest(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        return JsonSerializer.Deserialize<AdvisorContextRequest>(json, DefaultOptions);
    }
}
