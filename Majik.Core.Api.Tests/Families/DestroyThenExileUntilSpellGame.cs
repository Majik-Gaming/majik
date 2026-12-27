using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DestroyThenExileUntilSpellGame : BoardSpellGame
{
    internal const string Partition = DestroyThenExileUntilNonlandSpellRow.Partition;
    internal override string Row => Partition;
    internal override string Words => "d" + DestroyThenExileUntilInAGameTests.Words[1..^1];

    internal override IEnumerable<string> OtherWords =>
    [
        Words.Replace("is destroyed this way", "is targeted this way", StringComparison.Ordinal),
        Words.Replace("its controller", "its owner", StringComparison.Ordinal),
        Words.Replace("may cast", "cast", StringComparison.Ordinal),
        Words.Replace("without paying its mana cost", "until end of turn", StringComparison.Ordinal),
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var target = game.Place(foe, "Mind Stone");
        var creature = game.Place(foe, "Hill Giant");
        game.Place(casters[0], "Ornithopter");
        game.Place(casters[0], "Grizzly Bears");
        game.Place(foe, "Forest");
        var hit = DestroyThenExileUntilInAGameTests.OnTop(game, foe, "Craw Wurm");
        var land = DestroyThenExileUntilInAGameTests.OnTop(game, foe, "Forest");
        game.Script(foe).QueueYesNo(false);
        return new Board(() => $"{target.Zone}/{land.Zone}/{hit.Zone}",
            $"{ZoneType.Graveyard}/{ZoneType.Exile}/{ZoneType.Exile}")
        {
            Chosen = [target],
            Named = [target, creature],
        };
    }
}

[Trait("Category", "Guard")]
public sealed class DestroyThenExileUntilRowProofTests
{
    private const string Family = InstructionSpellFamily.FamilyName;
    private const string Row = DestroyThenExileUntilSpellGame.Partition;

    [Fact, ProvesFamily("line." + Family, Scenario.Baseline, Partition = Row)]
    public Task Baseline() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(Family, $"{Row};{((BoardSpellGame)SpellRowGame.For(Row)).Words}"));
}
