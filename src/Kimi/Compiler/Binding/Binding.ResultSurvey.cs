// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The result survey (SPEC 14.9.1): the form walk of a control-flow expression's or a function's result sources, which finds them and reads
// their syntax forms.
// - Responsibility: the start of an inferring result target's collection (BeginSources), with what its sources' forms give its join;
//   whether an unbound control-flow expression is one value (SPEC 14.9.2 step 3; Materialization) or all literals (SPEC 12.3.3,
//   13.3.4; an arithmetic operand) (SurveyResult); a source's result target (ResultTarget), the walk's inverse.
// - Inputs: the syntax, its scopes, and a written array shape (SPEC 4.3.1).
// - Outputs: ResultSurvey, which decides nothing; a written array shape's Type (InferArrayResult), the join's Target Result Type.
// - Prohibitions: the walk binds nothing and forms no Type of an unbound source: step 2 of SPEC 14.9.2 is decided once, over the bound
//   sources (DecideResult). The one exception is a written array shape's elements (ArrayElementEvidence), until R7-I2 e2.
public sealed partial class Binding
{
    private readonly List<Koto> resultChildren = new();
    private ResultCollector? resultCollector;

    // SPEC 14.9: the control-flow expression an argument or operand is, through parentheses and a label, or null.
    private static Koto? ControlFlowExpression(Koto node)
    {
        node = KotoHelper.UnwrapParentheses(node);
        node = node is LabeledKoto label ? label.Target : node;
        return node is IfKoto or MatchKoto or LoopKoto or DoKoto ? node : null;
    }

    // SPEC 14.9.1: the outermost form that delivers a result source to its target, through parentheses and a single-item body: the
    // result-source walk's delivery chain, which ResultTarget and an unselected call's completion (ReportHeldConflicts) read.
    private static Koto ResultSourceForm(Koto source)
    {
        var node = source;
        while (node.Parent is ParenthesizedKoto || (node.Parent is CodeBlockKoto { IsExpressionBody: true } block && ReferenceEquals(block.Items[0], node)))
        {
            node = node.Parent;
        }

        return node;
    }

    // SPEC 14.9.1: the target to which the expression is a result source, as a single-item body's value or a valid transfer's operand
    // (TransferTarget), or null; the inverse of FindResultEvidence's sources.
    private static Koto? ResultTarget(Koto source)
    {
        var node = ResultSourceForm(source);

        return node.Parent switch
        {
            JumpKoto jump when jump is not ContinueKoto && ReferenceEquals(jump.Expression, node) => TransferTarget(jump),
            IfKoto or MatchKoto when KotoHelper.IsSelectionBody(node.Parent, node) => node.Parent,
            DoKoto scoped when ReferenceEquals(scoped.Body, node) => scoped,
            FunctionKoto function when ReferenceEquals(function.ExpressionBody, node) => function,
            _ => null,
        };
    }

    // SPEC 14.9.1: the survey of a control-flow expression's or a function's result sources, for a reader that needs it before they bind.
    private ResultSurvey SurveyResult(Koto target, BindingScope scope)
    {
        var survey = default(ResultSurvey);
        this.FindResultEvidence(target, scope, null, ref survey);
        return survey;
    }

    // SPEC 14.9.1, 14.9.2: begins the collection of a result target with no expected Type: its Target Result Type is a written array shape's
    // (step 1, 4.3.1), else none until its sources are bound (step 2), and what their forms give its join is read here.
    private void BeginSources(Koto target, BindingScope scope, ResultContext context)
    {
        if (this.arrayInferenceShapes.TryGetValue(target, out var shape))
        {
            this.InferArrayResult(target, scope, context, shape);
        }
        else
        {
            var survey = this.SurveyResult(target, scope);
            (context.HasLiteral, context.HasValue, context.Whole) = (survey.Literal, survey.Value, survey.Whole);
        }

        context.Collecting = true;
    }

    // SPEC 4.3.1, 14.9.2 step 1: the Target Result Type a join takes from its declaration's written array `shape`, whose holes
    // its result sources fill.
    private void InferArrayResult(Koto target, BindingScope scope, ResultContext context, Koto shape)
    {
        var survey = default(ResultSurvey);
        context.ArrayShape = shape;
        this.FindResultEvidence(target, scope, context, ref survey);
        context.ArrayShape = null;
        context.SetTarget(this.ArrayAnnotationExpectation(shape, scope, context.ArrayElement ?? context.ArrayDefault));
        if (context.Target is null && context.ArrayFailure is null)
        {
            var leaf = shape;
            while (leaf is FixedArrayTypeKoto array)
            {
                leaf = ArrayShapeSyntax(array.ElementType);
            }

            if (IsArrayHole(leaf))
            {
                this.RecordArrayInference(leaf, ArrayInferenceProblem.Element, target, []);
            }
        }
    }

