// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // SPEC 8.13.2: whether a node stands in the contract that a header restates, where a name may be a mark (UnboundOrigin): in what
    // CompleteImplementationOrigins binds again (an input's Type, the result, an override's clause, a specialization's Type argument), or in a
    // Constraint, which neither kind of header may write (SPEC 6.4.1), so that the header has its own record.
    private static bool InInheritedContract(Koto use, FunctionKoto header)
        => HeaderPart(use, header) is var part && (part is OriginRelationKoto || InHeaderType(part, header) || header.TypeConstraints.Contains(part));

    // Whether a direct part of such a header is one of its Types: an input's, the result or a specialization's Type argument.
    private static bool InHeaderType(Koto part, FunctionKoto header) => InSignature(part, header) || IsSpecializationArgument(header, part);

    // The direct part of such a header that a use stands in.
    private static Koto HeaderPart(Koto use, FunctionKoto header)
    {
        var part = use;
        while (part.Parent is { } parent && !ReferenceEquals(parent, header))
        {
            part = parent;
        }

        return part;
    }

    // SPEC 8.13.2: whether a scope is the header's of a specialization or an override whose inherited names have not entered it (InheritedContract). An
    // override's header layer has the same owner and is not that scope (PrepareVirtualHeaderPremises).
    private bool AwaitsNames(BindingScope scope)
        => scope.Owner is FunctionKoto { InheritsContract: true } header && ReferenceEquals(this.scopes[header], scope) && HirTables.Symbol(header) is { } symbol &&
            this.QueryNotStarted(symbol, DeclQueryKind.InheritedContract);

    // SPEC 8.13.2: whether a relation that a receiver in `scope` needs is judged later, because the scope is such a header's and what it omits is not the
    // original's yet (CheckProjectionInputs, once it is). Only a specialization's own Type arguments are judged at once, where they are first bound:
    // after the signature and before the names (PrepareSpecializations); no check judges them later.
    private bool AwaitsContract(BindingScope scope)
        => scope.Owner is FunctionKoto { InheritsContract: true } header && (!this.AwaitsNames(scope) || this.QueryOpen(HirTables.Symbol(header)!, DeclQueryKind.Signature));

    // The scope of such a header around `scope`, or null.
    private BindingScope? AwaitingHeader(BindingScope? scope)
    {
        while (scope is not null && !this.AwaitsNames(scope))
        {
            scope = scope.Parent;
        }

        return scope;
    }

    // SPEC 15.3.1, 8.13.2, 23.1.2: what a written name gives that the lookup did not find. While a specialization or an override around it awaits its
    // original's names, the name is a mark in the contract that its header restates (InInheritedContract): an Origin of the header that says nothing, since the
    // header is bound first for its structure, which finds the original (8.13.1, 6.4.2). Anywhere else the contract was never inherited, so the name
    // rests on the header. The mark's atom is the inherited one (InheritOrigins takes it by name): what the first binding files outside the nodes
    // (projectionUses, writtenProjections, SupplyUse) stays and is read at the end, so a new atom there would leave a use of an Origin that nothing states.
    private BoundOrigin? UnboundOrigin(string name, Koto use, BindingScope scope, out Koto? resting)
    {
        resting = null;
        if (this.AwaitingHeader(scope) is { } current)
        {
            var header = (FunctionKoto)current.Owner;
            if (!InInheritedContract(use, header))
            {
                resting = header;
                return null;
            }

            var names = current.Origins ??= new(StringComparer.Ordinal);
            return names[name] = this.OriginAtom(header, OriginKind.Parameter, names.Count, name);
        }

        this.RecordPending(use, BindingRequirement.MissingOrigin, []);
        return null;
    }

    // SPEC 8.13.2, 6.4.1, 15.3.7 (Equality): whether a Type that `function`'s header restates is the inherited contract's, each compared in its form in
    // `scope` (8.2.3); an Origin that differs is the header's first mismatch, named as the Types are written.
    private bool RestatesContract(Koto at, FunctionKoto function, FunctionKoto definition, BindingScope scope, BoundType required, BoundType written, int position, ref OriginContractFact? mismatch)
    {
        (BoundOrigin Required, BoundOrigin Written)? differing = null;
        if (this.RestatesType(this.ClassForm(required, scope, out _), this.ClassForm(written, scope, out _), function, ref differing))
        {
            return true;
        }

        differing = null;
        _ = this.RestatesType(required, written, function, ref differing);
        if (differing is { } pair)
        {
            mismatch ??= new(at, new(ComparisonFailureKind.Position, position), pair.Required, pair.Written, true, Required: definition);
        }

        return false;
    }

    // One Type but for the names of its nested signatures' own per-call Origins (SPEC 8.2.3, the Function row): the written signature's are read as
    // the required one's at the same inputs. Where `function`'s header itself quantifies the required signature, that is its Type argument's: a call
    // may bind one that quantifies otherwise under the same key (8.13.3), so no written one restates it. `differing`: the first two Origins at one
    // position that are not one, at which the comparison ends. One that rests on a failed part agrees with any (Rests; 23.1.2).
    private bool RestatesType(BoundType required, BoundType written, FunctionKoto function, ref (BoundOrigin Required, BoundOrigin Written)? differing)
    {
        if (ReferenceEquals(required, written))
        {
            return true;
        }

        if (required.Binder is { } signature && written.Binder is not null && !IsWithin(signature, function))
        {
            written = this.RestatedSignature(written, signature, 0);
        }

        if (required.Origin is { } outer && written.Origin is { } other && !Agree(outer, other))
        {
            differing = (outer, other);
            return false;
        }

        var (a, b) = (this.PartsOf(required), this.PartsOf(written));
        for (var i = 0; i < Math.Min(a.Origins.Count, b.Origins.Count); i++)
        {
            if (!Agree(a.Origins[i], b.Origins[i]))
            {
                differing = (a.Origins[i], b.Origins[i]);
                return false;
            }
        }

        var same = this.types.SameExceptOrigins(required, written) && (required.Origin is null) == (written.Origin is null);
        for (var i = 0; differing is null && i < Math.Min(a.Types.Count, b.Types.Count); i++)
        {
            same &= this.RestatesType(a.Types[i], b.Types[i], function, ref differing);
        }

        return same;

        bool Agree(BoundOrigin one, BoundOrigin another) => ReferenceEquals(one, another) || this.Rests(one) || this.Rests(another);
    }

    // SPEC 8.13.2, 15.4.2: each Origin that a part of `declaration`'s header omits is the one that the inherited contract has at the same position: input
    // `index`'s, or that of another part (-1). Its place holds an atom that stands there alone, an input's own borrow's or a pending slot's; it is
    // replaced (a written name of it, `{x.s}`, elsewhere too), so what was formed over it reads the inherited Origin. One place that the part's Type has
    // at two positions with two Origins takes the first; the comparison finds the other. A position is the same only where the two Types have one form
    // (SameExceptOrigins, as RestatesType asks): the parts of a projection still held are no positions of the Type that it will be. A slot that no
    // position gives stays pending, and so does each of a nested signature, which the contract does not give: its omitted Origins are its own (SPEC 15.4.2).
    private void InheritPlaces(OriginDeclaration declaration, Koto syntax, int index, BoundType inherited, BoundType written)
    {
        if (written.Kind == BoundTypeKind.Function || !this.types.SameExceptOrigins(inherited, written))
        {
            return;
        }

        Take(inherited.Origin, written.Origin);
        for (var i = 0; i < Math.Min(inherited.OriginArguments.Count, written.OriginArguments.Count); i++)
        {
            Take(inherited.OriginArguments[i], written.OriginArguments[i]);
        }

        for (var i = 0; i < Math.Min(inherited.Components.Count, written.Components.Count); i++)
        {
            this.InheritPlaces(declaration, syntax, index, inherited.Components[i], written.Components[i]);
        }

        void Take(BoundOrigin? origin, BoundOrigin? place)
        {
            var own = place is { Kind: OriginKind.Input } ? place.Slot == index && ReferenceEquals(place.Binder, declaration.Owner)
                : place is { Kind: OriginKind.Unbound, Binder: { } use } && IsWithin(use, syntax);
            if (own && origin is not null && !ReferenceEquals(origin, place) && declaration.Forming.Replacements.TryAdd(place!, origin))
            {
                this.originStateVersion++;
            }
        }
    }

    // SPEC 8.13.2, 15.3.4: a declared name of a signature inside the body of a specialization or an override that repeats an inherited name is an Error,
    // like one that repeats any name bound around it. The inherited names enter their scope after DiscoverOriginNames has asked HiddenBy, so it is
    // asked again before the signature's header is bound, in the scope without the name itself, with the same consequence: the name declares nothing,
    // and its uses rest on its record.
    private void RefuseInheritedNames(Koto signature)
    {
        if (!this.discoveredOrigins.TryGetValue(signature, out var names))
        {
            return;
        }

        var scope = this.scopes[signature];
        foreach (var place in ((OriginNameList)names).Places)
        {
            if (place.Name is not IdentifierNameKoto declared || !scope.Origins!.Remove(declared.IdentifierName, out var own))
            {
                continue;
            }

            if (this.HiddenBy(declared.IdentifierName, signature, scope) is { } hidden)
            {
                this.RecordReusedName(declared, hidden);
                this.MakeKnown(declared, signature);
            }
            else
            {
                scope.Origins.Add(declared.IdentifierName, own);
            }
        }
    }

    // SPEC 8.13.2, 6.4.1: the Origins of the contract an implementation inherits, in its own terms, by the original's slots. The body holds for
    // every binding the original admits, so the map is one to one: each Origin the original quantifies, an input's omitted one, an aggregate
    // slot or a name, has its own here. An omitted name takes a binder of its own (a result-only one included), never the Origin of an input
    // it stands at: that input's own omitted Origin or another name may stand there too (a name that a clause ties to a slot), and the
    // instance may leave the name no position there (a pair layer at `owner`, SPEC 8.1.2). What the header writes is compared with this contract
    // and gives the map no Origin; the atom of a place that it omits is replaced by the map's (InheritPlaces).
    private void InheritOrigins(FunctionKoto function, FunctionKoto definition, Span<BoundOrigin> binders, Span<BoundOrigin> inputs)
    {
        binders.Clear();
        inputs.Clear();
        for (var i = 0; i < definition.Parameters.Count; i++)
        {
            inputs[i] = this.OriginAtom(function, OriginKind.Input, i);
        }

        if (HirTables.Symbol(definition)!.AggregateInputOrigins is { } aggregate)
        {
            var slots = HirTables.Symbol(function)!.AggregateInputOrigins ??= new();
            for (var i = 0; i < aggregate.Count; i++)
            {
                var original = aggregate[i];
                BoundOrigin? inherited = null;
                for (var j = 0; j < slots.Count; j++)
                {
                    if (ReferenceEquals(slots[j].Occurrence, original.Occurrence) && slots[j].TargetSlot == original.TargetSlot)
                    {
                        inherited = slots[j];
                        break;
                    }
                }

                if (inherited is null)
                {
                    inherited = new(OriginKind.Input, function, function.Parameters.Count + slots.Count)
                    {
                        InputIndex = original.InputIndex,
                        Occurrence = original.Occurrence,
                        TargetSlot = original.TargetSlot,
                    };
                    slots.Add(inherited);
                }

                inputs[original.Slot] = inherited;
            }
        }

        var written = this.scopes[function].Origins; // A mark (UnboundOrigin).
        var names = HirTables.Symbol(definition)!.Schema?.Origins ?? [];
        for (var i = 0; i < names.Count; i++)
        {
            binders[names[i].Slot] = written?.GetValueOrDefault(names[i].Name) ??
                this.OriginAtom(function, OriginKind.Parameter, (written?.Count ?? 0) + names[i].Slot, names[i].Name);
        }
    }

    // SPEC 8.13.2, 6.4.1: the original's Origin names enter the header's scope, its relations become the header's own, and the header is bound again
    // under both. False where a part that bound states another contract (`incompatible`: two Origins that differ). `failed`: the first part that did
    // not bind, or that the original's failed one left without a counterpart, on which the header rests (SPEC 23.1.2): a Type argument before any other.
    private bool CompleteImplementationOrigins(FunctionKoto function, FunctionKoto definition, BoundType?[] arguments, BoundLength?[] lengths, out OriginContractFact? incompatible, out Koto? failed, BoundType? declaringType = null, BoundType? implementingType = null)
    {
        incompatible = null;
        failed = null;
        var originalDeclaration = this.originDeclarations.GetValueOrDefault(definition);
        var count = InputOriginCount(definition);
        var definitionOrigins = HirTables.Symbol(definition)!.Schema?.Origins ?? [];
        var inputs = this.originScratch.Rent(count);
        var binders = this.originScratch.Rent(definitionOrigins.Count);
        var patterns = this.RentTypes(definition.Parameters.Count);
        // PLAN G651 a2 (F2, BU-161; IMPL 21.3.2): the slot's Types form in a site frame at the implementation (an override, a specialization)
        // where none is open, so a Type past the limit formed there is refused at it.
        var site = this.OpenQuerySite(function);
        try
        {
            this.InheritOrigins(function, definition, binders.AsSpan(0, definitionOrigins.Count), inputs.AsSpan(0, count));
            var scope = this.scopes[function];
            var symbol = HirTables.Symbol(function)!;
            scope.Origins?.Clear(); // A name that the original lacks is unbound from here on.
            scope.ConstraintNames?.Clear();
            for (var i = 0; i < definitionOrigins.Count; i++)
            {
                // Omission affects spelling only. The original names remain visible to body annotations and clauses.
                (scope.Origins ??= new(StringComparer.Ordinal))[definitionOrigins[i].Name] = binders[definitionOrigins[i].Slot]!;
            }

            _ = this.BeginQuery(symbol, DeclQueryKind.InheritedContract);
            this.CompleteQuery(symbol, DeclQueryKind.InheritedContract);

            var inheritedDeclaration = this.OriginDeclarationFor(function);
            var forming = inheritedDeclaration.Forming;
            forming.Scope = scope;
            forming.State = 3;
            this.originStateVersion++;
            // A written implementation clause is a claim to check, never its own premise.
            // Rebuild the environment solely from the original before rebinding the header.
            forming.Replacements.Clear();
            forming.Relations.Clear();
            forming.Pending.Clear();
            if (originalDeclaration is not null)
            {
                foreach (var replacement in originalDeclaration.SubstitutionPairs)
                {
                    if (ReferenceEquals(replacement.Key.Binder, definition) && replacement.Key.Kind is OriginKind.Parameter or OriginKind.Input)
                    {
                        var from = BindContractOrigin(replacement.Key);
                        var to = BindContractOrigin(this.ResolveOrigin(replacement.Value, originalDeclaration));
                        if (!ReferenceEquals(from, to))
                        {
                            forming.Replacements[from] = to;
                            this.originStateVersion++;
                        }
                    }
                }

                foreach (var relation in originalDeclaration.Relations)
                {
                    forming.Relations.Add(relation with { Longer = BindContractOrigin(relation.Longer), Shorter = BindContractOrigin(relation.Shorter) });
                }
            }

            // What the first binding filed of its projections names that binding's Origins, as its obligations do (Reset): each part files them again.
            for (var i = this.projectionUses.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(FunctionSignatureOwner(this.projectionUses[i].Use), function))
                {
                    this.projectionUses.RemoveAt(i);
                }
            }

            for (var i = this.writtenProjections.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(this.writtenProjections[i].Signature, function))
                {
                    this.writtenProjections.RemoveAt(i);
                }
            }

            // The names in the Type arguments are looked up again as well; an override has none. An argument is bound for its slots, as the parts below: each
            // call gives those that its Type shows (SPEC 15.4.2), which the first binding has completed.
            forming.State = 1;
            for (var i = 0; i < arguments.Length; i++)
            {
                if (arguments[i] is { } called)
                {
                    var argument = function.GenericArguments[i];
                    Reset(argument);
                    if (this.BindType(argument, scope) is { } shown)
                    {
                        this.InheritPlaces(inheritedDeclaration, argument, -1, called, shown);
                    }
                    else
                    {
                        arguments[i] = null;
                        failed ??= argument;
                    }
                }
            }

            forming.State = 3;
            var valid = true;
            for (var i = 0; i < definition.Parameters.Count; i++)
            {
                var pattern = BindContractType(this.ParameterOf(new FnSig(definition), i)!);
                if (pattern is null)
                {
                    valid &= failed is not null;
                    continue;
                }

                if (implementingType is not null && i == HirTables.Symbol(definition)!.ReceiverIndex)
                {
                    // Only the receiver's core Self changes. Its public Origin is inherited unchanged.
                    pattern = this.types.Intern(BoundTypeKind.Semantics, null, pattern.Semantics, [implementingType], origin: pattern.Origin);
                }

                patterns[i] = pattern;
            }

            BoundType? result = null;
            if (HirTables.Symbol(definition)!.Type is not { } output)
            {
                failed ??= definition.ReturnType;
            }
            else if ((result = BindContractType(output)) is null)
            {
                valid &= failed is not null;
            }

            var projections = originalDeclaration is null ? default : originalDeclaration.ContractProjections;
            var subjects = this.RentTypes(projections.Length);
            try
            {
                var bound = 0;
                foreach (var (subject, contract) in projections)
                {
                    if (BindContractType(this.RewriteOrigins(subject, originalDeclaration!)) is { } inherited)
                    {
                        this.writtenProjections.Add((function, inherited, contract, function)); // Stated as the header's (StatesPremise).
                        subjects[bound++] = inherited;
                    }
                }

                forming.Restated = bound == 0 ? null : this.SignatureType(subjects.AsSpan(0, bound), null);
            }
            finally
            {
                this.typeScratch.Return(subjects, clearArray: true);
            }

            // Every preliminary Type, the result's too, goes before an input is bound again, and every part is bound before one is compared, so an Origin
            // that a header names through another input or through the result, a later one included, is that part's inherited one.
            for (var i = 0; i < definition.Parameters.Count; i++)
            {
                Reset(function.Parameters[i].Type);
            }

            if (function.ReturnType is { } returnSyntax)
            {
                Reset(returnSyntax);
            }

            forming.State = 1; // An omitted slot is pending, as in a declaration with clauses.
            for (var i = 0; i < definition.Parameters.Count; i++)
            {
                this.ParameterSymbol(function, i).Type = this.BindType(function.Parameters[i].Type, scope);
                if (this.ParameterSymbol(function, i).Type is { } written && patterns[i] is { } inherited)
                {
                    this.InheritPlaces(inheritedDeclaration, function.Parameters[i].Type, i, inherited, written);
                }

                InheritRepeats(definition.Parameters[i].Type, function.Parameters[i].Type, i);
            }

            symbol.Type = function.ReturnType is { } restated ? this.BindType(restated, scope) : BoundType.Unit;
            if (function.ReturnType is { } place && symbol.Type is { } writtenResult && result is not null)
            {
                this.InheritPlaces(inheritedDeclaration, place, -1, result, writtenResult);
                if (definition.ReturnType is { } original)
                {
                    InheritRepeats(original, place, -1);
                }
            }

            // SPEC 8.13.2: an Origin that a projection of the header leaves out and that the contract does not give is missing, each by itself. Those of a
            // Function Type are its own.
            for (var i = forming.Pending.Count - 1; i >= 0; i--)
            {
                var omitted = forming.Pending[i];
                if (omitted.Context.Projected && ReferenceEquals(FormationEnd(omitted.Use).Parent, function) && ReferenceEquals(this.ResolveOrigin(omitted.Origin, inheritedDeclaration), omitted.Origin))
                {
                    this.RecordAtOrdinal(omitted.Use, BindingRequirement.MissingOrigin, [new(ProblemFactKind.Related, this.FactSite(definition), 2)], (ushort)Math.Max(omitted.Slot, 0));
                    forming.Pending.RemoveAt(i);
                }
            }

            // A part held for a projection over a pending Origin (Withheld) is formed again with the Origins that its slots have now.
            this.CompletePendingOrigins(inheritedDeclaration);
            forming.State = 1;
            for (var i = 0; i < definition.Parameters.Count; i++)
            {
                FormHeld(function.Parameters[i].Type, this.ParameterSymbol(function, i).Type);
            }

            FormHeld(function.ReturnType, symbol.Type);
            this.RewriteDeclaredTypes(inheritedDeclaration);
            forming.State = 3;
            symbol.Type = function.ReturnType is null ? BoundType.Unit : HirTables.TypeOf(function.ReturnType);
            for (var i = 0; i < definition.Parameters.Count; i++)
            {
                var syntax = function.Parameters[i].Type;
                var actual = HirTables.TypeOf(syntax);
                this.ParameterSymbol(function, i).Type = actual;
                // SPEC 15.3.7, 5.7: an input's Type is the required one (a raw layer states no Origin, so no two differ by one). R7-C3 (design §3, J3;
                // C-f2's third comparison): the parameter keeps its Type as bound.
                if (actual is null)
                {
                    failed ??= syntax;
                }
                else if (patterns[i] is { } pattern)
                {
                    valid &= this.RestatesContract(syntax, function, definition, scope, pattern, actual, i, ref incompatible);
                }
            }

            if (symbol.Type is not { } actualResult)
            {
                failed ??= function.ReturnType;
            }
            else if (result is not null)
            {
                valid &= this.RestatesContract(function.ReturnType ?? function, function, definition, scope, result, actualResult, -1, ref incompatible);
            }

            // SPEC 15.3.4: an Origin that only a Constraint of the original's declares is in scope in the clauses and the body, but is no name of the
            // header: ConstraintNames tells the lookup (OriginTargetOf). It enters in the header's terms as what the original's relations fixed, or as
            // the quantified one.
            if (originalDeclaration is not null)
            {
                foreach (var (name, declared) in originalDeclaration.DeclaredNames)
                {
                    if (this.RefusalOf(declared) is null && this.DeclaredOrigin(declared, this.scopes[definition]) is { } origin)
                    {
                        (scope.Origins ??= new(StringComparer.Ordinal))[name] = BindContractOrigin(origin);
                        _ = (scope.ConstraintNames ??= new(StringComparer.Ordinal)).Add(name);
                    }
                }
            }

            var clauses = OriginClauses.Get(function);
            for (var i = 0; i < clauses.Count; i++)
            {
                var clause = clauses[i];
                var a = this.BindOrigin(clause.Left, scope);
                var b = this.BindOrigin(clause.Right, scope);
                if (IsRecovery(clause, out _) || a is null || b is null)
                {
                    this.FailOriginClause(this.OriginDeclarationFor(function), clause, a, b);
                    failed ??= clause;
                }
                else if (!this.ClaimHolds(a, b, function) || (clause.IsEquality && !this.ClaimHolds(b, a, function)))
                {
                    incompatible ??= new(clause, new(ComparisonFailureKind.Clause), a, b, clause.IsEquality, Required: definition);
                    valid = false;
                }
            }

            return valid;
        }
        finally
        {
            this.originScratch.Return(binders, clearArray: true);
            this.originScratch.Return(inputs, clearArray: true);
            this.typeScratch.Return(patterns, clearArray: true);
            this.CloseQuerySite(site);
        }

        // The definition's Type slots, Origins and inputs in one pass (PLAN G457), then the declaring Type's slots.
        BoundType? BindContractType(BoundType type)
            => this.SubstituteType(type, definition, arguments, lengths, binders.AsSpan(0, definitionOrigins.Count), inputs.AsSpan(0, count)) is { } substituted &&
                this.MemberType(substituted, declaringType) is { } member ? this.ContractType(member, this.scopes[function]) : null;

        BoundOrigin BindContractOrigin(BoundOrigin origin)
            => this.SubstituteStoredOrigin(this.AtCall(origin, declaringType), definition, binders.AsSpan(0, definitionOrigins.Count), inputs.AsSpan(0, count));

        // SPEC 8.13.2: a projection that the header writes where the original writes the same one but for its Origins, by the same way down the two written
        // Types, repeats it: the original's receiver and Contract reference give what the repeat leaves out, an Origin that no Type shows included.
        void InheritRepeats(Koto original, Koto written, int index)
        {
            (original, written) = (Normalized(original), Normalized(written));
            var (from, to) = (ProjectionOf(original), ProjectionOf(written));
            if (from is null && to is null)
            {
                for (var i = 1; original is not FunctionTypeKoto && i <= Math.Min(original.TypeComponentCount, written.TypeComponentCount); i++)
                {
                    InheritRepeats(original.TypeComponent(original.TypeComponentCount - i), written.TypeComponent(written.TypeComponentCount - i), index); // `X?` is `Option<X>`.
                }

                return;
            }

            if (from is null || to is null || !ReferenceEquals(from.Symbol, to.Symbol) ||
                BindContractType(from.Components[0]) is not { } receiver || BindContractType(from.Components[1]) is not { } reference ||
                !this.types.SameExceptOrigins(receiver, to.Components[0]) || !this.types.SameExceptOrigins(reference, to.Components[1]))
            {
                return; // No projection on one side, or another one: nothing in it stands at one place with a part of the original's.
            }

            var declaration = this.OriginDeclarationFor(function);
            this.InheritPlaces(declaration, written, index, receiver, to.Components[0]);
            this.InheritPlaces(declaration, written, index, reference, to.Components[1]);
            var ((subject, asked), (repeated, named)) = (PartsOf(original), PartsOf(written));
            InheritRepeats(subject, repeated, index);
            if (asked is not null && named is not null)
            {
                InheritRepeats(asked, named, index);
            }
        }

        // The receiver of a projection and the Contract reference, if it is written: `X.(D).Item` and `X.Item` have the one receiver X.
        static (Koto Receiver, Koto? Reference) PartsOf(Koto projection)
        {
            var left = Normalized(((MemberAccessKoto)projection).Left);
            return left is MemberAccessKoto { Right: ParenthesizedTypeKoto contract } qualified ? (qualified.Left, contract) : (left, null);
        }

        // A projection's Type before it is resolved, which its name holds (FormAssociatedProjection).
        static BoundType? ProjectionOf(Koto syntax)
            => syntax is MemberAccessKoto member && HirTables.TypeOf(member.Right) is { Kind: BoundTypeKind.AssociatedProjection } projection ? projection : null;

        static Koto Normalized(Koto syntax)
        {
            while ((TypeKoto.TransparentInner(syntax) ?? (syntax is SyntaxFormKoto { Akind: KotoKind.RootName, Operands: [{ } rooted] } ? rooted : null)) is { } inner)
            {
                syntax = inner;
            }

            return syntax;
        }

        void FormHeld(Koto? syntax, BoundType? formed)
        {
            if (Withheld(syntax, formed))
            {
                _ = this.BindType(syntax!, this.scopes[function]);
            }
        }

        void Reset(Koto syntax)
        {
            // Preliminary elision is only a structural probe. Its obligations
            // mention different binders and must be regenerated with the inherited
            // contract, including obligations on explicitly written annotations.
            for (var i = this.obligations.Count - 1; i >= 0; i--)
            {
                for (var use = this.obligations[i].Use; use is not null && use is not FunctionKoto; use = use.Parent)
                {
                    if (ReferenceEquals(use, syntax))
                    {
                        this.obligationSet.Remove(new(this.obligations[i]));
                        this.obligations.RemoveAt(i);
                        break;
                    }
                }
            }

            var visitor = this.propertyTypeVisitor ??= new(this);
            var start = visitor.Snapshots.Count;
            visitor.Visit(syntax);
            for (var i = start; i < visitor.Snapshots.Count; i++)
            {
                // The pass refused a declared name before any binding (DeclaresNone); no binding records it again.
                var saved = visitor.Snapshots[i];
                if (saved.Node is IdentifierNameKoto && EntryKindOf(saved.Node) == OriginEntryKind.Declaration)
                {
                    HirTables.WriteState(saved.Node, saved.State);
                    this.RestoreProblems(saved.Node, saved.Problems);
                }
            }

            // These preliminary signatures supplied only input structure. Retain
            // the newly completed contract instead of restoring old elision.
            visitor.Snapshots.RemoveRange(start, visitor.Snapshots.Count - start);
        }
    }

    // SPEC 15.3.7, 23.1.2 (DECISIONS Q13 rule W; PLAN G739): an implementation's claim is proven from the original's environment, or
    // holds by an end that rests on a failed part of the original (HoldsResting), which gives no evidence against it.
    private bool ClaimHolds(BoundOrigin longer, BoundOrigin shorter, FunctionKoto function)
        => this.ProvesOriginOutlives(longer, shorter, function, this.formingBody) || this.HoldsResting(longer, shorter, BorrowPattern.None, new ProofLeaf(this, function, this.formingBody, default));
}
