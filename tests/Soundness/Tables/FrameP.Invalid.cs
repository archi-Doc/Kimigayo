// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Soundness;

// What SPEC excludes: rows whose closed twin is invalid, so that a rejected open twin would say nothing. The open twin is invalid as well, and a run
// tries some of both. The other combinations that ask nothing, in which each fitting Type proves the relation, are computed (Weakening). What the
// writer has no text for stands in TwinWriter.Refused, not here.
internal static partial class FrameP
{
    /// <summary>The exclusions, each with SPEC's reason why the closed twin is invalid. A run checks some combinations of each.</summary>
    internal static readonly Exclusion[] Invalid =
    [
        new("evidence:default use:requirement,selfRequirement,conformance,conformanceGeneric", "8.4.2: a requirement has no defaults; a call through it supplies every argument"),
        new("evidence:default use:itemValue,erasedValue,parameterValue,signatureParameter,selfSolved,functionReference,#closure", "7.2.2, 7.7.1: a function value and an anonymous function have no defaults; their calls supply every parameter"),
        new("use:defaultArgument evidence:place", "7.2.3: a default cannot Move a preceding parameter, here w1, which is Non-Copy: only Parts that hold a Function Type have a weakened Type here"),
        new("use:defaultArgument route:erasedSink", "7.2.3: a default cannot Move a preceding parameter, here k0"),
        new("use:defaultArgument caller:abstract", "7.2.3: a default cannot Move a preceding parameter, here o of the Type T"),
        new("use:defaultArgument lent:fixed source:!#lentT", "7.2.3: a default's result cannot keep a Reborrow of a preceding exclusive borrow"),
        new("position:captured use:closureInPlace,closureFromLocal", "7.7.4: the captured carrier stores b and e, so the Closure's environment is not Owned and it converts to no Function Type"),
        new("use:closureInPlace,closureFromLocal caller:generic,pair,abstract", "7.7.4, 15.2.3, the owner's O-786 (B): an inherited instantiation belongs to the Closure's complete environment, used or not, so it is not Owned"),
        new("evidence:slotOfClosureInput,slotOfConstructor caller:generic,pair,abstract", "the same: the header's Closure converts to a Function Type in a generic function"),
        new("evidence:slotOfClosureInput,slotOfConstructor use:requirement", "the same: the caller is generic over the requirement's Type"),
        new("source:#lentT use:erasedValue,parameterValue,functionReference,selfSolved", "7.7.4, 15.2.3: a Function Item whose bound argument stores b is not Owned, so it converts to no Function Type"),
        new("use:#compare evidence:callResult,annotatedLet,inferredLet,#slot", "15.3.7: the call goes through the required side, whose input is the weakened Type, and a carrier at the contract's Origins does not fit that one"),
        new("lent:omitted use:#closure source:!#lentT", "15.3.4: an omitted Origin of an anonymous function's parameter is each call's own, and none of those outlives the caller's e"),
        new("evidence:slotOfParameterInput,slotOfArrayElement source:heldResult,heldInput", "15.3.4: a nested signature introduces no Origin, and zero7, the function behind the parameter, has no other input that names a"),
        new("position:field parts:functionResult", "15.3.4, 15.6.1: a nested signature's result is judged where it stands, here in the struct Fh, which states no relation"),
        new("source:projectionOfPair route:closureBody", "7.7.3: the requirement low takes the lent value itself, and a Closure that moves its capture is not called through c9"),
    ];
}
