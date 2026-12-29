using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace BdeDev.Build.Analyzers.Tests;

public sealed class OwnNamespaceTests
{
    private const string Declarations = """
        namespace Plain.Demo.Api.Endpoints
        {
            public interface IEndpoint { }
        }

        namespace Plain.Demo.Api.Features.Todos
        {
            public sealed class TodoStore { }

            public static class TodoMath
            {
                public static int Double(int value) => value * 2;
            }
        }
        """;

    [Theory]
    [InlineData("using Plain.Demo.Api.Endpoints;", "Plain.Demo.Api.Endpoints")]
    [InlineData("global using Plain.Demo.Api.Endpoints;", "Plain.Demo.Api.Endpoints")]
    [InlineData("using static Plain.Demo.Api.Features.Todos.TodoMath;", "static Plain.Demo.Api.Features.Todos.TodoMath")]
    [InlineData("using Store = Plain.Demo.Api.Features.Todos.TodoStore;", "Store = Plain.Demo.Api.Features.Todos.TodoStore")]
    [InlineData("using Plain.Demo.Api;", "Plain.Demo.Api")]
    public async Task AnOwnNamespaceImportedOutsideGlobalUsingsFails(string directive, string imported)
    {
        var diagnostics = await Analyze(new HouseProject(), "Features/Todos/GetTodo.cs", directive);

        Assert.Contains($"global using {imported};", Found.Single(diagnostics, "BDE0010").GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GlobalUsingsCsHoldsTheOwnNamespaces()
    {
        var diagnostics = await Analyze(new HouseProject(), "GlobalUsings.cs", "global using Plain.Demo.Api.Endpoints;\nglobal using Plain.Demo.Api.Features.Todos;");

        Assert.Empty(diagnostics);
    }

    [Theory]
    [InlineData("using System.Text;")]
    [InlineData("using System.Collections.Generic;")]
    public async Task ForeignAndSharedNamespacesBuild(string directive)
    {
        var project = new HouseProject().Source("Extensions/ListExtensions.cs", """
            namespace System.Collections.Generic
            {
                public static class ListExtensions
                {
                    public static bool IsBlank(this List<string> values) => values.Count == 0;
                }
            }
            """);

        Assert.Empty(await Analyze(project, "Features/Todos/GetTodo.cs", directive));
    }

    [Fact]
    public async Task OwnershipFollowsTheAssemblyNotTheTemplateName()
    {
        var project = new HouseProject("Acme.Billing.Api").Source("Endpoints/IEndpoint.cs", """
            namespace Acme.Billing.Api.Endpoints;

            public interface IEndpoint { }
            """);

        var diagnostics = await Analyze(project, "Features/Invoices/GetInvoice.cs", "using Acme.Billing.Api.Endpoints;", declarations: false);

        Assert.Equal(["BDE0010"], Found.Ids(diagnostics));
    }

    [Fact]
    public async Task ATestProjectImportingTheProjectItTestsFails()
    {
        var diagnostics = await TestProject(Fakes.TestedApi, projectReference: true, "using Plain.Demo.Api.Endpoints;");

        Assert.Equal(["BDE0010"], Found.Ids(diagnostics));
    }

    [Fact]
    public async Task ATestProjectImportingAPackageBuilds()
    {
        var diagnostics = await TestProject(Fakes.TestedApi, projectReference: false, "using Plain.Demo.Api.Endpoints;");

        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task ATestProjectImportingItsOwnNamespaceFails()
    {
        var diagnostics = await TestProject(Fakes.TestedApi, projectReference: true, "using Plain.Demo.Api.Tests.Infrastructure;");

        Assert.Equal(["BDE0010"], Found.Ids(diagnostics));
    }

    private static Task<ImmutableArray<Diagnostic>> TestProject(MetadataReference tested, bool projectReference, string directive)
    {
        var project = new HouseProject("Plain.Demo.Api.Tests")
            .Reference(Fakes.Xunit)
            .Source("Infrastructure/AppFixture.cs", "namespace Plain.Demo.Api.Tests.Infrastructure;\n\npublic sealed class AppFixture { }\n")
            .Source("TodoTests.cs", $$"""
                {{directive}}

                namespace Plain.Demo.Api.Tests;

                public sealed class TodoTests
                {
                    [Xunit.Fact]
                    public void Maps() { }
                }
                """);
        project = projectReference ? project.ProjectReference(tested, "Plain.Demo.Api") : project.Reference(tested);
        return project.AnalyzeAsync(new OwnNamespaceAnalyzer(), TestContext.Current.CancellationToken);
    }

    private static Task<ImmutableArray<Diagnostic>> Analyze(HouseProject project, string path, string directive, bool declarations = true)
    {
        if (declarations)
        {
            project.Source("Declarations.cs", Declarations);
        }

        return project
            .Source(path, $$"""
                {{directive}}

                namespace Plain.Demo.Api.Features.Todos.Probe
                {
                    public sealed class Probe { }
                }
                """)
            .AnalyzeAsync(new OwnNamespaceAnalyzer(), TestContext.Current.CancellationToken);
    }
}
