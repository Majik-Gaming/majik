using Majik.Bot;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class RequiredCastCostInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ReturnAndCounterPaymentsUseTheChosenPermanent(int seats)
    {
        using (var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats))
        {
            var you = game.Alice;
            var card = PlaceGenerated(game, "Deprive");
            var first = game.Place(you, "Island");
            var second = ScenarioKit.Steal(game, game.Bob, you, "Island");
            var target = game.PushSpell(game.Bob, game.Place(game.Bob, "Hill Giant", ZoneType.Hand));
            game.AddMana(you, "{U}{U}");
            game.Script(you).QueueChoice(candidates =>
            {
                Assert.Contains(first, candidates);
                Assert.Contains(second, candidates);
                return [second];
            });
            Assert.True(await game.CastAsync(you, card, target));
            Assert.Equal(ZoneType.Battlefield, first.Zone);
            Assert.Contains(second, game.Bob.Zones.Hand.GetCards());
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Graveyard, target.Card.Zone);
        }

        using (var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats))
        {
            var you = game.Alice;
            var card = PlaceGenerated(game, "Lethal Sting");
            var first = (Permanent)game.Place(you, "Grizzly Bears");
            var second = (Permanent)game.Place(you, "Hill Giant");
            var target = game.Place(game.Bob, "Grizzly Bears");
            game.AddMana(you, "{2}{B}");
            game.Script(you).QueueChoice(candidates =>
            {
                Assert.Contains(first, candidates);
                Assert.Contains(second, candidates);
                Assert.DoesNotContain(target, candidates);
                return [second];
            });
            Assert.True(await game.CastAsync(you, card, target));
            Assert.Equal(0, first.Counters.Count(CounterType.MinusOneMinusOne));
            Assert.Equal(1, second.Counters.Count(CounterType.MinusOneMinusOne));
            Assert.Equal(ZoneType.Battlefield, target.Zone);
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Graveyard, target.Zone);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FlashbackStillDiscardsExactlyOneOtherCard(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var card = PlaceGenerated(game, "Electric Revelation", ZoneType.Graveyard);
        game.AddMana(you, "{3}{R}");
        Assert.Empty(Offers(game, card));
        var first = game.Place(you, "Forest", ZoneType.Hand);
        var second = game.Place(you, "Mountain", ZoneType.Hand);
        game.Script(you).QueueChoice(candidates =>
        {
            Assert.DoesNotContain(card, candidates);
            return [second];
        });
        var offer = Assert.Single(Offers(game, card));
        Assert.IsType<FlashbackAlternativeCost>(offer.AlternativeCost);
        var library = you.Zones.Library.GetCards().Count();
        Assert.True(await game.ActAsync(you, offer));
        Assert.Equal(ZoneType.Hand, first.Zone);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
        var paid = Assert.Single(Assert.IsType<Spells.Spell>(game.Services.Stack.Top).PaidObjects);
        Assert.Equal(ObjectCostAction.Discard, paid.Action);
        var discarded = Assert.Single(paid.Objects);
        Assert.Equal("Mountain", discarded.View.Name);
        Assert.Equal(ZoneType.Hand, discarded.View.Zone);
        Assert.Equal(library, you.Zones.Library.GetCards().Count());
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, card.Zone);
        Assert.Equal(library - 2, you.Zones.Library.GetCards().Count());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACreatureSpellExilesTheChosenCreatureCard(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var card = PlaceGenerated(game, "Headless Skaab");
        game.AddMana(you, "{2}{U}");
        var wrongType = game.Place(you, "Shock", ZoneType.Graveyard);
        Assert.Empty(Offers(game, card));
        var first = game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
        var second = game.Place(you, "Hill Giant", ZoneType.Graveyard);
        game.Script(you).QueueChoice(candidates =>
        {
            Assert.Contains(first, candidates);
            Assert.DoesNotContain(wrongType, candidates);
            return [second];
        });
        Assert.True(await game.CastAsync(you, card));
        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.Equal(ZoneType.Exile, second.Zone);
        Assert.Equal(ZoneType.Stack, card.Zone);
        await game.ResolveAsync();
        Assert.True(Assert.IsAssignableFrom<Permanent>(card).IsTapped);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BothPartsAreNominatedAfterTargetsAndPaidBeforeTheSpellResolves(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var card = PlaceGenerated(game, "Ruthless Disposal");
        game.AddMana(you, "{4}{B}");
        var target = game.Place(game.Bob, "Hill Giant");
        var fodder = game.Place(you, "Grizzly Bears");
        var decoy = game.Place(you, "Memnite");
        Assert.Empty(Offers(game, card));
        var kept = game.Place(you, "Forest", ZoneType.Hand);
        var discarded = game.Place(you, "Mountain", ZoneType.Hand);
        game.Script(you).QueueChoice(candidates =>
        {
            Assert.Single(game.Script(you).TargetRequestsSeen);
            Assert.DoesNotContain(card, candidates);
            return [discarded];
        });
        game.Script(you).QueueChoice(candidates =>
        {
            Assert.Contains(decoy, candidates);
            return [fodder];
        });

        game.Script(you).QueueTargets([target, fodder]);
        Assert.True(await game.CastAsync(you, card));
        var spell = Assert.IsType<Spells.Spell>(game.Services.Stack.Top);
        Assert.Equal([ObjectCostAction.Discard, ObjectCostAction.Sacrifice], spell.PaidObjects.Select(part => part.Action));
        Assert.Equal(ZoneType.Hand, kept.Zone);
        Assert.Equal(ZoneType.Graveyard, discarded.Zone);
        Assert.Equal(ZoneType.Graveyard, fodder.Zone);
        Assert.Equal(ZoneType.Battlefield, target.Zone);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, target.Zone);
        Assert.Equal(ZoneType.Graveyard, fodder.Zone);
        Assert.Equal(ZoneType.Battlefield, decoy.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsHoldAWitheringBoonThatWouldPayTheirLastLife(bool client)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        var card = PlaceGenerated(game, "Withering Boon");
        var foe = game.Players[^1];
        game.SetTurn(foe);
        await ScenarioKit.Cast(game, foe, "Hill Giant", "{3}{R}");
        game.AddMana(you, "{1}{B}");
        you.LifeTotal = 4;
        Assert.Single(Offers(game, card));
        you.LifeTotal = 3;
        Assert.Null(new OfferDryRun(game.Context(you), game.Services.Effects).WhyNotCast(card, null, null));
        Assert.Single(Offers(game, card));
        IPlayerAgent bot = client
            ? new BotPlayerAgent(you, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 183))
            : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        Assert.IsNotType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Equal(3, you.LifeTotal);
    }

    private static Card PlaceGenerated(TestGame game, string name, ZoneType zone = ZoneType.Hand)
    {
        var row = CardData.EmbeddedCardRepository.Shared.GetByName(name)!;
        var result = CardText.DefinitionGenerator.GenerateReplacing(row, typeof(RequiredCastCostInAGameTests));
        Assert.True(result.Card is not null, string.Join("\n", result.Refusals));
        return game.Place(game.Alice, (Card)Definitions.DefinitionBuild.Build(result.Card!.Definition, game.Alice), zone);
    }

    private static IEnumerable<PriorityAction.CastSpell> Offers(TestGame game, Card card) =>
        OfferedPriorityActions.For(game.Context(game.Alice), game.Services.Effects).OfType<PriorityAction.CastSpell>()
            .Where(offer => ReferenceEquals(offer.Card, card));
}
