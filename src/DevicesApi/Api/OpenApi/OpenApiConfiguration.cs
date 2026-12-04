using System.ComponentModel.DataAnnotations;
using DevicesApi.Api.Security;
using DevicesApi.Domain;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;

namespace DevicesApi.Api.OpenApi;

/// <summary>Makes the generated OpenAPI document match the real wire contract.</summary>
internal static class OpenApiConfiguration
{
    public static IServiceCollection AddDevicesOpenApi(this IServiceCollection services) =>
        services.AddOpenApi(options =>
        {
            options.AddDocumentTransformer((document, context, _) =>
            {
                document.Info = new OpenApiInfo
                {
                    Title = "Devices API",
                    Version = "v1",
                    Description =
                        "REST API to persist and manage device resources.\n\n" +
                        "**Domain rules:** creation time is immutable; name and brand cannot be updated while a device is " +
                        "`in-use`; in-use devices cannot be deleted (both return 409).\n\n" +
                        "**Safe retries:** `POST` accepts an `Idempotency-Key` header. `PUT`, `PATCH` and `DELETE` accept " +
                        "`If-Match` with the `ETag` returned by every read/write (412 when stale).\n\n" +
                        "**Errors** are RFC 9457 problem details (`application/problem+json`) with a `traceId`.",
                };

                // Servers are relative to wherever the document is served from; never bake in a host.
                document.Servers = [];

                var apiKeys = context.ApplicationServices.GetRequiredService<IOptions<ApiKeyOptions>>().Value;
                if (apiKeys.Enabled)
                {
                    var scheme = new OpenApiSecurityScheme
                    {
                        Type = SecuritySchemeType.ApiKey,
                        In = ParameterLocation.Header,
                        Name = ApiKeyAuthenticationHandler.HeaderName,
                        Description = "API key issued to the client.",
                        Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = ApiKeyAuthenticationHandler.SchemeName },
                    };
                    document.Components ??= new OpenApiComponents();
                    document.Components.SecuritySchemes[ApiKeyAuthenticationHandler.SchemeName] = scheme;
                    document.SecurityRequirements = [new OpenApiSecurityRequirement { [scheme] = [] }];
                }

                return Task.CompletedTask;
            });

            options.AddSchemaTransformer((schema, context, _) =>
            {
                var type = Nullable.GetUnderlyingType(context.JsonTypeInfo.Type) ?? context.JsonTypeInfo.Type;
                if (type == typeof(DeviceState))
                {
                    schema.Type = "string";
                    schema.Enum = DeviceStateNames.All.Select(IOpenApiAny (n) => new OpenApiString(n)).ToList();
                }

                // [Required] request properties are nullable in C# only so that validation can produce
                // a friendly 400; on the wire they are required and must not be null.
                if (context.JsonPropertyInfo?.AttributeProvider?.IsDefined(typeof(RequiredAttribute), inherit: true) == true)
                {
                    schema.Nullable = false;
                }

                return Task.CompletedTask;
            });

            options.AddOperationTransformer((operation, context, _) =>
            {
                var state = operation.Parameters?.FirstOrDefault(p => p.Name == "state" && p.In == ParameterLocation.Query);
                if (state is not null)
                {
                    state.Schema = new OpenApiSchema
                    {
                        Type = "string",
                        Enum = DeviceStateNames.All.Select(IOpenApiAny (n) => new OpenApiString(n)).ToList(),
                    };
                }

                foreach (var parameter in operation.Parameters ?? [])
                {
                    if (parameter.In == ParameterLocation.Query && parameter.Schema is not null)
                    {
                        // Optional query parameters are simply omitted, never sent as null.
                        parameter.Schema.Default = parameter.Name switch
                        {
                            "page" => new OpenApiInteger(1),
                            "pageSize" => new OpenApiInteger(20),
                            _ => null,
                        };
                    }
                }

                return Task.CompletedTask;
            });
        });
}
