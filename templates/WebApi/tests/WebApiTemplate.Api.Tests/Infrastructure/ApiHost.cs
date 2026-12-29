namespace WebApiTemplate.Api.Tests.Infrastructure;

[CollectionDefinition(Name)]
public sealed class ApiHost : ICollectionFixture<ApiFixture>
{
    public const string Name = "Api";
}
