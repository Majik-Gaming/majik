using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(OrderedCreatureDrawHandPumpFamily.FamilyName)]
public sealed class OrderedCreatureDrawHandPumpInAGameTests
{
    private const string Avalanche = "Become the Avalanche";
    private const string Draw = "Draw a card for each creature you control with power 4 or greater.";
    private const string Pump = "Then creatures you control get +X/+X until end of turn, where X is the number of cards in your hand.";
    private const string Paragraph = Draw + " " + Pump;
    private const string Cost = "4GG";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => card.Name == Avalanche;

    [Fact]
    public void TheWholeSpellReadsAndWritesTheTwoOrderedEffects()
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Avalanche)!;
        var family = new OrderedCreatureDrawHandPumpFamily();
        var reading = family.Read(card, Paragraph);
        reading.Should().NotBeNull();
        family.TryRender(reading!).Should().Be(Paragraph);
        family.Uncite(family.Cite(reading!), card).Should().Be(reading);

        var spell = family.DefineSpell(reading!)!;
        spell.Targets.Should().BeEmpty();
        var steps = Assert.IsType<EffectDef.Sequence>(spell.Effect).Steps;
        steps.Should().HaveCount(2);
        Assert.IsType<QuantityDef.CountOf>(Assert.IsType<EffectDef.Draw>(steps[0]).Count);
        var bound = Assert.IsType<EffectDef.WhereX>(steps[1]);
        Assert.IsType<QuantityDef.HandSize>(bound.Amount);
        var pump = Assert.IsType<EffectDef.ModifyPt>(bound.Then);
        pump.Power.Should().Be(QuantityDef.AnnouncedX);
        pump.Toughness.Should().Be(pump.Power);

        var writer = (IAbilitySourceWriter)family;
        writer.TryWriteSpell(spell, Avalanche)!.Value.Call.Should().Contain("new QuantityDef.HandSize()");
        writer.TryWriteSpell(new SpellDef(default, new EffectDef.Sequence(Seq.Of(steps[1], steps[0]))), Avalanche)
            .Should().BeNull();
    }

    [Theory]
    [InlineData(Draw)]
    [InlineData(Pump)]
    [InlineData(Draw + "\n" + Pump)]
    [InlineData("Choose one —\n• " + Paragraph + "\n• Draw a card.")]
    [InlineData("Station\n7+ | " + Paragraph)]
    [InlineData("Target creature gains “" + Paragraph + "”")]
    [InlineData("Ferocious — {2}{G/U}{G/U}: " + Draw)]
    [InlineData(Draw + " Then target creature gets +X/+X until end of turn, where X is the number of cards in your hand.")]
    [InlineData(Draw + " Then creatures you control get +X/+X until end of turn, where X is the number of cards in an opponent's hand.")]
    public void RelatedOrScopedTextHasNoReading(string oracle)
    {
        var card = new CardEntity { Name = "Fixture", TypeLine = "Sorcery", Layout = "normal", OracleText = oracle };
        var family = new OrderedCreatureDrawHandPumpFamily();
        foreach (var line in PrintedLines.Of(card))
            family.Read(card, line.RecordText).Should().BeNull();
        family.Read(card, Paragraph).Should().BeNull();
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheResolvedDrawsDetermineTheFixedBonusForTheWholeTeam(int seats, bool replaceFirst)
    {
        var seat = new TestSeat(Deck: ["Forest", "Grizzly Bears", "Giant Growth", "Forest"], Commanders: ["Ghalta, Primal Hunger"]);
        var extra = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra, format: GameFormat.Commander, playersGame: true);
        var caster = game.Players[^1];
        var opponent = game.Alice;
        game.SetTurn(caster);
        var qualifying = ScenarioKit.Steal(game, opponent, caster, "Centaur Courser");
        var large = (Permanent)game.Place(caster, "Spined Wurm");
        var small = (Permanent)game.Place(caster, "Gladecover Scout");
        var land = (Permanent)game.Place(caster, "Mutavault");
        CountersService.Add(land, CounterType.PlusOnePlusOne, 4);
        var theirWurm = (Permanent)game.Place(opponent, "Spined Wurm");
        var gainedDuringDraw = (Permanent)game.Place(opponent, "Spined Wurm");
        var held = game.Place(caster, "Forest", ZoneType.Hand);
        var opponentHand = opponent.Zones.Hand.Count;
        var library = caster.Zones.Library.GetCards().ToArray();
        var draws = game.Record<CardDrawnEvent>();
        var powersDuringDraws = new List<int>();
        game.Services.EventBus.Subscribe<CardDrawnEvent>(draw =>
        {
            if (draw.Player == caster) powersDuringDraws.Add(small.GetEffectivePower());
        });

        var spell = await ScenarioKit.Cast(game, caster, Avalanche, Cost);
        CountersService.Add(qualifying, CounterType.PlusOnePlusOne, 1);
        var replacements = 0;
        if (replaceFirst)
        {
            game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
                (intent, _) => intent.Player == caster,
                (_, _) =>
                {
                    replacements++;
                    game.Services.Effects.Register(ControlEffects.Gain(gainedDuringDraw, caster));
                    return null;
                }, oneShot: true));
        }
        await game.ResolveAsync();

        spell.Zone.Should().Be(ZoneType.Graveyard);
        var drawn = replaceFirst ? 1 : 2;
        var bonus = 1 + drawn;
        replacements.Should().Be(replaceFirst ? 1 : 0);
        draws.Select(draw => draw.Card).Should().Equal(library.Take(drawn));
        draws.Should().OnlyContain(draw => draw.Player == caster);
        powersDuringDraws.Should().Equal(Enumerable.Repeat(1, drawn));
        caster.Zones.Hand.GetCards().Should().Equal(new[] { held }.Cast<ICard>().Concat(library.Take(drawn)));
        caster.Zones.Library.GetCards().Should().Equal(library.Skip(drawn));
        opponent.Zones.Hand.Count.Should().Be(opponentHand);
        AssertStats(qualifying, 4 + bonus, 4 + bonus);
        AssertStats(large, 5 + bonus, 4 + bonus);
        AssertStats(small, 1 + bonus, 1 + bonus);
        AssertStats(theirWurm, 5, 4);
        AssertStats(gainedDuringDraw, replaceFirst ? 5 + bonus : 5, replaceFirst ? 4 + bonus : 4);

        game.Services.Effects.Register(ControlEffects.Gain(small, opponent));
        var later = (Permanent)game.Place(caster, "Grizzly Bears");
        game.Place(caster, "Forest", ZoneType.Hand);
        game.AddMana(caster, "1");
        (await game.ActivateAsync(caster, land.Abilities.OfType<IActivatedAbility>().Single(ability => ability is not IManaAbility))).Should().BeTrue();
        await game.ResolveAsync();

        small.Controller.Should().BeSameAs(opponent);
        AssertStats(small, 1 + bonus, 1 + bonus);
        AssertStats(large, 5 + bonus, 4 + bonus);
        AssertStats(later, 2, 2);
        AssertStats(land, 6, 6);
        game.Script(caster).QueuePriorityAt(StepStateType.End, _ =>
        {
            AssertStats(small, 1 + bonus, 1 + bonus);
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(caster);
        AssertStats(small, 1, 1);
        AssertStats(large, 5, 4);
        AssertStats(qualifying, 4, 4);
    }

    [Fact]
    public async Task NoQualifyingCreatureStillLeavesAHandSizeBoost()
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library));
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        var draws = game.Record<CardDrawnEvent>();
        await ScenarioKit.Cast(game, game.Alice, Avalanche, Cost);
        await game.ResolveAsync();

        draws.Should().BeEmpty();
        AssertStats(bear, 4, 4);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EachSpellMeasuresItsOwnControllerAndBoardInResolutionOrder(bool sameController)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seat);
        var caster = game.Alice;
        var third = game.Carol;
        var small = (Permanent)game.Place(caster, "Grizzly Bears");
        var large = (Permanent)game.Place(caster, "Spined Wurm");
        var theirSmall = (Permanent)game.Place(third, "Grizzly Bears");
        game.Place(third, "Spined Wurm");
        game.Place(third, "Spined Wurm");
        game.Place(caster, "Forest", ZoneType.Hand);
        game.Place(third, "Forest", ZoneType.Hand);
        game.Place(third, "Forest", ZoneType.Hand);
        var drawn = game.Record<CardDrawnEvent>();
        var copier = sameController ? caster : third;

        await ScenarioKit.CastAndCopy(game, caster, copier, Avalanche, Cost);

        // An own copy raises the bear to 4 before the original counts creatures.
        drawn.Select(draw => draw.Player).Should().Equal(sameController ? [caster, caster, caster] : [third, third, caster]);
        caster.Zones.Hand.Count.Should().Be(sameController ? 4 : 2);
        third.Zones.Hand.Count.Should().Be(sameController ? 2 : 4);
        AssertStats(small, sameController ? 8 : 4, sameController ? 8 : 4);
        AssertStats(large, sameController ? 11 : 7, sameController ? 10 : 6);
        AssertStats(theirSmall, sameController ? 2 : 6, sameController ? 2 : 6);
    }

    [Fact]
    public async Task AWaitingSpellForkDrawsAndPumpsIndependently()
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library));
        var small = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Spined Wurm");
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        await ScenarioKit.Cast(game, game.Alice, Avalanche, Cost);

        var fork = Fork(game.Game);
        fork.State.IsComplete.Should().BeTrue();
        var forkSmall = (Permanent)fork.State.CardMap[small.InstanceId];
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
        AssertStats(forkSmall, 4, 4);
        forkSmall.Controller!.Zones.Hand.Count.Should().Be(2);
        AssertStats(small, 2, 2);
        game.Alice.Zones.Hand.Count.Should().Be(1);

        var nested = Fork(fork.Game);
        nested.State.IsComplete.Should().BeTrue();
        AssertStats((Permanent)nested.State.CardMap[small.InstanceId], 4, 4);
        await game.ResolveAsync();
        AssertStats(small, 4, 4);
    }

    private static SandboxGame Fork(Majik.Core.Game.Game game) =>
        SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);

    private static void AssertStats(Permanent card, int power, int toughness)
    {
        card.GetEffectivePower().Should().Be(power);
        card.GetEffectiveToughness().Should().Be(toughness);
    }
}
