// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Diagnostics;

namespace Kimi.Compiler.Parsing;

public abstract partial class Koto
{
    // Owns both moves of a node's diagnostic owner: relocation (a cross-module attachment gives the subtree contexts of the destination
    // module) and root provenance replacement (the moved root takes the destination context, possibly another diagnostic target in the
    // same module). Each move carries its nodes' record keys through RecordKeys only: collect, copy the transfers, then carry.
    // Attachment establishes the current module before a consumer can read semantic state. Source documents stay immutable.
    // The ordinary path walks no tree and allocates nothing; all operation-local maps below are discarded after a cross-module move.
    private void ChangeModule(CodeContext destination)
    {
        if (!ReferenceEquals(this.codeContext.Kotonoha, destination.Kotonoha))
        {
            new Relocation(destination).Run(this);
        }
    }

    // Root provenance replacement: only the root's own keys move; relocation already moved a cross-module subtree's.
    private void ReplaceProvenance(CodeContext destination)
    {
        var keys = new RecordKeys(destination, null);
        keys.Walk(this);
        if (keys.Transfers is { } transfers)
        {
            foreach (var transfer in transfers.Values)
            {
                transfer.Copy();
            }
        }

        var carry = new RecordKeys(keys.Transfers, destination);
        carry.Walk(this);
    }

    private sealed class Relocation(CodeContext destination) : KotoVisitor
    {
        private readonly HashSet<Koto> moved = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<CodeContext, CodeContext?> contexts = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<DiagnosticOwner, DiagnosticOwner.SyntaxTransfer> transfers = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<Kotonoha> modules = new(ReferenceEqualityComparer.Instance);

        public override void Visit(Koto node)
        {
            var context = node.codeContext;
            if (ReferenceEquals(context.Kotonoha, destination.Kotonoha) || !this.moved.Add(node))
            {
                return;
            }

            this.contexts.TryAdd(context, null);
            this.modules.Add(context.Kotonoha);
            var keys = new RecordKeys(destination, this.transfers);
            keys.Walk(node);
            if (node is CharLiteralKoto literal)
            {
                // Temporary per-key clause: it is removed when CharLiteralKoto.Cause becomes its row (G1511 c1d).
                literal.Cause = keys.Key(literal.Cause);
            }

            node.VisitChildren(this);
        }

        // A moved node takes its directives' source along: excluded syntax keeps its recoveries and causes in its module (SPEC 19.4).
        public override void VisitSource(IReadOnlyList<Koto> source)
            => this.VisitMany(source);

        internal void Run(Koto root)
        {
            this.Visit(root);
            foreach (var transfer in this.transfers.Values)
            {
                transfer.Copy();
            }

            foreach (var context in this.contexts.Keys)
            {
                this.contexts[context] = context.ForModule(destination);
            }

            this.MoveNodes();
            this.CopyDocumentation();
        }

        private void MoveNodes()
        {
            foreach (var node in this.moved)
            {
                var target = this.contexts[node.codeContext]!;
                var keys = new RecordKeys(this.transfers, target);
                keys.Walk(node);
                if (node is CharLiteralKoto literal)
                {
                    // Temporary per-key clause: it is removed when CharLiteralKoto.Cause becomes its row (G1511 c1d).
                    literal.Cause = keys.Key(literal.Cause);
                }

                node.codeContext = target;
                // Plan rows can own opaque synthetic syntax; a foreign row is rebuilt, never copied or selectively repaired.
                node.SyntaxOwner = null;
                node.SyntaxId = 0;
            }
        }

        private void CopyDocumentation()
        {
            var copies = new Dictionary<DocumentationSource, DocumentationSource>(ReferenceEqualityComparer.Instance);
            Func<Koto, bool> contains = this.moved.Contains;
            foreach (var module in this.modules)
            {
                foreach (var source in module.DocumentationSources)
                {
                    if (source.CopyDeclarations(destination.Kotonoha, contains) is { } copy)
                    {
                        copies.Add(source, copy);
                    }
                }
            }

            destination.Kotonoha.ReplaceDocumentation(copies.Values, contains);
            foreach (var (source, target) in this.contexts)
            {
                if (source.Documentation is { } documentation && copies.TryGetValue(documentation, out var copy))
                {
                    target!.Documentation = copy;
                }
            }
        }
    }
}
