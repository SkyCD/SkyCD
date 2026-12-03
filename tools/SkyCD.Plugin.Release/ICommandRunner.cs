namespace SkyCD.Plugin.Release;

public interface ICommandRunner
{
    string Run(string executable, string workingDirectory, bool capture, params string[] arguments);
}
