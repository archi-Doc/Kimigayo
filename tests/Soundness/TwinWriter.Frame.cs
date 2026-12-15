// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Soundness;

// The functions around the use: carry itself with its Caller, and `run`, which holds the long storage and lets the short one die or live.
internal sealed partial class TwinWriter
{
    // Both storages alive at the call; {+outer} is the long one's, where the same function holds it.
    private const string Alive = "let short: i32 = 7\n{+locals}\n{+outer}\n{get}{call}";

    // Writes over a dead frame's stack, so that a leaked borrow reads something else also without poison.
    private const string Clobber = "func clobber(a: i32) -> i32\n    var b: i32 = a * 3\n    var c: i32 = b + 1000\n    return b + c";

    // The call of carry, with the holes {lent}, {long} and {meet}.
    private string carryCall = string.Empty;

    private string Return => this.carry.Result is null ? string.Empty : "return ";

    private void DeclareCarry()
    {
        var (source, position, use, caller) = (this.rows.Source, this.rows.Position, this.rows.Use, this.rows.Caller);
        var carry = this.carry;
        carry.Result = this.rows.Route.Result is { } result ? CarryOrigins.Write(result) : null;
        if (this.isAbstract)
        {
            carry.Generics.Add(source.CallerGeneric ?? source.Generic!);
            carry.Constraints.Add(source.CallerConstraints ?? source.Constraints);
            this.AddInputs(source.CallerInput, source.CallerArgument);
            if (this.isRelated)
            {
                carry.Inputs.Add(new("w8", $"Option<ref/({this.AbstractLent}) during e>", ".None"));
            }
        }
        else if (this.isRelated)
        {
            carry.Relations.Add(this.HeaderOrigins.Clause);
        }

        this.AddInputs(position.CallerInput, position.CallerArgument);
        this.AddInputs(use.CallerInput, use.CallerArgument);
        carry.Constraints.Add(Template.Fill(use.CallerConstraints, this.holes));
        carry.Sets.Add(Template.Fill(use.CallerSets, this.holes));
        if (this.needsMeet)
        {
            // No clause of an abstract carry can name b.
            carry.Inputs.Add(new("q0", $"ref/i32 during {Origins.Meet}", "{meet}"));
            carry.Relations.InsertRange(0, [.. this.isAbstract ? [] : new[] { Outlives(CarryOrigins.Short, Origins.Meet) }, Outlives(CarryOrigins.Long, Origins.Meet)]);
        }

        carry.Generics.AddRange(new[] { use.CallerGeneric, caller.Generic }.OfType<string>());
        if (caller.Input is { } first)
        {
            carry.Inputs.Insert(0, Input.Parse(first, caller.Argument));
        }

        this.statements.Add(Template.Fill(position.Name == "container" ? use.Before.Replace("pick", "M.pick") : use.Before, this.holes));
        this.statements.Add(this.CallLender());
        this.DeclareCaller(Template.Lines(this.statements));
    }

    private string CallLender()
    {
        var use = this.rows.Use;
        var call = Template.Fill(this.rows.Position.Call ?? use.Call, this.holes);
        call += use.Name is "getter" or "defaultArgument" or "parameterValue" ? string.Empty : this.FirstOfResult(); // These texts read the part themselves.
        var hasValue = use.Name switch
        {
            "drop" or "initStore" => true,
            "parameterValue" or "selfSolved" => false,
            _ => this.lender.Result is not null,
        };
        return this.carry.Result is null && hasValue ? $"let r9 = {call}" : this.Return + call;
    }

