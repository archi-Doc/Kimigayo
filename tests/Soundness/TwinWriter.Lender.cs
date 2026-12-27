// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Soundness;

// The lender: its definition, the required side of a comparison, its statements, and the holes of the Use's texts.
internal sealed partial class TwinWriter
{
    private Signature lender = new();
    private Signature? required;
    private string lenderBody = string.Empty;

    private void ComposeLender()
    {
        var (use, omitsLent) = (this.rows.Use, this.rows.Lent.Is("omitted"));
        var definition = this.isAnonymous ? CarryOrigins : omitsLent ? new("v", "q9") : DefinitionOrigins;
        this.lender = this.Contract(definition, use.Is("concreteLender") || (this.isAnonymous && !this.keepsT), omitsLent: omitsLent);
        if (this.keepsT && (use.Is("concreteLender") || this.isAnonymous))
        {
            // The one Type parameter is carry's: its header names it, and the lender of a signature is concrete.
            this.lender.Generics.Clear();
            this.lender.Constraints.Clear();
        }

        if (this.rows.Position.Name == "clause" || (this.lenderStates && !this.isAnonymous))
        {
            this.lender.Relations.Add(definition.Clause);
        }

        if (this.conforms)
        {
            this.ComposeRequirement();
        }
        else if (use.Is("compare") && use.Name != "getter")
        {
            this.required = this.Contract(CarryOrigins, concrete: true, this.Weakened(this.rows.Position.IsResult, CarryOrigins), omitsLent: !this.isRelated && this.rows.Lent.Is("perCall"));
        }

        this.lenderBody = this.LenderStatements(definition);
    }

    // A requirement names its own Origins. One that its weakened Type needs is an input of both sides, so that each side has the same inputs.
    private void ComposeRequirement()
    {
        this.required = this.Contract(DefinitionOrigins, concrete: false, this.Weakened(this.rows.Position.IsResult, DefinitionOrigins));
        if (this.needsMeet)
        {
            var meet = new Input("q0", $"ref/i32 during {Origins.Meet}");
            this.lender.Inputs.Add(meet);
            this.required.Inputs.Add(meet);
            this.required.Relations.AddRange(this.lendsT ? [] : [Outlives(DefinitionOrigins.Short, Origins.Meet)]);
            this.required.Relations.Add(Outlives(DefinitionOrigins.Long, Origins.Meet));
        }

        if (this.isRelated && !this.lenderWitnesses)
        {
            this.required.Relations.Add(DefinitionOrigins.Clause);
        }
    }

    // What the lender does: it lends the short borrow by the Route, and gives the Parts' literal for a result that states the relation.
    private string LenderStatements(Origins definition)
    {
        var (route, isDestructor) = (this.rows.Route, this.rows.Use.Name == "drop");
        var lent = isDestructor ? "self.v" : "v";
        var target = isDestructor ? "self.p" : "p";
        Dictionary<string, string> values = new()
        {
            ["v"] = lent,
            ["p"] = target,
            ["mv"] = this.lendsT || this.rows.Lent.Is("fixed") ? "@move" : string.Empty,
        };
        values["u"] = Template.Fill(this.rows.Source.Lending ?? (this.lendsT ? "$(v).lend(.None)" : this.rows.Lent.Lending), values);
        var returned = Template.Fill(route.Returned, values);
        this.holes["pre"] = Template.Fill(definition.Write(route.Before), values);
        this.holes["val"] = returned;
        var literal = this.rows.Position.Name switch { "result" => this.Literal, "resultInner" => ".None", _ => string.Empty };
        var result = returned.Length == 0 ? literal : literal.Length == 0 ? returned : $"({returned}, {literal})";
        return Template.Lines(this.holes["pre"], Template.Fill(route.Store, values), result.Length == 0 ? string.Empty : $"return {result}");
    }

