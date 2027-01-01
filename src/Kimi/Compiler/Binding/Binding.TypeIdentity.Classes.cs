// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Binding.TypeIdentity's identity classes of one view (the entry file states the contract): a union-find over the premises' subterms
// and the seeds' (the written projection facts' Types, R7-M248), closed under decomposition and congruence, each class with
// its state and its finality.
public sealed partial class Binding
{
    internal sealed partial class IdentityClasses(Binding binding)
    {
        internal const byte One = 0;
        internal const byte Limit = 1; // R7-C2c2 c2-4: the binding grounds' closure limit (PremiseClosureLimit), below every error state
        internal const byte Unsupported = 2;
        internal const byte Unproven = 3;
        internal const byte Unbounded = 4; // no finite expansion (SPEC 8.3.3): a premise error (PremiseError), never a state: the class's identities hold
        internal const byte Structure = 5; // Function Types of other quantification structures: a compared attribute known to differ, no head (SPEC 8.2.3, 8.9.1 step 3)
        internal const byte Cyclic = 6; // a proper part of itself (SPEC 8.2.3)
        internal const byte Conflict = 7; // known heads or constant lengths differ

        private readonly Dictionary<BoundType, int> node = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<int, int> signatures = new();
        private readonly List<BoundType> types = new();
        private readonly List<int> parent = new();
        private readonly List<(int A, int B)> pending = new();
        private readonly List<bool> incompleteClass = new(); // a meet resting on an Origin "no" while a declaration it read is not complete
        private readonly List<bool> transparent = new(); // a pair application admitting exactly `owner`: its target (SPEC 8.2.3); a Function Type in another form than Spelled's; what is made of a Type with a form (Made)
        private readonly List<int> waiting = new(); // the nodes of which the classes decide what they are (PairGrounds)
        private readonly List<(BoundOrigin A, BoundOrigin B)> correspondence = new(); // the walked Function pairs' quantified Origins, by position
        private readonly List<Koto> inside = new(); // the binders of the Function Types that a part's walk is inside (Carries)
        private readonly List<(BoundType A, BoundType B)> parts = new(); // a meet's decomposition, read by its consumer and removed
        private readonly HashSet<(BoundType A, BoundType B)> compared = new(); // the pairs the running Same or Refuted judged by Meet
        private readonly HashSet<(int Node, BoundType Binding)> grounded = new(); // each projection node's binding instances joined (BindingGrounds, R7-C2c2 c2-4; per instance: O-639 (e) A1c)
        private readonly Dictionary<int, BoundType> selected = new(); // the projection nodes joined with a binding's instance, each with its first (BindingGrounds; FormClass, MakesOne)
        private readonly HashSet<int> resting = new(); // RS (O-639 (e) A1c): projection nodes resting in an inference's view, kept across the build's rounds (RestingPass)
        private readonly Dictionary<int, int> restReaders = new(); // RestingPass' readers: per class root, its first link, else none; reset each round in place
        private readonly List<(int Node, int Next)> restReaderLinks = new();
        private readonly List<int> restWork = new();
        private readonly HashSet<int> familyGrounded = new(); // R7-C3 B4: family applications with a node joined with their instance (FamilyGrounds)
        private readonly Dictionary<int, int> roundFamilies = new(); // FamilyGrounds' round index: FamilyKey -> first family node (chained by roundNext)
        private readonly List<int> roundNext = new();
        private readonly Dictionary<int, (BindingSymbol Owner, BindingSymbol Associated, int From)> groundOrigin = new(); // a ground's new nodes: the binding and the node it grounded
        private readonly List<int> deriveWalk = new(); // Derive's walk over a ground's nodes of its round (R7-M248)
        private readonly HashSet<int> deriveSeen = new();
        private readonly List<(BindingSymbol Owner, BindingSymbol Associated, int Net)> uses = new(); // Less's net count per (declaration, associated Type)
        private readonly List<int> unbounded = new(); // projection nodes whose ground passes the closure limit (SPEC 8.3.3 Limits)
        private readonly List<byte> state = new();
        private readonly List<int> head = new();
        private readonly List<int> next = new();
        private readonly List<int> constructed = new(); // each class's first constructed member, as head its first (ConstructedMember)
        private readonly List<int> signatureNext = new();
        private readonly Dictionary<BoundType, int> congruent = new(ReferenceEqualityComparer.Instance); // ClassOf's answers for Types that are no node
        private readonly Dictionary<int, int> families = new(); // R7-C3 R1: Close's family entries, FamilyKey -> first family node (chained by familyNext)
        private readonly List<int> familyNext = new();
        private readonly Dictionary<int, BoundType?> familyMembers = new(); // per class root: FamilyMember's answer
        private readonly Dictionary<(int Chain, int Class), int> deep = new(); // the deep patterns (IsDeep) by the key of each prefix (FileDeep, DeepKey): its first of deepLinks
        private readonly List<(int Pattern, BoundType Prefix, int Next)> deepLinks = new();
        private readonly Dictionary<BoundType, BoundType> applied = new(ReferenceEqualityComparer.Instance); // Applied's answers
        private readonly Dictionary<BoundType, BoundType> targets = new(ReferenceEqualityComparer.Instance); // Target's answers for pair layers
        private readonly List<BoundType> readOn = new(); // the forms that Applied is reading on from, one range a reading, as they nest; reused
        private readonly List<(BoundType X, BoundType Y)> onePairs = new(); // the pairs of parts that OneClass has met, one range a question, as they nest; reused
        private readonly List<int> order = new(); // the class graph's strongly connected components (MarkCycles)
        private readonly List<int> low = new();
        private readonly List<int> component = new();
        private readonly List<int> open = new();
        private readonly List<byte> cycle = new();
        private readonly List<int> finished = new(); // the walk's classes in the order it left them, each after what it reaches but for classes still open
        private readonly HashSet<int> ended = new(); // the classes with a finite expansion, once EndClasses asked: a walk leaves them out
        private readonly List<(int Root, int Member, int Component)> stack = new();
        private readonly HashSet<BoundType> groupSeen = new(ReferenceEqualityComparer.Instance); // InGroup's (R7-C3 C3d) and ProperPart's walk
        private readonly List<BoundType> groupWalk = new();
        private readonly List<int> reach = new(); // SamePart's connected parts of the nodes (Reach): a node's parent, a part's root minus its size
        private BindingScope? scope;
        private bool provisional;
        private bool meetProvisional;
        private (BoundType X, BoundType Y, int First) innermost; // the innermost walked Function pair and the start of its own entries in `correspondence`
        private bool closed; // Close ended: the congruence index holds the final partition (ClassOf reads it)
        private int reading; // the meets of its readers and its own questions about a pair in progress (Reading)
        private Koto? rests; // what the first pair of Origins that Same passed because one of them rests, rests on (Rests)
        private bool freeAside; // whether two Origins that no Function Type quantifies count as one (SameButForFreeOrigins)
        private int restTest = -1; // the projection node RestingPass tests (RestingClass records it as a reader), else -1
        private bool leaves; // the running Same's `leaves`
        private bool pairGrounds; // whether a Semantics fact of the view can speak of a pair by its class, so that no layer is read as another Type before the classes are whole (Add, PairGrounds)
        private IdentityClasses? aside; // OriginsAside's table, reused
        private bool setAside; // whether it is this closed table's (Open clears it)

        internal byte Worst { get; private set; }

        // DECISIONS R7-M20's W7: Provisional when a class is not final or an availability the table read is Provisional.
        internal Completion Completion => this.Final ? Completion.Complete : Completion.Provisional;

        // Whether the table is Complete (the memo's condition).
        internal bool Final => !this.provisional;

        // Whether a reader's meet (Same, Refuted, SameButForFreeOrigins) or its own question about a pair (Admitted, Target) is in progress: Binding.ReadingOf never opens it then.
        internal bool Reading => this.reading != 0;

        internal int Work { get; private set; }

        // G1406-11 C-a: whether this is a Limited reading's table (Binding.ReadingOf, its one writer by MarkLimited: a scope of the
        // view cut at its limit, Binding.CutAt, or a head's cut table, Binding.HeadClasses); its judgment's writer refuses an answer left Unknown over it
        // (ReadIdentityLimit) and its Refuted answers false (Binding.IdentityRefuted). Open clears it.
        internal bool Limited { get; private set; }

        // SPEC 8.3.3 Limits (O-639 (e) A1a; OE-114 item 2): whether a binding ground past PremiseClosureLimit was left untaken
        // (BindingGrounds), or an own-selection read past it (the asker's), so a class is in state Limit, which a worse state may hide from
        // Worst. Read by Binding.HeadClasses.
        internal bool Cut => this.unbounded.Count != 0;

        // The view the table was opened for (Open): a head's conditions read their Semantics in it (Binding.HeadConditions).
        internal BindingScope? Scope => this.scope;

        // SPEC 8.2.3's Refuted at known heads (G1406-26 D1): whether `a` and `b` differ at a corresponding position where both heads are
        // known, which no premise can change (a premise joining them is itself an erroneous class, IdentityPremiseErrorRead), so such an
        // answer reads no class and no closure (8.3.3: it depends on no limited analysis). An abstract Type, a pair layer or an open
        // position decides nothing here. Each pair of parts is judged once in a query (signaturePairs), however many places share it.
        internal static bool Distinct(Binding binding, BoundType a, BoundType b)
        {
            var query = binding.signaturePairs.Begin(binding.storageVersion);
            try
            {
                return Distinct(binding, a, b, query);
            }
            finally
            {
                binding.signaturePairs.End(query);
            }
        }

        // A known head (Distinct's): no abstract Type, pair layer or open position, so a check that read only the head and its arity read
        // no class (G1406-59: a written form's side, Binding.IdentityRead).
        internal static bool Known(BoundType type) => !type.IsAbstract && !type.IsPairLayer && type.Kind is not BoundTypeKind.OpenSlot;

        // A node's components (SPEC 8.2.3's Structure): a pair layer's one component is its target (TryPairLayer), so the original `s/T`
        // is the application of `s` to its target; any other Type's are its Components. Every component walk of a node reads these.
        internal static int Arity(BoundType type) => TryPairLayer(type, out _, out _) ? 1 : type.Components.Count;

        internal static BoundType Component(BoundType type, int i) => TryPairLayer(type, out _, out var target) ? target : type.Components[i];

        // SPEC 8.3.3's expansion step on a Type (the class graph's edges, EdgeCount and Edge): a constructor's
        // components (Arity and Component, a pair layer's one component its target) and a projection's Contract arguments (its Contract
        // reference's components; never its subject); an abstract Type of another kind has none.
        internal static int ExpansionCount(BoundType type)
            => !type.IsAbstractType ? Arity(type) : type.Kind == BoundTypeKind.AssociatedProjection && type.Components.Count > 1 ? type.Components[1].Components.Count : 0;

        internal static BoundType ExpansionPart(BoundType type, int i) => !type.IsAbstractType ? Component(type, i) : type.Components[1].Components[i];

        // R7-M248: a written fact's seed Types, appended to `into` (Binding.AddViewSeeds; each a node by Seed): the subject, the required
        // Type and the Contract reference with its arguments, compound facts by their parts; an identity atom under a connective gives none.
        internal static void SeedTypes(BoundConstraint? fact, List<BoundType> into)
        {
            if (fact is null || fact.Kind == ConstraintKind.TypeIdentity)
            {
                return;
            }

            foreach (var type in (ReadOnlySpan<BoundType?>)[fact.Subject, fact.RequiredType, fact.Contract?.Type])
            {
                if (type is { HasAbstractPart: true })
                {
                    into.Add(type);
                }
            }

            SeedTypes(fact.Left, into);
            SeedTypes(fact.Right, into);
        }

        internal void Read(Completion availability) => this.provisional |= availability == Completion.Provisional;

        // The uses of `owner`'s binding for `associated` on node n's chain (the grounds that added it, back to a premise's node; none for -1, a
        // closed table's reader): PastClosureLimit's count and the own-selection read's (Binding.ReadProjections, with its reads in progress).
        internal int ChainUses(int n, BindingSymbol owner, BindingSymbol associated)
        {
            var uses = 0;
            for (var at = n; this.groundOrigin.TryGetValue(at, out var origin); at = origin.From)
            {
                uses += ReferenceEquals(origin.Owner, owner) && ReferenceEquals(origin.Associated, associated) ? 1 : 0;
            }

            return uses;
        }

        internal void MarkLimited() => this.Limited = true;

