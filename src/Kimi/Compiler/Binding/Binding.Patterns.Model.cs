// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

#pragma warning disable SA1402, CS1591 // Shared Pattern metadata.

public enum BoundPatternKind : byte
{
    /// <summary>A leaf that tests, selects and binds nothing: its Pattern failed with its own record, a payload Pattern of its Case was not
    /// read, or it rests on the failed Subject (<see cref="BoundPattern.MatchedType"/> null; SPEC 14.8.1, 23.1.2). Every other position
    /// is buildable: a Case position has a child for each payload of its selected Case, whose Type was read at the position, and a Tuple
    /// position one for each element; a position whose Subject Type is refuted (BindMatch's reading or its late recheck) keeps its kind
    /// and its test.</summary>
    Invalid,
    Wildcard,
    Binding,
    Unit,
    Literal,
    Case,
    Tuple,

    /// <summary>The object handle that a checked cast tests (SPEC 13.6.5), in the place where the operand stands; its one child is the Binding
    /// of the name, which takes the object where the test holds. Never a written Pattern.</summary>
    Cast,
}

public enum PatternAcquisition : byte
{
    None,
    Copy,
    Borrow,
    Move,
}

public enum PatternAccessMode : byte
{
    Owned,
    Shared,
    Exclusive,
}

/// <summary>SPEC 15.1.6: the acquisition of a match or for Subject, fixed by its outermost written operation.</summary>
public enum SubjectMode : byte
{
    Shared,
    Exclusive,
    ByValue,
}

public enum PatternLiteralKind : byte
{
    None,
    Integer,
    Boolean,
    Character,
    String,
}

/// <summary>A Literal Pattern's constant (SPEC 14.8.1). Bits is an Integer's value in its Type's N-bit sign-extended form, the one
/// encoding of an Integer constant (Binding.TryIntegerLiteral, as Folded; a generic literal's value, every instance's payload), a
/// Boolean's 0 or 1, or a Character's scalar value.</summary>
public readonly record struct PatternLiteral(PatternLiteralKind Kind, Int128 Bits = default, string? Text = null);

/// <summary>A preorder position; direct children are walked by advancing to each child's End. A position selects the referent of
/// <see cref="ImplicitFollows"/> safe value-reference layers of its matched Type (SPEC 14.8.1, 13.5.5: a structural position every
/// layer that lacks its structure, a Binding reached with owned access the qualifying pair layer it would otherwise take by value),
/// <see cref="AccessMode"/> is the access its path grants to the selected value, and <see cref="OwnedPart"/> whether that value may
/// lie in the owned Subject or iteration item: its path passed only pair layers admitting owner, whose owner case selects the
/// Place itself (SPEC 15.1.6 "a part of an owned Subject or iteration item", 13.5.5). <see cref="SelectedType"/> is the Type past those
/// layers, the part a Binding position's local stores, and <see cref="Dependency"/> the dependency its path reached (13.5.5's p; null
/// where no layer gave one): with AccessMode and OwnedPart, the reach of the layer step. <see cref="MatchedType"/> is the Type the
/// position matched, null exactly at a resting leaf: the Invalid position of an arm whose Pattern rests on the failed Subject or on the
/// Subject Type BindMatch refuted, which matched no Type (SPEC 23.1.2).</summary>
public readonly record struct BoundPattern(Koto Source, BoundType? MatchedType, BoundPatternKind Kind, int Parent, int Element, int End,
    BoundEnumCase? Case = null, BindingSymbol? BodySymbol = null, PatternAcquisition Acquisition = PatternAcquisition.None,
    bool WholePosition = false, PatternLiteral Literal = default,
    PatternAccessMode AccessMode = PatternAccessMode.Owned, int ImplicitFollows = 0,
    BindingSymbol? CandidateSymbol = null, bool OwnedPart = false, BoundType? SelectedType = null, BoundOrigin? Dependency = null);

public readonly record struct PatternPlanArm(MatchArmKoto Syntax, int Pattern);

public readonly record struct PatternWarning(Koto Pattern, int CoveringArm);

public sealed class PatternPlan
{
    public bool IsCurrent { get; internal set; }

