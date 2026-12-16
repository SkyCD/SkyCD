using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using SkyCD.TestSupport;
using Xunit;
using Xunit.Sdk;

namespace SkyCD.App.Tests;

/// <summary>
/// Issue #999: the design-token gate is the rule contributors and agents actually hit, so the
/// fixture markup below is checked by the real script rather than by a copy of its expressions.
/// </summary>
public sealed class DesignTokenGateTests
{
    private const string ViolatingFixture = """
        <UserControl xmlns="https://github.com/avaloniaui">
            <StackPanel Padding="8,6">
                <Border Margin="16 12" />
                <TextBox Margin="0,0,0,4" Padding="0" />
                <ListBox.Styles>
                    <Style Selector="ListBoxItem">
                        <Setter Property="Padding" Value="14,10" />
                    </Style>
                </ListBox.Styles>
            </StackPanel>
        </UserControl>
        """;

    private const string CompliantFixture = """
        <UserControl xmlns="https://github.com/avaloniaui">
            <StackPanel Padding="{DynamicResource SkyRowPadding}">
                <Border Margin="{DynamicResource SkyInsetLg}" />
                <TextBox Margin="{DynamicResource SkyGapBottomXs}" Padding="0" />
                <ListBox.Styles>
                    <Style Selector="ListBoxItem">
                        <Setter Property="Padding" Value="{DynamicResource SkyControlPadding}" />
                    </Style>
                </ListBox.Styles>
            </StackPanel>
        </UserControl>
        """;

