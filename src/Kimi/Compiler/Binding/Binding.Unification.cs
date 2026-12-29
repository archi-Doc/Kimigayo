// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Unification: whether two Types may be one. SPEC 8.9.1 steps 2-4 (two references' heads, ContractAgreement), shared with 8.2.3 (a path's
// head against a projection's member, MatchHead), 7.4 (two parameter shapes) and 15.6.4 (MayBeOne).
// - Responsibility: MayUnify unifies a pair from an empty substitution, and UnifyTypes goes on in the same one (MatchHead's head terms). A
//   Type parameter is a variable with the one occurs check (Occurs), a residual term unifies, and only a fixed-structure mismatch proves
//   two Types apart. ReadPartForm is the one instance of a projection the walk reads, for the terms MatchHead hands in.
// - Inputs: two formed (interned) Types; the binder of either side, whose own slots are that side's variables (CollisionSide); 7.4's
//   permitted slot sharing; an identity table (IdentityClasses), in which a class is one variable; and the open walk's own-selection
//   reads (collisionReads), which MatchHead makes before the walk.
// - Outputs: the answer, and until the next MayUnify the substitution (collisionSubstitutions, which an overlap scope copies at once),
//   collisionExact, collisionTop and 7.4's shared slots (shapeSharedSlots, the shape judge's own list).
// - Invariants: false proves that the two have no unifier; true proves nothing but with collisionExact. One scratch state serves every walk,
//   and a warm walk allocates none; the last reader of a walk with an identity clears collisionIdentity.
// - Prohibitions: it calls back into nothing (no proof, no selection, no Type formation) but the identity table's own answer (Same, which
//   starts no walk), so no walk starts within another; it records nothing.
public sealed partial class Binding
{
    private readonly Dictionary<CollisionTerm, CollisionTerm> collisionSubstitutions = new();

    // MayUnify's identity input (O-639 (e) A1c): the view's classes met so far as variables, merged (parent per class root) and each with
    // its constructor (a constructed member, checked against the others at the class's first meeting, or the binder side's term it met);
    // cleared per MayUnify, capacity kept.
    private readonly Dictionary<int, int> collisionClassParent = new();

    private readonly Dictionary<int, CollisionTerm?> collisionClassValue = new();

    private readonly HashSet<CollisionTerm> collisionTermsRead = new(); // the occurs check's walk (Occurs): each term (a class's constructor) read once

    // Set by MayUnify; its walk's last reader clears it (MatchHead after its head terms, ReferencesRelate after MayUnify), so no table outlives its walk.
    private IdentityClasses? collisionIdentity;

    // SPEC 8.9.1, 8.2.3 Compared attributes (O-639 (e) A2): the last MayUnify found an exact unifier: it bound no node-side term (a
    // binder's slot bound by the other side's parts is the head's own variable), took no residual or occurs-check exit, and met only
    // compared attributes that are one object (UnifyConstructors) or members that the identity proves one Type (MeetsMember). Set per MayUnify; read by MatchHead only. Under `identity` the residual
    // exit is unreached (UnifyTypes binds every projection and Semantics term as a variable).
    private bool collisionExact;

    // MayUnify's top (O-639 (e) A2): a Distinct member pair met (MarksTop); read by MatchHead only. Reset per MayUnify.
    private bool collisionTop;

    // MayUnify's second identity input (O-639 (e) A2): the open walk's own-selection reads, the Binding.projectionReads its head's pass made
    // (OwnRead.InWalk: one path's head, every frame of that pass, a rival's or a nested gate's same-frame records as walk copies; their
    // instances in Binding.readInstances). Binding.ReadProjections makes them before the walk, so unification still calls back into nothing.
    // MatchHead sets it for its walk alone and restores int.MaxValue (no read) after it, so no other MayUnify reads a read and MayUnify's
    // parameters do not grow.
    private int collisionReads = int.MaxValue;

    // MayUnify's two binders and 7.4's slot sharing (NormalizeCollisionTerm). Set per MayUnify; ResetParameterShapes clears the binders.
    private Koto? collisionLeft;
    private Koto? collisionRight;
    private bool collisionShared;

