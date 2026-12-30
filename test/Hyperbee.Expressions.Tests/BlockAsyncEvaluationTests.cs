using System.Collections;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using Hyperbee.Expressions.Tests.TestSupport;
using static System.Linq.Expressions.Expression;

namespace Hyperbee.Expressions.Tests;

/// <summary>
/// An await must not change what a tree means. Each case builds the same tree twice: once with
/// awaits in an async block, and once with plain calls in a lambda that the System compiler
/// compiles. An enumerable block that yields in place of the awaits is checked too. All have to give the same value or exception, and run the same steps in order.
/// </summary>
[TestClass]
public class BlockAsyncEvaluationTests
{
    private static readonly Dictionary<string, Func<EvaluationTrace, Expression>> Cases = new()
    {
        // The value of a nested block

        ["Block_EndsInCalculation"] = t => Block( t.Run( "a", 1 ), Add( Constant( 1 ), t.Await( "b", 5 ) ) ),
        ["Block_OnlyCalculation"] = t => Block( Add( Constant( 1 ), t.Await( "b", 5 ) ) ),
        ["Block_AwaitsBeforeCalculation"] = t => Block( t.Await( "a", 1 ), Add( Constant( 1 ), t.Await( "b", 5 ) ) ),
        ["Block_AwaitsTwiceInCalculation"] = t => Block( t.Run( "a", 1 ), Subtract( t.Await( "b", 5 ), t.Await( "c", 3 ) ) ),
        ["Block_EndsInConversion"] = t => Block( typeof( object ), t.Run( "a", 1 ), Convert( t.Await( "b", 5 ), typeof( object ) ) ),
        ["Block_EndsInWiderType"] = t => Block( typeof( object ), t.Run( "a", 1 ), t.Await( "b", "text" ) ),
        ["Block_EndsInAssignment"] = t => t.WithVariable( x => Block( Assign( x, Constant( 2 ) ), AddAssign( x, t.Await( "b", 5 ) ) ) ),
        ["Block_EndsWithoutAwait"] = t => Block( t.Await( "a", 1 ), t.Run( "b", 2 ) ),
        ["Block_EndsInNestedBlock"] = t => Block( t.Run( "a", 1 ), Block( t.Run( "b", 2 ), Negate( t.Await( "c", 3 ) ) ) ),
        ["Block_WithVoidType"] = t => t.WithVariable( x => Block( Block( typeof( void ), t.Run( "a", 1 ), Assign( x, Add( Constant( 1 ), t.Await( "b", 5 ) ) ) ), x ) ),
        ["If_EndsInCalculation"] = t => Condition( t.Run( "a", true ), Block( t.Run( "b", 1 ), Add( Constant( 1 ), t.Await( "c", 5 ) ) ), Constant( 0 ) ),
        ["Else_EndsInCalculation"] = t => Condition( t.Run( "a", false ), Constant( 0 ), Block( t.Run( "b", 1 ), Add( Constant( 1 ), t.Await( "c", 5 ) ) ) ),
        ["Switch_EndsInCalculation"] = t => Switch( t.Run( "a", 1 ), Constant( 0 ), SwitchCase( Block( t.Run( "b", 1 ), Add( Constant( 1 ), t.Await( "c", 5 ) ) ), Constant( 1 ) ) ),
        ["SwitchDefault_EndsInCalculation"] = t => Switch( t.Run( "a", 2 ), Block( t.Run( "b", 1 ), Add( Constant( 1 ), t.Await( "c", 5 ) ) ), SwitchCase( Constant( 0 ), Constant( 1 ) ) ),
        ["Try_EndsInCalculation"] = t => TryCatch( Block( t.Run( "a", 1 ), Add( Constant( 1 ), t.Await( "b", 5 ) ) ), Catch( typeof( Exception ), Constant( 0 ) ) ),
        ["TryFinally_EndsInCalculation"] = t => TryFinally( Block( t.Run( "a", 1 ), Add( Constant( 1 ), t.Await( "b", 5 ) ) ), Block( t.Run( "c", 1 ), Add( Constant( 1 ), t.Await( "d", 5 ) ) ) ),
        ["Catch_EndsInCalculation"] = t => TryCatch( t.Fail(), Catch( typeof( Exception ), Block( t.Run( "a", 1 ), Add( Constant( 1 ), t.Await( "b", 5 ) ) ) ) ),
        ["Loop_BreaksWithCalculation"] = t =>
        {
            var done = Label( typeof( int ) );
            return Loop( Block( t.Run( "a", 1 ), Break( done, Add( t.Run( "b", 1 ), t.Await( "c", 5 ) ) ) ), done );
        },

        // A variable before an await is saved only when something can assign it in between

        ["Variable_NothingAssigns"] = t => t.WithVariable( x => Block( Assign( x, Constant( 2 ) ), Add( x, t.Await( "a", 5 ) ) ) ),
        ["Variable_OperandAssigns"] = t => t.WithVariable( x => Block( Assign( x, Constant( 2 ) ), Add( x, Add( Assign( x, Constant( 7 ) ), t.Await( "a", 5 ) ) ) ) ),
        ["Variable_AssignedAfterTheAwait"] = t => t.WithVariable( x => Block( Assign( x, Constant( 2 ) ), Add( x, Block( t.Await( "a", 5 ), Assign( x, Constant( 7 ) ) ) ) ) ),
        ["Variable_AssignedInAConditionalAwait"] = t => t.WithVariable( x => Block( Assign( x, Constant( 2 ) ), Add( x, Condition( t.Await( "a", true ), Assign( x, Constant( 7 ) ), Constant( 1 ) ) ) ) ),
        ["Variable_AssignedByTheLastOperand"] = t => t.WithVariable( x => Block( Assign( x, Constant( 2 ) ), t.Join( x, t.Await( "a", 5 ), Assign( x, Constant( 7 ) ) ) ) ),
        ["Variable_Incremented"] = t => t.WithVariable( x => Block( Assign( x, Constant( 2 ) ), t.Join( x, PreIncrementAssign( x ), t.Await( "a", 5 ) ) ) ),
        ["Variable_PassedByReference"] = t => t.WithVariable( x => Block( Assign( x, Constant( 2 ) ), t.Join( x, Call( typeof( Interlocked ), "Increment", null, x ), t.Await( "a", 5 ) ) ) ),
        ["Variable_AfterALongOperand"] = t => t.WithVariable( x => Block( Assign( x, Constant( 2 ) ), Add( x, Add( Enumerable.Range( 0, 80 ).Aggregate( (Expression) Assign( x, Constant( 7 ) ), ( sum, n ) => Add( sum, Constant( n ) ) ), t.Await( "a", 5 ) ) ) ) ),
        ["Variable_AssignedByALambda"] = t => t.WithVariable( x =>
        {
            var assign = Variable( typeof( Func<int> ), "assign" );
            return Block( [assign], Assign( x, Constant( 2 ) ), Assign( assign, Lambda<Func<int>>( Assign( x, Constant( 7 ) ) ) ), Add( x, Add( Invoke( assign ), t.Await( "a", 5 ) ) ) );
        } ),

        // Operators that may skip their right side

        ["And_SkipsRight"] = t => AndAlso( t.Run( "a", false ), t.Await( "b", true ) ),
        ["And_RunsRight"] = t => AndAlso( t.Run( "a", true ), t.Await( "b", true ) ),
        ["And_AwaitsLeft"] = t => AndAlso( t.Await( "a", false ), t.Run( "b", true ) ),
        ["And_AwaitsBoth"] = t => AndAlso( t.Await( "a", false ), t.Await( "b", true ) ),
        ["And_AwaitsInComparison"] = t => AndAlso( t.Run( "a", false ), GreaterThan( t.Await( "b", 2 ), Constant( 1 ) ) ),
        ["Or_SkipsRight"] = t => OrElse( t.Run( "a", true ), t.Await( "b", false ) ),
        ["Or_RunsRight"] = t => OrElse( t.Run( "a", false ), t.Await( "b", true ) ),
        ["AndOr_Nested"] = t => OrElse( AndAlso( t.Run( "a", false ), t.Await( "b", true ) ), AndAlso( t.Await( "c", true ), Not( t.Await( "d", true ) ) ) ),
        ["And_SkipsNestedBlock"] = t => AndAlso( t.Run( "a", false ), Block( t.Run( "b", 1 ), t.Await( "c", true ) ) ),
        ["And_AsOperand"] = t => t.Join( t.Run( "a", 1 ), AndAlso( t.Run( "b", false ), t.Await( "c", true ) ), t.Run( "d", 2 ) ),
        ["And_AsCondition"] = t => Condition( AndAlso( t.Run( "a", false ), t.Await( "b", true ) ), t.Await( "c", 1 ), t.Run( "d", 2 ) ),
        ["And_AsLoopCondition"] = t => t.WithVariable( x =>
        {
            var done = Label();
            return Block(
                Loop( IfThenElse( AndAlso( LessThan( x, Constant( 3 ) ), t.Await( "a", true ) ), PreIncrementAssign( x ), Break( done ) ), done ),
                x );
        } ),
        ["And_GuardsNullTask"] = t => Block( t.Await( "a", 1 ), t.NullTask( task => AndAlso( NotEqual( task, Constant( null ) ), GreaterThan( t.AwaitTask( task ), Constant( 1 ) ) ) ) ),
        ["And_CustomType_SkipsRight"] = t => AndAlso( t.Run( "a", new EvaluationFlag( false ) ), t.Await( "b", new EvaluationFlag( true ) ) ),
        ["And_CustomType_RunsRight"] = t => AndAlso( t.Run( "a", new EvaluationFlag( true ) ), t.Await( "b", new EvaluationFlag( true ) ) ),
        ["Or_CustomType_SkipsRight"] = t => OrElse( t.Run( "a", new EvaluationFlag( true ) ), t.Await( "b", new EvaluationFlag( false ) ) ),
        ["Or_CustomType_RunsRight"] = t => OrElse( t.Run( "a", new EvaluationFlag( false ) ), t.Await( "b", new EvaluationFlag( true ) ) ),
        ["And_Nullable"] = t => Nullables<bool>( t, true, false, AndAlso ),
        ["And_CustomType_Nullable"] = t => Nullables<EvaluationFlag>( t, new EvaluationFlag( true ), new EvaluationFlag( false ), AndAlso ),
        ["Or_Nullable"] = t => Nullables<bool>( t, true, false, OrElse ),
        ["Or_CustomType_Nullable"] = t => Nullables<EvaluationFlag>( t, new EvaluationFlag( true ), new EvaluationFlag( false ), OrElse ),
        ["Coalesce_SkipsRight"] = t => Coalesce( t.Run( "a", "x" ), t.Await( "b", "y" ) ),
        ["Coalesce_RunsRight"] = t => Coalesce( t.Run<string>( "a", null ), t.Await( "b", "y" ) ),
        ["Coalesce_AwaitsLeft"] = t => Coalesce( t.Await<string>( "a", null ), t.Run( "b", "y" ) ),
        ["Coalesce_CustomInequality"] = t => Coalesce( t.Run( "a", new EvaluationText( "x" ) ), t.Await( "b", new EvaluationText( "y" ) ) ),
        ["Coalesce_NullableStruct_SkipsRight"] = t => Coalesce( t.Run<EvaluationCounter?>( "a", new EvaluationCounter { Total = 1 } ), t.Await( "b", new EvaluationCounter { Total = 2 } ) ),
        ["Coalesce_NullableStruct_RunsRight"] = t => Coalesce( t.Run<EvaluationCounter?>( "a", null ), t.Await( "b", new EvaluationCounter { Total = 2 } ) ),
        ["Coalesce_WidensRight"] = t => Coalesce( t.Run<object>( "a", null ), t.Await( "b", "y" ) ),
        ["Coalesce_Nullable_SkipsRight"] = t => Coalesce( t.Run<int?>( "a", 1 ), t.Await( "b", 2 ) ),
        ["Coalesce_Nullable_RunsRight"] = t => Coalesce( t.Run<int?>( "a", null ), t.Await( "b", 2 ) ),
        ["Coalesce_NullableResult"] = t => Coalesce( t.Run<int?>( "a", 1 ), t.Await<int?>( "b", 2 ) ),
        ["Coalesce_Widens"] = t => Coalesce( t.Run<int?>( "a", 1 ), t.Await( "b", 2L ) ),
        ["Coalesce_Conversion"] = t =>
        {
            var value = Parameter( typeof( string ) );
            return Coalesce( t.Run( "a", "xyz" ), t.Await( "b", 2 ), Lambda( Property( value, "Length" ), value ) );
        },
        ["Coalesce_NullableConversion"] = t =>
        {
            var value = Parameter( typeof( int ) );
            return Coalesce( t.Run<int?>( "a", 1 ), t.Await( "b", 2 ), Lambda( Add( value, Constant( 5 ) ), value ) );
        },

        // The order of operands

        ["Binary_Order"] = t => Subtract( t.Run( "a", 1 ), t.Await( "b", 2 ) ),
        ["Binary_ReadsVariableFirst"] = t => t.WithVariable( x => Block( Assign( x, Constant( 1 ) ), Add( x, t.AwaitOf( "b", Assign( x, Constant( 5 ) ) ) ) ) ),
        ["Binary_AwaitsBoth_ReadsVariableFirst"] = t => t.WithVariable( x => Add( Add( t.Await( "a", 1 ), x ), t.AwaitOf( "b", Assign( x, Constant( 5 ) ) ) ) ),
        ["Binary_LeftThrows"] = t => Add( t.Fail(), t.Await( "b", 2 ) ),
        ["Call_Order"] = t => t.Join( t.Run( "a", 1 ), t.Await( "b", 2 ), t.Run( "c", 3 ) ),
        ["Call_NestedOrder"] = t => t.Join( t.Run( "a", 1 ), t.Join( t.Run( "b", 2 ), t.Await( "c", 3 ), t.Run( "d", 4 ) ), t.Await( "e", 5 ) ),
        ["Call_InstanceFirst"] = t => Call( t.Run( "a", "text" ), "Substring", null, t.Await( "b", 1 ), t.Run( "c", 2 ) ),
        ["Call_ByRef"] = t => t.WithVariable( x => Block( Call( EvaluationTrace.Method( nameof( EvaluationTrace.Increase ) ), x, t.Await( "a", 5 ) ), x ) ),
        ["Call_ByRefElement"] = t => t.WithArray( a => Block( Call( EvaluationTrace.Method( nameof( EvaluationTrace.Increase ) ), ArrayAccess( a, t.Run( "a", 1 ) ), t.Await( "b", 5 ) ), ArrayIndex( a, Constant( 1 ) ) ) ),
        ["Call_ByRefMember"] = t => t.WithVariable<EvaluationItem>( x => Block( Assign( x, New( typeof( EvaluationItem ) ) ), Call( EvaluationTrace.Method( nameof( EvaluationTrace.Increase ) ), Field( x, "First" ), t.Await( "b", 5 ) ), Field( x, "First" ) ) ),
        ["Call_ChangesStruct"] = t => t.WithVariable<EvaluationCounter>( x => Block( Call( x, "Add", null, t.Await( "a", 5 ) ), Field( x, "Total" ) ) ),
        ["Call_SpanArgument"] = t => Call( EvaluationTrace.Method( nameof( EvaluationTrace.At ) ), Call( typeof( MemoryExtensions ).GetMethod( "AsSpan", [typeof( string )] )!, t.Run( "a", "text" ) ), t.Await( "b", 1 ) ),
        ["Invoke_Order"] = t => Invoke( Block( t.Run( "a", 1 ), Constant( (Func<int, int, int>) (( x, y ) => x - y) ) ), t.Run( "b", 1 ), t.Await( "c", 2 ) ),
        ["New_Order"] = t => New( typeof( Tuple<int, int> ).GetConstructors()[0], t.Run( "a", 1 ), t.Await( "b", 2 ) ),
        ["NewArray_Order"] = t => Call( typeof( string ).GetMethod( "Join", 1, [typeof( string ), typeof( IEnumerable<> ).MakeGenericType( Type.MakeGenericMethodParameter( 0 ) )] )!.MakeGenericMethod( typeof( int ) ), Constant( "," ), NewArrayInit( typeof( int ), t.Run( "a", 1 ), t.Await( "b", 2 ), t.Run( "c", 3 ) ) ),
        ["ListInit_Order"] = t => Property( ListInit( New( typeof( List<int> ).GetConstructor( [typeof( int )] )!, t.Run( "a", 1 ) ), t.Run( "b", 1 ), t.Await( "c", 2 ), t.Run( "d", 3 ) ), "Item", Constant( 1 ) ),
        ["ListInit_AwaitsArgument"] = t => Property( ListInit( New( typeof( List<int> ).GetConstructor( [typeof( int )] )!, t.Await( "a", 1 ) ), t.Run( "b", 7 ) ), "Item", Constant( 0 ) ),
        ["MemberInit_Order"] = t => Call( MemberInit(
            New( typeof( EvaluationItem ) ),
            Bind( typeof( EvaluationItem ).GetField( "First" )!, t.Run( "a", 1 ) ),
            Bind( typeof( EvaluationItem ).GetField( "Second" )!, t.Await( "b", 2 ) ),
            ListBind( typeof( EvaluationItem ).GetField( "List" )!, ElementInit( typeof( List<int> ).GetMethod( "Add" )!, t.Run( "c", 3 ) ), ElementInit( typeof( List<int> ).GetMethod( "Add" )!, t.Await( "d", 4 ) ) ),
            MemberBind( typeof( EvaluationItem ).GetField( "Counter" )!, Bind( typeof( EvaluationCounter ).GetField( "Total" )!, t.Await( "e", 5 ) ) ) ), "ToString", null ),
        ["MemberInit_Struct"] = t => MemberInit( New( typeof( EvaluationCounter ) ), Bind( typeof( EvaluationCounter ).GetField( "Total" )!, t.Await( "a", 5 ) ) ),
        ["ListInit_Struct"] = t => ListInit( New( typeof( EvaluationCounter ) ), ElementInit( typeof( EvaluationCounter ).GetMethod( "Add" )!, t.Run( "a", 5 ) ), ElementInit( typeof( EvaluationCounter ).GetMethod( "Add" )!, t.Await( "b", 6 ) ) ),
        ["Index_Order"] = t => t.WithArray( a => ArrayIndex( Block( t.Run( "a", 1 ), a ), t.Await( "b", 1 ) ) ),
        ["Index_ReadsElementFirst"] = t => t.WithArray( a => Add( ArrayIndex( a, Constant( 0 ) ), t.AwaitOf( "b", Assign( ArrayAccess( a, Constant( 0 ) ), Constant( 50 ) ) ) ) ),
        ["AssignElement_Order"] = t => t.WithArray( a => Block( Assign( ArrayAccess( a, t.Run( "a", 1 ) ), t.Await( "b", 9 ) ), ArrayIndex( a, Constant( 1 ) ) ) ),
        ["AssignElement_AwaitsIndex"] = t => t.WithArray( a => Block( Assign( ArrayAccess( a, t.Await( "a", 1 ) ), t.Run( "b", 9 ) ), ArrayIndex( a, Constant( 1 ) ) ) ),
        ["AssignElement_IndexVariableChanges"] = t => t.WithArray( a => t.WithVariable( x => Block( Assign( ArrayAccess( a, x ), t.AwaitOf( "b", Assign( x, Constant( 1 ) ) ) ), ArrayIndex( a, Constant( 0 ) ) ) ) ),
        ["AssignMember_Order"] = t => t.WithVariable<EvaluationItem>( x => Block( Assign( x, New( typeof( EvaluationItem ) ) ), Assign( Field( Block( t.Run( "a", 1 ), x ), "First" ), t.Await( "b", 9 ) ), Field( x, "First" ) ) ),
        ["AssignStructMember"] = t => t.WithVariable<EvaluationCounter>( x => Block( Assign( Field( x, "Total" ), t.Await( "b", 9 ) ), Field( x, "Total" ) ) ),
        ["AddAssign_ReadsFirst"] = t => t.WithVariable( x => Block( Assign( x, Constant( 1 ) ), AddAssign( x, t.AwaitOf( "b", Assign( x, Constant( 5 ) ) ) ), x ) ),
        ["AddAssignElement_Order"] = t => t.WithArray( a => Block( AddAssign( ArrayAccess( a, t.Run( "a", 1 ) ), t.Await( "b", 9 ) ), ArrayIndex( a, Constant( 1 ) ) ) ),
        ["AddAssignMember_Order"] = t => t.WithVariable<EvaluationItem>( x => Block( Assign( x, New( typeof( EvaluationItem ) ) ), AddAssign( Field( Block( t.Run( "a", 1 ), x ), "First" ), t.Await( "b", 9 ) ), Field( x, "First" ) ) ),
        ["IncrementElement_AwaitsIndex"] = t => t.WithArray( a => Block( PostIncrementAssign( ArrayAccess( a, t.Await( "a", 1 ) ) ), ArrayIndex( a, Constant( 1 ) ) ) ),
        ["Await_Nested"] = t => t.AwaitOf( "a", Add( t.Run( "b", 1 ), t.Await( "c", 2 ) ) ),
        ["Await_InLoop"] = t => t.WithVariable( x =>
        {
            var done = Label();
            return Block(
                Loop( IfThenElse( LessThan( x, Constant( 9 ) ), Assign( x, Add( Add( x, t.Run( "a", 1 ) ), t.AwaitOf( "b", x ) ) ), Break( done ) ), done ),
                x );
        } ),

        // The variables of a nested block

        ["Variable_DeclaredAgain"] = t => t.WithVariable( x => Block( Assign( x, Constant( 1 ) ), Block( [x], Assign( x, t.Await( "a", 5 ) ) ), x ) ),
        ["Variable_DeclaredAgain_AwaitsLater"] = t => t.WithVariable( x => Block( Assign( x, t.Await( "a", 1 ) ), Block( [x], Assign( x, Constant( 5 ) ), t.AwaitOf( "b", x ) ), t.AwaitOf( "c", x ) ) ),
        ["Variable_DeclaredAgain_ByHandler"] = t =>
        {
            var ex = Variable( typeof( Exception ) );
            return Block( [ex],
                Assign( ex, New( typeof( Exception ).GetConstructor( [typeof( string )] )!, Constant( "outer" ) ) ),
                TryCatch( Block( t.Await( "a", 1 ), t.Fail() ), Catch( ex, Block( t.AwaitOf( "b", Property( ex, "Message" ) ), Constant( 1 ) ) ) ),
                Property( ex, "Message" ) );
        },
        ["Variable_DeclaredAgain_InNestedAsyncBlock"] = t => t.WithVariable( x => Block(
            Assign( x, Constant( 1 ) ),
            t.Nested( Block( Block( [x], Assign( x, Constant( 5 ) ), t.AwaitOf( "a", x ) ), PreIncrementAssign( x ) ) ),
            t.AwaitOf( "b", x ) ) ),
        ["Variable_DeclaredAgain_ThenReadFromNestedAsyncBlock"] = t => t.WithVariable( x => Block(
            Assign( x, t.Await( "a", 1 ) ),
            t.Nested( Block( Block( [x], Assign( x, Constant( 5 ) ), t.RunOf( "b", x ) ), t.RunOf( "c", x ) ) ) ) ),
        ["Variable_ChangedByLambda"] = t => t.WithVariable( x => Add( Add( x, Invoke( Lambda( Assign( x, Constant( 5 ) ) ) ) ), t.AwaitOf( "a", x ) ) ),
        ["Variable_SharedByTwoBlocks"] = t =>
        {
            var x = Variable( typeof( int ), "x" );
            return Subtract( Block( [x], Assign( x, Constant( 1 ) ), t.Await( "a", 1 ), x ), Block( [x], Assign( x, Constant( 5 ) ), t.Await( "b", 1 ), x ) );
        },

        // Expressions with parts of their own, used as operands

        ["Block_AsOperand"] = t => Subtract( t.Run( "a", 1 ), Block( t.Run( "b", 2 ), Add( t.Await( "c", 3 ), Constant( 1 ) ) ) ),
        ["Conditional_AsOperand"] = t => Subtract( t.Run( "a", 1 ), Condition( t.Run( "b", true ), t.Await( "c", 3 ), t.Await( "d", 4 ) ) ),
        ["Switch_AsOperand"] = t => Subtract( t.Run( "a", 1 ), Switch( t.Await( "b", 1 ), Constant( 0 ), SwitchCase( t.Await( "c", 3 ), Constant( 1 ) ) ) ),
        ["Try_AsOperand"] = t => Subtract( t.Run( "a", 1 ), TryCatch( Add( t.Await( "b", 1 ), t.Fail() ), Catch( typeof( InvalidOperationException ), t.Await( "c", 3 ) ) ) ),
        ["Switch_ComparesVariable"] = t => t.WithVariable( x => Block( Assign( x, Constant( 2 ) ), Switch( t.Await( "a", 2 ), Constant( 0 ), SwitchCase( t.Await( "b", 3 ), x ) ) ) ),
        ["Switch_AwaitsTestValue"] = t => Switch( t.Run( "a", 2 ), Constant( 0 ), SwitchCase( t.Run( "b", 3 ), t.Await( "c", 1 ) ), SwitchCase( t.Run( "d", 4 ), t.Await( "e", 2 ) ), SwitchCase( t.Run( "f", 5 ), t.Await( "g", 3 ) ) ),
        ["Switch_UsesComparison"] = t => Switch( t.Run( "a", "X" ), Constant( 0 ), EvaluationTrace.Method( nameof( EvaluationTrace.SameText ) ), SwitchCase( t.Await( "b", 3 ), Constant( "x" ) ) ),
        ["Throw_AwaitsArgument"] = t => Block( Throw( New( typeof( InvalidOperationException ).GetConstructor( [typeof( string )] )!, t.Await( "a", "failed" ) ) ), Constant( 1 ) ),
        ["Conditional_AwaitsDiscarded"] = t => Block( IfThen( t.Run( "a", true ), t.Await( "b", 1 ) ), IfThen( t.Run( "c", false ), t.Await( "d", 1 ) ), t.Run( "e", 2 ) ),
        ["Conditional_ReturnsDefault"] = t => Condition( t.Run( "a", false ), t.Await( "b", 1 ), Default( typeof( int ) ) ),
        ["Conditional_ReturnsDefault_InLoop"] = t => t.WithVariable( x => t.WithVariable( y =>
        {
            var done = Label();
            return Block(
                Loop(
                    Block(
                        IfThen( GreaterThanOrEqual( x, Constant( 2 ) ), Break( done ) ),
                        Assign( y, Condition( Equal( x, Constant( 0 ) ), t.Await( "a", 7 ), Default( typeof( int ) ) ) ),
                        PreIncrementAssign( x ) ),
                    done ),
                y );
        } ) )
    };

