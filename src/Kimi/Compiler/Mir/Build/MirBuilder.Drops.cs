// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler.Mir;

// Scopes and drop trees (SPEC 16, plan 5.6.4). A Var or Temp local lives from its StorageLive, and every Arg but a PreparedInput (a
// parameter from the body's entry), to its StorageDead, a value whose Type, as
// the body's identity premises make it, may need drop (MayNeedDrop) is dropped first, and a defer runs where its scope is left. Each open scope keeps its registrations in
// order: a block its locals, each after the temporary that it keeps (SPEC 3.6), and defers, a statement or a condition its temporaries (a
// guard candidate also its EndBorrow), the body its parameters, a destructor's self as its layer's parts (SPEC 16.3.2), then each one's
// storage end. A local's StorageDead registers where its storage begins; a
// binding's Drop with it, in declaration order (SPEC 16.2.1), a temp's where its value is created (Hold, Made), so temporaries are
// destroyed in reverse creation order (SPEC 3.6, DECISIONS R4-M129). The normal end of a scope cleans them up in reverse order; a
// transfer leaves through the drop tree of its target, whose node for a scope's first registrations and the rest of the tree is built
// once and shared by every exit that reaches it (rustc's drop tree), a defer body included. A body its target ends leaves its scopes
// through the tree of where it goes on, as a transfer of the same kind does (End, Inline; DECISIONS R4-M176).
internal sealed partial class MirBuilder
{
    private readonly List<DropScope> scopes = []; // The open scopes, innermost last.
    private readonly List<Registration> registrations = []; // Every registration of the body, each scope's linked from its last.
    private readonly Dictionary<(int Scope, int Count, int Next), int> trees = new(); // The node of a scope's first Count registrations, then Next.
    private int temporaries; // The innermost scope of temporaries: a statement's, a condition's or the body value's.
    private int lexical; // The innermost block's scope, or the body's.
    private int scopeIds;

    private enum Cleanup : byte
    {
        StorageDead,
        Drop,
        Fields,
        Defer,
        EndBorrow,
    }

    // Opens a scope of a block's locals and defers, or of temporaries.
    private int OpenScope(bool block)
    {
        this.scopes.Add(new(++this.scopeIds, -1, 0, this.temporaries, this.lexical));
        if (block)
        {
            this.lexical = this.scopes.Count - 1;
        }
        else
        {
            this.temporaries = this.scopes.Count - 1;
        }

        return this.scopes.Count - 1;
    }

    // Closes the innermost scope, cleaning its registrations up in reverse order from the current block, unless its owner cleans them up
    // where it continues (a test's bool).
    private void CloseScope(int index, bool clean = true)
    {
        var scope = this.scopes[index];
        this.CleanAfter(scope, clean ? 0 : scope.Count);
        (this.temporaries, this.lexical) = (scope.Temporaries, scope.Lexical);
        this.scopes.RemoveAt(index);
    }

    // SPEC 14.10.1, 16.2.1: the registrations of a removed scope, a `require`'s names, go on as the innermost block's newest, in their order.
    private void Extend(in DropScope removed)
    {
        if (removed.Count > 0)
        {
            ref var block = ref CollectionsMarshal.AsSpan(this.scopes)[this.lexical];
            var rows = CollectionsMarshal.AsSpan(this.registrations);
            var first = removed.Last;
            while (rows[first].Prev >= 0)
            {
                first = rows[first].Prev;
            }

            rows[first] = rows[first] with { Prev = block.Last };
            (block.Last, block.Count) = (removed.Last, block.Count + removed.Count);
        }
    }

    // Removes the open scopes from an index up, innermost first, which a body's end left (End) without cleaning them up again.
    private void Pop(int index)
    {
        while (this.scopes.Count > index)
        {
            this.CloseScope(this.scopes.Count - 1, clean: false);
        }
    }

    // A scope's registrations after its first count, newest first, cleaned up from the current block.
    private void CleanAfter(in DropScope scope, int count)
    {
        for (var (at, left) = (scope.Last, scope.Count); left > count; (at, left) = (this.registrations[at].Prev, left - 1))
        {
            this.Clean(this.registrations[at]);
        }
    }

    // A cleanup the scope at an index runs when it is left.
    private void Register(Cleanup kind, int local, Koto? defer, int index, int offset = -1)
    {
        ref var scope = ref CollectionsMarshal.AsSpan(this.scopes)[index];
        this.registrations.Add(new(kind, local, defer, this.scope, scope.Last, offset));
        (scope.Last, scope.Count) = (this.registrations.Count - 1, scope.Count + 1);
    }

