// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;

namespace Soundness;

// Writes the program of one combination: rows in, the text of `group <name>` with `public func run() -> i32` out.
// The lender's contract is composed once, by Contract, and written wherever it is needed: at the Origins of its definition, at those of the
// caller `carry(o: ... during b, p: ... during e)` that uses it, and, for a comparison, at the weakened Origins of the required side.
// The rest is the rows' text with its holes filled. A row is asked for by name only where its place in the program is code, not text.
//
// Names in a program. carry: o the lent value or its borrow, p the long input. The lender: w the input whose Type states the relation (c0 under a
// Constraint), v the lent value, p the long input, q9 a borrow at the long Origin, k0 the Route's helper. Both: q0 an Origin below both others, and
// x5 or w8, the input by which a function over T states the relation or T's Origins.
// Checker tells by the names where an Error stands: carry's locals w0, w1, w2 and c7 hold the carrier; the frame is `outer`, if any, and `run`.

/// <summary>A program of a combination.</summary>
internal enum Twin
{
    /// <summary>The caller states no relation and the short storage dies before the read: the compiler must reject it.</summary>
    Open,

    /// <summary>The caller states the relation and the storage lives: the compiler should accept it, and it reads 7.</summary>
    Closed,

    /// <summary>The caller states the relation and the storage dies: the frame itself must be rejected.</summary>
    Cut,
}

/// <summary>Writes one twin of one combination.</summary>
internal sealed partial class TwinWriter
{
    private static readonly Origins DefinitionOrigins = new("a", "z");
    private static readonly Origins CarryOrigins = new("b", "e");

    private readonly Combination rows;
    private readonly bool dies;
    private readonly bool lendsT; // The lent value is of the Source's Type parameter T.
    private readonly bool isAbstract; // carry's lent value is of a Type parameter of carry's own.
    private readonly bool keepsT; // That Type parameter is T itself.
    private readonly bool isAnonymous; // The lender is an anonymous function: its header names carry's Origins (15.3.4) and carry's T.
    private readonly bool conforms; // The use compares an implementation with its requirement.
    private readonly bool isRelated; // carry states the relation.

    // SPEC gives a lender no premise from some carriers, as from a Function Type's parts (15.3.4). Where it needs the relation all the same, it
    // states it: in a clause or, since no clause can name the Origins in T (15.2.3), by an input Option<uniq/T during e> that holds nothing (15.6.1);
    // exclusive, since a shared one would show the contract lending an exclusive layer over T through a shared layer (15.5). Where the carrier's well-formedness is an obligation that no premise gives, in a Function Type's result, judged where it stands
    // (15.3.4), or in an implementation, whose own signature is no premise there (15.3.7), a carrier over T needs OwnedOrigins(T) to outlive e
    // as well (15.2.3): a T that holds b witnesses the relation so; another T, as a projection's subject, holds none of carry's Origins and is
    // witnessed in every twin. A nested input's well-formedness is a premise of its signature, proven at each of its calls (15.6.1): no witness.
    private readonly bool lenderWitnesses;
    private readonly bool witnessesT;
    private readonly bool lenderStates;

    private readonly List<string> declarations = [];
    private readonly Dictionary<string, string> holes = [];
    private int setCount;
    private bool needsMeet; // A weakened Type needs an Origin that both b and e outlive, which carry names by one more input.

    private TwinWriter(Combination rows, Twin twin)
    {
        this.rows = rows;
        this.isRelated = twin != Twin.Open;
        this.dies = twin != Twin.Closed;
        this.lendsT = rows.Source.Is("lentT");
        this.isAbstract = rows.Caller.Is("abstract");
        this.keepsT = this.isAbstract && rows.Source.CallerGeneric is null;
        this.isAnonymous = rows.Use.Is("closure");
        this.conforms = rows.Use.Name is "conformance" or "conformanceGeneric";
        var hasNoPremise = rows.Parts.Is("noPremise") || rows.Source.Is("noPremise");
        this.lenderWitnesses = this.isRelated && this.lendsT && (this.conforms || hasNoPremise);
        this.witnessesT = (this.conforms || rows.Parts.Is("noPremise")) && !rows.Parts.Is("nestedInput") && !this.lendsT && rows.Source.Generic is not null;
        this.lenderStates = this.isRelated && hasNoPremise && !this.lenderWitnesses;
    }

    private string Literal => this.rows.Position.Name == "field" ? ".None" : this.rows.Parts.Literal;

    // The lent value, made of the short borrow $(ov).
    private string LentValue => this.lendsT ? "Vv.init($(ov))" : "o";

    /// <summary>Writes a twin.</summary>
    /// <param name="rows">A valid combination.</param>
    /// <param name="twin">The twin.</param>
    /// <param name="group">The name of the group.</param>
    /// <returns>The group's text.</returns>
    internal static string Write(Combination rows, Twin twin, string group)
    {
        var writer = new TwinWriter(rows, twin);
        writer.DeclareRows();
        writer.ComposeLender();
        writer.ComposeArguments();
        writer.DeclareLender();
        writer.DeclareCarry();
        writer.DeclareRun();
        return Template.Fill($"group {group}\n{Template.Indent(Template.Lines(writer.declarations))}\n", []); // No hole is left.
    }

