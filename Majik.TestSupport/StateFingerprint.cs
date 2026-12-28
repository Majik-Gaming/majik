using System.Text;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.TestSupport;

/// <summary>
/// The game state a reversed action must restore (CR 734.1), as text: equal
/// before and after, and readable when it is not. Life and counters, floating
/// mana, every zone in order (hand and battlefield by card state then identity, CR 402.3),
/// what each permanent carries, the monarch and the initiative, the stack and
/// the waiting triggers. Phased permanents and pending untap work record which objects return and when
/// (CR 614.10, 702.26a,m,n).
/// </summary>
public static class StateFingerprint
{
    private static readonly ZoneType[] Zones =
    [
        ZoneType.Library, ZoneType.Hand, ZoneType.Battlefield, ZoneType.Graveyard,
        ZoneType.Exile, ZoneType.Stack, ZoneType.Command, ZoneType.Sideboard,
    ];

    public static string Of(IReadOnlyList<Player> players, Majik.Core.Stack.Stack? stack, int pendingTriggers,
        bool includeStackIdentity = false)
    {
        var text = new StringBuilder();
        foreach (var player in players)
        {
            text.Append(player.Name);
            if (player.Game?.Monarch == player) text.Append(" (monarch)");
            if (player.Game?.Initiative == player) text.Append(" (initiative)");
            text.Append(": life ").Append(player.LifeTotal)
                .Append(", poison ").Append(player.PoisonCounters)
                .Append(", energy ").Append(player.EnergyCounters)
                .Append(", pool [").Append(string.Join(",", player.ManaPool.Units.Select(u => u.ToString()).Order()))
                .AppendLine("]");
            foreach (var zone in Zones)
            {
                var cards = player.Zones.GetZone(zone).RetainedCardsView.Select(Describe).ToList();
                if (cards.Count == 0) continue;
                // #6042. A replay can assign new IDs. Compare the original and its tokens
                // separately, then their state. Only indistinguishable cards need the ID
                // tie-breaker. Undo still sees every ID beside the state it belongs to.
                if (zone is ZoneType.Hand or ZoneType.Battlefield)
                    cards.Sort(CardDescription.Compare);
                text.Append("  ").Append(zone).Append(": ").AppendLine(string.Join(", ", cards));
            }
        }
        if (players.Count > 0 && players[0].Game?.Services.Registries.UntapSteps is { } untap
            && (untap.StepSkips is { Count: > 0 } || untap.DepartedReturnSeats is { Count: > 0 }))
            AppendUntapSchedule(text, untap);
        if (stack is not null)
        {
            var entries = stack.GetAll();
            var ids = includeStackIdentity ? stack.GetEntryIds() : null;
            if (ids is not null && ids.Count != entries.Count)
                throw new InvalidOperationException("Stack objects and entry IDs must correspond one-to-one.");
            var descriptions = ids is not null
                ? entries.Select((entry, i) => $"{entry.GetType().Name}#{ids[i]:N} ({entry.Controller.Name})")
                : entries.Select(entry => entry.GetType().Name);
            text.Append("stack: ").AppendLine(string.Join(", ", descriptions));
        }
        return text.Append("waiting triggers: ").Append(pendingTriggers).ToString();
    }

    private static void AppendUntapSchedule(StringBuilder text, UntapStepRestrictions.Store untap)
    {
        lock (untap.Gate)
        {
            if (untap.StepSkips is { } skips)
                foreach (var (seat, remaining) in skips.OrderBy(pair => pair.Key))
                    text.Append("skipped untap steps for ").Append(seat.ToString("N")).Append(": ").Append(remaining).AppendLine();
            if (untap.DepartedReturnSeats is { } due)
                foreach (var seat in due.Order())
                    text.Append("phasing due from departed seat ").AppendLine(seat.ToString("N"));
        }
    }

    private readonly record struct CardDescription(string Name, bool Token, string State, string Id)
    {
        public override string ToString() => $"{Name}#{Id}{State}";

        internal static int Compare(CardDescription left, CardDescription right)
        {
            var order = string.CompareOrdinal(left.Name, right.Name);
            if (order == 0) order = left.Token.CompareTo(right.Token);
            if (order == 0) order = string.CompareOrdinal(left.State, right.State);
            return order == 0 ? string.CompareOrdinal(left.Id, right.Id) : order;
        }
    }

    private static CardDescription Describe(ICard card)
    {
        var id = card.InstanceId.ToString("N")[..6];
        if (card is not Permanent permanent || card.Zone != ZoneType.Battlefield)
            return new(card.Name, false, "", id);
        var text = new StringBuilder();
        if (permanent.IsTapped) text.Append(" tapped");
        if (permanent.MarkedDamage != 0) text.Append(" damage ").Append(permanent.MarkedDamage);
        foreach (var (type, count) in permanent.Counters.All.Where(c => c.Value != 0).OrderBy(c => c.Key.ToString()))
            text.Append(' ').Append(count).Append(' ').Append(type);
        if (permanent.AttachedTo is { } host) text.Append(" on ").Append(host.Name);
        if (permanent.Controller is { } controller) text.Append(" (").Append(controller.Name).Append(')');
        var goaders = Majik.Core.Game.Game.GoadersOf(permanent);
        if (goaders != 0) text.Append(" goad ").Append(goaders);
        if (permanent.Phasing is { } phasing)
        {
            var seat = permanent.Owner?.Game?.Players.FirstOrDefault(p => p.Id == phasing.ReturnControllerId);
            text.Append(" phased out for ").Append(seat?.Name).Append('#').Append(phasing.ReturnControllerId.ToString("N"));
            if (phasing.IndirectRoot is { } root)
                text.Append(" with #").Append(root.CardId.ToString("N")).Append('/').Append(root.Incarnation);
        }
        return new(card.Name, permanent.IsToken, text.ToString(), id);
    }
}
