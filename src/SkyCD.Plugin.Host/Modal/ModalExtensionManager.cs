using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SkyCD.SDK.Capabilities.Modal;
using SkyCD.Plugin.Host.Exceptions;
using SkyCD.SDK.Plugins;

namespace SkyCD.Plugin.Host.Modal;

/// <summary>
/// Host facade for plugin modal registration and guarded modal execution.
/// </summary>
public sealed class ModalExtensionManager(IEnumerable<IModalPluginCapability> modalCapabilities,
    ILogger<ModalExtensionManager>? logger = null)
{
    private readonly IReadOnlyList<ModalBinding> _bindings = modalCapabilities
        .Distinct<IModalPluginCapability>(ReferenceEqualityComparer.Instance)
        .Select(capability =>
        {
            var pluginId = capability.GetType().Assembly.GetName().Name ?? capability.GetType().FullName ?? "unknown";
            return new ModalBinding(pluginId, capability, capability.Modal);
        })
        .ToList();

    private readonly SemaphoreSlim _blockingModalGate = new(1, 1);
    private readonly ConcurrentDictionary<string, byte> _activeModalIds = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<ModalRegistration> GetModalRegistrations()
    {
        return _bindings
            .Select(binding => new ModalRegistration(
                binding.PluginId,
                binding.Modal.ModalId,
                binding.Modal.Title,
                binding.Modal.Width,
                binding.Modal.Height,
                binding.Modal.RequiredPermissions ?? [],
                binding.Modal.IsBlocking,
                binding.Modal.AllowReentry,
                binding.Modal.InputContract?.TypeId,
                binding.Modal.InputContract?.IsRequired ?? false,
                binding.Modal.OutputContract?.TypeId,
                binding.Modal.OutputContract?.IsRequired ?? false))
            .OrderBy(modal => modal.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<ModalOpenResult> OpenAsync(
        ModalOpenRequest request,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        var resolved = ResolveCapability(request.ModalId);
        var modal = resolved.Modal;

        var permissionError = ValidatePermissions(modal, request.GrantedPermissions);
        if (permissionError is not null)
        {
            logger?.LogWarning("Plugin modal {ModalId} did not complete because permission check failed.", modal.ModalId);
            return new ModalOpenResult
            {
                Success = false,
                Error = permissionError
            };
        }

        var inputError = ValidatePayload("Input", modal.InputContract, request.Input);
        if (inputError is not null)
        {
            logger?.LogWarning("Plugin modal {ModalId} did not complete because input validation failed.", modal.ModalId);
            return new ModalOpenResult
            {
                Success = false,
                Error = inputError
            };
        }

        using var timeoutCts = new CancellationTokenSource(timeout);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        var enteredBlockingGate = false;
        var addedToActive = _activeModalIds.TryAdd(modal.ModalId, 0);
        if (!addedToActive && !modal.AllowReentry)
        {
            logger?.LogWarning("Plugin modal {ModalId} did not complete because already active.", modal.ModalId);
            return new ModalOpenResult
            {
                Success = false,
                Error = $"Modal '{modal.ModalId}' is already active."
            };
        }

        try
        {
            if (modal.IsBlocking)
            {
                await _blockingModalGate.WaitAsync(linkedCts.Token);
                enteredBlockingGate = true;
                linkedCts.Token.ThrowIfCancellationRequested();
            }

            logger?.LogInformation("Opening plugin modal {ModalId} from {PluginType}.",
                modal.ModalId, resolved.Capability.GetType().FullName);
            ModalOpenResult result;
            try
            {
                var token = linkedCts.Token;
                token.ThrowIfCancellationRequested();
                var execution = resolved.Capability.OpenModalAsync(request, token);
                // Observe a fault even if it arrives after the host stops waiting.
                _ = execution.ContinueWith(static task => _ = task.Exception, CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
                result = await execution.WaitAsync(token);
                token.ThrowIfCancellationRequested();
            }
            catch (OperationCanceledException exception) when (timeoutCts.IsCancellationRequested ||
                                                     cancellationToken.IsCancellationRequested)
            {
                if (timeoutCts.IsCancellationRequested)
                {
                    PluginFailure.Publish(resolved.Capability.GetType(), "modal", exception);
                }
                return LogCancellation();
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(resolved.Capability.GetType(), "modal", exception);
                return new ModalOpenResult
                {
                    Success = false,
                    Error = "The plugin modal failed."
                };
            }

            if (result.Canceled)
            {
                logger?.LogInformation("Plugin modal {ModalId} was canceled.", modal.ModalId);
                return result;
            }

            if (!result.Success)
            {
                PluginFailure.Publish(resolved.Capability.GetType(), "modal", new PluginOperationFailedException());
                return result;
            }

            var outputError = ValidatePayload("Output", modal.OutputContract, result.Output);
            if (outputError is not null)
            {
                logger?.LogWarning("Plugin modal {ModalId} did not complete because output validation failed.", modal.ModalId);
                return new ModalOpenResult
                {
                    Success = false,
                    Error = outputError
                };
            }

            logger?.LogInformation("Plugin modal {ModalId} completed.", modal.ModalId);
            return result;
        }
        catch (OperationCanceledException) when (linkedCts.IsCancellationRequested)
        {
            return LogCancellation();
        }
        finally
        {
            if (addedToActive)
            {
                _activeModalIds.TryRemove(modal.ModalId, out _);
            }

            if (enteredBlockingGate)
            {
                _blockingModalGate.Release();
            }
        }
        ModalOpenResult LogCancellation()
        {
            var timedOut = timeoutCts.IsCancellationRequested;
            logger?.Log(timedOut ? LogLevel.Warning : LogLevel.Information,
                "Plugin modal {ModalId} was interrupted (timeout: {TimedOut}).", modal.ModalId, timedOut);
            return CreateCancellationResult(modal.ModalId, timedOut);
        }
    }

    private static ModalOpenResult CreateCancellationResult(string modalId, bool timedOut) =>
        new()
        {
            Success = false,
            Canceled = true,
            Error = timedOut ? $"Modal '{modalId}' timed out." : $"Modal '{modalId}' canceled."
        };

    private (IModalPluginCapability Capability, ModalDescriptor Modal) ResolveCapability(string modalId)
    {
        var binding = _bindings.FirstOrDefault(binding =>
            binding.Modal.ModalId.Equals(modalId, StringComparison.OrdinalIgnoreCase));
        if (binding is not null)
        {
            return (binding.Capability, binding.Modal);
        }

        throw new ModalCapabilityNotFoundException(modalId);
    }

    private static string? ValidatePermissions(ModalDescriptor modal, IReadOnlyCollection<string> grantedPermissions)
    {
        var requiredPermissions = modal.RequiredPermissions ?? [];
        var grantedSet = grantedPermissions.Count == 0
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(grantedPermissions, StringComparer.OrdinalIgnoreCase);

        var missing = requiredPermissions
            .Where(permission => !grantedSet.Contains(permission))
            .ToList();

        return missing.Count == 0
            ? null
            : $"Missing required permissions for modal '{modal.ModalId}': {string.Join(", ", missing)}.";
    }

    private static string? ValidatePayload(string kind, ModalPayloadContract? contract, ModalPayload? payload)
    {
        if (contract is null)
        {
            return null;
        }

        if (payload is null)
        {
            return contract.IsRequired ? $"{kind} payload is required." : null;
        }

        return payload.TypeId.Equals(contract.TypeId, StringComparison.OrdinalIgnoreCase)
            ? null
            : $"{kind} payload type mismatch. Expected '{contract.TypeId}' but got '{payload.TypeId}'.";
    }

    private sealed record ModalBinding(
        string PluginId,
        IModalPluginCapability Capability,
        ModalDescriptor Modal);
}
