using System;

namespace pengdows.crud.@internal;

internal static class DatabaseContextTypeMapExtensions
{
    private const string MissingAccessorMessage =
        "IExecutionContext does not expose an internal TypeMapRegistry.";

    internal static ITypeMapRegistry GetInternalTypeMapRegistry(this IExecutionContext context)
    {
        if (context is ITypeMapAccessor accessor)
        {
            return accessor.TypeMapRegistry;
        }

        throw new InvalidOperationException(MissingAccessorMessage);
    }

    internal static void RegisterEntity<TEntity>(this IExecutionContext context)
    {
        context.GetInternalTypeMapRegistry().Register<TEntity>();
    }
}