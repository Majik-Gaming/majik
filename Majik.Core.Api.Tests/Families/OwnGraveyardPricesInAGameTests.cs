using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Majik.Core.Api.Tests.WholeCards.OwnCardRows("the price when another card makes graveyard spells cost less")]
public sealed class OwnGraveyardPricesInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesKeywordMechanism(KeywordEnforcement.CastOption, "Flame Jab", "Retrace")]
    public async Task RetraceNeedsALandAndCanBeUsedAgain(bool fourSeats)
    {
        const string name = "Flame Jab";
        using var game = WithDefinition(name, fourSeats);
        var you = game.Alice;
        var opponent = game.Players[^1];
        game.SetTurn(you);
        game.AddMana(you, "RR");
        var jab = game.Place(you, name, ZoneType.Graveyard);
        var nonland = game.Place(you, "Opt", ZoneType.Hand);
        var life = opponent.LifeTotal;

        Assert.Empty(Offers(game, jab));
        for (var n = 1; n <= 2; n++)
        {
            var land = game.Place(you, "Mountain", ZoneType.Hand);
            var offer = Assert.Single(Offers(game, jab));
            game.Script(you).QueueTargets([opponent]);
            Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(jab, [], AlternativeCost: offer.Alternative)
            {
                ZonePermissionId = offer.ZonePermissionId,
            }));
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Graveyard, land.Zone);
            Assert.Equal(ZoneType.Hand, nonland.Zone);
            Assert.Equal(ZoneType.Graveyard, jab.Zone);
            Assert.Equal(life - n, opponent.LifeTotal);
            Assert.Empty(Offers(game, jab));
        }
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(false, "Counterspell")]
    [InlineData(false, "Remand")]
    [InlineData(true, null)]
    [InlineData(true, "Counterspell")]
    [InlineData(true, "Remand")]
    [ProvesKeywordMechanism(KeywordEnforcement.CastOption, "Radical Idea", "Jump-start")]
    public async Task JumpStartDiscardsAndExilesOnStackExit(bool fourSeats, string? response)
    {
        const string name = "Radical Idea";
        using var game = WithDefinition(name, fourSeats);
        var you = game.Alice;
        game.SetTurn(you);
        game.AddMana(you, "UU");
        var idea = game.Place(you, name, ZoneType.Graveyard);
        Assert.Empty(Offers(game, idea));
        var discard = game.Place(you, "Opt", ZoneType.Hand);
        var offer = Assert.Single(Offers(game, idea));
        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(idea, [], AlternativeCost: offer.Alternative)
        {
            ZonePermissionId = offer.ZonePermissionId,
        }));
        Assert.Equal(ZoneType.Graveyard, discard.Zone);
        if (response is not null)
        {
            var counter = game.Place(game.Bob, response, ZoneType.Hand);
            game.AddMana(game.Bob, "UU");
            Assert.True(await game.CastAsync(game.Bob, counter, game.Services.Stack.Top!));
        }
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, idea.Zone);
        Assert.Equal(response is null ? 1 : 0, you.Zones.Hand.Count);
        Assert.Equal(ZoneType.Graveyard, discard.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PrintedAlternativeReplacesTheHandPrice(bool fourSeats)
    {
        const string name = "Raffine's Guidance";
        using var game = WithDefinition(name, fourSeats);
        var you = game.Alice;
        game.SetTurn(you);
        var target = game.Place(you, "Grizzly Bears");
        var guidance = game.Place(you, name, ZoneType.Graveyard);
        game.AddMana(you, "W");
        Assert.Empty(Offers(game, guidance));
        var hand = game.Place(you, name, ZoneType.Hand);
        Assert.True(await game.CastAsync(you, hand, target));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, hand.Zone);
        game.AddMana(you, "WWW");
        var offer = Assert.Single(Offers(game, guidance));
        Assert.Equal(ManaCost.Parse("{2}{W}"), offer.ManaCost);
        game.Script(you).QueueTargets([target]);
        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(guidance, [], AlternativeCost: offer.Alternative)
        {
            ZonePermissionId = offer.ZonePermissionId,
        }));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, guidance.Zone);
        Assert.Equal(4, ((Permanent)target).GetEffectivePower());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GrantedFlashbackDoesNotAskForTheJumpStartDiscard(bool fourSeats)
    {
        using var game = WithDefinition("Radical Idea", fourSeats);
        var you = game.Alice;
        game.SetTurn(you);
        game.AddMana(you, "UU");
        var idea = game.Place(you, "Radical Idea", ZoneType.Graveyard);
        var fodder = game.Place(you, "Opt", ZoneType.Hand);
        idea.GrantRuntimeFlashback(PermittedCastPrice.ItsManaCost);
        Assert.Single(Offers(game, idea));

        var context = game.Context();
        var dry = new OfferDryRun(context, game.Services.Effects);
        var flashback = Assert.Single(CastOptions.Candidates(you, context)
            .Where(way => ReferenceEquals(way.Card, idea) && way.Alternative is FlashbackAlternativeCost)
            .Select(dry.Offer).OfType<CastOption>());
        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(idea, [], AlternativeCost: flashback.Alternative)
        {
            ZonePermissionId = flashback.ZonePermissionId,
        }));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, idea.Zone);
        Assert.Equal(ZoneType.Hand, fodder.Zone);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BotsUseGraveyardPricesWithSpareCards(bool fourSeats, bool shipped)
    {
        foreach (var name in new[] { "Flame Jab", "Radical Idea" })
        {
            using var game = WithDefinition(name, fourSeats);
            var you = game.Alice;
            var card = game.Place(you, name, ZoneType.Graveyard);
            var land = game.Place(you, "Mountain", ZoneType.Hand);
            game.Place(game.Bob, "Savannah Lions");
            game.SetTurn(you);
            IPlayerAgent bot = shipped ? BotSeat.Create(you, "Default", 617, "heuristic") : new HeuristicBotAgent();
            game.SetAgent(you, bot);
            game.AddMana(you, "RRUU");

            var held = await bot.ChoosePriorityActionAsync(game.Context(you));
            Assert.False(held is PriorityAction.CastSpell cast && ReferenceEquals(cast.Card, card));
            for (var i = 0; i < 7; i++) game.Place(you, "Mountain");
            var played = game.Place(you, "Forest", ZoneType.Hand);
            Assert.True(await game.ActAsync(you, new PriorityAction.PlayLand(played)));
            var action = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
            Assert.Same(card, action.Card);
            Assert.True(await game.ActAsync(you, action));
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Graveyard, land.Zone);
        }
    }

    // CR 601.2f: the total is set with the card on the stack, and the spell is still one cast from the graveyard.
    [Theory]
    [InlineData("Patrician Geist", "Radical Idea", "{U}")]
    [InlineData("Patrician Geist", "Rona, Sheoldred's Faithful", "{U}{B}{B}")]
    [InlineData("Patrician Geist", "Raffine's Guidance", "{1}{W}")]
    [InlineData("Gravebreaker Lamia", "Helbrute", "{2}{B}{R}")]
    public async Task ASpellFromTheGraveyardThatCostsLessIsPaidForAtThatPrice(string source, string name, string price)
    {
        foreach (var fourSeats in new[] { false, true })
        {
            using var game = WithDefinition(name, fourSeats);
            var you = game.Alice;
            game.SetTurn(you);
            game.Place(you, source);
            game.Place(you, "Grizzly Bears");
            game.Place(you, "Hill Giant", ZoneType.Graveyard);
            game.Place(you, "Forest", ZoneType.Hand);
            game.Place(you, "Forest", ZoneType.Hand);
            var card = game.Place(you, name, ZoneType.Graveyard);
            game.AddMana(you, price);
            game.Script(you).OtherTargets = request => [request.LegalCandidates.First()];
            var offer = Assert.Single(Offers(game, card));
            Assert.Equal(ManaCost.Parse(price), offer.ManaCost);
            Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(card, [], AlternativeCost: offer.Alternative)
            {
                ZonePermissionId = offer.ZonePermissionId,
            }));
            Assert.Equal(ZoneType.Stack, card.Zone);
            Assert.True(you.ManaPool.IsEmpty);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData(Majik.Core.Cards.Types.CardType.Creature)]
    public void AnotherCardIsNeverTheSpellItself(Majik.Core.Cards.Types.CardType? type)
    {
        using var game = WithDefinition("Helbrute", false);
        var you = game.Alice;
        var spell = game.Place(you, "Helbrute", ZoneType.Graveyard);
        game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
        var cost = new CostDef.ExileGraveyardCards(2, type, Other: true).AsAdditionalCost();
        Assert.Contains(" other ", cost.Description);
        Assert.False(CostWithSource.CanPayForSpell(cost, you, spell));
        game.Place(you, "Hill Giant", ZoneType.Graveyard);
        Assert.True(CostWithSource.CanPayForSpell(cost, you, spell));
    }

    // CR 702.85a: only an instant or sorcery needs a spell definition to resolve with nothing to do.
    [Theory]
    [InlineData("Throes of Chaos", true)]
    [InlineData("Bloodbraid Elf", false)]
    [InlineData("Maelstrom Wanderer", false)]
    public void CascadeAloneIsASpellOnlyOnAnInstantOrSorcery(string name, bool spell)
    {
        var face = NamedCardFactory.DeclaredDefinitionOf(name)!.Faces[0];
        Assert.Null(face.Spell);
        Assert.Equal(spell, SpellDefinitionResolverFactory.HasDefinedSpell(face));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BotsWeighWhatThePriceTakesAgainstThePermanent(bool fourSeats, bool shipped)
    {
        await Expect("Scourge of Nel Toth", true, "Swamp", ["Savannah Lions", "Savannah Lions"], []);
        await Expect("Scourge of Nel Toth", false, "Swamp", ["Sengir Vampire", "Sengir Vampire"], []);
        await Expect("Scourge of Nel Toth", false, "Swamp", ["Savannah Lions"], []);
        await Expect("Wickerfolk Indomitable", true, "Swamp", ["Savannah Lions"], []);
        await Expect("Wickerfolk Indomitable", false, "Swamp", ["Savannah Lions"], [], life: 2);
        await Expect("Demonic Embrace", true, "Swamp", ["Grizzly Bears"], ["Swamp"]);
        await Expect("Demonic Embrace", false, "Swamp", ["Grizzly Bears"], ["Swamp"], life: 3);
        await Expect("Alien Symbiosis", true, "Swamp", ["Grizzly Bears"], ["Swamp"]);
        await Expect("Rona, Sheoldred's Faithful", true, "Underground Sea", [], ["Swamp", "Swamp"]);
        await Expect("Rona, Sheoldred's Faithful", false, "Underground Sea", [], ["Counterspell", "Doom Blade"]);

        async Task Expect(string name, bool casts, string land, string[] creatures, string[] hand, int life = 20)
        {
            using var game = WithDefinition(name, fourSeats);
            var you = game.Alice;
            game.SetTurn(you);
            you.SetLifeTotal(life);
            var card = game.Place(you, name, ZoneType.Graveyard);
            for (var i = 0; i < 6; i++) game.Place(you, land);
            foreach (var creature in creatures) game.Place(you, creature);
            foreach (var held in hand) game.Place(you, held, ZoneType.Hand);
            Assert.True(await game.ActAsync(you, new PriorityAction.PlayLand(game.Place(you, land, ZoneType.Hand))));
            IPlayerAgent bot = shipped ? BotSeat.Create(you, "Default", 617, "heuristic") : new HeuristicBotAgent();
            game.SetAgent(you, bot);
            var action = await bot.ChoosePriorityActionAsync(game.Context(you));
            Assert.True(casts == (action is PriorityAction.CastSpell cast && ReferenceEquals(cast.Card, card)), $"{name} at {life} life: {action}");
        }
    }

    private static CastOption[] Offers(TestGame game, Card card)
    {
        var context = game.Context();
        var dryRun = new OfferDryRun(context, game.Services.Effects);
        return [.. CastOptions.Candidates(game.Alice, context)
            .Where(way => ReferenceEquals(way.Card, card) && way.ZonePermissionId == PlayPermissions.GraveyardPrintedWayId)
            .Select(dryRun.Offer).OfType<CastOption>()];
    }

    private static TestGame WithDefinition(string name, bool fourSeats)
    {
        var result = DefinitionGenerator.GenerateReplacing(EmbeddedCardRepository.Shared.GetByName(name)!);
        Assert.True(result.Card is not null, string.Join("; ", result.Refusals));
        var seat = new TestSeat(Deck: ["Mountain", "Island"]);
        var extra = fourSeats ? seat : null;
        return new TestGame(seat, seat, extra, dave: extra,
            definitions: new Dictionary<string, CardDefinition> { [name] = result.Card!.Definition });
    }
}
