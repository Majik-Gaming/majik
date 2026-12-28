using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class GraveyardCountConditionInAGameTests
{
    private const string Threshold =
        "Threshold — This creature gets +2/+2 as long as there are seven or more cards in your graveyard.";

    private const string ThresholdYouHave =
        "This creature gets +2/+2 as long as you have seven or more cards in your graveyard.";

    [Theory]
    [InlineData(2, Threshold)]
    [InlineData(4, Threshold)]
    [InlineData(2, ThresholdYouHave)]
    [InlineData(4, ThresholdYouHave)]
    public void TheSeventhCardChangesTheCreatureUntilItLeaves(int seats, string line)
    {
        using var game = NewGame(seats);
        var creature = Creature(game, game.Alice, line);
        for (var i = 0; i < 6; i++) game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        game.Place(game.Bob, "Island", ZoneType.Graveyard);
        StaticBonusProof.Stats(creature).Should().Be((3, 5));

        var seventh = game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        StaticBonusProof.Stats(creature).Should().Be((5, 7));

        game.Services.Effects.Register(ControlEffects.Gain(creature, game.Bob));
        StaticBonusProof.Stats(creature).Should().Be((3, 5));
        game.Services.Effects.Register(ControlEffects.Gain(creature, game.Alice));
        StaticBonusProof.Stats(creature).Should().Be((5, 7));

        GraveyardCountArrangement.Move(game, game.Alice, seventh, ZoneType.Exile);
        StaticBonusProof.Stats(creature).Should().Be((3, 5));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void DeliriumCountsBothTypesOfAnArtifactCreatureAndIgnoresAToken(int seats)
    {
        using var game = NewGame(seats);
        var creature = Creature(game, game.Alice,
            "Delirium — This creature has flying as long as there are four or more card types among cards in your graveyard.");
        game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        game.Place(game.Alice, "Ornithopter", ZoneType.Graveyard);
        game.Place(game.Alice, "Mind Stone", ZoneType.Graveyard);
        var flayer = (Permanent)game.Place(game.Alice, "Grim Flayer");
        var token = (Permanent)game.Place(game.Alice, "Glorious Anthem", ZoneType.Graveyard);
        token.IsToken = true;
        creature.HasEffectiveKeyword("Flying").Should().BeFalse();
        StaticBonusProof.Stats(flayer).Should().Be((2, 2));

        game.Place(game.Alice, "Opt", ZoneType.Graveyard);
        creature.HasEffectiveKeyword("Flying").Should().BeTrue();
        StaticBonusProof.Stats(flayer).Should().Be((4, 4));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ATriggeredAbilityAsksWhenItFiresAndAgainWhenItResolves(int seats, bool keepSeventh)
    {
        using var game = NewGame(seats);
        const string line = "When this creature enters, if there are seven or more cards in your graveyard, draw a card.";
        var creature = Creature(game, game.Alice, line, ZoneType.Hand);
        for (var i = 0; i < 6; i++) game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        GraveyardCountArrangement.Move(game, game.Alice, creature, ZoneType.Battlefield);
        game.Services.Triggers.PendingCount.Should().Be(0);

        game.Leave(creature, ZoneType.Hand);
        var seventh = game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        GraveyardCountArrangement.Move(game, game.Alice, creature, ZoneType.Battlefield);
        game.Services.Triggers.PendingCount.Should().Be(1);
        if (!keepSeventh) GraveyardCountArrangement.Move(game, game.Alice, seventh, ZoneType.Exile);

        game.Place(game.Alice, "Island", ZoneType.Library);
        var before = game.Alice.Zones.Hand.Count;
        await game.ResolveAsync();
        game.Alice.Zones.Hand.Count.Should().Be(before + (keepSeventh ? 1 : 0));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(100, 10)]
    public void TenAskTheSameGraveyardOnceAndQuietReadsAllocateNothing(int cards, int expected)
    {
        using var game = NewGame(2);
        var creatures = Enumerable.Range(0, 10).Select(_ => Creature(game, game.Alice, Threshold)).ToArray();
        for (var i = 0; i < cards; i++) game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        var condition = (ConditionDef.GraveyardCount)ConditionPhrases.Condition(
            "there are seven or more cards in your graveyard", null)!;
        var filter = condition.AsFilter();
        var effects = game.Services.Effects;
        var taken = effects.SharedCountsTaken;
        ReadAll().Should().Be(expected);
        effects.SharedCountsTaken.Should().BeInRange(taken, taken + 1);
        taken = effects.SharedCountsTaken;
        AllocationMeasurement.MeasureBytes(() => _ = ReadAll()).AtMost(0);

        using var baseline = NewGame(2);
        var size = expected == 0 ? (3, 5) : (5, 7);
        var plain = CardDefinition.Creature("Fixture Forager", "{4}", size.Item1, size.Item2).Build();
        for (var i = 0; i < creatures.Length; i++)
            baseline.Place(baseline.Alice, (Permanent)DefinitionBuild.Build(plain, baseline.Alice));
        for (var i = 0; i < cards; i++) baseline.Place(baseline.Alice, "Forest", ZoneType.Graveyard);
        long bytes;
        using (baseline.Game.EnterScope())
            bytes = AllocationMeasurement.MeasureBytes(() => QuietChecks(baseline)).ForGrowthBaseline();
        using (game.Game.EnterScope())
            AllocationMeasurement.MeasureBytes(() => QuietChecks(game)).AtMost(bytes);
        effects.SharedCountsTaken.Should().Be(taken);

        static void QuietChecks(TestGame board)
        {
            for (var i = 0; i < 128; i++)
            {
                var result = board.Services.StateBasedActions.CheckStateBasedActionsAsync(board.Players);
                if (!result.IsCompletedSuccessfully || result.Result)
                    throw new InvalidOperationException("Expected a quiet state check.");
            }
        }

        int ReadAll()
        {
            var held = 0;
            foreach (var creature in creatures)
            {
                var scope = new LiveScope(creature, game.Alice, effects);
                if (LiveDefinition.Matches(filter, scope, creature)) held++;
            }
            return held;
        }
    }

    [Fact]
    public void ManaValueDiversityCombinesSplitCostsAndUsesTheNormalAdventurePart()
    {
        using var game = NewGame(2);
        var creature = Creature(game, game.Alice,
            "As long as there are four or more mana values among cards in your graveyard, this creature has flying.");
        foreach (var name in new[] { "Forest", "Ornithopter", "Fire // Ice", "Garruk Wildspeaker", "Brazen Borrower // Petty Theft" })
            game.Place(game.Alice, name, ZoneType.Graveyard);

        creature.HasEffectiveKeyword("Flying").Should().BeFalse("the values are zero, three and four (CR 202.3, 709.4b, 716.4)");

        game.Place(game.Alice, "Opt", ZoneType.Graveyard);
        creature.HasEffectiveKeyword("Flying").Should().BeTrue();
    }

    [Fact]
    public async Task AnActivationChecksItsGraveyardBeforePayment()
    {
        using var game = NewGame(2);
        const string text = "Threshold — {1}: Creatures you control get +2/+2 until end of turn."
            + " Activate only if there are seven or more cards in your graveyard.";
        var host = new CardEntity { Name = "Fixture Forager", TypeLine = "Creature — Human", OracleText = text };
        var frame = Grammar.Engine.ReadAbilitySyntax<ActivatedAbilityDef>(text, host, out _)!;
        frame.Should().NotBeNull();
        var definition = CardDefinition.Creature("Fixture Forager", "{2}", 2, 2).WithAbility(frame).Build();
        var creature = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition, game.Alice));
        game.SetTurn(game.Alice);
        var activation = creature.Abilities.OfType<ActivatedAbility>().Single();
        for (var i = 0; i < 6; i++) game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        game.AddMana(game.Alice, "G");
        (await game.ActivateAsync(game.Alice, activation)).Should().BeFalse();

        var seventh = game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        (await game.ActivateAsync(game.Alice, activation)).Should().BeTrue();
        GraveyardCountArrangement.Move(game, game.Alice, seventh, ZoneType.Exile);
        await game.ResolveAsync();

        StaticBonusProof.Stats(creature).Should().Be((4, 4), "CR 602.5b checks a restriction as you activate");
    }

    private static TestGame NewGame(int seats) =>
        new(carol: seats == 4 ? new TestSeat() : null, dave: seats == 4 ? new TestSeat() : null);

    private static Permanent Creature(TestGame game, Player you, string line, ZoneType zone = ZoneType.Battlefield)
    {
        var row = new CardEntity { Name = "Fixture Forager", TypeLine = "Creature — Human", OracleText = line };
        WholeLineFamily family = line.StartsWith("When ", StringComparison.Ordinal) ? new TriggeredLineFamily()
            : new ConditionalSelfStaticFamily();
        var reading = family.Read(row, PrintedLines.Of(row)[1]);
        reading.Should().NotBeNull();
        var abilities = family.DefineOn(row, reading!);
        abilities.Should().NotBeNull();
        var definition = CardDefinition.Creature(row.Name, "{4}", 3, 5);
        foreach (var ability in abilities!) definition.WithAbility(ability);
        return game.Place(you, (Permanent)DefinitionBuild.Build(definition.Build(), you), zone);
    }
}
