using System.Collections;
using Hyperbee.Expressions.Tests.TestSupport;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;

namespace Hyperbee.Expressions.Tests;

[TestClass]
public class ForEachExpressionTests
{
    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void ForEachExpression_ShouldIterateOverCollection( CompilerType compiler )
    {
        // Arrange
        var list = Constant( new List<int> { 1, 2, 3, 4, 5 } );
        var element = Variable( typeof( int ), "element" );

        var seen = new List<int>();
        var addMethod = typeof( List<int> ).GetMethod( nameof( List<int>.Add ) )!;
        var body = Call( Constant( seen ), addMethod, element );

        var forEachExpr = ForEach( list, element, body );

        // Act
        var lambda = Lambda<Action>( forEachExpr );
        var compiledLambda = lambda.Compile( compiler );

        compiledLambda();

        // Assert
        Assert.AreEqual( "1, 2, 3, 4, 5", string.Join( ", ", seen ) );
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void ForEachExpression_ShouldBreakOnCondition( CompilerType compiler )
    {
        // Arrange
        var list = Constant( new List<int> { 1, 2, 3, 4, 5 } );
        var element = Variable( typeof( int ), "element" );

        var seen = new List<int>();
        var addMethod = typeof( List<int> ).GetMethod( nameof( List<int>.Add ) )!;

        var forEachExpr = ForEach( list, element, ( breakLabel, continueLabel ) =>
            IfThenElse(
                Equal( element, Constant( 3 ) ),
                Break( breakLabel ),
                Call( Constant( seen ), addMethod, element )
        ) );

        // Act
        var lambda = Lambda<Action>( forEachExpr );
        var compiledLambda = lambda.Compile( compiler );

        compiledLambda();

        // Assert
        Assert.AreEqual( "1, 2", string.Join( ", ", seen ) );
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void ForEachExpression_ShouldUseCustomBreakAndContinueLabels( CompilerType compiler )
    {
        // Arrange
        var list = Constant( new List<int> { 1, 2, 3, 4, 5 } );
        var element = Variable( typeof( int ), "element" );

        var customBreakLabel = Label( "customBreak" );
        var customContinueLabel = Label( "customContinue" );

        var breakCondition = Equal( element, Constant( 4 ) );
        var continueCondition = Equal( element, Constant( 2 ) );

        var seen = new List<int>();
        var addMethod = typeof( List<int> ).GetMethod( nameof( List<int>.Add ) )!;

        var body = Block(
            IfThen( continueCondition, Continue( customContinueLabel ) ),
            IfThenElse(
                breakCondition,
                Break( customBreakLabel ),
                Call( Constant( seen ), addMethod, element )
            )
        );

        var forEachExpr = ForEach( list, element, body, customBreakLabel, customContinueLabel );

        // Act
        var lambda = Lambda<Action>( forEachExpr );
        var compiledLambda = lambda.Compile( compiler );

        compiledLambda();

        // Assert
        Assert.AreEqual( "1, 3", string.Join( ", ", seen ) );
    }

    [TestMethod]
    [DataRow( CompleterType.Immediate, CompilerType.Fast )]
    [DataRow( CompleterType.Immediate, CompilerType.System )]
    [DataRow( CompleterType.Immediate, CompilerType.Hyperbee )]
    [DataRow( CompleterType.Immediate, CompilerType.Interpret )]
    [DataRow( CompleterType.Deferred, CompilerType.Fast )]
    [DataRow( CompleterType.Deferred, CompilerType.System )]
    [DataRow( CompleterType.Deferred, CompilerType.Hyperbee )]
    [DataRow( CompleterType.Deferred, CompilerType.Interpret )]
    public async Task ForEachExpression_ShouldIterateOverCollection_WithAwaits( CompleterType completer, CompilerType compiler )
    {
        // Arrange
        var list = Constant( new List<int> { 1, 2, 3, 4, 5 } );
        var element = Variable( typeof( int ), "element" );
        var result = Variable( typeof( int ), "result" );

        var body = Block(
                        Assign( result,
                            Add( result, Await( AsyncHelper.Completer(
                                Constant( completer ),
                                Constant( 1 )
                            )
                        ) ) )
                    );

        var forEachExpr = BlockAsync(
            [result],
            Block(
                Assign( result, Constant( 2 ) ),
                ForEach( list, element, body )
            ),
            result
        );

        // Act
        var lambda = Lambda<Func<Task<int>>>( forEachExpr );
        var compiledLambda = lambda.Compile( compiler );

        var total = await compiledLambda();

        // Assert:
        Assert.AreEqual( 7, total );
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void ForEachExpression_ShouldIterateOverCollection_WithYields( CompilerType compiler )
    {
        // Arrange
        var list = Constant( new List<int> { 1, 2, 3, 4, 5 } );
        var element = Variable( typeof( int ), "element" );

        var forEachExpr = BlockEnumerable(
            ForEach( list, element, YieldReturn( element ) )
        );

        // Act
        var lambda = Lambda<Func<IEnumerable<int>>>( forEachExpr );
        var compiledLambda = lambda.Compile( compiler );

        var results = compiledLambda().ToArray();

        // Assert:
        Assert.HasCount( 5, results );
        Assert.AreEqual( 1, results[0] );
        Assert.AreEqual( 2, results[1] );
        Assert.AreEqual( 3, results[2] );
        Assert.AreEqual( 4, results[3] );
        Assert.AreEqual( 5, results[4] );
    }

    // Cleanup

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void ForEachExpression_ShouldDispose_WhenTheLoopEnds( CompilerType compiler )
    {
        var source = new Source();
        var (element, sum) = (Variable( typeof( int ), "element" ), Variable( typeof( int ), "sum" ));

        var result = Lambda<Func<int>>( Block(
            [sum],
            ForEach( Constant( source ), element, AddAssign( sum, element ) ),
            sum
        ) ).Compile( compiler )();

        Assert.AreEqual( 6, result );
        source.AssertDisposedOnce();
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void ForEachExpression_ShouldDispose_OnBreak( CompilerType compiler )
    {
        var source = new Source();
        var (element, sum) = (Variable( typeof( int ), "element" ), Variable( typeof( int ), "sum" ));

        var result = Lambda<Func<int>>( Block(
            [sum],
            ForEach( Constant( source ), element, ( breakLabel, _ ) => Block(
                IfThen( Equal( element, Constant( 2 ) ), Break( breakLabel ) ),
                AddAssign( sum, element )
            ) ),
            Call( Constant( source ), nameof( Source.AssertDisposedOnce ), null ), // before the code after the loop
            sum
        ) ).Compile( compiler )();

        Assert.AreEqual( 1, result );
        source.AssertDisposedOnce();
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void ForEachExpression_ShouldNotSkipItems_OnContinue( CompilerType compiler )
    {
        var source = new Source();
        var (element, sum) = (Variable( typeof( int ), "element" ), Variable( typeof( int ), "sum" ));

        var result = Lambda<Func<int>>( Block(
            [sum],
            ForEach( Constant( source ), element, ( _, continueLabel ) => Block(
                IfThen( Equal( element, Constant( 2 ) ), Continue( continueLabel ) ),
                AddAssign( sum, element )
            ) ),
            sum
        ) ).Compile( compiler )();

        Assert.AreEqual( 4, result );
        source.AssertDisposedOnce();
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void ForEachExpression_ShouldDispose_OnReturn( CompilerType compiler )
    {
        var source = new Source();
        var element = Variable( typeof( int ), "element" );
        var returnLabel = Label( typeof( int ), "return" );

        var result = Lambda<Func<int>>( Block(
            ForEach( Constant( source ), element, IfThen( Equal( element, Constant( 2 ) ), Return( returnLabel, element ) ) ),
            Label( returnLabel, Constant( 0 ) )
        ) ).Compile( compiler )();

        Assert.AreEqual( 2, result );
        source.AssertDisposedOnce();
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void ForEachExpression_ShouldDispose_OnException( CompilerType compiler )
    {
        var source = new Source();
        var element = Variable( typeof( int ), "element" );

        var run = Lambda<Action>(
            ForEach( Constant( source ), element, Throw( Constant( new InvalidOperationException( "body" ) ) ) )
        ).Compile( compiler );

        var ex = Assert.ThrowsExactly<InvalidOperationException>( run );

        Assert.AreEqual( "body", ex.Message );
        source.AssertDisposedOnce();
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void ForEachExpression_ShouldDisposeEachEnumerator_WhenNested( CompilerType compiler )
    {
        var (outer, inner) = (new Source(), new Source());
        var (x, y, sum) = (Variable( typeof( int ), "x" ), Variable( typeof( int ), "y" ), Variable( typeof( int ), "sum" ));

        var result = Lambda<Func<int>>( Block(
            [sum],
            ForEach( Constant( outer ), x, ForEach( Constant( inner ), y, ( breakLabel, _ ) => Block(
                AddAssign( sum, y ),
                Break( breakLabel )
            ) ) ),
            sum
        ) ).Compile( compiler )();

        Assert.AreEqual( 3, result );
        Assert.AreEqual( 3, inner.Opened );
        Assert.AreEqual( 3, inner.Disposed );
        outer.AssertDisposedOnce();
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void ForEachExpression_ShouldAcceptAnEnumerator_ThatIsNotDisposable( CompilerType compiler )
    {
        var (element, sum) = (Variable( typeof( int ), "element" ), Variable( typeof( int ), "sum" ));

        // An array's IEnumerator is not IDisposable.
        var result = Lambda<Func<int>>( Block(
            [sum],
            ForEach( Constant( new[] { 1, 2, 3 } ), element, AddAssign( sum, element ) ),
            sum
        ) ).Compile( compiler )();

        Assert.AreEqual( 6, result );
    }

    [TestMethod]
    [DataRow( CompleterType.Immediate, CompilerType.Fast )]
    [DataRow( CompleterType.Immediate, CompilerType.System )]
    [DataRow( CompleterType.Immediate, CompilerType.Hyperbee )]
    [DataRow( CompleterType.Immediate, CompilerType.Interpret )]
    [DataRow( CompleterType.Deferred, CompilerType.Fast )]
    [DataRow( CompleterType.Deferred, CompilerType.System )]
    [DataRow( CompleterType.Deferred, CompilerType.Hyperbee )]
    [DataRow( CompleterType.Deferred, CompilerType.Interpret )]
    public async Task ForEachExpression_ShouldDispose_WhenTheLoopEnds_WithAwaits( CompleterType completer, CompilerType compiler )
    {
        var source = new Source();
        var (element, sum) = (Variable( typeof( int ), "element" ), Variable( typeof( int ), "sum" ));

        var result = await Lambda<Func<Task<int>>>( BlockAsync(
            [sum],
            ForEach( Constant( source ), element, Assign( sum, Add( sum, Await( AsyncHelper.Completer( Constant( completer ), element ) ) ) ) ),
            sum
        ) ).Compile( compiler )();

        Assert.AreEqual( 6, result );
        source.AssertDisposedOnce();
    }

    [TestMethod]
    [DataRow( CompleterType.Immediate, CompilerType.Fast )]
    [DataRow( CompleterType.Immediate, CompilerType.System )]
    [DataRow( CompleterType.Immediate, CompilerType.Hyperbee )]
    [DataRow( CompleterType.Immediate, CompilerType.Interpret )]
    [DataRow( CompleterType.Deferred, CompilerType.Fast )]
    [DataRow( CompleterType.Deferred, CompilerType.System )]
    [DataRow( CompleterType.Deferred, CompilerType.Hyperbee )]
    [DataRow( CompleterType.Deferred, CompilerType.Interpret )]
    public async Task ForEachExpression_ShouldDispose_OnBreak_WithAwaits( CompleterType completer, CompilerType compiler )
    {
        var source = new Source();
        var (element, sum) = (Variable( typeof( int ), "element" ), Variable( typeof( int ), "sum" ));

        var result = await Lambda<Func<Task<int>>>( BlockAsync(
            [sum],
            ForEach( Constant( source ), element, ( breakLabel, _ ) => Block(
                Assign( sum, Add( sum, Await( AsyncHelper.Completer( Constant( completer ), element ) ) ) ),
                IfThen( Equal( element, Constant( 2 ) ), Break( breakLabel ) )
            ) ),
            Call( Constant( source ), nameof( Source.AssertDisposedOnce ), null ), // before the code after the loop
            sum
        ) ).Compile( compiler )();

        Assert.AreEqual( 3, result );
        source.AssertDisposedOnce();
    }

    [TestMethod]
    [DataRow( CompleterType.Immediate, CompilerType.Fast )]
    [DataRow( CompleterType.Immediate, CompilerType.System )]
    [DataRow( CompleterType.Immediate, CompilerType.Hyperbee )]
    [DataRow( CompleterType.Immediate, CompilerType.Interpret )]
    [DataRow( CompleterType.Deferred, CompilerType.Fast )]
    [DataRow( CompleterType.Deferred, CompilerType.System )]
    [DataRow( CompleterType.Deferred, CompilerType.Hyperbee )]
    [DataRow( CompleterType.Deferred, CompilerType.Interpret )]
    public async Task ForEachExpression_ShouldDispose_OnGoto_WithAwaits( CompleterType completer, CompilerType compiler )
    {
        var source = new Source();
        var (element, sum) = (Variable( typeof( int ), "element" ), Variable( typeof( int ), "sum" ));
        var doneLabel = Label( "done" );

        var result = await Lambda<Func<Task<int>>>( BlockAsync(
            [sum],
            ForEach( Constant( source ), element, Block(
                Assign( sum, Add( sum, Await( AsyncHelper.Completer( Constant( completer ), element ) ) ) ),
                IfThen( Equal( element, Constant( 2 ) ), Goto( doneLabel ) )
            ) ),
            AddAssign( sum, Constant( 100 ) ), // skipped by the jump
            Label( doneLabel ),
            sum
        ) ).Compile( compiler )();

        Assert.AreEqual( 3, result );
        source.AssertDisposedOnce();
    }

    [TestMethod]
    [DataRow( CompleterType.Immediate, CompilerType.Fast )]
    [DataRow( CompleterType.Immediate, CompilerType.System )]
    [DataRow( CompleterType.Immediate, CompilerType.Hyperbee )]
    [DataRow( CompleterType.Immediate, CompilerType.Interpret )]
    [DataRow( CompleterType.Deferred, CompilerType.Fast )]
    [DataRow( CompleterType.Deferred, CompilerType.System )]
    [DataRow( CompleterType.Deferred, CompilerType.Hyperbee )]
    [DataRow( CompleterType.Deferred, CompilerType.Interpret )]
    public async Task ForEachExpression_ShouldDispose_OnException_WithAwaits( CompleterType completer, CompilerType compiler )
    {
        var source = new Source();
        var element = Variable( typeof( int ), "element" );

        var run = Lambda<Func<Task>>( BlockAsync(
            ForEach( Constant( source ), element, Block(
                Await( AsyncHelper.Completer( Constant( completer ), element ) ),
                Throw( Constant( new InvalidOperationException( "body" ) ) )
            ) )
        ) ).Compile( compiler );

        var ex = await Assert.ThrowsExactlyAsync<InvalidOperationException>( run );

        Assert.AreEqual( "body", ex.Message );
        source.AssertDisposedOnce();
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void ForEachExpression_ShouldDispose_WhenTheLoopEnds_WithYields( CompilerType compiler )
    {
        var source = new Source();
        var element = Variable( typeof( int ), "element" );

        var items = Lambda<Func<IEnumerable<int>>>( BlockEnumerable(
            ForEach( Constant( source ), element, YieldReturn( element ) )
        ) ).Compile( compiler )();

        Assert.AreEqual( "1,2,3", string.Join( ",", items ) );
        source.AssertDisposedOnce();
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void ForEachExpression_ShouldDispose_OnBreak_WithYields( CompilerType compiler )
    {
        var source = new Source();
        var element = Variable( typeof( int ), "element" );

        var items = Lambda<Func<IEnumerable<int>>>( BlockEnumerable(
            ForEach( Constant( source ), element, ( breakLabel, _ ) => Block(
                YieldReturn( element ),
                IfThen( Equal( element, Constant( 2 ) ), Break( breakLabel ) )
            ) ),
            YieldReturn( Constant( 9 ) )
        ) ).Compile( compiler )();

        Assert.AreEqual( "1,2,9", string.Join( ",", items ) );
        source.AssertDisposedOnce();
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void ForEachExpression_ShouldDispose_WhenTheCallerStopsEarly_WithYields( CompilerType compiler )
    {
        var source = new Source();
        var element = Variable( typeof( int ), "element" );

        var items = Lambda<Func<IEnumerable<int>>>( BlockEnumerable(
            ForEach( Constant( source ), element, YieldReturn( element ) )
        ) ).Compile( compiler )();

        Assert.AreEqual( 1, items.First() );
        source.AssertDisposedOnce();
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void ForEachExpression_ShouldConvert_AnArrayThatDotNetTakesForOneOfTheElementType( CompilerType compiler )
    {
        // .NET says that a uint[] is an IEnumerable<int>, but its items don't unbox to an int

        var sum = Variable( typeof( int ), "sum" );
        var item = Variable( typeof( int ), "item" );

        var lambda = Lambda<Func<int>>( Block( [sum],
            ForEach( Constant( new uint[] { 1, 2, 3 } ), item, AddAssign( sum, item ) ),
            sum ) );

        Assert.AreEqual( 6, lambda.Compile( compiler )() );
    }

    [TestMethod]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void ForEachExpression_ShouldRunAFilteredCatch_WhenACallInItsBodyThrows( CompilerType compiler )
    {
        // The interpreter skips the filter when its stack is full, and what the call left on it takes room.
        // The stack is as large as the deepest expression needs, so a smaller loop can bring this back.

        foreach ( var source in new object[] { new[] { "1", "x", "3" }, new List<string> { "1", "x", "3" } } )
        {
            var sum = Variable( typeof( int ), "sum" );
            var text = Variable( typeof( string ), "text" );

            var parse = AddAssign( sum, Call( typeof( int ).GetMethod( "Parse", [typeof( string )] )!, text ) );
            var handler = Catch( typeof( FormatException ), AddAssign( sum, Constant( 100 ) ), GreaterThan( sum, Constant( 0 ) ) );

            var lambda = Lambda<Func<int>>( Block( [sum], ForEach( Constant( source ), text, TryCatch( parse, handler ) ), sum ) );

            Assert.AreEqual( 104, lambda.Compile( compiler )() );
        }
    }

    [TestMethod]
    [DynamicData( nameof( ArraysOfAnotherType ) )]
    public void ForEachExpression_ShouldReadAnArrayAsTheTypeItIsSeenAs( string name, CompilerType compiler )
    {
        // An int[] can be cast to a uint[], but its items box as int, and that doesn't unbox to a uint

        if ( compiler == CompilerType.Fast && name.EndsWith( "uint[], to long" ) )
            Assert.Inconclusive( "Suppressed: FEC 6.0.0 converts a uint to a long as if it had a sign." );

        var toInt64 = typeof( Convert ).GetMethod( nameof( System.Convert.ToInt64 ), [typeof( object )] )!;

        var (source, seenAs, elementType, expected) = ArrayCases[name];

        var sum = Variable( typeof( long ), "sum" );
        var item = Variable( elementType, "item" );

        var lambda = Lambda<Func<long>>( Block( [sum],
            ForEach( Constant( source, seenAs ), item, AddAssign( sum, Call( toInt64, Convert( item, typeof( object ) ) ) ) ),
            sum ) );

        Assert.AreEqual( expected, lambda.Compile( compiler )() );
    }

    private static readonly Dictionary<string, (object Source, Type SeenAs, Type ElementType, long Expected)> ArrayCases = new()
    {
        ["int[] as uint[]"] = (new[] { 1, -1 }, typeof( uint[] ), typeof( uint ), 1L + uint.MaxValue),
        ["int[] as uint[], to int"] = (new[] { 1, -1 }, typeof( uint[] ), typeof( int ), 0),
        ["int[] as uint[], to long"] = (new[] { 1, -1 }, typeof( uint[] ), typeof( long ), 1L + uint.MaxValue),
        ["int[] as IEnumerable<uint>"] = (new[] { 1, -1 }, typeof( IEnumerable<uint> ), typeof( uint ), 1L + uint.MaxValue),
        ["int[] as IList<uint>"] = (new[] { 1, -1 }, typeof( IList<uint> ), typeof( uint ), 1L + uint.MaxValue),
        ["byte[] as sbyte[]"] = (new byte[] { 1, 255 }, typeof( sbyte[] ), typeof( sbyte ), 0),
        ["DayOfWeek[] as int[]"] = (new[] { DayOfWeek.Monday, DayOfWeek.Friday }, typeof( int[] ), typeof( int ), 6),
        ["DayOfWeek[] as uint[]"] = (new[] { DayOfWeek.Monday, DayOfWeek.Friday }, typeof( uint[] ), typeof( uint ), 6),
        ["int[] as DayOfWeek[]"] = (new[] { 1, 5 }, typeof( DayOfWeek[] ), typeof( DayOfWeek ), 6),
        ["int[,] as uint[,]"] = (new[,] { { 1, -1 } }, typeof( uint[,] ), typeof( uint ), 1L + uint.MaxValue),
        ["uint[,]"] = (new uint[,] { { 1, uint.MaxValue } }, typeof( uint[,] ), typeof( uint ), 1L + uint.MaxValue),
        ["int[,] to long"] = (new[,] { { 1, -1 } }, typeof( int[,] ), typeof( long ), 0)
    };

    public static IEnumerable<object[]> ArraysOfAnotherType =>
        from name in ArrayCases.Keys
        from compiler in Enum.GetValues<CompilerType>()
        select new object[] { name, compiler };

    private sealed class Source : IEnumerable<int>
    {
        public int Opened { get; private set; }
        public int Disposed { get; private set; }

        public void AssertDisposedOnce()
        {
            Assert.AreEqual( 1, Opened );
            Assert.AreEqual( 1, Disposed );
        }

        public IEnumerator<int> GetEnumerator()
        {
            Opened++;

            try
            {
                yield return 1;
                yield return 2;
                yield return 3;
            }
            finally
            {
                Disposed++;
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
