using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using CalradiaAI.Advisor.Models;
using CalradiaAI.Advisor.Providers;
using CalradiaAI.Advisor.Routing;
using CalradiaAI.Contracts;
using CalradiaAI.Speech;
using CalradiaAI.Web.Hubs;
using CalradiaAI.Web.Models;
using CalradiaAI.Web.Services;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;

var app = WebDashboardApp.Create(args);
app.Run();

public static class WebDashboardApp
{
    public const string DefaultHost = "127.0.0.1";
    public const int DefaultPort = 5187;

    public static WebApplication Create(
        string[]? args = null,
        DashboardOptions? options = null,
        TimeProvider? timeProvider = null,
        int? portOverride = null,
        string? contentRootOverride = null,
        IGameDataMetadataProvider? metadataProviderOverride = null,
        IGameDataRepositoryProvider? repositoryProviderOverride = null,
        IAdvisorProvider? advisorProviderOverride = null,
        IVoiceSessionService? voiceSessionServiceOverride = null,
        IGeminiApiKeyStore? apiKeyStoreOverride = null)
    {
        var effectiveContentRoot = contentRootOverride;
        if (string.IsNullOrWhiteSpace(effectiveContentRoot) &&
            Directory.Exists(Path.Combine(AppContext.BaseDirectory, "wwwroot")))
        {
            effectiveContentRoot = AppContext.BaseDirectory;
        }

        var webOptions = new WebApplicationOptions
        {
            Args = args ?? Array.Empty<string>(),
            ContentRootPath = effectiveContentRoot
        };

        var builder = WebApplication.CreateBuilder(webOptions);
        if (advisorProviderOverride is null && voiceSessionServiceOverride is null)
        {
            builder.Logging.AddProvider(new WebDiagnosticFileLoggerProvider());
        }

        var listenPort = portOverride ?? DefaultPort;
        var effectiveOptions = options ?? new DashboardOptions();
        var effectiveTimeProvider = timeProvider ?? TimeProvider.System;

        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.Listen(IPAddress.Loopback, listenPort);
            kestrel.Limits.MaxRequestBodySize = SnapshotConstants.MaxV8PayloadBytes;
        });

        builder.Services.ConfigureHttpJsonOptions(json =>
        {
            json.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
            json.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
            json.SerializerOptions.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
            json.SerializerOptions.Converters.Add(new CampaignSnapshotJsonConverter());
        });

        builder.Services.AddSingleton(effectiveOptions);
        builder.Services.AddSingleton(effectiveTimeProvider);
        builder.Services.AddSingleton<SnapshotStore>();

        if (repositoryProviderOverride is not null)
        {
            builder.Services.AddSingleton(repositoryProviderOverride);
        }
        else if (metadataProviderOverride is GameDataMetadataProvider concreteMetadata)
        {
            builder.Services.AddSingleton(concreteMetadata.RepositoryProvider);
        }
        else
        {
            builder.Services.AddSingleton<IGameDataRepositoryProvider, SharedGameDataRepositoryProvider>();
        }

        if (metadataProviderOverride is not null)
        {
            builder.Services.AddSingleton(metadataProviderOverride);
        }
        else
        {
            builder.Services.AddSingleton<IGameDataMetadataProvider, GameDataMetadataProvider>();
        }

        builder.Services.AddSingleton<IPartyRosterPresentationService, PartyRosterPresentationService>();
        builder.Services.AddSingleton<ILiveArmyAnalysisService, LiveArmyAnalysisService>();
        builder.Services.AddSingleton<IStaticGameDataRetriever, StaticGameDataRetriever>();
        builder.Services.AddSingleton<ISettlementIntelligenceService, SettlementIntelligenceService>();
        builder.Services.AddSingleton<IKingdomIntelligenceService, KingdomIntelligenceService>();
        builder.Services.AddSingleton<IPartyUpgradeIntelligenceService, PartyUpgradeIntelligenceService>();
        builder.Services.AddSingleton<IPrisonerRecruitmentIntelligenceService, PrisonerRecruitmentIntelligenceService>();
        builder.Services.AddSingleton<IBattleIntelligenceService, BattleIntelligenceService>();
        builder.Services.AddSingleton<IAdvisorContextService, AdvisorContextService>();
#if CALRADIA_PACKAGED_COMPANION
        IGeminiApiKeyStore defaultApiKeyStore = WindowsCredentialApiKeyStore.CreateForPackagedCompanion();
#else
        IGeminiApiKeyStore defaultApiKeyStore = WindowsCredentialApiKeyStore.Default;
