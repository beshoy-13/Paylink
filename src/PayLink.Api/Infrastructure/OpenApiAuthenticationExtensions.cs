using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace PayLink.Api.Infrastructure;

public static class OpenApiAuthenticationExtensions
{
    public static OpenApiOptions AddBearerSecurity(this OpenApiOptions options)
    {
        options.AddDocumentTransformer((document, _, _) =>
        {
            var scheme = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                In = ParameterLocation.Header,
                Description = "JWT bearer token issued by POST /api/v1/auth/login."
            };

            document.Components ??= new OpenApiComponents();
            var components = document.Components;
            components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
            components.SecuritySchemes["Bearer"] = scheme;

            document.Security ??= [];
            document.Security.Add(new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference("Bearer", document)] = []
            });
            return Task.CompletedTask;
        });

        return options;
    }
}