    // UnifyTypes' variable term: a parameter, or (with MayUnify's identity) a residual term of no class, one variable keyed by its
    // interned Type.
    private static bool IsVariableTerm(BoundType type)
        => type.Kind is BoundTypeKind.Parameter or BoundTypeKind.AssociatedProjection or BoundTypeKind.TargetProjection or BoundTypeKind.SemanticsApplication or BoundTypeKind.SemanticsAdaptation;

    // A binder's own variable (NormalizeCollisionTerm keeps a parameter's side only for its binder's slots; MayUnify's header): an overload
    // pair function's slot, or a conformance head's parameter, which the view's member binds.
    private static bool IsBinderSlot(CollisionTerm term)
        => term.Side != CollisionSide.None && term.Type.Kind == BoundTypeKind.Parameter;

    // SPEC 8.2.3 Structure, the compared attributes a BoundType carries: the layer Origin and the Origin arguments, each one object on both
    // sides, and its lengths Proven (LengthsAgree). UnifyConstructors' exactness.
    private static bool SameComparedAttributes(BoundType a, BoundType b)
    {
        if (!ReferenceEquals(a.Origin, b.Origin) || LengthsAgree(a, b) != ConstraintProof.Proven || a.OriginArguments.Count != b.OriginArguments.Count)
        {
            return false;
        }

        for (var i = 0; i < a.OriginArguments.Count; i++)
        {
            if (!ReferenceEquals(a.OriginArguments[i], b.OriginArguments[i]))
            {
                return false;
            }
        }

        return true;
    }

    // SPEC 8.9.1 steps 2-4, shared with the parameter acquisition shape (SPEC 7.4): Type parameters are variables with an
    // occurs check, residual terms unify, and only a fixed-structure mismatch proves two Types apart. Unification calls back into
    // nothing, so one scratch map serves every check (a warm bind allocates none).
    // `identity` (O-639 (e) A1c; SPEC 8.2.3 Projections as revised (a)): the view the test compares in (SelectedBindings' exclusion). A
    // Type of a class (IdentityClasses.ClassOf) is that class's variable, which unifies against each constructed member of the class in
    // the same substitution (a Conflict class has no unifier, whatever member is the root's), with the parameters' occurs check (Occurs,
    // step 2: a class bound or merged with a constructor holding a term of it through free constructors has no unifier); a projection
    // of no class is one variable keyed by the interned Type, as a parameter is. Without it nothing changes: a projection is step 4's
    // residual (8.9.1's verdict on completed headers). A binder names its side's variables: an overload pair function's own slots (its
    // container's are fixed), or every slot, own and inherited, of a conformance head's Type declaration (ContainerSlot; SPEC 6.1),
    // whose parameters are the head's own, never the view's Types (only a view term, side None, reads the identity), however the view's
    // own Types spell them inside that declaration. The open walk's reads (collisionReads, O-639 (e) A2): a projection of no class that the
    // gate read (Binding's own-selection read) is the class of its instances (MeetRead); an unread one stays the variable above. A read
    // differs from a class only in its members: instances, which may be abstract, so they meet by UnifyTypes and the projection is bound to
    // the first (a class's constructed members meet by UnifyConstructors); its occurs check is Occurs. A failed pair has no unifier, and a
    // Distinct one also marks the walk top (MarksTop), which MatchHead alone reads.
    private bool MayUnify(BoundType left, BoundType right, Koto? leftBinder = null, Koto? rightBinder = null, bool shared = false, IdentityClasses? identity = null)
    {
        Debug.Assert(leftBinder is null || !ReferenceEquals(leftBinder, rightBinder), "MayUnify's two binders differ when both are set: a side names one declaration.");
        this.collisionSubstitutions.Clear();
        this.collisionClassParent.Clear();
        this.collisionClassValue.Clear();
        this.collisionIdentity = identity;
        this.collisionExact = true;
        this.collisionTop = false;
        this.collisionLeft = leftBinder;
        this.collisionRight = rightBinder;
        this.collisionShared = shared;
        this.shapeSharedSlots.Clear();
        return this.UnifyTypes(new(left, leftBinder is null ? CollisionSide.None : CollisionSide.Left), new(right, rightBinder is null ? CollisionSide.None : CollisionSide.Right));
    }

    // A candidate identity qualifies only its inferred variables; fixed enclosing variables keep
    // one identity. No synthetic Type tree or declaration is needed for candidate independence.
    private readonly record struct CollisionTerm(BoundType Type, CollisionSide Side);

