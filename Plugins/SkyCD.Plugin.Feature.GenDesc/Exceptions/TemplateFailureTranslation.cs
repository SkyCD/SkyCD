namespace SkyCD.Plugin.Feature.GenDesc.Exceptions;

/// <summary>Translation data for a GenDesc-owned diagnostic detail.</summary>
internal sealed record TemplateFailureTranslation(string Key, object[] Arguments);
