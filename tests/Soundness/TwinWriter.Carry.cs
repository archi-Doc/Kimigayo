// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Soundness;

// carry, the function that uses the lender: what it passes, what it needs for that, and the Caller around the use.
internal sealed partial class TwinWriter
{
    // What carry passes to the lender, by the lender's input.
    private readonly Dictionary<string, string> arguments = [];

    // carry's contract; each input has the argument that the frame passes, with the holes {lent}, {long} and {meet}.
    private readonly Signature carry = new();
    private readonly List<string> statements = [];

    // G2236: two Origins related by a clause of the getter's caller are an internal error, so the closed twin lends at the long Origin itself.
    private Origins HeaderOrigins => this.isRelated && this.rows.Use.Is("oneOrigin") ? CarryOrigins with { Short = CarryOrigins.Long } : CarryOrigins;

    // The Type of an abstract carry's lent value.
    private string AbstractLent => this.rows.Source.CallerLent ?? this.rows.Source.Lent!;

    // The short borrow in carry, and a borrow there that the maker of an argument may take as the short one: an abstract carry has only the long one.
    private string ShortBorrow => this.rows.Lent.Is("fixed") ? "o@follow" : "o";

    private string MakerBorrow => this.isAbstract ? this.rows.Route.LongValue : this.ShortBorrow;

    private void ComposeArguments()
    {
        var (source, route) = (this.rows.Source, this.rows.Route);
        this.arguments["v"] = this.isAbstract ? "o@move" : source.LentArgument.Replace("{ov}", this.ShortBorrow);
        this.arguments["x5"] = ".None";
        this.arguments["p"] = "p";
        this.arguments["q0"] = "q0";
        this.arguments["q9"] = route.LongValue;
        this.arguments["k0"] = route.HelperUse;

        this.carry.Inputs.Add(this.isAbstract ? new("o", this.AbstractLent, source.LentArgument.Replace("{ov}", "{lent}")) : new("o", this.HeaderOrigins.Write(this.rows.Lent.Type), "{lent}"));
        this.carry.Inputs.Add(new("p", CarryOrigins.Write(route.Target), "{long}"));
        if (route.HelperInput is { } helper)
        {
            this.carry.Inputs.Add(Input.Parse(CarryOrigins.Write(helper), route.HelperArgument));
        }

        this.holes["apar"] = this.carry.InputText;
        this.holes["aargs"] = this.carry.Arguments(x => this.arguments.GetValueOrDefault(x.Name, x.Name));
        switch (this.rows.Position.Name)
        {
            case "input" or "field":
                this.arguments["w"] = this.ComposeEvidence();
                break;
            case "constraint":
                this.statements.Add(this.Local("c7", "Cz<{W}>", "Cz.init()"));
                this.arguments["c0"] = "c7@move";
                break;
            case "captured":
                this.statements.Add(this.Local("w0", "{W}", this.Literal!));
                break;
        }
    }

    // The argument at the input that states the relation, with the inputs and statements that carry needs for it.
    private string ComposeEvidence()
    {
        var literal = this.Literal!;
        switch (this.rows.Evidence.Name)
        {
            case "literal":
                return literal;
            case "default":
                this.lender.Inputs[0] = this.lender.Inputs[0] with { Default = literal };
                return string.Empty;
            case "join":
                this.carry.Inputs.Add(new("one", "i32", "1"));
                return $"(if one == 1 => {literal} else => {literal})";
            case "callResult":
                return this.CallMaker(literal);
            case "annotatedLet":
                this.statements.Add(this.Local("w1", "{W}", literal));
                break;
            case "inferredLet":
                this.statements.Add($"let w1 = {this.CallMaker(literal)}");
                break;
            case "place":
                this.carry.Inputs.Add(new("w1", this.Term(this.Weakened(isResult: false, CarryOrigins), !this.keepsT, this.carry.Sets), literal));
                break;
            default:
                this.ComposeSlot(this.rows.Evidence);
                break;
        }

        return "w1@move";
    }

    // A function that returns the literal at its declared Type: a call's result has that Type, not the literal's.
    private string CallMaker(string literal)
    {
        var contract = this.Contract(DefinitionOrigins, concrete: !this.keepsT && (this.isAnonymous || this.rows.Use.Is("concreteLender")));
        var maker = new Signature { Result = contract.Inputs[0].Type };
        maker.Generics.AddRange(contract.Generics);
        maker.Constraints.AddRange(contract.Constraints);
        maker.Sets.AddRange(contract.Sets);
        maker.Inputs.Add(new("x8", "ref/i32 during a", this.MakerBorrow));
        maker.Inputs.Add(contract.Inputs.Find(static x => x.Name == "p") with { Name = "x9", Argument = "p" });
        maker.Inputs.AddRange(contract.Inputs.Where(static x => x.Name == "x5").Select(static x => x with { Argument = ".None" }));
        if (this.lenderStates)
        {
            maker.Relations.Add(DefinitionOrigins.Clause);
        }

        this.declarations.Add(maker.Function("mkw", $"return {literal}"));
        return $"mkw{(maker.Generics.Count == 0 ? string.Empty : this.TypeArguments())}({maker.Arguments(static x => x.Argument)})";
    }

    // A value whose Type slot only a signature binds: that signature holds the layered Type.
    private void ComposeSlot(EvidenceRow slot)
    {
        List<string> sets = [];
        this.declarations.Add(slot.Declarations);
        this.declarations.Add(Template.Fill(slot.Function, new() { ["w"] = Type(slot.FunctionOrigins, sets), ["wset"] = Template.Lines(sets) }));
        this.holes["w"] = Type(CarryOrigins, sets: null);
        this.holes["o8"] = this.MakerBorrow;
        this.holes["q9"] = this.rows.Route.LongValue;
        this.statements.Add(Template.Fill(slot.Before, this.holes));
        this.AddInputs(slot.CallerInput, slot.CallerArgument);

        string Type(Origins at, List<string>? sets) => this.WriteType(this.Layered(concrete: true), this.rows.Source.SetClauses, at, sets);
    }

    // Adds inputs, one a line, with their arguments.
    private void AddInputs(string? inputs, string passed)
        => this.carry.Inputs.AddRange(inputs is null ? [] : inputs.Split('\n').Zip(passed.Split('\n'), (x, y) => Input.Parse(Template.Fill(x, this.holes), Template.Fill(y, this.holes))));

    // `let name: form = value`, with the carrier of carry's Origins in the form.
    private string Local(string name, string form, string value)
    {
        List<string> sets = [];
        var type = form.Replace("{W}", this.Term(CarryOrigins, !this.keepsT, sets));
        return Template.Lines($"let {name}: {type} = {value}", sets.Count == 0 ? string.Empty : Template.Indent(Template.Lines(sets)));
    }

    private string Passed(Signature contract) => contract.Arguments(x => this.arguments[x.Name]);

    // The explicit Type arguments of a use: carry's T, or the Source's and the Layer's own.
    private string TypeArguments() => this.keepsT ? $"<{this.rows.Source.Generic}>" : this.ConcreteArguments(this.rows.Source.Instance);

    private string ConcreteArguments(string? source)
    {
        var types = new[] { source, this.rows.Layer.Instance }.OfType<string>().Select(CarryOrigins.Write).ToList();
        if (types.Count == 0)
        {
            return string.Empty;
        }

        if (this.rows.Position.Name == "constraint")
        {
            types.Add($"Cz<{this.Term(CarryOrigins, concrete: true, sets: null)}>");
        }

        return $"<{string.Join(", ", types)}>";
    }
}
