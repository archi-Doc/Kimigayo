// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;
using Kimi.Csp;

namespace Kimi.Lsp;

internal sealed partial class LspSession
{
    private readonly List<Workspace.UnitState> hoverParticipants = [];
    private bool hoverMarkdown;

    // Refresh eligibility only on applied state changes. Requests do no membership scans, validity scans or compiler work.
    internal void RefreshHover()
    {
        try
        {
            var pending = this.workspace.Pending;
            foreach (var document in this.documents.Values)
            {
                var open = document.Open;
                if (open.Role != DocumentRole.Source || open.Desynchronized)
                {
                    document.Hover = null;
                    continue;
                }

                var members = this.hoverParticipants;
                if (this.workspace.TryGetHoverUnits(open, members))
                {
                    var previous = document.Hover;
                    var sameMembers = previous is not null && previous.Participants.Length == members.Count;
                    if (sameMembers)
                    {
                        for (var i = 0; i < members.Count; i++)
                        {
                            sameMembers &= members[i].Key == previous!.Participants[i].Key;
                        }
                    }

                    if (!sameMembers)
                    {
                        document.Hover = null;
                    }

                    var ready = members.Count != 0;
                    foreach (var unit in members)
                    {
                        ready &= unit.Result is { Valid: true, Output.Outcome: CheckOutcome.Completed, Output.Hover: { } data } &&
                            data.Documents.ContainsKey(open.Identity);
                    }

                    if (ready)
                    {
                        var sameResults = sameMembers;
                        for (var i = 0; sameResults && i < members.Count; i++)
                        {
                            sameResults = previous!.Participants[i].Generation == members[i].Result!.Id;
                        }

                        if (sameResults)
                        {
                            previous!.Revalidated();
                        }
                        else
                        {
                            var adopted = new HoverParticipant[members.Count];
                            for (var i = 0; i < members.Count; i++)
                            {
                                var unit = members[i];
                                adopted[i] = new(unit.Key, unit.Result!.Id, unit.Result.Output.Hover!.Documents[open.Identity]);
                            }

                            document.Hover = new(adopted, this.hoverMarkdown, this.UriOf);
                        }

                        continue;
                    }
                }

                if (!pending)
                {
                    document.Hover = null;
                }
                else if (document.Hover is { } retained)
                {
                    retained.Current = false;
                }
            }
        }
        catch (Exception ex) when (HoverLimits.OptionalHoverFailure(ex))
        {
            this.DiscardHover();
            this.Log(2, "Hover adoption failed: " + ex.Message);
        }
        finally
        {
            this.hoverParticipants.Clear(); // The scratch list must never retain retired results or closed-file indexes.
        }
    }

    private void DiscardHover()
    {
        foreach (var document in this.documents.Values)
        {
            document.Hover = null;
        }
    }
}