    /// <summary>Gets the Subject's expression: a match's, a named term's, or a for loop's step call.</summary>
    public Koto Expression { get; private set; } = null!;

    /// <summary>Gets the construct of the plan, the parent of its Subject's expression: the plan's scope, records and Subject Place name it.</summary>
    public Koto Owner => this.Expression.Parent!;

    public MatchCoverage Coverage { get; internal set; }

    public IReadOnlyList<BoundPattern> Positions => this.PositionStorage;

    public IReadOnlyList<PatternPlanArm> Arms => this.ArmStorage;

    internal List<BoundPattern> PositionStorage { get; } = new();

    internal List<PatternPlanArm> ArmStorage { get; } = new();

    /// <summary>Gets the root positions of the unguarded arms, the rows that the coverage proof sorts.</summary>
    internal List<long> UnguardedPatterns { get; } = new();

    /// <summary>Gets or sets a value indicating whether a Pattern position or a guard of the match has a located failure, or its Subject
    /// Type is refuted or unproven (recorded at that Type's formation site, PLAN G1278): the match's coverage is not computed
    /// (<see cref="MatchCoverageState.Invalid"/>), and the plan is still built (a failed position is an Invalid leaf or keeps its
    /// test).</summary>
    internal bool Invalid { get; set; }

    /// <summary>Gets or sets the borrow that acquires the Subject (SPEC 15.1.6 subject rule): the borrow of a bare Place in its mode,
    /// such as the exclusive Reborrow of a bare exclusive borrow value; null when the written Subject value itself is acquired. Of a checked cast
    /// that borrows from a bare Place, the borrow of the object in the View it has there, which the name takes where the test holds
    /// (<see cref="BoundPatternKind.Cast"/>).</summary>
    internal BoundType? SubjectBorrow { get; set; }

    /// <summary>Gets or sets the Type the Subject value was bound at (SPEC 15.1.6): a match's Subject or a for loop's iterable as its
    /// construct's binding read it, written once by the plan's producer. It differs from the root position's
    /// <see cref="BoundPattern.MatchedType"/>, which an acquired Subject has at the construct's region: it keeps a bare stored reference's
    /// named Origin, and a late rest of the Subject expression leaves it, as a local keeps its Type over a late-rested initializer (the
    /// value is then derived). Null exactly where the Subject failed at binding, whose positions are resting leaves (BU-251).</summary>
    internal BoundType? SubjectType { get; set; }

    /// <summary>Gets or sets the Place P of a named term's Subject <c>P@move</c> (SPEC 14.10.2): the term tests P in place and moves it into
    /// the Subject only where it holds; null for any other Subject, which is acquired before the tests.</summary>
    internal Koto? MovedPlace { get; set; }

    /// <summary>Gets or sets the Subject mode: the access that the Subject Place grants (SPEC 15.1.6).</summary>
    internal SubjectMode Mode { get; set; }

    /// <summary>Gets the Pattern plan (plan 5.3) the current pass made for a match or a named term, or the Some/None decomposition
    /// of a for loop over a user iteration entry, whose positions bind its iteration bindings; null for another node or loop.</summary>
    /// <param name="binding">The reader's Binding, whose pass made the plan.</param>
    /// <param name="node">The match, named term or for loop.</param>
    /// <returns>The plan, or null.</returns>
    internal static PatternPlan? Of(Binding binding, Koto node) => node switch
    {
        MatchKoto or SyntaxFormKoto { Akind: KotoKind.NamedTerm } => binding.TryGetMatch(node, out var plan) ? plan : null,
        ForKoto loop when HirTables.Iteration(loop) is { Decomposition: { IsCurrent: true } decomposition } => decomposition,
        _ => null,
    };

    internal void Reset(Koto? expression)
    {
        this.Expression = expression!;
        this.IsCurrent = expression is not null;
        this.Coverage = default;
        this.Invalid = false;
        this.SubjectBorrow = this.SubjectType = null;
        this.MovedPlace = null;
        this.Mode = SubjectMode.Shared;
        this.PositionStorage.Clear();
        this.ArmStorage.Clear();
        this.UnguardedPatterns.Clear();
    }
}