    // What a compiler gets wrong without an await too

    private static readonly HashSet<(string, CompilerType)> NotSupported =
    [
        ("Call_ByRefElement", CompilerType.Fast),
        ("Call_SpanArgument", CompilerType.Interpret)
    ];

    // Each pair of yes, no and null

    private static Expression Nullables<T>( EvaluationTrace t, T yes, T no, Func<Expression, Expression, Expression> create ) where T : struct
    {
        var pairs =
            from left in new T?[] { yes, no, null }
            from right in new T?[] { yes, no, null }
            select create( t.Run( "a", left ), t.Await( "b", right ) );

        return Block( pairs.Select( ( pair, index ) => t.RunOf( $"{index}", pair ) ) );
    }

    public static IEnumerable<object[]> CaseData =>
        from name in Cases.Keys
        from compiler in new[] { CompilerType.Fast, CompilerType.System, CompilerType.Interpret, CompilerType.Hyperbee }
        select new object[] { name, compiler };

    [TestMethod]
    [DynamicData( nameof( CaseData ) )]
    public Task Block_ShouldEvaluateLikeTheSameTreeWithoutAwaits( string name, CompilerType compiler )
    {
        return EvaluationTrace.Verify( Cases[name], compiler, !NotSupported.Contains( (name, compiler) ) );
    }
}

