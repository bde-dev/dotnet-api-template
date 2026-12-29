using FluentValidation;

namespace WebApiTemplate.Api.Tests.Architecture;

public sealed class RequestRecordsHaveValidators
{
    [Fact]
    public void EveryEndpointRequestHasANestedValidator()
    {
        var endpoints = typeof(IEndpoint).Assembly.GetTypes()
            .Where(t => t.IsClass && t.GetInterfaces().Contains(typeof(IEndpoint)));

        var missing = new List<string>();
        foreach (var endpoint in endpoints)
        {
            var request = endpoint.GetNestedType("Request");
            if (request is null)
            {
                continue;
            }

            var validatorBase = typeof(AbstractValidator<>).MakeGenericType(request);
            var hasValidator = endpoint.GetNestedTypes().Any(n => n.IsSubclassOf(validatorBase));
            if (!hasValidator)
            {
                missing.Add(endpoint.Name);
            }
        }

        Assert.Empty(missing);
    }
}
