using System;
using System.IO;
using System.Threading;
using SkyCD.Presentation.Exceptions;

namespace SkyCD.Presentation.Scanning;

internal static class ScanRetryExecutor
{
    public static T Execute<T>(
        ScanOperationContext context,
        string itemPath,
        string stage,
        Func<T> action)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(action);

        var maxRetries = context.Traversal.GetBoundedMaxRetries();
        var attempts = 0;
        Exception? lastException = null;

        while (true)
        {
            context.ThrowIfCancellationRequested();
            attempts++;

            try
            {
                return action();
            }
            catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (IsTransient(ex))
            {
                lastException = ex;
                if (attempts > maxRetries)
                {
                    break;
                }

                context.Progress?.ReportWarning(
                    $"Transient failure during '{stage}' for '{itemPath}' (attempt {attempts}/{maxRetries + 1}): {ex.Message}",
                    itemPath: itemPath,
                    stage: stage);
                context.WaitForRetryDelay();
            }
        }

        throw new ScanRetryExhaustedException(itemPath, stage, attempts, lastException);
    }

    internal static bool IsTransient(Exception exception)
    {
        if (exception is OperationCanceledException
            or UnauthorizedAccessException
            or System.Security.Authentication.AuthenticationException
            or NotSupportedException
            or PathTooLongException
            or DirectoryNotFoundException
            or FileNotFoundException
            or ArgumentException)
        {
            return false;
        }

        if (exception is TimeoutException)
        {
            return true;
        }

        if (exception is IOException)
        {
            return true;
        }

        return exception is System.Net.Sockets.SocketException ||
            exception is System.Net.Http.HttpRequestException
            {
                StatusCode: not (System.Net.HttpStatusCode.Unauthorized
                or System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.NotFound)
            };
    }
}
