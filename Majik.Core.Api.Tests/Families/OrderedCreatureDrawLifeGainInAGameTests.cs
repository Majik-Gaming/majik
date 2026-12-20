using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(OrderedCreatureDrawLifeGainFamily.FamilyName)]
public sealed class OrderedCreatureDrawLifeGainInAGameTests
{
    private const string Revelation = "Shamanic Revelation";
    private const string Draw = "Draw a card for each creature you control.";
    private const string Gain = "Ferocious — You gain 4 life for each creature you control with power 4 or greater.";
    private const string Paragraphs = Draw + "\n" + Gain;
    private const string Cost = "3GG";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Selects(CardEntity card) => card.Name == Revelation;

    [Fact]
    public void BothOwnedParagraphsMakeOneTargetlessSpellInPrintedOrder()
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Revelation)!;
        var family = new OrderedCreatureDrawLifeGainFamily();
        var lines = PrintedLines.Of(card);
        lines.Skip(1).Select(line => line.RecordText).Should().Equal(Draw, Gain);
        var effects = lines.Skip(1).Select(line =>
        {
            var reading = family.Read(card, line);
            reading.Should().NotBeNull();
            family.TryRender(reading!).Should().Be(line.RecordText);
            family.Uncite(family.Cite(reading!), card).Should().Be(reading);
            return family.DefineSpell(reading!)!;
        }).ToArray();

        var spell = DefinitionGenerator.ComposeSpellParagraphs(effects[0], effects[1])!;
        spell.Targets.Should().BeEmpty();
        var steps = Assert.IsType<EffectDef.Sequence>(spell.Effect).Steps;
        Assert.IsType<QuantityDef.CountOf>(Assert.IsType<EffectDef.Draw>(steps[0]).Count);
        var life = Assert.IsType<QuantityDef.Scaled>(Assert.IsType<EffectDef.GainLife>(steps[1]).Amount);
        life.Multiplier.Should().Be(4);
        Assert.IsType<QuantityDef.CountOf>(life.Inner).Should().Be(QualifyingCreatures(4));
        DefinitionGenerator.ComposeSpellParagraphs(effects[1], effects[0]).Should().BeNull();
        NamedCardFactory.DefinitionOf(Revelation)!.Faces[0].Spell.Should().Be(spell);
        PrintedLines.Of(Fixture(Paragraphs)).Skip(1).Should().OnlyContain(line => family.Read(card, line) == null);
    }

    [Theory]
    [InlineData(Draw)]
    [InlineData(Gain)]
    [InlineData(Gain + "\n" + Draw)]
    [InlineData(Draw + " " + Gain)]
    [InlineData(Draw + "\n" + Gain + "\nDraw a card.")]
    [InlineData("Choose one —\n• " + Draw + "\n• " + Gain)]
    [InlineData("Station\n7+ | " + Draw + "\n" + Gain)]
    [InlineData("Target creature gains “" + Draw + "\n" + Gain + "”")]
    [InlineData(Draw + "\nFerocious — You gain 4 life for each creature an opponent controls with power 4 or greater.")]
    public void DetachedOrAlteredParagraphsDoNotRead(string oracle)
    {
        var card = Fixture(oracle);
        var family = new OrderedCreatureDrawLifeGainFamily();
        foreach (var line in PrintedLines.Of(card))
            family.Read(card, line).Should().BeNull();
        family.Read(card, Draw).Should().BeNull();
        family.Read(card, Gain).Should().BeNull();
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task RealCommanderGamesCountEachInstructionWhenItResolves(int seats, bool replaceDraw)
    {
        CardPlayability.RefusedIn([Revelation], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        var seat = new TestSeat(Deck: ["Forest", "Grizzly Bears", "Giant Growth", "Forest", "Llanowar Elves"],
            Commanders: ["Ghalta, Primal Hunger"]);
        var extra = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra, format: GameFormat.Commander, playersGame: true);
        var caster = game.Players[^1];
        var opponent = game.Alice;
        game.SetTurn(caster);
        var stolen = ScenarioKit.Steal(game, opponent, caster, "Centaur Courser");
        var needsControl = (Permanent)game.Place(opponent, "Spined Wurm");
        game.Place(caster, "Gladecover Scout");
        game.Place(caster, "Spined Wurm");
        var animated = (Permanent)game.Place(caster, "Darksteel Brute");
        CountersService.Add(animated, CounterType.PlusOnePlusOne, 2);
        var ordinaryLand = (Permanent)game.Place(caster, "Forest");
        CountersService.Add(ordinaryLand, CounterType.PlusOnePlusOne, 5);
        game.AddMana(caster, "3");
        Assert.True(await game.ActivateAsync(caster, animated.Abilities.OfType<IActivatedAbility>().Single()));
        await game.ResolveAsync();
        animated.GetEffectivePower().Should().Be(4);
        var otherSeats = game.Players.Where(player => player != caster).ToArray();
        foreach (var other in otherSeats) game.Place(other, "Spined Wurm");
        var library = caster.Zones.Library.GetCards().ToArray();
        var life = caster.LifeTotal;
        var others = otherSeats.Select(player => (player.LifeTotal, player.Zones.Hand.Count)).ToArray();
        var draws = game.Record<CardDrawnEvent>();
        var changes = game.Record<LifeChangedEvent>();
        var order = new List<string>();
        game.Services.EventBus.Subscribe<CardDrawnEvent>(_ => order.Add("draw"));
        game.Services.EventBus.Subscribe<LifeChangedEvent>(_ => order.Add("gain"));

        var spell = await ScenarioKit.Cast(game, caster, Revelation, Cost);
        draws.Should().BeEmpty();
        changes.Should().BeEmpty();
        CountersService.Add(stolen, CounterType.PlusOnePlusOne, 1);
        var replaced = 0;
        if (replaceDraw)
            game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
                (intent, _) => intent.Player == caster,
                (_, _) =>
                {
                    replaced++;
                    game.Services.Effects.Register(ControlEffects.Gain(needsControl, caster));
                    return null;
                }, oneShot: true));

        var gains = new List<int>();
        game.Services.Replacements.Register(new LambdaReplacement<LifeGainIntent>(
            (intent, _) => intent.Target == caster,
            (intent, _) =>
            {
                gains.Add(intent.Amount);
                return intent with { Amount = intent.Amount + 3 };
            }));
        await game.ResolveAsync();

        var drawCount = replaceDraw ? 3 : 4;
        var unreplacedGain = replaceDraw ? 16 : 12;
        replaced.Should().Be(replaceDraw ? 1 : 0);
        needsControl.Controller.Should().BeSameAs(replaceDraw ? caster : opponent);
        spell.Zone.Should().Be(ZoneType.Graveyard);
        draws.Select(draw => draw.Card).Should().Equal(library.Take(drawCount));
        draws.Should().OnlyContain(draw => draw.Player == caster);
        caster.Zones.Library.GetCards().Should().Equal(library.Skip(drawCount));
        gains.Should().Equal(unreplacedGain);
        var gain = Assert.Single(changes);
        gain.Player.Should().BeSameAs(caster);
        gain.PreviousLife.Should().Be(life);
        gain.NewLife.Should().Be(caster.LifeTotal);
        caster.LifeTotal.Should().Be(life + unreplacedGain + 3);
        order.Should().Equal(Enumerable.Repeat("draw", drawCount).Append("gain"));
        otherSeats.Select(player => (player.LifeTotal, player.Zones.Hand.Count)).Should().Equal(others);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithNoQualifyingCreaturesOnlyControlledCreaturesAreDrawn(bool hasCreature)
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library));
        var caster = game.Alice;
        if (hasCreature) game.Place(caster, "Centaur Courser");
        game.Place(game.Bob, "Spined Wurm");
        var draws = game.Record<CardDrawnEvent>();
        var gain = game.Record<LifeChangedEvent>();
        await ScenarioKit.Cast(game, caster, Revelation, Cost);
        await game.ResolveAsync();
        draws.Should().HaveCount(hasCreature ? 1 : 0);
        gain.Should().BeEmpty();
    }

    [Theory]
    [InlineData("printed", 3, 8)]
    [InlineData("missing draw", 0, 8)]
    [InlineData("missing gain", 3, 0)]
    [InlineData("threshold 3", 3, 12)]
    [InlineData("threshold 5", 3, 4)]
    [InlineData("factor 1", 3, 2)]
    public async Task TheGameChecksEachInstructionAndThresholdIndependently(string mutation, int drawn, int gained)
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library));
        var caster = game.Alice;
        game.Place(caster, "Centaur Courser");
        game.Place(caster, "Rumbling Baloth");
        game.Place(caster, "Spined Wurm");
        var live = NamedCardFactory.DefinitionOf(Revelation)!.Faces[0].Spell!;
        var steps = Assert.IsType<EffectDef.Sequence>(live.Effect).Steps;
        EffectDef Scale(int threshold, int multiplier) => new EffectDef.GainLife(
            new QuantityDef.Scaled(QualifyingCreatures(threshold), multiplier));
        EffectDef ChangedGain(int threshold, int multiplier) =>
            new EffectDef.Sequence(Seq.Of(steps[0], Scale(threshold, multiplier)));
        var mutated = mutation switch
        {
            "printed" => live.Effect,
            "missing draw" => steps[1],
            "missing gain" => steps[0],
            "threshold 3" => ChangedGain(3, 4),
            "threshold 5" => ChangedGain(5, 4),
            "factor 1" => ChangedGain(4, 1),
            _ => throw new ArgumentOutOfRangeException(nameof(mutation)),
        };
        var definition = CardDefinition.Sorcery("Ordered spell fixture", "{3}{G}{G}")
            .WithSpell(new SpellDef(live.Targets, mutated)).Build();
        var card = game.Place(caster, DefinitionBuild.Build(definition, caster), ZoneType.Hand);
        var draws = game.Record<CardDrawnEvent>();
        var startingLife = caster.LifeTotal;
        game.AddMana(caster, Cost);
        Assert.True(await game.CastAsync(caster, card));
        await game.ResolveAsync();

        var observed = (draws.Count, caster.LifeTotal - startingLife);
        observed.Should().Be((drawn, gained));
        if (mutation != "printed") observed.Should().NotBe((3, 8));
    }

    [Fact]
    public async Task EachSpellCopyCountsForItsOwnController()
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seat);
        game.Place(game.Alice, "Spined Wurm");
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Carol, "Rumbling Baloth");
        game.Place(game.Carol, "Spined Wurm");
        game.Place(game.Carol, "Spined Wurm");
        var draws = game.Record<CardDrawnEvent>();
        var gain = game.Record<LifeChangedEvent>();

        await ScenarioKit.CastAndCopy(game, game.Alice, game.Carol, Revelation, Cost);

        draws.Select(e => e.Player).Should().Equal(game.Carol, game.Carol, game.Carol, game.Alice, game.Alice);
        gain.Select(e => (e.Player, e.NewLife - e.PreviousLife)).Should().Equal((game.Carol, 12), (game.Alice, 4));
    }

    [Fact]
    public async Task AWaitingSpellResolvesIndependentlyInAFork()
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library));
        var caster = game.Alice;
        var bear = (Permanent)game.Place(caster, "Grizzly Bears");
        game.Place(caster, "Spined Wurm");
        await ScenarioKit.Cast(game, caster, Revelation, Cost);

        var fork = SandboxGame.From(game.Game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        fork.State.IsComplete.Should().BeTrue();
        var forkBear = (Permanent)fork.State.CardMap[bear.InstanceId];
        var forkCaster = forkBear.Controller!;
        CountersService.Add(forkBear, CounterType.PlusOnePlusOne, 2);
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
        forkCaster.Zones.Hand.Count.Should().Be(2);
        forkCaster.LifeTotal.Should().Be(caster.LifeTotal + 8);
        caster.Zones.Hand.Count.Should().Be(0);

        await game.ResolveAsync();
        caster.Zones.Hand.Count.Should().Be(2);
        forkCaster.LifeTotal.Should().Be(caster.LifeTotal + 4);
    }

    private static QuantityDef.CountOf QualifyingCreatures(int threshold) => new(new Affected.Each(
        Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl & ObjectFilter.PowerAtLeast(threshold)),
        distributive: true));

    private static CardEntity Fixture(string oracle) =>
        new() { Name = "Ordered spell fixture", TypeLine = "Sorcery", Layout = "normal", OracleText = oracle };
}
