using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using SpellOnStack = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class KickedEntryCountersInAGameTests
{
    [Fact]
    public async Task ATaxIsAddedOnceToTheTotalWithItsKicker()
    {
        using var game = new TestGame();
        game.Place(game.Bob, "Sphere of Resistance");
        var card = (Card)game.Place(game.Alice, "Academy Drake", ZoneType.Hand);
        var kicker = Assert.IsType<KickerAdditionalCost>(PrintedCastCosts.Kicker(card));
        game.AddMana(game.Alice, "UUUUUUU");
        Assert.False(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AdditionalCosts: [kicker])));
        game.AddMana(game.Alice, "U");
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AdditionalCosts: [kicker])));
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task AReductionComesOffTheTotalWithItsKicker()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Emerald Medallion");
        var card = (Card)game.Place(game.Alice, "Baloth Gorger", ZoneType.Hand);
        var kicker = Assert.IsType<KickerAdditionalCost>(PrintedCastCosts.Kicker(card));
        game.AddMana(game.Alice, "GGGGGGG");
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AdditionalCosts: [kicker])));
        game.Alice.ManaPool.IsEmpty.Should().BeTrue("2 + 4 - 1 generic and GG");
    }

    // CR 118.9d: an additional cost is still paid when the mana cost is not. Cascade casts the card for free.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task TheKickerCanStillBePaidWhenTheSpellIsCastForFree(int way)
    {
        using var game = new TestGame();
        var titan = (Card)game.Place(game.Alice, "Kavu Titan", ZoneType.Library);
        var elf = game.Place(game.Alice, "Bloodbraid Elf", ZoneType.Hand);
        game.AddMana(game.Alice, "2RG");
        game.AddMana(game.Alice, "2G");
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueMode(way);
        Assert.True(await game.CastAsync(game.Alice, elf));
        await game.ResolveAsync();

        var body = Assert.IsAssignableFrom<Creature>(titan);
        body.Zone.Should().Be(ZoneType.Battlefield);
        body.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(way == 1 ? 3 : 0);
        game.Alice.ManaPool.Total.Should().Be(way == 1 ? 0 : 3);
    }

    [Theory]
    [InlineData("Benalish Lancer", "4WW", "4WR")]
    [InlineData("Duskwalker", "3BB", "3BR")]
    [InlineData("Shalai's Acolyte", "4W1G", "4W1W")]
    public async Task AColouredKickerNeedsItsColour(string name, string enough, string short_)
    {
        foreach (var (mana, offered) in new[] { (short_, false), (enough, true) })
        {
            using var game = new TestGame();
            var card = (Card)game.Place(game.Alice, name, ZoneType.Hand);
            var kicker = Assert.IsType<KickerAdditionalCost>(PrintedCastCosts.Kicker(card));
            game.AddMana(game.Alice, mana);
            Offered(game, card).Should().Be(offered, name);
            (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AdditionalCosts: [kicker])))
                .Should().Be(offered, name);
        }
    }

    [Fact]
    public async Task APermanentPutOntoTheBattlefieldOrBlinkedWasNotKicked()
    {
        using var game = new TestGame();
        IsPrinted(Assert.IsAssignableFrom<Creature>(game.Enter(game.Alice, "Kavu Titan")));

        var kicked = await Kicked(game, "Kavu Titan");
        var before = kicked.Ref;
        var blink = game.Place(game.Alice, "Cloudshift", ZoneType.Hand);
        game.AddMana(game.Alice, "W");
        Assert.True(await game.CastAsync(game.Alice, blink, kicked));
        await game.ResolveAsync();
        kicked.Ref.Should().NotBe(before);
        IsPrinted(kicked);

        var reanimated = await Kicked(game, "Kavu Titan");
        game.Leave(reanimated, ZoneType.Graveyard);
        game.Services.Zones.MoveCard(reanimated, ZoneType.Graveyard, ZoneType.Battlefield, game.Alice);
        IsPrinted(reanimated);
    }

    // CR 707.10 and 608.3f: the copy of a kicked spell is kicked. CR 707.2: a copy of the permanent is not.
    [Fact]
    public async Task ACopyOfTheSpellIsKickedAndACopyOfThePermanentIsNot()
    {
        using var game = new TestGame();
        var card = (Card)game.Place(game.Alice, "Kavu Titan", ZoneType.Hand);
        var spell = await Cast(game, game.Alice, card, kicked: true);
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, spell, game.Bob);
        await game.ResolveAsync();

        var token = Assert.IsAssignableFrom<Creature>(Assert.Single(game.Bob.Zones.Battlefield.CardsView));
        token.IsToken.Should().BeTrue();
        token.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(3);
        token.HasEffectiveKeyword("Trample").Should().BeTrue();

        var copy = Assert.IsAssignableFrom<Creature>(Assert.Single(
            TokenFactory.CreateCopies((Permanent)card, game.Alice, 1, game.Services.Zones)));
        IsPrinted(copy);
    }

    [Theory]
    [InlineData("Doubling Season", 4)]
    [InlineData("Hardened Scales", 3)]
    public async Task ReplacementsOfCountersApplyToTheEntry(string replacement, int counters)
    {
        using var game = new TestGame();
        game.Place(game.Alice, replacement);
        var drake = await Kicked(game, "Academy Drake");
        drake.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(counters);
    }

    [Fact]
    public async Task TheKeywordStaysWithAControlChangeAndGoesWithTheAbilities()
    {
        using var game = new TestGame();
        var titan = await Kicked(game, "Kavu Titan");
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "2R");
        (await game.CastAsync(game.Bob, game.Place(game.Bob, "Act of Treason", ZoneType.Hand), titan)).Should().BeTrue();
        await game.ResolveAsync();
        titan.Controller.Should().BeSameAs(game.Bob);
        titan.HasEffectiveKeyword("Trample").Should().BeTrue();
        titan.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(3);

        var dressDown = game.Place(game.Bob, "Dress Down", ZoneType.Hand);
        game.AddMana(game.Bob, "1U");
        Assert.True(await game.CastAsync(game.Bob, dressDown));
        await game.ResolveAsync();
        titan.HasEffectiveKeyword("Trample").Should().BeFalse("CR 613.1f: it lost all abilities");
        (titan.GetEffectivePower(), titan.GetEffectiveToughness()).Should().Be((5, 5));
    }

    [Fact]
    public async Task ACounteredSpellCastAgainWithoutKickerIsNotKicked()
    {
        using var game = new TestGame();
        var card = (Card)game.Place(game.Alice, "Kavu Titan", ZoneType.Hand);
        await Cast(game, game.Alice, card, kicked: true);
        var counter = game.Place(game.Bob, "Counterspell", ZoneType.Hand);
        game.AddMana(game.Bob, "UU");
        Assert.True(await game.CastAsync(game.Bob, counter, game.Services.Stack.Top!));
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Graveyard);
        card.WasKicked.Should().BeFalse();

        game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Hand);
        await Cast(game, game.Alice, card, kicked: false);
        await game.ResolveAsync();
        IsPrinted(Assert.IsAssignableFrom<Creature>(card));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AConcessionWithTheKickedSpellOnTheStack(bool casterLeaves)
    {
        using var game = new TestGame(bob: new(), carol: new(), dave: new());
        var card = (Card)game.Place(game.Alice, "Kavu Titan", ZoneType.Hand);
        await Cast(game, game.Alice, card, kicked: true);
        var leaving = game.Game.ConcedeWhenNextChecked(casterLeaves ? game.Alice : game.Carol);
        await game.ResolveAsync();
        await leaving;

        if (casterLeaves)
        {
            // CR 800.4a: the leaving player's spell leaves with them.
            card.Zone.Should().NotBe(ZoneType.Battlefield);
            game.Services.Stack.IsEmpty.Should().BeTrue();
        }
        else
        {
            Assert.IsAssignableFrom<Creature>(card).Counters.Count(CounterType.PlusOnePlusOne).Should().Be(3);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AForkCarriesTheKickOnTheStackAndAfterItResolved(bool resolved)
    {
        using var game = new TestGame(bob: new(), carol: new(), dave: new());
        game.SetTurn(game.Alice);
        var card = (Card)game.Place(game.Alice, "Kavu Titan", ZoneType.Hand);
        await Cast(game, game.Alice, card, kicked: true);
        if (resolved) await game.ResolveAsync();

        var fork = SandboxGame.From(game.Game.Players, new GameRandom(70233), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        Assert.True(fork.State.IsComplete);
        using var scope = fork.Driver.Open();
        fork.Driver.SetPosition(fork.Game.Players[0], 1, StepStateType.PreCombatMain);
        if (!resolved)
        {
            Assert.True(Assert.IsType<SpellOnStack>(fork.Game.Services.Stack.Top).WasKicked);
            await fork.Driver.PriorityRoundAsync();
        }

        var titan = Assert.IsAssignableFrom<Creature>(fork.State.CardMap[card.InstanceId]);
        titan.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(3);
        titan.HasEffectiveKeyword("Trample").Should().BeTrue();
    }

    [Theory]
    [InlineData("Multikicker {2}", "If this creature was kicked, it enters with a +1/+1 counter on it.", true)]
    [InlineData("Kicker {2} and/or {B}", "If this creature was kicked, it enters with a +1/+1 counter on it.", true)]
    [InlineData("Kicker—Sacrifice a land.", "If this creature was kicked, it enters with a +1/+1 counter on it.", true)]
    [InlineData("Kicker {X}", "If this creature was kicked, it enters with a +1/+1 counter on it.", false)]
    [InlineData("", "If this creature was kicked, it enters with a +1/+1 counter on it.", false)]
    [InlineData("Kicker {2}", "If this creature was kicked, it enters with a +1/+1 counter on it for each time it was kicked.", false)]
    [InlineData("Kicker {2}", "If this creature was kicked, it enters with two +1/+1 counters on it and with \"This creature can't block.\"", false)]
    [InlineData("Kicker {2}", "If this creature was kicked, it enters with two +1/+1 counters on it and with vigilance.", false)]
    [InlineData("Kicker {2}", "If this creature was kicked, it enters with two charge counters on it.", false)]
    [InlineData("Kicker {2}", "If another creature was kicked, it enters with two +1/+1 counters on it.", false)]
    [InlineData("Kicker {2}", "If this creature was kicked, it enters with one +1/+1 counter on it.", false)]
    public void OnlySupportedKickerAndEntryShapesAreRead(string kicker, string line, bool recognized)
    {
        var row = new CardEntity
        {
            Name = "Near Miss", TypeLine = "Creature — Beast", Layout = "normal",
            ManaCost = "{G}", Power = "1", Toughness = "1", OracleText = $"{kicker}\n{line}".TrimStart('\n'),
        };
        (new KickedEntryCountersFamily().Read(row, line) is not null).Should().Be(recognized);
        (DefinitionGenerator.Generate(row).Card is not null).Should().Be(recognized);
    }

    [Fact]
    public void ACountOfKicksUsesTheSharedEntryAmount()
    {
        const string line = "This creature enters with a +1/+1 counter on it for each time it was kicked.";
        var row = new CardEntity
        {
            Name = "Counted Kicker Fixture", TypeLine = "Creature — Beast", Layout = "normal",
            ManaCost = "{G}", Power = "1", Toughness = "1", OracleText = $"Kicker {{2}}\n{line}",
        };
        new KickedEntryCountersFamily().Read(row, line).Should().BeNull();
        new OwnEntryCountersFamily().Read(row, line).Should().NotBeNull();
    }

    [Theory]
    [InlineData("Equipped creature has \"Kicker {2}\"")]
    [InlineData("Creatures you control have \"Kicker {2}\"")]
    public void AGrantedOrQuotedKickerIsNotTheCardsOwn(string line)
    {
        var row = new CardEntity { Name = "Near Miss", TypeLine = "Creature — Beast", Layout = "normal", OracleText = line };
        new KickerKeywordFamily().Read(row, line).Should().BeNull();
    }
}
