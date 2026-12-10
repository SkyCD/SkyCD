using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Feature.Translation.Contracts;
using SkyCD.Plugin.Feature.GenDesc.Exceptions;
using SkyCD.Plugin.Feature.GenDesc.Models;
using SkyCD.Plugin.Feature.GenDesc.Parsing;

namespace SkyCD.Plugin.Feature.GenDesc.Rendering;

/// <summary>One rendered output plus the template and category that produced it.</summary>
public sealed record GenDescResult(string Text, TemplateInfo Template, string Category, string CategoryTitle);

/// <summary>
/// Fills a template with the entry's stored properties. Every template variable is a stored property key;
/// nothing is synthesized from aliases or a separate metadata cache.
/// </summary>
public sealed class GenDescRenderer
{
    private const int MaxTranslationBatches = 16;
    private readonly TemplateStore store;
    private readonly ITranslator? translator;

    public GenDescRenderer(TemplateStore store, ITranslator? translator = null)
    {
        this.store = store ?? throw new ArgumentNullException(nameof(store));
        this.translator = translator;
    }

    public GenDescResult Render(GenDescEntryContext context, string kind, string? language = null,
        string? templateId = null) => RenderCore(context, kind, language, templateId, null);

    public async Task<GenDescResult> RenderAsync(GenDescEntryContext context, string kind, string? language,
        string? templateId, CancellationToken cancellationToken = default)
    {
        var translated = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var batch = 0; ; batch++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var pending = new HashSet<string>(StringComparer.Ordinal);
            var draft = RenderCore(context, kind, language, templateId, value =>
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }

                if (translated.TryGetValue(value, out var output))
                {
                    return output;
                }

                pending.Add(value);
                return value;
            }, allowEmpty: true);
            if (pending.Count == 0)
            {
                EnsureHasText(draft.Text, draft.Template, context);
                return draft;
            }

            if (translator is null)
            {
                throw new GenDescGenerationException("the template requires an enabled Translation plugin",
                    "translation_required");
            }

            if (batch == MaxTranslationBatches)
            {
                throw new GenDescGenerationException($"the template exceeded {MaxTranslationBatches} translation batches",
                    "translation_batch_limit", MaxTranslationBatches);
            }

            var inputs = new List<string>(pending);
            IReadOnlyList<string> outputs;
            try
            {
                outputs = await translator.TranslateAsync(inputs, draft.Template.Language, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (InvalidOperationException exception)
            {
                throw new GenDescGenerationException(exception.Message);
            }

            if (outputs.Count != inputs.Count)
            {
                throw new GenDescGenerationException("the translation provider returned an unexpected number of results",
                    "translation_result_count");
            }

            for (var index = 0; index < inputs.Count; index++)
            {
                translated.Add(inputs[index], outputs[index]);
            }

            templateId = draft.Template.Id;
        }
    }

    private GenDescResult RenderCore(GenDescEntryContext context, string kind,
        string? language, string? templateId, Func<string, string>? translate, bool allowEmpty = false)
    {
        ArgumentNullException.ThrowIfNull(context);

        var facts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in context.Properties)
        {
            SetProperty(facts, pair.Key, pair.Value);
        }

        // The detected category is derived from the stored properties, not injected as an extra source.
        var category = GenDescCategory.Detect(context.Extension, context.MimeType, context.Properties);
        SetProperty(facts, "Category", category.Key);
        SetProperty(facts, "CategoryTitle", category.Title);

        var languageKey = string.IsNullOrWhiteSpace(language)
            ? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName
            : language.Trim();
        var template = store.Select(kind, context.MimeType, context.Extension, category.Key, languageKey, templateId)
            ?? throw new GenDescGenerationException($"no {TemplateInfo.NormalizeKind(kind)} template is available",
                "template_missing", TemplateInfo.NormalizeKind(kind));

        var inheritsLayout = template.IsNfo && NfoTemplateInheritance.UsesLayout(template.Body);
        var source = inheritsLayout
            ? NfoTemplateInheritance.Compose(template.Body, store.FindNfoLayout(template.Site)?.Body, template.Site)
            : template.Body;
        var text = TemplateEngine.Compile(source).Render(facts, preserveLayout: inheritsLayout, translate);
        if (!allowEmpty)
        {
            EnsureHasText(text, template, context);
        }

        return new GenDescResult(text, template, category.Key, category.Title);
    }

    private static void SetProperty(Dictionary<string, string> properties, string key, string? value)
    {
        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(value)) return;

        var trimmed = value.Trim();
        properties[key] = trimmed.Length > 4000 ? trimmed[..4000] : trimmed;
    }

    private static void EnsureHasText(string text, TemplateInfo template, GenDescEntryContext context)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new GenDescGenerationException(
                $"the template '{template.Id}' rendered no text for '{context.FileName}'",
                    "template_empty", template.Id, context.FileName);
        }
    }
}
