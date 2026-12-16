// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Soundness;

/// <summary>One row of each axis, or of some: six bits an axis, 0 while the axis is open, else the row's number from 1.</summary>
/// <param name="Bits">The rows' numbers.</param>
internal readonly record struct Combination(ulong Bits)
{
    /// <summary>The axes in their order.</summary>
    internal static readonly Axis[] Axes = Enum.GetValues<Axis>();

    private const int Width = 6;

    public SourceRow Source => (SourceRow)this.Row(Axis.Source);

    public PositionRow Position => (PositionRow)this.Row(Axis.Position);

    public UseRow Use => (UseRow)this.Row(Axis.Use);

    public RouteRow Route => (RouteRow)this.Row(Axis.Route);

    public LayerRow Layer => (LayerRow)this.Row(Axis.Layer);

    public PartsRow Parts => (PartsRow)this.Row(Axis.Parts);

    public LentRow Lent => (LentRow)this.Row(Axis.Lent);

    public EvidenceRow Evidence => (EvidenceRow)this.Row(Axis.Evidence);

    public CallerRow Caller => (CallerRow)this.Row(Axis.Caller);

    public DeathRow Death => (DeathRow)this.Row(Axis.Death);

    public int this[Axis axis] => (int)(this.Bits >> (Width * (int)axis)) & ((1 << Width) - 1);

    public Row Row(Axis axis) => FrameP.Rows[(int)axis][this[axis] - 1];

    public Combination With(Axis axis, int row) => new((this.Bits & ~this.Only(axis).Bits) | ((ulong)row << (Width * (int)axis)));

    /// <summary>Gets the rows of some axes; the others are open.</summary>
    /// <param name="axes">The axes.</param>
    /// <returns>The partial combination.</returns>
    public Combination Only(params ReadOnlySpan<Axis> axes)
    {
        var bits = 0ul;
        foreach (var axis in axes)
        {
            bits |= (ulong)this[axis] << (Width * (int)axis);
        }

        return new(bits);
    }

    /// <summary>Reads coordinates, <c>axis=row</c> joined by spaces; an axis that is not named stays open.</summary>
    /// <param name="coordinates">The coordinates.</param>
    /// <returns>The partial combination.</returns>
    public static Combination Parse(string coordinates)
    {
        var c = default(Combination);
        foreach (var part in coordinates.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var (axis, names) = Condition.Split(part, '=');
            c = c[axis] == 0 ? c.With(axis, Condition.Number(axis, names)) : throw new FormatException($"'{coordinates}' names the axis {axis} twice.");
        }

        return c;
    }

    public override string ToString()
    {
        var c = this;
        return string.Join(' ', Axes.Where(x => c[x] != 0).Select(x => $"{x.ToString().ToLowerInvariant()}={c.Row(x).Name}"));
    }
}