        internal void Open(BindingScope view)
        {
            if (this.Reading)
            {
                throw new InvalidOperationException("An identity table was reopened while Same read it (InternalInvariant; R7-C3a).");
            }

            this.scope = view;
            this.provisional = false;
            this.Limited = false;
            this.Work = 0;
            this.Worst = One;
            this.node.Clear();
            this.signatures.Clear();
            this.types.Clear();
            this.parent.Clear();
            this.pending.Clear();
            this.incompleteClass.Clear();
            this.transparent.Clear();
            this.waiting.Clear();
            this.correspondence.Clear();
            this.parts.Clear();
            this.grounded.Clear();
            this.selected.Clear();
            this.resting.Clear();
            this.familyGrounded.Clear();
            this.groundOrigin.Clear();
            this.unbounded.Clear();
            this.state.Clear();
            this.head.Clear();
            this.next.Clear();
            this.constructed.Clear();
            this.signatureNext.Clear();
            this.congruent.Clear();
            this.families.Clear();
            this.familyNext.Clear();
            this.familyMembers.Clear();
            this.deep.Clear();
            this.deepLinks.Clear();
            this.applied.Clear();
            this.targets.Clear();
            this.closed = false;
            this.setAside = false;
            this.pairGrounds = StatesSemantics(view);
            this.open.Clear();
            this.stack.Clear();
            this.ended.Clear();
            this.keys.Clear();
            this.SubjectKeys.Clear();
            this.scanned.Clear();
            this.projections.Clear();
            this.projectionMembers.Clear();
            this.forms.Clear();
            this.forming.Clear();
            this.reach.Clear();
        }

        internal void Premise(BoundType a, BoundType b, Completion availability)
        {
            this.Read(availability);
            this.pending.Add((this.Add(a), this.Add(b)));
        }

        // R7-M248: a seed Type holding an abstract part becomes a node with its parts (Add): it joins nothing and records no ground origin
        // (a chain root, as a premise's node), so BindingGrounds grounds its projections and a request meets the fact by class. Its
        // producers keep no other seed (SeedTypes, ConstraintEnvironment.AddHeadType).
        internal void Seed(BoundType type) => this.Add(type);

        // The one finality rule (W7): a class is final unless one of its meets rests on an Origin "no" from incomplete declarations or an
        // unrentable premise environment.
        internal bool Failed(BoundType type)
            => (this.ClassOf(type) is >= 0 and var own ? own : this.FamilyNode(type) is >= 0 and var family ? this.Find(family) : -1) is >= 0 and var root && this.PremiseError(root) != One && !this.incompleteClass[root];

        // The members of a Type's class in index order, appended to `into`, where the class is final and no premise error (ListedRoot: such a
        // class, or a provisional one, fixes no form); nothing for a Type outside the classes (the declared counterpart's View reads them).
        internal void Members(BoundType type, List<BoundType> into)
        {
            var root = this.ListedRoot(type);
            for (var i = root < 0 ? -1 : this.head[root]; i >= 0; i = this.next[i])
            {
                into.Add(this.types[i]);
            }
        }

        // Whether a Type has a part in a final erroneous class (the producer channel's question).
        internal bool Holds(BoundType? type)
        {
            if (type is null)
            {
                return false;
            }

            if (this.Failed(type))
            {
                return true;
            }

            for (var i = 0; i < Arity(type); i++)
            {
                if (this.Holds(Component(type, i)))
                {
                    return true;
                }
            }

            return false;
        }

        // R7-C3 C3d (PLAN G830): whether a Type or a part of it (Arity and Component, as Holds walks) is in the final error group `group`
        // (OwnError's): one walk over the Type's parts, each once, linear in its distinct parts (no recursion; a Type shares its parts).
        internal bool InGroup(BoundType? type, int group)
        {
            if (type is null)
            {
                return false;
            }

            this.groupSeen.Clear();
            this.groupWalk.Clear();
            this.groupWalk.Add(type);
            while (this.groupWalk.Count != 0)
            {
                var part = this.groupWalk[^1];
                this.groupWalk.RemoveAt(this.groupWalk.Count - 1);
                if (!this.groupSeen.Add(part))
                {
                    continue;
                }

                if (this.ClassOf(part) is var root && root >= 0 && this.Group(root) == group)
                {
                    return true;
                }

                for (var i = 0; i < Arity(part); i++)
                {
                    this.groupWalk.Add(Component(part, i));
                }
            }

            return false;
        }

        // G1406-74, G1406-76 (SPEC 8.2.3, 10.8): whether `a` and `b` are nodes of one connected part (Reach), so the table's identity
        // premises link them, directly or through other Types; false where either is no node. FailUnboundSlots' link test over a Limited
        // S reading (JudgedSignatureNames).
        internal bool SamePart(BoundType a, BoundType b)
        {
            if (!this.node.TryGetValue(a, out var x) || !this.node.TryGetValue(b, out var y))
            {
                return false;
            }

            this.Reach();
            return this.Part(x) == this.Part(y);
        }

        // R7-C3 C3d (F's C2/C3 rulings 332, 333; SPEC 8.3.4, 23.1.2): the whole of a pair layer in the final error group `group` whose binder
        // admits no case in this view (PairHead's empty set, 8.3.4's Error: the failed input the group's meets read), else null. One scan
        // of the nodes, on an error group only.
        internal BoundType? EmptiedPair(int group)
        {
            for (var n = 0; n < this.types.Count; n++)
            {
                if (TryPairLayer(this.types[n], out var whole, out _) && this.Group(this.Find(n)) == group &&
                    this.Admitted(whole) == SemanticsMask.None)
                {
                    return whole;
                }
            }

            return null;
        }

