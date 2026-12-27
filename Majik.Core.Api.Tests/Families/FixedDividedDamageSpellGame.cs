using System.Globalization;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

internal sealed class FixedDividedDamageSpellGame : BoardSpellGame
{
    internal const string Partition = "fixed-divided-damage";
    internal const string FixtureName = "Instruction Fixture";
    internal const string FixtureWords = FixtureName + " deals 4 damage divided as you choose among any number of targets";

    internal override string Row => Partition;
    internal override string Words => FixtureWords;
    internal override IEnumerable<string> OtherWords =>
    [
        FixtureName + " deals X damage divided as you choose among any number of targets",
        FixtureName + " deals 4 damage divided as you choose among up to four targets",
        FixtureName + " deals 4 damage divided as you choose among any number of target creatures",
        FixtureName + " deals 4 damage divided as you choose among any number of targets, then draw a card",
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        const string prefix = " deals ";
        var amount = int.Parse(words[(words.LastIndexOf(prefix, StringComparison.Ordinal) + prefix.Length)..].Split(' ')[0],
            CultureInfo.InvariantCulture);
        var wall = Put(game, foe, "Wall of Stone");
        var dealt = game.Record<DamageDealtEvent>();
        var creatureShare = (amount + 1) / 2;
        return new(() => $"{dealt.Where(e => e.TargetCard == wall).Sum(e => e.Amount)}, {dealt.Where(e => e.TargetPlayer == foe).Sum(e => e.Amount)}",
            $"{casters.Count * creatureShare}, {casters.Count * (amount - creatureShare)}")
        {
            Chosen = amount == 1 ? [wall] : [wall, foe],
            Named = [.. game.Players, wall],
        };
    }
}

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed class FixedDividedDamageProofTests(ITestOutputHelper output)
{
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Partition = FixedDividedDamageSpellGame.Partition;

    private static FixedDividedDamageSpellGame Game() => new();

    [Fact, ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task Baseline() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(InstructionSpellFamily.FamilyName, $"{Partition};{FixedDividedDamageSpellGame.FixtureWords}",
            FixedDividedDamageSpellGame.FixtureName));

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
