using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Translation.Contracts;
using SkyCD.Plugin.Feature.Translation.Configuration;
using SkyCD.Plugin.Feature.Translation.Exceptions;
using SkyCD.Plugin.Feature.Translation.Parsing;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.AiText;

namespace SkyCD.Plugin.Feature.Translation;

public sealed class TranslationPlugin : IPluginSettingsConsumer, ITranslator, IAiTextGenerationConsumer
{
    private const int BatchLimit = 25;
    private const int AzureCharacterLimit = 50_000;
    private const int GoogleBodyLimit = 100_000;
    private const int DeepLBodyLimit = 128 * 1024;
    private const int GoogleWebValueLimit = 4_000;
    private const int GoogleWebAttempts = 3;

    private static readonly TimeSpan GoogleWebRetryDelay = TimeSpan.FromMilliseconds(400);

    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly HttpClient client;
    private volatile IReadOnlyDictionary<string, string?> settings = new Dictionary<string, string?>();
    private IAiTextGenerationApi? aiText;

    public void InitializeAiTextGeneration(IAiTextGenerationApi api) => aiText = api;

    public TranslationPlugin() : this(Client) { }

    internal TranslationPlugin(HttpClient client)
    {
        this.client = client;
    }

    public void ApplySettings(IReadOnlyDictionary<string, string?> settings) =>
        this.settings = new Dictionary<string, string?>(settings, StringComparer.OrdinalIgnoreCase);

