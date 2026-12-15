// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Soundness;

// The shapes that earlier attacks and reviews found by hand, as combinations: the tables must stay able to write each of them.
internal static partial class FrameP
{
    /// <summary>A PLAN row and the coordinates of the shapes that belong to it; an axis that is not named takes its simplest row.</summary>
    internal static readonly (string Row, string[] Coordinates)[] Recall =
    [
        ("G2145", [
            "source=abstractPairLayer",
            "source=abstractPairLayer route=stored",
            "source=abstractPairLayer use=signatureParameter caller=abstract",
            "source=abstractPairLayer position=result use=signatureParameter caller=abstract",
            "source=abstractPairLayer use=closureCall caller=abstract",
        ]),
        ("G2134", [
            "source=abstractT position=result caller=abstract",
            "source=abstractT use=initGeneric caller=abstract",
            "source=abstractT position=result use=itemValue caller=abstract",
            "source=abstractT caller=abstract",
            "source=abstractT caller=abstract route=stored",
            "source=abstractT caller=abstract route=closureBody",
            "source=abstractT caller=abstract route=inStruct",
            "source=abstractT caller=abstract route=pushed",
        ]),
        ("G2138", [
            "source=fieldConditionAbstract",
            "source=fieldConditionAbstract caller=abstract",
            "source=fieldConditionAbstract route=stored",
            "source=fieldConditionAbstract use=itemValue",
        ]),
        ("G269", [
            "source=heldResult",
            "source=heldInput",
            "source=heldInput parts=optionInTuple",
            "source=heldInput use=method",
            "source=heldInput evidence=default",
            "source=heldInput parts=array",
            "source=heldInput parts=structArgument",
            "source=heldInput evidence=callResult",
            "source=heldInput use=parameterValue",
            "source=heldInput use=erasedValue",
            "source=heldInput use=closureCall",
            "source=heldResult use=functionReference",
            "source=heldInput evidence=place route=stored",
            "source=heldResult evidence=place route=stored",
        ]),
        ("O-757", [
            "source=baseConditionAbstract",
            "source=baseConditionAbstract caller=abstract",
            "source=abstractT use=selfRequirement caller=abstract",
            "source=abstractT use=selfRequirement",
        ]),
        ("G2223", [
            "source=typeClause position=result use=functionReference lent=fixed route=stored",
            "source=typeClause position=result use=functionReference route=stored",
            "source=typeClause position=resultInner use=functionReference lent=fixed route=stored",
            "source=typeClause position=result use=conformance lent=fixed route=stored",
        ]),
        ("G2224", [
            "use=closureInPlace",
            "use=closureFromLocal",
        ]),
        ("G2229", ["position=result use=getter"]),
        ("G2228", [
            "parts=contraArgument evidence=place lent=fixed route=stored",
            "source=heldInput parts=contraArgument evidence=place lent=fixed route=stored",
            "use=functionReference lent=fixed parts=contraArgument",
            "use=conformance lent=fixed parts=contraArgument",
            "source=abstractT parts=contraArgument evidence=place caller=abstract route=stored",
            "source=abstractT position=result use=conformanceGeneric route=stored",
        ]),
        ("G2225", [
            "route=stored evidence=slotOfClosureInput",
            "route=stored evidence=slotOfBoundInput",
            "route=stored evidence=slotOfConstructor",
            "route=stored evidence=slotOfParameterInput",
            "route=stored evidence=slotOfArrayElement",
            "route=stored evidence=slotOfResult",
            "evidence=slotOfResult",
        ]),
        ("G2226", ["source=typeClause position=result use=itemValue lent=fixed route=stored"]),
        ("G2227", [
            "source=abstractProjection position=result route=stored",
            "source=abstractProjection route=stored",
            "source=projectionOfPair route=stored evidence=callResult",
            "source=projectionOfPair position=result route=stored",
        ]),
        ("G2234", [
            "position=result use=selfSolved lent=omitted route=stored",
            "position=result use=selfSolved route=stored",
            "source=typeClause position=result use=selfSolved route=stored",
        ]),
        ("G2264", [
            "source=projectionArgument lent=omitted",
            "source=projectionArgument position=result lent=omitted",
            "source=projectionArgument lent=omitted route=stored",
        ]),
        ("G1084", ["source=ownClause position=clause use=functionReference"]),
    ];
}