    [Fact]
    public void Gate_FailsOnLiteralInsets()
    {
        using var workspace = new TestWorkspace();
        WriteRepository(workspace, ViolatingFixture);

        var (exitCode, output) = RunGate(workspace.Root);

        Assert.Equal(1, exitCode);
        Assert.Contains("uses a literal inset value '8,6'", output, StringComparison.Ordinal);
        Assert.Contains("uses a literal inset value '16 12'", output, StringComparison.Ordinal);
        Assert.Contains("uses a literal inset value '14,10'", output, StringComparison.Ordinal);
        Assert.DoesNotContain("literal inset value '0'", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Gate_PassesForTokenisedInsetsAndZeroResets()
    {
        using var workspace = new TestWorkspace();
        WriteRepository(workspace, CompliantFixture);

        var (exitCode, output) = RunGate(workspace.Root);

        Assert.Equal(0, exitCode);
        Assert.Contains("Design token check passed", output, StringComparison.Ordinal);
    }

    private const string ColorViolatingFixture = """
        <UserControl xmlns="https://github.com/avaloniaui">
            <StackPanel Spacing="{DynamicResource SkySpaceSm}">
                <Border Background="#2E2E2E" />
                <TextBlock Foreground="#9BD1FF" />
                <Border.Styles>
                    <Style Selector="Border.alert">
                        <Setter Property="BorderBrush" Value="#DC2626" />
                        <Setter Property="CornerRadius" Value="4" />
                    </Style>
                </Border.Styles>
                <Border CornerRadius="7" />
            </StackPanel>
        </UserControl>
        """;

    private const string ColorCompliantFixture = """
        <UserControl xmlns="https://github.com/avaloniaui">
            <StackPanel Spacing="{DynamicResource SkySpaceSm}">
                <Border Background="{DynamicResource ThemeBorderLowBrush}" />
                <TextBlock Foreground="{DynamicResource SkyStatusInfoForeground}" />
                <Border.Styles>
                    <Style Selector="Border.alert">
                        <Setter Property="BorderBrush" Value="{DynamicResource SkyAlertErrorBorder}" />
                        <Setter Property="CornerRadius" Value="{DynamicResource SkyCornerRadius}" />
                    </Style>
                </Border.Styles>
                <Border CornerRadius="{DynamicResource SkyAcpAgentBadgeRadius}" />
            </StackPanel>
        </UserControl>
        """;

    private const string BrushDefinitionFixture = """
        <Styles xmlns="https://github.com/avaloniaui">
            <Styles.Resources>
                <ResourceDictionary>
                    <ResourceDictionary.ThemeDictionaries>
                        <ResourceDictionary x:Key="Dark">
                            <SolidColorBrush x:Key="LocalBrush" Color="#2E2E2E" />
                        </ResourceDictionary>
                    </ResourceDictionary.ThemeDictionaries>
                </ResourceDictionary>
            </Styles.Resources>
        </Styles>
        """;

    private const string ColumnViolatingFixture = """
        <UserControl xmlns="https://github.com/avaloniaui">
            <StackPanel Spacing="{DynamicResource SkySpaceSm}">
                <Grid ColumnDefinitions="180,*" />
                <Grid>
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width="140" />
                        <ColumnDefinition Width="*" />
                    </Grid.ColumnDefinitions>
                </Grid>
                <Grid ColumnDefinitions="2*,Auto" />
            </StackPanel>
        </UserControl>
        """;

    private const string ColumnCompliantFixture = """
        <UserControl xmlns="https://github.com/avaloniaui">
            <StackPanel Spacing="{DynamicResource SkySpaceSm}">
                <Grid>
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width="{StaticResource SkyFormLabelWidth}" />
                        <ColumnDefinition Width="*" />
                    </Grid.ColumnDefinitions>
                </Grid>
                <Grid ColumnDefinitions="2*,Auto" />
            </StackPanel>
        </UserControl>
        """;

    [Fact]
    public void Gate_FailsOnHardCodedColorsAndCornerRadii()
    {
        using var workspace = new TestWorkspace();
        WriteRepository(workspace, ColorViolatingFixture);

        var (exitCode, output) = RunGate(workspace.Root);

        Assert.Equal(1, exitCode);
        Assert.Contains("hard-coded color 'Background=\"#2E2E2E\"'", output, StringComparison.Ordinal);
        Assert.Contains("hard-coded color 'Foreground=\"#9BD1FF\"'", output, StringComparison.Ordinal);
        Assert.Contains("hard-coded color 'Property=\"BorderBrush\" Value=\"#DC2626\"'", output, StringComparison.Ordinal);
        Assert.Contains("literal CornerRadius value 'Property=\"CornerRadius\" Value=\"4'", output, StringComparison.Ordinal);
        Assert.Contains("literal CornerRadius value 'CornerRadius=\"7'", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Gate_PassesForThemeBrushesAndRadiusTokens()
    {
        using var workspace = new TestWorkspace();
        WriteRepository(workspace, ColorCompliantFixture);

        var (exitCode, output) = RunGate(workspace.Root);

        Assert.Equal(0, exitCode);
        Assert.Contains("Design token check passed", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Gate_AllowsBrushDefinitionsToCarryLiteralColors()
    {
        using var workspace = new TestWorkspace();
        WriteRepository(workspace, BrushDefinitionFixture);

        var (exitCode, output) = RunGate(workspace.Root);

        Assert.Equal(0, exitCode);
        Assert.Contains("Design token check passed", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Gate_FailsOnLiteralLeadingColumnWidths()
    {
        using var workspace = new TestWorkspace();
        WriteRepository(workspace, ColumnViolatingFixture);

        var (exitCode, output) = RunGate(workspace.Root);

        Assert.Equal(1, exitCode);
        Assert.Contains("literal width 'ColumnDefinitions=\"180,'", output, StringComparison.Ordinal);
        Assert.Contains("literal Width", output, StringComparison.Ordinal);
        Assert.DoesNotContain("2*,Auto", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Gate_PassesForTokenisedLabelColumnsAndStarSizes()
    {
        using var workspace = new TestWorkspace();
        WriteRepository(workspace, ColumnCompliantFixture);

        var (exitCode, output) = RunGate(workspace.Root);

        Assert.Equal(0, exitCode);
        Assert.Contains("Design token check passed", output, StringComparison.Ordinal);
    }

    private const string StaticReferenceFixture = """
        <UserControl xmlns="https://github.com/avaloniaui">
            <StackPanel Spacing="{DynamicResource SkySpaceSm}">
                <TextBlock Text="x" Tag="{StaticResource SkyNoSuchToken}" />
                <TextBlock Text="y" Tag="{StaticResource SkyMenuGestureTextConverter}" />
            </StackPanel>
        </UserControl>
        """;

    [Fact]
    public void Gate_ValidatesStaticTokenReferencesButSkipsConverters()
    {
        using var workspace = new TestWorkspace();
        WriteRepository(workspace, StaticReferenceFixture);

        var (exitCode, output) = RunGate(workspace.Root);

        Assert.Equal(1, exitCode);
        Assert.Contains("references undefined design token 'SkyNoSuchToken'", output, StringComparison.Ordinal);
        Assert.DoesNotContain("SkyMenuGestureTextConverter", output, StringComparison.Ordinal);
    }

    /// <summary>
    /// The script resolves the token dictionary and the scanned roots from the repository root it is
    /// given, so a fixture only has to mirror those two paths.
    /// </summary>
    private static void WriteRepository(TestWorkspace workspace, string xaml)
    {
        var tokens = File.ReadAllText(ComponentSource.PathFor("SkyCD.UI.Components", "Styles", "DesignTokens.axaml"));
        workspace.CreateFile(Path.Combine("src", "SkyCD.UI", "Styles", "DesignTokens.axaml"), tokens);
        workspace.CreateFile(Path.Combine("src", "Fixtures", "Views", "Insets.axaml"), xaml);
    }

    private static (int ExitCode, string Output) RunGate(string repositoryRoot)
    {
        var script = Path.Combine(FindRepoRoot(), "tools", "scripts", "ci", "check-design-tokens.ps1");
        var startInfo = new ProcessStartInfo("pwsh")
        {
            Arguments = $"-NoProfile -NonInteractive -File \"{script}\" -RepositoryRoot \"{repositoryRoot}\"",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        using var process = Start(startInfo);
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();

        return (process.ExitCode, output + error);
    }

    /// <summary>
    /// The gate is a PowerShell script and CI runs it in the style job, so a machine without pwsh on PATH
    /// cannot run it; those runs skip instead of failing or passing on assertions that never executed.
    /// </summary>
    private static Process Start(ProcessStartInfo startInfo)
    {
        try
        {
            return Process.Start(startInfo) ?? throw new InvalidOperationException("pwsh did not return a process.");
        }
        catch (Win32Exception exception)
        {
            throw SkipException.ForSkip(
                "pwsh is not on PATH; install PowerShell 7 to run the design-token gate. " + exception.Message);
        }
    }

    private static string FindRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "SkyCD.slnx")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Repository root with SkyCD.slnx was not found.");
    }
}