/// <summary>
/// How the steps that can wait are built: as plain calls, as awaits, or with a yield after each.
/// </summary>
public enum EvaluationMode
{
    Plain,
    Await,
    AwaitDeferred,
    Yield
}

/// <summary>
/// Builds a tree whose steps are recorded.
/// </summary>
public sealed class EvaluationTrace( EvaluationMode mode, int stop = 0 )
{
    private sealed class StopException : Exception;

    private readonly List<string> _log = [];

    private int _steps;

    /// <summary>
    /// Whether the tree is at a point that may not wait or fail, because it is in a finally that a stop runs.
    /// </summary>
    public bool IsCalm { get; private set; }

    /// <summary>
    /// The type that a handler for any exception takes. It does not take the one that stops the tree.
    /// </summary>
    public Type AnyException => stop > 0 ? typeof( InvalidOperationException ) : typeof( Exception );

    public Expression Calm( Func<Expression> create )
    {
        var wasCalm = IsCalm;
        IsCalm = stop > 0;

        var result = create();
        IsCalm = wasCalm;

        return result;
    }

    public static MethodInfo Method( string name ) => typeof( EvaluationTrace ).GetMethod( name );

    public Expression Run<T>( string step, T value ) => RunOf( step, Constant( value, typeof( T ) ) );

