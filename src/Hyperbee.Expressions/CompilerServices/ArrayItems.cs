using System.ComponentModel;

namespace Hyperbee.Expressions.CompilerServices;

/// <summary>
/// Reads the items of an array as the type that the array is seen as.
/// </summary>
/// <remarks>
/// Public because emitted code calls it. Not intended for use from source.
/// </remarks>
[EditorBrowsable( EditorBrowsableState.Never )]
public static class ArrayItems
{
    /// <summary>
    /// Enumerates an array of any rank. An <c>int[,]</c> can be seen as a <c>uint[,]</c>, but its items
    /// box as <c>int</c>, which doesn't unbox to a <c>uint</c>.
    /// </summary>
    public static IEnumerator<T> GetEnumerator<T>( Array array )
    {
        var items = array.GetEnumerator(); // here, so that a null array throws before the loop starts

        return Enumerate();

        IEnumerator<T> Enumerate()
        {
            T[] converted = null;
            Array source = null;

            while ( items.MoveNext() )
            {
                if ( items.Current is T item )
                {
                    yield return item;
                    continue;
                }

                // The same cast that .NET allowed for the array itself, on an array of one item

                source ??= Array.CreateInstance( array.GetType().GetElementType()!, 1 );
                converted ??= (T[]) source;

                source.SetValue( items.Current, 0 );
                yield return converted[0];
            }
        }
    }
}
