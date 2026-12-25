using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("the four replaced factories when the only target is missing or leaves, and the draw after choosing zero cards")]
public sealed class GraveyardActivationTests
{
    /// <summary>CR 307.5, 602.5d. A main phase alone is not enough for a sorcery-speed return.</summary>
    [Fact]
    public async Task ASorceryReturnWaitsForAnEmptyStack()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var cleric = game.Place(you, "Bonecaller Cleric");
        var target = game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
        var ability = cleric.Abilities.OfType<ActivatedAbility>().Single();
        game.SetTurn(you);
        game.AddMana(you, "3B");
        await ScenarioKit.Cast(game, game.Bob, "Shock", "R", you);

        bool Offered() => PriorityLegalActions.Build(game.Context(you), game.Services.Effects)
            .ActivatableAbilities.Any(item => item.AbilityId == ability.Id);
        Offered().Should().BeFalse();
        (await game.ActivateAsync(you, ability, target)).Should().BeFalse();
        game.Script(you).DiscardQueuedAnswers();
        cleric.Zone.Should().Be(ZoneType.Battlefield);
        await game.ResolveAsync();

        Offered().Should().BeTrue();
        (await game.ActivateAsync(you, ability, target)).Should().BeTrue();
        cleric.Zone.Should().Be(ZoneType.Graveyard);
        await game.ResolveAsync();
        target.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BuriedRuinPaysBeforeRecheckingTheChosenObject(bool leaves)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var land = game.Place(you, "Buried Ruin");
        var spare = game.Place(you, "Mind Stone", ZoneType.Graveyard);
        var chosen = game.Place(you, "Ornithopter", ZoneType.Graveyard);
        var ability = land.Abilities.OfType<ActivatedAbility>().Single(a => a.TargetRequests.Count == 1);
        game.AddMana(you, "2");
        (await game.ActivateAsync(you, ability, chosen)).Should().BeTrue();
        land.Zone.Should().Be(ZoneType.Graveyard, "sacrifice is paid on activation (CR 602.2b, 601.2h)");
        you.ManaPool.IsEmpty.Should().BeTrue();
        chosen.Zone.Should().Be(ZoneType.Graveyard);
        if (leaves)
        {
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(chosen, ZoneType.Graveyard, ZoneType.Exile);
            game.Services.Zones.MoveCard(chosen, ZoneType.Exile, ZoneType.Graveyard);
        }
        await game.ResolveAsync();
        chosen.Zone.Should().Be(leaves ? ZoneType.Graveyard : ZoneType.Hand, "CR 400.7, 608.2b");
        spare.Zone.Should().Be(ZoneType.Graveyard);
        land.Zone.Should().Be(ZoneType.Graveyard);
        ability.Definition.Should().BeOfType<ActivatedAbilityDef>().Which.Effect.Should().BeOfType<EffectDef.ReturnFromGraveyard>();
    }

    [Theory]
    [InlineData("on top", true, 2)]
    [InlineData("on top", true, 3)]
    [InlineData("on top", true, 4)]
    [InlineData("on the bottom", false, 2)]
    [InlineData("on the bottom", false, 3)]
    [InlineData("on the bottom", false, 4)]
    public async Task OwnerOrdersSurvivingTargetsAtResolution(string end, bool top, int seats)
    {
        using var game = new TestGame(carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);
        var owner = game.Players[^1];
        var family = new SimpleActivationFamily();
        var line = $"{{T}}: Put up to three target cards from your graveyard {end} of your library.";
        var reading = family.Read(new CardEntity { Name = "Fixture", TypeLine = "Artifact", OracleText = line }, line);
        reading.Should().NotBeNull();
        var definition = CardDefinition.Artifact("Fixture", "{0}").WithAbility(family.From(reading!)!).Build();
        var source = game.Place(owner, DefinitionBuild.Build(definition, owner));
        var old = game.Place(owner, "Plains", ZoneType.Library);
        var first = game.Place(owner, "Hill Giant", ZoneType.Graveyard);
        var second = game.Place(owner, "Island", ZoneType.Graveyard);
        var lost = game.Place(owner, "Opt", ZoneType.Graveyard);
        game.Script(owner).QueueTargets([first, lost, second]);
        (await game.ActivateAsync(owner, source.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(lost, ZoneType.Graveyard, ZoneType.Exile);
        var asked = false;
        game.Script(owner).QueueChoice(options =>
        {
            asked = true;
            options.Should().BeEquivalentTo([first, second]);
            return [second, first];
        });
        await game.ResolveAsync();
        asked.Should().BeTrue("the owner orders the cards as they enter the library (CR 401.4)");
        owner.Zones.Library.GetCards().Should().Equal(top ? [second, first, old] : [old, second, first]);
        lost.Zone.Should().Be(ZoneType.Exile);
    }

    [Theory]
    [InlineData("Gravepurge", "2B")]
    [InlineData("Footbottom Feast", "2B")]
    [InlineData("Frantic Salvage", "3W")]
    [InlineData("Forever Young", "1B")]
    public async Task ChoosingNoCardsStillDraws(string name, string mana)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var unchosen = game.Place(you, "Ornithopter", ZoneType.Graveyard);
        var top = game.Place(you, "Forest", ZoneType.Library);
        game.Script(you).QueueTargets([]);
        await ScenarioKit.Cast(game, you, name, mana);
        await game.ResolveAsync();
        you.Zones.Hand.GetCards().Should().Equal(top);
        unchosen.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 401.4. Neither an opponent nor a spectator learns the owner's order from the public departures.
    [Fact]
    public async Task TheLibraryOrderIsPrivate()
    {
        static async Task<string[]> Seen(bool reverse)
        {
            using var game = new TestGame(carol: new(), dave: new());
            var owner = game.Alice;
            var first = game.Place(owner, "Hill Giant", ZoneType.Graveyard);
            var second = game.Place(owner, "Grizzly Bears", ZoneType.Graveyard);
            game.Script(owner).QueueTargets([first, second]);
            await ScenarioKit.Cast(game, owner, "Reinforcements", "W");
            var moves = game.Record<CardMovedEvent>();
            game.Script(owner).QueueChoice(_ => reverse ? [second, first] : [first, second]);
            await game.ResolveAsync();
            owner.Zones.Library.GetCards().Should().Equal(reverse ? [second, first] : [first, second]);
            var departures = moves.Where(m => m.FromZone == ZoneType.Graveyard && m.ToZone == ZoneType.Library).ToList();
            departures.Should().HaveCount(2);
            return [.. game.Players.Skip(1).Append(null).SelectMany(viewer => departures.Select(m =>
                EventPayloadBuilder.Build(m, viewer).GetProperty("cardName").GetString()!))];
        }

        var forward = await Seen(false);
        var backward = await Seen(true);
        backward.Should().Equal(forward);
    }

    // CR 903.9b, 401.4. A commander going to the command zone is not among the cards to order.
    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task OnlyCardsGoingToTheLibraryAreOrdered(int seats, bool replace)
    {
        var seat = new TestSeat(Commanders: ["Isamaru, Hound of Konda"]);
        using var game = new TestGame(seat, seat, carol: seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            format: GameFormat.Commander);
        var owner = game.Alice;
        var commander = game.CommandersOf(owner).Single();
        game.Place(owner, commander, ZoneType.Graveyard);
        var first = game.Place(owner, "Hill Giant", ZoneType.Graveyard);
        var second = game.Place(owner, "Grizzly Bears", ZoneType.Graveyard);
        game.Script(owner).QueueTargets([first, commander, second]);
        await ScenarioKit.Cast(game, owner, "Reinforcements", "W");
        game.Script(owner).QueueYesNo(replace);
        var asked = 0;
        game.Script(owner).QueueChoice(options =>
        {
            asked++;
            options.Should().Equal(replace ? [first, second] : [first, commander, second]);
            return [.. options.Reverse()];
        });
        await game.ResolveAsync();
        asked.Should().Be(1);
        commander.Zone.Should().Be(replace ? ZoneType.Command : ZoneType.Library);
        owner.Zones.Library.GetCards().Should().Equal(replace ? [second, first] : [second, commander, first]);
    }

    [Fact]
    public async Task OneOrderForAHundredNamedCardsBeforeTheFollowingDraw()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        var cards = Enumerable.Range(0, 100).Select(_ => game.Place(you, "Hill Giant", ZoneType.Graveyard)).ToArray();
        foreach (var other in game.Players.Skip(1))
            for (var i = 0; i < cards.Length; i++) game.Place(other, "Grizzly Bears", ZoneType.Graveyard);
        game.Script(you).QueueTargets([.. cards]);
        var asked = 0;
        game.Script(you).QueueChoice(options =>
        {
            asked++;
            options.Should().Equal(cards);
            return [.. cards.Reverse()];
        });
        await ScenarioKit.Cast(game, you, "Gravepurge", "2B");
        game.Script(you).TargetRequestsSeen.Single().LegalCandidates.Should().Equal(cards);
        await game.ResolveAsync();
        asked.Should().Be(1);
        you.Zones.Hand.GetCards().Should().Equal(cards[^1]);
        you.Zones.Library.GetCards().Should().Equal(cards.Reverse().Skip(1));
    }

    [Theory]
    [InlineData("Buried Ruin", "2", "Ornithopter")]
    [InlineData("Academy Ruins", "1U", "Mind Stone")]
    [InlineData("Hall of Heliod's Generosity", "1W", "Glorious Anthem")]
    [InlineData("Dowsing Shaman", "2G", "Glorious Anthem")]
    public async Task NoMatchingTargetCostsNothingAndAnExiledTargetStaysExiled(string name, string mana, string target)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var source = (Permanent)game.Place(you, name);
        source.ClearSummoningSickness();
        var ability = source.Abilities.OfType<ActivatedAbility>().Single(a => a.TargetRequests.Count == 1);
        game.Place(game.Bob, target, ZoneType.Graveyard);
        game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
        game.AddMana(you, mana);
        (await game.ActivateAsync(you, ability)).Should().BeFalse();
        source.IsTapped.Should().BeFalse();
        source.Zone.Should().Be(ZoneType.Battlefield);
        var card = game.Place(you, target, ZoneType.Graveyard);
        (await game.ActivateAsync(you, ability, card)).Should().BeTrue();
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Exile);
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Exile);
    }

    [Fact]
    public async Task ProhibitedEntryLeavesTheCardAndDoesNotRefundTheSacrifice()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        await ScenarioKit.PutReplacement(game, game.Bob, "Grafdigger's Cage");
        var source = (Permanent)game.Place(game.Alice, "Doomed Necromancer");
        source.ClearSummoningSickness();
        var target = game.Place(game.Alice, "Serra Angel", ZoneType.Graveyard);
        game.AddMana(game.Alice, "B");
        (await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single(), target)).Should().BeTrue();
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Graveyard);
        target.Zone.Should().Be(ZoneType.Graveyard, "CR 614.17");
    }

    [Fact]
    public async Task SacrificeAlsoTriggersTheSource()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        game.SetTurn(you);
        var source = game.Place(you, "Cauldron of Essence");
        var cost = game.Place(you, "Grizzly Bears");
        var chosen = game.Place(you, "Hill Giant", ZoneType.Graveyard);
        var life = game.Players.ToDictionary(p => p, p => p.LifeTotal);
        game.AddMana(you, "1BG");
        game.Script(you).QueueChoice(_ => [cost]);
        (await game.ActivateAsync(you, source.Abilities.OfType<ActivatedAbility>().Single(), chosen)).Should().BeTrue();
        cost.Zone.Should().Be(ZoneType.Graveyard);
        game.Script(you).TargetRequestsSeen.Single().LegalCandidates.Should().Equal(chosen);
        await game.ResolveAsync();
        chosen.Zone.Should().Be(ZoneType.Battlefield);
        cost.Zone.Should().Be(ZoneType.Graveyard);
        foreach (var seat in game.Players)
            seat.LifeTotal.Should().Be(life[seat] + (seat == you ? 1 : -1));
    }

    [Fact]
    public async Task RebindingUsesTheNewBearersController()
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, "Dowsing Shaman", ZoneType.Exile);
        var bearer = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        bearer.ClearSummoningSickness();
        var own = game.Place(game.Bob, "Glorious Anthem", ZoneType.Graveyard);
        var other = game.Place(game.Alice, "Glorious Anthem", ZoneType.Graveyard);
        var ability = source.Abilities.OfType<ActivatedAbility>().Single();
        ability.RebindSafe.Should().BeTrue();
        var granted = ability.RebindTo(bearer, game.Bob);
        bearer.AddAbility(granted);
        game.AddMana(game.Bob, "2G");
        (await game.ActivateAsync(game.Bob, granted, own)).Should().BeTrue();
        game.Script(game.Bob).TargetRequestsSeen.Single().LegalCandidates.Should().Equal(own);
        await game.ResolveAsync();
        own.Zone.Should().Be(ZoneType.Hand);
        other.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task AcademyRuinsReturnsTheNextCardDrawn()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var you = game.Alice;
        var land = game.Place(you, "Academy Ruins");
        var chosen = game.Place(you, "Mind Stone", ZoneType.Graveyard);
        var ability = land.Abilities.OfType<ActivatedAbility>().Single(a => a.TargetRequests.Count == 1);
        game.AddMana(you, "1U");
        (await game.ActivateAsync(you, ability, chosen)).Should().BeTrue();
        await game.ResolveAsync();
        you.Zones.Library.GetCards().First().Should().BeSameAs(chosen);
        await ScenarioKit.Cast(game, you, "Divination", "2U");
        await game.ResolveAsync();
        chosen.Zone.Should().Be(ZoneType.Hand);
        ability.Definition.Should().BeOfType<ActivatedAbilityDef>().Which.Effect.Should().BeOfType<EffectDef.ReturnFromGraveyard>();
    }
}
