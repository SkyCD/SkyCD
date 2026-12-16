using Xunit;

namespace SkyCD.Cli.Tests;

// Tests that mutate process-global state (the current directory, environment
// variables) run in this collection so they never overlap each other, even
// though each one restores the previous value in a finally block.
[CollectionDefinition("ProcessGlobalState", DisableParallelization = true)]
public sealed class ProcessGlobalStateCollection
{
}