    public Expression RunOf( string step, Expression value ) =>
        Call( Constant( this ), nameof( Record ), [value.Type], Constant( step ), value );

    public Expression Await<T>( string step, T value ) => AwaitOf( step, Constant( value, typeof( T ) ) );

    public Expression AwaitOf( string step, Expression value )
    {
        if ( IsCalm )
            return RunOf( step, value );

        switch ( mode )
        {
            case EvaluationMode.Plain:
                return Call( Constant( this ), nameof( RecordStep ), [value.Type], Constant( step ), value );

            case EvaluationMode.Yield: // the step is recorded by whoever reads the block's values
                var current = Variable( value.Type, "current" );
                return Block( [current],
                    Assign( current, value ),
                    ExpressionExtensions.YieldReturn( Call( Method( nameof( Describe ) ), Constant( step ), Convert( current, typeof( object ) ) ) ),
                    current );

            default:
                return ExpressionExtensions.Await( Call( Constant( this ), nameof( RecordAsync ), [value.Type], Constant( step ), value ) );
        }
    }

    public Expression AwaitTask( Expression task ) => mode is EvaluationMode.Await or EvaluationMode.AwaitDeferred
        ? ExpressionExtensions.Await( task )
        : Property( task, "Result" );

    /// <summary>
    /// The value from an async block of its own, when the tree has awaits.
    /// </summary>
    public Expression Nested( Expression value ) => mode is EvaluationMode.Await or EvaluationMode.AwaitDeferred
        ? ExpressionExtensions.Await( ExpressionExtensions.BlockAsync( value ) )
        : value;

