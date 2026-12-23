// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler.Mir;

// The program pass (G191; plan 5.6.2; DECISIONS R4-M121): the bodies one body names in its program.
// - Responsibility: per body, where the body is built (MirBuilder's queue, PLAN G951 M1), each staticEnsure's static with its StaticInit
//   body, since the builder ensures only the statics whose initializers it builds; each call of a default template (a Fn callee's Arg
//   above 0) with the template's body (MirProgram.Callee), each created Closure (a Closure aggregate) with its Closure body and each
//   function nested in another one, whose Item is a value (SPEC 7.7.4), with its Fn body, which no call may name, where the HIR publishes it
//   (MirBuilder.Published: another one, without a Body or past the case bound, has its own record and no body). So A4, A5, the instance
//   collector and code generation read MirProgram.StaticInit, a template call's body and a Closure's body without a guard, and a call that is
//   handed a nested definition reads what its body relates (SPEC 15.6.4; PLAN G3008).
// - Inputs: a built body and the program, whose lookups may demand the body named (MirProgram's demand point); a staticEnsure's static by
//   MirValidator.Statics' Slot. The builder drains its queue per segment (MirBuilder.Build, PLAN G950): the library segment's bodies at
//   the library walk's end, before MirProgram.EndLibrary, since a library body names library bodies only (SPEC 18), so the library's
//   findings are the prefix of the program's; then the program segment's, which name either. Outputs: StaticSlot and Callee findings in
//   the program's findings at the call or the statement (an Item's at the body, since a constant has no location), each marking the body it is located in (MirBody.HasFinding).
// - Invariants: a staticEnsure of another form, a Fn callee without its function and an aggregate of another Type than a Closure Type
//   are the body walk's findings (MirValidator.Calls, .Rvalues) and name no body here.
// - Prohibitions: no rule of one body alone (the body walk's, MirValidator.cs).
internal sealed partial class MirValidator
{
    /// <summary>Validates what a body requires of the program's other bodies, where it is built: each staticEnsure names a static whose
    /// StaticInit body the program has (a StaticSlot finding at the call otherwise), and each default template's call, each created
    /// Closure and each published nested function that is a value has its body (a Callee finding at the call, the statement or the body
    /// otherwise), each finding marking the body (MirBody.HasFinding).</summary>
    /// <param name="program">The program, whose findings the findings are added to.</param>
    /// <param name="body">The body.</param>
    internal void Validate(MirProgram program, MirBody body)
    {
        foreach (ref readonly var block in body.Blocks)
        {
            var terminator = block.Terminator;
            if (Slot(body, terminator) is >= 0 and var slot && program.StaticInit(body, slot) is null)
            {
                Missing(program, body, MirViolation.StaticSlot, terminator.Source);
            }
            else if (terminator is { Kind: MirTerminatorKind.Call, Callee: { Kind: MirCalleeKind.Fn, Arg: > 0, Symbol: not null } callee } &&
                program.Callee(callee) is null)
            {
                Missing(program, body, MirViolation.Callee, terminator.Source);
            }
        }

        foreach (ref readonly var statement in body.Statements)
        {
            if (statement.Kind == MirStatementKind.Assign &&
                statement.Rvalue is { Kind: MirRvalueKind.Aggregate, Op: (byte)MirAggregateKind.Closure, Type: { Kind: BoundTypeKind.Closure } closure } &&
                program[new(closure.Symbol, MirBodyKind.Closure)] is null)
            {
                Missing(program, body, MirViolation.Callee, statement.Source);
            }
        }

        foreach (ref readonly var constant in body.Consts)
        {
            if (constant is { Kind: MirConstKind.FnItem, Type.Symbol: { Scope.Owner: not DeclarationContainerKoto } nested } &&
                MirBuilder.Published(nested.Declaration) && program[new(nested, MirBodyKind.Fn)] is null)
            {
                Missing(program, body, MirViolation.Callee, default);
            }
        }
    }

    // A body another body names that the program does not have: a finding at the naming location, which marks its body.
    private static void Missing(MirProgram program, MirBody body, MirViolation rule, in SourceInfo source)
    {
        program.Findings.Add(new(rule, body.Subject(source)));
        body.HasFinding = true;
    }
}
