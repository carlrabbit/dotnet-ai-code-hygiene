using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiWorkbench.Autoformat.Core.Razor;

/// <summary>Controlled seams for the Razor host: SDK discovery and host creation. Production passes null; tests observe the call counts and inject faults.</summary>
internal sealed record RazorSeams(Func<ExecutionScope, string, RazorSdkIdentity> Discover, Func<RazorSdkIdentity, string, RazorCompilerHost> Create,
    Action<string>? AfterPublish = null, Action<string>? AfterPreparation = null);

/// <summary>
/// The invocation-local Razor host. The consumer's SDK is discovered and the compiler host is initialized only when the first Razor source
/// requires a parse, and the host is then reused for every file of the invocation. A failed discovery or initialization is retried exactly
/// once with fresh discovery and a fresh isolated context; a second failure is a product error naming the selected identity and both reasons.
/// Source parsing is never retried.
/// </summary>
internal sealed class RazorHostProvider(string root, ExecutionScope scope, RazorSeams? seams) : IDisposable
{
    private readonly RazorSeams effective = seams ?? new RazorSeams(RazorSdkDiscovery.Discover, RazorCompilerHost.Create);
    private RazorCompilerHost? host;

    /// <summary>The number of discovery attempts made in this invocation (one per resolution attempt).</summary>
    internal int DiscoveryAttempts { get; private set; }

    /// <summary>The initialized host, created on first use.</summary>
    internal RazorCompilerHost Host => host ??= Acquire();

    /// <summary>Controlled seam: runs after the Razor phase publishes, so a test can inject a write that the boundary proofs must catch. Null in production.</summary>
    internal Action<string>? AfterPublish => seams?.AfterPublish;

    /// <summary>Controlled seam: runs after every selected source and applicable import has been read, before the coordinator's checkpoint. Null in production.</summary>
    internal Action<string>? AfterPreparation => seams?.AfterPreparation;

    private RazorCompilerHost Acquire()
    {
        string? identity = null;
        string first;
        try
        {
            return Attempt(ref identity);
        }
        catch (Exception error) when (error is EnvironmentException or RazorAdapterException)
        {
            first = error.Message;
        }

        string second;
        try
        {
            return Attempt(ref identity);
        }
        catch (Exception error) when (error is EnvironmentException or RazorAdapterException)
        {
            second = error.Message;
        }

        string selected = identity ?? "SDK (no identity was reported)";
        throw new ProductException($"Razor formatting could not initialize the selected {selected} after one rediscovery. First attempt: {first} Second attempt: {second} No changes were made.");
    }

    private RazorCompilerHost Attempt(ref string? identity)
    {
        DiscoveryAttempts++;
        RazorSdkIdentity discovered = effective.Discover(scope, root);
        identity = discovered.ToString();
        return effective.Create(discovered, root);
    }

    public void Dispose()
    {
        host?.Dispose();
        host = null;
    }
}
