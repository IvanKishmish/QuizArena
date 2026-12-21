using MediatR;
using Microsoft.Extensions.Logging;

namespace QuizArena.Benchmarks.Variants.UsingMediatR;

/// <summary>Equivalent before/after logging pipeline used for the symmetric H1 comparison.</summary>
public sealed class MediatRLoggingBehavior<TRequest, TResponse>(
    ILogger<MediatRLoggingBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        var messageName = typeof(TRequest).Name;
        logger.LogInformation("Handling {MessageName}", messageName);
        var response = await next(cancellationToken);
        logger.LogInformation("Handled {MessageName}", messageName);
        return response;
    }
}
