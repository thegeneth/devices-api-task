using System.ComponentModel.DataAnnotations;
using DevicesApi.Api.Http;
using DevicesApi.Api.Security;
using DevicesApi.Application.Contracts;
using DevicesApi.Domain;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;

namespace DevicesApi.Api.OpenApi;

/// <summary>Makes the generated OpenAPI document match the real wire contract.</summary>
internal static class OpenApiConfiguration
{
    // At least one non-whitespace character and no control characters (mirrors the validators).
    private const string TextPattern = @"^[^\u0000-\u001F\u007F-\u009F]*[^\s\u0000-\u001F\u007F-\u009F][^\u0000-\u001F\u007F-\u009F]*$";
    private const string FilterPattern = @"^[^\u0000-\u001F\u007F-\u009F]*$";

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

                    // Optional state (create, patch) may be omitted or null; both mean "not supplied".
                    var optional = context.JsonPropertyInfo is { } property
                        && Nullable.GetUnderlyingType(property.PropertyType) is not null
                        && property.AttributeProvider?.IsDefined(typeof(RequiredAttribute), inherit: true) != true;
                    if (optional)
                    {
                        schema.Nullable = true;
                        schema.Enum.Add(new OpenApiNull());
                    }
                }

                // [Required] request properties are nullable in C# only so that validation can produce
                // a friendly 400; on the wire they are required and must not be null.
                if (context.JsonPropertyInfo?.AttributeProvider?.IsDefined(typeof(RequiredAttribute), inherit: true) == true)
                {
                    schema.Nullable = false;
                }

                // Text constraints enforced by the validators, so generated clients and fuzzers know them.
                var declaring = context.JsonPropertyInfo?.DeclaringType;
                var isRequest = declaring == typeof(CreateDeviceRequest) || declaring == typeof(UpdateDeviceRequest) || declaring == typeof(PatchDeviceRequest);
                if (isRequest && context.JsonPropertyInfo!.Name is "name" or "brand")
                {
                    schema.MinLength = 1;
                    schema.MaxLength = context.JsonPropertyInfo.Name == "name" ? Device.NameMaxLength : Device.BrandMaxLength;
                    schema.Pattern = TextPattern;
                }

                // Round-tripped read-only members of a representation: accepted only if unchanged.
                if (isRequest && context.JsonPropertyInfo!.Name is "id" or "creationTime" or "updatedAt")
                {
                    schema.ReadOnly = true;
                }

                if (type == typeof(PatchDeviceRequest))
                {
                    schema.MinProperties = 1;
                }

                // Problem details carry extension members (traceId, errors, rule): the framework's schema
                // wrongly forbids additional properties.
                if (type == typeof(Microsoft.AspNetCore.Mvc.ProblemDetails) || type == typeof(HttpValidationProblemDetails))
                {
                    schema.AdditionalPropertiesAllowed = true;
                    schema.AdditionalProperties = null;
                    schema.Properties["traceId"] = new OpenApiSchema { Type = "string", Description = "Correlates the error with server logs and traces." };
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
                    if (parameter.In == ParameterLocation.Header && parameter.Name == IdempotencyKeys.HeaderName)
                    {
                        parameter.Schema = new OpenApiSchema { Type = "string", MinLength = 1, MaxLength = IdempotencyKeys.MaxLength, Pattern = "^[!-~]+$" };
                    }

                    if (parameter.In == ParameterLocation.Query && parameter.Schema is not null)
                    {
                        // Optional query parameters are simply omitted, never sent as null.
                        switch (parameter.Name)
                        {
                            case "page":
                                parameter.Schema = new OpenApiSchema { Type = "integer", Format = "int32", Minimum = 1, Maximum = DeviceQuery.MaxPage, Default = new OpenApiInteger(1) };
                                break;
                            case "pageSize":
                                parameter.Schema = new OpenApiSchema { Type = "integer", Format = "int32", Minimum = 1, Maximum = DeviceQuery.MaxPageSize, Default = new OpenApiInteger(DeviceQuery.DefaultPageSize) };
                                break;
                            case "brand" when parameter.In == ParameterLocation.Query:
                                parameter.Schema = new OpenApiSchema { Type = "string", MaxLength = Device.BrandMaxLength, Pattern = FilterPattern };
                                break;
                        }
                    }
                }

                return Task.CompletedTask;
            });
        });
}
