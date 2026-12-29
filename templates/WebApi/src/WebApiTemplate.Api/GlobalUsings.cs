#if jwt
global using WebApiTemplate.Api.Auth;
#endif
#if postgres
global using WebApiTemplate.Api.Data;
#endif
global using WebApiTemplate.Api.Endpoints;
#if jwt
global using WebApiTemplate.Api.Features.Caller;
#endif
global using WebApiTemplate.Api.Features.Todos;
#if wolverine
global using WebApiTemplate.Contracts.Todos;
#endif
