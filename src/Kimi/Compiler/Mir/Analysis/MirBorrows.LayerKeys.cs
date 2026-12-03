// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Mir;

// W's reading keys (PLAN G667b; SPEC 5.7 Calls, 15.6 Holders, 15.6.4). Responsibility: Binding's facts at a Place's key
// (TyCtxt.OwnLayers), folded once per program version (R4-M140): whether a layer there states an Origin (AnyStated), the Types a
// write through its layers writes and the keys past them, each past key with the class of its layer (PastLayer), a hidden layer
// (OwnLayer.Hidden) with none, and whether every part there is hidden (WhollyHidden: a value that adds no reach of its own); whether W
// reads a holder at the key by the declared step (Declared: a part there is no layer the walked Type expression writes); a call input's
// key and a Closure call receiver's (InputKey); an output's fold (Fold).
// Input: TyCtxt.OwnLayers, ParameterKey, ReceiverKey and CasesOf; OutputRetention.Handed. Output: key indices into layerKeys, read by
// MirBorrows.Reach and MirBorrows.Calls. Must not: decide which holders a key's layers reach (MirBorrows.Reach) or what a call retains
// (Binding's retention).
internal sealed partial class MirBorrows
{
    // The version's keys, indexed by key, fold and the view's cases of the binders the key reads (TyCtxt.CasesOf; by reference).
    private readonly Dictionary<(PlaceKey Key, int Fold, PairCase[] Cases), int> layerKeyIndex = [];
    private readonly List<BoundType[]> layerFolds = [[]]; // The Handed lists keys are folded under, by fold; 0 the empty one. Kept across versions (a list is its content), so a warm run allocates none.
    private readonly List<LayerKey> layerKeys = []; // By index: a key's folded facts.
    private readonly List<BoundType> layerViewTypes = []; // The keys' write Types (LayerKey's spans).
    private readonly List<OwnLayer> layerLayers = []; // OwnLayers' scratch.
    private readonly List<PlaceKey> layerPastKeys = []; // The keys past each key's writable entries (LayerKey's spans).
    private readonly List<PastLayer> layerPastLayers = []; // Beside layerPastKeys: the class of the layer each lies past (PastLayer).
    private ulong layerVersion; // The program version whose keys layerKeys answers.

    // The class of the layer a key's past entry lies past (Key; SPEC 5.7 Calls, 15.6.4): a raw layer at the Place's own address stating no
    // Origin that the walked Type expression writes (Its: HoldContent.Its at HoldStep.Address) or that a declaration states (Any:
    // TyCtxt.RawStated, HoldContent.Any), a raw layer with any other step (Stated: an Origin, `static`, an undecided step), or an
    // exclusive borrow (Borrow).
    private enum PastLayer : byte
    {
        Its,
        Any,
        Stated,
        Borrow,
    }

    // Whether a past entry's layer is a raw layer stating no Origin (Its, Any: the published HoldStep.Address, as Key reads the step),
    // where Binding's retention walk stops, so no storage past it is retained (SPEC 15.6.4, S2-h2; raw C plan B1a's Address stop).
    private static bool Address(PastLayer at) => at is PastLayer.Its or PastLayer.Any;

    // Whether a fold's list holds `kept`: OwnLayer.Kept and OutputRetention.Handed name a kept Type by the one interned
    // erased Type (TyCtxt.Erase), compared by identity.
    private static bool Lists(ReadOnlySpan<BoundType> list, BoundType kept)
    {
        foreach (var type in list)
        {
            if (ReferenceEquals(type, kept))
            {
                return true;
            }
        }

        return false;
    }

    // Whether two Handed lists are one (Fold), by identity.
    private static bool Same(ReadOnlySpan<BoundType> list, ReadOnlySpan<BoundType> other)
    {
        for (var i = 0; list.Length == other.Length && i < list.Length; i++)
        {
            if (!ReferenceEquals(list[i], other[i]))
            {
                return false;
            }
        }

        return list.Length == other.Length;
    }

    // The keys belong to one program version.
    private void KeyVersion()
    {
        if (this.layerVersion != this.program.Version)
        {
            this.layerVersion = this.program.Version;
            this.layerKeyIndex.Clear();
            this.layerKeys.Clear();
            this.layerViewTypes.Clear();
            this.layerPastKeys.Clear();
            this.layerPastLayers.Clear();
        }
    }

    // A call input's key, W's (SPEC 15.6.4, 5.7 Calls, 8.2.3; PLAN G823): a called function's parameter key
    // (TyCtxt.ParameterKey), at which OwnLayers marks Hidden the layers its own Type parameters' bindings hold; a Closure call's receiver
    // key at its receiver input (TyCtxt.ReceiverKey, Receiver; SPEC 15.8.2); the root key of the input for any other callee (a value, an
    // intrinsic).
    private PlaceKey InputKey(in MirTerminator call, int position, BoundType input)
    {
        if (call.Callee is { Kind: MirCalleeKind.Fn, Symbol: { Declaration: Parsing.FunctionKoto } function } && position < call.Count)
        {
            return types.ParameterKey(function, MirCallee.Slot(function, position), input);
        }

        return position == this.Receiver(call) ? types.ReceiverKey(input) : PlaceKey.Root(input);
    }