    // A term's candidate by its side of the unification (R7-N5 B8; DECISIONS BU-220): the two binders are MayUnify's (CollisionBinder),
    // distinct whenever both are set (an overload pair's), so a side names exactly the declaration whose inferred variables the term's
    // are (a conformance head's Type declaration: its parameters; O-639 (e) A1c); None: no candidate (no binder, or a variable not the
    // binder's own).
    private enum CollisionSide : byte
    {
        None,
        Left,
        Right,
    }

    private Koto? CollisionBinder(CollisionSide side)
        => side == CollisionSide.Left ? this.collisionLeft : side == CollisionSide.Right ? this.collisionRight : null;

    // A term naming no Type parameter has no variable of its side: it is the view's own Type (side None).
    private CollisionTerm NormalizeCollisionTerm(CollisionTerm term)
    {
        if (term.Type.Kind != BoundTypeKind.Parameter)
        {
            return term.Type.ContainsParameter ? term : new(term.Type, CollisionSide.None);
        }

        if (this.CollisionBinder(term.Side) is not { } binder || term.Type.Symbol is not { } symbol ||
            (binder is FunctionKoto ? !ReferenceEquals(symbol.Scope.Owner, CallSlotOwner(binder)) || symbol.Slot >= CallOwnSlots(binder).Count : ContainerSlot(binder, symbol) < 0))
        {
            return new(term.Type, CollisionSide.None);
        }

        if (this.collisionShared && this.collisionLeft is FunctionKoto left && this.collisionRight is FunctionKoto right && PermittedSlotSharing(left, right))
        {
            if (!this.shapeSharedSlots.Contains(symbol.Slot))
            {
                this.shapeSharedSlots.Add(symbol.Slot);
            }

            return new(HirTables.Symbol(CallOwnSlots(left)[symbol.Slot])!.WholeType!, CollisionSide.Left);
        }

        return term;
    }

    private CollisionTerm ResolveSubstitution(CollisionTerm term)
    {
        term = this.NormalizeCollisionTerm(term);
        while (this.collisionSubstitutions.TryGetValue(term, out var target))
        {
            term = target;
        }

        return term;
    }

    // SPEC 8.9.1 step 2's occurs check, the one rule for a Type parameter, (MayUnify's identity, O-639 (e) A1c) a class variable and
    // (O-639 (e) A2) a projection the gate read (MeetRead): null where `variable` does not occur in `value`, so its caller binds it; else
    // whether the two may still meet, false where `value` is free (only free constructors prove inequality; a projection never is).
    // `variable` occurs as itself or as a term of its class; both walks read a term as ReadTerm does, so each is linear in the terms it reads.
    private bool? Occurs(CollisionTerm value, CollisionTerm variable)
    {
        var root = this.collisionIdentity is { } identity ? this.ClassVariable(identity, variable) : -1;
        this.collisionTermsRead.Clear();
        if (!this.ContainsVariable(value, variable, root))
        {
            return null;
        }

        this.collisionTermsRead.Clear();
        return !this.IsFreeTerm(value);
    }

    // A term as the occurs check reads it: through the substitution (where a projection the gate read is its first instance once the
    // unifier met it, MeetRead), then (MayUnify's identity) a term of a class the unifier met with a constructor as that constructor, as
    // UnifyTypes reads it; any other term, an unmet read projection included, as itself. `root`: the term's class, else -1. False where the
    // walk read that term before, whose first read answers for it: a shared part is walked once, not once per path to it, and a class
    // cyclic in the view's identity ends.
    private bool ReadTerm(ref CollisionTerm term, out int root)
    {
        term = this.ResolveSubstitution(term);
        root = this.collisionIdentity is { } identity ? this.ClassVariable(identity, term) : -1;
        if (root >= 0 && this.collisionClassValue.TryGetValue(root, out var constructor) && constructor is { } read)
        {
            term = read;
        }

        return this.collisionTermsRead.Add(term);
    }

