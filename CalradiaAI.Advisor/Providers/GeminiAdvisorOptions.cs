namespace CalradiaAI.Advisor.Providers;

/// <summary>
/// Non-secret configuration for <see cref="GeminiHeliumAdvisor"/>.
/// The API key is NEVER stored here; it is read exclusively from the GEMINI_API_KEY
/// process environment variable.
/// </summary>
public sealed record GeminiAdvisorOptions
{
    public const string DefaultModelId = "gemini-helium";
    public const string DefaultThinkingLevel = "LOW";
    public const int DefaultTimeoutSeconds = 120;
    public const int DefaultMaxOutputTokens = 2048;

    public const string FreeTierPrivacyDisclosureTr =
        "Veri bildirimi (Ücretsiz Gemini API): Soru metniniz, etkinse ilgili kampanya bağlamı ve seçili ekran görüntüsü doğrudan Google Gemini API'ye gönderilir. Ücretsiz katman istem ve yanıtları Google tarafından ürün geliştirme ve insan incelemesi için kullanılabilir; hassas veya gizli bilgi paylaşmayın.";

    public string ModelId { get; init; } = DefaultModelId;
    public string ThinkingLevel { get; init; } = DefaultThinkingLevel;
    public int TimeoutSeconds { get; init; } = DefaultTimeoutSeconds;
    public int MaxOutputTokens { get; init; } = DefaultMaxOutputTokens;
}
