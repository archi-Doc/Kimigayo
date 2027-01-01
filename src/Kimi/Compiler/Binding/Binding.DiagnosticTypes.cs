// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Text;
using Kimi.Checking;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // Diagnostic publication needs structural Types, not BoundType.Name (which is only the declaration's short name).
    // Kimi position/range identities are qualified even when a user declaration hides their normal alias.
    internal static string DiagnosticTypeName(object value) => DiagnosticTypeName(value, null, null);

    // `shown`, when given, is the one Origin the display writes, at the first borrow layer that has it, as `shownText` in the layer's
    // braces (SPEC 15.3.1), as in `uniq/ref{static}/i32`.
    internal static string DiagnosticTypeName(object value, BoundOrigin? shown, string? shownText)
        => DisplayTypeName(value, shown, shownText, null);

    internal static string DiagnosticLengthName(BoundLength length, HoverBudget? budget = null)
    {
        var text = new StringBuilder();
        AppendDiagnosticLength(text, length, budget);
        return text.ToString();
    }

    // Hover identifies the complete contextual Type, including every Origin, each as this Binding completes it (CompletedOrigin: a
    // deferred result slot's atom Final proved prints as its completion, also inside a Closure's signature; R7-O2 O2-F); ordinary
    // diagnostic spelling is unchanged.
    internal string HoverTypeName(BoundType type) => DisplayTypeName(type, null, null, this);

    // The adapter's text of a mismatch side's form (SPEC 23.3).
    private static string FormText(MismatchForm form, int count) => (form, count) switch
    {
        (MismatchForm.AnonymousFunction, < 0) => "an anonymous function",
        (MismatchForm.AnonymousFunction, 1) => "an anonymous function with 1 parameter",
        (MismatchForm.AnonymousFunction, _) => $"an anonymous function with {count} parameters",
        (MismatchForm.IntegerLiteral, _) => "integer literal",
        (MismatchForm.FloatingPointLiteral, _) => "floating-point literal",
        (MismatchForm.PositionType, _) => "a Type proven Position or PositionRange",
        (MismatchForm.FixedArray, _) => "a fixed array",
        (MismatchForm.Option, _) => "an Option",
        _ => throw new ArgumentOutOfRangeException(nameof(form)),
    };

    // The display does not recurse on the Type (DECISIONS BU-153): Show notes a form's parts (ShowForm), then the instance it holds,
    // in reading order (Emit), and the loop shows them from one list used as a stack, so neither a Type's height nor a chain of
    // closure signatures, which the height does not count (BU-71), reaches the host stack. A Primitive or Parameter returns before
    // the list exists: a Bind, and a check without Hover whose records name no structural Type, allocate nothing more; each
    // structural Type displayed adds one list.
    private static string DisplayTypeName(object value, BoundOrigin? shown, string? shownText, Binding? hover)
    {
        var complete = hover is not null;
        if (value is not BoundType type)
        {
            return (string)value;
        }

        // SPEC 8.1.2: a pair target is shown as its pair, `s/T`, which an ordinary diagnostic writes without its outer Origin.
        if (type.Kind is BoundTypeKind.Primitive or BoundTypeKind.Parameter && (!complete || (!type.CarriesOrigin && type.Symbol?.Kind != BindingSymbolKind.SemanticsTarget)))
        {
            return type.Symbol is { Kind: BindingSymbolKind.SemanticsTarget, Pair: { } pair } && type.Kind == BoundTypeKind.Parameter ? pair.Name + "/" + type.Name : type.Name;
        }

        var budget = complete ? new HoverBudget() : null;
        var text = new StringBuilder();
        List<DisplayPart> parts = [new(type, 0)];
        var form = 0;
        var depth = 0;
        while (parts.Count != 0)
        {
            var part = parts[^1];
            form = parts.Count - 1;
            parts.RemoveAt(form);
            depth = part.Depth + 1;

            // Hover's depth (HoverLimits.Depth) is the part's nesting, as a recursive walk counts it.
            budget?.At(part.Depth);
            switch (part.Value)
            {
                case BoundType when budget is null && text.Length > DiagnosticLimits.TypeText: // Hover is interrupted there (HoverBudget).
                    text.Append(DiagnosticText.Elision);
                    break;
                case BoundType inner:
                    Show(inner);
                    break;
                case string piece:
                    text.Append(piece);
                    break;
                case BoundOrigin origin:
                    text.Append(DisplayOrigin(hover?.CompletedOrigin(origin) ?? origin, budget));
                    break;
                case BoundLength length:
                    AppendDiagnosticLength(text, length, budget);
                    break;
                case BindingSymbol declaration:
                    AppendDeclaration(declaration);
                    break;
                default:
                    throw new UnreachableException();
            }

            parts.Reverse(form, parts.Count - form);
        }

        return text.ToString();

        // Notes the next parts of the form Show is reading: a text is written at once while nothing of its form waits before it; a
        // Type, an Origin (DisplayOrigin), a length or a declaration is shown after the parts noted before it; null adds nothing.
        void Emit(params ReadOnlySpan<object?> items)
        {
            foreach (var item in items)
            {
                if (item is string piece && parts.Count == form)
                {
                    text.Append(piece);
                }
                else if (item is not null)
                {
                    parts.Add(new(item, depth));
                }
            }
        }

        // SPEC 3.2.1, 6.1.3 (DECISIONS BU-60, R7-M135): a nested definition's Type, a Closure Type or the Item of a function declared
        // in a body, is one per Type instance it holds, so it shows that instance after its form, as `closure (T) -> T in Box<i32>`
        // (DIAGNOSTICS: a mismatch's Types keep their differing parts); a context a function's instance made, and none, add nothing.
        // Here, not in the Closure arm: a held Item has the Closure's fact (BU-222), so that arm alone would need a copy in the Item arm.
        void Show(BoundType current)
        {
            ShowForm(current);

            // HeldInstance's first term (design-b2a N2's one exception, B's ruling (m)): the display holds no TyCtxt, and without a context
            // HeldInstance's fallback names no instance to show.
            if (TyCtxt.HeldType(current) is { } held)
            {
                Emit(" in ", held);
            }
        }

        void ShowForm(BoundType current)
        {
            if (current is { Kind: BoundTypeKind.RestedProjection, Components: [var formed] })
            {
                // A rested projection shows its projection as written (SPEC 8.2.3; the owner's O-690 (a)).
                Show(formed);
                return;
            }

            using var guard = budget?.Enter();
            budget?.Charge(current.Name.Length);
            if (current is { Kind: BoundTypeKind.Parameter, Symbol: { Kind: BindingSymbolKind.SemanticsTarget, Pair: { } semantics } })
            {
                Emit(semantics.Name);
                Braces(complete ? current.Origin : null);
                Emit("/", current.Name);
                return;
            }

            if (current.Kind is BoundTypeKind.Semantics or BoundTypeKind.SemanticsApplication && current.Components.Count == 1)
            {
                var group = current.Components[0].Kind == BoundTypeKind.Function;
                if (current.Kind == BoundTypeKind.Semantics)
                {
                    Emit(current.Semantics.ToText());
                }
                else
                {
                    Selector(current.Symbol!);
                }

                Braces(current.Origin);
                Emit(group ? "/(" : "/", current.Components[0], group ? ")" : null);
                return;
            }

            if (current.Kind == BoundTypeKind.SemanticsAdaptation)
            {
                Emit("case ");
                Selector(current.Symbol!);
                Emit(" { ");
                var index = 0;
                foreach (var mode in SemanticsOrder)
                {
                    if (((SemanticsMask)current.Length).Contains(mode))
                    {
                        if (index != 0)
                        {
                            Emit("; ");
                        }

                        Emit(mode.ToText(), " => ", current.Components[index++]);
                    }
                }

                Emit(" }");
                return;
            }

            if (current.Kind == BoundTypeKind.AssociatedProjection && current.Components.Count != 0)
            {
                // SPEC 8.5: a projection reads as written, T.Item or Self.LentItem{step}.
                Emit(current.Components[0], ".", current.Name);
                for (var i = 0; i < current.OriginArguments.Count; i++)
                {
                    Emit(i == 0 ? "{" : ", ", current.OriginArguments[i]);
                }

                if (current.OriginArguments.Count != 0)
                {
                    Emit("}");
                }

                return;
            }

            if (current.Kind == BoundTypeKind.FunctionItem)
            {
                Emit("function item ", current.Symbol!);
                var slots = current.LengthArguments.Length == 0 ? current.Components.Count : current.LengthArguments.Length;
                var component = 0;
                for (var i = 0; i < slots; i++)
                {
                    Emit(i == 0 ? "<" : ", ");
                    if (i < current.LengthArguments.Length && current.LengthArguments[i] is { } length)
                    {
                        Emit(length);
                    }
                    else
                    {
                        Emit(current.Components[component++]);
                    }
                }

                while (component < current.Components.Count)
                {
                    Emit(slots++ == 0 ? "<" : ", ", current.Components[component++]);
                }

                if (slots != 0)
                {
                    Emit(">");
                }

                return;
            }

            if (current.Kind == BoundTypeKind.Closure)
            {
                // SPEC 7.7: a closure Type has no written name; its components are the captured environment, so it is shown by
                // the signature of its anonymous function, also when the closure node itself failed, as at a call argument.
                Emit("closure ", ClosureDef.Of(current)?.Signature);
                return;
            }

            if (current.Kind == BoundTypeKind.Function && current.Components.Count == 2)
            {
                // SPEC 15.3.4, F.5: the header where Origins are shown, and the inputs' Names.
                for (var i = 0; complete && current.Binder is { } signature && HeaderOf(signature) is { } header && i < header.Items.Length; i++)
                {
                    Emit(i == 0 ? "{origin " : ", origin ", ((IdentifierNameKoto)header.Items[i].Value).IdentifierName, i == header.Items.Length - 1 ? "} " : null);
                }

                if (current.Binder is FunctionTypeKoto { InputNames: { } names })
                {
                    for (var i = 0; i < names.Length; i++)
                    {
                        Emit(i == 0 ? "(" : ", ", names[i].Name, names[i].Name is null ? null : ": ", current.Components[0].Components[i]);
                    }

                    Emit(")");
                }
                else
                {
                    Emit(current.Components[0]);
                }

                Emit(" -> ", current.Components[1]);
                return;
            }

            if (current.Kind == BoundTypeKind.FixedArray)
            {
                Emit("[");
                if (current.LengthExpression is { } length)
                {
                    Emit(length);
                }
                else
                {
                    Emit(current.Length < 0 ? "_" : current.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }

                Emit(" of ", current.Components[0], "]");
                return;
            }

            if (complete && current.Symbol is { } nominal && (nominal.Kind == BindingSymbolKind.Type || current.OriginArguments.Count != 0))
            {
                Path(nominal, current, 0, 0);
                Braces(current.Origin); // A Slice's slot is its own Origin.
                return;
            }

            if (current.Kind != BoundTypeKind.Tuple)
            {
                if (current.Symbol?.LibraryDeclaration is KimiDeclarationId.FromEnd or KimiDeclarationId.Start or KimiDeclarationId.End or
                    KimiDeclarationId.Range or KimiDeclarationId.ClosedRange or KimiDeclarationId.ResolvedRange)
                {
                    Emit("Kimi.");
                }

                Emit(current.Name);
            }

            if (current.Components.Count != 0 || current.Kind == BoundTypeKind.Tuple)
            {
                Emit(current.Kind == BoundTypeKind.Tuple ? "(" : "<");
                for (var i = 0; i < current.Components.Count; i++)
                {
                    Emit(i == 0 ? null : ", ", current.Components[i]);
                }

                if (complete && current.Kind == BoundTypeKind.Tuple && current.Components.Count == 1)
                {
                    Emit(",");
                }

                Emit(current.Kind == BoundTypeKind.Tuple ? ")" : ">");
            }

            Braces(complete ? current.Origin : null);
        }

        // SPEC 8.1.2: the selector of a layer or a family: a pair's binder, or the abstract Type that a made one stands for (TyCtxt.Selector), a
        // projection without the Origins it was written with, of which the selector knows none.
        void Selector(BindingSymbol selector)
        {
            if (selector.Selected is not { } selected)
            {
                Emit(selector.Pair?.Name ?? selector.Name);
                return;
            }

            var start = parts.Count;
            for (; selected is { Kind: BoundTypeKind.AssociatedProjection, Components: [var subject, ..] }; selected = subject)
            {
                parts.Insert(start, new("." + selected.Name, depth));
            }

            parts.Insert(start, new(selected, depth));
        }

        // SPEC 15.3.1: an Origin in the braces of the word or name before it. An ordinary display writes the one the record names, once.
        void Braces(BoundOrigin? origin)
        {
            if (origin is not null && (complete || ReferenceEquals(origin, shown)))
            {
                Emit("{", complete ? origin : shownText, "}");
                shown = null;
            }
        }

        // SPEC 15.3.1, F.5: a nominal Type's path. Each segment shows the arguments and the slots that its own header declares; a Type lists its
        // own first and then those of its enclosing declaration (Binding.Origins.Schemas), so an enclosing segment's stand behind them. A
        // qualifier's open slot (BindContainerQualifier) has no Origin and is left out.
        void Path(BindingSymbol symbol, BoundType type, int argument, int slot)
        {
            using var guard = budget?.Enter();
            budget?.Charge(symbol.Name.Length);
            var header = symbol.Declaration as DeclarationContainerKoto;
            var (arguments, slots) = (header?.GenericParameterNodes.Count ?? 0, header?.OriginNames.Count ?? 0);
            if (DeclaringOwner(symbol) is { } owner)
            {
                if (owner.Declaration is DeclarationContainerKoto)
                {
                    Path(owner, type, argument + arguments, slot + slots);
                }
                else
                {
                    Emit(owner);
                }

                Emit(".");
            }

            Emit(symbol.Name);
            var shows = false;
            for (var i = argument; i < Math.Min(argument + arguments, type.Components.Count); i++)
            {
                Emit(shows ? ", " : "<", type.Components[i]);
                shows = true;
            }

            Emit(shows ? ">" : null);
            shows = false;
            for (var i = slot; i < Math.Min(slot + slots, type.OriginArguments.Count); i++)
            {
                if (type.OriginArguments[i] is { } origin)
                {
                    Emit(shows ? ", " : "{", slots == 1 ? null : header!.OriginNames[i - slot] + ": ", origin);
                    shows = true;
                }
            }

            Emit(shows ? "}" : null);
        }

        void AppendDeclaration(BindingSymbol symbol)
        {
            using var guard = budget?.Enter();
            budget?.Charge(symbol.Name.Length);
            if (DeclaringOwner(symbol) is { } owner)
            {
                AppendDeclaration(owner);
                text.Append('.');
            }

            text.Append(symbol.Name);
        }

        // Equal call signatures and short names do not identify equal Item Types. Keep the declaring containers.
        static BindingSymbol? DeclaringOwner(BindingSymbol symbol)
            => HirTables.Symbol(symbol.Scope.Owner) is { Name.Length: > 0, Kind: BindingSymbolKind.Container or BindingSymbolKind.Type or BindingSymbolKind.Function } owner &&
                !ReferenceEquals(owner, symbol) ? owner : null;
    }

    // An Origin's text in braces (SPEC 15.3.1, F.8): an expression, a meet by its operands and without the grouping that a relation's operand
    // has; for one that is no expression, a sign that no program can write.
    private static string Braced(BoundOrigin origin, Koto? value, bool typeLevel, Koto? node)
        => origin.Kind == OriginKind.Intersection ? string.Join(" and ", origin.Operands.Select(x => Braced(x, null, typeLevel, null)))
            : Sign(OriginDisplay(origin, value, typeLevel, node));

    private static string Sign(DiagnosticOrigin display) => display.Kind == "expression" ? display.Text : $"<{display.Kind} origin: {display.Text}>";

    // The text of an Origin that a display writes for itself: every one in Hover, a projection's arguments in a record. An unnamed Origin
    // of a body is a sign as Braced's: in Hover its place; in a record, which no edit elsewhere may change, its words (OriginWords) or its kind.
    private static string DisplayOrigin(BoundOrigin origin, HoverBudget? budget)
    {
        using var guard = budget?.Enter();
        budget?.Charge(origin.Name.Length);
        if (origin.Kind == OriginKind.Static || origin is { Kind: OriginKind.Input, Binder: null })
        {
            return origin.Name; // `static`, or an atom of the contract flow by its own name: a choice or a placeholder (TyCtxt.ContractFlow).
        }

        if (origin is { Kind: OriginKind.Projection, Slot: ReceiverSlot })
        {
            return "self"; // A constructor's or destructor's receiver.
        }

        // An input's Origin has a text only where its binder has that input: a function reference's own (ReferenceSlots.None) shows its place.
        if (origin.Kind == OriginKind.Parameter || (origin.Kind == OriginKind.ConstraintSet && !IsPlaceApart(origin)) ||
            (origin.Kind == OriginKind.Input && (origin.Occurrence is not null || (uint)origin.InputIndex < (uint)InputCount(origin.Binder!))))
        {
            return Braced(origin, null, typeLevel: true, null);
        }

        if (origin.Kind == OriginKind.Intersection)
        {
            return string.Join(" and ", origin.Operands.Select(x => DisplayOrigin(x, budget)));
        }

        if (budget is null && OriginWords(origin, null, typeLevel: true, null) is { } words)
        {
            return Sign(words);
        }

        var at = budget is null ? null : origin.Occurrence ?? origin.Binder;
        var position = at?.CodeContext.SourceDocument?.GetPosition(at.Span.Start);
        return position is { } location
            ? $"<{origin.Kind.ToString().ToLowerInvariant()} origin at {location.Line + 1}:{location.Character + 1}>"
            : $"<{origin.Kind.ToString().ToLowerInvariant()} origin>";
    }

    // A part of a Type's display still to show: a text, a Type, an Origin (DisplayOrigin), a length or a declaration, at its Hover depth.
    private readonly record struct DisplayPart(object Value, int Depth);

    private static void AppendDiagnosticLength(StringBuilder text, BoundLength length, HoverBudget? budget = null)
    {
        using var guard = budget?.Enter();
        if ((length.Parameter ?? length.OpenSlot) is { } parameter)
        {
            text.Append(parameter.Name); // A length atom shows its slot's name (Binding.OpenSlots), as a Type atom does.
        }
        else if (length.IsConstant)
        {
            text.Append(length.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        else if (length.Values is { } values)
        {
            // An interpolation term has no source form (R8-W2): the MIR dump writes its literal bytes, its kind and its value Types.
            var kind = length.Operation switch
            {
                LengthOperation.InterpolationBound => " + bound",
                LengthOperation.InterpolationHint => " + hint",
                _ => throw new ArgumentOutOfRangeException(nameof(length)),
            };
            text.Append('(').Append(length.Value.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Append(kind).Append(DiagnosticTypeName(values)).Append(')');
        }
        else
        {
            text.Append('(');
            if (length.Operation == LengthOperation.Neg)
            {
                text.Append('-');
                AppendDiagnosticLength(text, length.Left!, budget);
            }
            else
            {
                AppendDiagnosticLength(text, length.Left!, budget);
                text.Append(length.Operation switch { LengthOperation.Add => " + ", LengthOperation.Sub => " - ", LengthOperation.Mul => " * ", LengthOperation.Div => " / ", _ => " % " });
                AppendDiagnosticLength(text, length.Right!, budget);
            }

            text.Append(')');
        }
    }
}
