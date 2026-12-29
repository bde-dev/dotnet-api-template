#if postgres
global using WebApiTemplate.Api.Data;
#endif
global using WebApiTemplate.Api.Endpoints;
#if jwt
global using WebApiTemplate.Api.Features.Caller;
#endif
global using WebApiTemplate.Api.Features.Todos;
global using WebApiTemplate.Api.Tests.Infrastructure;
#if wolverine
global using WebApiTemplate.Contracts.Todos;
#endif
#if appFixture
global using ApiFixture = WebApiTemplate.Api.Tests.Infrastructure.AppFixture;
#elif postgres
global using ApiFixture = BdeDev.Testing.Postgres.PostgresApiFixture<Program>;
#else
global using ApiFixture = BdeDev.Testing.ApiFixture<Program>;
#endif
