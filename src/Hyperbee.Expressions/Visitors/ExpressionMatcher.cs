using System.Linq.Expressions;
using Hyperbee.Expressions.CompilerServices;

namespace Hyperbee.Expressions.Visitors;

internal class ExpressionMatcher : DeepVisitor
{
    private readonly Dictionary<Expression, int> _countDictionary = [];
    private readonly Func<Expression, bool> _matchPredicate;
    private int _counter;

    public ExpressionMatcher( Func<Expression, bool> matchPredicate )
    {
        _matchPredicate = matchPredicate ?? throw new ArgumentNullException( nameof( matchPredicate ) );
    }

    /// <summary>
    /// Tells if the expression itself matches, whatever is in it.
    /// </summary>
    public bool IsMatch( Expression expression ) => _matchPredicate( expression );

    public int MatchCount( Expression expression )
    {
        if ( expression == null )
            throw new ArgumentNullException( nameof( expression ) );

        if ( _countDictionary.TryGetValue( expression, out var count ) )
            return count;

        _counter = 0;
        Visit( expression );

        return _counter;
    }

    public bool HasMatch( Expression expression )
    {
        return MatchCount( expression ) > 0;
    }

    public void Clear()
    {
        _countDictionary.Clear();
        _counter = 0;
    }

    protected override Expression VisitLambda<T>( Expression<T> node )
    {
        return node;
    }

    public override Expression Visit( Expression node )
    {
        if ( node == null )
            return null;

        // Nothing is in these, and asking again costs less than keeping the answer

        if ( node is ParameterExpression or ConstantExpression or DefaultExpression )
        {
            if ( _matchPredicate( node ) )
                _counter++;

            return node;
        }

        if ( _countDictionary.TryGetValue( node, out var dependencyCount ) )
        {
            _counter += dependencyCount;
            return node;
        }

        var previousCounter = _counter;
        _counter = 0;

        base.Visit( node );

        dependencyCount = _matchPredicate( node ) ? _counter + 1 : _counter;

        _counter = previousCounter + dependencyCount;
        _countDictionary[node] = dependencyCount;

        return node;
    }
}