    // A Var local, or the temp that it keeps (SPEC 3.6), whose storage begins here and ends with the scope at an index, which drops its value
    // first where it may need drop: a binding's cleanup is ordered by its declaration, which a later initialization does not move (SPEC 16.2.1).
    private int Live(int local, int index)
    {
        this.Allocated(local, index);
        this.Created(local, index);
        return local;
    }

    // SPEC 3.6, 16.2.1, 7.2.3: a temp of the innermost scope of temporaries whose value its caller builds after it: its storage begins here,
    // and Made, once the value is complete, registers its Drop after the temporaries created while it was evaluated, so they are destroyed
    // after it; an exit that interrupts the build only ends its storage. Temp holds and makes a temp written from operands evaluated before.
    private MirPlace Hold(BoundType? type, Koto node, MirLocalRole role = MirLocalRole.None, string? name = null)
        => new(this.Allocated(this.body.AddLocal(compilation.Types, new(type, MirLocalKind.Temp, this.Info(node, local: true), Name: name, Role: role)), this.temporaries));

    // A held temp's value complete (Hold): the innermost scope of temporaries destroys it, the one it was held in but for a try's Subject,
    // which the scope of each path does (Try).
    private MirPlace Made(MirPlace temp)
    {
        this.Created(temp.Root, this.temporaries);
        return temp;
    }

    // A local's storage allocated here, ending with the scope at an index.
    private int Allocated(int local, int index)
    {
        this.body.Push(this.current, MirStatement.Of(MirStatementKind.StorageLive, new(local), this.body.Locals[local].Source));
        this.Register(Cleanup.StorageDead, local, null, index);
        return local;
    }

    // The drop rule (MirTypes.MayNeedDrop) over a Place's Type, which the body's scope forms (MirBody.AddLocal and MirBody.Selects,
    // SPEC 8.2.3), so no Drop is built of a value only the premised parameter's row would destroy. Every Drop site reads it.
    private bool MayNeedDrop(BoundType? type) => MirTypes.MayNeedDrop(compilation.Types, type, [], this.entered);

    // A local's value created, dropped with the scope at an index, before what the scope registered earlier, where its Type may need drop;
    // the Drop at an offset of its document where that is its declaration's start (MirTerminator.Offset), else -1.
    private void Created(int local, int index, int offset = -1)
    {
        if (this.MayNeedDrop(this.body.Locals[local].Type))
        {
            this.Register(Cleanup.Drop, local, null, index, offset);
        }
    }

    // The entry of a transfer's drop tree from the open scopes above a depth to a target: each scope's registrations in reverse, the
    // innermost scope first (plan 5.6.4). The node of a scope's registrations before the same rest is built once and shared: a later exit
    // sees as many registrations or more, so it builds the ones registered since the last node (Found) as a node going on to that node.
    private int Exit(int depth, int target)
    {
        var current = this.current;
        for (var index = depth; index < this.scopes.Count; index++)
        {
            var scope = this.scopes[index];
            var next = this.Found(scope, target, out var count);
            if (count < scope.Count)
            {
                var node = this.current = this.body.AddBlock();
                this.trees.Add((scope.Id, scope.Count, target), node);
                this.CleanAfter(scope, count);
                this.body.Terminate(this.current, MirTerminator.Goto(next, this.entry));
                (next, this.current) = (node, current);
            }

            target = next;
        }

        return target;
    }

    // SPEC 16.2 (DECISIONS R4-M176): where a body's end goes on from the open scopes above a depth to a target, through its drop tree as a
    // transfer's: the nodes a transfer built (Found), outer to inner, while a scope's registrations all have one; the rest, the first
    // scope's newer registrations and every scope inside it, cleaned up from the current block, innermost first, as no exit shares them.
    private int Inline(int depth, int target)
    {
        var (index, count) = (depth, 0);
        for (; index < this.scopes.Count; index++)
        {
            target = this.Found(this.scopes[index], target, out count);
            if (count < this.scopes[index].Count)
            {
                break;
            }
        }

        for (var i = this.scopes.Count - 1; i >= index; i--)
        {
            this.CleanAfter(this.scopes[i], i == index ? count : 0);
        }

        return target;
    }

