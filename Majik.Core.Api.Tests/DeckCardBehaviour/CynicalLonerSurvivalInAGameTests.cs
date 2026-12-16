using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// Cynical Loner's Survival line, in real games with the card built as a deck builds it: "At the beginning of your second
/// main phase, if this creature is tapped, you may search your library for a card, put it into your graveyard, then
/// shuffle." The trigger is a turn-based trigger (CR 603.2) with an intervening "if" (CR 603.4), its "you may" is its
/// controller's choice as it resolves (CR 603.5, 608.2d), and the search puts the card into the graveyard (CR 701.23a).
/// The line is claimed here, so the card is proved line by line: the restriction by the blocking-pair family, this line
/// by these games.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class CynicalLonerSurvivalInAGameTests
{
    private const string Loner = "Cynical Loner";
    private static readonly string[] Library = ["Memnite", "Lightning Bolt", "Mountain", "Mind Stone", "Grizzly Bears", "Island"];

    private sealed record Played(LiveTable Table, Permanent Card, int Resolutions, int PromptsWhileResolving, int LibraryBefore);

    private static async Task<Played> Play(bool attacks, bool accepts, bool untapBeforeItResolves = false)
    {
        var t = LiveTable.Create(
            new Seat(Battlefield: [Loner], Library: Library),
            new Seat(Library: ["Grizzly Bears", "Island", "Island"]));
        var loner = (Permanent)t.In(t.Alice, ZoneType.Battlefield, Loner);
        t.YesNoAnswer = accepts;
        t.PreferTargets.Add(t.Alice.Zones.Library.GetCards().First(c => c.Name == "Lightning Bolt").InstanceId);
        if (attacks) t.Attack.Add(loner.InstanceId);

        var resolutions = 0;
        var prompts = 0;
        bool Mine(object? o) => o is ITriggeredAbility { Source: ICard src } && src.Name == Loner;
        t.Facade.EventBus.Subscribe<StackObjectResolvedEvent>(e => { if (Mine(e.StackObject)) resolutions++; });
        t.Observe = p =>
        {
            if (p.PlayerId == t.Alice.Id && Mine(t.Facade.LiveStack.CurrentlyResolving)) prompts++;
            // CR 603.4: with the trigger on the stack and the creature untapped in response, it does nothing.
            if (untapBeforeItResolves && Mine(t.Facade.LiveStack.Top) && loner.IsTapped) loner.Untap();
        };
        var before = t.Alice.Zones.Library.GetCards().Count();
        await t.RunAsync(t.InMain(), maxTurns: 1);
        t.Problems.Should().BeEmpty();
        return new Played(t, loner, resolutions, prompts, before);
    }

    private static int In(Played p, ZoneType zone, string name) =>
        p.Table.Alice.Zones.GetZone(zone).GetCards().Count(c => c.Name == name);

    // CR 603.4, 603.5, 701.23a: it attacked, so it is tapped in the second main phase; the controller says yes and the card goes to the graveyard.
    [Fact]
    [Validates(Loner, 2)]
    public async Task ATappedCreatureTriggersAndTheControllerMayPutTheCardIntoTheGraveyard()
    {
        var p = await Play(attacks: true, accepts: true);
        p.Resolutions.Should().Be(1, "the trigger resolved once, in the second main phase");
        p.PromptsWhileResolving.Should().BeGreaterThan(0, "the controller was asked (CR 603.5): yes, then which card");
        string.Join(",", p.Table.Alice.Zones.Graveyard.GetCards().Select(c => c.Name)).Should().Be("Lightning Bolt", "the card the controller named went to the graveyard");
        In(p, ZoneType.Library, "Lightning Bolt").Should().Be(0);
        p.Table.Alice.Zones.Library.GetCards().Count().Should().Be(p.LibraryBefore - 1, "exactly one card left the library for the graveyard");
    }

    // CR 603.5: "you may" is declined; no search is done, so nothing leaves the library.
    [Fact]
    [Validates(Loner, 2)]
    public async Task DecliningTheMayMovesNoCard()
    {
        var p = await Play(attacks: true, accepts: false);
        p.Resolutions.Should().Be(1);
        p.Table.Alice.Zones.Graveyard.GetCards().Should().BeEmpty();
        In(p, ZoneType.Library, "Lightning Bolt").Should().Be(1);
    }

    // CR 603.4: an untapped creature never has the trigger put on the stack.
    [Fact]
    [Validates(Loner, 2)]
    public async Task AnUntappedCreatureDoesNotTrigger()
    {
        var p = await Play(attacks: false, accepts: true);
        p.Card.IsTapped.Should().BeFalse();
        p.Resolutions.Should().Be(0);
        p.PromptsWhileResolving.Should().Be(0);
        p.Table.Alice.Zones.Graveyard.GetCards().Should().BeEmpty();
    }

    // CR 603.4: the "if" is checked again as the trigger resolves, so a creature untapped in response does nothing.
    [Fact]
    [Validates(Loner, 2)]
    public async Task ACreatureUntappedInResponseDoesNothing()
    {
        var p = await Play(attacks: true, accepts: true, untapBeforeItResolves: true);
        p.Card.IsTapped.Should().BeFalse("the test untapped it with the trigger on the stack");
        p.PromptsWhileResolving.Should().Be(0, "nothing is asked of a trigger whose condition is no longer true");
        p.Table.Alice.Zones.Graveyard.GetCards().Should().BeEmpty();
        In(p, ZoneType.Library, "Lightning Bolt").Should().Be(1);
    }
}