    private void DeclareCaller(string body)
    {
        var carry = this.carry;
        this.carryCall = $"carry({carry.Arguments(static x => x.Argument)})";
        switch (this.rows.Caller.Name)
        {
            case "closure":
                var captures = string.Join(", ", carry.Inputs.OrderBy(static x => x.Default is not null).Select(static x => x.IsCopy ? x.Name : x.Name + "@move"));
                body = Template.Lines($"var z9 = func [{captures}] () -> {carry.ResultType}", Template.Indent(body), this.Return + "z9@move()");
                break;
            case "nested":
                // Its header repeats carry's, where a name of carry's is visible: its Origin sets take other names.
                var inner = new Signature { Result = carry.Result };
                inner.Inputs.AddRange(carry.Inputs.Select(static x => x with { Type = Renamed(x.Type) }));
                inner.Sets.AddRange(carry.Sets.Select(Renamed));
                body = Template.Lines(inner.Function("inner", body), $"{this.Return}inner({carry.Arguments(static x => x.IsCopy || x.Name == "p" ? x.Name : x.Name + "@move")})");
                break;
            case "method":
                this.carryCall = "Car.init()." + this.carryCall;
                carry.Inputs.Insert(0, new("self", "ref/Self"));
                this.declarations.Add("struct Car\n    public init() => ()\n" + Template.Indent("public " + carry.Function("carry", body)));
                return;
        }

        this.declarations.Add(carry.Function("carry", body));

        static string Renamed(string text) => text.Replace("{h", "{hn").Replace("origin h", "origin hn");
    }

    private void DeclareRun()
    {
        var (position, route, death) = (this.rows.Position, this.rows.Route, this.rows.Death);
        var isFixed = this.rows.Lent.Is("fixed");
        var lent = this.isAbstract ? this.rows.Source.CallerLocal : string.Empty;
        var locals = Template.Lines(isFixed ? "var sr: ref/i32 = {short}" : string.Empty, lent);
        if (this.rows.Use.Is("step"))
        {
            this.DeclareStep(Template.Lines(lent.Replace("{short}", this.ShortBorrow), isFixed && this.needsMeet ? "let q7 = o@follow" : string.Empty), isFixed ? "q7" : "o");
        }

        var storage = this.dies ? death.Short : "short@ref";
        var outer = Template.Lines(route.Locals, position.Locals);
        var value = route.Result is null ? string.Empty : "let d = ";
        string main;
        if (!this.dies)
        {
            main = Call(Alive, route.Long, value, outer);
        }
        else if (death.Text is { } text)
        {
            main = Template.Lines(outer, value.Length == 0 ? string.Empty : $"var d = {route.Initial}", Call(text, route.Long, value.Replace("let ", string.Empty)));
        }
        else
        {
            var holder = new Signature { Result = this.carry.Result };
            holder.Inputs.Add(new("p", CarryOrigins.Write(route.Target), route.Long));
            if (position.CallerInput is { } input)
            {
                holder.Inputs.Add(Input.Parse(input, position.CallerArgument) with { Name = position.CallerArgument });
            }

            this.declarations.Add(holder.Function("outer", Call(Alive, "p", this.Return)));
            main = Template.Lines(outer, $"{value}outer({holder.Arguments(static x => x.Argument)})");
        }

        this.declarations.Add(Clobber);
        this.declarations.Add("public func run() -> i32\n" + Template.Indent(Template.Lines(main, "let c1: i32 = clobber(11)", "return " + route.Read)));

        string Call(string text, string longBorrow, string get, string outerLocals = "")
            => Template.Fill(text, new()
            {
                ["locals"] = locals.Replace("{short}", storage),
                ["outer"] = outerLocals,
                ["get"] = get,
                ["call"] = this.carryCall.Replace("{lent}", isFixed ? "sr@uniq" : storage).Replace("{long}", longBorrow).Replace("{meet}", isFixed ? "sr" : storage),
            });
    }

    // A function between carry and the frame, for a use whose argument needs the relation itself (a conversion, a conformance): it is made here, at
    // Origins of which the twin states the relation or not, and not in the frame, which would be rejected for its own storage.
    private void DeclareStep(string locals, string meet)
    {
        var step = new Signature { Result = this.carry.Result };
        step.Inputs.Add(new("o", CarryOrigins.Write(this.rows.Lent.Type), "{lent}"));
        step.Inputs.Add(new("p", CarryOrigins.Write(this.rows.Route.Target), "{long}"));
        if (this.isRelated)
        {
            step.Relations.Add(CarryOrigins.Clause);
        }

        this.declarations.Add(step.Function("step", Template.Lines(locals, this.Return + this.carryCall.Replace("{lent}", "o").Replace("{long}", "p").Replace("{meet}", meet))));
        this.carryCall = $"step({step.Arguments(static x => x.Argument)})";
    }
}
