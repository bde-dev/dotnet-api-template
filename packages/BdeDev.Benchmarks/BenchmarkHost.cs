using System.Reflection;
using BenchmarkDotNet.Running;

namespace BdeDev.Benchmarks;

/// <summary>The entry point of a benchmark project.</summary>
public static class BenchmarkHost
{
    private const string InProcess = "--inProcess";

    /// <summary>
    /// Runs the benchmarks in <paramref name="assembly"/> that <paramref name="args"/> select,
    /// taking BenchmarkDotNet's own command line (filter, job, exporters). Every benchmark runs in this
    /// process, as <c>--inProcess</c> asks, because the project BenchmarkDotNet would otherwise generate and
    /// build for each one is held to the house rules and refused. The benchmarks share one runtime, its heap
    /// and what it has already compiled: compare the numbers of one run with each other, and expect no
    /// comparison between runtimes.
    /// </summary>
    /// <param name="assembly">The assembly that declares the benchmark classes.</param>
    /// <param name="args">The process's command-line arguments.</param>
    public static void Run(Assembly assembly, string[] args)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentNullException.ThrowIfNull(args);
        var alreadyInProcess = args.Contains(InProcess, StringComparer.Ordinal) || args.Contains("-i", StringComparer.Ordinal);
        BenchmarkSwitcher.FromAssembly(assembly).Run(alreadyInProcess ? args : [InProcess, .. args]);
    }
}
