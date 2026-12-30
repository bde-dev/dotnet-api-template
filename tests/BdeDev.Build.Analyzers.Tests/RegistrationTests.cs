namespace BdeDev.Build.Analyzers.Tests;

public sealed class RegistrationTests
{
    private const string Contract = """
        namespace Plain.Demo.Api.Endpoints;

        public interface IEndpoint
        {
            static abstract void Map(System.Collections.Generic.List<string> routes);
        }
        """;

    private const string Endpoints = """
        namespace Plain.Demo.Api.Features.Todos;

        using Plain.Demo.Api.Endpoints;

        public sealed class GetTodo : IEndpoint
        {
            public static void Map(System.Collections.Generic.List<string> routes) => routes.Add("GET /todos/{id}");
        }

        public sealed class ListTodos : IEndpoint
        {
            public static void Map(System.Collections.Generic.List<string> routes) => routes.Add("GET /todos");
        }

        public abstract class EndpointBase : IEndpoint
        {
            public static void Map(System.Collections.Generic.List<string> routes) { }
        }
        """;

    [Fact]
    public async Task AnEndpointMissingFromTheRouteTableFails()
    {
        var diagnostics = await Endpoint(RouteTable("routes.MapEndpoint<GetTodo>();"));

        var found = Found.Single(diagnostics, "BDE0008");
        Assert.Contains("Endpoint ListTodos", found.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        Assert.EndsWith("Features/Todos/Endpoints.cs", found.Location.GetLineSpan().Path, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("_ = typeof(ListTodos);")]
    [InlineData("_ = nameof(ListTodos);")]
    [InlineData("_ = new ListTodos().ToString();")]
    [InlineData("new ListTodos().ToString();")]
    [InlineData("_ = new ListTodos().ToString() ?? string.Empty;")]
    [InlineData("_ = (new ListTodos()).GetType().Name;")]
    [InlineData("ListTodos? later = null; _ = later;")]
    public async Task AnEndpointOnlyMentionedInTheRouteTableFails(string mention)
    {
        var diagnostics = await Endpoint(RouteTable("routes.MapEndpoint<GetTodo>(); " + mention));

        Assert.Contains("Endpoint ListTodos", Found.Single(diagnostics, "BDE0008").GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("foreach (var map in new System.Action<System.Collections.Generic.List<string>>[] { GetTodo.Map, ListTodos.Map }) { map(routes); }")]
    [InlineData("System.Collections.Generic.List<System.Action<System.Collections.Generic.List<string>>> maps = [GetTodo.Map, ListTodos.Map]; maps.ForEach(map => map(routes));")]
    [InlineData("Apply(GetTodo.Map); Apply(ListTodos.Map); void Apply(System.Action<System.Collections.Generic.List<string>> map) => map(routes);")]
    [InlineData("System.Action<System.Collections.Generic.List<string>> map = GetTodo.Map; map += ListTodos.Map; map(routes);")]
    [InlineData("Add(typeof(GetTodo)); Add(typeof(ListTodos)); void Add(System.Type endpoint) => routes.Add(endpoint.Name);")]
    [InlineData("foreach (var endpoint in new[] { typeof(GetTodo), typeof(ListTodos) }) { routes.Add(endpoint.Name); }")]
    [InlineData("Add((typeof(GetTodo), typeof(ListTodos))); void Add((System.Type First, System.Type Second) endpoints) => routes.Add(endpoints.First.Name);")]
    [InlineData("Add(new GetTodo()); Add(new ListTodos()); void Add(IEndpoint endpoint) => routes.Add(endpoint.ToString() ?? string.Empty);")]
    [InlineData("foreach (var endpoint in Endpoints()) { routes.Add(endpoint.Name); } static System.Collections.Generic.IEnumerable<System.Type> Endpoints() { yield return typeof(GetTodo); yield return typeof(ListTodos); }")]
    [InlineData("routes.MapEndpoint<GetTodo>(); Apply(new ListTodos().Equals); void Apply(System.Func<object, bool> map) => map(routes);")]
    [InlineData("routes.MapEndpoint<GetTodo>(); routes.Add(new ListTodos().ToString() ?? string.Empty);")]
    [InlineData("routes.MapEndpoint<GetTodo>(); var name = (new ListTodos()).GetType().Name; routes.Add(name);")]
    [InlineData("routes.MapEndpoint<GetTodo>(); Add(new ListTodos() as IEndpoint); void Add(IEndpoint endpoint) => routes.Add(endpoint.GetType().Name);")]
    [InlineData("routes.MapEndpoint<GetTodo>(); IEndpoint? kept = null; Add(kept ?? new ListTodos()); void Add(IEndpoint endpoint) => routes.Add(endpoint.GetType().Name);")]
    public async Task AnEndpointTheRouteTableHandsOnBuilds(string registrations)
    {
        var diagnostics = await Endpoint(RouteTable(registrations));

        Assert.Empty(diagnostics);
    }

    [Theory]
    [InlineData("new ArchiveTodo().Add();")]
    [InlineData("new ArchiveTodo()?.Add();")]
    [InlineData("new ArchiveTodo().Register();")]
    [InlineData("new ArchiveTodo().Named(\"archive\").Register();")]
    [InlineData("new ArchiveTodo(routes);")]
    [InlineData("_ = new ArchiveTodo(routes);")]
    [InlineData("new ArchiveTodo { Mapped = routes }.Register();")]
    [InlineData("new ArchiveTodo().Mapped = routes;")]
    [InlineData("static void With(ArchiveTodo endpoint) => endpoint.Register();")]
    [InlineData("static void With(ArchiveTodo endpoint) => endpoint.Add();")]
    [InlineData("static void With(ArchiveTodo? endpoint) => endpoint?.Add();")]
    [InlineData("EndpointSet<ArchiveTodo>.Shared.Fill(routes);")]
    [InlineData("typeof(ArchiveTodo).GetMethod(\"Map\")?.Invoke(null, new object[] { routes });")]
    [InlineData("routes.Add(typeof(ArchiveTodo).Name);")]
    [InlineData("routes.Add($\"{typeof(ArchiveTodo)}\");")]
    [InlineData("foreach (var endpoint in new[] { new { Type = typeof(ArchiveTodo) } }) { routes.Add(endpoint.Type.Name); }")]
    [InlineData("new System.Collections.Generic.List<System.Type> { typeof(ArchiveTodo) }.ForEach(endpoint => routes.Add(endpoint.Name));")]
    [InlineData("routes.Add(new[] { typeof(ArchiveTodo) }[0].Name);")]
    [InlineData("var names = new System.Collections.Generic.Dictionary<System.Type, string>(); names[typeof(ArchiveTodo)] = \"archive\";")]
    [InlineData("if (new ArchiveTodo() is IEndpoint found) { found.Add(); }")]
    [InlineData("[Registers(typeof(ArchiveTodo))] static void Registered() { }")]
    public async Task AnEndpointPutToUseInAnyShapeBuilds(string registration) =>
        Assert.Empty(await Archive(registration));

    [Theory]
    [InlineData("new ArchiveTodo();")]
    [InlineData("_ = new ArchiveTodo();")]
    [InlineData("_ = new ArchiveTodo().Route;")]
    [InlineData("new ArchiveTodo().Equals(routes);")]
    [InlineData("_ = new ArchiveTodo().Equals(routes);")]
    [InlineData("_ = new ArchiveTodo()?.ToString();")]
    [InlineData("_ = new ArchiveTodo() == null;")]
    [InlineData("_ = typeof(ArchiveTodo).Name;")]
    [InlineData("_ = typeof(ArchiveTodo).ToString();")]
    [InlineData("_ = nameof(ArchiveTodo.Map);")]
    [InlineData("_ = new[] { typeof(ArchiveTodo) };")]
    [InlineData("_ = new System.Collections.Generic.List<System.Type> { typeof(ArchiveTodo) };")]
    [InlineData("_ = (typeof(ArchiveTodo), 1);")]
    [InlineData("_ = new { Type = typeof(ArchiveTodo) };")]
    [InlineData("_ = $\"{typeof(ArchiveTodo)}\";")]
    public async Task AnEndpointWhoseValueIsDroppedFails(string throwaway) =>
        Assert.Contains("Endpoint ArchiveTodo", Found.Single(await Archive(throwaway), "BDE0008").GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);

    [Fact]
    public async Task AnEndpointMappedByItsOwnMethodBuilds()
    {
        var diagnostics = await Endpoint(RouteTable("routes.MapEndpoint<GetTodo>(); ListTodos.Map(routes);"));

        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task EveryEndpointInTheRouteTableBuilds()
    {
        var diagnostics = await Endpoint(RouteTable("routes.MapEndpoint<GetTodo>().MapEndpoint<ListTodos>();"));

        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task WithNoRouteTableEveryEndpointFails()
    {
        var diagnostics = await Endpoint(routeTable: null);

        Assert.Equal(["BDE0008", "BDE0008"], Found.Ids(diagnostics));
    }

    [Fact]
    public async Task AnEndpointContractFromAnotherAssemblyIsNotThisProjectsRouteTable()
    {
        var diagnostics = await new HouseProject("Plain.Demo.Api.Tests")
            .Reference(Fakes.Xunit)
            .Reference(Fakes.TestedApi)
            .Source("FakeEndpoint.cs", """
                namespace Plain.Demo.Api.Tests;

                public sealed class FakeEndpoint : Plain.Demo.Api.Endpoints.IEndpoint { }
                """)
            .AnalyzeAsync(new RegistrationAnalyzer(), TestContext.Current.CancellationToken);

        Assert.Empty(diagnostics);
    }

    [Theory]
    [InlineData("public sealed class TodoCreatedHandler { public void Handle(string message) { } }", "TodoCreatedHandler")]
    [InlineData("public static class TodoCreatedHandler { public static void Handle(string message) { } }", "TodoCreatedHandler")]
    [InlineData("public sealed class TodoCreatedConsumer { public System.Threading.Tasks.Task ConsumeAsync(string message) => System.Threading.Tasks.Task.CompletedTask; }", "TodoCreatedConsumer")]
    [InlineData("public sealed class Audit : Wolverine.IWolverineHandler { public void Handle(string message) { } }", "Audit")]
    [InlineData("[Wolverine.Attributes.WolverineHandler] public sealed class Audit { public void Handle(string message) { } }", "Audit")]
    [InlineData("public sealed class TodoSaga : Wolverine.Saga { }", "TodoSaga")]
    public async Task AHandlerMissingFromTheRegistrationFails(string handler, string name)
    {
        var diagnostics = await Messaging(handler, "discovery.IncludeType<Registered>();");

        Assert.Contains($"Message handler {name}", Found.Single(diagnostics, "BDE0009").GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("_ = typeof(TodoCreatedHandler);")]
    [InlineData("_ = nameof(TodoCreatedHandler);")]
    public async Task AHandlerOnlyMentionedInTheRegistrationFails(string mention)
    {
        var diagnostics = await Messaging(
            "public sealed class TodoCreatedHandler { public void Handle(string message) { } }", "discovery.IncludeType<Registered>(); " + mention);

        Assert.Contains("Message handler TodoCreatedHandler", Found.Single(diagnostics, "BDE0009").GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("discovery.IncludeType<Registered>().IncludeType<TodoCreatedHandler>();")]
    [InlineData("discovery.IncludeType<Registered>().IncludeType(typeof(TodoCreatedHandler));")]
    [InlineData("foreach (var handler in new[] { typeof(Registered), typeof(TodoCreatedHandler) }) { discovery.IncludeType(handler); }")]
    [InlineData("System.Type[] handlers = [typeof(Registered), typeof(TodoCreatedHandler)]; foreach (var handler in handlers) { discovery.IncludeType(handler); }")]
    [InlineData("Include(typeof(Registered)); Include(typeof(TodoCreatedHandler)); void Include(System.Type handler) => discovery.IncludeType(handler);")]
    [InlineData("discovery.IncludeType<Registered>(); var handler = typeof(TodoCreatedHandler); discovery.IncludeType(handler);")]
    public async Task ARegisteredHandlerBuilds(string registrations)
    {
        var diagnostics = await Messaging(
            "public sealed class TodoCreatedHandler { public void Handle(string message) { } }", registrations);

        Assert.Empty(diagnostics);
    }

    [Theory]
    [InlineData("[Wolverine.Attributes.WolverineIgnore] public sealed class TodoCreatedHandler { public void Handle(string message) { } }")]
    [InlineData("public sealed class TodoCreatedHandler { public void Process(string message) { } }")]
    public async Task AClassThatIsNoHandlerNeedsNoRegistration(string handler)
    {
        var diagnostics = await Messaging(handler, "discovery.IncludeType<Registered>();");

        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task AHandlerDeclaredOnTheHouseRoutesBuilds()
    {
        var diagnostics = await Routes(Fakes.HouseMessaging, "routes.Handler<Registered>().Handler<TodoCreatedHandler>();");

        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task AHandlerMissingFromTheHouseRoutesFails()
    {
        var diagnostics = await Routes(Fakes.HouseMessaging, "routes.Handler<Registered>();");

        Assert.Contains("Message handler TodoCreatedHandler", Found.Single(diagnostics, "BDE0009").GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ALookalikeRoutesTypeRegistersNothing()
    {
        var diagnostics = await Routes(Fakes.MessagingLookalike, "routes.Handler<Registered>().Handler<TodoCreatedHandler>();");

        Assert.Contains("Message handler TodoCreatedHandler", Found.Single(diagnostics, "BDE0009").GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutWolverineHandlersAreNotChecked()
    {
        var diagnostics = await new HouseProject()
            .Source("Handlers.cs", "namespace Plain.Demo.Api;\n\npublic sealed class TodoCreatedHandler { public void Handle(string message) { } }\n")
            .AnalyzeAsync(new RegistrationAnalyzer(), TestContext.Current.CancellationToken);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task TestProjectHandlersAreNotChecked()
    {
        var diagnostics = await new HouseProject("Plain.Demo.Api.Tests")
            .Reference(Fakes.Xunit)
            .Reference(Fakes.Wolverine)
            .Source("Handlers.cs", "namespace Plain.Demo.Api.Tests;\n\npublic sealed class FailingHandler { public void Handle(string message) { } }\n")
            .AnalyzeAsync(new RegistrationAnalyzer(), TestContext.Current.CancellationToken);

        Assert.Empty(diagnostics);
    }

    private static string RouteTable(string registrations) => $$"""
        namespace Plain.Demo.Api.Endpoints;

        using Plain.Demo.Api.Features.Todos;

        public static class EndpointExtensions
        {
            public static System.Collections.Generic.List<string> MapEndpoint<TEndpoint>(this System.Collections.Generic.List<string> routes)
                where TEndpoint : IEndpoint
            {
                TEndpoint.Map(routes);
                return routes;
            }

            public static void MapEndpoints(System.Collections.Generic.List<string> routes)
            {
                {{registrations}}
            }
        }
        """;

    private static Task<System.Collections.Immutable.ImmutableArray<Microsoft.CodeAnalysis.Diagnostic>> Archive(string registration) =>
        new HouseProject()
            .Source("Endpoints/IEndpoint.cs", Contract)
            .Source("Features/Todos/ArchiveTodo.cs", """
                namespace Plain.Demo.Api.Features.Todos;

                using Plain.Demo.Api.Endpoints;

                public sealed class ArchiveTodo : IEndpoint
                {
                    public ArchiveTodo() { }

                    public ArchiveTodo(System.Collections.Generic.List<string> routes) => Map(routes);

                    public string Route => "POST /todos/{id}/archive";

                    public System.Collections.Generic.List<string>? Mapped { get; set; }

                    public static void Map(System.Collections.Generic.List<string> routes) => routes.Add("POST /todos/{id}/archive");

                    public ArchiveTodo Named(string name) => name.Length > 0 ? this : new ArchiveTodo();

                    public void Register() => Mapped?.Add(Route);
                }

                public static class EndpointRegistration
                {
                    public static void Add(this IEndpoint endpoint) => System.Console.WriteLine(endpoint);
                }

                public sealed class EndpointSet<TEndpoint>
                {
                    public static EndpointSet<TEndpoint> Shared { get; } = new();

                    public void Fill(System.Collections.Generic.List<string> routes) => routes.Add(typeof(TEndpoint).Name);
                }

                [System.AttributeUsage(System.AttributeTargets.Method)]
                public sealed class RegistersAttribute(System.Type endpoint) : System.Attribute
                {
                    public System.Type Endpoint { get; } = endpoint;
                }
                """)
            .Source("Endpoints/EndpointExtensions.cs", RouteTable(registration))
            .AnalyzeAsync(new RegistrationAnalyzer(), TestContext.Current.CancellationToken);

    private static Task<System.Collections.Immutable.ImmutableArray<Microsoft.CodeAnalysis.Diagnostic>> Endpoint(string? routeTable)
    {
        var project = new HouseProject()
            .Source("Endpoints/IEndpoint.cs", Contract)
            .Source("Features/Todos/Endpoints.cs", Endpoints);
        if (routeTable is not null)
        {
            project.Source("Endpoints/EndpointExtensions.cs", routeTable);
        }

        return project.AnalyzeAsync(new RegistrationAnalyzer(), TestContext.Current.CancellationToken);
    }

    private static Task<System.Collections.Immutable.ImmutableArray<Microsoft.CodeAnalysis.Diagnostic>> Routes(
        Microsoft.CodeAnalysis.MetadataReference messaging, string declarations) =>
        new HouseProject()
            .Reference(Fakes.Wolverine)
            .Reference(messaging)
            .Source("Features/Todos/Handlers.cs", """
                namespace Plain.Demo.Api.Features.Todos;

                public sealed class Registered { public void Handle(int message) { } }

                public sealed class TodoCreatedHandler { public void Handle(string message) { } }
                """)
            .Source("Startup.cs", $$"""
                namespace Plain.Demo.Api;

                using Plain.Demo.Api.Features.Todos;

                public static class Startup
                {
                    public static void Declare(BdeDev.Messaging.MessagingRoutes routes)
                    {
                        {{declarations}}
                    }
                }
                """)
            .AnalyzeAsync(new RegistrationAnalyzer(), TestContext.Current.CancellationToken);

    private static Task<System.Collections.Immutable.ImmutableArray<Microsoft.CodeAnalysis.Diagnostic>> Messaging(string handler, string registrations) =>
        new HouseProject()
            .Reference(Fakes.Wolverine)
            .Source("Features/Todos/Handlers.cs", $$"""
                namespace Plain.Demo.Api.Features.Todos;

                public sealed class Registered { public void Handle(int message) { } }

                {{handler}}
                """)
            .Source("Extensions/Messaging.cs", $$"""
                namespace Plain.Demo.Api.Extensions;

                using Plain.Demo.Api.Features.Todos;

                public static class Messaging
                {
                    public static void Register(Wolverine.HandlerDiscovery discovery)
                    {
                        {{registrations}}
                    }
                }
                """)
            .AnalyzeAsync(new RegistrationAnalyzer(), TestContext.Current.CancellationToken);
}
