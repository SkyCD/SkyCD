using System;
using System.IO;
using System.Runtime.CompilerServices;
using DryIoc;
using SkyCD.App.DependencyInjection;
using SkyCD.App.DependencyInjection.Registrators;

namespace SkyCD.TestSupport;

internal static class HostDatabaseSetup
{
    private static readonly Lazy<TestWorkspace> Workspace = new(() =>
    {
        var workspace = new TestWorkspace();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => workspace.Dispose();
        return workspace;
    });

    [ModuleInitializer]
    internal static void ConfigureHost() =>
        RegisterDirectory(ServiceProvider.HostContainer, CreateIsolatedDirectory);

    internal static void RegisterServices(IRegistrator registrator)
    {
        RegisterDirectory(registrator, static () => AppDataSandbox.CurrentDatabaseDirectory ?? CreateIsolatedDirectory());
        new CouchbaseServiceRegistrator().RegisterServices(registrator);
    }

    private static void RegisterDirectory(IRegistrator registrator, Func<string> resolveDirectory) =>
        registrator.RegisterDelegate(resolveDirectory, Reuse.Singleton,
            serviceKey: CouchbaseServiceRegistrator.DatabaseDirectoryKey,
            ifAlreadyRegistered: IfAlreadyRegistered.Replace);

    private static string CreateIsolatedDirectory() =>
        Path.Combine(Workspace.Value.Root, Guid.NewGuid().ToString("N"));
}
