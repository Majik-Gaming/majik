using System.Globalization;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

// CR 601.2d, 615.7: each target of a divided shield takes the share it was given off a hit of 100, and no more.
internal sealed class FixedDividedPreventionSpellGame : BoardSpellGame
{
    internal const string Partition = "fixed-divided-prevention";
    internal const string FixtureWords =
        "prevent the next 5 damage that would be dealt this turn to any number of targets, divided as you choose";

    internal override string Row => Partition;
    internal override string Words => FixtureWords;
    internal override IEnumerable<string> OtherWords =>
    [
        "prevent the next X damage that would be dealt this turn to any number of targets, divided as you choose",
        "prevent the next 5 damage that would be dealt this turn to up to five targets, divided as you choose",
        "prevent the next 5 damage that would be dealt this turn to any number of target creatures, divided as you choose",
        "prevent the next 5 combat damage that would be dealt this turn to any number of targets, divided as you choose",
        "prevent the next 5 damage that would be dealt this turn to any number of targets, divided as you choose, then draw a card",
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        const string prefix = "prevent the next ";
        var amount = int.Parse(words[prefix.Length..].Split(' ')[0], CultureInfo.InvariantCulture);
        var wall = Put(game, foe, "Wall of Stone");
        var creatureShare = (amount + 1) / 2;
        return new(() => $"{DamageShieldWords.Prevented(game, wall, combat: false)}, {DamageShieldWords.Prevented(game, foe, combat: false)}",
            $"{casters.Count * creatureShare}, {casters.Count * (amount - creatureShare)}")
        {
            Chosen = amount == 1 ? [wall] : [wall, foe],
            Named = [.. game.Players, wall],
        };
    }
}

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed class FixedDividedPreventionProofTests(ITestOutputHelper output)
{
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Partition = FixedDividedPreventionSpellGame.Partition;

    private static FixedDividedPreventionSpellGame Game() => new();

    [Fact, ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task Baseline() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(InstructionSpellFamily.FamilyName, $"{Partition};{FixedDividedPreventionSpellGame.FixtureWords}"));

    [Fact, ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public Task FromAnotherPlayersExile() => Sweep(Variant.ControlChange);

    [Fact, ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public Task AtThreeSeats() => Sweep(Variant.ThreeSeats);

    [Fact, ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public Task CopyKeepsItsDivision() => Sweep(Variant.Copy);

    [Fact, ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public Task CounteredThenCastAgain() =>
        new InstructionSpellProof().Sweep(Partition, Variant.Plain, Game().CounteredThenCastAgain, output);

    [Fact, ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public Task ExiledAsItResolves() => new InstructionSpellProof().Sweep(Partition, Variant.Plain,
        (name, variant) => Game().Play(name, variant, 2, restInPeace: true), output);

    private Task Sweep(Variant variant) => new InstructionSpellProof().Sweep(Partition, variant,
        (name, scenario) => Game().PlayCard(name, scenario), output);
}
