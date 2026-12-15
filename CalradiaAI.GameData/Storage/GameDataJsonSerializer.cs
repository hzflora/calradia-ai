using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using CalradiaAI.GameData.Models;
using CalradiaAI.GameData.Validation;

namespace CalradiaAI.GameData.Storage;

public static class GameDataJsonSerializer
{
    public static JsonSerializerOptions CreateOptions(bool indented = true) => new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = indented,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string Serialize(GameDataDataset dataset, bool indented = true)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        return JsonSerializer.Serialize(dataset, CreateOptions(indented));
    }

    public static GameDataDataset Deserialize(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidDataException("GameData JSON payload is empty.");
        }

        var dataset = JsonSerializer.Deserialize<GameDataDataset>(json, CreateOptions())
            ?? throw new InvalidDataException("GameData JSON deserialized to null.");

        DatasetValidator.ValidateLoadedDataset(dataset);
        return dataset;
    }
}