    [GeneratedRegex(@"\((\w+)\{\$\(h\)\}\)|\{\$\(h\)\}")]
    private static partial Regex NamedSet();

    private static string Outlives(string shorter, string longer) => new Origins(shorter, longer).Clause;

    private void DeclareRows()
    {
        List<string> sets = [];
        this.holes["W"] = this.rows.Position.Name == "field" ? this.Carrier(DefinitionOrigins, concrete: false, sets) : string.Empty;
        this.holes["Wset"] = Template.Lines(sets);
        this.declarations.AddRange([this.rows.Source.Declarations, this.rows.Layer.Declarations, this.rows.Parts.Declarations, this.rows.Route.Declarations, Template.Fill(this.rows.Position.Declarations, this.holes)]);
    }

    // The lender's contract at the given Origins, over T or over T's argument. `carrier` gives other Origins to the Type that states the
    // relation; `omitsLent` leaves the lent borrow's Origin to each call or to the parameter's own name.
    private Signature Contract(Origins at, bool concrete, Origins? carrier = null, bool omitsLent = false)
    {
        var (source, layer, route) = (this.rows.Source, this.rows.Layer, this.rows.Route);
        var contract = new Signature { Result = route.Result is { } borrow ? at.Write(borrow) : null };
        contract.Generics.AddRange(new[] { source.Generic, layer.Generic }.OfType<string>());
        contract.Constraints.AddRange([source.Constraints, layer.Constraints]);
        switch (this.rows.Position.Name)
        {
            case "input" or "field":
                contract.Inputs.Add(new("w", this.Term(carrier ?? at, concrete, contract.Sets)));
                break;
            case "constraint":
                contract.Generics.Add("C0");
                contract.Constraints.Add($"C0 is Cn<{this.Term(at, concrete, contract.Sets)}>");
                contract.Inputs.Add(new("c0", "C0"));
                break;
            case "result" or "resultInner":
                // A local's Type omits the set of a converted function's result, which is inferred (15.4.4).
                var sets = carrier is not null && this.rows.Use.Name == "functionReference" ? null : contract.Sets;
                var type = this.InResult(this.Term(carrier ?? at, concrete, sets));
                contract.Result = contract.Result is null ? type : $"({contract.Result}, {type})";
                break;
        }

        var lent = at.Write(this.lendsT ? (concrete ? source.StoredConcrete : null) ?? source.Lent! : omitsLent ? "ref/i32" : this.rows.Lent.Type);
        contract.Inputs.Add(new("v", lent));
        if (this.rows.Lent.Is("omitted"))
        {
            contract.Inputs.Add(new("q9", at.Write(omitsLent ? "ref/i32" : "ref/i32 during $(e)")));
        }

        contract.Inputs.Add(new("p", at.Write(route.Target)));
        if (route.Helper is { } helper)
        {
            contract.Inputs.Add(helper with { Type = at.Write(helper.Type) });
        }

        if (this.lenderWitnesses || this.witnessesT)
        {
            var witnessed = this.lenderWitnesses ? lent : concrete ? source.Instance : source.Generic;
            contract.Inputs.Add(new("x5", at.Write($"Option<uniq/({witnessed}) during $(e)>")));
        }

        return contract;
    }

    private string InResult(string type) => this.rows.Position.Name == "resultInner" ? $"Option<{type}>" : type;

    // The Origins of a weakened Type. Validity admits no combination that asks for one where none exists.
    private Origins Weakened(bool isResult, Origins at)
    {
        var weakened = Weakening.Of(this.rows, isResult, at)!.Value;
        this.needsMeet |= weakened.Long == Origins.Meet;
        return weakened;
    }

    // The Type at the contract's term: the carrier, or the struct Fh {a, z} whose Field holds it.
    private string Term(Origins at, bool concrete, List<string>? sets)
        => this.rows.Position.Name == "field" ? this.WriteType("Option<Fh{$(h)}>", "origin $(h).a == $(b)\norigin $(h).z == $(e)", at, sets) : this.Carrier(at, concrete, sets);

    // The carrier Type W(b, e): Parts over Layer over Source.
    private string Carrier(Origins at, bool concrete, List<string>? sets)
        => this.WriteType(this.rows.Parts.Type.Replace("$(W)", this.Layered(concrete)), this.rows.Source.SetClauses, at, sets);

    private string Layered(bool concrete)
    {
        var (source, layer) = (this.rows.Source, this.rows.Layer);
        return source.Stored is null ? Of(source.Whole!, source.WholeConcrete) : Of(layer.Type, layer.TypeConcrete).Replace("$(V)", Of(source.Stored, source.StoredConcrete));

        string Of(string overT, string? overArgument) => concrete ? overArgument ?? overT : overT;
    }

    // Writes a Type at two Origins. One that names an Origin set gets a set of its own, with its clauses in `sets`; without `sets` it omits the set.
    private string WriteType(string type, string setClauses, Origins at, List<string>? sets)
    {
        if (sets is null)
        {
            type = NamedSet().Replace(type, "$1");
        }
        else if (type.Contains("{$(h)}"))
        {
            var set = $"h{++this.setCount}";
            sets.Add(at.Write(setClauses.Replace("$(h)", set)));
            type = type.Replace("$(h)", set);
        }

        return at.Write(type);
    }
}