    private void DeclareLender()
    {
        var (use, route) = (this.rows.Use, this.rows.Route);
        var asUsed = this.Contract(CarryOrigins, concrete: !this.keepsT);
        var relation = this.isRelated ? CarryOrigins.Clause : string.Empty;
        this.AddHoles(new()
        {
            // The definition.
            ["gen"] = this.lender.GenericText,
            ["pick"] = this.rows.Position.Pick,
            ["par"] = this.lender.InputText,
            ["npar"] = this.lender.PlainInputText,
            ["res"] = this.lender.ResultText,
            ["cresc"] = this.lender.ResultType,
            ["cls"] = this.lender.Clauses,
            ["tcons"] = Template.Lines(this.lender.Constraints),
            ["rel"] = Template.Lines([.. this.lender.Sets, .. this.lender.Relations]),
            ["body"] = this.lenderBody,
            ["cbody"] = this.lenderBody.Length == 0 ? "()" : this.lenderBody,
            ["caps"] = this.rows.Position.Name == "captured" ? "w0@move" : string.Empty,
            ["R"] = DefinitionOrigins.Write(route.Result ?? string.Empty),

            // The call in carry.
            ["ov"] = this.ShortBorrow,
            ["inst"] = this.isAnonymous ? string.Empty : this.TypeArguments(),
            ["cinst"] = this.ConcreteArguments(this.rows.Source.FrameInstance ?? this.rows.Source.Instance),
            ["args"] = this.Passed(this.lender),
            ["dot"] = this.FirstOfResult(),
            ["va"] = this.arguments["v"].Replace("@move", string.Empty),
            ["aw"] = this.arguments.GetValueOrDefault("w", string.Empty),
            ["Re"] = CarryOrigins.Write(route.Result ?? string.Empty),

            // The contract as carry sees it, and a helper that takes the lender as a function value.
            ["ptypes"] = asUsed.InputTypes,
            ["resc"] = asUsed.ResultType,
            ["tset"] = Template.Lines(asUsed.Sets),
            ["anames"] = this.Passed(asUsed),
            ["ares"] = route.Result is { } result ? $" -> {CarryOrigins.Write(result)}" : string.Empty,
            ["acls"] = Template.Lines([.. asUsed.Sets, relation]),
            ["ecls"] = Template.Lines([.. this.rows.Position.IsResult ? [] : asUsed.Sets, relation]), // where E stands for the result
            ["abody"] = $"{(route.Result is not null ? "return " : asUsed.Result is not null ? "let r9 = " : string.Empty)}g({this.Passed(asUsed)}){this.FirstOfResult()}",
        });
        if (this.required is { } required)
        {
            this.AddHoles(new()
            {
                ["rptypes"] = required.InputTypes,
                ["rresc"] = required.ResultType,
                ["rtset"] = Template.Lines(required.Sets),
                ["rpar"] = required.InputText,
                ["rres"] = required.ResultText,
                ["rcls"] = required.Clauses,
                ["rrel"] = Template.Lines([.. required.Sets, .. required.Relations]),
                ["rargs"] = this.Passed(required),
            });
        }

        if (use.Name == "getter")
        {
            this.AddGetterHoles();
        }
        else if (use.Name == "drop")
        {
            this.AddDestructorHoles();
        }

        this.DemandPlaces(this.rows.Position.Lender is null ? use : this.rows.Position);
        this.declarations.Add(Template.Fill(this.rows.Position.Lender ?? use.Lender, this.holes));
        this.declarations.Add(Template.Fill(use.Helper, this.holes));
    }

    // A part of the contract that the text has no place for is never left out: Refused excludes the combination, or the tables contradict it. A text
    // without $(par) writes a contract of its own, which Refused holds to the rows that it states.
    private void DemandPlaces(Row text)
    {
        if (text.Has("par"))
        {
            Demand(this.lender.Generics.Count != 0, "a Type parameter", "gen");
            Demand(this.lender.Sets.Count + this.lender.Relations.Count != 0, "a clause", "cls", "rel");
            Demand(this.lender.Result is not null, "a result", "res", "cresc", "val");
            Demand(this.rows.Position.Name == "captured", "a capture", "caps");
        }

        void Demand(bool isStated, string part, params string[] holes)
        {
            if (isStated && !Array.Exists(holes, text.Has))
            {
                throw new InvalidOperationException($"The text of {text.Name} has no place for {part}: {this.rows}");
            }
        }
    }

    // The getter's struct writes the Type three times: in the Contract's Property, in the computed Property and in its getter.
    private void AddGetterHoles()
    {
        var weakened = Weakening.Of(this.rows, isResult: true, CarryOrigins)!.Value;
        foreach (var (hole, at) in new[] { ("rw", weakened), ("cw", CarryOrigins), ("cw2", CarryOrigins) })
        {
            List<string> sets = [];
            this.holes[hole] = this.InResult(this.Carrier(at, concrete: false, sets));
            this.holes[hole + "set"] = Template.Lines(sets);
        }

        this.holes["lit"] = this.rows.Position.Name == "result" ? this.Literal : ".None";
        this.holes["hcls"] = this.isRelated ? CarryOrigins.Clause : string.Empty;
    }

    // A destructor has no inputs: the struct {b, e, s} holds them as Fields, whose own borrows live for s.
    private void AddDestructorHoles()
    {
        var contract = this.Contract(CarryOrigins, concrete: false);
        var fields = contract.Inputs.ConvertAll(x => x.Name switch
        {
            "p" => x with { Type = CarryOrigins.Write(this.rows.Route.TargetField) },
            "v" when this.rows.Lent.FieldType is { } type => x with { Type = CarryOrigins.Write(type) },
            _ => x,
        });
        this.AddHoles(new()
        {
            ["dcls"] = this.rows.Position.Name == "clause" ? CarryOrigins.Clause : string.Empty,
            ["fields"] = Template.Lines(fields.Select(x => Template.Lines($"public {(x.Name == "p" ? "var" : "let")} {x}", x.Name == "w" && contract.Sets.Count != 0 ? Template.Indent(Template.Lines(contract.Sets)) : string.Empty))),
            ["cfpar"] = string.Join(", ", fields),
            ["inits"] = Template.Lines([.. contract.Sets, .. fields.Select(static x => $"self.{x.Name} = {x.Name}@move")]),
            ["dbody"] = this.lenderBody,
        });
    }

    private void AddHoles(Dictionary<string, string> added)
    {
        foreach (var (name, text) in added)
        {
            this.holes[name] = text;
        }
    }

    // A result that states the relation stands beside the Route's value.
    private string FirstOfResult() => this.rows.Position.IsResult && this.rows.Route.Result is not null ? ".0" : string.Empty;
}