        // The worst final error class this table holds that the parent's table does not hold with the same state for any of its members
        // (the premises that first form it are this scope's: FormedInParent), whether an own error class is still waiting for its Origin
        // declarations, and whether an own final class is at the closure limit, which a worse class hides from Worst; each own final error group with its
        // worst state, appended to `groups` past its entry count (R7-C3 C3d: the recorder's one record per group, PLAN G830), so a
        // recorder nested in another's reads (a closure's, e2-7 C1) appends its own range.
        internal (byte Worst, bool Waiting, bool Limited) OwnError(IdentityClasses? parent, List<(int Group, byte State)> groups)
        {
            var start = groups.Count;
            var (worst, waiting, limited) = (One, false, false);
            for (var root = 0; root < this.types.Count; root++)
            {
                var error = this.PremiseError(root);
                if (error == One || (parent is not null && FormedInParent(parent, root)))
                {
                    continue; // None, or the parent's premises formed it first.
                }

                waiting |= this.incompleteClass[root];
                worst = this.incompleteClass[root] ? worst : Math.Max(worst, error);
                limited |= !this.incompleteClass[root] && error == Limit;
                if (!this.incompleteClass[root])
                {
                    AddGroup(groups, start, this.Group(root), error);
                }
            }

            return (worst, waiting, limited);

            static void AddGroup(List<(int Group, byte State)> groups, int start, int group, byte state)
            {
                for (var i = start; i < groups.Count; i++)
                {
                    if (groups[i].Group == group)
                    {
                        groups[i] = (group, Math.Max(groups[i].State, state));
                        return;
                    }
                }

                groups.Add((group, state));
            }

            // G1406-47: whether the parent's premises formed a class first: the parent's class of one of its members is final (complete)
            // and holds the same error. A set test over the members, linear in the class: a class's head is its first-formed member, the
            // walk's schedule, which no answer reads.
            bool FormedInParent(IdentityClasses outer, int at)
            {
                for (var m = this.head[at]; m >= 0; m = this.next[m])
                {
                    if (outer.node.TryGetValue(this.types[m], out var p) && outer.state.Count > p && outer.PremiseError(outer.Find(p)) == this.PremiseError(at) &&
                        !outer.incompleteClass[outer.Find(p)])
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        // SPEC 8.3.4: the Semantics that the view's premises admit for a Type, asked by this table or for it: no reader opens it meanwhile (Reading).
        internal SemanticsMask Admitted(BoundType whole)
        {
            this.reading++;
            try
            {
                return binding.AdmittedSemantics(whole, this.scope!);
            }
            finally
            {
                this.reading--;
            }
        }

        // Whether the classes as they stand, whatever their states, make `type` one Type with the subject of a Semantics fact, an abstract Type (a node:
        // AddViewSeeds). A projection that a binding selects is that binding (SPEC 8.2.3 Structure), so it speaks as that, and not at all where that is no abstract
        // Type. No pair layer is asked here what it is (Target), for this answers that: one that is no node is one with none.
        internal bool MakesOne(BoundType subject, BoundType type)
        {
            var n = -1;
            for (var left = this.types.Count; left > 0 && this.node.TryGetValue(subject, out n) && this.selected.TryGetValue(n, out var binding); left--)
            {
                subject = binding;
            }

            return ReferenceEquals(subject, type) || (subject.IsAbstractType && this.node.TryGetValue(subject, out n) &&
                this.Find(n) == (this.node.TryGetValue(type, out var m) ? this.Find(m) : type.IsPairLayer ? -1 : this.ClassOf(type)));
        }

        // Verdict's Proven (SPEC 8.2.3): every pair at corresponding positions is SamePair, each distinct pair judged once (BU-55: linear in
        // the Types' distinct parts, not in the paths to them). A head's match (Binding.MatchHead) asks an open table too, in its grounds'
        // rounds: a yes there grows with the table, and a class that ends in an error is its premises'. `provisional`: a no that rests on an
        // Origin's while a declaration it read is not complete. `rests`: a no of two Types that are one but for pairs of Origins of which one
        // rests (Rests), the failed part the first of these rests on; the answer rests on it (SPEC 23.1.2). None where they differ elsewhere.
        // `leaves`: whether an agreement over a region or an anchor of a body, not proven, counts: for MatchHead alone, which says who asks it (HeadMatchKind's Left).
        internal bool Same(BoundType a, BoundType b) => this.Same(a, b, leaves: false, out _, out _);

        internal bool Same(BoundType a, BoundType b, bool leaves, out bool provisional, out Koto? rests)
        {
            var (start, same, outer) = (this.parts.Count, true, this.leaves);
            this.leaves = leaves;
            this.compared.Clear();
            this.meetProvisional = false;
            this.rests = null;
            this.parts.Add((a, b));
            for (var i = start; same && i < this.parts.Count; i++)
            {
                same = this.SamePair(this.parts[i].A, this.parts[i].B);
            }

            this.parts.RemoveRange(start, this.parts.Count - start);
            this.leaves = outer;
            provisional = !same && this.meetProvisional;
            rests = same ? this.rests : null;
            return same && rests is null;
        }

        // Whether two Types are one by the classes as they stand, whatever their states (Same asks for a proof): one class, or one head whose parts are so in turn
        // (SPEC 8.2.3), for a Type that is no node has none. An open table's too. Each pair of parts once.
        internal bool OneClass(BoundType x, BoundType y)
        {
            var start = this.onePairs.Count;
            var one = this.OneByParts(x, y, start);
            this.onePairs.RemoveRange(start, this.onePairs.Count - start);
            return one;
        }

        // SPEC 15.3.5, Virtual slots (PLAN G3474): whether two Types of one structure (SPEC 3.8's, which their reader compares) are one where any
        // two Origins that no Function Type quantifies count as one (freeAside): every pair of their parts meets, as in Same, but by its own parts
        // alone: a class relates no per-call Origin. A quantified Origin that differs in some Semantics cases alone is not shown to agree.
        internal bool SameButForFreeOrigins(BoundType a, BoundType b)
        {
            this.reading++;
            this.freeAside = true;
            try
            {
                return this.MeetParts(a, b);
            }
            finally
            {
                this.freeAside = false;
                this.reading--;
            }
        }

        // SPEC 8.2.3's Refuted (PLAN G866), read by the one table the premise meets read (Meet): a node stands for its class's Member
        // (R7-C2c2 c2-4); one class is no difference; an abstract Type (IsAbstractType) differs only as
        // a proper part; two constructors differ where their meet conflicts or a pair of their parts differs, or as a proper part.
        // The meet is the premises' own: a Function pair's quantification structure is a compared attribute (Correspond), while an
        // attribute's Unproven (Origins or lengths whose agreement is not proven) decides nothing.
        // Each pair is judged once in a query (as Same): a Type shares its parts, and a walk of them as a tree doubles at each level.
        internal bool Refuted(BoundType a, BoundType b)
        {
            var (start, refuted) = (this.parts.Count, false);
            this.compared.Clear();
            this.parts.Add((a, b));
            for (var i = start; !refuted && i < this.parts.Count; i++)
            {
                refuted = this.RefutedPair(this.parts[i].A, this.parts[i].B);
            }

            this.parts.RemoveRange(start, this.parts.Count - start);
            return refuted;
        }

        // Applies every premise, joins congruent nodes, and meets each class's constructor pairs, whose agreeing parts join, to a fixpoint:
        // the round that joins nothing judged the final classes, so its meets are the states (binding grounds add nodes within their bound,
        // BindingGrounds; a node a round adds records its least derivation, R7-M248). Each round is linear in the nodes plus the
        // class sizes' squares (constructors of one class only).
        internal void Close()
        {
            do
            {
                this.JoinPending();
                this.BindingGrounds();
                this.FamilyGrounds();
                this.MeetClasses();
            }
            while (this.pending.Count != 0);

            for (var i = 0; i < this.unbounded.Count; i++)
            {
                var root = this.Find(this.unbounded[i]);
                this.state[root] = Math.Max(this.state[root], Limit); // the closure limit's class (SPEC 8.3.3 Limits)
            }

            this.MarkCycles();
            for (var root = 0; root < this.types.Count; root++)
            {
                if (this.PremiseError(root) is not One and var error)
                {
                    this.provisional |= this.incompleteClass[root];
                    this.Worst = Math.Max(this.Worst, error);
                }
            }

            for (var n = 0; n < this.types.Count; n++)
            {
                this.familyNext.Add(-1);
                if (binding.IsFamily(this.types[n]))
                {
                    var key = this.FamilyKey(this.types[n]);
                    if (this.families.TryGetValue(key, out var first))
                    {
                        this.familyNext[n] = this.familyNext[first];
                        this.familyNext[first] = n;
                    }
                    else
                    {
                        this.families[key] = n;
                    }
                }
            }

            this.closed = true;
        }

        // SPEC 8.2.3, 15.6.4 (DECISIONS R7-M306): the classes of the view's whole premises with every Origin set aside: the least relation on
        // erased Types (TyCtxt.Erase) that holds this table's classes, those of every identity that the view's premises supply, closed under
        // replacement, decomposition and the binding grounds. Each step of a body is a
        // consequence of those rows, so two Types a body can make one, through any spelling of its scope, are Same in it. It proves nothing,
        // so no state is kept: a class in conflict holds in no instance, and any other error or limit, recorded where its premises stand,
        // leaves its Types possibly one. Limited where a ground passed its bound. The premises once per table (Open clears it);
        // `a` and `b` (erased) are added as nodes where they hold an abstract part (a node joins no two others) and the rounds run again
        // where one is new, each linear in the nodes plus the class sizes' squares. Its one reader is Binding.PremiseClassesOf.
        internal IdentityClasses OriginsAside(BoundType a, BoundType b)
        {
            var classes = this.aside ??= new IdentityClasses(binding);
            var counted = this.setAside ? classes.Work : 0;
            if (!this.setAside)
            {
                classes.Open(this.scope!);
                for (var n = 0; n < this.types.Count; n++)
                {
                    classes.Premise(binding.types.Erase(this.types[n]), binding.types.Erase(this.types[this.Find(n)]), this.Completion);
                }
            }

            foreach (var type in (ReadOnlySpan<BoundType>)[a, b])
            {
                if (type.HasAbstractPart)
                {
                    classes.Add(type);
                }
            }

            if (classes.state.Count != classes.types.Count)
            {
                classes.closed = false;
                classes.congruent.Clear();
                do
                {
                    classes.JoinPending();
                    classes.BindingGrounds();
                    classes.MeetClasses();
                }
                while (classes.pending.Count != 0);

                CollectionsMarshal.AsSpan(classes.state).Fill(One);
                CollectionsMarshal.AsSpan(classes.incompleteClass).Fill(false);
                classes.Limited |= classes.Cut;
                classes.closed = true;
                binding.IdentityClassWork += classes.Work - counted;
            }

            this.setAside = classes.Final;
            return classes;
        }

        // R7-C3 (design §3 R1; SPEC 8.2.3 Projections, 8.5.4): a Contract binds a family "for every a" (Iterator's `LentItem{step} is
        // Item`). Close publishes each family node at its own binder parameters (the clause a `T is C` premise supplies; IsFamily) by its
        // FamilyKey (the head and its components' classes, no Origin arguments). Once closed, an application with Origin arguments of no
        // node of its own whose FamilyKey has an entry in a final One class reads as that class's least non-family member by Order
        // (else, a class of families only, its least family member: H) instanced at the application's Origin arguments, and that one on in
        // the same way to the end, of a circle its least by Order; every other Type reads as itself, and so does an application whose form
        // leads back to it (LeadsBack). Every answer reads it (ClassOf, Same, Refuted; Binding's ClassForm and ClassKey); no class joins
        // after Close; kept per table.
        internal BoundType Applied(BoundType type)
        {
            if (!this.IsApplied(type))
            {
                return type;
            }

            if (!this.applied.TryGetValue(type, out var answer))
            {
                this.applied[type] = type; // what a part's class reads where it comes to this Type again (OneClass)
                var start = this.readOn.Count;
                for (answer = type; this.readOn.IndexOf(answer, start) < 0 && this.FamilyForm(answer) is var form && !this.LeadsBack(form, answer); answer = form)
                {
                    this.readOn.Add(answer);
                }

                for (var i = this.readOn.IndexOf(answer, start); i >= 0 && i < this.readOn.Count; i++)
                {
                    answer = Order(this.readOn[i], answer) < 0 ? this.readOn[i] : answer;
                }

                this.readOn.RemoveRange(start, this.readOn.Count - start);
                this.applied[type] = answer;
            }

            return answer;
        }

        // The Type that a Type is read as: a pair layer whose binder admits one Semantics as that Type (OwnerTarget, WithHead), a Function Type its form (Spelled), a
        // target or a layer made of a Type as made of that Type's form (Made). What a layer is, is a question
        // to the premises, whose look-up compares by this table, so a closed table asks once and keeps the answer; one that comes back to the layer reads it as written.
        // It reads the table meanwhile (Reading): one that is not memoized would be opened under its reader, a walk of the unifier among them.
        internal BoundType Target(BoundType type)
        {
            if (!this.closed || (type.Stands is null && !TryPairLayer(type, out _, out _)))
            {
                return this.ReadAs(type);
            }

            if (!this.targets.TryGetValue(type, out var target))
            {
                this.targets[type] = type;
                this.reading++;
                try
                {
                    this.targets[type] = target = this.ReadAs(type);
                }
                finally
                {
                    this.reading--;
                }
            }

            return target;
        }

        // The one class lookup (R7-C2c2 c2-4b, design R4.2): the class of a Type's target (SPEC 8.2.3's pair row), a node's root, else, once
        // the table is closed, the root of the node it is congruent with (the table's own congruence: Signature and Congruent over its
        // components' classes, the index the last Congruence round left), else -1. Answers for Types that are no node are kept per table.
        // R7-C3: a family application reads as its entry's instance (Applied). O-639 (e) A1c: internal, the one lookup by which 8.9.1's
        // unifier reads a Type of the view (Binding.MayUnify's identity input, with ConstructedMember and TypeOf).
        internal int ClassOf(BoundType type)
        {
            type = this.Applied(this.Target(type));
            if (this.node.TryGetValue(type, out var n))
            {
                return this.Find(n);
            }

            if (!this.closed || !this.Keyed(type))
            {
                return -1;
            }

            if (this.congruent.TryGetValue(type, out var known))
            {
                return known < 0 ? -1 : this.Find(known);
            }

            var found = -1;
            if (this.signatures.TryGetValue(this.Signature(type), out var first))
            {
                for (var m = first; m >= 0 && found < 0; m = this.signatureNext[m])
                {
                    found = this.Congruent(this.types[m], type) ? this.Find(m) : -1;
                }
            }

            this.congruent[type] = found;
            return found;
        }

        // O-639 (e) A1c: the constructed members (Constructs) of `root`'s class in member order, the first for `after` -1, else the next
        // after node `after`; -1 past the last. Read by Binding.MayUnify's identity input; the member lists are the last Members()', so a node
        // a round added since (a binding ground's, inside BindingGrounds' loop) is its own class's one member until the next Members().
        internal int ConstructedMember(int root, int after)
        {
            if (root >= this.head.Count)
            {
                return after < 0 && this.Constructs(root) ? root : -1;
            }

            var m = after < 0 ? this.constructed[root] : this.next[after];
            while (m >= 0 && !this.Constructs(m))
            {
                m = this.next[m];
            }

            return m;
        }

        internal BoundType TypeOf(int n) => this.types[n];

        // The gate's class read (Binding.Rests; O-639 (e) A1c, design §3.3 item 1): whether a node of `root`'s class is in RS (RS's base
        // holds the values held pending); a class holding a projection node not in RS records the node under the RS pass's test as its
        // reader (RestingPass). A node a round added since the last Members() is its own class's one member.
        internal bool RestingClass(int root)
        {
            var own = root >= this.head.Count;
            var projection = false;
            for (var m = own ? root : this.head[root]; m >= 0; m = own ? -1 : this.next[m])
            {
                if (this.resting.Contains(m))
                {
                    return true;
                }

                projection |= this.types[m].Kind == BoundTypeKind.AssociatedProjection;
            }

            if (projection && this.restTest >= 0)
            {
                this.restReaderLinks.Add((this.restTest, this.restReaders.TryGetValue(root, out var first) ? first : -1));
                this.restReaders[root] = this.restReaderLinks.Count - 1;
            }

            return false;
        }

        // An application of an associated Type with several Origin parameters.
        private static bool OverOrigins(BoundType type) => type is { Kind: BoundTypeKind.AssociatedProjection, OriginArguments.Count: > 1 };

        // SPEC 8.2.3's pair row: a pair layer whose admitted set includes `owner` may be its target itself (PairHead, ProperPart,
        // MarkCycleEdges). An empty set (8.3.4's Error, 8.3.1's contradictory evidence) admits no `owner`; PairHead decides it first.
        private static bool MayBeItsTarget(SemanticsMask admitted) => (admitted & SemanticsMask.Owner) != 0;

        private static int OperandCount(BoundOrigin origin) => origin.Kind == OriginKind.Intersection ? origin.Operands.Count : 1;

        private static BoundOrigin Operand(BoundOrigin origin, int i) => origin.Kind == OriginKind.Intersection ? origin.Operands[i] : origin;

        private static bool HasOperand(BoundOrigin meet, BoundOrigin operand)
        {
            for (var i = 0; i < OperandCount(meet); i++)
            {
                if (ReferenceEquals(Operand(meet, i), operand))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool Distinct(Binding binding, BoundType a, BoundType b, uint query)
        {
            if (ReferenceEquals(a, b) || !Known(a) || !Known(b) || binding.signaturePairs.TryGet((a, b), query, out _))
            {
                return false; // A pair met again has no difference: the first one ends the walk.
            }

            if (!SameHead(binding.types, a, b))
            {
                return true;
            }

            for (var i = 0; i < a.Components.Count; i++)
            {
                if (Distinct(binding, a.Components[i], b.Components[i], query))
                {
                    return true;
                }
            }

            binding.signaturePairs.Set((a, b), query, ConstraintProof.Unknown);
            return false;
        }

        private static bool SameHead(TyCtxt types, BoundType x, BoundType y)
            => x.Kind == y.Kind && ReferenceEquals(x.Symbol, y.Symbol) && x.Semantics == y.Semantics && x.Components.Count == y.Components.Count &&
            types.SameContext(x, y) && (x.Kind != BoundTypeKind.Primitive || ReferenceEquals(x, y)) &&
            x.OriginArguments.Count == y.OriginArguments.Count && LengthsAgree(x, y) != ConstraintProof.Refuted;

        // Whether `part` is `type` up to structure or is reached from it by steps into components, a pair layer's target included; an
        // abstract Type and a family end a route (ProperPart's walk).
        private bool Reaches(BoundType part, BoundType type)
        {
            if (!this.groupSeen.Add(type))
            {
                return false; // read already in this query
            }

            if (this.SameStructure(part, type))
            {
                return true;
            }

            if (TryPairLayer(type, out _, out var target))
            {
                return this.Reaches(part, target);
            }

            if (type.IsAbstractType || type.Kind == BoundTypeKind.SemanticsAdaptation)
            {
                return false;
            }

            for (var i = 0; i < type.Components.Count; i++)
            {
                if (this.Reaches(part, type.Components[i]))
                {
                    return true;
                }
            }

            return false;
        }

        // SPEC 8.2.3, 3.8: two Types of one structure, their Origins aside (SameExceptOrigins at every layer).
        private bool SameStructure(BoundType a, BoundType b)
        {
            if (ReferenceEquals(a, b))
            {
                return true;
            }

            if (!binding.types.SameExceptOrigins(a, b))
            {
                return false;
            }

            for (var i = 0; i < a.Components.Count; i++)
            {
                if (!this.SameStructure(a.Components[i], b.Components[i]))
                {
                    return false;
                }
            }

            return true;
        }

        // The member that answers for a class of families (LeastMember), with its parts in their forms.
        private BoundType? FamilyMember(int root)
        {
            // Inside Close's rounds the classes still join, so the answer is kept only once closed.
            if (!this.closed || !this.familyMembers.TryGetValue(root, out var answer))
            {
                answer = this.LeastMember(root, out _);
                if (this.closed)
                {
                    this.familyMembers[root] = answer; // what a part's form reads where it comes to this class again
                    this.familyMembers[root] = answer = answer is null ? null : binding.FormParts(answer, this);
                }
            }

            return answer;
        }

        // Whether a closed table reads a Type by its family: an application that is no node, with Origin arguments or, where a deep pattern
        // stands, below some.
        private bool IsApplied(BoundType type)
            => this.closed && type.Kind == BoundTypeKind.AssociatedProjection && (type.OriginArguments.Count != 0 || this.deep.Count != 0) && !this.node.ContainsKey(type);

        // What the entry of an application's family gives it (Applied); the Type itself where it has none.
        private BoundType FamilyForm(BoundType type)
        {
            if (this.IsApplied(type) && this.FamilyNode(type) is >= 0 and var family)
            {
                return this.AtFamily(family, type);
            }

            // Its form names a deep pattern, with its subject as written or as that one's family gives it.
            if (this.DeepForm(type) is { } form)
            {
                return form;
            }

            if (this.deep.Count != 0 && this.IsApplied(type) && this.Applied(type.Components[0]) is var subject && !ReferenceEquals(subject, type.Components[0]))
            {
                type = binding.types.Rebuild(type, [subject, type.Components[1]], type.Origin, (BoundOrigin[])type.OriginArguments);
                return this.DeepForm(type) ?? type;
            }

            return type;
        }

        // What a deep pattern that an application is one of gives it, at the Origins of `type`; null where none does.
        private BoundType? DeepForm(BoundType type)
        {
            for (var link = this.IsApplied(type) ? this.DeepLink(type) : -1; link >= 0; link = this.deepLinks[link].Next)
            {
                var (pattern, prefix, _) = this.deepLinks[link];
                if (ReferenceEquals(prefix, this.types[pattern]) && this.ListedRoot(prefix) is >= 0 and var root && this.FamilyMember(root) is { } member &&
                    this.AtPrefix(member, prefix, type) is { } form && !ReferenceEquals(form, type))
                {
                    return form;
                }
            }

            return null;
        }

        // What the class of the family `family` gives its application `type`, at the Origins of `type`; the Type itself where it gives none.
        private BoundType AtFamily(int family, BoundType type)
            => this.ListedRoot(this.types[family]) is >= 0 and var root && this.FamilyMember(root) is { } own ? binding.AtApplication(own, this.types[family], type) : type;

        // The node of an application's family, for an application that is a node itself too, else -1.
        private int FamilyNode(BoundType type)
        {
            var m = this.closed && type is { Kind: BoundTypeKind.AssociatedProjection, OriginArguments.Count: not 0 } && this.families.TryGetValue(this.FamilyKey(type), out var first) ? first : -1;
            while (m >= 0 && !this.SameFamily(this.types[m], type))
            {
                m = this.familyNext[m];
            }

            return m;
        }

        // `member`, a Type of a class that a pattern states, at the application `type` of its prefix `prefix`; null where it is none.
        private BoundType? AtPrefix(BoundType member, BoundType prefix, BoundType type)
        {
            var start = binding.familyParameters.Count;
            var application = binding.ApplicationOf(prefix, type);
            var at = application is null ? null : binding.SubstituteStoredOrigins(member, type.Symbol!.Declaration, [], binding.FamilyImages(start));
            binding.LeaveFamily(start);
            return application is not null && this.OneClass(application, type) ? at : null;
        }

        // A pattern with a family link below its outermost one (`T.X{o}.Item`): no FamilyKey names its applications, their forms do (FileDeep).
        private bool IsDeep(BoundType type) => type.Kind == BoundTypeKind.AssociatedProjection && binding.IsFamilyPattern(type.Components[0]);

        private int DeepLink(BoundType type) => this.deep.Count == 0 ? -1 : this.deep.GetValueOrDefault(this.DeepKey(type), -1);

        // What a pattern and its applications share: the projections down to the first family (a link with Origin arguments), and the class of the Type before it,
        // whatever its name (SPEC 8.2.3). AtPrefix confirms the pattern. It is SubjectKey's question while the table is open, when no class has its key yet.
        private (int Chain, int Class) DeepKey(BoundType type)
        {
            var (chain, key) = (0, (0, -1));
            for (; type.Kind == BoundTypeKind.AssociatedProjection; type = type.Components[0])
            {
                chain = HashCode.Combine(chain, type.Symbol);
                key = type.OriginArguments.Count != 0 ? (chain, this.ComponentClass(type.Components[0])) : key;
            }

            return key;
        }

        // Files a deep pattern under its own key and under that of each prefix that is a family's application.
        private void FileDeep(int pattern)
        {
            for (var prefix = this.types[pattern]; prefix.Kind == BoundTypeKind.AssociatedProjection; prefix = prefix.Components[0])
            {
                if (ReferenceEquals(prefix, this.types[pattern]) || binding.IsFamily(prefix))
                {
                    var key = this.DeepKey(prefix);
                    this.deepLinks.Add((pattern, prefix, this.deep.GetValueOrDefault(key, -1)));
                    this.deep[key] = this.deepLinks.Count - 1;
                }
            }
        }

        // SPEC 8.5.3, 8.2.3: what a deep pattern's class says at each application of it that is a node, and at each of a prefix of it that another
        // Type of its class may name (`V.Item` where V is `T.X{a}`): the pattern there is one Type with each member of its class there, or with
        // the least of a class of patterns alone. Each join is a class's from the next round on, so the rounds end when none is new.
        private void DeepGrounds(int count)
        {
            for (var n = 0; n < count && this.deep.Count != 0; n++)
            {
                var type = this.types[n];
                for (var link = type.Kind == BoundTypeKind.AssociatedProjection ? this.DeepLink(type) : -1; link >= 0; link = this.deepLinks[link].Next)
                {
                    var (pattern, prefix, _) = this.deepLinks[link];
                    var root = this.Find(pattern);
                    if (ReferenceEquals(prefix, type) || this.next[this.head[root]] < 0 || (!ReferenceEquals(prefix, this.types[pattern]) && this.next[this.head[this.Find(n)]] < 0) ||
                        this.AtPrefix(this.types[pattern], prefix, type) is not { } applied)
                    {
                        continue;
                    }

                    var at = this.Add(applied);
                    var own = this.LeastMember(root, out var families) is var least && families ? least : null;
                    for (var m = this.head[root]; m >= 0; m = this.next[m])
                    {
                        if (own is null ? !binding.IsFamilyPattern(this.types[m]) : ReferenceEquals(this.types[m], own))
                        {
                            var member = this.Add(this.AtPrefix(this.types[m], prefix, type)!);
                            if (this.Find(member) != this.Find(at))
                            {
                                this.pending.Add((at, member));
                            }
                        }
                    }
                }
            }
        }

        // Whether a form, read part by part with each application in its own form, comes to `type` again (`associate X{origin o} is S<Self.X{o}>`
        // makes X{o} its own N): it says nothing of `type`, and no walk through it would end (SPEC 8.2.3, Cycles: no error).
        private bool LeadsBack(BoundType form, BoundType type, HashSet<BoundType>? met = null)
        {
            for (var i = 0; !ReferenceEquals(form, type) && i < form.Components.Count; i++)
            {
                for (var part = this.Target(form.Components[i]); !this.node.ContainsKey(part) && (met ??= new(ReferenceEqualityComparer.Instance)).Add(part); part = this.FamilyForm(part))
                {
                    // The parts first: the form of one that names `type` would be read by `type`'s own (FamilyKey).
                    if (ReferenceEquals(part, type) || this.LeadsBack(part, type, met))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        // A node that is a constructor of its class (R7-C2c2 c2-4b, design R4.1): no abstract Type (IsAbstractType; the original `s/T`
        // is a pair application) and no pair layer admitting exactly `owner` (that one is its target). The one classification the class
        // graph's edges and cycles (Walk, MarkCycleEdges), the meets (MeetMembers), the binding grounds and the Member (Scanned) read.
        private bool Constructs(int n) => !this.types[n].IsAbstractType && !this.transparent[n];

        // A node's edges in the class graph, EdgeCount of them: SPEC 8.3.3's expansion steps of its Type (ExpansionCount, ExpansionPart),
        // none for a pair layer that is its target (no constructor; never a projection). Only a constructor's edges mark a cycle
        // (MarkCycleEdges): a cycle of projection arguments alone never grows a Type (R7-C2c2 c2-4b, design R2.1, RB2).
        private int EdgeCount(int n) => this.transparent[n] ? 0 : ExpansionCount(this.types[n]);

        private BoundType Edge(int n, int i) => ExpansionPart(this.types[n], i);

        // Target's answer as the classes stand.
        private BoundType ReadAs(BoundType type) => binding.Spelled(binding.WithHead(binding.OwnerTarget(this.Made(type), this.scope!), this.scope!));

        // SPEC 8.1.1, 8.2.3: a target or a layer made of an abstract Type (BoundType.Stands) is made of the form that the classes give that Type (FormedOver): the
        // target of `Q.Item` is `U` where `Q.Item` is `s/U`. Any member with a form says it, since they are one Type; where none has one, or the class is in error, it
        // stays, one with what is made of each other member (OneSelector).
        private BoundType Made(BoundType type)
        {
            var root = type.Stands is { } stands ? this.ClassOf(stands) : -1;
            var m = root < 0 || (this.closed && this.state[root] != One) ? -1 : root < this.head.Count ? this.head[root] : root;
            while (m >= 0 && this.types[m].IsAbstractType)
            {
                m = this.next[m];
            }

            return m < 0 ? type : binding.FormedOver(type, type.Stands!, this.types[m]);
        }

        // Whether two Types of one kind have one symbol or are made of Types of one class: a Type is replaced by an identical one there too (SPEC 8.2.3).
        private bool OneSelector(BoundType x, BoundType y)
            => ReferenceEquals(x.Symbol, y.Symbol) || (x.Stands is { } a && y.Stands is { } b && this.ComponentClass(a) is >= 0 and var root && root == this.ComponentClass(b));

        // A component's class, as Signature and Congruent compare it: a node's root (no target read: an owner-only application node is
        // joined with its target), else ClassOf.
        private int ComponentClass(BoundType component)
            => this.node.TryGetValue(component, out var n) ? this.Find(n) : this.ClassOf(component);

        // Whether a part of a Function Type holds an Origin that a Function Type around the part quantifies, in any Origin slot. One that a
        // Function Type in the part quantifies (BoundType.Binder) is that one's own, whatever its depth: `(U) -> i32` and
        // `((ref/i32) -> i32) -> i32` may be one Type (SPEC 8.2.3, 15.3.4).
        private bool Carries(BoundType type)
        {
            var enclosing = this.inside.Count;
            if (type is { Kind: BoundTypeKind.Function, Binder: { } binder })
            {
                this.inside.Add(binder);
            }

            var carries = this.Carried(this.Slot(type).Slot);
            var origins = binding.PartsOf(type).Origins;
            for (var i = 0; !carries && i < origins.Count; i++)
            {
                carries = this.Carried(origins[i]);
            }

            for (var i = 0; !carries && i < Arity(type); i++)
            {
                carries = this.Carries(Component(type, i));
            }

            this.inside.RemoveRange(enclosing, this.inside.Count - enclosing);
            return carries;
        }

        private bool Carried(BoundOrigin? origin)
        {
            for (var i = 0; origin is { Kind: OriginKind.Intersection } && i < origin.Operands.Count; i++)
            {
                if (this.Carried(origin.Operands[i]))
                {
                    return true;
                }
            }

            return origin is { Kind: not OriginKind.Intersection, IsPerCall: true } && !this.inside.Contains(origin.Binder!);
        }

        // A round's joins (Close, OriginsAside): every pending pair, then the congruent nodes; then each class's members.
        private void JoinPending()
        {
            for (var i = 0; i < this.pending.Count; i++)
            {
                this.Union(this.pending[i].A, this.pending[i].B);
            }

            this.pending.Clear();
            this.Congruence();
            this.Members();
        }

        // A round's meets: every class's state, its constructor pairs' agreeing parts pending for the next round (MeetMembers).
        private void MeetClasses()
        {
            this.state.Clear();
            for (var n = 0; n < this.types.Count; n++)
            {
                this.state.Add(One);
            }

            for (var root = 0; root < this.types.Count; root++)
            {
                this.MeetMembers(root);
            }

            this.PairGrounds();
        }

        // SPEC 8.1.1, 8.2.3 Structure, 8.3.4, 13.5.5: a node that waits for the classes is the Type that they make it (Target) from the next round on: a pair layer
        // whose set they leave one Semantics, and a target or a layer made of a Type that they give a form (Made). Asked once the other
        // grounds are at rest, for one more premise can empty a set. It joins two Types that one premise about a member of the layer's class makes one, never on
        // the strength of the joining itself, and each node once, so the rounds end.
        private void PairGrounds()
        {
            var count = this.pending.Count == 0 ? this.waiting.Count : 0;
            for (var i = 0; i < count;)
            {
                var n = this.waiting[i];
                var target = this.Target(this.types[n]);
                if (ReferenceEquals(target, this.types[n]))
                {
                    i++;
                    continue;
                }

                this.waiting.RemoveAt(i);
                count--;
                this.transparent[n] = true;
                this.pending.Add((n, this.Add(target)));
            }
        }

        // The class's constructor pairs (an owner-only pair application is no constructor): an agreeing pair's parts join, and the state
        // is the worst meet. A "no" that more premises may turn marks the class incomplete. A member that is neither a constructor nor an application
        // that needs a cover (OverOrigins) meets every other one.
        private void MeetMembers(int root)
        {
            for (var i = this.head[root]; i >= 0; i = this.next[i])
            {
                var constructs = this.Constructs(i);
                for (var j = constructs || OverOrigins(this.types[i]) ? this.next[i] : -1; j >= 0; j = this.next[j])
                {
                    this.meetProvisional = false;
                    var start = this.parts.Count;
                    var meet = constructs && this.Constructs(j) ? this.Meet(this.types[i], this.types[j]) : this.Covered(root, i, j) ? One : Unproven;
                    this.incompleteClass[root] |= meet != One && this.meetProvisional;
                    for (var k = start; meet == One && k < this.parts.Count; k++)
                    {
                        var (p, q) = (this.node[this.parts[k].A], this.node[this.parts[k].B]);
                        if (this.Find(p) != this.Find(q))
                        {
                            this.pending.Add((p, q));
                        }
                    }

                    this.parts.RemoveRange(start, this.parts.Count - start);
                    this.state[root] = Math.Max(this.state[root], meet);
                }
            }
        }

        // SPEC 8.2.3, Equivalents (DECISIONS Q98): whether members `i` and `j` may be one Type for every Origin argument. Two applications of one
        // associated Type, one of them at Origin parameters of an associated-Type declaration, each at most once, need a member that is one
        // Type at both: an equivalent, or one of the two itself. Applications at given Origins need none, nor does an associated Type with one
        // Origin parameter, whose application at `static` is an equivalent.
        private bool Covered(int root, int i, int j)
        {
            var (x, y) = (this.types[i], this.types[j]);
            if (!OverOrigins(x) || !this.SameFamily(x, y))
            {
                return true;
            }

            // From `y` too, unless the two only exchange their arguments: then it asks the same again.
            return (!AtParameters(x) && !AtParameters(y)) || OneAtBoth(x, y) || (y.OriginArguments.Except(x.OriginArguments).Any() && OneAtBoth(y, x));

            bool OneAtBoth(BoundType x, BoundType y)
            {
                for (var m = AtParameters(x) ? this.head[root] : -1; m >= 0; m = this.next[m])
                {
                    if (this.MeetParts(this.types[m], binding.AtApplication(this.types[m], x, y)))
                    {
                        return true;
                    }
                }

                return false;
            }

            // Whether every Origin argument is an Origin parameter of one associated Type, each at most once.
            bool AtParameters(BoundType type)
                => type.OriginArguments[0] is { Kind: OriginKind.Parameter, Binder: { } owner } && binding.AssociatedParameters(owner).Length != 0 &&
                    type.OriginArguments.All(x => x.Kind == OriginKind.Parameter && ReferenceEquals(x.Binder, owner)) && type.OriginArguments.Distinct().Count() == type.OriginArguments.Count;
        }

        // Whether every pair of the two Types' parts meets, by its own parts alone (SameButForFreeOrigins, Covered).
        private bool MeetParts(BoundType a, BoundType b)
        {
            var (start, same) = (this.parts.Count, true);
            this.compared.Clear();
            this.parts.Add((a, b));
            for (var i = start; same && i < this.parts.Count; i++)
            {
                var (x, y) = this.parts[i];
                same = ReferenceEquals(x, y) || !this.compared.Add((x, y)) || this.Meet(x, y) == One;
            }

            this.parts.RemoveRange(start, this.parts.Count - start);
            return same;
        }

        // The head with its components' class ids and its compared attributes by reference: equal keys are one Type (SPEC 8.2.3 replacement).
        private int Signature(BoundType type)
        {
            var hash = this.FamilyKey(type);
            var origins = binding.PartsOf(type).Origins;
            for (var i = 0; i < origins.Count; i++)
            {
                hash = HashCode.Combine(hash, OriginKey(origins[i], this.scope!));
            }

            return hash;
        }

        // Whether congruence joins `type` with another node: one with components or made of a Type, and in a selection's view, where Types that differ in Origins alone
        // are one (SPEC 10.1), one with an Origin.
        private bool Keyed(BoundType type)
            => (type.Components.Count != 0 && type.Kind != BoundTypeKind.Primitive) || type.Stands is not null || (this.scope!.ReadsNoOrigin && type.CarriesOrigin);

        // Signature without the Origin arguments (R7-C3 R1: a family's key, SameFamily's hash); a held instance by its erased form, as
        // SameContext compares it (SPEC 8.2.3, R7-P7b-2).
        private int FamilyKey(BoundType type)
        {
            var hash = HashCode.Combine(type.Kind, type.Stands is { } stands ? this.ComponentClass(stands) : type.Symbol?.GetHashCode() ?? 0, type.Semantics, type.Length, type.LengthExpression, OriginKey(type.Origin, this.scope!), binding.types.HeldInstance(type) is { } x ? binding.types.Erase(x) : (object?)type.InstanceContext);
            for (var i = 0; i < type.Components.Count; i++)
            {
                hash = HashCode.Combine(hash, this.ComponentClass(type.Components[i]));
            }

            return hash;
        }

        private void Congruence()
        {
            var joined = true;
            while (joined)
            {
                joined = false;
                this.signatures.Clear();
                this.signatureNext.Clear();
                for (var n = 0; n < this.types.Count; n++)
                {
                    this.signatureNext.Add(-1);
                    if (!this.Keyed(this.types[n]))
                    {
                        continue;
                    }

                    var key = this.Signature(this.types[n]);
                    if (!this.signatures.TryGetValue(key, out var first))
                    {
                        this.signatures[key] = n;
                        continue;
                    }

                    var match = -1;
                    for (var m = first; m >= 0 && match < 0; m = this.signatureNext[m])
                    {
                        match = this.Congruent(this.types[m], this.types[n]) ? m : -1;
                    }

                    if (match >= 0)
                    {
                        joined |= this.Union(match, n);
                    }
                    else
                    {
                        this.signatureNext[n] = this.signatureNext[first];
                        this.signatureNext[first] = n;
                    }
                }
            }
        }

        // R7-C2c2 c2-4 (design RB3): a projection node whose subject's class has a constructor member with a binding its head selects
        // for it (SelectedBindings' gate: declarations, this table's classes and RS and the held agreements, no proof but the held agreement's, within this
        // table's prohibition; O-639 (e) A1c) is joined with that binding's instance, as a premise is; once per (node, instance), so its
        // pending union starts the next round as decomposition's do, and the rounds end when one joins nothing. A binding not yet complete makes the table Provisional (W7). The bound (SPEC 8.3.3
        // Limits): the nodes a ground adds remember the binding (conforming declaration, associated Type) and the node it grounded (a node
        // a round adds records its least derivation, Derive; R7-M248); a chain uses one binding at most PremiseClosureLimit times,
        // whatever the spelling of its Types (ground-dec2 and its directly spelled twin alike). A
        // ground past it is not taken and its class is in state Limit, recorded once at the declaration as AnalysisLimit_Kd
        // (a Resource record); a growing expansion (`associate C.X is Option<G<Option<A>>.(C).X>`) and a descent deeper than the limit
        // (ground-deep) reach it alike. Finite: each binding is used a bounded number of times along any chain.
        // R7-C3 (B4; SPEC 8.2.3 Projections, 8.5.4): a family application that is a node of its own (a premise's side, `U.(L).Lent{b}`)
        // is its family's instance at its Origin arguments, as Applied reads one of no node: once per node it joins that instance (the
        // family class's least non-family member instanced at its Origin arguments) inside the rounds, as a binding ground does; no class
        // joins after Close. It reads FamilyMember, the one instance rule Applied reads (a class of families only answers its least
        // family member), and skips only the node itself; each node is grounded once, so the rounds end.
        private void FamilyGrounds()
        {
            var count = this.types.Count;
            this.roundFamilies.Clear();
            this.roundNext.Clear();
            this.deep.Clear();
            this.deepLinks.Clear();
            for (var m = 0; m < count; m++)
            {
                this.roundNext.Add(-1);
                if (this.IsDeep(this.types[m]))
                {
                    this.FileDeep(m);
                }

                if (binding.IsFamily(this.types[m]))
                {
                    var key = this.FamilyKey(this.types[m]);
                    this.roundNext[m] = this.roundFamilies.TryGetValue(key, out var first) ? first : -1;
                    this.roundFamilies[key] = m;
                }
            }

            for (var n = 0; n < count && this.roundFamilies.Count != 0; n++)
            {
                var type = this.types[n];
                if (type.Kind != BoundTypeKind.AssociatedProjection || type.OriginArguments.Count == 0 || binding.IsFamily(type) || this.familyGrounded.Contains(n) ||
                    !this.roundFamilies.TryGetValue(this.FamilyKey(type), out var first))
                {
                    continue;
                }

                for (var m = first; m >= 0; m = this.roundNext[m])
                {
                    if (!this.SameFamily(this.types[m], type))
                    {
                        continue;
                    }

                    if (this.Find(m) != this.Find(n) && this.FamilyMember(this.Find(m)) is { } member &&
                        binding.AtApplication(member, this.types[m], type) is var instance && !ReferenceEquals(instance, type))
                    {
                        this.familyGrounded.Add(n);
                        this.pending.Add((n, this.Add(instance)));
                    }

                    break;
                }
            }

            this.DeepGrounds(count);
            if (this.types.Count != count)
            {
                this.Members(); // the instances' new nodes are classes of their own until the next round joins them
            }
        }

        // A class's least member by Order that is no family, else its least family (`families`; H: a class of families bound to each other; that family's own entry is
        // this class again, by congruence, so no second hop reads anything new), each by its subject's first name (Ranked), so that no choice turns on which of a
        // Type's names a clause writes. Where that is an application of a family of this class, a law about the family's own applications, it is the one that covers
        // most (SPEC 8.2.3, Equivalents): `X{p, o}` ranks before `X{o and p, o and p}`, which reads both orders as one, and stands in some tables of a view alone. A
        // projection joined with its binding is that binding (Projections), which an instance of it, no node, would not have.
        private BoundType? LeastMember(int root, out bool families)
        {
            (BoundType? own, BoundType? rank, families) = (null, null, true);
            for (var m = this.head[root]; m >= 0; m = this.next[m])
            {
                if (this.selected.ContainsKey(m))
                {
                    continue;
                }

                var (type, named) = (this.types[m], this.Ranked(this.types[m]));
                var family = binding.IsFamilyPattern(type) || binding.IsFamily(named);
                if (own is null || (family == families ? (Order(named, rank!), Order(type, own)).CompareTo((0, 0)) < 0 : families))
                {
                    (own, rank, families) = (type, named, family);
                }
            }

            var node = own is { Kind: BoundTypeKind.AssociatedProjection, OriginArguments.Count: > 1 } ? this.head[root] : -1;
            while (node >= 0 && !(binding.IsFamily(this.types[node]) && this.SameFamily(this.types[node], own!)))
            {
                node = this.next[node];
            }

            for (var m = node >= 0 ? this.head[root] : -1; m >= 0; m = this.next[m])
            {
                var type = this.types[m];
                if (this.SameFamily(type, own!) && !this.selected.ContainsKey(m) && binding.IsFamilyPattern(type) == binding.IsFamilyPattern(own!) && Covers(type, own!) && !Covers(own!, type))
                {
                    own = type;
                }
            }

            return own;

            // Whether `x` is one Type at every two applications at which `y` is: each of its Origins is a meet of Origins of `y`.
            static bool Covers(BoundType x, BoundType y) => x.OriginArguments.All(origin => Enumerable.Range(0, OperandCount(origin)).All(i =>
                y.OriginArguments.Any(from => HasOperand(from, Operand(origin, i)) && Enumerable.Range(0, OperandCount(from)).All(k => HasOperand(origin, Operand(from, k))))));
        }

        // A projection at the least Type by Order that its subject is one with (SPEC 8.2.3); any other Type as it is.
        private BoundType Ranked(BoundType type)
        {
            if (type.Kind != BoundTypeKind.AssociatedProjection || !this.node.TryGetValue(type.Components[0], out var subject))
            {
                return type;
            }

            var least = type.Components[0];
            for (var m = this.head[this.Find(subject)]; m >= 0; m = this.next[m])
            {
                least = Order(this.types[m], least) < 0 ? this.types[m] : least;
            }

            return ReferenceEquals(least, type.Components[0]) ? type : binding.types.Rebuild(type, [least, type.Components[1]], type.Origin, (BoundOrigin[])type.OriginArguments);
        }

        // O-639 (e) A1c (r8 §4.4; design §3.2): grounded per (node, instance), so a node whose second selected path passes its gate in a
        // later round is grounded again; an instance joined is not joined again, so the rounds still end when one joins nothing. The gate
        // reads this table (its union-find and member lists, current: Members() ran before) and, in an inference's view, the round's RS.
        private void BindingGrounds()
        {
            var count = this.types.Count;
            if (binding.InferenceRequestOpen)
            {
                this.RestingPass(count); // outside a request RS's base is empty: no pass in certain views
            }

            for (var n = 0; n < count; n++)
            {
                var type = this.types[n];
                if (type.Kind != BoundTypeKind.AssociatedProjection || !this.node.TryGetValue(type.Components[0], out var subject))
                {
                    continue;
                }

                var root = this.Find(subject);
                for (var m = this.ConstructedMember(root, -1); m >= 0; m = this.ConstructedMember(root, m))
                {
                    var bindings = binding.bindingScratch;
                    var start = bindings.Count;
                    var selection = binding.OuterSelection(this.types[m], type, this, n); // its reads removed; its rows in `bindings` stay until below
                    this.provisional |= selection.Pending;
                    if (selection.Limited && !this.unbounded.Contains(n))
                    {
                        this.unbounded.Add(n); // the asker's ground left untaken (Cut's contract, SPEC 8.3.3 Limits)
                    }

                    if (binding.FirstInstanceRow(start) < 0)
                    {
                        bindings.RemoveRange(start, bindings.Count - start); // no row with an instance
                        continue;
                    }

                    var use = (this.types[m].Symbol!, type.Symbol!, n);
                    for (var k = start; k < bindings.Count; k++)
                    {
                        if (bindings[k].Instance is not { } instance || !this.grounded.Add((n, instance)))
                        {
                            continue; // no instance, or joined already (an earlier round, or a repeated instance)
                        }

                        if (this.PastClosureLimit(n, use.Item1, use.Item2))
                        {
                            if (!this.unbounded.Contains(n))
                            {
                                this.unbounded.Add(n);
                            }

                            continue;
                        }

                        var at = this.Add(instance);
                        this.pending.Add((n, at)); // each binding a ground of the node
                        this.selected.TryAdd(n, instance);
                        this.Derive(at, count, use);
                    }

                    bindings.RemoveRange(start, bindings.Count - start);
                    break;
                }
            }

            if (this.types.Count != count)
            {
                this.Members(); // the instances' new nodes are classes of their own until the next round joins them
            }
        }

        // O-639 (e) A1c (U-SPEC (4) (b), (c); design §3.2 item 2, review C5): RS, the projection nodes resting in an inference's view, grown
        // to its fixpoint under the round's classes by a worklist before the round grounds: each projection node not in RS is tested once
        // (SelectedBindings' `rests`; its instances and `pending` are the grounding pass's and are dropped here, its agreement reads hit the
        // memo keys the grounding pass reads); a node whose walks read a class holding a projection node not in RS is that class's reader
        // (RestingClass), tested once more when a node of the class enters RS. RS only grows (every read grows with the view); work linear
        // in the tests' walks plus the reader records.
        private void RestingPass(int count)
        {
            this.restReaders.Clear();
            this.restReaderLinks.Clear();
            this.restWork.Clear();
            for (var n = count - 1; n >= 0; n--)
            {
                if (this.types[n].Kind == BoundTypeKind.AssociatedProjection && !this.resting.Contains(n))
                {
                    this.restWork.Add(n);
                }
            }

            while (this.restWork.Count != 0)
            {
                var n = this.restWork[^1];
                this.restWork.RemoveAt(this.restWork.Count - 1);
                if (this.resting.Contains(n) || !this.TestRests(n))
                {
                    continue;
                }

                this.resting.Add(n);
                if (this.restReaders.Remove(this.Find(n), out var link))
                {
                    for (; link >= 0; link = this.restReaderLinks[link].Next)
                    {
                        this.restWork.Add(this.restReaderLinks[link].Node);
                    }
                }
            }
        }

        // Whether the projection node `n` rests (SelectedBindings' `rests` on each member it is selected on, ProjectionMember; the node's own
        // gate, asker n; its instances, reads, `pending` and limit are the grounding pass's), `n` recorded as the reader of each class its walks
        // read (RestingClass).
        private bool TestRests(int n)
        {
            var outer = this.restTest;
            this.restTest = n;
            try
            {
                var rests = false;
                for (var at = -1; !rests && binding.ProjectionMember(this.types[n], this, ref at) is { } member;)
                {
                    var start = binding.bindingScratch.Count;
                    rests = binding.OuterSelection(member, this.types[n], this, n).Rests;
                    binding.bindingScratch.RemoveRange(start, binding.bindingScratch.Count - start);
                }

                return rests;
            }
            finally
            {
                this.restTest = outer;
            }
        }

        // R7-M248 (SPEC 8.3.3 Limits): a node this round added (index from `round`) records, among the round's derivations reaching it, the
        // one whose use vector is least (Less), so whether a chain reaches PremiseClosureLimit reads no round or check order. A node of an
        // earlier round, a premise's or a seed's keeps its record (none: a root); an older node's parts are older. Each node once per call.
        private void Derive(int at, int round, (BindingSymbol Owner, BindingSymbol Associated, int From) use)
        {
            this.deriveSeen.Clear();
            this.deriveWalk.Add(at);
            while (this.deriveWalk.Count != 0)
            {
                var k = this.deriveWalk[^1];
                this.deriveWalk.RemoveAt(this.deriveWalk.Count - 1);
                if (k < round || !this.deriveSeen.Add(k))
                {
                    continue;
                }

                if (!this.groundOrigin.TryGetValue(k, out var known) || this.Less(use, known))
                {
                    this.groundOrigin[k] = use;
                }

                for (var i = 0; i < Arity(this.types[k]); i++)
                {
                    this.deriveWalk.Add(this.node[Component(this.types[k], i)]);
                }
            }
        }

        // Whether derivation a's use vector (its own use plus its From's recorded chain) is less than b's: at the least (declaration,
        // associated Type) pair, by SymbolOrder of each (declaration order, which SPEC 8.3.3 lets a limit read), whose counts differ, a has fewer.
        private bool Less((BindingSymbol Owner, BindingSymbol Associated, int From) a, (BindingSymbol Owner, BindingSymbol Associated, int From) b)
        {
            this.uses.Clear();
            Count(a, 1);
            Count(b, -1);
            var least = -1;
            for (var i = 0; i < this.uses.Count; i++)
            {
                if (this.uses[i].Net != 0 && (least < 0 || PairOrder(this.uses[i], this.uses[least]) < 0))
                {
                    least = i;
                }
            }

            return least >= 0 && this.uses[least].Net < 0;

            void Count((BindingSymbol Owner, BindingSymbol Associated, int From) d, int sign)
            {
                for (var more = true; more; more = this.groundOrigin.TryGetValue(d.From, out d))
                {
                    var i = 0;
                    while (i < this.uses.Count && !(ReferenceEquals(this.uses[i].Owner, d.Owner) && ReferenceEquals(this.uses[i].Associated, d.Associated)))
                    {
                        i++;
                    }

                    if (i == this.uses.Count)
                    {
                        this.uses.Add((d.Owner, d.Associated, 0));
                    }

                    this.uses[i] = this.uses[i] with { Net = this.uses[i].Net + sign };
                }
            }

            static int PairOrder((BindingSymbol Owner, BindingSymbol Associated, int Net) x, (BindingSymbol Owner, BindingSymbol Associated, int Net) y)
                => SymbolOrder(x.Owner, y.Owner) is var c && c != 0 ? c : SymbolOrder(x.Associated, y.Associated);
        }

        // Whether grounding node n through `owner`'s binding for `associated` passes the closure limit: n's chain already used that binding
        // PremiseClosureLimit times (ChainUses).
        private bool PastClosureLimit(int n, BindingSymbol owner, BindingSymbol associated) => this.ChainUses(n, owner, associated) >= PremiseClosureLimit;

        private void Members()
        {
            this.head.Clear();
            this.next.Clear();
            this.constructed.Clear();
            for (var n = 0; n < this.types.Count; n++)
            {
                this.head.Add(-1);
                this.next.Add(-1);
                this.constructed.Add(-1);
            }

            for (var n = this.types.Count - 1; n >= 0; n--)
            {
                var root = this.Find(n);
                this.next[n] = this.head[root];
                this.head[root] = n;
                this.constructed[root] = this.Constructs(n) ? n : this.constructed[root];
            }
        }

        // SPEC 8.2.3 Cycles and 8.3.3 Unbounded Types: a cycle through a constructor edge. One over the constructors' components alone is a
        // state, Cyclic: no instance meets it. One that enters a projection's Contract arguments is none: its classes have no finite expansion
        // where no choice of members ends it (EndClasses; the graph's edges are those of every member, an expansion takes one), which the
        // marks of the last walk, over every edge, say (PremiseError, Group).
        private void MarkCycles()
        {
            if (this.CutClasses(arguments: true))
            {
                this.EndClasses();
                this.CutClasses(arguments: false);
                for (var root = 0; root < this.types.Count; root++)
                {
                    this.state[root] = Math.Max(this.state[root], this.Mark(root, Cyclic));
                }

                this.CutClasses(arguments: true);
            }
        }

        // The class graph (Edge: a constructor's components, Arity, and, with `arguments`, a projection's Contract arguments), without the classes
        // known to end, cut into strongly connected components by an iterative Tarjan walk, linear in nodes plus edges, with no depth bound.
        // Whether a constructor's edge lies on a cycle (MarkCycleEdges).
        private bool CutClasses(bool arguments)
        {
            this.order.Clear();
            this.low.Clear();
            this.component.Clear();
            this.cycle.Clear();
            this.finished.Clear();
            for (var n = 0; n < this.types.Count; n++)
            {
                var alone = this.head[n] < 0 || this.ended.Contains(n);
                this.order.Add(alone ? 0 : -1);
                this.low.Add(0);
                this.component.Add(alone ? n : -1);
                this.cycle.Add(0);
            }

            var visits = 0;
            for (var start = 0; start < this.types.Count; start++)
            {
                if (this.order[start] < 0)
                {
                    this.Visit(start, ref visits);
                    this.Walk(arguments, ref visits);
                }
            }

            this.MarkCycleEdges();
            return CollectionsMarshal.AsSpan(this.cycle).ContainsAnyExcept((byte)0);
        }

        // What the last walk's marks make of a class: `state`, or the Proof row where only pair layers that may be their target mark its cycle.
        private byte Mark(int root, byte state) => this.cycle[this.component[root]] switch { 0 => One, 1 => Unproven, _ => state };

        // The premise error that a class is where its premises stand: its state, or that its Types have no finite expansion (SPEC 8.3.3), whose
        // identities hold all the same (SamePair and RefutedPair read the state alone). The record reads it (OwnError, Failed), and what enters a class (ListedRoot).
        private byte PremiseError(int root) => Math.Max(this.state[root], this.Mark(root, Unbounded));

        // The classes with a finite expansion (Ends), the least fixpoint, so no order of premises, names or members is read. A class follows
        // what it reaches (finished) and is asked over those that ended before it, so a round settles all but what waits for a class still open there.
        private void EndClasses()
        {
            for (var known = -1; known != this.ended.Count;)
            {
                known = this.ended.Count;
                this.ended.UnionWith(this.finished.Where(this.Ends));
            }
        }

        // Whether a class ends over the classes known to end: every constructed member does, or, where it has none, one member: they are one
        // Type (SPEC 8.2.3). A projection joined with its binding (selected) is that binding, no end of its own; an unjoined one of a
        // constructed Type must end too, since a form enters its arguments (FormClass).
        private bool Ends(int root)
        {
            this.Work++;
            var ends = false;
            for (var m = this.head[root]; m >= 0; m = this.next[m])
            {
                var known = !this.transparent[m] && !this.selected.ContainsKey(m) && Enumerable.Range(0, this.EdgeCount(m)).All(i => this.ended.Contains(this.Find(this.node[this.Edge(m, i)])));
                if (!known && (this.Constructs(m) || this.Unjoined(this.types[m])))
                {
                    return false;
                }

                ends |= known;
            }

            return ends;
        }

        private void Visit(int root, ref int visits)
        {
            this.order[root] = this.low[root] = visits++;
            this.open.Add(root);
            this.stack.Add((root, this.head[root], 0));
        }

        private void Walk(bool arguments, ref int visits)
        {
            while (this.stack.Count != 0)
            {
                var (root, member, at) = this.stack[^1];
                if (member < 0)
                {
                    this.stack.RemoveAt(this.stack.Count - 1);
                    this.finished.Add(root);
                    for (var closed = -1; this.low[root] == this.order[root] && closed != root; this.open.RemoveAt(this.open.Count - 1))
                    {
                        closed = this.open[^1];
                        this.component[closed] = root;
                    }

                    if (this.stack.Count != 0)
                    {
                        var up = this.stack[^1].Root;
                        this.low[up] = Math.Min(this.low[up], this.low[root]);
                    }

                    continue;
                }

                if (at >= this.EdgeCount(member) || !(arguments || this.Constructs(member)))
                {
                    this.stack[^1] = (root, this.next[member], 0);
                    continue;
                }

                this.stack[^1] = (root, member, at + 1);
                var target = this.Find(this.node[this.Edge(member, at)]);
                if (this.order[target] < 0)
                {
                    this.Visit(target, ref visits);
                }
                else if (this.component[target] < 0)
                {
                    this.low[root] = Math.Min(this.low[root], this.order[target]);
                }
            }
        }

        // A component's internal edge lies on a cycle; one from no pair layer that may be its target (MayBeItsTarget) makes the
        // component's mark 2.
        private void MarkCycleEdges()
        {
            for (var member = 0; member < this.types.Count; member++)
            {
                var type = this.types[member];
                if (!this.Constructs(member))
                {
                    continue;
                }

                var from = this.component[this.Find(member)];
                var mark = TryPairLayer(type, out var whole, out _) && MayBeItsTarget(this.Admitted(whole)) ? (byte)1 : (byte)2;
                for (var i = 0; i < Arity(type); i++)
                {
                    this.cycle[from] |= this.component[this.Find(this.node[Component(type, i)])] == from ? mark : (byte)0;
                }
            }
        }

        // An error class's group, one premise error (SPEC 8.2.3): the class itself, or for a class on a cycle its strongly connected
        // component (MarkCycles), so `T is Option<U>` with `U is Option<T>` is one `cyclic` error over its two classes.
        private int Group(int root) => this.cycle[this.component[root]] != 0 ? this.component[root] : root;

        private bool Congruent(BoundType x, BoundType y) => this.SameFamily(x, y) && this.SameOrigins(x, y);

        private bool SameOrigins(BoundType x, BoundType y)
        {
            var (left, right) = (binding.PartsOf(x).Origins, binding.PartsOf(y).Origins);
            for (var i = 0; i < left.Count; i++)
            {
                if (!ReferenceEquals(OriginKey(left[i], this.scope!), OriginKey(right[i], this.scope!)))
                {
                    return false;
                }
            }

            return true;
        }

        private bool SameHead(BoundType x, BoundType y)
            => x.Kind == y.Kind && this.OneSelector(x, y) && x.Components.Count == y.Components.Count && ReferenceEquals(OriginKey(x.Origin, this.scope!), OriginKey(y.Origin, this.scope!)) &&
                LengthsAgree(x, y) == ConstraintProof.Proven && x.Semantics == y.Semantics && binding.types.SameContext(x, y) && x.OriginArguments.Count == y.OriginArguments.Count;

        private bool OneByParts(BoundType x, BoundType y, int start)
        {
            (x, y) = (this.Target(x), this.Target(y));
            var one = ReferenceEquals(x, y) || (this.ComponentClass(x) is >= 0 and var root && root == this.ComponentClass(y));
            if (one || x.Components.Count == 0 || !this.SameHead(x, y) || !this.SameOrigins(x, y))
            {
                return one;
            }

            for (var i = 0; i < x.Components.Count; i++)
            {
                var part = (x.Components[i], y.Components[i]);
                if (!ReferenceEquals(part.Item1, part.Item2) && this.onePairs.IndexOf(part, start) < 0)
                {
                    this.onePairs.Add(part);
                    if (!this.OneByParts(part.Item1, part.Item2, start))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        // Congruent but for the Origin arguments' references (their number agrees): one family's applications (R7-C3 R1, FamilyKey).
        private bool SameFamily(BoundType x, BoundType y)
        {
            if (!this.SameHead(x, y))
            {
                return false;
            }

            for (var i = 0; i < x.Components.Count; i++)
            {
                if (this.ComponentClass(x.Components[i]) != this.ComponentClass(y.Components[i]))
                {
                    return false;
                }
            }

            return true;
        }

        // Two constructors' meet, each compared attribute by its domain's rule; an agreeing pair leaves its parts (Same, MeetMembers).
        private byte Meet(BoundType x, BoundType y)
        {
            if (x.IsPairLayer || y.IsPairLayer)
            {
                return this.PairMeet(x, y);
            }

            if (!SameHead(binding.types, x, y))
            {
                return Conflict;
            }

            if (x.Kind is BoundTypeKind.Function or BoundTypeKind.FunctionItem or BoundTypeKind.Closure)
            {
                // SPEC 8.2.3's Function row: quantified Origins correspond by position within the pair (renaming changes nothing).
                return this.Correspond(x, y);
            }

            return this.Decompose(x, y);
        }

        // SPEC 8.2.3's pair row (8.3.4's admitted sets). Pair layers of one `s` share their head. A pair that may be its target itself
        // (MayBeItsTarget) meets every form: the truth varies (Unproven). Otherwise
        // disjoint outer Semantics (`owner` for a Type that is no Semantics layer, another pair's admitted set; an empty set is disjoint
        // from every one) differ; where the heads
        // may agree the components decide in that case: one head on both sides decomposes, and a head that varies compares them too
        // while the identity stays Unproven (the premise-error row 4). A pair layer admitting one Semantics
        // is its target (Add, Target) and meets only until PairGrounds asked.
        // Every pair layer reaches it, the original `s/T` included (its one component is its target, Arity).
        private byte PairMeet(BoundType x, BoundType y)
        {
            var (head, pair, other, target, component) = this.PairHead(x, y);
            return component is null ? head : this.PairParts(pair, target, other, component, head);
        }

        // The pair row's head (PairMeet's comment): the heads' meet and, where the heads may agree so that the components decide, the
        // pair layer, the other side, the pair's target and the other side's component (null when the head alone decides). A family is
        // no form of 8.2.3's table (Unsupported). An empty admitted set on either side is 8.3.4's Error (8.3.1's contradictory
        // evidence) and disjoint from every set, and a pair differs from another form where its admitted set is disjoint from the other's
        // outer Semantics (8.2.3): Conflict, decided before the other tests read the sets (one binder's shared head, MayBeItsTarget). A layer whose binder
        // admits one Semantics is a pair here only until PairGrounds asked (PairMeet).
        private (byte Head, BoundType Pair, BoundType Other, BoundType Target, BoundType? Component) PairHead(BoundType x, BoundType y)
        {
            var (pair, other) = x.IsPairLayer ? (x, y) : (y, x);
            if (other.Kind == BoundTypeKind.SemanticsAdaptation || !TryPairLayer(pair, out var whole, out var target))
            {
                return (Unsupported, pair, other, pair, null);
            }

            var paired = TryPairLayer(other, out var otherWhole, out var otherTarget);
            var admitted = this.Admitted(whole);
            var outer = !paired ? (other.Kind == BoundTypeKind.Semantics ? other.Semantics.ToMask() : SemanticsMask.Owner)
                : ReferenceEquals(whole, otherWhole) ? admitted : this.Admitted(otherWhole);
            if (admitted == SemanticsMask.None || outer == SemanticsMask.None)
            {
                return (Conflict, pair, other, target, null); // An empty set: 8.3.4's Error, disjoint from every set (8.2.3).
            }

            if (paired && (ReferenceEquals(whole, otherWhole) || this.OneSelector(pair, other)))
            {
                return (One, pair, other, target, otherTarget);
            }

            if (MayBeItsTarget(admitted) || (paired && MayBeItsTarget(outer)))
            {
                return (Unproven, pair, other, target, null);
            }

            if ((admitted & outer) == 0)
            {
                return (Conflict, pair, other, target, null);
            }

            var component = paired ? otherTarget : other is { Kind: BoundTypeKind.Semantics, Components: [var inner] } ? inner : null;
            return (component is null ? Unsupported : Unproven, pair, other, target, component);
        }

        // One pair of Same: one Type; one final class in state One (an open table has no states yet); or one head and agreeing attributes
        // (Meet), its components left in `parts`.
        // An abstract Type is decided by its components too (8.2.3's replacement: a projection by its subject and Contract reference) where
        // neither side has a class: a class holds every Type congruent with a member of it (ClassOf), so no ground of the view reaches a
        // Type of none, and it is identical with another only by replacement, never with a Type of a class.
        private bool SamePair(BoundType a, BoundType b)
        {
            (a, b) = (this.Applied(this.Target(a)), this.Applied(this.Target(b))); // R7-C3: a family application reads as its instance
            if (ReferenceEquals(a, b))
            {
                return true;
            }

            var (x, y) = (this.ClassOf(a), this.ClassOf(b));
            if (x >= 0 && x == y)
            {
                return !this.incompleteClass[x] && (!this.closed || this.state[x] == One);
            }

            if ((this.closed && x >= 0 && y >= 0 && (this.state[x] != One || this.state[y] != One)) || ((x >= 0 || y >= 0) && (a.IsAbstractType || b.IsAbstractType)))
            {
                return false;
            }

            if (!this.compared.Add((a, b)))
            {
                return true; // judged already in this query
            }

            binding.IdentityKeyWork++;
            this.reading++;
            try
            {
                return this.Meet(a, b) == One;
            }
            finally
            {
                this.reading--;
            }
        }

        // One pair of Refuted, the parts that its meet leaves to be judged left in `parts`.
        private bool RefutedPair(BoundType a, BoundType b)
        {
            (a, b) = (this.Applied(this.Target(a)), this.Applied(this.Target(b))); // R7-C3: a family application reads as its instance
            (a, b) = (this.Scanned(this.ClassOf(a)).Member ?? a, this.Scanned(this.ClassOf(b)).Member ?? b); // R7-C2c2 c2-4 (design R1.2): with parameters too, and of a class without a finite expansion: `compared` ends the walk
            if (ReferenceEquals(a, b) || (this.ClassOf(a) is var x && x >= 0 && x == this.ClassOf(b)) || !this.compared.Add((a, b)))
            {
                return false;
            }

            if (!a.IsAbstractType && !b.IsAbstractType)
            {
                this.reading++;
                try
                {
                    if (this.Meet(a, b) >= Structure)
                    {
                        return true;
                    }
                }
                finally
                {
                    this.reading--;
                }
            }

            return this.ProperPart(a, b) || this.ProperPart(b, a);
        }

        // SPEC 8.2.3 (Refuted, Cycles): whether `part` is a proper part of `whole` up to structure (Origins are never a known
        // difference): a route of steps into constructors' components, a pair layer's target included, with one step that is no pair
        // that may be its target (MayBeItsTarget), as the class graph's cycle edges count it (MarkCycleEdges); an abstract
        // Type and a family end a route (Reaches).
        private bool ProperPart(BoundType part, BoundType whole)
        {
            this.groupSeen.Clear();
            if (whole.IsAbstractType || whole.Kind == BoundTypeKind.SemanticsAdaptation)
            {
                return false;
            }

            if (TryPairLayer(whole, out var pair, out var target))
            {
                return MayBeItsTarget(this.Admitted(pair)) ? this.ProperPart(part, target) : this.Reaches(part, target);
            }

            for (var i = 0; i < whole.Components.Count; i++)
            {
                if (this.Reaches(part, whole.Components[i]))
                {
                    return true;
                }
            }

            return false;
        }

        // A pair layer's target and the other side's component as the meet's part, the two layers' slots compared as Decompose compares
        // an Origin (Slot: a pair layer's outer Origin only in its admitted borrow cases). `head` is the heads' meet.
        private byte PairParts(BoundType pair, BoundType target, BoundType other, BoundType component, byte head)
        {
            this.parts.Add((target, component));
            return Math.Max(head, this.OriginMeet(this.Slot(pair).Slot, this.Slot(other).Slot));
        }

        // A constructor pair outside a Function pair: its components are its parts, its Origins and length compared by their domains.
        private byte Decompose(BoundType x, BoundType y)
        {
            for (var i = 0; i < x.Components.Count; i++)
            {
                this.parts.Add((x.Components[i], y.Components[i]));
            }

            var meet = LengthsAgree(x, y) == ConstraintProof.Proven ? this.OriginMeet(x.Origin, y.Origin) : Unproven;
            var (left, right) = (binding.PartsOf(x).Origins, binding.PartsOf(y).Origins);
            for (var i = 0; i < left.Count && meet != Unproven; i++)
            {
                meet = Math.Max(meet, this.OriginMeet(left[i], right[i]));
            }

            return meet;
        }

        // Two Origin slots by the Origin domain's rule (SPEC 8.2.3's compared attributes, 15.6.5): One where proven to agree, else
        // Unproven. One Origin agrees with itself, a quantified one too: two parts of one Function Type at it whose components are
        // identical are one Type by replacement (`(ref/U) -> ref/V` with `U is V`, PLAN G3421). Two Origins of which a Function Type
        // quantifies one are quantification structure, which only the Function row's correspondence compares (Pair); outside it (a pair
        // application's layer at a Function position) they are no form of that domain: Unsupported.
        private byte OriginMeet(BoundOrigin? a, BoundOrigin? b)
        {
            var quantified = !ReferenceEquals(a, b) && (a is { IsPerCall: true } || b is { IsPerCall: true });
            return !quantified && (this.freeAside || binding.OriginsAgree(a, b, this, ref this.meetProvisional)) ? One
                : this.Rests(a, b) ? One : quantified ? Unsupported : this.Leaves(a, b) ? One : Unproven;
        }

        // SPEC 23.1.2 (DECISIONS Q13 rule W): whether an end of a pair that does not agree is not known (UnknownPart). A question
        // about two Types passes the pair, so that every other position decides, and its answer rests (Same); while the table closes it joins nothing.
        private bool Rests(BoundOrigin? a, BoundOrigin? b)
        {
            var part = this.reading == 0 || a is null || b is null ? null : binding.UnknownPart(a) ?? binding.UnknownPart(b);
            this.rests ??= part;
            return part is not null;
        }

        // Whether the running Same counts the agreement of two slots, not proven (its `leaves`).
        private bool Leaves(BoundOrigin? a, BoundOrigin? b)
            => this.leaves && a is not null && b is not null && (NamesFollowed(a) || NamesFollowed(b));

        // A Function pair walked position by position under its own correspondence: every Origin slot pairs a quantified Origin with one
        // other only (else the structures differ), a meet of them operand by operand; fixed Origins agree by their domain; abstract
        // positions are its parts, where a quantified Origin would be carried out of its Function Type (Refuted) but by a projection that
        // names it, which is read as its class's (Completed) or decides nothing (HoldsCarried); a pair application
        // against a constructor carrying one is walked as a layer (CorrespondPair). Two projections are such a part, never walked: identical
        // ones identify neither subjects nor arguments (SPEC 8.2.3). A pair that carries a quantified Origin is Structure; no spelling forms it.
        private byte Correspond(BoundType x, BoundType y)
        {
            var paired = x.IsPairLayer || y.IsPairLayer;
            var structural = !x.IsAbstractType && !y.IsAbstractType && !paired;
            if (!structural && !(x.Kind == y.Kind && ReferenceEquals(x.Symbol, y.Symbol) && !x.IsProofDecided))
            {
                if (!this.Carries(x) && !this.Carries(y))
                {
                    this.parts.Add((x, y));
                    return One;
                }

                if (!paired)
                {
                    var (a, b) = (this.Completed(x), this.Completed(y));
                    return !ReferenceEquals(a, x) || !ReferenceEquals(b, y) ? this.Correspond(a, b) : this.HoldsCarried(x) || this.HoldsCarried(y) ? Unproven : Structure;
                }

                return x.IsAbstractType || y.IsAbstractType ? Unsupported : this.CorrespondPair(x, y);
            }

            if (!SameHead(binding.types, x, y))
            {
                return Conflict;
            }

            var outer = this.innermost;
            if (x.Kind == BoundTypeKind.Function)
            {
                this.innermost = (x, y, this.correspondence.Count);
            }

            var meet = LengthsAgree(x, y) != ConstraintProof.Proven ? Unproven : this.SlotMeet(x, y);
            var (left, right) = (binding.PartsOf(x).Origins, binding.PartsOf(y).Origins);
            for (var i = 0; i < left.Count && meet != Conflict; i++)
            {
                meet = Math.Max(meet, this.Pair(left[i], right[i]));
            }

            for (var i = 0; i < x.Components.Count && meet != Conflict; i++)
            {
                meet = Math.Max(meet, this.Correspond(x.Components[i], y.Components[i]));
            }

            if (x.Kind == BoundTypeKind.Function)
            {
                this.correspondence.RemoveRange(this.innermost.First, this.correspondence.Count - this.innermost.First);
                this.innermost = outer;
            }

            return meet;
        }

        // What a closed table's class says a projection is, where that names none itself, so that a walk through it ends (SPEC 8.3.3).
        private BoundType Completed(BoundType type)
            => type.Kind == BoundTypeKind.AssociatedProjection && this.closed && this.Scanned(this.ClassOf(type)).Member is { NamesAssociatedProjection: false } member ? member : type;

        // A projection that names a quantified Origin itself: the Type it stands for may hold that Origin or drop it. No other abstract Type can hold one.
        private bool HoldsCarried(BoundType type) => type.Kind == BoundTypeKind.AssociatedProjection && this.Carries(type);

        // SPEC 8.2.3's pair row at a Function position, walked as the Function row walks every layer: an application admitting exactly
        // `owner` is its target (Target); otherwise the head is the pair row's (PairHead), where it is one Semantics the outer-Origin
        // slots compare as every slot does (SlotMeet), and the target is walked as every component is. Never below Unsupported: such an
        // identity is never joined (the stated limit).
        private byte CorrespondPair(BoundType x, BoundType y)
        {
            (x, y) = (this.Target(x), this.Target(y));
            if (!x.IsPairLayer && !y.IsPairLayer)
            {
                return Math.Max(this.Correspond(x, y), Unsupported);
            }

            var (meet, pair, other, target, component) = this.PairHead(x, y);
            meet = component is not null && meet == One ? this.SlotMeet(pair, other) : meet;
            return Math.Max(component is null || meet == Conflict ? meet : Math.Max(meet, this.Correspond(target, component)), Unsupported);
        }

        // Two layers' outer-Origin slots at corresponding positions of a Function pair, compared as the Function row compares every slot
        // (Pair). A pair layer's slot is its OuterOrigin, present only in its admitted borrow cases (SPEC 8.1.2), so a difference in
        // only some cases varies (Unproven); any other layer's is its Origin.
        private byte SlotMeet(BoundType x, BoundType y)
        {
            var (a, someA) = this.Slot(x);
            var (b, someB) = this.Slot(y);
            var meet = this.Pair(a, b);
            return meet == Structure && (someA || someB) ? Unproven : meet;
        }

        private (BoundOrigin? Slot, bool SomeCases) Slot(BoundType layer)
        {
            if (!TryPairLayer(layer, out var whole, out _))
            {
                return (layer.Origin, false);
            }

            var admitted = this.Admitted(whole);
            return (admitted & SemanticsMask.Borrow) == 0 ? (null, false) : (binding.OuterOrigin(layer), PairBinder.MixesBorrow(admitted));
        }

        private byte Pair(BoundOrigin? a, BoundOrigin? b)
        {
            if (a is { IsPerCall: true } != b is { IsPerCall: true })
            {
                return this.Rests(a, b) ? One : Structure;
            }

            if (a is not { IsPerCall: true })
            {
                return this.OriginMeet(a, b);
            }

            return a.Kind == OriginKind.Intersection || b!.Kind == OriginKind.Intersection ? this.PairMeets(a, b!) : this.PairOne(a, b!);
        }

        // SPEC 8.2.3's Function row over two meets: a different number of quantified operands is a different structure; each quantified
        // operand of `a` meets its partner in the correspondence, or the first unpaired quantified operand of `b`; fixed operands agree by
        // their domain, position by position (OriginMeet).
        private byte PairMeets(BoundOrigin a, BoundOrigin b)
        {
            var (count, quantified) = (OperandCount(a), 0);
            for (var i = 0; i < count; i++)
            {
                quantified += Operand(a, i).IsPerCall ? 1 : 0;
            }

            for (var i = 0; i < OperandCount(b); i++)
            {
                quantified -= Operand(b, i).IsPerCall ? 1 : 0;
            }

            if (quantified != 0)
            {
                return Structure;
            }

            var meet = count == OperandCount(b) ? One : Unproven;
            for (var i = 0; i < count && meet != Structure; i++)
            {
                var x = Operand(a, i);
                if (!x.IsPerCall)
                {
                    meet = Math.Max(meet, i < OperandCount(b) ? this.OriginMeet(x, Operand(b, i)) : Unproven);
                    continue;
                }

                var y = this.Partner(x) ?? this.Unpaired(b);
                meet = y is null || !HasOperand(b, y) ? Structure : Math.Max(meet, this.PairOne(x, y));
            }

            return meet;
        }

        private BoundOrigin? Partner(BoundOrigin x)
        {
            for (var i = this.correspondence.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(this.correspondence[i].A, x))
                {
                    return this.correspondence[i].B;
                }
            }

            return null;
        }

        private BoundOrigin? Unpaired(BoundOrigin meet)
        {
            for (var i = 0; i < OperandCount(meet); i++)
            {
                var y = Operand(meet, i);
                if (y.IsPerCall && !this.PairedRight(y))
                {
                    return y;
                }
            }

            return null;
        }

        private bool PairedRight(BoundOrigin y)
        {
            foreach (var (_, q) in this.correspondence)
            {
                if (ReferenceEquals(q, y))
                {
                    return true;
                }
            }

            return false;
        }

        // One quantified Origin paired with one other only (else the structures differ), each of the innermost pair's own or each of one
        // around it, which is paired there already (a signature's inputs are walked before its result). One declaration can form several
        // levels of a Type, so the level is the pair's, never the Origin's alone.
        private byte PairOne(BoundOrigin a, BoundOrigin b)
        {
            var (x, y, first) = this.innermost;
            var own = ReferenceEquals(a.Binder, x.Binder);
            if (own != ReferenceEquals(b.Binder, y.Binder))
            {
                return Structure;
            }

            for (var i = own ? first : 0; i < (own ? this.correspondence.Count : first); i++)
            {
                var (p, q) = this.correspondence[i];
                if (ReferenceEquals(p, a) || ReferenceEquals(q, b))
                {
                    return ReferenceEquals(p, a) && ReferenceEquals(q, b) ? One : Structure; // One Origin paired with two: the structures differ.
                }
            }

            if (!own)
            {
                return Unproven;
            }

            this.correspondence.Add((a, b));
            return One;
        }

        // The root of a Type's class where it is final and no premise error, else -1: the one condition of whatever enters a class (its form,
        // key and Member, Formed; its lists, Members and ProjectionMembers; a family's form), so that a walk through classes ends (design R4.1).
        private int ListedRoot(BoundType type)
            => this.ClassOf(type) is var root && root >= 0 && this.PremiseError(root) == One && !this.incompleteClass[root] ? root : -1;

        // A node is added with its subterms, and with the Type that it is made of (BoundType.Stands); one that is read as another Type (Target) is that one from the
        // start, where the classes decide it from PairGrounds on: joined with it, a node too, and no constructor (no head, no proper part, no cycle edge).
        private int Add(BoundType type)
        {
            if (this.node.TryGetValue(type, out var n))
            {
                return n;
            }

            for (var i = 0; i < Arity(type); i++)
            {
                this.Add(Component(type, i));
            }

            if (type.Stands is { } stands)
            {
                this.Add(stands);
            }

            n = this.types.Count;
            this.node.Add(type, n);
            this.types.Add(type);
            this.parent.Add(n);
            this.incompleteClass.Add(false);
            var waits = type.Stands is not null || (this.pairGrounds && type.IsPairLayer);
            var target = waits ? type : this.Target(type);
            if (waits)
            {
                this.waiting.Add(n);
            }

            this.transparent.Add(!ReferenceEquals(target, type));
            if (!ReferenceEquals(target, type))
            {
                this.pending.Add((n, this.Add(target)));
            }

            this.Work++;
            return n;
        }

        // The connected parts of the nodes (G1406-27), read by SamePart (G1406-74's link sets, the
        // slots a premise links): a class's members are one part (a premise joins its sides) and so are a node and each component with
        // an abstract part (each a node, Add; a closed Type, as a projection's Contract, is itself alone and connects nothing), built once
        // per table after its last node or join (Union empties them), linear in the nodes and their components (union by size).
        private void Reach()
        {
            if (this.reach.Count == this.types.Count)
            {
                return;
            }

            this.reach.Clear();
            for (var n = 0; n < this.types.Count; n++)
            {
                this.reach.Add(-1);
            }

            for (var n = 0; n < this.types.Count; n++)
            {
                this.Join(n, this.Find(n));
                for (var i = 0; i < Arity(this.types[n]); i++)
                {
                    if (Component(this.types[n], i) is { HasAbstractPart: true } part)
                    {
                        this.Join(n, this.node[part]);
                    }
                }
            }
        }

        private int Part(int n)
        {
            while (this.reach[n] >= 0)
            {
                n = this.reach[n];
            }

            return n;
        }

        private void Join(int a, int b)
        {
            (a, b) = (this.Part(a), this.Part(b));
            if (a != b)
            {
                (a, b) = this.reach[a] <= this.reach[b] ? (a, b) : (b, a); // the larger part keeps its root
                this.reach[a] += this.reach[b];
                this.reach[b] = a;
            }
        }

        private int Find(int n)
        {
            while (this.parent[n] != n)
            {
                this.parent[n] = this.parent[this.parent[n]];
                n = this.parent[n];
            }

            return n;
        }

        // The smaller index is the root: the partition and every state are functions of the premise set.
        private bool Union(int a, int b)
        {
            var (x, y) = (this.Find(a), this.Find(b));
            if (x == y)
            {
                return false;
            }

            if (y < x)
            {
                (x, y) = (y, x);
            }

            this.parent[y] = x;
            this.incompleteClass[x] |= this.incompleteClass[y];
            this.reach.Clear();
            return true;
        }
    }
}
