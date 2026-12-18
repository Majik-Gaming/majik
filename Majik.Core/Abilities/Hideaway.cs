using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;

namespace Majik.Core.Abilities;

/// <summary>
/// CR 702.75a. "Hideaway N" is "When this permanent enters, look at the top N cards of your library. Exile one of
/// them face down and put the rest on the bottom of your library in a random order. The exiled card gains 'Any
/// player who has controlled the permanent that exiled this card may look at this card in the exile zone.'"
/// Each instance is its own trigger (CR 702.75a, 603.3b) and exiles its own card.
/// <para>The card is linked to the object that exiled it (<see cref="ExileLinks"/>, CR 607.2a), so a permanent that
/// has left and returned is a new object that reads nothing of the old one's (CR 400.7), and a copy of it reads
/// only its own (CR 707.7). Who may look is the one rule for a face-down exiled card (<see cref="Card.FaceDownExileLookers"/>);
/// the link only adds each new controller of the permanent to it as control changes.</para>
/// </summary>
internal static class Hideaway
{
    internal const string Keyword = "Hideaway";

    internal static TriggeredAbility Build(Permanent bearer, Player controller, int value) =>
        Build(bearer, controller, value, restored: null);

    internal static TriggeredAbility Build(Permanent bearer, Player controller, int value, TriggerIdentity? restored) =>
        new(restored, bearer, controller, Triggers.OnEnterBattlefieldSelf(bearer),
            effects: [new Effect($"{bearer.Name}: Hideaway {value}", context => ResolveAsync(context, value))],
            activeZones: [ZoneType.Battlefield])
        {
            KeywordName = Keyword,
            KeywordValue = value,
            Program = TriggerProgram.OfKeyword(Keyword, value),
        };

    private static async ValueTask ResolveAsync(ResolutionContext context, int value)
    {
        var controller = context.Controller;
        if (controller is null) return;
        // CR 702.75a, 121.2 — the top N cards, or all of the library when it has fewer.
        var top = controller.Zones.Library.GetCards().Take(value).ToList();
        if (top.Count == 0) return;

        // Looked at, not revealed: only the controller sees the cards while the choice is made (CR 701.20a).
        using var looking = HiddenZoneReveals.Show(top, ZoneType.Library, [controller]);
        var chosen = await RevealAndChoose.ChooseAmongRevealedAsync(
            context, controller, top, top, optional: false, $"Exile one of the top {top.Count} cards face down (hideaway)")
            .ConfigureAwait(false);
        if (chosen is null || !top.Contains(chosen)) chosen = top[0];

        var rest = top.Where(card => !ReferenceEquals(card, chosen)).ToList();
        var zones = ZoneServiceRegistry.Get(controller);
        if (zones is not null)
            zones.ExileFaceDown(chosen, ZoneType.Library, Lookers(context, controller), controller);

        // CR 702.75a, 607.2a — linked to the permanent that exiled it, if it is in exile face down: a replacement
        // that sent it elsewhere left it face up there, and the link is for the exiled card.
        if (context.Source is { } source && chosen is Card { IsExiledFaceDown: true } hidden)
            context.RecordHiddenWith(source, hidden);

        // CR 702.75a — the others, on the bottom in a random order from the game's seeded source.
        LibraryBottom.PutInRandomOrder(controller, rest);
    }

    /// <summary>CR 702.75a — every player who has controlled the permanent, up to now or up to when it left the
    /// battlefield (CR 608.2h): those who lost control of it before this resolves are among them. Later controllers
    /// join through the link (<see cref="ExileLinks.ControlChanged"/>).</summary>
    private static IReadOnlyList<Player> Lookers(ResolutionContext context, Player controller)
    {
        var lookers = new List<Player> { controller };
        if (context.Source is not { } source) return lookers;
        var view = context.SourceView(source);
        lookers.AddRange(view.Status.PastControllers ?? []);
        var last = view is ObjectSnapshot gone ? gone.Controller
            : context.SourceIsStillThatPermanent(source) ? source.Controller : null;
        if (last is not null) lookers.Add(last);
        return [.. lookers.Distinct()];
    }
}