    public Expression Fail() => IsCalm ? Constant( 1 ) : Throw( New( typeof( InvalidOperationException ).GetConstructor( [typeof( string )] )!, Constant( "failed" ) ), typeof( int ) );

    public Expression Join( params Expression[] values ) =>
        Call( Method( nameof( JoinValues ) ), Array.ConvertAll( values, value => Convert( value, typeof( object ) ) ) );

    public Expression WithVariable( Func<ParameterExpression, Expression> body ) => WithVariable<int>( body );

    public Expression WithVariable<T>( Func<ParameterExpression, Expression> body )
    {
        var variable = Variable( typeof( T ), "x" );
        return Block( [variable], Assign( variable, Default( typeof( T ) ) ), body( variable ) );
    }

    public Expression WithArray( Func<ParameterExpression, Expression> body )
    {
        var array = Variable( typeof( int[] ), "a" );
        return Block( [array], Assign( array, NewArrayInit( typeof( int ), Constant( 10 ), Constant( 20 ) ) ), body( array ) );
    }

    public Expression NullTask( Func<ParameterExpression, Expression> body ) => WithVariable<Task<int>>( body );

    public T Record<T>( string step, T value )
    {
        _log.Add( Describe( step, value ) );
        return value;
    }

    public T RecordStep<T>( string step, T value )
    {
        Record( step, value );
        return ++_steps == stop ? throw new StopException() : value;
    }