#endif
        var effectiveApiKeyStore = apiKeyStoreOverride ?? defaultApiKeyStore;
        builder.Services.AddSingleton<IGeminiApiKeyStore>(effectiveApiKeyStore);

        if (advisorProviderOverride is not null)
        {
            builder.Services.AddSingleton(advisorProviderOverride);
        }
        else
        {
            builder.Services.AddSingleton<IAdvisorProvider>(sp =>
            {
                var keyStore = sp.GetRequiredService<IGeminiApiKeyStore>();
                var sharedClient = new GeminiGenerateContentClient(() => keyStore.GetApiKey());
                return new AdvisorModelRouter(sharedClient: sharedClient);
            });
        }
        builder.Services.AddSingleton<IConversationHistoryStore, ConversationHistoryStore>();
        builder.Services.AddSingleton<IInGameAdvisorService, InGameAdvisorService>();
        SpeechAssetResolutionReport? speechResolutionReport = null;
        if (voiceSessionServiceOverride is not null)
        {
            builder.Services.AddSingleton(voiceSessionServiceOverride);
        }
        else
        {
            var (speechSettings, resolutionReport) = SpeechAssetLocator.LoadForCompanionWithReport(
                contentRoot: contentRootOverride ?? builder.Environment.ContentRootPath);
            speechResolutionReport = resolutionReport;
            builder.Services.AddSingleton(speechSettings);
            builder.Services.AddSingleton(resolutionReport);
            builder.Services.AddSingleton<ISpeechVocabularyProvider>(sp =>
            {
                var store = sp.GetRequiredService<SnapshotStore>();
                var metadata = sp.GetRequiredService<IGameDataMetadataProvider>();
                var repoProvider = sp.GetRequiredService<IGameDataRepositoryProvider>();
                return new BannerlordTurkishVocabularyProvider(
                    dynamicTermsFactory: () => BuildCuratedDynamicVocabularyTerms(store, metadata, repoProvider));
            });
            builder.Services.AddSingleton<SpeechServices>(sp =>
                new SpeechServices(
                    sp.GetRequiredService<SpeechSettings>(),
                    sp.GetRequiredService<ISpeechVocabularyProvider>()));
            builder.Services.AddSingleton<ISpeechTranscriber>(sp => sp.GetRequiredService<SpeechServices>());
            builder.Services.AddSingleton<ISpeechSynthesizer>(sp => sp.GetRequiredService<SpeechServices>());
            builder.Services.AddSingleton<IAudioPlayer>(sp => sp.GetRequiredService<SpeechServices>());
            builder.Services.AddSingleton<IAudioCaptureFactory, NAudioCaptureFactory>();
            builder.Services.AddSingleton<ITurkishSpeechRecoveryService, TurkishSpeechRecoveryService>();
            builder.Services.AddSingleton<IVoiceSessionService, VoiceSessionService>();
        }
        builder.Services.AddHostedService<StalenessMonitorService>();
        builder.Services.AddSignalR().AddJsonProtocol(protocol =>
        {
            protocol.PayloadSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
            protocol.PayloadSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
            protocol.PayloadSerializerOptions.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
            protocol.PayloadSerializerOptions.Converters.Add(new CampaignSnapshotJsonConverter());
        });

        var app = builder.Build();

        if (speechResolutionReport is not null)
        {
            var startupLogger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("CalradiaAI.Speech");
            var initialVoice = app.Services.GetRequiredService<IVoiceSessionService>().GetStatus();
            startupLogger.LogInformation(
                "Speech asset root resolved: Root={Root} | Reason={Reason} | Whisper={WhisperCode} (Exe={ExeOk}, Model={ModelOk}) | Piper={PiperOk} | Mic={MicOk} ({MicIndex}:{MicName})",
                speechResolutionReport.ResolvedRoot,
                speechResolutionReport.SelectionReason,
                initialVoice.WhisperStatusCode,
                initialVoice.WhisperExeExists,
                initialVoice.WhisperModelExists,
                initialVoice.PiperAvailable,
                initialVoice.MicrophoneAvailable,
                initialVoice.SelectedMicIndex,
                initialVoice.MicrophoneName ?? "-");
        }

        app.Lifetime.ApplicationStopping.Register(() =>
        {
            try
            {
                app.Services.GetService<IVoiceSessionService>()?.Dispose();
            }
            catch
            {
            }
        });

        // Enforce loopback-only access and block DNS rebinding or cross-origin requests.
        app.Use(async (context, next) =>
        {
            if (!IsLoopbackClient(context.Connection.RemoteIpAddress))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new { error = "Yalnızca yerel (127.0.0.1) istemcilere izin verilir." });
                return;
            }

            if (!IsAllowedLoopbackHost(context.Request.Host))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new { error = "Geçersiz yerel Host başlığı." });
                return;
            }

            if (context.Request.Headers.TryGetValue("Origin", out var originValues))
            {
                var origin = originValues.ToString();
                if (!IsAllowedLocalOrigin(origin, context.Request.Host))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    await context.Response.WriteAsJsonAsync(new { error = "Yalnızca yerel kaynak (Origin) isteklerine izin verilir." });
                    return;
                }
            }

            await next();
        });

        app.UseDefaultFiles();
        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = ctx =>
            {
                ctx.Context.Response.Headers.CacheControl = "no-store";
            }
        });

        app.MapGet("/api/health", (SnapshotStore store, TimeProvider clock, IGeminiApiKeyStore apiKeyStore) =>
        {
            var state = store.GetCurrentState();
            return Results.Ok(new
            {
                status = "ok",
                service = "CalradiaAI.Web",
                version = typeof(WebDashboardApp).Assembly.GetName().Version?.ToString() ?? "0.5.1.1",
                utcNow = clock.GetUtcNow(),
                supportedSchemaVersion = SnapshotConstants.SupportedSchemaVersion,
                latestSchemaVersion = SnapshotConstants.LatestSchemaVersion,
                supportedSchemaVersions = SnapshotConstants.SupportedSchemaVersions,
                maxV1PayloadBytes = SnapshotConstants.MaxPayloadBytes,
                maxV2PayloadBytes = SnapshotConstants.MaxV2PayloadBytes,
                maxV3PayloadBytes = SnapshotConstants.MaxV3PayloadBytes,
                maxV4PayloadBytes = SnapshotConstants.MaxV4PayloadBytes,
                maxV5PayloadBytes = SnapshotConstants.MaxV5PayloadBytes,
                maxV6PayloadBytes = SnapshotConstants.MaxV6PayloadBytes,
                maxV7PayloadBytes = SnapshotConstants.MaxV7PayloadBytes,
                maxV8PayloadBytes = SnapshotConstants.MaxV8PayloadBytes,
                connectionStatus = state.ConnectionStatus,
                hasSnapshot = state.HasSnapshot,
                isStale = state.IsStale,
                apiKeyConfigured = apiKeyStore.HasApiKey(),
                apiKeySource = apiKeyStore.GetKeySource(),
                apiKeySourceLabel = apiKeyStore.GetKeySourceLabel()
            });
        });

        app.MapGet("/api/snapshot/latest", (SnapshotStore store) =>
        {
            return Results.Ok(store.GetCurrentState());
        });

        app.MapGet("/api/snapshot/latest/roster-details", (HttpContext httpContext, IPartyRosterPresentationService presentationService) =>
        {
            httpContext.Response.Headers.CacheControl = "no-store";
            return Results.Ok(presentationService.GetLatestRosterDetails());
        });

        app.MapGet("/api/snapshot/latest/army-analysis", (HttpContext httpContext, ILiveArmyAnalysisService analysisService) =>
        {
            httpContext.Response.Headers.CacheControl = "no-store";
            return Results.Ok(analysisService.GetLatestArmyAnalysis());
        });

        app.MapPost("/api/advisor/context", async (
            HttpContext httpContext,
            IAdvisorContextService advisorContextService,
            CancellationToken cancellationToken) =>
        {
            httpContext.Response.Headers.CacheControl = "no-store";

            var bodySizeFeature = httpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if (bodySizeFeature is { IsReadOnly: false })
            {
                bodySizeFeature.MaxRequestBodySize = AdvisorContextConstants.MaxRequestBodyBytes;
            }

            if (httpContext.Request.ContentLength is > AdvisorContextConstants.MaxRequestBodyBytes)
            {
                httpContext.Response.Headers.Connection = "close";
                return Results.Json(
                    new { error = $"Request body cannot exceed {AdvisorContextConstants.MaxRequestBodyBytes} bytes." },
                    statusCode: StatusCodes.Status413PayloadTooLarge);
            }

            byte[] payload;
            try
            {
                var (bytes, tooLarge) = await ReadBoundedBodyAsync(
                    httpContext.Request.Body,
                    AdvisorContextConstants.MaxRequestBodyBytes,
                    cancellationToken);

                if (tooLarge)
                {
                    httpContext.Response.Headers.Connection = "close";
                    return Results.Json(
                        new { error = $"Request body cannot exceed {AdvisorContextConstants.MaxRequestBodyBytes} bytes." },
                        statusCode: StatusCodes.Status413PayloadTooLarge);
                }

                payload = bytes;
            }
            catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
            {
                httpContext.Response.Headers.Connection = "close";
                return Results.Json(
                    new { error = $"Request body cannot exceed {AdvisorContextConstants.MaxRequestBodyBytes} bytes." },
                    statusCode: StatusCodes.Status413PayloadTooLarge);
            }

            if (payload.Length == 0)
            {
                return Results.BadRequest(new { error = "Request body is required." });
            }

            string jsonText;
            try
            {
                var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
                jsonText = strictUtf8.GetString(payload);
            }
            catch (DecoderFallbackException)
            {
                return Results.BadRequest(new { error = "Request body must be valid UTF-8." });
            }

            string? question;
            try
            {
                using var doc = JsonDocument.Parse(jsonText);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return Results.BadRequest(new { error = "Request body must be a JSON object." });
                }

                if (!doc.RootElement.TryGetProperty("question", out var questionProp) ||
                    questionProp.ValueKind != JsonValueKind.String)
                {
                    return Results.BadRequest(new { error = "Field 'question' must be a non-empty string." });
                }

                question = questionProp.GetString();
            }
            catch (JsonException)
            {
                return Results.BadRequest(new { error = "Malformed JSON payload." });
            }

            var trimmedQuestion = question?.Trim();
            if (string.IsNullOrWhiteSpace(trimmedQuestion))
            {
                return Results.BadRequest(new { error = "Field 'question' cannot be empty." });
            }

            if (trimmedQuestion.Length > AdvisorContextConstants.MaxQuestionLength)
            {
                return Results.BadRequest(new
                {
                    error = $"Field 'question' cannot exceed {AdvisorContextConstants.MaxQuestionLength} characters."
                });
            }

            var envelope = advisorContextService.BuildContext(trimmedQuestion);
            return Results.Ok(envelope);
        });

        app.MapGet("/api/advisor/status", async (
            HttpContext httpContext,
            IInGameAdvisorService inGameAdvisorService,
            CancellationToken cancellationToken) =>
        {
            httpContext.Response.Headers.CacheControl = "no-store";
            var status = await inGameAdvisorService.GetStatusAsync(cancellationToken);
            return Results.Ok(status);
        });

        app.MapPost("/api/advisor/api-key", async (
            HttpContext httpContext,
            IGeminiApiKeyStore apiKeyStore,
            CancellationToken cancellationToken) =>
        {
            httpContext.Response.Headers.CacheControl = "no-store";
            var (payload, tooLarge) = await ReadBoundedBodyAsync(httpContext.Request.Body, 2048, cancellationToken);
            if (tooLarge)
            {
                return Results.Json(
                    new { saved = false, apiKeyConfigured = apiKeyStore.HasApiKey(), apiKeySource = apiKeyStore.GetKeySource(), messageTr = "API anahtarı isteği çok büyük." },
                    statusCode: StatusCodes.Status413PayloadTooLarge);
            }

            if (payload.Length == 0)
            {
                return Results.BadRequest(new { saved = false, apiKeyConfigured = apiKeyStore.HasApiKey(), apiKeySource = apiKeyStore.GetKeySource(), messageTr = "API anahtarı boş olamaz." });
            }

            string? rawKey;
            try
            {
                var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
                var jsonText = strictUtf8.GetString(payload);
                using var doc = JsonDocument.Parse(jsonText);
                if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                    !doc.RootElement.TryGetProperty("apiKey", out var keyProp) ||
                    keyProp.ValueKind != JsonValueKind.String)
                {
                    return Results.BadRequest(new { saved = false, apiKeyConfigured = apiKeyStore.HasApiKey(), apiKeySource = apiKeyStore.GetKeySource(), messageTr = "Geçerli bir apiKey alanı gereklidir." });
                }

                rawKey = keyProp.GetString()?.Trim();
            }
            catch (Exception)
            {
                return Results.BadRequest(new { saved = false, apiKeyConfigured = apiKeyStore.HasApiKey(), apiKeySource = apiKeyStore.GetKeySource(), messageTr = "API anahtarı JSON isteği okunamadı." });
            }

            if (string.IsNullOrWhiteSpace(rawKey) || rawKey.Length > 512 || rawKey.Any(char.IsControl))
            {
                return Results.BadRequest(new { saved = false, apiKeyConfigured = apiKeyStore.HasApiKey(), apiKeySource = apiKeyStore.GetKeySource(), messageTr = "Geçerli bir Gemini API anahtarı gir." });
            }

            try
            {
                var saved = apiKeyStore.SaveApiKey(rawKey);
                if (!saved)
                {
                    return Results.Json(
                        new { saved = false, apiKeyConfigured = apiKeyStore.HasApiKey(), apiKeySource = apiKeyStore.GetKeySource(), messageTr = "API anahtarı Windows Kimlik Bilgisi Yöneticisi'ne kaydedilemedi." },
                        statusCode: StatusCodes.Status500InternalServerError);
                }

                return Results.Ok(new
                {
                    saved = true,
                    apiKeyConfigured = apiKeyStore.HasApiKey(),
                    apiKeySource = apiKeyStore.GetKeySource(),
                    apiKeySourceLabel = apiKeyStore.GetKeySourceLabel(),
                    messageTr = "Gemini API anahtarı Windows Kimlik Bilgisi Yöneticisi'ne güvenle kaydedildi."
                });
            }
            catch (Exception)
            {
                return Results.Json(
                    new { saved = false, apiKeyConfigured = apiKeyStore.HasApiKey(), apiKeySource = apiKeyStore.GetKeySource(), messageTr = "API anahtarı kaydedilirken bir hata oluştu." },
                    statusCode: StatusCodes.Status500InternalServerError);
            }
        });

        app.MapDelete("/api/advisor/api-key", (
            HttpContext httpContext,
            IGeminiApiKeyStore apiKeyStore) =>
        {
            httpContext.Response.Headers.CacheControl = "no-store";
            var deleted = apiKeyStore.DeleteApiKey();
            var stillConfigured = apiKeyStore.HasApiKey();
            var source = apiKeyStore.GetKeySource();
            var sourceLabel = apiKeyStore.GetKeySourceLabel();
            var message = stillConfigured && string.Equals(source, WindowsCredentialApiKeyStore.SourceEnvironmentVariable, StringComparison.Ordinal)
                ? "Kayıtlı anahtar silindi; geliştirici ortam değişkeni (GEMINI_API_KEY) etkin."
                : "Kayıtlı Gemini API anahtarı silindi. Devam etmek için yeni bir anahtar girip kaydet.";

            return Results.Ok(new
            {
                deleted,
                apiKeyConfigured = stillConfigured,
                apiKeySource = source,
                apiKeySourceLabel = sourceLabel,
                messageTr = message
            });
        });

        app.MapPost("/api/advisor/api-key/test", async (
            HttpContext httpContext,
            IGeminiApiKeyStore apiKeyStore,
            IInGameAdvisorService inGameAdvisorService,
            CancellationToken cancellationToken) =>
        {
            httpContext.Response.Headers.CacheControl = "no-store";
            var (succeeded, messageTr) = await inGameAdvisorService.TestApiKeyAsync(cancellationToken);
            return Results.Ok(new
            {
                succeeded,
                apiKeyConfigured = apiKeyStore.HasApiKey(),
                apiKeySource = apiKeyStore.GetKeySource(),
                apiKeySourceLabel = apiKeyStore.GetKeySourceLabel(),
                messageTr
            });
        });

        app.MapPost("/api/advisor/ask", async (
            HttpContext httpContext,
            IInGameAdvisorService inGameAdvisorService,
            CancellationToken cancellationToken) =>
        {
            httpContext.Response.Headers.CacheControl = "no-store";

            var bodySizeFeature = httpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if (bodySizeFeature is { IsReadOnly: false })
            {
                bodySizeFeature.MaxRequestBodySize = AdvisorContextConstants.MaxRequestBodyBytes;
            }

            if (httpContext.Request.ContentLength is > AdvisorContextConstants.MaxRequestBodyBytes)
            {
                httpContext.Response.Headers.Connection = "close";
                return Results.Json(
                    new { succeeded = false, errorMessageTr = $"İstek gövdesi {AdvisorContextConstants.MaxRequestBodyBytes} baytı aşamaz." },
                    statusCode: StatusCodes.Status413PayloadTooLarge);
            }

            byte[] payload;
            try
            {
                var (bytes, tooLarge) = await ReadBoundedBodyAsync(
                    httpContext.Request.Body,
                    AdvisorContextConstants.MaxRequestBodyBytes,
                    cancellationToken);

                if (tooLarge)
                {
                    httpContext.Response.Headers.Connection = "close";
                    return Results.Json(
                        new { succeeded = false, errorMessageTr = $"İstek gövdesi {AdvisorContextConstants.MaxRequestBodyBytes} baytı aşamaz." },
                        statusCode: StatusCodes.Status413PayloadTooLarge);
                }

                payload = bytes;
            }
            catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
            {
                httpContext.Response.Headers.Connection = "close";
                return Results.Json(
                    new { succeeded = false, errorMessageTr = $"İstek gövdesi {AdvisorContextConstants.MaxRequestBodyBytes} baytı aşamaz." },
                    statusCode: StatusCodes.Status413PayloadTooLarge);
            }

            if (payload.Length == 0)
            {
                return Results.BadRequest(new { succeeded = false, errorMessageTr = "Soru gövdesi boş olamaz." });
            }

            string jsonText;
            try
            {
                var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
                jsonText = strictUtf8.GetString(payload);
            }
            catch (DecoderFallbackException)
            {
                return Results.BadRequest(new { succeeded = false, errorMessageTr = "İstek geçerli UTF-8 biçiminde olmalıdır." });
            }

            string? question;
            var useCampaignContext = true;
            try
            {
                using var doc = JsonDocument.Parse(jsonText);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return Results.BadRequest(new { succeeded = false, errorMessageTr = "İstek gövdesi JSON nesnesi olmalıdır." });
                }

                if (!doc.RootElement.TryGetProperty("question", out var questionProp) ||
                    questionProp.ValueKind != JsonValueKind.String)
                {
                    return Results.BadRequest(new { succeeded = false, errorMessageTr = "Geçerli bir soru metni girilmelidir." });
                }

                question = questionProp.GetString();

                if (doc.RootElement.TryGetProperty("useCampaignContext", out var ctxProp))
                {
                    if (ctxProp.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    {
                        return Results.BadRequest(new { succeeded = false, errorMessageTr = "useCampaignContext alanı mantıksal (true/false) olmalıdır." });
                    }
                    useCampaignContext = ctxProp.GetBoolean();
                }
            }
            catch (JsonException)
            {
                return Results.BadRequest(new { succeeded = false, errorMessageTr = "JSON isteği okunamadı." });
            }

            var trimmedQuestion = question?.Trim();
            if (string.IsNullOrWhiteSpace(trimmedQuestion))
            {
                return Results.BadRequest(new { succeeded = false, errorMessageTr = "Önce bir soru yaz." });
            }

            if (trimmedQuestion.Length > AdvisorContextConstants.MaxQuestionLength)
            {
                return Results.BadRequest(new
                {
                    succeeded = false,
                    errorMessageTr = $"Soru en fazla {AdvisorContextConstants.MaxQuestionLength} karakter olabilir."
                });
            }

            try
            {
                var result = await inGameAdvisorService.AskAsync(trimmedQuestion, useCampaignContext, cancellationToken);
                return Results.Ok(result);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return Results.Json(
                    new { succeeded = false, errorMessageTr = "İstek iptal edildi." },
                    statusCode: 499);
            }
        });

        app.MapGet("/api/advisor/history", (
            HttpContext httpContext,
            IConversationHistoryStore historyStore) =>
        {
            httpContext.Response.Headers.CacheControl = "no-store";
            return Results.Ok(historyStore.GetSnapshot());
        });

        app.MapPost("/api/advisor/config", async (
            HttpContext httpContext,
            IInGameAdvisorService inGameAdvisorService,
            CancellationToken cancellationToken) =>
        {
            httpContext.Response.Headers.CacheControl = "no-store";
            var (payload, tooLarge) = await ReadBoundedBodyAsync(httpContext.Request.Body, 2048, cancellationToken);
            if (tooLarge)
            {
                return Results.Json(
                    new { accepted = false, errorMessageTr = "Yapılandırma isteği çok büyük." },
                    statusCode: StatusCodes.Status413PayloadTooLarge);
            }

            if (payload.Length == 0)
            {
                return Results.BadRequest(new { accepted = false, errorMessageTr = "Yapılandırma gövdesi boş olamaz." });
            }

            string? rawMode;
            try
            {
                using var doc = JsonDocument.Parse(payload);
                if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                    !doc.RootElement.TryGetProperty("routingMode", out var modeProp) ||
                    modeProp.ValueKind != JsonValueKind.String)
                {
                    return Results.BadRequest(new { accepted = false, errorMessageTr = "Geçerli bir routingMode değeri gereklidir." });
                }

                rawMode = modeProp.GetString()?.Trim();
            }
            catch (JsonException)
            {
                return Results.BadRequest(new { accepted = false, errorMessageTr = "JSON yapılandırması okunamadı." });
            }

            if (string.IsNullOrWhiteSpace(rawMode) ||
                (!string.Equals(rawMode, AdvisorRoutingModes.Auto, StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(rawMode, AdvisorRoutingModes.Gemma26BOnly, StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(rawMode, AdvisorRoutingModes.FlashLiteOnly, StringComparison.OrdinalIgnoreCase)))
            {
                return Results.BadRequest(new
                {
                    accepted = false,
                    errorMessageTr = "Desteklenmeyen danışman modu. İzin verilen değerler: Auto, Gemma26BOnly, FlashLiteOnly."
                });
            }

            var parsed = AdvisorRoutingModes.ParseOrDefault(rawMode, AdvisorRoutingMode.Auto);
            var applied = inGameAdvisorService.SetRoutingMode(parsed);
            return Results.Ok(new
            {
                accepted = true,
                routingMode = applied.ToString(),
                routingModeLabelTr = AdvisorRoutingModes.ToDisplayLabelTr(applied)
            });
        });

        app.MapGet("/api/advisor/usage", (
            HttpContext httpContext,
            IInGameAdvisorService inGameAdvisorService) =>
        {
            httpContext.Response.Headers.CacheControl = "no-store";
            var report = inGameAdvisorService.GetUsageReport();
            if (report is null)
            {
                return Results.Ok(new AdvisorUsageReport(
                    GeneratedAtUtc: DateTimeOffset.UtcNow,
                    IsLocalApplicationEstimate: true,
                    EstimateNoticeTr: AdvisorUsageTracker.LocalEstimateNoticeTr,
                    Models: Array.Empty<ModelUsageCounterSnapshot>()));
            }
            return Results.Ok(report);
        });

        app.MapPost("/api/advisor/clear-history", (
            HttpContext httpContext,
            IInGameAdvisorService inGameAdvisorService,
            IConversationHistoryStore historyStore) =>
        {
            httpContext.Response.Headers.CacheControl = "no-store";
            inGameAdvisorService.ClearHistory();
            return Results.Ok(new { cleared = true, historyVersion = historyStore.Version });
        });

        const int maxVoiceControlBodyBytes = 4096;

        app.MapGet("/api/voice/status", (
            HttpContext httpContext,
            IVoiceSessionService voiceSessionService) =>
        {
            httpContext.Response.Headers.CacheControl = "no-store";
            return Results.Ok(voiceSessionService.GetStatus());
        });

        app.MapPost("/api/voice/start", async (
            HttpContext httpContext,
            IVoiceSessionService voiceSessionService,
            CancellationToken cancellationToken) =>
        {
            httpContext.Response.Headers.CacheControl = "no-store";

            var bodySizeFeature = httpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if (bodySizeFeature is { IsReadOnly: false })
            {
                bodySizeFeature.MaxRequestBodySize = maxVoiceControlBodyBytes;
            }

            if (httpContext.Request.ContentLength is > maxVoiceControlBodyBytes)
            {
                httpContext.Response.Headers.Connection = "close";
                return Results.Json(
                    new { accepted = false, errorMessageTr = $"İstek gövdesi {maxVoiceControlBodyBytes} baytı aşamaz." },
                    statusCode: StatusCodes.Status413PayloadTooLarge);
            }

            byte[] payload;
            try
            {
                var (bytes, tooLarge) = await ReadBoundedBodyAsync(
                    httpContext.Request.Body,
                    maxVoiceControlBodyBytes,
                    cancellationToken);

                if (tooLarge)
                {
                    httpContext.Response.Headers.Connection = "close";
                    return Results.Json(
                        new { accepted = false, errorMessageTr = $"İstek gövdesi {maxVoiceControlBodyBytes} baytı aşamaz." },
                        statusCode: StatusCodes.Status413PayloadTooLarge);
                }

                payload = bytes;
            }
            catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
            {
                httpContext.Response.Headers.Connection = "close";
                return Results.Json(
                    new { accepted = false, errorMessageTr = $"İstek gövdesi {maxVoiceControlBodyBytes} baytı aşamaz." },
                    statusCode: StatusCodes.Status413PayloadTooLarge);
            }

            var useCampaignContext = true;
            var speakAnswer = true;
            int? maxDurationSeconds = null;

            if (payload.Length > 0)
            {
                string jsonText;
                try
                {
                    var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
                    jsonText = strictUtf8.GetString(payload);
                }
                catch (DecoderFallbackException)
                {
                    return Results.BadRequest(new { accepted = false, errorMessageTr = "İstek geçerli UTF-8 biçiminde olmalıdır." });
                }

                try
                {
                    using var doc = JsonDocument.Parse(jsonText);
                    if (doc.RootElement.ValueKind != JsonValueKind.Object)
                    {
                        return Results.BadRequest(new { accepted = false, errorMessageTr = "İstek gövdesi JSON nesnesi olmalıdır." });
                    }

                    if (doc.RootElement.TryGetProperty("useCampaignContext", out var ctxProp))
                    {
                        if (ctxProp.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                        {
                            return Results.BadRequest(new { accepted = false, errorMessageTr = "useCampaignContext alanı mantıksal (true/false) olmalıdır." });
                        }
                        useCampaignContext = ctxProp.GetBoolean();
                    }

                    if (doc.RootElement.TryGetProperty("speakAnswer", out var speakProp))
                    {
                        if (speakProp.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                        {
                            return Results.BadRequest(new { accepted = false, errorMessageTr = "speakAnswer alanı mantıksal (true/false) olmalıdır." });
                        }
                        speakAnswer = speakProp.GetBoolean();
                    }

                    if (doc.RootElement.TryGetProperty("maxDurationSeconds", out var maxProp) &&
                        maxProp.ValueKind != JsonValueKind.Null)
                    {
                        if (maxProp.ValueKind != JsonValueKind.Number || !maxProp.TryGetInt32(out var parsedMax))
                        {
                            return Results.BadRequest(new { accepted = false, errorMessageTr = "maxDurationSeconds alanı tam sayı olmalıdır." });
                        }
                        maxDurationSeconds = parsedMax;
                    }
                }
                catch (JsonException)
                {
                    return Results.BadRequest(new { accepted = false, errorMessageTr = "JSON isteği okunamadı." });
                }
            }

            var response = voiceSessionService.StartRecording(
                new VoiceStartRequest(useCampaignContext, speakAnswer, maxDurationSeconds));
            return Results.Ok(response);
        });

        app.MapPost("/api/voice/stop", async (
            HttpContext httpContext,
            IVoiceSessionService voiceSessionService,
            CancellationToken cancellationToken) =>
        {
            httpContext.Response.Headers.CacheControl = "no-store";

            var bodySizeFeature = httpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if (bodySizeFeature is { IsReadOnly: false })
            {
                bodySizeFeature.MaxRequestBodySize = maxVoiceControlBodyBytes;
            }

            if (httpContext.Request.ContentLength is > maxVoiceControlBodyBytes)
            {
                httpContext.Response.Headers.Connection = "close";
                return Results.Json(
                    new { accepted = false, errorMessageTr = $"İstek gövdesi {maxVoiceControlBodyBytes} baytı aşamaz." },
                    statusCode: StatusCodes.Status413PayloadTooLarge);
            }

            byte[] payload;
            try
            {
                var (bytes, tooLarge) = await ReadBoundedBodyAsync(
                    httpContext.Request.Body,
                    maxVoiceControlBodyBytes,
                    cancellationToken);

                if (tooLarge)
                {
                    httpContext.Response.Headers.Connection = "close";
                    return Results.Json(
                        new { accepted = false, errorMessageTr = $"İstek gövdesi {maxVoiceControlBodyBytes} baytı aşamaz." },
                        statusCode: StatusCodes.Status413PayloadTooLarge);
                }

                payload = bytes;
            }
            catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
            {
                httpContext.Response.Headers.Connection = "close";
                return Results.Json(
                    new { accepted = false, errorMessageTr = $"İstek gövdesi {maxVoiceControlBodyBytes} baytı aşamaz." },
                    statusCode: StatusCodes.Status413PayloadTooLarge);
            }

            string? sessionId = null;
            if (payload.Length > 0)
            {
                string jsonText;
                try
                {
                    var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
                    jsonText = strictUtf8.GetString(payload);
                }
                catch (DecoderFallbackException)
                {
                    return Results.BadRequest(new { accepted = false, errorMessageTr = "İstek geçerli UTF-8 biçiminde olmalıdır." });
                }

                try
                {
                    using var doc = JsonDocument.Parse(jsonText);
                    if (doc.RootElement.ValueKind != JsonValueKind.Object)
                    {
                        return Results.BadRequest(new { accepted = false, errorMessageTr = "İstek gövdesi JSON nesnesi olmalıdır." });
                    }

                    if (doc.RootElement.TryGetProperty("sessionId", out var sessionProp) &&
                        sessionProp.ValueKind != JsonValueKind.Null)
                    {
                        if (sessionProp.ValueKind != JsonValueKind.String)
                        {
                            return Results.BadRequest(new { accepted = false, errorMessageTr = "sessionId alanı metin olmalıdır." });
                        }
                        sessionId = sessionProp.GetString();
                    }
                }
                catch (JsonException)
                {
                    return Results.BadRequest(new { accepted = false, errorMessageTr = "JSON isteği okunamadı." });
                }
            }

            var response = await voiceSessionService.StopRecordingAsync(sessionId);
            return Results.Ok(response);
        });

        app.MapPost("/api/voice/cancel", async (
            HttpContext httpContext,
            IVoiceSessionService voiceSessionService) =>
        {
            httpContext.Response.Headers.CacheControl = "no-store";
            var response = await voiceSessionService.CancelAsync();
            return Results.Ok(response);
        });

        app.MapPost("/api/voice/stop-playback", async (
            HttpContext httpContext,
            IVoiceSessionService voiceSessionService) =>
        {
            httpContext.Response.Headers.CacheControl = "no-store";
            var response = await voiceSessionService.StopPlaybackAsync();
            return Results.Ok(response);
        });

        app.MapPost("/api/voice/config", async (
            HttpContext httpContext,
            IVoiceSessionService voiceSessionService,
            CancellationToken cancellationToken) =>
        {
            httpContext.Response.Headers.CacheControl = "no-store";

            var bodySizeFeature = httpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if (bodySizeFeature is { IsReadOnly: false })
            {
                bodySizeFeature.MaxRequestBodySize = maxVoiceControlBodyBytes;
            }

            if (httpContext.Request.ContentLength is > maxVoiceControlBodyBytes)
            {
                httpContext.Response.Headers.Connection = "close";
                return Results.Json(
                    new { applied = false, messageTr = $"İstek gövdesi {maxVoiceControlBodyBytes} baytı aşamaz." },
                    statusCode: StatusCodes.Status413PayloadTooLarge);
            }

            byte[] payload;
            try
            {
                var (bytes, tooLarge) = await ReadBoundedBodyAsync(
                    httpContext.Request.Body,
                    maxVoiceControlBodyBytes,
                    cancellationToken);

                if (tooLarge)
                {
                    httpContext.Response.Headers.Connection = "close";
                    return Results.Json(
                        new { applied = false, messageTr = $"İstek gövdesi {maxVoiceControlBodyBytes} baytı aşamaz." },
                        statusCode: StatusCodes.Status413PayloadTooLarge);
                }

                payload = bytes;
            }
            catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
            {
                httpContext.Response.Headers.Connection = "close";
                return Results.Json(
                    new { applied = false, messageTr = $"İstek gövdesi {maxVoiceControlBodyBytes} baytı aşamaz." },
                    statusCode: StatusCodes.Status413PayloadTooLarge);
            }

            if (payload.Length == 0)
            {
                return Results.BadRequest(new { applied = false, messageTr = "Yapılandırma gövdesi boş olamaz." });
            }

            string jsonText;
            try
            {
                var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
                jsonText = strictUtf8.GetString(payload);
            }
            catch (DecoderFallbackException)
            {
                return Results.BadRequest(new { applied = false, messageTr = "İstek geçerli UTF-8 biçiminde olmalıdır." });
            }

            int? micIndex = null;
            string? micName = null;
            string? whisperExe = null;
            string? whisperModel = null;
            string? piperExe = null;
            string? piperVoice = null;
            int? maxSpeechSeconds = null;
            var resetDefaults = false;

            try
            {
                using var doc = JsonDocument.Parse(jsonText);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return Results.BadRequest(new { applied = false, messageTr = "İstek gövdesi JSON nesnesi olmalıdır." });
                }

                var root = doc.RootElement;
                if (root.TryGetProperty("micDeviceNumber", out var micProp) && micProp.ValueKind != JsonValueKind.Null)
                {
                    if (micProp.ValueKind != JsonValueKind.Number || !micProp.TryGetInt32(out var parsedMic))
                        return Results.BadRequest(new { applied = false, messageTr = "micDeviceNumber tam sayı olmalıdır." });
                    micIndex = parsedMic;
                }

                if (root.TryGetProperty("preferredMicDeviceName", out var micNameProp))
                {
                    if (micNameProp.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
                        return Results.BadRequest(new { applied = false, messageTr = "preferredMicDeviceName metin olmalıdır." });
                    micName = micNameProp.ValueKind == JsonValueKind.Null ? "" : micNameProp.GetString();
                }

                if (root.TryGetProperty("whisperExe", out var weProp) && weProp.ValueKind != JsonValueKind.Null)
                {
                    if (weProp.ValueKind != JsonValueKind.String)
                        return Results.BadRequest(new { applied = false, messageTr = "whisperExe metin olmalıdır." });
                    whisperExe = weProp.GetString();
                }

                if (root.TryGetProperty("whisperModel", out var wmProp) && wmProp.ValueKind != JsonValueKind.Null)
                {
                    if (wmProp.ValueKind != JsonValueKind.String)
                        return Results.BadRequest(new { applied = false, messageTr = "whisperModel metin olmalıdır." });
                    whisperModel = wmProp.GetString();
                }

                if (root.TryGetProperty("piperExe", out var peProp) && peProp.ValueKind != JsonValueKind.Null)
                {
                    if (peProp.ValueKind != JsonValueKind.String)
                        return Results.BadRequest(new { applied = false, messageTr = "piperExe metin olmalıdır." });
                    piperExe = peProp.GetString();
                }

                if (root.TryGetProperty("piperVoice", out var pvProp) && pvProp.ValueKind != JsonValueKind.Null)
                {
                    if (pvProp.ValueKind != JsonValueKind.String)
                        return Results.BadRequest(new { applied = false, messageTr = "piperVoice metin olmalıdır." });
                    piperVoice = pvProp.GetString();
                }

                if (root.TryGetProperty("maxSpeechSeconds", out var msProp) && msProp.ValueKind != JsonValueKind.Null)
                {
                    if (msProp.ValueKind != JsonValueKind.Number || !msProp.TryGetInt32(out var parsedMs))
                        return Results.BadRequest(new { applied = false, messageTr = "maxSpeechSeconds tam sayı olmalıdır." });
                    maxSpeechSeconds = parsedMs;
                }

                if (root.TryGetProperty("resetPathsToDefaults", out var rstProp))
                {
                    if (rstProp.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                        return Results.BadRequest(new { applied = false, messageTr = "resetPathsToDefaults mantıksal olmalıdır." });
                    resetDefaults = rstProp.GetBoolean();
                }
            }
            catch (JsonException)
            {
                return Results.BadRequest(new { applied = false, messageTr = "JSON isteği okunamadı." });
            }

            var result = voiceSessionService.ApplyRuntimeConfig(new VoiceRuntimeConfigRequest(
                MicDeviceNumber: micIndex,
                PreferredMicDeviceName: micName,
                WhisperExe: whisperExe,
                WhisperModel: whisperModel,
                PiperExe: piperExe,
                PiperVoice: piperVoice,
                MaxSpeechSeconds: maxSpeechSeconds,
                ResetPathsToDefaults: resetDefaults));
            return Results.Ok(result);
        });

        app.MapPost("/api/voice/test-mic", async (
            HttpContext httpContext,
            IVoiceSessionService voiceSessionService,
            CancellationToken cancellationToken) =>
        {
            httpContext.Response.Headers.CacheControl = "no-store";
            var result = await voiceSessionService.TestMicrophoneAsync(cancellationToken);
            return Results.Ok(result);
        });

        app.MapPost("/api/voice/confirm", async (
            HttpContext httpContext,
            IVoiceSessionService voiceSessionService,
            CancellationToken cancellationToken) =>
        {
            httpContext.Response.Headers.CacheControl = "no-store";
            string? sessionId = null;
            var (payload, tooLarge) = await ReadBoundedBodyAsync(httpContext.Request.Body, 1024, cancellationToken);
            if (!tooLarge && payload.Length > 0)
            {
                try
                {
                    using var doc = JsonDocument.Parse(payload);
                    if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                        doc.RootElement.TryGetProperty("sessionId", out var sp) &&
                        sp.ValueKind == JsonValueKind.String)
                    {
                        sessionId = sp.GetString();
                    }
                }
                catch (JsonException) { }
            }

            var response = await voiceSessionService.ConfirmPendingInterpretationAsync(sessionId);
            return Results.Ok(response);
        });

        app.MapPost("/api/voice/reject", async (
            HttpContext httpContext,
            IVoiceSessionService voiceSessionService,
            CancellationToken cancellationToken) =>
        {
            httpContext.Response.Headers.CacheControl = "no-store";
            string? sessionId = null;
            var (payload, tooLarge) = await ReadBoundedBodyAsync(httpContext.Request.Body, 1024, cancellationToken);
            if (!tooLarge && payload.Length > 0)
            {
                try
                {
                    using var doc = JsonDocument.Parse(payload);
                    if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                        doc.RootElement.TryGetProperty("sessionId", out var sp) &&
                        sp.ValueKind == JsonValueKind.String)
                    {
                        sessionId = sp.GetString();
                    }
                }
                catch (JsonException) { }
            }

            var response = await voiceSessionService.RejectPendingInterpretationAsync(sessionId);
            return Results.Ok(response);
        });

        app.MapPost("/api/snapshots", async (
            HttpContext httpContext,
            SnapshotStore store,
            IHubContext<GameHub> hubContext,
            TimeProvider clock,
            CancellationToken cancellationToken) =>
        {
            var bodySizeFeature = httpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if (bodySizeFeature is { IsReadOnly: false })
            {
                bodySizeFeature.MaxRequestBodySize = SnapshotConstants.MaxV8PayloadBytes;
            }

            if (httpContext.Request.ContentLength is > SnapshotConstants.MaxV8PayloadBytes)
            {
                httpContext.Response.Headers.Connection = "close";
                return Results.Json(
                    new { error = $"Request body cannot exceed {SnapshotConstants.MaxV8PayloadBytes} bytes (1024 KiB)." },
                    statusCode: StatusCodes.Status413PayloadTooLarge);
            }

            byte[] payload;
            try
            {
                var (bytes, tooLarge) = await ReadBoundedBodyAsync(
                    httpContext.Request.Body,
                    SnapshotConstants.MaxV8PayloadBytes,
                    cancellationToken);

                if (tooLarge)
                {
                    httpContext.Response.Headers.Connection = "close";
                    return Results.Json(
                        new { error = $"Request body cannot exceed {SnapshotConstants.MaxV8PayloadBytes} bytes (1024 KiB)." },
                        statusCode: StatusCodes.Status413PayloadTooLarge);
                }

                payload = bytes;
            }
            catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
            {
                httpContext.Response.Headers.Connection = "close";
                return Results.Json(
                    new { error = $"Request body cannot exceed {SnapshotConstants.MaxV8PayloadBytes} bytes (1024 KiB)." },
                    statusCode: StatusCodes.Status413PayloadTooLarge);
            }

            var parseResult = SnapshotJsonParser.ParseAndValidate(payload, clock.GetUtcNow());
            if (parseResult.PayloadTooLarge)
            {
                httpContext.Response.Headers.Connection = "close";
                return Results.Json(
                    new
                    {
                        error = "Snapshot payload exceeds maximum allowed size for its schema version.",
                        details = parseResult.Errors
                    },
                    statusCode: StatusCodes.Status413PayloadTooLarge);
            }

            if (!parseResult.IsValid || parseResult.Snapshot is null)
            {
                return Results.BadRequest(new
                {
                    error = "Snapshot validation failed.",
                    details = parseResult.Errors
                });
            }

            var outcome = store.ApplyValidatedSnapshot(parseResult.Snapshot);

            await hubContext.Clients.All.SendAsync(GameHub.SnapshotUpdatedEvent, outcome.State, cancellationToken);
            if (outcome.ConnectionStatusChanged)
            {
                await hubContext.Clients.All.SendAsync(GameHub.ConnectionStateChangedEvent, outcome.State, cancellationToken);
            }

            if (outcome.StaleStatusChanged)
            {
                await hubContext.Clients.All.SendAsync(GameHub.StaleStateChangedEvent, outcome.State, cancellationToken);
            }

            return Results.Ok(outcome.State);
        });

        app.MapHub<GameHub>("/hubs/game");

        return app;
    }

    private static bool IsLoopbackClient(IPAddress? remoteIp)
    {
        if (remoteIp is null)
        {
            return true;
        }

        if (remoteIp.IsIPv4MappedToIPv6)
        {
            remoteIp = remoteIp.MapToIPv4();
        }

        return IPAddress.IsLoopback(remoteIp);
    }

    private static bool IsAllowedLoopbackHost(HostString host)
    {
        if (!host.HasValue)
        {
            return false;
        }

        var hostname = host.Host;
        return string.Equals(hostname, "127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(hostname, "localhost", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(hostname, "::1", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsAllowedLocalOrigin(string origin, HostString requestHost)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (!string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var isLoopbackHost = string.Equals(uri.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase);

        if (!isLoopbackHost)
        {
            return false;
        }

        return requestHost.Port is null || uri.Port == requestHost.Port.Value;
    }

    private static async Task<(byte[] Bytes, bool TooLarge)> ReadBoundedBodyAsync(
        Stream body,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        var total = 0;

        while (true)
        {
            var read = await body.ReadAsync(chunk.AsMemory(0, chunk.Length), cancellationToken);
            if (read == 0)
            {
                break;
            }

            total += read;
            if (total > maxBytes)
            {
                return (Array.Empty<byte>(), true);
            }

            buffer.Write(chunk, 0, read);
        }

        return (buffer.ToArray(), false);
    }

    private static IEnumerable<string> BuildCuratedDynamicVocabularyTerms(
        SnapshotStore store,
        IGameDataMetadataProvider metadataProvider,
        IGameDataRepositoryProvider repositoryProvider)
    {
        var terms = new List<string>(BannerlordTurkishVocabularyProvider.MaxCuratedDynamicTerms);

        // Include active player settlement & a few current campaign landmarks if live V6 snapshot exists.
        var state = store.GetCurrentState();
        var snapshot = state.HasSnapshot ? state.Snapshot : null;
        var world = snapshot?.WorldContext;
        if (world is not null)
        {
            if (!string.IsNullOrWhiteSpace(world.CurrentSettlementName))
            {
                terms.Add(world.CurrentSettlementName);
            }

            if (world.Settlements is not null)
            {
                // Include up to 4 well-known live towns (e.g., Poros) without ever flooding Whisper's prompt.
                foreach (var s in world.Settlements.Where(s => string.Equals(s.SettlementType, SettlementTypes.Town, StringComparison.Ordinal)).Take(4))
                {
                    if (!string.IsNullOrWhiteSpace(s.Name))
                    {
                        terms.Add(s.Name);
                    }
                }
            }
        }

        // Include a small selection of verified Turkish GameData culture labels (never the 1,583-troop catalog).
        var repo = repositoryProvider.Repository;
        if (repo is not null)
        {
            foreach (var culture in repo.GetAllCultures().Take(6))
            {
                var tr = metadataProvider.ResolveCultureDisplayName(culture.StringId);
                if (!string.IsNullOrWhiteSpace(tr))
                {
                    terms.Add(tr);
                }
            }
        }

        return terms;
    }
}
