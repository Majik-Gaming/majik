using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DragonstormEntryInAGameTests(ITestOutputHelper output)
{
    public static TheoryData<LineReading> ReturnReadings() => TriggeredPartitionGame.Readings(Return);

    [Theory]
    [MemberData(nameof(ReturnReadings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Return)]
    public Task EveryReadingReturnsItsSourceToItsOwner(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Return)]
    public Task EveryCardReturnsItsOwnTokenCopy() =>
        new TriggeredLineProof().Sweep(Return, Variant.Copy, TriggeredLineProofTests.Plays, output);

    internal static bool PlaysLine(CardEntity card, PrintedLine line)
    {
        if (!line.Text.EndsWith("return this enchantment to its owner's hand.", StringComparison.Ordinal)) return true;
        // These games prove the return on a complete installed definition.
        return DefinitionGenerator.Generate(card).Card is { Definition.Faces: [var generated] }
            && NamedCardFactory.DeclaredDefinitionOf(card.Name) is { Faces: [var installed] }
            && installed.Abilities == generated.Abilities;
    }

    private sealed class DragonEntryReturnGame : TriggeredPartitionGame
    {
        internal override string Id => Return;

        internal override Task Play(TestGame game, TriggeredAbilityDef? frame)
        {
            var definition = CardDefinition.Enchantment("Dragon entry fixture", "");
            if (frame is not null) definition.WithAbility(frame);
            var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
            return VerifyReturn(game, game.Alice, source);
        }

        internal override Task PlayCard(TestGame game, Table table, string card) =>
            VerifyReturn(game, table.You, table.Put(card));

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("When a Dragon", "Whenever a Dragon", StringComparison.Ordinal);
            yield return line.Replace("a Dragon", "another Dragon", StringComparison.Ordinal);
            yield return line.Replace("a Dragon", "a Dragon creature", StringComparison.Ordinal);
            yield return line.Replace("a Dragon", "a Dinosaur", StringComparison.Ordinal);
            yield return line.Replace("you control", "an opponent controls", StringComparison.Ordinal);
            yield return line.Replace("return ~", "return target enchantment", StringComparison.Ordinal);
            yield return line.Replace("its owner's", "your", StringComparison.Ordinal);
        }
    }
}