    public async Task<T> RecordAsync<T>( string step, T value )
    {
        Record( step, value );

        if ( mode == EvaluationMode.AwaitDeferred )
            await Task.Yield();

        return value;
    }

    public static string Describe( string step, object value ) => $"{step}={value}";
    public static string RunAll( List<Func<int>> functions ) => string.Join( ",", functions.Select( function => function() ) );
    public static string JoinValues( object a, object b, object c ) => $"({a},{b},{c})";
    public static void Increase( ref int target, int value ) => target += value;
    public static char At( ReadOnlySpan<char> text, int index ) => text[index];
    public static bool SameText( string left, string right ) => string.Equals( left, right, StringComparison.OrdinalIgnoreCase );

    /// <summary>
    /// Tells if a compiler gets a tree without awaits right. Some have faults of their own, such
    /// as with a variable that is declared again inside its scope.
    /// </summary>
    public static async Task<bool> IsAgreed( Func<EvaluationTrace, Expression> build, CompilerType compiler, CompilerType reference )
    {
        var trace = new EvaluationTrace( EvaluationMode.Plain );
        return await trace.Expected( build, reference ) == await trace.RunPlain( build, compiler );
    }

    public static async Task Verify( Func<EvaluationTrace, Expression> build, CompilerType compiler, bool isSupported = true, CompilerType reference = CompilerType.System )
    {
        var plain = new EvaluationTrace( EvaluationMode.Plain );
        var expected = await plain.Expected( build, reference );

        if ( IsRefused( expected ) )
            return;

        if ( !isSupported )
        {
            Assert.AreNotEqual( expected, await plain.RunPlain( build, compiler ), "The compiler supports this now, so test it." );
            return;
        }

        foreach ( var mode in new[] { EvaluationMode.Await, EvaluationMode.AwaitDeferred, EvaluationMode.Yield } )
        foreach ( var optimize in new[] { true, false } )
        foreach ( var emit in new[] { true, false } )
        {
            var trace = new EvaluationTrace( mode );
            var options = new ExpressionRuntimeOptions { Optimize = optimize, EmitMoveNextIntoType = emit };
            var run = trace.Compile( build( trace ), compiler, options );

            for ( var count = 0; count < 2; count++ ) // a block starts fresh on each run
            {
                Assert.AreEqual( expected, await trace.Outcome( run ), $"mode: {mode}, optimize: {optimize}, emit: {emit}" );
            }
        }
    }

