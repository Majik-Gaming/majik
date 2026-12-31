using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Invariants;

/// <summary>
/// CR 400.1 — the card-conservation invariant counts an object that stands for
/// a card as that card: a back face of a double-faced card (CR 712.6a) and a
/// face-down permanent over a card that is not a creature card (CR 701.40a).
/// Each game is played; a finding here is the checker's fault.
/// </summary>
public class CardZoneInvariantTests
{
    private static Dictionary<Guid, (string Name, Player Owner)> Cards(TestGame game) =>
        new[] { game.Alice, game.Bob }
            .SelectMany(p => InvariantContext.Zones.SelectMany(z => p.Zones.GetZone(z).GetCards(), (_, c) => (p, c)))
            .ToDictionary(x => x.c.InstanceId, x => (x.c.Name, x.p));

    private static IEnumerable<Finding> Check(TestGame game, Dictionary<Guid, (string Name, Player Owner)> start) =>
        new CardZoneInvariant().Check(new InvariantContext
        {
            Services = game.Services,
            Players = [game.Alice, game.Bob],
            StartingCards = start,
            Stack = game.Services.Stack,
            Step = StepStateType.PreCombatMain,
            Turn = 1,
        });

    [Fact]
    public async Task AModalDoubleFacedCardPlayedAsItsLand_IsTheCardItStandsFor()
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Sea Gate Restoration", ZoneType.Hand);
        var start = Cards(game);
        game.Script(game.Alice).QueueYesNo(false); // do not pay 3 life

        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], MdfcBackFace: true))).Should().BeTrue();

        game.Alice.Zones.Battlefield.GetCards().Single().Name.Should().Be("Sea Gate, Reborn");
        Check(game, start).Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DemilichsCardCopyExistsOnlyWhileOfferedOrOnTheStack(bool cast)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]));
        var caster = game.Alice;
        var attacker = (Permanent)game.Place(caster, "Demilich");
        var original = game.Place(caster, "Lightning Bolt", ZoneType.Graveyard);
        game.Place(caster, "Mountain");
        var start = Cards(game);
        var script = game.Script(caster);
        script.QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        script.QueueTargets([original]);
        if (cast) script.QueueTargets([game.Bob]);
        Card? copy = null;
        IReadOnlyList<Finding>? whileOffered = null;
        IReadOnlyList<Finding>? whileCast = null;
        script.QueueYesNo(cast);
        game.Services.Decisions.Decided += entry =>
        {
            if (!entry.Decision.Context.Prompt.StartsWith("Cast the copy", StringComparison.Ordinal)) return;
            copy = caster.Zones.Exile.CardsView.OfType<Card>().Single(card => card.IsCardCopy);
            whileOffered = Check(game, start).ToArray();
        };
        game.Services.EventBus.Subscribe<Majik.Core.Domain.DomainEvents.SpellCastEvent>(e =>
        {
            if (ReferenceEquals(e.Spell.Card, copy)) whileCast = Check(game, start).ToArray();
        });

        await game.RunTurnAsync(caster);

        whileOffered.Should().NotBeNull().And.BeEmpty();
        if (cast) whileCast.Should().NotBeNull().And.BeEmpty();
        else whileCast.Should().BeNull();
        game.Bob.LifeTotal.Should().Be(cast ? 13 : 16);
        Check(game, start).Should().BeEmpty();

        // A leaked copy cannot be dismissed just because its object is marked as a copy.
        caster.Zones.Exile.AddCard(copy!);
        Check(game, start).Should().ContainSingle(f => f.Kind == "card-appeared|Lightning Bolt");
    }

    [Theory]
    [InlineData(ZoneType.Hand)]
    [InlineData(ZoneType.Battlefield)]
    [InlineData(ZoneType.Stack)]
    public void AStrayCopyIsStillReported(ZoneType zone)
    {
        using var game = new TestGame();
        var start = Cards(game);
        var card = (Card)game.Place(game.Alice, "Lightning Bolt", zone);
        card.IsCardCopy = true;

        Check(game, start).Should().ContainSingle(f => f.Kind == "card-appeared|Lightning Bolt");
    }

    [Theory]
    [InlineData("Forest")]                // a land card
    [InlineData("Razorgrass Ambush")]     // a modal double-faced card, an instant on its front
    public async Task AManifestedCardThatIsNotACreatureCard_IsTheCardItStandsFor(string manifested)
    {
        using var game = new TestGame();
        var card = game.Place(game.Bob, manifested, ZoneType.Library);
        var bears = game.Place(game.Bob, "Grizzly Bears");
        var shift = game.Place(game.Alice, "Reality Shift", ZoneType.Hand);
        game.AddMana(game.Alice, "{1}{U}");
        var start = Cards(game);

        (await game.CastAsync(game.Alice, shift, bears)).Should().BeTrue();
        await game.ResolveAsync();

        game.Bob.Zones.Battlefield.GetCards().Should().ContainSingle()
            .Which.Should().BeOfType<ManifestedCreature>().Which.UnderlyingCard.Should().BeSameAs(card);
        Check(game, start).Should().BeEmpty();
    }
}