    private bool ContainsVariable(CollisionTerm value, CollisionTerm variable, int root)
    {
        var first = this.ReadTerm(ref value, out var at);
        if (value == variable || (at >= 0 && at == root))
        {
            return true;
        }

        for (var i = 0; first && i < value.Type.Components.Count; i++)
        {
            if (this.ContainsVariable(new(value.Type.Components[i], value.Side), variable, root))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsFreeTerm(CollisionTerm value)
    {
        if (!this.ReadTerm(ref value, out _))
        {
            return true; // read before in this walk
        }

        if (value.Type.Kind is BoundTypeKind.AssociatedProjection or BoundTypeKind.TargetProjection or BoundTypeKind.SemanticsApplication or BoundTypeKind.SemanticsAdaptation)
        {
            return false;
        }

        for (var i = 0; i < value.Type.Components.Count; i++)
        {
            if (!this.IsFreeTerm(new(value.Type.Components[i], value.Side)))
            {
                return false;
            }
        }

        return true;
    }

    private bool UnifyTypes(CollisionTerm left, CollisionTerm right)
    {
        left = this.ResolveSubstitution(left);
        right = this.ResolveSubstitution(right);
        if (left == right)
        {
            return true;
        }

        if (this.collisionIdentity is not null && this.MeetRead(left, right) is { } read)
        {
            return read; // a projection the gate read met (MeetRead)
        }

        if (this.collisionIdentity is { } identity && (this.ClassVariable(identity, left), this.ClassVariable(identity, right)) is var (x, y) && (x >= 0 || y >= 0))
        {
            // A1c's identity input (MayUnify's header): a class meets a class by merging (both constructors then unify), a variable by
            // binding the variable, anything else by its constructor; every class met is met once (a Conflict class has no unifier).
            var (term, other) = x >= 0 ? (left, right) : (right, left);
            var root = x >= 0 ? x : y;
            return x == y ? this.MeetClass(identity, x) : x >= 0 && y >= 0 ? this.MergeClasses(identity, left, right) :
                IsVariableTerm(other.Type) ? this.MeetClass(identity, root) && this.BindVariable(other, term) : this.BindClass(identity, term, other);
        }

        var a = left.Type;
        var b = right.Type;
        if (a.Kind == BoundTypeKind.Parameter || b.Kind == BoundTypeKind.Parameter || (this.collisionIdentity is not null && (IsVariableTerm(a) || IsVariableTerm(b))))
        {
            // Where exactly one side is a binder's slot, the slot is bound (the head's own variable, collisionExact kept).
            var slot = IsBinderSlot(right) && !IsBinderSlot(left);
            var variable = !slot && (a.Kind == BoundTypeKind.Parameter || (b.Kind != BoundTypeKind.Parameter && IsVariableTerm(a))) ? left : right;
            return this.BindVariable(variable, variable == left ? right : left);
        }

        if (IsVariableTerm(a) || IsVariableTerm(b))
        {
            this.collisionExact = false;
            return true; // Residual terms are not injective constructors.
        }

        return this.UnifyConstructors(left, right);
    }

    // Binds `variable` to `value`, with the occurs check (Occurs). Only a binder's slot bound keeps collisionExact.
    private bool BindVariable(CollisionTerm variable, CollisionTerm value)
    {
        if (this.Occurs(value, variable) is { } meets)
        {
            this.collisionExact = false;
            return meets;
        }

        this.collisionExact = this.collisionExact && IsBinderSlot(variable);
        this.collisionSubstitutions.Add(variable, value);
        return true;
    }

    // SPEC 8.2.3 grounds (revised (4); O-639 (e) A2): a projection of no class the gate read, met on either side, is the class of its instances,
    // of every record of it the walk's own pass made (one path's head; OwnRead.InWalk: whichever reads were reused or paths came first, the same
    // records). It is bound to its first instance, a fact of the view and not a node-side binding, so exactness holds, and every other instance
    // is unified with that one (a failed pair: no unifier, MarksTop), then the other side. An instance holding it (8.2.3 Cycles; Occurs, the one
    // occurs rule) leaves it unresolved, so the walk is not exact. Null: neither side is a read projection with an instance.
    private bool? MeetRead(CollisionTerm left, CollisionTerm right)
    {
        var term = left;
        var other = right;
        var at = this.ReadInstance(left);
        if (at < 0)
        {
            term = right;
            other = left;
            at = this.ReadInstance(right);
        }

        if (at < 0)
        {
            return null;
        }

        var first = new CollisionTerm(this.readInstances[at], CollisionSide.None);
        if (this.Occurs(first, term) is { } meets)
        {
            this.collisionExact = false;
            return meets; // an instance holding it (8.2.3 Cycles): unresolved, a residual (8.9.1 step 4); no projection is free, so true
        }

        this.collisionSubstitutions.Add(term, first);
        for (var k = this.collisionReads; k < this.projectionReads.Count; k++)
        {
            var read = this.projectionReads[k];
            for (var i = read.Start; read.InWalk(this.collisionReads, term.Type) && i < read.End; i++)
            {
                var exact = this.collisionExact;
                if (!this.MeetsMember(this.UnifyTypes(first, new(this.readInstances[i], CollisionSide.None)), exact, first.Type, this.readInstances[i]))
                {
                    return false;
                }
            }
        }

        return this.UnifyTypes(first, other);
    }

    // The first instance of a side-None projection the open walk's own pass read (one path's head; OwnRead.InWalk), else -1.
    private int ReadInstance(CollisionTerm term)
    {
        if (term.Side != CollisionSide.None || term.Type.Kind != BoundTypeKind.AssociatedProjection)
        {
            return -1;
        }

        for (var k = this.collisionReads; k < this.projectionReads.Count; k++)
        {
            if (this.projectionReads[k] is var read && read.InWalk(this.collisionReads, term.Type) && read.End > read.Start)
            {
                return read.Start;
            }
        }

        return -1;
    }

    // A part's read form (Binding's ReadForm and ReadParts, MeetRead's partition), beside ReadInstance, the other reader of the walk's
    // records: over every record of `projection` the open walk's own pass read (OwnRead.InWalk: every member's and walk copies, the set
    // MeetRead unifies), its one distinct instance; `projection` itself where they give several (MeetRead reads it with them); null where
    // they give none (its parts are read).
    private BoundType? ReadPartForm(BoundType projection)
    {
        BoundType? one = null;
        for (var k = this.collisionReads; k < this.projectionReads.Count; k++)
        {
            for (var i = this.projectionReads[k].Start; this.projectionReads[k].InWalk(this.collisionReads, projection) && i < this.projectionReads[k].End; i++)
            {
                one = one is null || ReferenceEquals(one, this.readInstances[i]) ? this.readInstances[i] : projection;
            }
        }

        return one;
    }

    // A pair of members that the walk met, of a class (MeetClass) or of a read projection's instances (MeetRead), `exact` before it. The walk only
    // proves them apart (`unifies` false: no unifier). Whether they are one Type is the identity's answer (IdentityClasses.Same), never the walk's,
    // which compares their Origins as objects: in a closed table by the premises of its scope (SPEC 8.2.3), in a selection's view with their Origins
    // counted as one (10.1). While a table closes, the members of a class count as one, and a class whose Origins are not proven equal is its
    // premises' record. A joint head scope has no such record: two paths that may meet agree there by both paths' premises (8.9.2).
    private bool MeetsMember(bool unifies, bool exact, BoundType first, BoundType member)
    {
        if (!unifies)
        {
            this.MarksTop(first, member);
            return false;
        }

        this.collisionExact = exact && (this.collisionExact || this.collisionIdentity!.Same(first, member));
        return true;
    }

    // SPEC 8.2.3 Conflict, 8.9.1 step 3 (O-639 (e) A2): a member pair that failed to unify, of a class (MeetClass) or of a read projection's
    // instances (MeetRead), each member compared with the first only (a Conflict this misses is counted), has no unifier, as A1c's: the walk
    // answers false for every caller (ContractAgreement's ReferencesRelate reads a contradictory Type head as Apart, as HeadsNeverMeet keeps a
    // contradictory joint head apart). A Distinct pair, which no premise changes, also marks the walk top (collisionTop, reset in MayUnify),
    // which only the head's match reads (MatchHead: Selected and Excluded both).
    private void MarksTop(BoundType first, BoundType member)
        => this.collisionTop |= IdentityClasses.Distinct(this.types, first, member);

    // The class variable of a view term in the identity (its class root, merged as MayUnify's classes merged), else -1: a binder side's
    // term names its declaration's variables, never a Type of the view.
    private int ClassVariable(IdentityClasses identity, CollisionTerm term)
        => term.Side == CollisionSide.None ? this.MergedClass(identity.ClassOf(term.Type)) : -1;

    private int MergedClass(int root)
    {
        while (root >= 0 && this.collisionClassParent.TryGetValue(root, out var parent) && parent != root)
        {
            root = parent;
        }

        return root;
    }

    // A class met for the first time: its constructor is its first constructed member, and every other one must unify with it (a Conflict
    // class has no unifier). Marked before the members are read, so a cyclic class reads its constructor so far.
    private bool MeetClass(IdentityClasses identity, int root)
    {
        if (!this.collisionClassParent.TryAdd(root, root))
        {
            return true;
        }

        this.collisionClassValue[root] = null;
        for (var m = identity.ConstructedMember(root, -1); m >= 0; m = identity.ConstructedMember(root, m))
        {
            var exact = this.collisionExact;
            if (this.collisionClassValue[root] is not { } first)
            {
                this.collisionClassValue[root] = new CollisionTerm(identity.TypeOf(m), CollisionSide.None);
            }
            else if (!this.MeetsMember(this.UnifyConstructors(first, new(identity.TypeOf(m), CollisionSide.None)), exact, first.Type, identity.TypeOf(m)))
            {
                return false; // a Conflict class has no unifier (the header), for every caller
            }
        }

        return true;
    }

    // Two classes merged before their constructors unify (so a cycle through them ends at the merged class), unless either's constructor
    // holds a term of the other's class through free constructors (8.9.1 step 2: Occurs proves them apart). A first meeting may merge
    // either into another, so both are found again after it.
    private bool MergeClasses(IdentityClasses identity, CollisionTerm left, CollisionTerm right)
    {
        var (x, y) = (this.ClassVariable(identity, left), this.ClassVariable(identity, right));
        if (!this.MeetClass(identity, x) || !this.MeetClass(identity, y))
        {
            return false;
        }

        (x, y) = (this.MergedClass(x), this.MergedClass(y));
        if (x == y)
        {
            return true;
        }

        if (this.Occurs(left, right) is false || this.Occurs(right, left) is false)
        {
            return false;
        }

        this.collisionExact = false; // two of the view's classes joined: a node-side equation
        this.collisionClassParent[y] = x;
        var (first, second) = (this.collisionClassValue[x], this.collisionClassValue[y]);
        this.collisionClassValue[x] = first ?? second;
        return first is not { } one || second is not { } two || this.UnifyConstructors(one, two);
    }

    // A class against a constructor term: the class's constructor unifies with it, or it becomes the constructor unless it holds a term of
    // the class through free constructors (8.9.1 step 2: Occurs).
    private bool BindClass(IdentityClasses identity, CollisionTerm term, CollisionTerm value)
    {
        var root = this.ClassVariable(identity, term);
        if (!this.MeetClass(identity, root))
        {
            return false;
        }

        root = this.MergedClass(root);
        if (this.collisionClassValue[root] is not { } constructor)
        {
            if (this.Occurs(value, term) is false)
            {
                return false;
            }

            this.collisionExact = false; // a class of the view bound: a node-side binding
            this.collisionClassValue[root] = value;
            return true;
        }

        return this.UnifyConstructors(constructor, value);
    }

    // Two constructor terms: one constructor, unified part by part.
    private bool UnifyConstructors(CollisionTerm left, CollisionTerm right)
    {
        var a = left.Type;
        var b = right.Type;
        if (a.Kind != b.Kind || a.Symbol != b.Symbol || a.Semantics != b.Semantics || a.Components.Count != b.Components.Count ||
            (a.Kind == BoundTypeKind.Primitive && a.Name != b.Name) || LengthsAgree(a, b) == ConstraintProof.Refuted)
        {
            return false;
        }

        // SPEC 8.2.3 Compared attributes: equal heads whose compared attributes agree only by a premise (an Origin a == b, a length
        // relation) or are unproven (lengths LengthsAgree leaves Unknown) are never Apart, and never one Type by the walk alone: not exact
        // (MatchHead asks the view's classes, IdentityClasses.Same).
        this.collisionExact = this.collisionExact && SameComparedAttributes(a, b);
        for (var i = 0; i < a.Components.Count; i++)
        {
            if (!this.UnifyTypes(new(a.Components[i], left.Side), new(b.Components[i], right.Side)))
            {
                return false;
            }
        }

        return true;
    }
}
