// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// An Origin's image under a per-atom map (SPEC 15.3.6; PLAN G2066): the one owner of "an Origin rebuilt operand by operand".
// Responsibility: `origin` with each atom mapped by `image`: an atom is its image, a meet the Meet of its operands' images, and a meet none
// of whose operands' images differs from the operand (by reference) is that meet itself. An atom may have no image (a partial map: Of
// answers null); then neither has a meet that holds it, and the read ends there (`none`).
// Inputs: an Origin (a meet is interned and flat, so its operands are atoms: Meet), and a struct image (IOriginImage) holding the map's
// context; the image may carry a side output it accumulates (ReadValueIn's Cased) or a memo (ReadAt's readRegions).
// Outputs: the image Origin, or `none` with `origin` itself, which a partial reader reads as no image. A total image never answers null,
// so its reader discards `none`.
// Invariants: each operand's image is asked at most once, in operand order, and every operand's is asked unless an earlier one has none;
// nothing is allocated where no operand changes, and the meets met are those of one left fold from the first changed operand, so an
// unchanged meet costs no Meet; the result is the fold Meet gives (behaviour preserving: Meet is the only producer of a meet, so the fold
// of a meet's own operands is that meet).
// An operand whose image is `static` is an image (Meet drops it: PremiseMeet, ContractEnd, OriginInference.Limit); a reader that gives
// `origin` where nothing stays reads a `static` result so.
// Prohibitions: no closure or boxed image (a struct, never a delegate); no operand filter, one whose empty selection is not `static`
// (null, or kept apart from a kept `static`: PublishedBound, OwnedImage, ReadPublishedEnd); no seeded fold (OriginInference.Open's
// fold from its Opened bound); no operand list out; no copy of the shortcut outside this owner.
//
// The static instance (AtStatic) is this map over a Type: the instance at which every Origin is `static` but the per-call ones that a
// Function Type quantifies (StaticImage), each other part kept, a raw layer's owning mark too (TyCtxt.Rebuild). What selects by Origins, a
// Contract reference's arguments, a projection's path head and a layout, reads at it as at every instance that differs in Origins alone, so it
// stands for them (the instance collector's representative, SPEC 8.3.3). A condition it leaves Unknown was proved at the use (Binding.InstanceProof):
// it does not reach an Origin of the function around a Closure that the Closure's signature names, no part of its Type (DECISIONS R4-M159).
// Memoized by the Type, like the interning. Never an instance key, which TyCtxt.Erase gives, and never read by a check of a body, whose
// relations are the question there.
public sealed partial class Binding
{
    private readonly Dictionary<BoundType, BoundType> staticTypes = new();

    // What an image (MeetImage) makes of one atom of a meet: its image, or null where it has none (a partial map only).
    private interface IOriginImage
    {
        BoundOrigin? Of(BoundOrigin atom);
    }

    internal BoundType AtStatic(BoundType type)
    {
        if (!type.CarriesOrigin && !type.ContainsNested)
        {
            return type; // A nested definition's context can name an Origin that its Type does not carry.
        }

        if (!this.staticTypes.TryGetValue(type, out var image))
        {
            this.staticTypes.Add(type, image = this.AtStaticParts(type));
        }

        return image;
    }

    private BoundType AtStaticParts(BoundType type)
    {
        var parts = this.PartsOf(type);
        var (components, origins, image) = (new BoundType[parts.Types.Count], new BoundOrigin[parts.Origins.Count], default(StaticImage));
        for (var i = 0; i < components.Length; i++)
        {
            components[i] = this.AtStatic(parts.Types[i]);
        }

        for (var i = 0; i < origins.Length; i++)
        {
            origins[i] = this.MeetImage(parts.Origins[i], ref image, out _);
        }

        var origin = type.Origin is { } outer ? this.MeetImage(outer, ref image, out _) : null;
        var own = this.types.Rebuild(type, components.AsSpan(0, type.Components.Count), origin, origins.AsSpan(0, type.OriginArguments.Count));
        return type.InstanceContext is { } made && TyCtxt.HeldType(type) is null ? this.WithContext(own, this.types.AtStatic(made)) : this.RebuildParts(type, own, components, origins);
    }

    private BoundOrigin MeetImage<T>(BoundOrigin origin, ref T image, out bool none)
        where T : IOriginImage, allows ref struct
    {
        if (origin.Kind != OriginKind.Intersection)
        {
            var atom = image.Of(origin);
            none = atom is null;
            return atom ?? origin;
        }

        none = false;
        var operands = origin.Operands;
        var first = 0;
        BoundOrigin? read = origin;
        for (; first < operands.Count; first++)
        {
            read = image.Of(operands[first]);
            if (!ReferenceEquals(read, operands[first]))
            {
                break;
            }
        }

        if (first == operands.Count)
        {
            return origin;
        }

        if (read is null)
        {
            none = true;
            return origin;
        }

        var result = BoundOrigin.Static;
        for (var i = 0; i < first; i++)
        {
            result = this.Meet(result, operands[i]);
        }

        result = this.Meet(result, read);
        for (var i = first + 1; i < operands.Count; i++)
        {
            if (image.Of(operands[i]) is not { } next)
            {
                none = true;
                return origin;
            }

            result = this.Meet(result, next);
        }

        return result;
    }

    // The per-call Origins that a Function Type quantifies (SPEC 8.10), which are its own in every instance; every other Origin is static.
    private readonly struct StaticImage : IOriginImage
    {
        public BoundOrigin? Of(BoundOrigin atom) => atom is { Kind: OriginKind.Input, Binder: FunctionTypeKoto } ? atom : BoundOrigin.Static;
    }
}
