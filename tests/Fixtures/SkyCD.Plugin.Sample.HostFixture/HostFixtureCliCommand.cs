using CommandDotNet;
using SkyCD.SDK.Console;

namespace SkyCD.Plugin.Sample.HostFixture;

[Command("fixture-records")]
public sealed class HostFixtureCliCommand : IConsolePluginCapability, IConsoleCommandJsonOutput
{
    public bool JsonOutput { get; set; }

    [DefaultCommand]
    public int Execute([Option("fail")] bool fail = false, [Option("invalid-json")] bool invalidJson = false)
    {
        if (fail)
        {
            Console.WriteLine(JsonOutput && !invalidJson ? """{"error":"unavailable"}""" : "No records.");
            Console.Error.WriteLine("Records unavailable.");
            return 3;
        }

        Console.WriteLine(JsonOutput ? """{"records":[]}""" : "No records.");
        return 0;
    }
}
