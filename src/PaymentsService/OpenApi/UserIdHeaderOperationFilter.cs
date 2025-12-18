using Microsoft.OpenApi.Models;
using PaymentsService.Infrastructure;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace PaymentsService.OpenApi;

public sealed class UserIdHeaderOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        operation.Parameters ??= new List<OpenApiParameter>();
        operation.Parameters.Add(new OpenApiParameter
        {
            Name = UserId.HeaderName,
            In = ParameterLocation.Header,
            Required = true,
            Schema = new OpenApiSchema { Type = "string" },
            Description = "User identifier"
        });
    }
}


