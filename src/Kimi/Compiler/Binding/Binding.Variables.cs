// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// The binding of a variable declaration: a local, a Field or a Property with its initializer and accessor bodies.

using System.Diagnostics;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private BoundType? BindVariable(VariableKoto variable, BindingScope scope)
    {
        // A variable is checked in its own frame, also when a use binds it first (BindReference), and a local in its declaring body
        // (FormingBodyOf; PLAN G1369), also when a use, a capture or a nested header binds it first. A Closure body's local reads its
        // literal's environment (BodyEnvironment, which forms it when the local comes first; PLAN G230-H (i)). Where it is not ready,
        // the demand cannot form the declaration before its evaluating construct binds (F's G230H-6, Q-B's class): it rests with no
        // record and no read, the local stays unbound, and its statement binds it.
        var frame = this.BeginConsultation(variable);
        var body = this.FormingBodyOf(variable);
        var environment = this.BodyEnvironment(body, out _);
        if (environment == DeclState.NotStarted)
        {
            this.DropConsultation(frame);
            return null;
        }

        this.StateAround(variable); // SPEC 15.6.1: a body that a declaration demands early assumes the clauses of the signatures around it.
        BoundType? type;
        // What a declaration that a later clause demands demands itself, a callee's header, is no part of that clause's step (ClausesOpen).
        var (saved, later) = (this.EnterBody(body), this.bindingLaterClauses);
        this.bindingLaterClauses = false;
        try
        {
            type = this.BindVariableCore(variable, scope);
        }
        finally
        {
            (this.formingBody, this.bindingLaterClauses) = (saved, later);
        }

        this.EndConsultation(variable, frame);
        this.Consulted(variable);
        return type;
    }

    // A stored Property's parts, bound with the bodies (BindContainedDeclarations, a conformance block's walk), never with its Type (PLAN
    // G2426: no body binds before the formations are published): the bodies its header left and its accessors' bodies.
    private void BindStoredParts(Koto member, BindingScope scope)
    {
        if (member is PropertyKoto property && HirTables.Symbol(property)?.Property is { IsStored: true })
        {
            this.BindPropertyParts(property, scope);
        }
    }

    // SPEC 23.1.2 (DECISIONS G52-1): a Property's verdict, stored or computed, reads no binding result of its accessors (its Type is its
    // header's or its initializer's, SPEC 11.4, 11.6), nor of the bodies its header left (G812 ruling 174, SPEC 10.5, 10.5.4), so they
    // are bound outside its frame, as a container's declarations are (BindContainedDeclarations).
    private void BindPropertyParts(PropertyKoto property, BindingScope scope)
    {
        var consultation = this.SuspendConsultation();
        try
        {
            this.BindLeftBodies(HirTables.Symbol(property)!.Property!);
            for (var i = 0; i < property.Accessors.Count; i++)
            {
                this.BindNode(property.Accessors[i], scope);
            }
        }
        finally
        {
            this.ResumeConsultation(consultation);
        }
    }

    // SPEC 8.2.3: a local's Type from its annotation, one Type in the premises of the scope that declares it, whoever asks: the local's own binding
    // or a name of it.
    private BoundType? WrittenLocalType(Koto annotation, BindingScope scope)
        => this.BindType(annotation, scope) is { } written ? this.ClassForm(written, scope, out _) : null;

    private BoundType? BindVariableCore(VariableKoto variable, BindingScope scope)
    {
        if (variable is PropertyKoto)
        {
            HirTables.WriteHolderWrite(variable, false); // SPEC 5.7: each binding writes the fact, false until its judgment (JudgeHolderWrite).
        }

        var symbol = this.symbols[variable];
        if (variable.InitializerKoto is NoInitKoto directive && !this.CheckNoInitDeclaration(directive, variable))
        {
            return this.CompleteDependent(variable, directive);
        }

        // The Variable kind's re-entry rule (Binding.DeclQuery; SPEC 9): pending, withdrawn where the interrupted binding completes the declaration.
        if (this.BeginQuery(symbol, DeclQueryKind.Variable) == DeclState.Running)
        {
            return this.RecordPending(variable, BindingFailure.Cycle, []);
        }

        // SPEC 11.6, 23.1.2 (DECISIONS BU-105; G812 rulings 173, 174): a header whose query failed (Error, its re-entry's cycle) is final in
        // the pass, even where the computation the re-entry interrupted formed its Type: the declaration rests at that record and records
        // nothing more but its case bound (CheckCaseBound: the count reads the binders, not the header; SPEC 8.15.2, 23.1.2); its Type
        // stays the header's and it is not completed, while its parts are still bound (the initializer, the bodies its header left
        // and the accessor bodies), so their independent records stay visible.
        var rests = false;
        var signaturesWait = false;
        if (symbol.Property is not null)
        {
            this.BindHeader(symbol);
            rests = this.QueryRecord(symbol, DeclQueryKind.Signature) is not null;
            signaturesWait = SignaturesWaitForType(symbol.Property); // The header left them to the publication below.
            this.CheckCaseBound(variable);
        }

        // The rows the declaration forms from here on, before any part of it is bound: an array hole's elements' (InferArrayAnnotation) and its
        // initializer's written set Types' (BindOriginSetTypes; SPEC 15.4.4) among them. Its initializer's close (ResolveInitializerOrigins) and
        // its block (RecordReplacedRows) read them.
        var begin = this.obligations.Count;
        if (symbol.Kind == BindingSymbolKind.Local && variable.TypeKoto is { } annotation && variable.InitializerKoto is { } arrayInitializer and not NoInitKoto)
        {
            this.InferArrayAnnotation(annotation, arrayInitializer, scope);
        }

        var originDeclaration = this.BeginOriginDeclaration(variable, scope);
        var declared = symbol.Property is not null ? symbol.Type : variable.TypeKoto is { } type ? this.WrittenLocalType(type, scope) : null;
        if (originDeclaration is not null)
        {
            this.BindOriginSetTypes(originDeclaration, scope);
            this.CompleteOriginDeclaration(originDeclaration);
            declared = (variable.TypeKoto is { } written ? this.WrittenLocalType(written, scope) : null) ?? declared; // Its regions are its clauses'.
        }

        if (declared is not null)
        {
            this.LocalInputRows(declared, variable); // Before the initializer's fit records a bound on one (SPEC 15.3.4).
        }

        // A Property's initializer and its fit are its initializer's body (SPEC 11.8, 6.3.3; DECISIONS R4-M101 E1, E4); a local's are
        // its declaring body, which BindVariable entered. The local's region slots are numbered once, in binding order: the slots its
        // equalities fix first (FixedRegions, whoever completed the declaration), then the Origins its initializer infers
        // (ResolveInitializerOrigins), then its Type's (InferLocalOrigins, LocalBorrowType; SPEC 15.3.6).
        var slot = -1 - FixedRegions(this.originDeclarations.GetValueOrDefault(variable));
        // SPEC 5.7 Writing a Field (h31; DECISIONS R7-M195): a Field's initializer writes its owning raw layers, so it binds and fits at
        // their `raw/T` (ReadHolder) and its write is judged on the declaration (JudgeHolderWrite); the Field's Type stays.
        var holder = symbol.Property is not null && declared is not null && this.HoldsHolder(declared) ? declared : null;
        var fitted = holder is null ? null : this.ReadHolder(holder);
        var saved = this.EnterBody(symbol.Property is null ? this.formingBody : InitializerBody(symbol));
        BoundType? inferred;
        try
        {
            inferred = variable.InitializerKoto is { } initializer ? this.BindExpected(initializer, scope, fitted ?? declared, variable.TypeKoto) : null;
            // SPEC 15.3.2, 11.6 (StoredInitializerType): an inferred stored Type the header did not publish, because the header rested, its
            // query failed, or its own check failed the initializer. The last is load-bearing: a failed node keeps its Type, so BindExpected
            // returns the region's Type again, which `declared ?? inferred` below would publish; asked again, the same record is kept once.
            if (symbol.Property is not null && variable.TypeKoto is null && declared is null && variable.InitializerKoto is { } stored)
            {
                inferred = this.StoredInitializerType(stored, inferred);
            }

            this.AbandonQuery(symbol, DeclQueryKind.Variable); // The initializer is bound: in a valid program nothing past it re-enters the binding (the Variable row).
            if (inferred is not null && this.initializerOrigins.TryGetValue(variable, out var initializerOrigins) && !initializerOrigins.Resolves)
            {
                // SPEC 15.4.4: finish all initializer acquisition bounds before checking the local's fixed Type.
                inferred = this.ResolveInitializerOrigins(inferred, initializerOrigins, variable, scope, begin, ref slot);
            }

            // PLAN G2166: with no Type from its initializer (it failed or rests), the local's omitted Origins rest on that initializer
            // (InferLocalOrigins).
            if (symbol.Kind == BindingSymbolKind.Local && declared is not null && variable.InitializerKoto is not null)
            {
                declared = this.InferLocalOrigins(declared, inferred, variable, scope, slot);
            }

            if (symbol.Kind == BindingSymbolKind.Local)
            {
                this.HandOmittedBounds(variable); // SPEC 15.4.4: both of its declarations are resolved.
            }

            // The misfit fails the node that delivers the value: a Property's initializer, as a body's delivering node does (a return
            // jump, an expression body, an accessor body: BindAccessorBody), so the Property keeps its Type (SPEC 11.6, 23.1.2); a local's
            // declaration, the statement of the body that binds it.
            if ((fitted ?? declared) is { } target && inferred is not null && !this.CheckTypeUse(inferred, target, variable, OriginVariance.Covariant, out var failure))
            {
                var value = variable.InitializerKoto ?? variable;
                this.FailMismatch(symbol.Property is null ? variable : value, value, inferred, target, failure);
            }

            if (holder is not null && variable.InitializerKoto is { } written)
            {
                this.JudgeHolderWrite(holder, written, variable);
            }

            // The declaration block, in the local's declaring body (SPEC 15.4.4): an annotation's rows are formed at its declaration, over
            // the Type it resolved; then the declaration's own relations join its regions, its annotation's and its initializer's, it fixes
            // them before a later mint (LocalBorrowType) reads them, and the own rows that waited for them are formed.
            if (symbol.Kind == BindingSymbolKind.Local)
            {
                if (variable.TypeKoto is { } occurrence)
                {
                    this.RetainLocalWellFormedness(variable); // SPEC 15.6.1: its layers' well-formedness, at each site its annotation's layers published.
                    if (declared is not null)
                    {
                        this.AddTypeClauseObligations(declared, occurrence); // SPEC 15.3.3: the Type's clauses at this use.
                    }
                }

                this.RecordReplacedRows(begin); // SPEC 15.3.6, 15.4.4: its rows over the Origins that became its regions.
                this.FixDeclaredRegions(variable); // SPEC 15.3.6: the declaration fixes its regions.
                this.AddOwnAtomRows();
            }
        }
        finally
        {
            this.LeaveBody(saved);
        }

        if (symbol.Kind == BindingSymbolKind.Local && variable.TypeKoto is null && declared is null && inferred is not null)
        {
            declared = this.FormInferredType(this.LocalBorrowType(inferred, variable, variable.InitializerKoto!, slot), variable, variable.InitializerKoto!, inferred);
        }

        // An unavailable written Type cannot be replaced by the initializer's Type.
        symbol.Type = variable.TypeKoto is null && !rests ? declared ?? inferred : declared;
        Debug.Assert(symbol.Type is null || !this.NamesReplacedOrigin(symbol.Type, variable), "A local's Type names an Origin that the local's declaration replaced (InferLocalOrigins).");
        HirTables.WriteSymbol(variable.NameKoto, symbol);
        _ = symbol.Type is { } named ? Complete(variable.NameKoto, named) : this.CompleteUntyped(variable.NameKoto, variable.TypeKoto, variable.InitializerKoto);
        if (variable is PropertyKoto property)
        {
            // The accessor signatures the header left wait for the Type (SignaturesWaitForType) and are bound outside the Property's frame
            // (BindPropertyParts' reason); its parts are bound here for a computed Property, and with the bodies for a stored one
            // (BindStoredParts, PLAN G2426: a stored Property's Type may be bound before the formations are published).
            var consultation = this.SuspendConsultation();
            try
            {
                if (signaturesWait)
                {
                    this.BindAccessorSignatures(symbol.Property!);
                }
            }
            finally
            {
                this.ResumeConsultation(consultation);
            }

            if (!symbol.Property!.IsStored)
            {
                this.BindPropertyParts(property, scope);
            }
        }

        if (symbol.Type is null && variable.BindingFailure == BindingFailure.None)
        {
            if (variable.TypeKoto is { } written)
            {
                // A property's written Type is bound with its header; the variable consulted it all the same.
                this.Consulted(written);
            }

            this.RecordPending(variable, BindingFailure.MissingType, []);
        }

        return rests ? null : symbol.Type is { } formed ? Complete(variable, formed) : this.CompleteUntyped(variable, variable.TypeKoto, variable.InitializerKoto);
    }
}
