// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// SPEC 22.1, 22.2.1 (PLAN G32): a fixed array's associated iterator Type, its built-in Library row's binding (BuiltinBinding): the
// witness's result in the library witness table (Binding.LibraryWitnesses) of its entry conformance.
public sealed partial class Binding
{
    // `T.(Iterable).IteratorType{a}` with `T = [N of E]`: the binding the Type's built-in Library row of the projection's Contract gives
    // (ImplTable.Builtin, BuiltinBinding). Null for any other projection. No closure: this runs on every associated-projection
    // normalization. W5 (ContractSolver's Completion): Complete at the static gate (no Library row, or no binding the row gives),
    // Provisional past it (the witness is read and substituted, or not read yet: `pending`).
    private BoundType? FixedArrayIteratorType(BoundType projection, out Completion completion)
    {
        var self = projection.Components[0];
        var pending = false;
        var binding = projection.Symbol is { } associated && HirTables.Symbol(associated.Scope.Owner) is { } contract &&
            ImplTable.Builtin(self, contract) is { Kind: ImplTable.BuiltinKind.Library } row ? this.BuiltinBinding(row, self, associated, projection.OriginArguments, out pending) : null;
        completion = binding is null && !pending ? Completion.Complete : Completion.Provisional;
        return binding;
    }

    // SPEC 22.1, 22.2.1: a Library row's `associated` (its IteratorType) at `self`: the group's witness's result Type at the row's
    // arguments (`E` and `N`) and at the projection's (`origins`), which is its receiver's Origin (`iterate(self: ref/Self) ->
    // Self.IteratorType{self}`): the image of the slot that the receiver's Type holds there, one the witness declares or its input's own, as
    // the one matcher of a callee's Origins gives it (MatchInputOrigin). Null with `pending` where the witness, its result or its
    // substitution is not read yet. Read only by BuiltinBinding.
    private BoundType? WitnessResult(in LibraryWitnessGroup group, BindingSymbol associated, BoundType self, IReadOnlyList<BoundOrigin> origins, out bool pending)
    {
        pending = true;
        if (HirTables.Symbol(associated.Scope.Owner) is not { } contract || this.ContractWitness(group, contract) is not { Declaration: FunctionKoto witness } target)
        {
            return null;
        }

        // The witness's result is its Signature, a DeclQuery fact read only by demanding it (BindHeader, the kind's one entry): a source
        // header may name this projection before the header loop reaches the library (PLAN G578). The demand never meets a Running or
        // abandoned witness header: `iterate`, `iterateUniq` and `intoIterator` and their result Types' declarations name no fixed-array
        // projection, and a program cannot change them.
        this.BindHeader(target);
        if (target.Type is not { } result || !this.RentWitnessArguments(group, target, self, out var types, out var lengths, out var count))
        {
            return null;
        }

        var declared = this.originScratch.Rent(CallOriginCount(witness));
        var inputs = this.originScratch.Rent(InputOriginCount(witness));
        try
        {
            if (origins.Count != 0 && HirTables.TypeOf(witness.Parameters[target.ReceiverIndex].Type)?.Origin is { } receiver)
            {
                this.MatchInputOrigin(receiver, origins[0], witness, declared, inputs);
            }

            var binding = this.SubstituteType(result, witness, types.AsSpan(0, count), lengths.AsSpan(0, count), declared, inputs);
            pending = binding is null;
            return binding;
        }
        finally
        {
            this.originScratch.Return(inputs, clearArray: true);
            this.originScratch.Return(declared, clearArray: true);
            this.ReturnWitnessArguments(types, lengths);
        }
    }
}
