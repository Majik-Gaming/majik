using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Events;

namespace Majik.Core.Game;

/// <summary>CR 502.1, 603.10b, 702.26. Commit a phasing event on one pre-event battlefield.</summary>
internal static class PhaseGroups
{
    private readonly record struct Outgoing(Permanent Card, PhasedStatus Status, IReadOnlyList<TrackedObject>? Group = null);

    // Both directions can form one untap-step event. The caller chooses which direct roots are due.
    internal static void Apply(IReadOnlyList<Permanent> phaseOut, IReadOnlyList<Permanent> phaseIn)
    {
        if (phaseOut.Count == 0 && phaseIn.Count == 0) return;
        var outgoing = CollectOutgoing(phaseOut);
        List<Permanent>? incoming = null;
        HashSet<Permanent>? returning = null;
        for (var i = 0; i < phaseIn.Count; i++)
        {
            var root = phaseIn[i];
            if (root.Phasing is not { IndirectRoot: null }
                || !(returning ??= new(ReferenceEqualityComparer.Instance)).Add(root)) continue;

            (incoming ??= []).Add(root);
            // CR 702.26g. Each comes back along with what it is attached to, which stands before it in the
            // group. One whose host has left the game doesn't come back.
            foreach (var link in root.PhasedCompanions)
                if (link.Current is Permanent child && child.Phasing?.IndirectRoot == root.Ref
                    && child.RetainedAttachedTo is { } host && returning.Contains(host) && returning.Add(child))
                    incoming.Add(child);
        }
        Commit(outgoing, incoming);
    }

    private static List<Outgoing>? CollectOutgoing(IReadOnlyList<Permanent> selected)
    {
        HashSet<Permanent>? unassigned = null;
        List<Permanent>? closure = null;
        for (var i = 0; i < selected.Count; i++)
        {
            var card = selected[i];
            if (card.IsPresentOnBattlefield && (unassigned ??= new(ReferenceEqualityComparer.Instance)).Add(card))
                (closure ??= []).Add(card);
        }
        if (closure is null) return null;

        // Capture adjacency once. An explicitly selected attachment may appear before its host.
        var children = new Dictionary<Permanent, List<Permanent>>(ReferenceEqualityComparer.Instance);
        var attached = new HashSet<Permanent>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < closure.Count; i++)
        {
            var host = closure[i];
            if (host.ExistingPermanentState is not { AttachmentList.Count: > 0 } state) continue;
            foreach (var link in state.AttachmentList)
            {
                if (link.Current is not Permanent { IsPresentOnBattlefield: true } child || !PhasesWithHost(child)) continue;
                if (!children.TryGetValue(host, out var links)) children.Add(host, links = []);
                links.Add(child);
                attached.Add(child);
                if (unassigned!.Add(child)) closure.Add(child);
            }
        }

        var changes = new List<Outgoing>(closure.Count);
        foreach (var root in closure)
        {
            if (attached.Contains(root)) continue;
            var start = changes.Count;
            var seat = root.Controller!.Id;
            changes.Add(new(root, new(seat)));
            unassigned!.Remove(root);
            for (var i = start; i < changes.Count; i++)
            {
                if (!children.TryGetValue(changes[i].Card, out var links)) continue;
                foreach (var child in links)
                    if (unassigned.Remove(child)) changes.Add(new(child, new(seat, root.Ref)));
            }

            if (changes.Count == start + 1) continue;
            var companions = new TrackedObject[changes.Count - start - 1];
            for (var i = 0; i < companions.Length; i++)
                companions[i] = TrackedObject.Of(changes[start + 1 + i].Card)!;
            changes[start] = changes[start] with { Group = companions };
        }

        // A cycle of attachments has no direct root under CR 702.26h. Its members all phase
        // out indirectly and none can be selected as a direct return.
        foreach (var card in closure)
            if (unassigned!.Contains(card))
                changes.Add(new(card, new(card.Controller!.Id, card.RetainedAttachedTo!.Ref)));
        return changes;
    }

    private static bool PhasesWithHost(Permanent card) =>
        CurrentCharacteristics.HasSubtype(card, CardSubtype.Aura)
        || CurrentCharacteristics.HasSubtype(card, CardSubtype.Equipment)
        || CurrentCharacteristics.HasSubtype(card, CardSubtype.Fortification);

    // Existing tests can arrange a chosen status without running attachment closure.
    internal static void SetFixtureStatus(Permanent card, PhasedStatus? status)
    {
        if (card.Phasing == status) return;
        if (card.IsPhasedOut && status is { } replacement)
        {
            card.CommitPhasedStatus(replacement, card.PhaseOutSnapshot, card.PhasedCompanions);
            return;
        }
        if (status is { } outward) Commit([new(card, outward)], null);
        else Commit(null, [card]);
    }

    private static void Commit(List<Outgoing>? outgoing, List<Permanent>? incoming)
    {
        if (outgoing is null && incoming is null) return;
        var first = outgoing is not null ? outgoing[0].Card : incoming![0];
        var services = (first.Controller ?? first.Owner)?.Game?.Services;
        PermanentPhasedOutEvent? departure = null;
        ObjectSnapshot[]? snapshots = null;
        if (outgoing is not null)
        {
            snapshots = new ObjectSnapshot[outgoing.Count];
            for (var i = 0; i < outgoing.Count; i++) snapshots[i] = outgoing[i].Card.CapturePhaseOut();
            departure = new PermanentPhasedOutEvent(outgoing.Select(change => change.Card).ToArray());
            services?.Triggers.MatchPhaseOut(departure);
        }

        // CR 506.4, 608.2h. Keep the attack record while away and clear every returning
        // combatant before making any of them visible.
        if (incoming is not null)
            foreach (var card in incoming) CombatStatus.RemoveFromCombat(card);

        if (outgoing is not null)
            for (var i = 0; i < outgoing.Count; i++)
            {
                var change = outgoing[i];
                change.Card.CommitPhasedStatus(change.Status, snapshots![i], change.Group);
            }

        if (incoming is not null)
            foreach (var card in incoming) card.CommitPhasedStatus(null, null, null);

        var arrival = incoming is not null && services is not null
            ? new PermanentPhasedInEvent(incoming.AsReadOnly()) : null;
        var effects = services?.Effects ?? first.ActiveEffects;
        using (effects?.ChangeTogether())
        {
            if (outgoing is not null)
                foreach (var change in outgoing)
                    services?.Triggers.CreatureEntrySuppressorPhased(change.Card, present: false);

            if (incoming is not null)
                foreach (var card in incoming)
                {
                    // CR 702.26i. Asked once every member is back, so a host that returns in
                    // the same event counts as there.
                    card.ForgetAbsentAttachmentHost();
                    services?.Triggers.CreatureEntrySuppressorPhased(card, present: true);
                }

            effects?.BumpGeneration();
        }

        if (departure is not null) services?.EventBus.Publish(departure);
        if (arrival is not null) services?.EventBus.Publish(arrival);
    }
}