    /// <summary>
    /// Compares an enumerable that its caller stops reading with a plain tree that throws there.
    /// </summary>
    public static async Task VerifyDispose( Func<EvaluationTrace, Expression> build, CompilerType compiler, int stop, CompilerType reference )
    {
        var expected = await new EvaluationTrace( EvaluationMode.Plain, stop ).Expected( build, reference );

        if ( IsRefused( expected ) )
            return;

        foreach ( var emit in new[] { true, false } )
        {
            var trace = new EvaluationTrace( EvaluationMode.Yield, stop );
            var run = trace.Compile( build( trace ), compiler, new ExpressionRuntimeOptions { EmitMoveNextIntoType = emit } );

            Assert.AreEqual( expected, await trace.Outcome( run ), $"emit: {emit}" );
        }
    }

    // .NET does not compile every jump, and then there is nothing to compare with

    private static bool IsRefused( string expected ) =>
        expected.Contains( "Cannot redefine label" ) || expected.Contains( "Cannot jump to non-local label" );

    // System and Interpret read the wrong variable when one is declared again inside its scope and
    // a lambda uses it, so each declaration gets a variable of its own.

    private Task<string> Expected( Func<EvaluationTrace, Expression> build, CompilerType reference ) =>
        RunPlain( trace => new UniqueVariables().Visit( build( trace ) ), reference );

