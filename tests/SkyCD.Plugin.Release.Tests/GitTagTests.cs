using SkyCD.Plugin.Release;
using SkyCD.Plugin.Release.Exceptions;
using Xunit;

namespace SkyCD.Plugin.Release.Tests;

public sealed class GitTagTests
{
    [Fact]
    public void ActualTagMustMatchProjectHeadAndMain()
    {
        var root = Directory.CreateTempSubdirectory("release-git-");
        try
        {
            var commands = new CommandRunner();
            void Git(params string[] args) => commands.Run("git", root.FullName, true, args);
            Git("init", "-q");
            Git("config", "user.name", "Release tests");
            Git("config", "user.email", "release-tests@example.invalid");
            Git("-c", "commit.gpgsign=false", "commit", "--allow-empty", "-qm", "Initial");
            Git("update-ref", "refs/remotes/origin/main", "HEAD");
            Git("tag", "v1.2.3");
            var workflow = new ReleaseWorkflow(new(new Dictionary<string, string>(), root.FullName), commands, null!, null!);
            workflow.ValidateTag("v1.2.3", "1.2.3");
            Assert.Throws<InvalidDataException>(() => workflow.ValidateTag("v1.2.3", "1.2.4"));
            Git("-c", "commit.gpgsign=false", "commit", "--allow-empty", "-qm", "Unmerged");
            Git("tag", "v1.2.4");
            Assert.Throws<ReleaseCommandException>(() => workflow.ValidateTag("v1.2.4", "1.2.4"));
            Assert.Throws<InvalidDataException>(() => workflow.ValidateTag("v1.2.3", "1.2.3"));
        }
        finally
        {
            // Git marks object files read-only on Windows; clear that flag within this fixture only.
            foreach (var file in root.EnumerateFiles("*", SearchOption.AllDirectories))
                file.Attributes &= ~FileAttributes.ReadOnly;
            root.Delete(true);
        }
    }

    [Fact]
    public void FailedCommandsDoNotExposeArguments()
    {
        var error = Assert.Throws<ReleaseCommandException>(() => new CommandRunner().Run("dotnet", Path.GetTempPath(), true, "nonexistent-fake-secret"));
        Assert.DoesNotContain("fake-secret", error.Message);
    }
}
