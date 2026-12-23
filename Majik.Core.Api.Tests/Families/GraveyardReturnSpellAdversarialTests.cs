using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Spells read by the graveyard return family, against what they could get wrong.</summary>
public sealed class GraveyardReturnSpellAdversarialTests
{
    private static TestGame Seats() =>
        new(new TestSeat(Deck: ScenarioKit.Library), new TestSeat(Deck: ScenarioKit.Library),
            new TestSeat(Deck: ScenarioKit.Library), format: GameFormat.Modern);

    private static Card InHand(TestGame game, Player player, string name, string mana)
    {
        var card = game.Place(player, name, ZoneType.Hand);
        game.AddMana(player, mana);
        return card;
    }

    private static Card InGraveyard(TestGame game, Player player, string name) => game.Place(player, name, ZoneType.Graveyard);

    private static TargetSpec OwnCreatureCards(int max) =>
        new(Selector.CardsIn(ZoneType.Graveyard, ObjectFilter.OwnedByYou & ObjectFilter.Is(CardType.Creature)), 0, max, new TargetRules())
        {
            Description = $"up to {max} target creature cards from your graveyard",
        };

    private static Card Returning(TestGame game, Player player, TargetSpec spec, EffectDef effect)
    {
        var definition = CardDefinition.Instant("Return Fixture", "{0}");
        definition.Spell(targets => targets.Target(spec), effect);
        return (Card)game.Place(player, DefinitionBuild.Build(definition.Build(), player), ZoneType.Hand);
    }

    // CR 400.7, 603.2c, 603.6a: the cards return at one time, so each of two Soul Wardens sees the other enter.
    [Fact]
    public async Task SeveralCards_EnterTogether_AndSeeEachOtherEnter()
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        var first = InGraveyard(game, game.Alice, "Soul Warden");
        var second = InGraveyard(game, game.Alice, "Soul Warden");
        var spell = Returning(game, game.Alice, OwnCreatureCards(2),
            new EffectDef.ReturnToBattlefield(new Affected.Target(0, Distributive: true)));
        var life = game.Alice.LifeTotal;

        game.Script(game.Alice).QueueTargets([first, second]);
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue("the fixture is cast");
        await game.ResolveAsync();

        first.Zone.Should().Be(ZoneType.Battlefield);
        second.Zone.Should().Be(ZoneType.Battlefield);
        game.Alice.LifeTotal.Should().Be(life + 2, "each Warden sees the other");
    }

    private static async Task<IReadOnlyList<Card>> Offered(TestGame game, Card spell)
    {
        IReadOnlyList<Card> offered = [];
        game.Script(game.Alice).OtherTargets = request =>
        {
            offered = [.. request.LegalCandidates.OfType<Card>()];
            return [offered[0]];
        };
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue($"{spell.Name} is cast");
        return offered;
    }

    private static async Task<Card> Cast(TestGame game, string name, string mana, params Card[] targets)
    {
        var spell = InHand(game, game.Alice, name, mana);
        game.Script(game.Alice).QueueTargets(targets.Cast<object>().ToList());
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue($"{name} is cast");
        return spell;
    }

    private static void Move(TestGame game, Card card, ZoneType from, ZoneType to)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCard(card, from, to);
    }

    // CR 608.2b: one of two targets has left the graveyard; the other still returns.
    [Fact]
    public async Task OneOfTwoTargetsIllegal_TheOtherReturns()
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        var gone = InGraveyard(game, game.Alice, "Grizzly Bears");
        var stays = InGraveyard(game, game.Alice, "Hill Giant");
        await Cast(game, "Dutiful Return", "4B", gone, stays);
        Move(game, gone, ZoneType.Graveyard, ZoneType.Exile);

        await game.ResolveAsync();

        gone.Zone.Should().Be(ZoneType.Exile);
        stays.Zone.Should().Be(ZoneType.Hand);
    }

    // CR 608.2b: every target illegal, so the spell does not resolve; it still goes to the graveyard.
    [Fact]
    public async Task EveryTargetIllegal_NothingReturns()
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        var gone = InGraveyard(game, game.Alice, "Grizzly Bears");
        var spell = await Cast(game, "Disentomb", "B", gone);
        Move(game, gone, ZoneType.Graveyard, ZoneType.Exile);

        await game.ResolveAsync();

        gone.Zone.Should().Be(ZoneType.Exile);
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 115.6: "up to two" with none chosen resolves and returns nothing.
    [Fact]
    public async Task UpToTwo_WithNoneChosen_DoesNothing()
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        var card = InGraveyard(game, game.Alice, "Grizzly Bears");
        var spell = await Cast(game, "Dutiful Return", "4B");

        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Graveyard);
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 202.3e: X is 0 in the graveyard, so a card costing {X}{X} or {X}{G}{U} is within "mana value 3 or less".
    [Fact]
    public async Task ManaValueInTheGraveyard_CountsXAsZero()
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        var ballista = InGraveyard(game, game.Alice, "Walking Ballista");
        var krasis = InGraveyard(game, game.Alice, "Hydroid Krasis");
        var bears = InGraveyard(game, game.Alice, "Grizzly Bears");
        InGraveyard(game, game.Alice, "Serra Angel");
        var split = InGraveyard(game, game.Alice, "Forest");

        var offered = await Offered(game, InHand(game, game.Alice, "Helping Hand", "W"));

        offered.Should().BeEquivalentTo(new[] { ballista, krasis, bears });
        offered.Should().NotContain(split);
    }

    // CR 303.4f: an Aura returned by the spell is not cast, so its owner chooses what it enchants as it enters.
    [Fact]
    public async Task AnAuraReturned_ChoosesWhatItEnchants()
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var aura = InGraveyard(game, game.Alice, "Pacifism");
        await Cast(game, "Obzedat's Aid", "3WB", aura);

        await game.ResolveAsync();

        aura.Zone.Should().Be(ZoneType.Battlefield);
        ((Permanent)aura).AttachedTo.Should().BeSameAs(theirs);
        ((Permanent)aura).Controller.Should().BeSameAs(game.Alice);
    }

    // CR 303.4g: with nothing it can enchant the Aura stays where it is.
    [Fact]
    public async Task AnAuraWithNothingToEnchant_StaysInTheGraveyard()
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        var aura = InGraveyard(game, game.Alice, "Pacifism");
        await Cast(game, "Obzedat's Aid", "3WB", aura);

        await game.ResolveAsync();

        aura.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 603.2c: "one or more creature cards leave your graveyard" triggers once for the two cards of one move.
    [Fact]
    public async Task LeavesYourGraveyardTriggers_SeeTwoCardsAsOneEvent()
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Insidious Roots");
        var first = InGraveyard(game, game.Alice, "Grizzly Bears");
        var second = InGraveyard(game, game.Alice, "Hill Giant");
        await Cast(game, "Dutiful Return", "4B", first, second);

        await game.ResolveAsync();

        game.Alice.Zones.Battlefield.GetCards().Count(card => card.Name.Contains("Plant")).Should().Be(1);
    }
}