    // The node of a scope's first registrations before a target, for the most of them a node is built for (count), else the target.
    private int Found(in DropScope scope, int target, out int count)
    {
        var next = target;
        count = scope.Count;
        while (count > 0 && !this.trees.TryGetValue((scope.Id, count, target), out next))
        {
            count--;
        }

        return count == 0 ? target : next;
    }

    // One registration's cleanup from the current block; building goes on in it, or after a Drop or a defer in the block after it.
    private void Clean(in Registration registration)
    {
        var source = registration.Local < 0 ? default : this.body.Locals[registration.Local].Source;
        switch (registration.Kind)
        {
            case Cleanup.StorageDead:
                this.body.Push(this.current, MirStatement.Of(MirStatementKind.StorageDead, new(registration.Local), source));
                break;
            case Cleanup.EndBorrow:
                this.body.Push(this.current, MirStatement.Of(MirStatementKind.EndBorrow, new(registration.Local), source));
                break;
            case Cleanup.Drop:
                this.DropAt(new(registration.Local), source, registration.Offset);
                break;
            case Cleanup.Fields:
                this.FieldCleanup(registration.Local, source);
                break;
            default:
                this.Deferred(registration);
                break;
        }
    }

    // A Drop of a Place from the current block (SPEC 16.3); building goes on in the block after it.
    private void DropAt(MirPlace place, in SourceInfo source, int offset = -1)
    {
        var next = this.body.AddBlock();
        this.body.Terminate(this.current, MirTerminator.Drop(place, next, source, offset));
        this.current = next;
    }

    // SPEC 16.3.1-16.3.2: a destructor's self is no owner, and its body's end destroys the layer's parts, never the layer: each part
    // of the layer's level whose Type may need drop, in the level's order (MirTypes.LevelPart: the own Fields, then the direct base),
    // each by its own complete destruction (A2 skips a moved one).
    private void FieldCleanup(int local, in SourceInfo source)
    {
        var type = this.body.Locals[local].Type!; // A destructor's self, of its struct's Type, never of no Type.
        for (long rank = 0, count = MirTypes.LevelCount(compilation.Types, type); rank < count; rank++)
        {
            var (step, arg) = MirTypes.LevelPart(compilation.Types, type, rank);
            if (this.MayNeedDrop(this.body.ProjectedType(compilation.Types, type, step, (int)arg)))
            {
                this.DropAt(this.body.Project(compilation.Types, new(local), step, (int)arg), source);
            }
        }
    }

    // SPEC 16.1: a defer body where its scope is left, built once per target of the drop tree it is in (plan 5.6.4), in the scope that
    // registered it; its end and an exit to it go on with the cleanup after it (End), and a body that does not complete goes on there for
    // the checks only (its Check). A copy the body budget refuses where it would begin builds nothing (Refuses, IMPL 21.3.2).
    private void Deferred(in Registration registration)
    {
        var defer = (DeferredBlockKoto)registration.Defer!;
        if (this.Refuses(0, defer))
        {
            return;
        }

        var scope = this.scope;
        var start = this.statementStart;
        var next = this.body.AddBlock();
        (this.scope, this.statementStart) = (registration.Scope, false);
        var depth = this.scopes.Count;
        var temporaries = this.OpenScope(block: false);
        var result = this.Hold(BoundType.Unit, defer);
        this.targets.Add(new(defer, result, next, -1, next, new(this.arguments.Count, depth, this.scope, this.ends.Count)));
        var valued = this.TargetBlock(result, defer.Body, MirScopeKind.Deferred);
        this.Made(result);
        this.End(defer.Body, valued);
        this.Pop(temporaries);
        this.targets.RemoveAt(this.targets.Count - 1);
        (this.scope, this.statementStart, this.current) = (scope, start, next);
    }

    // SPEC 14.2.3: building goes on in a test's successor, where the tested bool's storage ends (none of a condition that names a term, Test).
    private void Enter(int block, MirPlace? tested)
    {
        this.current = block;
        if (tested is { } test)
        {
            this.body.Push(block, MirStatement.Of(MirStatementKind.StorageDead, test, this.body.Locals[test.Root].Source));
        }
    }

    // An open scope: its id, its last registration and their count, and the innermost scopes of temporaries and of a block around it.
    private record struct DropScope(int Id, int Last, int Count, int Temporaries, int Lexical);

    // A cleanup: its kind, the local it ends or drops or the defer it runs, the scope it was registered in, its scope's previous one and
    // its Drop's offset (MirTerminator.Offset).
    private readonly record struct Registration(Cleanup Kind, int Local, Koto? Defer, int Scope, int Prev, int Offset);
}
