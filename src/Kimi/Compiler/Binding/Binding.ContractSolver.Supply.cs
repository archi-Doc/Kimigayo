// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Binding.ContractSolver's premise supply (the entry file states the contract; R7-C2c3 c3-3 c1, design-c33 r3 §1): a scope's premises
// as every walker reads them (Premises), the one path to a scope's facts and to the flags its readers gate on (HasTypeIdentity,
// HasAssociatedProjection), and the one step of a Contract premise's supply (SupplyStep). In c1 Premises reads the scope's environment
// as written and the step's items are added to it (AddContractPremises); c3-3's DeclaredSupply then answers through both.
public sealed partial class Binding
{
    // SupplyStep's items, a stack of ranges: each caller reads and drops its own.
    private readonly List<(BoundConstraint Fact, BindingSymbol Source, IsKoto? Origin)> supplyItems = new();

    // SPEC 8.3.2, 8.2.3: the premises `scope`'s own environment supplies, none for a scope without one.
    private SuppliedPremises Premises(BindingScope scope) => new(scope.Constraints);

    // SPEC 8.3.2: one step of a Contract premise `self is shape`'s supply, appended to supplyItems in ContractSupply's order as (fact,
    // Source, Origin): each clause instance (its Origin the clause), each ancestor's `self is A`, and each declaration's arithmetic
    // premises (ArithmeticPremises), Source the shape's Contract.
    private void SupplyStep(BoundContract shape, BoundType self, BindingScope scope)
    {
        foreach (var (ancestor, declaration, premise, clause) in new ContractSupply(this, shape, self, scope))
        {
            if (premise is not null)
            {
                this.supplyItems.Add((premise, shape.Symbol, clause));
                continue;
            }

            if (ancestor >= 0)
            {
                this.supplyItems.Add((this.InternConstraint(new(ConstraintKind.Contract, self, contract: declaration.Symbol)), shape.Symbol, null));
            }

            this.ArithmeticPremises(declaration, self, shape.Symbol);
        }
    }
}

/// <summary>A scope's premises (Binding.Premises): its facts, each once, and the flags its readers gate on.</summary>
/// <param name="environment">The scope's environment, null for none.</param>
internal readonly struct SuppliedPremises(ConstraintEnvironment? environment)
{
    /// <summary>Gets a value indicating whether the premises can hold an identity (SPEC 8.2.3; ConstraintEnvironment.HasTypeIdentity).</summary>
    internal bool HasTypeIdentity => environment is { HasTypeIdentity: true };

    /// <summary>Gets a value indicating whether a premise names an associated projection (ReadingCanDiffer's input).</summary>
    internal bool HasAssociatedProjection => environment is { HasAssociatedProjection: true };

    /// <summary>Gets the number of distinct premises.</summary>
    internal int Count => environment?.Facts.Count ?? 0;

    /// <summary>Gets an enumerator over the premises, each once.</summary>
    /// <returns>The enumerator.</returns>
    public Enumerator GetEnumerator() => new(environment);

    /// <summary>The premises' enumerator (no allocation).</summary>
    internal struct Enumerator
    {
        private readonly bool any;
        private HashSet<BoundConstraint>.Enumerator facts;

        /// <summary>Initializes a new instance of the <see cref="Enumerator"/> struct.</summary>
        /// <param name="environment">The scope's environment, null for none.</param>
        internal Enumerator(ConstraintEnvironment? environment)
        {
            this.any = environment is not null;
            this.facts = environment is null ? default : environment.Facts.GetEnumerator();
        }

        /// <summary>Gets the current premise.</summary>
        public BoundConstraint Current => this.facts.Current;

        /// <summary>Advances to the next premise.</summary>
        /// <returns>Whether there is one.</returns>
        public bool MoveNext() => this.any && this.facts.MoveNext();
    }
}