    public async Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> values, string language,
        CancellationToken cancellationToken)
    {
        if (values.Count == 0)
        {
            return [];
        }

        var current = settings;
        var selected = TranslationBackend.FromSettings(current);
        if (selected.Id.StartsWith(TranslationBackend.AiPrefix, StringComparison.Ordinal))
        {
            return await TranslateWithAiAsync(selected.Id[TranslationBackend.AiPrefix.Length..], values, language,
                cancellationToken).ConfigureAwait(false);
        }

        var key = selected.ApiKeySetting is { } keySetting
            ? current.GetValueOrDefault(keySetting)?.Trim() ?? string.Empty
            : string.Empty;
        if (selected.ApiKeySetting is not null && string.IsNullOrWhiteSpace(key))
        {
            throw new TranslationRequestException($"enter an API key for {selected.Name} in Options → Translations");
        }

        var translated = new List<string>(values.Count);
        var region = current.GetValueOrDefault(TranslationBackend.RegionSetting)?.Trim();
        foreach (var batch in GetBatches(values, selected, language))
        {
            if (selected.Id == TranslationBackend.GoogleWebId)
            {
                translated.Add(await TranslateWebAsync(batch[0], language, cancellationToken).ConfigureAwait(false));
                continue;
            }

            using var request = CreateRequest(selected, batch, language, key, region);
            try
            {
                using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    var errorBody = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    if (TranslationProviderErrorClassifier.IsUnsupportedTargetLanguage(response.StatusCode, errorBody))
                    {
                        throw new TranslationRequestException("the target language is not supported by the service");
                    }
                }

                response.EnsureSuccessStatusCode();
                using var result = await response.Content.ReadFromJsonAsync<JsonDocument>(
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                var root = result!.RootElement;
                var items = selected.Id switch
                {
                    "azure" => root,
                    "deepl-free" or "deepl-pro" => root.GetProperty("translations"),
                    _ => root.GetProperty("data").GetProperty("translations")
                };
                if (items.GetArrayLength() != batch.Length)
                {
                    throw new TranslationRequestException("the service returned an unexpected number of results");
                }

                foreach (var item in items.EnumerateArray())
                {
                    JsonElement value;
                    if (selected.Id == "azure")
                    {
                        if (!item.TryGetProperty("translations", out var translations) ||
                            translations.ValueKind != JsonValueKind.Array || translations.GetArrayLength() == 0)
                        {
                            throw new TranslationRequestException("the service returned an empty result");
                        }

                        value = translations[0].GetProperty("text");
                    }
                    else
                    {
                        value = selected.Id is "deepl-free" or "deepl-pro"
                            ? item.GetProperty("text")
                            : item.GetProperty("translatedText");
                    }

                    if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
                    {
                        throw new TranslationRequestException("the service returned an empty result");
                    }

                    translated.Add(value.GetString()!);
                }
            }
            catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TranslationRequestException("the service request timed out", exception);
            }
            catch (Exception exception) when (exception is HttpRequestException or JsonException or KeyNotFoundException)
            {
                throw new TranslationRequestException("the service request did not complete successfully", exception);
            }
        }

        return translated;
    }

    private async Task<IReadOnlyList<string>> TranslateWithAiAsync(string targetId, IReadOnlyList<string> values,
        string language, CancellationToken cancellationToken)
    {
        var api = aiText ?? throw new TranslationRequestException("the selected AI backend is unavailable");
        var targetLanguage = CultureInfo.GetCultureInfo(language).EnglishName;
        var instructions = $"Translate the supplied plain text to {targetLanguage}. Return only the translation.";
        var translated = new List<string>(values.Count);
        foreach (var value in values)
        {
            var result = await api.GenerateTextAsync(new AiTextRequest(targetId, instructions, value),
                cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(result))
            {
                throw new TranslationRequestException("the selected AI backend returned an empty result");
            }

            translated.Add(result);
        }

        return translated;
    }

    private static IEnumerable<string[]> GetBatches(
        IReadOnlyList<string> values, TranslationBackend backend, string language) =>
        backend.Id switch
        {
            // Azure counts UTF-16 code units, including both halves of a surrogate pair.
            "azure" => BatchBySize(values, backend.Name, AzureCharacterLimit, 0, static value => value.Length),
            // Google limits the serialized request, including JSON escaping, envelope and commas.
            "google" => BatchBySize(values, backend.Name, GoogleBodyLimit,
                JsonSerializer.SerializeToUtf8Bytes(new GooglePayload([], language), JsonSerializerOptions.Web).Length,
                static value => JsonSerializer.SerializeToUtf8Bytes(value, JsonSerializerOptions.Web).Length, separatorSize: 1),
            "deepl-free" or "deepl-pro" => BatchBySize(values, backend.Name, DeepLBodyLimit,
                JsonSerializer.SerializeToUtf8Bytes(new DeepLPayload([], language.ToUpperInvariant()), JsonSerializerOptions.Web).Length,
                static value => JsonSerializer.SerializeToUtf8Bytes(value, JsonSerializerOptions.Web).Length, separatorSize: 1),
            TranslationBackend.GoogleWebId => BatchWeb(values, backend.Name),
            _ => values.Chunk(BatchLimit)
        };

    private static IEnumerable<string[]> BatchWeb(IReadOnlyList<string> values, string backendName)
    {
        foreach (var value in values)
        {
            if (value.Length > GoogleWebValueLimit)
            {
                throw new TranslationRequestException($"an individual value exceeds the {backendName} request limit");
            }

            yield return [value];
        }
    }

    private static IEnumerable<string[]> BatchBySize(
        IReadOnlyList<string> values, string backendName, int limit, int baseSize,
        Func<string, int> measure, int separatorSize = 0)
    {
        var batch = new List<string>(BatchLimit);
        var size = baseSize;
        foreach (var value in values)
        {
            var valueSize = measure(value);
            if (valueSize > limit - baseSize)
            {
                throw new TranslationRequestException($"an individual value exceeds the {backendName} request limit");
            }

            var separator = batch.Count > 0 ? separatorSize : 0;
            if (batch.Count == BatchLimit || valueSize > limit - size - separator)
            {
                yield return batch.ToArray();
                batch.Clear();
                size = baseSize;
                separator = 0;
            }

            batch.Add(value);
            size += valueSize + separator;
        }

        if (batch.Count > 0) yield return batch.ToArray();
    }

    private async Task<string> TranslateWebAsync(string value, string language, CancellationToken cancellationToken)
    {
        var uri = "https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&dt=t&tl=" +
                  Uri.EscapeDataString(language) + "&q=" + Uri.EscapeDataString(value);
        for (var attempt = 1; ; attempt++)
        {
            HttpResponseMessage response;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TranslationRequestException("the service request timed out", exception);
            }
            catch (HttpRequestException exception)
            {
                throw new TranslationRequestException(
                    "the unofficial Google Translate endpoint could not be reached; check the network connection",
                    exception);
            }

            using (response)
            {
                if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
                {
                    if (attempt < GoogleWebAttempts)
                    {
                        await Task.Delay(GoogleWebRetryDelay * attempt, cancellationToken).ConfigureAwait(false);
                        continue;
                    }

                    throw new TranslationRequestException(
                        "the unofficial Google Translate endpoint is throttling requests; try again later",
                        new HttpRequestException("The endpoint is throttling requests.", null, response.StatusCode));
                }

                if (!response.IsSuccessStatusCode)
                {
                    var errorBody = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    if (TranslationProviderErrorClassifier.IsUnsupportedTargetLanguage(response.StatusCode, errorBody))
                    {
                        throw new TranslationRequestException("the target language is not supported by the service");
                    }

                    throw new TranslationRequestException(
                        "the unofficial Google Translate endpoint refused the request; it may be blocked or unavailable",
                        new HttpRequestException("The endpoint refused the request.", null, response.StatusCode));
                }

                return await ParseWebResponseAsync(response, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static async Task<string> ParseWebResponseAsync(HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        JsonDocument? result;
        try
        {
            result = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
        catch (JsonException exception)
        {
            throw new TranslationRequestException(
                "the unofficial Google Translate endpoint returned an unexpected response; it may have changed", exception);
        }

        using (result)
        {
            var root = result!.RootElement;
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0 ||
                root[0].ValueKind != JsonValueKind.Array)
            {
                throw new TranslationRequestException(
                    "the unofficial Google Translate endpoint returned an unexpected response; it may have changed");
            }

            var translated = new StringBuilder();
            foreach (var segment in root[0].EnumerateArray())
            {
                if (segment.ValueKind == JsonValueKind.Array && segment.GetArrayLength() > 0 &&
                    segment[0].ValueKind == JsonValueKind.String)
                {
                    translated.Append(segment[0].GetString());
                }
            }

            if (string.IsNullOrWhiteSpace(translated.ToString()))
            {
                throw new TranslationRequestException("the service returned an empty result");
            }

            return translated.ToString();
        }
    }

    private sealed record GooglePayload(string[] Q, string Target, string Format = "text");
    private sealed record DeepLPayload(string[] Text, [property: JsonPropertyName("target_lang")] string TargetLang);

    private static HttpRequestMessage CreateRequest(TranslationBackend selected, string[] batch, string language,
        string key, string? region)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, selected.Id switch
        {
            "azure" => "https://api.cognitive.microsofttranslator.com/translate?api-version=3.0&to=" +
                       Uri.EscapeDataString(language),
            "deepl-free" => "https://api-free.deepl.com/v2/translate",
            "deepl-pro" => "https://api.deepl.com/v2/translate",
            _ => "https://translation.googleapis.com/language/translate/v2"
        });
        switch (selected.Id)
        {
            case "azure":
                request.Headers.Add("Ocp-Apim-Subscription-Key", key);
                if (!string.IsNullOrWhiteSpace(region))
                {
                    request.Headers.Add("Ocp-Apim-Subscription-Region", region);
                }

                request.Content = JsonContent.Create(batch.Select(value => new { Text = value }).ToArray(),
                    options: new JsonSerializerOptions());
                break;
            case "deepl-free":
            case "deepl-pro":
                request.Headers.Add("Authorization", "DeepL-Auth-Key " + key);
                request.Content = JsonContent.Create(new DeepLPayload(batch, language.ToUpperInvariant()), options: JsonSerializerOptions.Web);
                break;
            default:
                request.Headers.Add("x-goog-api-key", key);
                request.Content = JsonContent.Create(new GooglePayload(batch, language), options: JsonSerializerOptions.Web);
                break;
        }

        return request;
    }
}
