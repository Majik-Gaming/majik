using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed class LinkedKickerInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachKickerIsAnIndependentOffer(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        foreach (var (id, red, white) in new[]
        {
            ("normal", false, false), ("kicked-1", true, false), ("kicked-2", false, true), ("kicked-both", true, true),
        })
        {
            using var game = new TestGame();
            const string name = "Linked Kicker Fixture";
            var definition = CardDefinition.Creature(name, "{2}{G}", 2, 2)
                .WithAbility(new KickerDef("{R}")).WithAbility(new KickerDef("{W}"))
                .WithAbility(new KickedEntryCountersDef(2, "First strike", name) { KickerIndex = 0 })
                .WithAbility(new KickedEntryCountersDef(1, "Flying", name) { KickerIndex = 1 }).Build();
            var card = game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
            game.AddMana(game.Alice, "{2}{G}{R}");
            Assert.Equal(["normal", "kicked-1"], Offers(game, card));
            game.AddMana(game.Alice, "{W}");
            Assert.Equal(["normal", "kicked-1", "kicked-2", "kicked-both"], Offers(game, card));

            await Cast(game, card, id);

            var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
            Assert.Equal(new KickerChoices(red ? 1 : 0, white ? 1 : 0), spell.Kicks);
            Assert.Equal(2 - spell.TimesKicked, game.Alice.ManaPool.Total);
            await game.ResolveAsync();
            var body = Assert.IsAssignableFrom<Creature>(card);
            Assert.Equal((red ? 2 : 0) + (white ? 1 : 0), body.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.Equal(red, body.HasEffectiveKeyword("First strike"));
            Assert.Equal(white, body.HasEffectiveKeyword("Flying"));
            game.Leave(card, ZoneType.Exile);
            game.MoveOntoBattlefield(game.Alice, card);
            Assert.False(body.WasKicked);
            Assert.Equal(0, body.Counters.Count(CounterType.PlusOnePlusOne));
        }
    }

    [Fact]
    public async Task MixedPriceUsesTheSharedManaAndObjectPayment()
    {
        using var game = new TestGame();
        var definition = CardDefinition.Creature("Mixed Kicker Fixture", "{2}", 2, 2)
            .WithAbility(new KickerDef("{R}, Sacrifice two lands")).Build();
        var card = game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        game.AddMana(game.Alice, "{1}{R}");

        Assert.Equal(["normal"], Offers(game, card));
        var first = game.Place(game.Alice, "Forest");
        Assert.Equal(["normal"], Offers(game, card));
        var second = game.Place(game.Alice, "Forest");
        Assert.Equal(["normal", "kicked"], Offers(game, card));
        await Cast(game, card, "kicked");
        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
        Assert.True(game.Alice.ManaPool.IsEmpty);
        Assert.Equal(1, Assert.IsType<Spell>(game.Services.Stack.Top).TimesKicked);
    }

    [Fact]
    public void TwoKickersCannotSpendTheSameCreature()
    {
        using var game = new TestGame();
        var definition = CardDefinition.Creature("Overlapping Kicker Fixture", "{1}", 2, 2)
            .WithAbility(new KickerDef("Sacrifice a creature"))
            .WithAbility(new KickerDef("Return a creature you control to its owner's hand")).Build();
        var card = game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        game.AddMana(game.Alice, "{1}");
        game.Place(game.Alice, "Grizzly Bears");
        Assert.Equal(["normal", "kicked-1", "kicked-2"], Offers(game, card));
        game.Place(game.Alice, "Grizzly Bears");
        Assert.Equal(["normal", "kicked-1", "kicked-2", "kicked-both"], Offers(game, card));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task MultikickerChargesTheAnnouncedCount(int times)
    {
        using var game = new TestGame();
        var definition = CardDefinition.Creature("Multikicker Fixture", "{1}", 2, 2)
            .WithAbility(new KickerDef("{1}", Repeatable: true))
            .WithAbility(new OwnEntryCountersDef(CounterType.PlusOnePlusOne, new QuantityDef.CastCount(QuantityDef.CastFact.Kicks)))
            .Build();
        var card = game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        game.AddMana(game.Alice, "{1}");
        var sources = Enumerable.Range(0, times)
            .Select(_ => Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, "Wastes"))).ToArray();
        game.Script(game.Alice).QueueX(times);

        await Cast(game, card, "normal");
        Assert.Equal(times, Assert.IsType<Spell>(game.Services.Stack.Top).TimesKicked);
        Assert.True(game.Alice.ManaPool.IsEmpty);
        await game.ResolveAsync();
        Assert.Equal(times, Assert.IsAssignableFrom<Permanent>(card).Counters.Count(CounterType.PlusOnePlusOne));
        Assert.All(sources, source => Assert.True(source.IsTapped));
    }

    [Fact]
    public async Task ASpellCopyCarriesBothKickersOntoTheBattlefield()
    {
        using var game = new TestGame();
        const string name = "Copied Kicker Fixture";
        var definition = CardDefinition.Creature(name, "{1}", 2, 2)
            .WithAbility(new KickerDef("{U}")).WithAbility(new KickerDef("{R}"))
            .WithAbility(new KickedEntryCountersDef(1, "Flying", name) { KickerIndex = 0 })
            .WithAbility(new KickedEntryCountersDef(2, "Haste", name) { KickerIndex = 1 }).Build();
        var card = (Card)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        var copy = await KickedConditionGame.Enter(game, game.Alice, card, copyController: game.Bob,
            condition: new ConditionDef.SourceWasKicked(name) { ExactCount = 2 });

        Assert.Equal(2, copy.TimesKicked);
        Assert.Equal(3, copy.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.True(copy.HasEffectiveKeyword("Flying"));
        Assert.True(copy.HasEffectiveKeyword("Haste"));
        Assert.Equal(ZoneType.Graveyard, card.Zone);
    }

    // The family proof games run this through the same offer and payment as the cast fixtures.
    internal static async Task PayPrintedKickers(TestGame game, Card card, KickerChoices choices, Player? caster = null)
    {
        caster ??= game.Alice;
        game.AddMana(caster, card.ManaCost);
        var life = caster.LifeTotal;
        ICard? returned = null;
        for (var index = 0; index < card.PrintedKickers.Length; index++)
        {
            var times = choices.At(index);
            if (times == 0) continue;
            foreach (var part in card.PrintedKickers[index].Costs)
                switch (part)
                {
                    case CostDef.Mana mana:
                        for (var i = 0; i < times; i++) game.AddMana(caster, mana.Cost);
                        break;
                    case CostDef.Life cost:
                        life -= cost.Amount;
                        break;
                    case CostDef.ReturnPermanents:
                        returned = game.Place(caster, "Grizzly Bears");
                        break;
                    default:
                        throw new InvalidOperationException($"Arrange {part} for this kicker's game.");
                }
        }

        var repeatable = card.PrintedKickers is [{ Repeatable: true }];
        if (repeatable && choices.Total > 0) game.Script(caster).QueueX(choices.Total);
        var way = Assert.Single(CastOptions.Candidates(caster, game.Context(caster)),
            option => option.Card == card && KickerChoices.Of(option.Additional) == (repeatable ? default : choices));
        Assert.Contains(way.Id, Offers(game, card, caster));
        Assert.True(await game.ActAsync(caster,
            new PriorityAction.CastSpell(card, [], AlternativeCost: way.Alternative, AdditionalCosts: way.Additional)));
        Assert.Equal(choices, Assert.IsType<Spell>(game.Services.Stack.Top).Kicks);
        Assert.True(caster.ManaPool.IsEmpty);
        Assert.Equal(life, caster.LifeTotal);
        if (returned is not null) Assert.Equal(ZoneType.Hand, returned.Zone);
    }

    private static string[] Offers(TestGame game, ICard card, Player? caster = null) =>
        PriorityLegalActions.Build(game.Context(caster ?? game.Alice)).CastOptions!
            .Where(option => option.CardInstanceId == card.InstanceId).Select(option => option.Id).ToArray();

    private static async Task Cast(TestGame game, ICard card, string id)
    {
        var way = Assert.Single(CastOptions.Candidates(game.Alice, game.Context(game.Alice)),
            option => option.Card == card && option.Id == id);
        Assert.True(await game.ActAsync(game.Alice,
            new PriorityAction.CastSpell(card, [], AlternativeCost: way.Alternative, AdditionalCosts: way.Additional)));
    }
}
