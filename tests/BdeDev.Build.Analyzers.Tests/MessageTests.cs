using Microsoft.CodeAnalysis.Diagnostics;

namespace BdeDev.Build.Analyzers.Tests;

public sealed class MessageTests
{
    [Fact]
    public async Task CommentSaysWhereTheMeaningGoes()
    {
        var message = await MessageOf("BDE0001", new CommentAnalyzer(), Service("// a note\npublic sealed class Clock { }"));

        Assert.Contains("carry its meaning in a name (type, member, parameter or variable) or in a test, or delete it", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PackageCommentSaysWhereDocCommentsStay()
    {
        var project = new HouseProject("BdeDev.Testing").Setting("BdeDevVersion", "1.0.0").Source("Clock.cs", "namespace BdeDev.Testing;\n\n// a note\npublic sealed class Clock { }\n");
        var message = await MessageOf("BDE0001", new CommentAnalyzer(), project);

        Assert.Contains("/// stays only on externally visible API of a BdeDev package", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PragmaSaysFixTheCodeOrTheRule()
    {
        var message = await MessageOf("BDE0002", new SuppressionAnalyzer(), Service("#pragma warning disable CA1822\npublic sealed class Clock { }"));

        Assert.Contains("fix the code the warning points at", message, StringComparison.Ordinal);
        Assert.Contains("changes in BdeDev.Build", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SuppressMessageSaysFixTheCodeOrTheRule()
    {
        var message = await MessageOf("BDE0003", new SuppressionAnalyzer(), Service("[System.Diagnostics.CodeAnalysis.SuppressMessage(\"A\", \"B\")]\npublic sealed class Clock { }"));

        Assert.Contains("fix the code the diagnostic points at", message, StringComparison.Ordinal);
        Assert.Contains("changes in BdeDev.Build", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NoWarnSaysFixTheCodeOrTheRule()
    {
        var project = Service("public sealed class Clock { }")
            .AdditionalFile("/src/Plain.Demo.Api/Plain.Demo.Api.csproj", "<Project><PropertyGroup><NoWarn>CA1822</NoWarn></PropertyGroup></Project>", "MSBuild");
        var message = await MessageOf("BDE0004", new ConfigSuppressionAnalyzer(), project);

        Assert.Contains("fix the code the warning points at", message, StringComparison.Ordinal);
        Assert.Contains("changes in BdeDev.Build", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SeverityKeySaysWhereSeveritiesLive()
    {
        var project = Service("public sealed class Clock { }")
            .AdditionalFile("/src/.editorconfig", "dotnet_diagnostic.CA1822.severity = none\n", "AnalyzerConfig");
        var message = await MessageOf("BDE0005", new ConfigSuppressionAnalyzer(), project);

        Assert.Contains("diagnostic severities come from BdeDev.Build", message, StringComparison.Ordinal);
        Assert.Contains("fix the code the rule points at", message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("MediatR", "remove the package and call the handler from the endpoint")]
    [InlineData("Scrutor", "remove the package and register each service by hand in its Add* extension")]
    public async Task BannedPackagesSayWhatToDoInstead(string package, string instead)
    {
        var reference = string.Equals(package, "MediatR", StringComparison.Ordinal) ? Fakes.MediatR : Fakes.Scrutor;
        var message = await MessageOf("BDE0006", new BannedConstructAnalyzer(), Service("public sealed class Clock { }").Reference(reference));

        Assert.EndsWith(": " + instead, message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("public sealed class Clock { public static object Scan() => typeof(Clock).Assembly.GetTypes(); }",
        "register each endpoint in EndpointExtensions.MapEndpoints and each service in its Add* extension, by name")]
    [InlineData("public sealed class TodoRepository { }", "query the data source in the slice that needs the data")]
    [InlineData("public sealed class Result<T> { }",
        "return TypedResults.NotFound() or TypedResults.Problem(...) from the handler and map a domain exception in an IExceptionHandler")]
    public async Task BannedConstructsSayWhatToDoInstead(string declaration, string instead)
    {
        var message = await MessageOf("BDE0007", new BannedConstructAnalyzer(), Service(declaration));

        Assert.EndsWith(": " + instead, message, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryBannedEntrySaysWhyAndWhatInstead()
    {
        Assert.All(BannedConstructList.All, entry =>
        {
            Assert.NotEmpty(entry.Because);
            Assert.NotEmpty(entry.Instead);
        });
    }

    [Fact]
    public async Task UnroutedEndpointSaysHowToRouteIt()
    {
        var project = Service("""
            public interface IEndpoint { }

            public sealed class ListTodos : IEndpoint { }
            """);
        var message = await MessageOf("BDE0008", new RegistrationAnalyzer(), project);

        Assert.Contains("add .MapEndpoint<ListTodos>() to EndpointExtensions.MapEndpoints", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnregisteredHandlerSaysHowToRegisterIt()
    {
        var project = Service("public sealed class TodoCreatedHandler { public void Handle(string message) { } }").Reference(Fakes.Wolverine);
        var message = await MessageOf("BDE0009", new RegistrationAnalyzer(), project);

        Assert.Contains("add .Handler<TodoCreatedHandler>() to the routes passed to AddMessaging", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OwnNamespaceSaysWhereTheImportGoes()
    {
        var project = new HouseProject()
            .Source("Endpoints/IEndpoint.cs", "namespace Plain.Demo.Api.Endpoints;\n\npublic interface IEndpoint { }\n")
            .Source("Clock.cs", "using Plain.Demo.Api.Endpoints;\n\nnamespace Plain.Demo.Api;\n\npublic sealed class Clock { }\n");
        var message = await MessageOf("BDE0010", new OwnNamespaceAnalyzer(), project);

        Assert.Contains("to GlobalUsings.cs as 'global using Plain.Demo.Api.Endpoints;'", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExtensionBlockSaysWhichFormToUse()
    {
        var project = Service("public static class Text\n{\n    extension(string value)\n    {\n        public bool IsBlank() => value.Length == 0;\n    }\n}");
        var message = await MessageOf("BDE0011", new ExtensionFormAnalyzer(), project);

        Assert.Contains("classic extension methods taking 'this string' in a static class", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissingBuildFilesSaysHowToReferenceThePackage()
    {
        var message = await MessageOf("BDE0012", new HouseBuildAnalyzer(), Service("public sealed class Clock { }").WithoutHouseBuildFiles());

        Assert.Contains("reference BdeDev.Build with PrivateAssets=\"all\"", message, StringComparison.Ordinal);
    }

    private static HouseProject Service(string declarations) =>
        new HouseProject().Source("Clock.cs", "namespace Plain.Demo.Api;\n\n" + declarations + "\n");

    private static async Task<string> MessageOf(string id, DiagnosticAnalyzer analyzer, HouseProject project)
    {
        var diagnostics = await project.AnalyzeAsync(analyzer, TestContext.Current.CancellationToken);
        return Found.Single(diagnostics, id).GetMessage(System.Globalization.CultureInfo.InvariantCulture);
    }
}
