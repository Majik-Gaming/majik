using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// "You may cast [spells] as though they had flash." (CR 609.4, 611.3a, 702.8a), one game per card that prints it: on an
/// opponent's turn a spell the line names is refused without the card and cast with it on the battlefield, a spell it
/// does not name is refused, and no other player gets the permission. The scenarios play the same game with the card
/// under a changed controller, as a token copy and at three seats.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(FlashPermissionFamily.FamilyName)]
public sealed class FlashPermissionLinesInAGameTests(ITestOutputHelper output)
{
    private const string FamilyId = "line." + FlashPermissionFamily.FamilyName;
    private const string TypeP = FlashPermissionFamily.TypePartition;
    private const string SubtypeP = FlashPermissionFamily.SubtypePartition;
    private const string CombinedP = FlashPermissionFamily.CombinedPartition;
    private const string EitherP = FlashPermissionFamily.EitherPartition;

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(FlashPermissionFamily.FamilyName);

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => PlayCard(name, Variant.Plain));

    public static TheoryData<string> Cards() => Family.Cards();

    public static TheoryData<LineReading> Readings()
    {
        var data = new TheoryData<LineReading>();
        foreach (var reading in new FlashPermissionProof().PoolReadings) data.Add(reading);
        return data;
    }

    [Fact]
    public void TheGamesPlayTheCardsOfTheirFrame() => Family.PlayedCards().Should().BeEquivalentTo(
        "Blur of Heroism", "Gandalf, Friend of the Shire", "Hypersonic Dragon", "Shimmer Myr", "Singer of Swift Rivers",
        "Vivien, Champion of the Wilds",
        "Whirlwing Stormbrood // Dynamic Soar", "Wizards of Thay", "Yeva, Nature's Herald");

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryCard_GivesItsControllerTheTimingOfTheSpellsItNames(string name) => PlayCard(name, Variant.Plain);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = TypeP)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = SubtypeP)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = CombinedP)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = EitherP)]
    public async Task Baseline_EveryReading_OffersExactlyTheSpellsItNames(LineReading reading)
    {
        var proof = ProofRunner.For(new FlashPermissionProof());
        await proof.Baseline(reading);
        (await proof.KillsLineRemoval(reading)).Should().BeTrue();
        foreach (var mutant in proof.Mutations(reading))
            (await proof.Kills(reading, mutant)).Should().BeTrue($"{mutant} changes the reading");
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(TypeP)]
    [InlineData(SubtypeP)]
    [InlineData(CombinedP)]
    [InlineData(EitherP)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = TypeP)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = SubtypeP)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = CombinedP)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = EitherP)]
    public Task ControlChange_TheControllerHasThePermission(string partition) =>
        new FlashPermissionProof().Sweep(partition, Variant.ControlChange, PlayCard, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(TypeP)]
    [InlineData(SubtypeP)]
    [InlineData(CombinedP)]
    [InlineData(EitherP)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = TypeP)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = SubtypeP)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = CombinedP)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = EitherP)]
    public Task ThreeSeats_NoOtherPlayerGetsIt(string partition) =>
        new FlashPermissionProof().Sweep(partition, Variant.ThreeSeats, PlayCard, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(TypeP)]
    [InlineData(SubtypeP)]
    [InlineData(CombinedP)]
    [InlineData(EitherP)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = TypeP)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = SubtypeP)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = CombinedP)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = EitherP)]
    public Task Copy_TheTokensControllerHasThePermission(string partition) =>
        new FlashPermissionProof().Sweep(partition, Variant.Copy, PlayCard, output);

    private static async Task PlayCard(string name, Variant variant)
    {
        var line = Family.LinesOf(name).Should().ContainSingle($"{name} prints the permission once").Subject;
        var words = line.Parameters;
        var named = FlashPermissionProof.Held.First(p => p.Name != "Pacifism" && FlashPermissionProof.Names(words, p.Characteristics));
        var other = FlashPermissionProof.Held.First(p => p.Name != "Pacifism" && !FlashPermissionProof.Names(words, p.Characteristics)
            && !p.Characteristics.Contains("artifact", StringComparison.Ordinal));

        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var you = table.You;
        var opponent = game.Players.First(player => !ReferenceEquals(player, you));
        var spell = game.Place(you, named.Name, ZoneType.Hand);
        var unnamed = game.Place(you, other.Name, ZoneType.Hand);
        var theirs = game.Place(opponent, named.Name, ZoneType.Hand);
        game.SetTurn(opponent, StepStateType.Upkeep, turn: 2);
        game.AddMana(you, "9WWUUBBRRRGG");
        YevaInAGameTests.Offered(game, you, spell).Should().BeFalse("nothing permits it yet");

        var source = (Permanent)table.Put(name);
        OtherLines.DeclineUnscriptedCopyOffer(game, source);
        source.Controller.Should().BeSameAs(you);
        await game.ResolveAsync();
        game.SetTurn(opponent, StepStateType.Upkeep, turn: 2);
        game.AddMana(you, "9WWUUBBRRRGG");
        game.AddMana(opponent, "9WWUUBBRRRGG");

        YevaInAGameTests.Offered(game, you, spell).Should().BeTrue($"{name} names {named.Name}");
        YevaInAGameTests.Offered(game, you, unnamed).Should().BeFalse($"{name} does not name {other.Name}");
        foreach (var player in game.Players.Where(player => !ReferenceEquals(player, you)))
            YevaInAGameTests.Offered(game, player, theirs).Should().BeFalse($"{player.Name} is not served by {name}");
        (await game.CastAsync(you, spell)).Should().BeTrue();
        await game.ResolveAsync();
        spell.Zone.Should().NotBe(ZoneType.Hand);
    }
}
