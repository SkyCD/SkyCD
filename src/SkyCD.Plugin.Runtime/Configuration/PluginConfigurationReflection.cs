using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Capabilities;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.SDK.Models;

namespace SkyCD.Plugin.Runtime.Configuration;

/// <summary>Result returned by a plugin configuration page after host-side timeout and cancellation handling.</summary>
internal sealed record PluginPageAcceptance(bool Success, bool Canceled, object? Settings, string? Error);

/// <summary>
/// Bridges the host's non-generic plugin pipeline to the SDK's typed configuration and consumer contracts.
/// </summary>
internal static class PluginConfigurationReflection
{
    private sealed class ReflectionSettingsModel : IModel;

    private static readonly Type ConfigurationContract = typeof(IPluginConfigurationCapability<>);
    private static readonly Type ConsumerContract = typeof(IPluginSettingsConsumer<>);

    public static bool TryGetConfigurationContract(Type capabilityType, out Type settingsType) =>
        TryGetContract(capabilityType, ConfigurationContract, out settingsType);

    public static bool TryGetConsumerContract(Type capabilityType, out Type settingsType) =>
        TryGetContract(capabilityType, ConsumerContract, out settingsType);

    public static IReadOnlyList<Type> GetConsumerContracts(Type capabilityType) =>
        capabilityType.GetInterfaces()
            .Where(static contract => contract.IsGenericType
                && contract.GetGenericTypeDefinition() == ConsumerContract)
            .Select(static contract => contract.GetGenericArguments()[0])
            .Distinct()
            .ToArray();

    private static bool TryGetContract(Type capabilityType, Type genericContract, out Type settingsType)
    {
        foreach (var contract in capabilityType.GetInterfaces())
        {
            if (!contract.IsGenericType || contract.GetGenericTypeDefinition() != genericContract)
            {
                continue;
            }

            settingsType = contract.GetGenericArguments()[0];
            return true;
        }

        settingsType = typeof(object);
        return false;
    }

    public static IReadOnlyList<PluginConfigurationDescriptor> GetConfigurations(
        object capability, Type settingsType) =>
        Unwrap(() => (IReadOnlyList<PluginConfigurationDescriptor>)(ConfigurationInterface(settingsType)
            .GetProperty(nameof(IPluginConfigurationCapability<ReflectionSettingsModel>.Configurations))!
            .GetValue(capability) ?? Array.Empty<PluginConfigurationDescriptor>()));

    public static async Task<object> CreatePageAsync(object capability, Type settingsType,
        string configurationId, PluginSettingsSnapshot currentSettings, CancellationToken cancellationToken)
    {
        var requestType = typeof(PluginConfigurationRequest<>).MakeGenericType(settingsType);
        var request = Activator.CreateInstance(requestType)!;
        requestType.GetProperty(nameof(PluginConfigurationRequest<ReflectionSettingsModel>.ConfigurationId))!
            .SetValue(request, configurationId);
        requestType.GetProperty(nameof(PluginConfigurationRequest<ReflectionSettingsModel>.CurrentSettings))!
            .SetValue(request, currentSettings.ToObject());

        var task = Unwrap(() => ConfigurationInterface(settingsType)
            .GetMethod(nameof(IPluginConfigurationCapability<ReflectionSettingsModel>.CreatePageAsync))!
            .Invoke(capability, [request, cancellationToken])) as Task
            ?? throw new InvalidOperationException("A plugin configuration page task could not be created.");
        await task.ConfigureAwait(false);
        return task.GetType().GetProperty("Result")!.GetValue(task)
               ?? throw new InvalidOperationException("A plugin configuration page could not be created.");
    }

    public static async Task<PluginPageAcceptance> AcceptPageAsync(object page, Type settingsType,
        CancellationToken cancellationToken)
    {
        var pageType = typeof(PluginConfigurationPage<>).MakeGenericType(settingsType);
        var task = Unwrap(() => pageType.GetMethod(nameof(PluginConfigurationPage<ReflectionSettingsModel>.AcceptAsync))!
            .Invoke(page, [cancellationToken])) as Task
            ?? throw new InvalidOperationException("A plugin configuration page could not be accepted.");
        await task.ConfigureAwait(false);
        var result = task.GetType().GetProperty("Result")!.GetValue(task)
                     ?? throw new InvalidOperationException("A plugin configuration page returned no result.");
        var resultType = result.GetType();
        return new PluginPageAcceptance(
            (bool)(resultType.GetProperty(nameof(PluginConfigurationResult<ReflectionSettingsModel>.Success))!.GetValue(result) ?? false),
            (bool)(resultType.GetProperty(nameof(PluginConfigurationResult<ReflectionSettingsModel>.Canceled))!.GetValue(result) ?? false),
            resultType.GetProperty(nameof(PluginConfigurationResult<ReflectionSettingsModel>.Settings))!.GetValue(result),
            resultType.GetProperty(nameof(PluginConfigurationResult<ReflectionSettingsModel>.Error))!.GetValue(result) as string);
    }

    public static object GetContent(object page, Type settingsType) =>
        Unwrap(() => typeof(PluginConfigurationPage<>).MakeGenericType(settingsType)
            .GetProperty(nameof(PluginConfigurationPage<ReflectionSettingsModel>.Content))!.GetValue(page)
            ?? throw new InvalidOperationException("A plugin configuration page returned no content."));

    public static void DisposePage(object page, Type settingsType) =>
        Unwrap(() => typeof(PluginConfigurationPage<>).MakeGenericType(settingsType)
            .GetMethod(nameof(PluginConfigurationPage<ReflectionSettingsModel>.Dispose))!.Invoke(page, null));

    public static void ApplySettings(object capability, Type settingsType, object settings)
    {
        var contract = ConsumerContract.MakeGenericType(settingsType);
        Unwrap(() => contract.GetMethod(nameof(IPluginSettingsConsumer<ReflectionSettingsModel>.ApplySettings))!
            .Invoke(capability, [settings]));
    }

    public static IPluginCapability? FindConfigurationCapability(DiscoveredPlugin plugin, out Type settingsType)
    {
        foreach (var capability in plugin.Capabilities)
        {
            if (TryGetConfigurationContract(capability.GetType(), out settingsType))
            {
                return capability;
            }
        }

        settingsType = typeof(object);
        return null;
    }

    private static Type ConfigurationInterface(Type settingsType) => ConfigurationContract.MakeGenericType(settingsType);

    private static T Unwrap<T>(Func<T> action)
    {
        try
        {
            return action();
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            throw;
        }
    }

    private static void Unwrap(Action action)
    {
        try
        {
            action();
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
        }
    }
}
