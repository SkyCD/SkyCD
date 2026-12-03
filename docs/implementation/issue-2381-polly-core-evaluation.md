# Issue #2381: Polly.Core retry-execution evaluation

## Verdict

**Not adopted.** `ScanRetryExecutor` keeps its purpose-built retry loop. Polly.Core can
express the same retry policy, but it does not reduce retry maintenance: every
responsibility this issue lists — transient classification, retry counts and delays,
cancellation, progress warnings and the details carried by
`ScanRetryExhaustedException` — stays custom code around the pipeline.

## What adoption would replace

`ScanRetryExecutor.Execute` (`src/SkyCD.Presentation/Scanning/ScanRetryExecutor.cs`) is a
~20-line loop: check cancellation, invoke the action, classify failures through
`IsTransient`, report one warning per retry, wait the bounded delay, and throw
`ScanRetryExhaustedException(itemPath, stage, attempts, lastException)` when retries are
exhausted.

The equivalent Polly.Core 8.9.1 pipeline, preserving the current contract, would be:

```csharp
var pipeline = new ResiliencePipelineBuilder()
    .AddRetry(new RetryStrategyOptions
    {
        ShouldHandle = args => new ValueTask<bool>(
            args.Outcome.Exception is { } exception && IsTransient(exception)),
        MaxRetryAttempts = maxRetries,
        Delay = context.Traversal.GetBoundedRetryDelay(),
        BackoffType = DelayBackoffType.Constant,
        UseJitter = false,
        OnRetry = args =>
        {
            context.Progress?.ReportWarning(
                $"Transient failure during '{stage}' for '{itemPath}' "
                + $"(attempt {args.AttemptNumber + 1}/{maxRetries + 1}): {args.Outcome.Exception?.Message}",
                itemPath: itemPath,
                stage: stage);
            return default;
        }
    })
    .Build();

try
{
    return pipeline.Execute(action, context.CancellationToken);
}
catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested)
{
    throw;
}
catch (Exception exception) when (IsTransient(exception))
{
    throw new ScanRetryExhaustedException(itemPath, stage, maxRetries + 1, exception);
}
```

## Requirement-by-requirement comparison

| Requirement | Current loop | Polly.Core 8.9.1 | Kept as custom code |
|---|---|---|---|
| Transient classification | `IsTransient` predicate (protocol, IO, socket, network, timeout rules) | Passed verbatim as `ShouldHandle` | Yes — the predicate itself, unchanged |
| Retry counts and delays | `MaxRetries` / `RetryDelay` with `attempts > maxRetries` stop | `MaxRetryAttempts` / `Delay` with `DelayBackoffType.Constant` | No |
| Warning per retry | Formatted message with attempt counter and stage/item path | `OnRetry` callback can format the same message | Yes — the callback is the same formatting code |
| Cancellation | Checked before each attempt and inside the delay wait | Token passed to the sync `Execute`; the 8.9.1 sync delay uses `Task.Delay(delay, timeProvider, token).GetAwaiter().GetResult()`, so it is cancelled during the delay | No |
| `ScanRetryExhaustedException` details | Thrown directly with attempts and the last exception | The pipeline rethrows the last outcome; path/stage/attempts wrapping needs the catch block above | Yes — the wrapper and `IsTransient` catch filter |
| Zero retries (`MaxRetries = 0`) | A transient failure still throws `ScanRetryExhaustedException` with one attempt | `MaxRetryAttempts = 0` rethrows the original `IOException` | Yes — the wrapper is required to preserve the contract |

Verification notes, checked against the Polly 8.9.1 source at tag `8.9.1`:

- `RetryResilienceStrategy<T>` reports `OnRetry` with a 0-based `AttemptNumber`, only when
  another attempt follows, and rethrows the last outcome once `MaxRetryAttempts` is
  reached — matching when the current loop reports warnings and how it ends.
- `TimeProviderExtensions.DelayAsync` waits with `Task.Delay(delay, timeProvider, token)`
  for synchronous executions, so cancellation during the retry delay is preserved.
- Polly's own guidance is to build a pipeline once and reuse it, which the per-call shape
  of `ScanRetryExecutor` contradicts (see below).

## Why not adopted

- **No reduction in custom code.** The classified exceptions, the typed exhaustion
  exception, the warning text and the zero-retry behavior all remain SkyCD code; only the
  `while` loop disappears, replaced by an equivalent builder configuration and a catch
  block.
- **Per-call cost or extra plumbing.** `Execute` is invoked for every directory listing by
  `FileSystemCatalogTraverser` and for every remote connect and listing by
  `RemoteCatalogScanner` — thousands of times per scan. Building a
  `ResiliencePipelineBuilder`/`ResiliencePipeline` per call adds allocations on that path.
  Reusing one pipeline would require carrying the per-call item path and stage through
  `ResilienceContext.Properties`, which is more indirection than the loop it replaces.
- **New dependency without a correctness gap.** The current loop's cancellation and
  warning ordering are covered by tests (below); Polly would add a package to the
  dependency tree without closing a known defect.

## Compatibility and licensing (checked in case of adoption)

- `Polly.Core` 8.9.1 is the latest stable release at evaluation time (2026-12-04).
- It ships a `net10.0` dependency group with **no** dependencies, so the resolved tree
  stays a single package on the project's target framework.
- The nuspec declares `BSD-3-Clause`, which the Trivy gate in
  [dependency-policy.md](../legal/dependency-policy.md) classifies as permissive and
  passes. Licensing would not block adoption; the decision rule in #2381 does.

## Verification of the retry contract

`tests/SkyCD.App.Tests/ScanRetryExecutorTests.cs` exercises `ScanRetryExecutor` directly;
the traversal-level tests keep covering the integrated behavior:

| Scenario | Tests |
|---|---|
| Transient failure retried, then succeeds | `ScanRetryExecutorTests.TransientFailure_RetriesUntilSuccess`, `ScanTraversalResilienceTests.FolderScan_DisconnectThenReconnect_RetriesAndSucceeds` |
| Permanent failure not retried (single attempt, no warning) | `ScanRetryExecutorTests.PermanentFailure_IsNotRetried`, `ScanTraversalResilienceTests.FolderScan_PermissionFailureOnChild_IsFailedItem_NotFatal` |
| Exhaustion details (`Path`, `Stage`, `Attempts`, inner exception) and one warning per retry | `ScanRetryExecutorTests.Exhaustion_ThrowsTypedExceptionWithDetails`, `ScanTraversalResilienceTests.FolderScan_RetryExhaustionOnRoot_IsFatal` |
| Cancellation during the retry delay | `ScanRetryExecutorTests.Cancellation_DuringRetryDelay_ThrowsPromptly`, `ScanTraversalResilienceTests.FolderScan_PropagatesCancellationDuringRetryWait` |

## Revisit trigger

Revisit adoption if scans need strategies beyond a fixed retry count (circuit breaking,
hedging, per-call timeouts) or if a pipeline can be cached per `ScanOperationContext`
without per-call property plumbing.
