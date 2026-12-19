using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CalradiaAI.GameBridge
{
    public sealed class CompanionAdvisorStatusResult
    {
        public bool BackendReachable { get; }
        public bool IsReady { get; }
        public string ProviderName { get; }
        public string ModelName { get; }
        public string StatusMessageTr { get; }
        public string ContextStatusLabelTr { get; }
        public string ContextStatusKind { get; }
        public bool HasActiveCampaign { get; }
        public bool IsStale { get; }
        public bool IsDemo { get; }
        public string ConnectionStatus { get; }
        public string PrivacyNoticeTr { get; }

        public CompanionAdvisorStatusResult(
            bool backendReachable,
            bool isReady,
            string providerName,
            string modelName,
            string statusMessageTr,
            string contextStatusLabelTr,
            string contextStatusKind,
            bool hasActiveCampaign,
            bool isStale,
            bool isDemo,
            string connectionStatus,
            string privacyNoticeTr)
        {
            BackendReachable = backendReachable;
            IsReady = isReady;
            ProviderName = providerName ?? "Gemini Helium";
            ModelName = modelName ?? "gemini-helium";
            StatusMessageTr = statusMessageTr ?? string.Empty;
            ContextStatusLabelTr = contextStatusLabelTr ?? string.Empty;
            ContextStatusKind = contextStatusKind ?? "Neutral";
            HasActiveCampaign = hasActiveCampaign;
            IsStale = isStale;
            IsDemo = isDemo;
            ConnectionStatus = connectionStatus ?? "waiting";
            PrivacyNoticeTr = privacyNoticeTr ?? CompanionAdvisorClient.DefaultPrivacyNoticeTr;
        }
    }

    public sealed class CompanionAdvisorAskResult
    {
        public bool Succeeded { get; }
        public string Answer { get; }
        public string ErrorMessageTr { get; }
        public string ContextStatusLabelTr { get; }
        public string ContextStatusKind { get; }
        public long ElapsedMilliseconds { get; }
        public string PrivacyNoticeTr { get; }

        public CompanionAdvisorAskResult(
            bool succeeded,
            string answer,
            string errorMessageTr,
            string contextStatusLabelTr,
            string contextStatusKind,
            long elapsedMilliseconds,
            string privacyNoticeTr)
        {
            Succeeded = succeeded;
            Answer = answer ?? string.Empty;
            ErrorMessageTr = errorMessageTr ?? string.Empty;
            ContextStatusLabelTr = contextStatusLabelTr ?? string.Empty;
            ContextStatusKind = contextStatusKind ?? "Neutral";
            ElapsedMilliseconds = elapsedMilliseconds;
            PrivacyNoticeTr = privacyNoticeTr ?? CompanionAdvisorClient.DefaultPrivacyNoticeTr;
        }
    }

    public interface ICompanionAdvisorClient
    {
        Task<CompanionAdvisorStatusResult> GetStatusAsync(CancellationToken cancellationToken);
        Task<CompanionAdvisorAskResult> AskAsync(string question, bool useCampaignContext, CancellationToken cancellationToken);
        Task<bool> ClearHistoryAsync(CancellationToken cancellationToken);
    }

    /// <summary>
    /// Loopback-only HTTP client communicating from Bannerlord's native Gauntlet overlay
    /// to the local CalradiaAI.Web companion service (http://127.0.0.1:5187).
    /// Zero external NuGet dependencies, zero retries, proxy and redirects disabled.
    /// </summary>
    public sealed class CompanionAdvisorClient : ICompanionAdvisorClient
    {
        public const string DefaultBaseUrl = "http://127.0.0.1:5187";
        public const string DefaultPrivacyNoticeTr =
            "Veri bildirimi (Ücretsiz Gemini API): Soru metniniz ve etkinse ilgili kampanya bağlamı doğrudan Google Gemini API'ye gönderilir. Ücretsiz katman istem ve yanıtları Google tarafından ürün geliştirme ve insan incelemesi için kullanılabilir; hassas veya gizli bilgi paylaşmayın.";

        private static readonly TimeSpan DefaultStatusTimeout = TimeSpan.FromSeconds(3);
        private static readonly TimeSpan DefaultAskTimeout = TimeSpan.FromSeconds(130);

        private static readonly HttpClient SharedHttp = CreateLoopbackHttpClient();

        private readonly HttpClient _http;
        private readonly Uri _baseUri;
        private readonly TimeSpan _statusTimeout;
        private readonly TimeSpan _askTimeout;

        public CompanionAdvisorClient()
            : this(SharedHttp, new Uri(DefaultBaseUrl, UriKind.Absolute), DefaultStatusTimeout, DefaultAskTimeout)
        {
        }

        public CompanionAdvisorClient(
            HttpClient http,
            Uri baseUri,
            TimeSpan? statusTimeout = null,
            TimeSpan? askTimeout = null)
        {
            _http = http ?? throw new ArgumentNullException(nameof(http));
            _baseUri = ValidateLoopbackUri(baseUri ?? throw new ArgumentNullException(nameof(baseUri)));
            _statusTimeout = statusTimeout ?? DefaultStatusTimeout;
            _askTimeout = askTimeout ?? DefaultAskTimeout;
        }

        public static Uri ValidateLoopbackUri(Uri uri)
        {
            if (!uri.IsAbsoluteUri ||
                !string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase) ||
                (!string.Equals(uri.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException("CompanionAdvisorClient yalnızca yerel http://127.0.0.1 adresine bağlanabilir.");
            }

            return uri;
        }

        public async Task<CompanionAdvisorStatusResult> GetStatusAsync(CancellationToken cancellationToken)
        {
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                linked.CancelAfter(_statusTimeout);
                var uri = new Uri(_baseUri, "/api/advisor/status");
                try
                {
                    using (var request = new HttpRequestMessage(HttpMethod.Get, uri))
                    using (var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, linked.Token).ConfigureAwait(false))
                    {
                        if (!response.IsSuccessStatusCode)
                        {
                            return CreateUnreachableStatus(
                                "Yerel CalradiaAI.Web sunucusu durum döndürmedi (HTTP " + (int)response.StatusCode + ").");
                        }

                        var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        var fields = SimpleJsonObjectParser.ParseFlatObject(json);

                        return new CompanionAdvisorStatusResult(
                            backendReachable: true,
                            isReady: GetBool(fields, "isReady", false),
                            providerName: GetString(fields, "providerName", "Gemini Helium"),
                            modelName: GetString(fields, "modelName", "gemini-helium"),
                            statusMessageTr: GetString(fields, "statusMessageTr", "Durum alındı."),
                            contextStatusLabelTr: GetString(fields, "contextStatusLabelTr", "Kampanya bağlamı kontrol edildi."),
                            contextStatusKind: GetString(fields, "contextStatusKind", "Neutral"),
                            hasActiveCampaign: GetBool(fields, "hasActiveCampaign", false),
                            isStale: GetBool(fields, "isStale", false),
                            isDemo: GetBool(fields, "isDemo", false),
                            connectionStatus: GetString(fields, "connectionStatus", "waiting"),
                            privacyNoticeTr: GetString(fields, "privacyNoticeTr", DefaultPrivacyNoticeTr));
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (OperationCanceledException)
                {
                    return CreateUnreachableStatus(
                        "CalradiaAI.Web (127.0.0.1:5187) durum isteği zaman aşımına uğradı.");
                }
                catch (Exception)
                {
                    return CreateUnreachableStatus(
                        "CalradiaAI yerel sunucusuna (127.0.0.1:5187) ulaşılamıyor. CalradiaAI.Web uygulamasının çalıştığından emin ol.");
                }
            }
        }

        public async Task<CompanionAdvisorAskResult> AskAsync(
            string question,
            bool useCampaignContext,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(question))
            {
                return new CompanionAdvisorAskResult(
                    false,
                    string.Empty,
                    "Önce bir soru yaz.",
                    string.Empty,
                    "Warning",
                    0,
                    DefaultPrivacyNoticeTr);
            }

            var payload = BuildAskRequestJson(question.Trim(), useCampaignContext);
            var uri = new Uri(_baseUri, "/api/advisor/ask");

            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                linked.CancelAfter(_askTimeout);
                try
                {
                    using (var request = new HttpRequestMessage(HttpMethod.Post, uri))
                    {
                        request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
                        using (var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, linked.Token).ConfigureAwait(false))
                        {
                            var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                            var fields = SimpleJsonObjectParser.ParseFlatObject(json);

                            var succeeded = response.IsSuccessStatusCode && GetBool(fields, "succeeded", false);
                            var answer = GetString(fields, "answer", string.Empty);
                            var errorTr = GetString(fields, "errorMessageTr", string.Empty);
                            var ctxLabel = GetString(fields, "contextStatusLabelTr", string.Empty);
                            var ctxKind = GetString(fields, "contextStatusKind", "Neutral");
                            var elapsedMs = GetLong(fields, "elapsedMilliseconds", 0);
                            var privacy = GetString(fields, "privacyNoticeTr", DefaultPrivacyNoticeTr);

                            if (!succeeded && string.IsNullOrWhiteSpace(errorTr))
                            {
                                errorTr = "Danışman isteği başarısız oldu (HTTP " + (int)response.StatusCode + ").";
                            }

                            return new CompanionAdvisorAskResult(
                                succeeded,
                                answer,
                                errorTr,
                                ctxLabel,
                                ctxKind,
                                elapsedMs,
                                privacy);
                        }
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (OperationCanceledException)
                {
                    return new CompanionAdvisorAskResult(
                        false,
                        string.Empty,
                        "İstek zaman aşımına uğradı. İnternet bağlantını ve CalradiaAI.Web penceresini kontrol edip tekrar dene.",
                        string.Empty,
                        "Warning",
                        0,
                        DefaultPrivacyNoticeTr);
                }
                catch (HttpRequestException)
                {
                    return new CompanionAdvisorAskResult(
                        false,
                        string.Empty,
                        "CalradiaAI yerel sunucusuna (127.0.0.1:5187) bağlanılamadı. CalradiaAI.Web uygulamasını başlatıp tekrar dene.",
                        "Web paneline bağlanılamadı.",
                        "Warning",
                        0,
                        DefaultPrivacyNoticeTr);
                }
                catch (Exception ex)
                {
                    return new CompanionAdvisorAskResult(
                        false,
                        string.Empty,
                        "Danışman yanıtı okunamadı: " + ex.Message,
                        string.Empty,
                        "Warning",
                        0,
                        DefaultPrivacyNoticeTr);
                }
            }
        }

        public async Task<bool> ClearHistoryAsync(CancellationToken cancellationToken)
        {
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                linked.CancelAfter(_statusTimeout);
                var uri = new Uri(_baseUri, "/api/advisor/clear-history");
                try
                {
                    using (var request = new HttpRequestMessage(HttpMethod.Post, uri))
                    {
                        request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
                        using (var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, linked.Token).ConfigureAwait(false))
                        {
                            return response.IsSuccessStatusCode;
                        }
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    return false;
                }
            }
        }

        internal static string BuildAskRequestJson(string question, bool useCampaignContext)
        {
            var sb = new StringBuilder(question.Length + 64);
            sb.Append("{\"question\":\"");
            AppendJsonEscaped(sb, question);
            sb.Append("\",\"useCampaignContext\":");
            sb.Append(useCampaignContext ? "true" : "false");
            sb.Append('}');
            return sb.ToString();
        }

        private static CompanionAdvisorStatusResult CreateUnreachableStatus(string messageTr)
        {
            return new CompanionAdvisorStatusResult(
                backendReachable: false,
                isReady: false,
                providerName: "Gemini Helium",
                modelName: "gemini-helium",
                statusMessageTr: messageTr,
                contextStatusLabelTr: "Yerel CalradiaAI.Web sunucusuna ulaşılamıyor.",
                contextStatusKind: "Warning",
                hasActiveCampaign: false,
                isStale: false,
                isDemo: false,
                connectionStatus: "disconnected",
                privacyNoticeTr: DefaultPrivacyNoticeTr);
        }

        private static HttpClient CreateLoopbackHttpClient()
        {
            var handler = new HttpClientHandler
            {
                UseProxy = false,
                AllowAutoRedirect = false
            };

            return new HttpClient(handler)
            {
                Timeout = Timeout.InfiniteTimeSpan
            };
        }

        private static void AppendJsonEscaped(StringBuilder sb, string value)
        {
            for (var i = 0; i < value.Length; i++)
            {
                var ch = value[i];
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 0x20)
                        {
                            sb.Append("\\u");
                            sb.Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(ch);
                        }
                        break;
                }
            }
        }

        private static string GetString(Dictionary<string, object> fields, string key, string fallback)
        {
            if (fields.TryGetValue(key, out var val) && val is string s)
            {
                return s;
            }

            return fallback;
        }

        private static bool GetBool(Dictionary<string, object> fields, string key, bool fallback)
        {
            if (fields.TryGetValue(key, out var val) && val is bool b)
            {
                return b;
            }

            return fallback;
        }

        private static long GetLong(Dictionary<string, object> fields, string key, long fallback)
        {
            if (fields.TryGetValue(key, out var val) && val is long l)
            {
                return l;
            }

            return fallback;
        }
    }

    /// <summary>
    /// Minimal RFC 8259 flat JSON object parser with zero external NuGet dependencies
    /// for netstandard2.0 Bannerlord module compatibility.
    /// </summary>
    internal static class SimpleJsonObjectParser
    {
        public static Dictionary<string, object> ParseFlatObject(string json)
        {
            var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(json))
            {
                return result;
            }

            var index = 0;
            SkipWhitespace(json, ref index);
            if (index >= json.Length || json[index] != '{')
            {
                return result;
            }

            index++; // '{'

            while (index < json.Length)
            {
                SkipWhitespace(json, ref index);
                if (index >= json.Length || json[index] == '}')
                {
                    break;
                }

                if (json[index] == ',')
                {
                    index++;
                    continue;
                }

                if (json[index] != '"')
                {
                    break;
                }

                var key = ReadJsonString(json, ref index);
                SkipWhitespace(json, ref index);
                if (index >= json.Length || json[index] != ':')
                {
                    break;
                }

                index++; // ':'
                SkipWhitespace(json, ref index);
                var value = ReadJsonValue(json, ref index);
                if (key != null)
                {
                    result[key] = value;
                }
            }

            return result;
        }

        private static object ReadJsonValue(string json, ref int index)
        {
            if (index >= json.Length)
            {
                return null;
            }

            var ch = json[index];
            if (ch == '"')
            {
                return ReadJsonString(json, ref index);
            }

            if (ch == 't' && StartsWithLiteral(json, index, "true"))
            {
                index += 4;
                return true;
            }

            if (ch == 'f' && StartsWithLiteral(json, index, "false"))
            {
                index += 5;
                return false;
            }

            if (ch == 'n' && StartsWithLiteral(json, index, "null"))
            {
                index += 4;
                return null;
            }

            if (ch == '{' || ch == '[')
            {
                SkipNested(json, ref index);
                return null;
            }

            var start = index;
            while (index < json.Length && json[index] != ',' && json[index] != '}' && !char.IsWhiteSpace(json[index]))
            {
                index++;
            }

            var token = json.Substring(start, index - start);
            if (long.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var longVal))
            {
                return longVal;
            }

            if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var dblVal))
            {
                return dblVal;
            }

            return token;
        }

        private static string ReadJsonString(string json, ref int index)
        {
            if (index >= json.Length || json[index] != '"')
            {
                return null;
            }

            index++; // opening quote
            var sb = new StringBuilder();
            while (index < json.Length)
            {
                var ch = json[index++];
                if (ch == '"')
                {
                    return sb.ToString();
                }

                if (ch == '\\' && index < json.Length)
                {
                    var esc = json[index++];
                    switch (esc)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (index + 4 <= json.Length)
                            {
                                var hex = json.Substring(index, 4);
                                if (int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
                                {
                                    sb.Append((char)code);
                                    index += 4;
                                }
                            }
                            break;
                        default:
                            sb.Append(esc);
                            break;
                    }
                }
                else
                {
                    sb.Append(ch);
                }
            }

            return sb.ToString();
        }

        private static void SkipNested(string json, ref int index)
        {
            var depth = 0;
            var inString = false;
            while (index < json.Length)
            {
                var ch = json[index++];
                if (inString)
                {
                    if (ch == '\\' && index < json.Length)
                    {
                        index++;
                    }
                    else if (ch == '"')
                    {
                        inString = false;
                    }

                    continue;
                }

                if (ch == '"')
                {
                    inString = true;
                }
                else if (ch == '{' || ch == '[')
                {
                    depth++;
                }
                else if (ch == '}' || ch == ']')
                {
                    depth--;
                    if (depth <= 0)
                    {
                        return;
                    }
                }
            }
        }

        private static bool StartsWithLiteral(string json, int index, string literal)
        {
            if (index + literal.Length > json.Length)
            {
                return false;
            }

            return string.Compare(json, index, literal, 0, literal.Length, StringComparison.Ordinal) == 0;
        }

        private static void SkipWhitespace(string json, ref int index)
        {
            while (index < json.Length && char.IsWhiteSpace(json[index]))
            {
                index++;
            }
        }
    }
}