    // A key's facts, folded from TyCtxt.OwnLayers once per program version: whether a raw layer there states an Origin, `static` included
    // (AnyStated); the write Types (the Part past each raw layer and each exclusive borrow) and the keys past them; whether W reads the
    // key by the declared step (Declared). A key at Binding's Limit is read by the declared step.
    // Under `fold` (Fold: an output's Handed list), a hidden layer whose kept Type the list holds is folded as shown. Read in `view`'s
    // cases of the binders the key reads (TyCtxt.CasesOf, LayerKey.Cases; `[]` for a stated key), in which its past keys and its write
    // Types are read too: a Closure key's cases cover its body-seen parts (BodySees, CasesOf's rule).
    private int Key(in PlaceKey key, int fold, ReadOnlySpan<PairCase> view)
    {
        this.KeyVersion();
        var keyCases = types.CasesOf(key, view);
        if (this.layerKeyIndex.TryGetValue((key, fold, keyCases), out var index))
        {
            return index;
        }

        this.layerLayers.Clear();
        var complete = types.OwnLayers(key, keyCases, this.layerLayers);
        var facts = new LayerKey { Declared = !complete, Shown = !complete };
        var start = this.layerViewTypes.Count;
        var pastStart = this.layerPastKeys.Count;
        foreach (var own in this.layerLayers)
        {
            var (layer, step, past) = own;

            // What W reads layer by layer (SPEC 5.7 Calls: a layer the walked Type expression writes bounds a store to its pointee): a raw
            // layer of class Its and a borrow; any other part keeps the declared step.
            var at = layer switch
            {
                null => PastLayer.Borrow,
                _ when step != HoldStep.Address => PastLayer.Stated,
                _ when TyCtxt.RawStated(layer) => PastLayer.Any,
                _ => PastLayer.Its,
            };
            var its = layer is not null ? at == PastLayer.Its : step is HoldStep.Exclusive or HoldStep.Shared;
            facts = facts with { Declared = facts.Declared || !its };
            if (layer is not null && step is HoldStep.Own or HoldStep.Shared or HoldStep.Exclusive or HoldStep.Static)
            {
                facts = facts with { AnyStated = true }; // A stated Origin, `static` included.
            }

            // A layer hidden in a called function's own Type parameter's binding adds no reach of its own (SPEC 15.6.4; OwnLayer.Hidden at
            // a parameter key, TyCtxt.ParameterKey): no write Type, no key past it, unless a callable the callee's declaration
            // hands its body writes that layer's kept Type (the fold's Handed list holds OwnLayer.Kept; SPEC 15.6.4 "through its result or
            // its writes"): then the layer is read as shown (hidRawWTwoBad, handedSameBad, hidPunWBad), and another kept Type's stays hidden
            // (handedOtherOk).
            var hidden = own.Hidden && !Lists(this.layerFolds[fold], own.Kept!);
            facts = hidden ? facts with { Hidden = true } : facts with { Shown = true };
            if ((layer is not null || step == HoldStep.Exclusive) && past.Type is { } to && !hidden && !own.Loan)
            {
                this.layerViewTypes.Add(types.CaseType(to, keyCases));
                this.layerPastKeys.Add(past);
                this.layerPastLayers.Add(at);
            }
        }

        index = this.layerKeys.Count;
        this.layerKeys.Add(facts with
        {
            FirstStart = start, FirstCount = this.layerViewTypes.Count - start, PastStart = pastStart, PastCount = this.layerPastKeys.Count - pastStart,
            Fold = fold, Cases = keyCases,
        });
        this.layerKeyIndex.Add((key, fold, keyCases), index);
        return index;
    }

    // The fold of a call's output, the one read of OutputRetention.Handed (the kept Types a callable the callee's
    // declaration hands its body writes; SPEC 15.6.4 "through its result or its writes"): 0 for none, else the list's index in
    // layerFolds, equal lists one fold. W's walk of the output reads it (Keep).
    private int Fold(OutputRetention? output)
    {
        var handed = output is null ? default : output.Handed;
        if (handed.IsEmpty)
        {
            return 0;
        }

        for (var fold = 1; fold < this.layerFolds.Count; fold++)
        {
            if (Same(handed, this.layerFolds[fold]))
            {
                return fold;
            }
        }

        this.layerFolds.Add(handed.ToArray());
        return this.layerFolds.Count - 1;
    }

    /// <summary>A key's facts (Key), W's (MirBorrows.Reach).</summary>
    private readonly record struct LayerKey
    {
        internal bool AnyStated { get; init; }

        internal int FirstStart { get; init; }

        internal int FirstCount { get; init; }

        internal bool Hidden { get; init; } // A part hidden in a called function's own Type parameter's binding (OwnLayer.Hidden).

        internal bool Shown { get; init; } // A part not hidden there, or a part not known (the layers not all known).

        // Whether every part the value at the key holds lies in a called function's own Type parameter's binding, so that the value adds
        // no reach of its own and, as storage, holds an argument's own value only where the premises make it one (SPEC 15.6.4; DECISIONS
        // BU-202; the owner's O-353 (a)).
        internal bool WhollyHidden => this.Hidden && !this.Shown;

        // Whether W reads a holder at the key by the declared step, not layer by layer (MirBorrows.Reach): a part there is neither a raw
        // layer the walked Type expression writes without an Origin nor a borrow (a declaration's own layer, a layer stating an Origin,
        // an own step, an abstract or unbound part), or the layers are not all known.
        internal bool Declared { get; init; }

        internal int PastStart { get; init; }

        internal int PastCount { get; init; }

        internal int Fold { get; init; } // The fold the key was folded under (Fold); its past keys are folded under it too.

        // The view's cases of the binders the key reads, its memo key's (TyCtxt.CasesOf); its past keys are read in them too.
        internal PairCase[] Cases { get; init; }
    }
}
