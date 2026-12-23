// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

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
// nothing is allocated where no operand changes, and a changed meet is interned once, with no meet formed on the way (MeetOf), so an
// unchanged meet costs no union and a changed one a single one; the result is the fold Meet gives (behaviour preserving: Meet is the only
// producer of a meet, so the fold of a meet's own operands is that meet).
// An operand whose image is `static` is an image (Meet drops it: PremiseMeet, ContractEnd, OriginInference.Limit); a reader that gives
// `origin` where nothing stays reads a `static` result so.
// Prohibitions: no closure or boxed image (a struct, never a delegate); no operand filter, one whose empty selection is not `static`
// (null, or kept apart from a kept `static`: PublishedBound, OwnedImage, ReadPublishedEnd); no seeded fold (OriginInference.Open's
// fold from its Opened bound); no operand list out; no copy of the shortcut outside this owner.
public sealed partial class Binding
{
    // What an image (MeetImage) makes of one atom of a meet: its image, or null where it has none (a partial map only).
    private interface IOriginImage
    {
        BoundOrigin? Of(BoundOrigin atom);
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

        var images = this.originScratch.Rent(operands.Count);
        try
        {
            for (var i = 0; i < operands.Count; i++)
            {
                if ((i < first ? operands[i] : i == first ? read : image.Of(operands[i])) is not { } next)
                {
                    none = true;
                    return origin;
                }

                images[i] = next;
            }

            return this.MeetOf(images.AsSpan(0, operands.Count));
        }
        finally
        {
            this.originScratch.Return(images, clearArray: true);
        }
    }
}