    // The walk, to every source of `target` and of the control flow a source is. With `array`, the context of a join with a written array
    // shape (ArrayShape), each source gives the shape's holes their evidence, and `survey` nothing.
    private void FindResultEvidence(Koto target, BindingScope scope, ResultContext? array, ref ResultSurvey survey)
    {
        switch (target)
        {
            case FunctionKoto function:
                // SPEC 14.9.1: a single-item body's value and every self-targeted return operand; an indented body supplies no value.
                var body = (function.Body ?? function.ExpressionBody)!;
                this.BodyEvidence(body, scope, array, ref survey);
                this.TransferEvidence(body, target, scope, array, ref survey);
                return;
            case IfKoto conditional:
                for (var i = 0; i < conditional.Branches.Count; i++)
                {
                    this.BodyEvidence(conditional.Branches[i].Body, scope, array, ref survey);
                }

                if (conditional.ElseBody is { } other)
                {
                    this.BodyEvidence(other, scope, array, ref survey);
                }

                break;
            case MatchKoto match:
                for (var i = 0; i < match.Arms.Count; i++)
                {
                    var arm = match.Arms[i];
                    this.BodyEvidence(arm.Body, this.NodeScope(arm.Pattern, scope), array, ref survey);
                }

                break;
            case DoKoto scoped:
                this.BodyEvidence(scoped.Body, scope, array, ref survey);
                break;
        }

        this.TransferEvidence(target, target, scope, array, ref survey);
    }

    private void BodyEvidence(Koto body, BindingScope scope, ResultContext? array, ref ResultSurvey survey)
    {
        scope = this.NodeScope(body, scope);
        var expression = body is CodeBlockKoto { IsExpressionBody: true } block ? block.Items[0] : body;
        if (expression is not CodeBlockKoto && IsValueContext(expression))
        {
            this.SourceEvidence(expression, scope, array, ref survey);
        }
    }

    private void SourceEvidence(Koto expression, BindingScope scope, ResultContext? array, ref ResultSurvey survey)
    {
        expression = KotoHelper.UnwrapParentheses(expression);
        if (array is not null)
        {
            if (array.ArrayFailure is null)
            {
                var element = array.ArrayElement;
                var literalDefault = array.ArrayDefault;
                this.ArrayElementEvidence(array.ArrayShape!, expression, this.NodeScope(expression, scope), ref element, ref literalDefault, out var failed);
                array.ArrayElement = element;
                array.ArrayDefault = literalDefault;
                array.ArrayFailure = failed;
            }

            return;
        }

        if (expression is LabeledKoto label)
        {
            expression = label.Target;
        }

        if (expression is IfKoto or MatchKoto or LoopKoto or DoKoto)
        {
            this.FindResultEvidence(expression, scope, array, ref survey);
            return;
        }

        var literal = IsUnfittedLiteral(expression);
        survey.Literal |= literal;
        survey.Value |= IsAggregateArgument(expression);
        survey.Whole |= LiteralPartCount(PartCore(expression)) >= 0;
        survey.Other |= !literal;
        survey.Default ??= literal ? this.LiteralDefault(expression) : null;
    }

    private void TransferEvidence(Koto node, Koto target, BindingScope scope, ResultContext? array, ref ResultSurvey survey)
    {
        scope = this.NodeScope(node, scope);
        if (node is JumpKoto { Expression: { } expression } jump && jump is not ContinueKoto && TransferTarget(jump) == target)
        {
            this.SourceEvidence(expression, scope, array, ref survey);
        }

        if (node is FunctionKoto or PropertyAccessorKoto or DeferredBlockKoto or CompileTimeSwitchKoto)
        {
            return;
        }

        if (node is IsKoto { IsRuntimeTest: true } test)
        {
            this.TransferEvidence(test.Left, target, scope, array, ref survey);
            return;
        }

        var start = this.resultChildren.Count;
        node.VisitChildren(this.resultCollector ??= new(this.resultChildren));
        var end = this.resultChildren.Count;
        for (var i = start; i < end; i++)
        {
            this.TransferEvidence(this.resultChildren[i], target, scope, array, ref survey);
        }

        this.resultChildren.RemoveRange(start, end - start);
    }

    // What the forms of a target's result sources give, at any depth of nested control flow (SPEC 14.9.1): whether one is an untyped
    // literal (Literal), an owner value of a literal form (Value, ResultContext.HasValue's forms), a whole (ResultContext.Whole's forms) or
    // anything but an untyped literal, a Never source included (Other), and the first literal's default. OneValue is ResultContext's:
    // Materialization's join row. AllLiteral, an arithmetic operand's Literal control flow (SPEC 12.3.3, 13.3.4; the owner's decision
    // (1) of DECISIONS BU-2), is every source an untyped literal; a call argument's is decided by its bound tree (ClassifiedByCall).
    private struct ResultSurvey
    {
        internal bool Literal;
        internal bool Value;
        internal bool Whole;
        internal bool Other;
        internal BoundType? Default;

        internal readonly bool OneValue => this.Literal || this.Value;

        internal readonly bool AllLiteral => this.Literal && !this.Other;
    }

    private sealed class ResultCollector(List<Koto> children) : KotoVisitor
    {
        public override void Visit(Koto node) => children.Add(node);
    }
}
