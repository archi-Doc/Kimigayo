// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Soundness;

// What the writer has no text for. A row never loses its meaning silently: where a text has no place for what another row states, the pair is refused
// here, so that no combination asks for it, and a run prints how many pairs of rows that leaves out. A refusal is a gap of the tables, not a rule of
// SPEC: a text with the place, or a new row, removes it.
internal sealed partial class TwinWriter
{
    /// <summary>The combinations that the writer does not write.</summary>
    internal static readonly Exclusion[] Refused =
    [
        // Axes that do not always apply: there the row is "-".
        new("source:#layered layer:-", "its Type needs a Layer"),
        new("source:!#layered layer:*", "its Type has its own layer, or it has none"),
        new("position:#type parts:-", "its Type needs Parts"),
        new("position:!#type parts:*", "it writes no Type of the tables"),
        new("position:input,field evidence:-", "its input needs an argument"),
        new("position:!input,field evidence:*", "no input of the tables states the relation there"),
        new("source:ownClause position:!#clause", "the Source is the clause of a declaration and no Type"),
        new("source:!ownClause position:#clause", "the Position is a clause and holds no Type"),

        // Texts that write one form alone.
        new("position:receiver use:!method", "only a method's text has a receiver of its own"),
        new("position:receiver source:!slotCo", "the receiver's struct has the one slot a, covariant"),
        new("position:receiver layer:!ref", "the receiver is ref/Self"),
        new("position:container use:!$(pick)", "that use declares its own container, or none"),
        new("use:getter position:!result,resultInner", "a Property states its relation in its Type"),
        new("use:getter,selfRequirement route:!returned", "its declaration returns the lent borrow itself"),
        new("use:selfRequirement source:!abstractT", "Lend writes its own input Option<ref{x}/Self>"),
        new("use:selfRequirement layer:!ref", "the same"),
        new("use:selfRequirement parts:!option", "the same"),
        new("evidence:#slot parts:!option", "the function gives an Option of its slot"),
        new("evidence:#slot position:!input", "the slot is the layered Type, not a struct with a Field of it"),
        new("position:#clause use:erasedValue", "beside a clause its written Function Type is that of functionReference"),
        new("lent:perCall use:!functionReference", "only a written Function Type on the required side can leave the Origin to each call"),
        new("use:#genericOnly source:!#generic layer:-,ref,uniq,objref,objuniq", "without a Type parameter its text is that of the use without one"),

        // A part of the contract without a place in the text.
        new("source:#generic use:!$(gen),selfRequirement,#closure", "the declaration's text has no Type parameters"),
        new("layer:#binder use:!$(gen)", "the same"),
        new("position:constraint use:!$(gen)", "the same"),
        new("source:#generic use:#closure,signatureParameter caller:!abstract", "the lender has no Type parameters, and the caller has none to name"),
        new("source:projectionOfPair use:#closure,signatureParameter", "the lender has no Type parameters, and the caller's is the pair, not the Type that the projection starts from"),
        new("layer:#binder use:signatureParameter", "the function behind the parameter is concrete"),
        new("position:field source:#generic", "the struct Fh has no Type parameters"),
        new("position:field layer:#binder", "the same"),
        new("position:field use:#closure", "not written yet: braces could name the slots of Fh there"),
        new("source:#slots use:#closure", "not written yet: braces could name the Type's slots there"),
        new("source:#slots evidence:#slot evidence:!slotOfResult", "the same"),
        new("source:heldResult,heldInput evidence:slotOfParameterInput,slotOfArrayElement", "not drawn yet: a stands inside the Function Type of zero7's input (15.3.4)"),
        new("position:clause use:!$(cls),$(rel),$(dcls)", "the lender's text has no clauses"),
        new("position:#result use:!$(res),$(cresc),getter", "the lender's text has no result"),
        new("position:captured use:!$(caps)", "the lender's text has no captures"),

        // Names that do not reach.
        new("position:constraint use:$(ptypes),$(rptypes),$(rpar),initGeneric", "a written Function Type, a requirement or the struct of a constructor would have to name C0 or the Origins of its Constraint"),
        new("position:constraint use:itemValue", "the Item would need C0 as a written argument"),
        new("position:constraint use:defaultArgument", "a header stands before the local c7"),
        new("position:constraint caller:abstract", "the call writes T as its one argument"),
        new("use:defaultArgument evidence:annotatedLet,inferredLet,#slot", "a header stands before the local w1"),
        new("use:$(anames),$(abody) evidence:place,join,annotatedLet,inferredLet,#slot", "the call stands in app, which has only the lender's inputs"),
        new("source:projectionOfPair evidence:slotOfParameterInput,slotOfArrayElement", "the named function would need the caller's pair"),
        new("caller:abstract evidence:slotOfResult", "the named function would need the caller's T"),
        new("lent:omitted position:container,receiver", "the clause or the receiver speaks of the slots a and z, not of the parameters' own Origins"),
        new("lent:omitted use:init,initGeneric,drop,getter,selfRequirement", "the declaration speaks of its struct's slots, or of Lend's own names"),
        new("lent:omitted use:#closure source:#lentT", "an anonymous function's header names the caller's Origins, so the input q9 would state nothing"),
        new("lent:omitted use:signatureParameter source:#lentT", "the concrete lender's input is a struct, which gives no Origin of its own name"),
        new("evidence:default use:drop", "the struct's Fields hold the inputs of its constructor"),

        // The Route's value.
        new("route:#store use:#needsR", "the text needs the Route's value"),
        new("route:!#store use:#needsStore", "the text gives no value"),

        // Type parameters of the caller.
        new("caller:abstract source:!#lentT", "the Source has no Type parameter to keep, or none that the lent value has"),
        new("caller:abstract source:abstractProjection", "the frame could not infer T, which only its projection reaches"),
        new("caller:abstract layer:#binder", "the caller has one Type parameter"),
        new("caller:abstract lent:fixed", "the lent value is a T, so the caller has no borrow of its own to fix"),
        new("caller:!abstract source:projectionOfPair", "its argument names the pair s/U of the caller"),
    ];
}
