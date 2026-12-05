using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Filter.AiContent.Contracts;
using SkyCD.Plugin.Filter.AiContent.Exceptions;
using SkyCD.Plugin.Filter.AiContent.Localization;
using SkyCD.Plugin.Filter.AiContent.Models;
using SkyCD.Plugin.Filter.AiContent.ViewModels;
using SkyCD.Plugin.Filter.AiContent.Views;
using SkyCD.SDK.Capabilities.AiText;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Filter.AiContent;

/// <summary>
/// Excludes files by content with a user prompt evaluated by the installed AI backend
/// (<c>SkyCD.Plugin.Ai.Description</c> or <c>SkyCD.Plugin.Ai.Provider</c>). The prompt editor
/// lives on its own page under the Scan exclusions group. An empty prompt or any backend
/// failure fails open so files are never lost to the filter.
/// </summary>
public sealed class AiContentFilterPlugin : IAiContentFilterCapability,
    IAiTextGenerationConsumer,
    IPluginSettingsConsumer,
    IPluginConfigurationCapability,
    ILocalizationPluginCapability
{
    internal const string ConfigurationId = "aicontent-filter";

    private readonly object gate = new();
    private IAiTextGenerationApi? aiText;
    private AiContentFilterSettings settings = new();

    /// <inheritdoc />
    public void InitializeAiTextGeneration(IAiTextGenerationApi api) =>
        UpdateState(api ?? throw new ArgumentNullException(nameof(api)), null);

    /// <inheritdoc />
    public void ApplySettings(IReadOnlyDictionary<string, string?> values) =>
        UpdateState(null, AiContentFilterSettings.FromSettings(values));

    /// <inheritdoc />
    public bool IsConfigured
    {
        get
        {
            lock (gate)
            {
                return settings.IsActive && aiText is not null && aiText.GetTargets().Count > 0;
            }
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<PluginConfigurationDescriptor> Configurations =>
    [
        new(ConfigurationId,
            LocalizationService.Current.Get(AiContentFilterKeys.PageTitle),
            LocalizationService.Current.Get(UiKeys.ScanExclusions),
            10)
    ];

    /// <inheritdoc />
    public IReadOnlyDictionary<string, string> GetTranslations() => AiContentFilterLocalization.Translations;

    /// <summary>Cultures with an embedded catalog. Implements the SDK#38 contract once released.</summary>
    public IReadOnlySet<string> GetSupportedCultures() => AiContentFilterLocalization.GetSupportedCultures();

    /// <summary>One embedded YAML catalog, or null so the host falls back to English.</summary>
    public string? GetCatalog(string cultureName) => AiContentFilterLocalization.GetCatalog(cultureName);

    /// <inheritdoc />
    public Task<PluginConfigurationPage> CreatePageAsync(
        PluginConfigurationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<AiContentFilterTargetChoice> targets;
        lock (gate)
        {
            targets = ListTargets(aiText);
        }

        var viewModel = new AiContentFilterPageViewModel();
        viewModel.Load(request.CurrentSettings, targets);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new PluginConfigurationPage(
            () => new AiContentFilterPageView { DataContext = viewModel },
            token =>
            {
                token.ThrowIfCancellationRequested();
                var accepted = viewModel.ToSettings();
                UpdateState(null, AiContentFilterSettings.FromSettings(accepted));
                return Task.FromResult(new PluginConfigurationResult
                {
                    Success = true,
                    Settings = accepted
                });
            }));
    }

    /// <inheritdoc />
    public async Task<AiContentFilterResult> ShouldExcludeAsync(
        AiContentFilterQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        IAiTextGenerationApi? api;
        string prompt;
        string preferredTargetId;
        lock (gate)
        {
            api = aiText;
            prompt = AiContentFilterEvaluator.IsPromptActive(query.Prompt) ? query.Prompt : settings.Prompt;
            preferredTargetId = !string.IsNullOrWhiteSpace(query.TargetId)
                ? query.TargetId
                : settings.TargetId;
        }

        if (!AiContentFilterEvaluator.IsPromptActive(prompt))
        {
            return AiContentFilterResult.Included(LocalizationService.Current.Get(AiContentFilterKeys.EmptyPrompt));
        }

        if (api is null)
        {
            return AiContentFilterResult.Included(LocalizationService.Current.Get(AiContentFilterKeys.BackendUnavailable));
        }

        IReadOnlyList<AiTextTarget> targets;
        try
        {
            targets = api.GetTargets();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return AiContentFilterResult.Included(FormatEvaluationFailed(exception));
        }

        if (targets.Count == 0)
        {
            return AiContentFilterResult.Included(LocalizationService.Current.Get(AiContentFilterKeys.BackendUnavailable));
        }

        var target = targets.FirstOrDefault(candidate =>
                string.Equals(candidate.Id, preferredTargetId, StringComparison.OrdinalIgnoreCase))
            ?? targets[0];

        var input = AiContentFilterEvaluator.BuildInput(
            query.FileName,
            query.Size,
            query.MimeType,
            AiContentFilterEvaluator.ReadTextHead(query.FullPath));
        var request = new AiTextRequest(target.Id, AiContentFilterEvaluator.BuildInstructions(prompt), input);

        string response;
        try
        {
            response = await api.GenerateTextAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return AiContentFilterResult.Included(FormatEvaluationFailed(exception));
        }

        if (!AiContentFilterEvaluator.TryParseVerdict(response, out var exclude))
        {
            return AiContentFilterResult.Included(LocalizationService.Current.Get(AiContentFilterKeys.UnrecognizedVerdict));
        }

        return exclude
            ? AiContentFilterResult.Excluded(LocalizationService.Current.Get(AiContentFilterKeys.ExcludedReason))
            : AiContentFilterResult.Included();
    }

    private static IReadOnlyList<AiContentFilterTargetChoice> ListTargets(IAiTextGenerationApi? api)
    {
        if (api is null)
        {
            return [];
        }

        try
        {
            return api.GetTargets()
                .Select(static target => new AiContentFilterTargetChoice(target.Id, target.DisplayName))
                .ToArray();
        }
        catch (Exception)
        {
            return [];
        }
    }

    private string FormatEvaluationFailed(Exception exception) =>
        LocalizationService.Current.Format(
            AiContentFilterKeys.EvaluationFailed,
            exception is AiContentFilterException or AiContentFilterUnavailableException
                ? exception.Message
                : exception.GetType().Name);

    private void UpdateState(IAiTextGenerationApi? api, AiContentFilterSettings? updatedSettings)
    {
        lock (gate)
        {
            if (api is not null)
            {
                aiText = api;
            }

            if (updatedSettings is not null)
            {
                settings = updatedSettings;
            }
        }
    }
}
