using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace BdeDev.Build.Analyzers.Tests.Infrastructure;

internal static class Fakes
{
    public static MetadataReference Xunit { get; } = Assembly("xunit.v3.core", """
        namespace Xunit
        {
            public sealed class FactAttribute : System.Attribute { }
        }
        """);

    public static MetadataReference MediatR { get; } = Assembly("MediatR", """
        namespace MediatR
        {
            public interface IMediator { }
        }
        """);

    public static MetadataReference MediatRContracts { get; } = Assembly("MediatR.Contracts", """
        namespace MediatR
        {
            public interface IRequest { }
        }
        """);

    public static MetadataReference MediatRLookalike { get; } = Assembly("MediatRish", """
        namespace MediatRish
        {
            public interface ISender { }
        }
        """);

    public static MetadataReference Scrutor { get; } = Assembly("Scrutor", """
        namespace Scrutor
        {
            public interface ITypeSourceSelector { }
        }
        """);

    public static MetadataReference Wolverine { get; } = Assembly("Wolverine", """
        namespace Wolverine
        {
            public interface IWolverineHandler { }

            public abstract class Saga { }

            public sealed class HandlerDiscovery
            {
                public HandlerDiscovery IncludeType<T>() => this;

                public HandlerDiscovery IncludeType(System.Type type) => this;
            }
        }

        namespace Wolverine.Attributes
        {
            [System.AttributeUsage(System.AttributeTargets.Class)]
            public sealed class WolverineHandlerAttribute : System.Attribute { }

            [System.AttributeUsage(System.AttributeTargets.Class)]
            public sealed class WolverineIgnoreAttribute : System.Attribute { }
        }
        """);

    public static MetadataReference HouseMessaging { get; } = Assembly("BdeDev.Messaging", """
        namespace BdeDev.Messaging
        {
            public sealed class MessagingRoutes
            {
                public MessagingRoutes Handler<T>() => this;
            }
        }
        """);

    public static MetadataReference MessagingLookalike { get; } = Assembly("Messaging.Lookalike", """
        namespace BdeDev.Messaging
        {
            public sealed class MessagingRoutes
            {
                public MessagingRoutes Handler<T>() => this;
            }
        }
        """);

    public static MetadataReference Outcomes { get; } = Assembly("Outcomes", """
        namespace Outcomes
        {
            public sealed class Result<T> { }
        }
        """);

    public static MetadataReference EntityFramework { get; } = Assembly("Microsoft.EntityFrameworkCore.Relational", """
        namespace Microsoft.EntityFrameworkCore
        {
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using System.Threading;
            using System.Threading.Tasks;

            public sealed class DatabaseFacade { }

            public static class RelationalDatabaseFacadeExtensions
            {
                public static int ExecuteSqlRaw(this DatabaseFacade database, string sql, params object[] parameters) => 0;

                public static Task<int> ExecuteSqlRawAsync(this DatabaseFacade database, string sql, CancellationToken cancellationToken = default) => Task.FromResult(0);

                public static IQueryable<T> SqlQueryRaw<T>(this DatabaseFacade database, string sql, params object[] parameters) => Enumerable.Empty<T>().AsQueryable();

                public static int ExecuteSql(this DatabaseFacade database, FormattableString sql) => 0;
            }

            public static class RelationalQueryableExtensions
            {
                public static IQueryable<T> FromSqlRaw<T>(this IQueryable<T> source, string sql, params object[] parameters) => source;
            }

            public static class EntityFrameworkQueryableExtensions
            {
                public static IQueryable<T> IgnoreQueryFilters<T>(this IQueryable<T> source) => source;

                public static IQueryable<T> IgnoreQueryFilters<T>(this IQueryable<T> source, IReadOnlyCollection<string> filterKeys) => source;
            }
        }
        """);

    public static MetadataReference TestedApi { get; } = Assembly("Plain.Demo.Api", """
        namespace Plain.Demo.Api.Endpoints
        {
            public interface IEndpoint { }
        }

        namespace Plain.Demo.Api.Features.Todos
        {
            public sealed class Todo { }
        }
        """);

    private static PortableExecutableReference Assembly(string name, string source)
    {
        var compilation = CSharpCompilation.Create(
            name,
            [CSharpSyntaxTree.ParseText(source)],
            FrameworkReferences.All,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        using var image = new MemoryStream();
        var result = compilation.Emit(image);
        return result.Success
            ? MetadataReference.CreateFromImage(image.ToArray())
            : throw new InvalidOperationException(
                $"Fake assembly {name} does not compile: {string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.ToString()))}");
    }
}
