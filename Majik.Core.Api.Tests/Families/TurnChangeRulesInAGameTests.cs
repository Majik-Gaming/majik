using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Turn-change spells against the rules they rest on, in real games (CR 611.2c, 608.2b, 702.11b, 702.12b, 704.5f,
/// 514.2, 400.7, 800.4a). What each pool card does is played by the turn-change row's games.</summary>
[Trait("Category", "Guard")]
public sealed class TurnChangeRulesInAGameTests
{
    private static TestGame Table(int seats)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Forest", 20).ToArray());
        var game = new TestGame(deck, deck, seats > 2 ? deck : null, dave: seats > 3 ? deck : null);
        game.SetTurn(game.Alice);
        return game;
    }

    private static Permanent On(TestGame game, Player player, string name)
    {
        var permanent = (Permanent)game.Place(player, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }

    private static async Task Cast(TestGame game, Player player, string name, params object[] targets)
    {
        var card = game.Place(player, name, ZoneType.Hand);
        game.AddMana(player, "{W}{W}{W}{U}{U}{U}{B}{B}{B}{R}{R}{R}{G}{G}{G}{C}{C}{C}{C}{C}{C}");
        (await game.CastAsync(player, card, targets)).Should().BeTrue($"{name} is cast");
    }

    private static async Task Resolved(TestGame game, Player player, string name, params object[] targets)
    {
        await Cast(game, player, name, targets);
        await game.ResolveAsync();
    }

    private static bool Protected(Permanent permanent) =>
        permanent.HasEffectiveKeyword("Hexproof") && permanent.HasEffectiveKeyword("Indestructible");

    private static bool There(Permanent permanent) => permanent.Zone == ZoneType.Battlefield;

    [Fact]
    public async Task AKeywordUntilEndOfTurnCanTargetAHistoricCreature()
    {
        using var game = Table(2);
        const string text = "Target historic creature gains flying until end of turn.";
        var row = new CardEntity
        {
            Name = "Turn Fixture", TypeLine = "Instant", Layout = "normal", ManaCost = "{G}", OracleText = text,
        };
        var family = InstructionSpellInAGameTests.Family;
        var reading = family.Read(row, text);
        reading.Should().NotBeNull();
        var spell = family.DefineSpell(reading!)!;
        var definition = CardDefinition.Instant(row.Name, "{G}")
            .Spell(targets => targets.Target(Assert.Single(spell.Targets)), spell.Effect);
        var card = game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice), ZoneType.Hand);
        var legend = On(game, game.Alice, "Isamaru, Hound of Konda");
        var ordinary = On(game, game.Alice, "Grizzly Bears");

        await CannotBeCounteredGames.Cast(game, game.Alice, card, "{G}", legend);
        await game.ResolveAsync();

        legend.HasEffectiveKeyword("Flying").Should().BeTrue();
        ordinary.HasEffectiveKeyword("Flying").Should().BeFalse();
        await game.RunTurnAsync(game.Alice);
        legend.HasEffectiveKeyword("Flying").Should().BeFalse();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HeroicInterventionKeepsItsCastersPermanentsAndNoOthers(int seats)
    {
        using var game = Table(seats);
        var mine = new[] { "Hill Giant", "Sol Ring", "Glorious Anthem", "Forest" }.Select(n => On(game, game.Alice, n)).ToList();
        var theirs = game.Players.Where(p => p != game.Alice).Select(p => On(game, p, "Hill Giant")).ToList();

        await Resolved(game, game.Alice, "Heroic Intervention");
        var late = On(game, game.Alice, "Grizzly Bears");

        mine.Should().OnlyContain(p => Protected(p), "CR 110.1: every permanent of its controller");
        theirs.Should().OnlyContain(p => !p.HasEffectiveKeyword("Hexproof") && !p.HasEffectiveKeyword("Indestructible"));
        Protected(late).Should().BeFalse("CR 611.2c: the group was fixed as the spell resolved");

        await Resolved(game, game.Alice, "Day of Judgment");

        There(mine[0]).Should().BeTrue("CR 702.12b");
        There(late).Should().BeFalse();
        theirs.Should().OnlyContain(p => !There(p));

        await game.RunTurnAsync(game.Alice);

        mine.Should().OnlyContain(p => !p.HasEffectiveKeyword("Hexproof") && !p.HasEffectiveKeyword("Indestructible"),
            "CR 514.2");
    }

    [Fact]
    public async Task HeroicInterventionInAnswerLeavesARemovalSpellWithNoLegalTarget()
    {
        using var game = Table(2);
        var giant = On(game, game.Alice, "Hill Giant");
        await Cast(game, game.Bob, "Murder", giant);

        await Cast(game, game.Alice, "Heroic Intervention");
        await game.ResolveAsync();

        There(giant).Should().BeTrue("CR 702.11b, 608.2b");
    }

    [Fact]
    public async Task ABlinkedPermanentIsANewObjectWithNeither()
    {
        using var game = Table(2);
        var giant = On(game, game.Alice, "Hill Giant");
        await Resolved(game, game.Alice, "Heroic Intervention");

        await Resolved(game, game.Alice, "Cloudshift", giant);

        var back = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.Name == "Hill Giant");
        back.HasEffectiveKeyword("Hexproof").Should().BeFalse("CR 400.7");
        back.HasEffectiveKeyword("Indestructible").Should().BeFalse("CR 400.7");
    }

    [Fact]
    public async Task AChangedCreatureKeepsItsChangeUnderAnotherPlayersControl()
    {
        using var game = Table(2);
        var giant = On(game, game.Alice, "Hill Giant");
        await Resolved(game, game.Alice, "Preposterous Proportions");

        using (game.Game.EnterScope()) giant.ChangeController(game.Bob);

        giant.Controller.Should().BeSameAs(game.Bob);
        giant.GetEffectivePower().Should().Be(13, "CR 611.2c: the set was fixed as the spell resolved");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task UpToTwoTargetsChangesExactlyThoseChosen(int chosen)
    {
        using var game = Table(2);
        var creatures = new[] { On(game, game.Alice, "Hill Giant"), On(game, game.Alice, "Grizzly Bears") };
        var card = game.Place(game.Alice, "Dauntless Onslaught", ZoneType.Hand);
        game.AddMana(game.Alice, "{W}{C}{C}");
        game.Script(game.Alice).QueueTargets(creatures.Take(chosen).Cast<object>().ToArray());

        (await game.CastAsync(game.Alice, card)).Should().BeTrue("CR 601.2c, 115.6");
        await game.ResolveAsync();

        creatures.Select(c => c.GetEffectivePower()).Should().Equal(chosen > 0 ? 5 : 3, chosen > 1 ? 4 : 2);
    }

    [Fact]
    public async Task OneTargetGoneLeavesTheOtherChanged()
    {
        using var game = Table(2);
        var giant = On(game, game.Alice, "Hill Giant");
        var bears = On(game, game.Alice, "Grizzly Bears");
        var card = game.Place(game.Alice, "Dauntless Onslaught", ZoneType.Hand);
        game.AddMana(game.Alice, "{W}{C}{C}");
        game.Script(game.Alice).QueueTargets(new object[] { giant, bears });
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();

        await Cast(game, game.Bob, "Murder", giant);
        await game.ResolveAsync();

        bears.GetEffectivePower().Should().Be(4, "CR 608.2b");
    }

    [Fact]
    public async Task DamageAndTheChangeThatOutlastedItEndInTheSameCleanup()
    {
        using var game = Table(2);
        var giant = On(game, game.Alice, "Hill Giant");
        await Resolved(game, game.Alice, "Preposterous Proportions");
        await Resolved(game, game.Alice, "Lightning Bolt", giant);
        There(giant).Should().BeTrue("3 damage on a 13/13");

        await game.RunTurnAsync(game.Alice);

        There(giant).Should().BeTrue("CR 514.2: damage is removed as the pump ends");
        giant.GetEffectiveToughness().Should().Be(3);
    }

    [Fact]
    public async Task ShrinkingKillsAllAtOnceAndIndestructibilityDoesNotHelp()
    {
        using var game = Table(2);
        var mine = On(game, game.Alice, "Grizzly Bears");
        var theirs = On(game, game.Bob, "Grizzly Bears");
        var big = On(game, game.Bob, "Hill Giant");
        await Resolved(game, game.Alice, "Heroic Intervention");

        await Resolved(game, game.Alice, "Infest");

        There(mine).Should().BeFalse("CR 704.5f: indestructible does not save from toughness 0");
        There(theirs).Should().BeFalse();
        big.GetEffectiveToughness().Should().Be(1);
    }

    [Fact]
    public async Task AKeywordGainedAfterLosingAllAbilitiesStays()
    {
        using var game = Table(2);
        var giant = On(game, game.Alice, "Hill Giant");
        On(game, game.Bob, "Dress Down");

        await Resolved(game, game.Alice, "Heroic Intervention");

        Protected(giant).Should().BeTrue("CR 613.1f, 613.7: the grant is later");
    }

    [Fact]
    public async Task AGroupChangeStaysWhenItsCasterLeaves()
    {
        using var game = Table(4);
        var giant = On(game, game.Bob, "Hill Giant");
        await Resolved(game, game.Alice, "Magnify");

        using (game.Game.EnterScope()) game.Game.Leave(game.Alice, LeaveReason.Conceded);

        giant.GetEffectivePower().Should().Be(4, "CR 800.4a ends control-changing effects only");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HeroicInterventionInAnswerToASweeperSavesItsCastersPermanentsOnly(int seats)
    {
        using var game = Table(seats);
        var creatures = game.Players.Select(p => On(game, p, "Hill Giant")).ToList();
        game.SetTurn(game.Bob);
        await Cast(game, game.Bob, "Day of Judgment");

        await Cast(game, game.Alice, "Heroic Intervention");
        await game.ResolveAsync();

        creatures.Where(There).Should().Equal([creatures[0]], "CR 702.12b, 611.2c");
        await game.RunTurnAsync(game.Bob);
        Protected(creatures[0]).Should().BeFalse("CR 514.2: the cleanup of any player's turn ends it");
    }

    [Fact]
    public async Task ASpellWithEveryTargetGoneDoesNothing()
    {
        using var game = Table(2);
        var giant = On(game, game.Alice, "Hill Giant");
        var bears = On(game, game.Alice, "Grizzly Bears");
        var spell = game.Place(game.Alice, "Symbiosis", ZoneType.Hand);
        game.AddMana(game.Alice, "{1}{G}");
        game.Script(game.Alice).QueueTargets([giant, bears]);
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();

        await Cast(game, game.Bob, "Murder", giant);
        await Cast(game, game.Bob, "Murder", bears);
        await game.ResolveAsync();
        var late = On(game, game.Alice, "Hill Giant");

        spell.Zone.Should().Be(ZoneType.Graveyard);
        late.GetEffectivePower().Should().Be(3);
        game.Services.Stack.GetAll().Should().BeEmpty("CR 608.2b");
    }

    [Fact]
    public async Task ATargetThatChangedControllersIsIllegalForYouControl()
    {
        using var game = Table(2);
        var giant = On(game, game.Alice, "Hill Giant");
        await Cast(game, game.Alice, "Ranger's Guile", giant);

        using (game.Game.EnterScope()) giant.ChangeController(game.Bob);
        await game.ResolveAsync();

        giant.GetEffectivePower().Should().Be(3, "CR 608.2b: \"you control\" is asked again on resolution");
        giant.HasEffectiveKeyword("Hexproof").Should().BeFalse("CR 608.2b");
    }

    [Fact]
    public async Task AKeywordGainedBeforeLosingAllAbilitiesIsLost()
    {
        using var game = Table(2);
        var giant = On(game, game.Alice, "Hill Giant");
        await Resolved(game, game.Alice, "Preposterous Proportions");
        giant.HasEffectiveKeyword("Vigilance").Should().BeTrue();

        On(game, game.Bob, "Dress Down");

        giant.HasEffectiveKeyword("Vigilance").Should().BeFalse("CR 613.7: the loss is later");
        giant.GetEffectivePower().Should().Be(13, "its size is no ability");
    }

    [Fact]
    public async Task AForkWithTheSpellWaitingResolvesAsTheGameDoes()
    {
        using var game = Table(4);
        var mine = On(game, game.Alice, "Hill Giant");
        var theirs = On(game, game.Bob, "Hill Giant");
        await Cast(game, game.Alice, "Titanic Ultimatum");
        static SandboxGame Forked(Majik.Core.Game.Game of) =>
            SandboxGame.From(of.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
                of.Services.Stack, of.Services.TurnState, EmbeddedCardRepository.Shared);

        var waiting = Forked(game.Game);
        foreach (var fork in new[] { Forked(waiting.Game), waiting })
        {
            using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
            Changed((Permanent)fork.State.CardMap[mine.InstanceId]).Should().BeTrue();
            Changed((Permanent)fork.State.CardMap[theirs.InstanceId]).Should().BeFalse();
        }

        Changed(mine).Should().BeFalse("a fork leaves the game alone");
        await game.ResolveAsync();
        Changed(mine).Should().BeTrue();
        var after = Forked(game.Game);
        Changed((Permanent)after.State.CardMap[mine.InstanceId]).Should().BeTrue();

        static bool Changed(Permanent p) => p.GetEffectivePower() == 8 && p.GetEffectiveToughness() == 8
            && p.HasEffectiveKeyword("First strike") && p.HasEffectiveKeyword("Trample") && p.HasEffectiveKeyword("Lifelink");
    }

    [Fact]
    public async Task MephiticVaporsShrinksEveryCreatureThenSurveils()
    {
        using var game = Table(4);
        var small = game.Players.Select(p => On(game, p, "Memnite")).ToList();
        var bears = On(game, game.Bob, "Grizzly Bears");
        var top = game.Alice.Zones.Library.CardsView.Take(2).ToList();
        game.Script(game.Alice).QueueSurveilDecision(new([top[1]], [top[0]]));

        await Resolved(game, game.Alice, "Mephitic Vapors");

        small.Should().OnlyContain(p => !There(p), "CR 704.5f");
        bears.GetEffectiveToughness().Should().Be(1);
        top[1].Zone.Should().Be(ZoneType.Graveyard, "CR 701.25a");
        game.Alice.Zones.Library.CardsView.First().Should().BeSameAs(top[0]);
    }

    // The shapes the row does not read, and a word too many.
    [Theory]
    [InlineData("Another target creature gets +2/+2 until end of turn.")]
    [InlineData("Creatures your opponents control get -1/-1 until end of turn.")]
    [InlineData("Target creature gets +X/+X until end of turn.")]
    [InlineData("Any number of target creatures each get +1/+1 until end of turn.")]
    [InlineData("Target creature has base power and toughness 1/1 until end of turn.")]
    [InlineData("Target creature gains protection from the color of your choice until end of turn.")]
    [InlineData("Creatures you control get +1/+1 until end of turn. Untap them.")]
    [InlineData("Creatures you control get +1/+1 until end of turn twice.")]
    [InlineData("Creatures you control gain banding until end of turn.")]
    public void ARefusedShapeIsNotReadByTheRow(string text)
    {
        var card = new CardEntity { Name = "Turn Fixture", TypeLine = "Instant", Layout = "normal", ManaCost = "{G}", OracleText = text };

        InstructionSpellInAGameTests.Family.Read(card, text)?.Parameters.Should().NotStartWith("turn-change;");
    }
}
