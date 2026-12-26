using System.Linq.Expressions;

namespace Hyperbee.Expressions.CompilerServices;

/// <summary>
/// Tells which extensions a visitor that replaces variables has to reduce.
/// </summary>
/// <remarks>
/// An extension can declare variables that only its reduced form shows, as a loop does. Visiting
/// its children would replace a variable that the extension declares again, or put a field where
/// it needs a variable. A coroutine, an await and a yield are kept, because lowering needs them.
/// </remarks>
internal static class ExtensionReducer
{
    public static bool CanReduce( Expression node ) =>
        node.CanReduce && node is not (ICoroutineBoundary or AwaitExpression or YieldExpression);
}
