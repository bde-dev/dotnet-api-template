using BenchmarkDotNet.Attributes;
using FluentValidation.Results;

namespace WebApiTemplate.Benchmarks;

[MemoryDiagnoser]
public class CreateTodoValidationBenchmarks
{
    private readonly CreateTodo.Validator _validator = new();
    private readonly CreateTodo.Request _valid = new("Write the benchmarks");
    private readonly CreateTodo.Request _invalid = new(new string('x', 201));

    [Benchmark(Baseline = true)]
    public ValidationResult Valid() => _validator.Validate(_valid);

    [Benchmark]
    public ValidationResult Invalid() => _validator.Validate(_invalid);
}
