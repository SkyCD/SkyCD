using System;
using System.IO;
using System.Security;

namespace SkyCD.TestSupport;

/// <summary>
/// Redirects the process-wide application-data locations into a throwaway workspace and
/// exposes a database directory for the host test registrations.
/// </summary>
/// <remarks>
/// The redirection is process-global: two live sandboxes overwrite each other, and any test that reads
/// those variables while a sandbox is active sees the redirected values. Tests must therefore not run in
/// parallel while a sandbox is active; SkyCD.App.Tests and SkyCD.UI.Tests disable test parallelization
/// for this reason. Keep the sandbox alive for exactly as long as the redirected state is needed.
/// </remarks>
public sealed class AppDataSandbox : IDisposable
{
    private const string AppDataVariable = "APPDATA";
    private const string XdgConfigVariable = "XDG_CONFIG_HOME";
    public static string? CurrentDatabaseDirectory { get; private set; }

    private readonly TestWorkspace workspace;
    private readonly string? previousAppData;
    private readonly string? previousXdgConfig;
    private readonly string? previousDatabaseDirectory;
    private bool disposed;

    /// <summary>
    /// Captures the current variable values, redirects them into a fresh workspace and creates the root.
    /// If any step fails, the variables already changed are restored and the workspace is deleted before
    /// the exception is rethrown, so a failed constructor leaves no redirected state behind.
    /// </summary>
    public AppDataSandbox()
    {
        previousAppData = Environment.GetEnvironmentVariable(AppDataVariable);
        previousXdgConfig = Environment.GetEnvironmentVariable(XdgConfigVariable);
        previousDatabaseDirectory = CurrentDatabaseDirectory;

        workspace = new TestWorkspace();
        string root;
        string databaseDirectory;
        try
        {
            root = workspace.Root;
            databaseDirectory = Path.Combine(root, "SkyCD");
            Environment.SetEnvironmentVariable(AppDataVariable, root);
            Environment.SetEnvironmentVariable(XdgConfigVariable, root);
            CurrentDatabaseDirectory = databaseDirectory;
        }
        catch
        {
            RestoreEnvironment();
            workspace.Dispose();
            throw;
        }

        Root = root;
        DatabaseDirectory = databaseDirectory;
    }

    /// <summary>Absolute path of the app-data root; the directory exists for as long as the sandbox is alive.</summary>
    public string Root { get; }

    /// <summary>Absolute path of the catalog database directory used by the sandbox.</summary>
    public string DatabaseDirectory { get; }

    /// <summary>Restores the previous sandbox and deletes its workspace; safe to call more than once.</summary>
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        RestoreEnvironment();
        workspace.Dispose();
    }

    private void RestoreEnvironment()
    {
        TryRestore(AppDataVariable, previousAppData);
        TryRestore(XdgConfigVariable, previousXdgConfig);
        CurrentDatabaseDirectory = previousDatabaseDirectory;
    }

    private static void TryRestore(string name, string? value)
    {
        try
        {
            Environment.SetEnvironmentVariable(name, value);
        }
        catch (Exception exception) when (exception is ArgumentException or SecurityException)
        {
            // Restoring one variable must not stop the remaining ones from being restored.
        }
    }
}
