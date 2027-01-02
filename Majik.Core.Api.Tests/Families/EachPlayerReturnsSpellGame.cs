using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class EachPlayerReturnsSpellGame : BoardSpellGame
{
    internal override string Row => EachPlayerReturnsSpellRow.Partition;
    internal override string Words => "each player returns a creature they control to its owner's hand";

    internal override IEnumerable<string> OtherWords =>
        [Words.Replace("a creature", "a land", StringComparison.Ordinal)];

    internal override bool SharesItsBoardWithMutants => true;

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var selected = words.Contains("a creature", StringComparison.Ordinal) ? "Grizzly Bears" : "Plains";
        var cards = game.Players.SelectMany(player => Enumerable.Range(0, casters.Count)
            .SelectMany(_ => new[] { Put(game, player, "Grizzly Bears"), Put(game, player, "Plains") })).ToArray();
        return new(() => string.Join(", ", cards.Select(card => $"{card.Name}: {card.Zone}")),
            string.Join(", ", cards.Select(card =>
                $"{card.Name}: {(card.Name == selected ? ZoneType.Hand : ZoneType.Battlefield)}")));
    }
}

public sealed class EachPlayerReturnsSpellProofTests
{
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Partition = EachPlayerReturnsSpellRow.Partition;

    [Fact, ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task Baseline() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(InstructionSpellFamily.FamilyName, $"{Partition};{new EachPlayerReturnsSpellGame().Words}"));
}
