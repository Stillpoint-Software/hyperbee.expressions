using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace Hyperbee.Expressions.CompilerServices;

/// <summary>
/// A cache for the life of the process that doesn't keep a library loaded.
/// </summary>
/// <remarks>
/// A dictionary would keep each key, and so the library that the key is from. A weak table alone is no
/// better when this library is itself in a load context that can be unloaded. There, a key that is never
/// collected, such as <c>Task</c>, would keep its value, and so this library. So the weak table has only
/// the keys that can be unloaded.
/// </remarks>
internal sealed class UnloadableCache<TKey, TValue>
    where TKey : class
    where TValue : class
{
    private readonly ConcurrentDictionary<TKey, TValue> _permanent = new();
    private readonly ConditionalWeakTable<TKey, TValue> _unloadable = new();

    /// <summary>
    /// The value of a key, which is created when there is none.
    /// </summary>
    public TValue GetOrAdd( TKey key, bool canUnload, Func<TKey, TValue> create )
    {
        if ( !canUnload )
            return _permanent.GetOrAdd( key, create );

        return _unloadable.TryGetValue( key, out var value )
            ? value
            : _unloadable.GetValue( key, item => create( item ) );
    }

    public void Clear()
    {
        _permanent.Clear();
        _unloadable.Clear();
    }
}
