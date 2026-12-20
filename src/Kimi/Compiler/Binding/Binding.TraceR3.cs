// Scratch trace for PLAN G2722 round 3 (never lands).
namespace Kimi.Compiler;

public sealed partial class Binding
{
    private static readonly bool R3Arg = System.Environment.GetEnvironmentVariable("KIMI_R3_ARG") == "1";

    private static readonly bool R3Anchor = System.Environment.GetEnvironmentVariable("KIMI_R3_ANC") == "1";

    private static readonly bool TraceR3On = System.Environment.GetEnvironmentVariable("KIMI_R3_TRACE") == "1";

    internal static void TraceR3(string text)
    {
        if (TraceR3On)
        {
            System.Console.Error.WriteLine("R3 " + text);
        }
    }

    internal static string TO(BoundOrigin? origin)
    {
        if (origin is null)
        {
            return "null";
        }

        if (origin.Kind == OriginKind.Intersection)
        {
            var parts = new string[origin.Operands.Count];
            for (var i = 0; i < parts.Length; i++)
            {
                parts[i] = TO(origin.Operands[i]);
            }

            return "(" + string.Join(" & ", parts) + ")";
        }

        string text;
        try
        {
            text = OriginDisplay(origin, null).Text;
        }
        catch (System.Exception)
        {
            text = origin.Name;
        }

        var bt = origin.Binder is { } b ? b.ToString().Replace("\n", " ").Replace("\r", string.Empty) : "-";
        bt = bt.Length > 24 ? bt[..24] : bt;
        return $"{text}<{origin.Kind}:{origin.Slot}:{bt}>";
    }
    // The Origins of a Type at each place (the plain display shows none): Name/Kind@Origin<arguments>(components).
    internal static string TT(BoundType? type)
    {
        if (type is null)
        {
            return "null";
        }

        var sb = new System.Text.StringBuilder();
        sb.Append(type.Name).Append('/').Append(type.Kind);
        if (type.Origin is { } own)
        {
            sb.Append(" @").Append(TO(own));
        }

        if (type.OriginArguments.Count > 0)
        {
            sb.Append(" <");
            for (var i = 0; i < type.OriginArguments.Count; i++)
            {
                sb.Append(i == 0 ? string.Empty : ", ").Append(TO(type.OriginArguments[i]));
            }

            sb.Append('>');
        }

        if (type.Components.Count > 0)
        {
            sb.Append(" (");
            for (var i = 0; i < type.Components.Count; i++)
            {
                sb.Append(i == 0 ? string.Empty : " | ").Append(TT(type.Components[i]));
            }

            sb.Append(')');
        }

        return sb.ToString();
    }
}
