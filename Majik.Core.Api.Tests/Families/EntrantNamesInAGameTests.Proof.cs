using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class EntrantNamesInAGameTests
{
    private const string EntryHead = "Whenever a nontoken creature you control enters";
    private const string Condition = EntrantNamesConditionGame.Text;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheConditionComposesWithAnotherInstruction(int seats)
    {
        using var game = Seats(seats);
        var frame = TriggerProductGame.Frame(EntryHead, $"if {Condition}, you gain 1 life");
        TriggeredLineFamily.ProofOf(frame)?.Name.Should().Be(WatchedEventPartition.Name);
        var listener = CardDefinition.Enchantment("Fixture Watcher", "").WithAbility(frame).Build();
        game.Place(game.Alice, (Card)DefinitionBuild.Build(listener, game.Alice));

        game.Enter(game.Alice, Bear);
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(22);

        game.Enter(game.Alice, Bear);
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(23);
    }

    [Theory]
    [InlineData("When this creature enters")]
    [InlineData("Whenever one or more nontoken creatures you control enter")]
    [InlineData("At the beginning of your upkeep")]
    public void TheConditionNeedsAnEventThatNamesOneEntrant(string head)
    {
        var line = $"{head}, if {Condition}, draw a card.";
        Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, null, out _).Should().BeNull();
    }

    [Fact]
    public void TheWordsAreNotAConditionOfAnActivation() =>
        ActivationRestrictionText.Read($"if {Condition}", card: null).Should().BeNull();

    [Fact]
    public async Task TheWholeCardProofPlaysAtBothSeatCounts()
    {
        await WholeCards.WholeCards.Play(Project);
        await WholeCards.WholeCards.PlayAtFourSeats(Project);
    }

    [Fact]
    public async Task TheWatchedEntryProofRejectsTheReadingsMutants()
    {
        var reading = FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(Project).Single().Reading;
        var runner = ProofRunner.For(new TriggeredLineProof());
        await runner.Baseline(reading);
        Assert.True(await runner.KillsLineRemoval(reading));
        var survivors = new List<string>();
        foreach (var mutant in runner.Mutations(reading).Cast<LineReading>())
            if (!await runner.Kills(reading, mutant)) survivors.Add(mutant.Parameters);
        survivors.Should().BeEmpty();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheEntrantsNameStillMattersIfItStopsBeingACreature(int seats)
    {
        using var game = Seats(seats);
        var project = PutProject(game);
        var entrant = (Permanent)game.Enter(game.Alice, Bear);
        StackTriggers(game);
        Firings(game, project).Should().ContainSingle();

        game.Services.Effects.Register(TypeEffects.NotACreature(entrant));
        game.Place(game.Alice, Bear, ZoneType.Graveyard);

        await game.ResolveAsync();
        entrant.IsEffectivelyCreature().Should().BeFalse();
        Drawn(game.Alice).Should().Be(0);
    }

    [Theory]
    [InlineData(2, false, -1)]
    [InlineData(2, false, 0)]
    [InlineData(2, true, 99)]
    [InlineData(4, false, -1)]
    [InlineData(4, false, 99)]
    [InlineData(4, true, 0)]
    public async Task FindsEarlyAndLateNamesakesOnAWideBoard(int seats, bool inGraveyard, int match)
    {
        using var game = Seats(seats);
        var project = PutProject(game);
        for (var i = 0; i < 100; i++)
        {
            game.Place(game.Alice, !inGraveyard && i == match ? Bear : "Hill Giant");
            game.Place(game.Alice, inGraveyard && i == match ? Bear : "Hill Giant", ZoneType.Graveyard);
        }

        game.Enter(game.Alice, "Sol Ring");
        game.Services.Triggers.PendingCount.Should().Be(0);
        game.Enter(game.Alice, Bear);
        StackTriggers(game);
        Firings(game, project).Should().HaveCount(match < 0 ? 1 : 0);
        await game.ResolveAsync();
        Drawn(game.Alice).Should().Be(match < 0 ? 1 : 0);
        game.Alice.LifeTotal.Should().Be(21);
    }
}