    private Task<string> RunPlain( Func<EvaluationTrace, Expression> build, CompilerType compiler ) => Outcome( () =>
        Task.FromResult( Lambda<Func<object>>( Convert( build( this ), typeof( object ) ) ).Compile( compiler )() ) );

    private Func<Task<object>> Compile( Expression tree, CompilerType compiler, ExpressionRuntimeOptions options )
    {
        if ( mode != EvaluationMode.Yield )
        {
            var asyncBlock = ExpressionExtensions.BlockAsync( new Expression[] { Convert( tree, typeof( object ) ) }, options );
            return Lambda<Func<Task<object>>>( asyncBlock ).Compile( compiler );
        }

        var result = new StrongBox<object>();

        var block = ExpressionExtensions.BlockEnumerable( new Expression[]
        {
            Assign( Field( Constant( result ), "Value" ), Convert( tree, typeof( object ) ) ),
            ExpressionExtensions.YieldBreak()
        }, options );

        var values = Lambda<Func<IEnumerable<string>>>( block ).Compile( compiler );

        return () =>
        {
            foreach ( var step in values() )
            {
                _log.Add( step );

                if ( ++_steps == stop )
                    return Task.FromException<object>( new StopException() );
            }

            return Task.FromResult( result.Value );
        };
    }

    private async Task<string> Outcome( Func<Task<object>> run )
    {
        _log.Clear();
        _steps = 0;
        string result;

        try
        {
            result = $"{await run().WaitAsync( TimeSpan.FromSeconds( 10 ) )}";
        }
        catch ( Exception ex )
        {
            result = $"{ex.GetType().Name}: {ex.Message}";
        }

        return $"{string.Join( " ", _log )} -> {result}";
    }
}

/// <summary>
/// Gives each declaration a variable of its own.
/// </summary>
internal sealed class UniqueVariables : ExpressionVisitor
{
    private Dictionary<ParameterExpression, ParameterExpression> _names = [];

    protected override Expression VisitParameter( ParameterExpression node ) => _names.GetValueOrDefault( node, node );

    protected override Expression VisitExtension( Expression node ) => Visit( node.Reduce() );

    protected override Expression VisitBlock( BlockExpression node ) =>
        Declare( node.Variables, variables => Block( node.Type, variables, Visit( node.Expressions ) ) );

    protected override Expression VisitLambda<T>( Expression<T> node ) =>
        Declare( node.Parameters, parameters => Lambda<T>( Visit( node.Body ), parameters ) );

    protected override CatchBlock VisitCatchBlock( CatchBlock node ) => node.Variable == null
        ? base.VisitCatchBlock( node )
        : Declare( [node.Variable], variables => node.Update( variables[0], Visit( node.Filter ), Visit( node.Body ) ) );

    private T Declare<T>( IReadOnlyList<ParameterExpression> variables, Func<ParameterExpression[], T> create )
    {
        var outer = _names;
        var unique = variables.Select( variable => variable.IsByRef
            ? Parameter( variable.Type.MakeByRefType(), variable.Name )
            : Parameter( variable.Type, variable.Name ) ).ToArray();

        _names = new Dictionary<ParameterExpression, ParameterExpression>( outer );

        for ( var index = 0; index < unique.Length; index++ )
            _names[variables[index]] = unique[index];

        var result = create( unique );
        _names = outer;

        return result;
    }
}

public sealed class EvaluationResource( EvaluationTrace trace, string step, int value ) : IDisposable
{
    public readonly int Value = value;

    public void Dispose() => trace.Record( $"{step} disposed", Value );
}

public sealed class EvaluationItem
{
    public int First;
    public int Second;
    public List<int> List = [];
    public EvaluationCounter Counter;

    public override string ToString() => $"{First} {Second} {string.Join( ",", List )} {Counter.Total}";
}

public struct EvaluationCounter : IEnumerable<int>
{
    public int Total;

    public void Add( int value ) => Total += value;

    public readonly IEnumerator<int> GetEnumerator() => Enumerable.Repeat( Total, 1 ).GetEnumerator();
    readonly IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public override readonly string ToString() => $"{Total}";
}

/// <summary>
/// A type whose <c>!=</c> says that every value is equal, null too.
/// </summary>
public sealed class EvaluationText( string value )
{
    public static bool operator ==( EvaluationText left, EvaluationText right ) => true;
    public static bool operator !=( EvaluationText left, EvaluationText right ) => false;

    public override bool Equals( object obj ) => ReferenceEquals( this, obj );
    public override int GetHashCode() => 0;
    public override string ToString() => value;
}

/// <summary>
/// A type with its own <c>&amp;&amp;</c> and <c>||</c>. The combined value shows that the operator ran.
/// </summary>
public readonly struct EvaluationFlag( bool value, bool combined = false )
{
    public static bool operator true( EvaluationFlag flag ) => flag.Value;
    public static bool operator false( EvaluationFlag flag ) => !flag.Value;
    public static EvaluationFlag operator &( EvaluationFlag left, EvaluationFlag right ) => new( left.Value & right.Value, true );
    public static EvaluationFlag operator |( EvaluationFlag left, EvaluationFlag right ) => new( left.Value | right.Value, true );

    public bool Value { get; } = value;

    public override string ToString() => $"{Value}{(combined ? "*" : "")}";
}
