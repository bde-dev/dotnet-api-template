using System.Reflection;
using BenchmarkDotNet.Running;

namespace BdeDev.Benchmarks;

/// <summary>The entry point of a benchmark project.</summary>
public static class BenchmarkHost
{
    /// <summary>
    /// Runs the benchmarks in <paramref name="assembly"/> that <paramref name="args"/> select,
    /// taking BenchmarkDotNet's own command line (filter, job, exporters).
    /// </summary>
    /// <param name="assembly">The assembly that declares the benchmark classes.</param>
    /// <param name="args">The process's command-line arguments.</param>
    public static void Run(Assembly assembly, string[] args)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentNullException.ThrowIfNull(args);
        BenchmarkSwitcher.FromAssembly(assembly).Run(args);
    }
}
