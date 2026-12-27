using System;
using System.IO;
using Xunit;

namespace SkyCD.TestSupport.Tests;

public sealed class AppDataSandboxTests
{
    private const string AppDataVariable = "APPDATA";
    private const string XdgConfigVariable = "XDG_CONFIG_HOME";

    [Fact]
    public void Constructor_RedirectsAppDataAndExposesDatabaseDirectory()
    {
        var previousAppData = Environment.GetEnvironmentVariable(AppDataVariable);
        var previousXdgConfig = Environment.GetEnvironmentVariable(XdgConfigVariable);
        var sandbox = new AppDataSandbox();
        try
        {
            Assert.True(Directory.Exists(sandbox.Root));
            Assert.Equal(sandbox.Root, Environment.GetEnvironmentVariable(AppDataVariable));
            Assert.Equal(sandbox.Root, Environment.GetEnvironmentVariable(XdgConfigVariable));
            Assert.Equal(sandbox.DatabaseDirectory, AppDataSandbox.CurrentDatabaseDirectory);
        }
        finally
        {
            sandbox.Dispose();
            Restore(AppDataVariable, previousAppData);
            Restore(XdgConfigVariable, previousXdgConfig);
        }
    }

    [Fact]
    public void DatabaseDirectory_IsSkyCdFolderInsideTheRoot()
    {
        using var sandbox = new AppDataSandbox();
        Assert.Equal(Path.Combine(sandbox.Root, "SkyCD"), sandbox.DatabaseDirectory);
    }

    [Fact]
    public void Dispose_RestoresThePreviousValues()
    {
        var previousAppData = Environment.GetEnvironmentVariable(AppDataVariable);
        var previousXdgConfig = Environment.GetEnvironmentVariable(XdgConfigVariable);
        var previousDatabaseDirectory = AppDataSandbox.CurrentDatabaseDirectory;
        var dummyAppData = Path.Combine(Path.GetTempPath(), "skycd-sandbox-previous-appdata");
        var dummyXdgConfig = Path.Combine(Path.GetTempPath(), "skycd-sandbox-previous-xdg");
        try
        {
            Environment.SetEnvironmentVariable(AppDataVariable, dummyAppData);
            Environment.SetEnvironmentVariable(XdgConfigVariable, dummyXdgConfig);

            var sandbox = new AppDataSandbox();
            Assert.NotEqual(dummyAppData, Environment.GetEnvironmentVariable(AppDataVariable));
            sandbox.Dispose();

            Assert.Equal(dummyAppData, Environment.GetEnvironmentVariable(AppDataVariable));
            Assert.Equal(dummyXdgConfig, Environment.GetEnvironmentVariable(XdgConfigVariable));
            Assert.Equal(previousDatabaseDirectory, AppDataSandbox.CurrentDatabaseDirectory);
        }
        finally
        {
            Restore(AppDataVariable, previousAppData);
            Restore(XdgConfigVariable, previousXdgConfig);
        }
    }

    [Fact]
    public void Dispose_DeletesTheRoot()
    {
        var previousAppData = Environment.GetEnvironmentVariable(AppDataVariable);
        var previousXdgConfig = Environment.GetEnvironmentVariable(XdgConfigVariable);
        var sandbox = new AppDataSandbox();
        string root;
        try
        {
            root = sandbox.Root;
            Directory.CreateDirectory(sandbox.DatabaseDirectory);
            File.WriteAllText(Path.Combine(root, "sample.json"), "{}");
        }
        finally
        {
            sandbox.Dispose();
            Restore(AppDataVariable, previousAppData);
            Restore(XdgConfigVariable, previousXdgConfig);
        }

        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public void Dispose_Twice_IsSafeAndKeepsTheVariablesRestored()
    {
        var previousAppData = Environment.GetEnvironmentVariable(AppDataVariable);
        var previousXdgConfig = Environment.GetEnvironmentVariable(XdgConfigVariable);
        var previousDatabaseDirectory = AppDataSandbox.CurrentDatabaseDirectory;
        var sandbox = new AppDataSandbox();
        var root = sandbox.Root;
        try
        {
            sandbox.Dispose();
            sandbox.Dispose();

            Assert.False(Directory.Exists(root));
            Assert.Equal(previousAppData, Environment.GetEnvironmentVariable(AppDataVariable));
            Assert.Equal(previousXdgConfig, Environment.GetEnvironmentVariable(XdgConfigVariable));
            Assert.Equal(previousDatabaseDirectory, AppDataSandbox.CurrentDatabaseDirectory);
        }
        finally
        {
            Restore(AppDataVariable, previousAppData);
            Restore(XdgConfigVariable, previousXdgConfig);
        }
    }

    private static void Restore(string name, string? value) => Environment.SetEnvironmentVariable(name, value);
}
