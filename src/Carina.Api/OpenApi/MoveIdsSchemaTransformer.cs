using Carina.Api.Requests;
using Carina.Domain.Recordings;

using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Carina.Api.OpenApi;

public sealed class MoveIdsSchemaTransformer : IOpenApiSchemaTransformer
{
    private static readonly HashSet<Type> NamingRecordings =
    [
        typeof(PlanRecordingMovesRequest),
        typeof(AskRecordingMovesRequest),
        typeof(StopRecordingMovesRequest),
        typeof(ForgetRecordingMovesRequest),
    ];

    public Task TransformAsync(
        OpenApiSchema schema,
        OpenApiSchemaTransformerContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(context);

        if (context.JsonPropertyInfo is { Name: "ids" } property && NamingRecordings.Contains(property.DeclaringType))
        {
            schema.MinItems = 1;
            schema.MaxItems = MoveWish.MostAtOnce;
        }

        return Task.CompletedTask;
    }
}
