using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DragonEggInAGameTests
{
    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(TriggerFamily, Scenario.Baseline, Partition = Partition)]
    public Task EverySupportedDeathLeavesTheTokenWithItsAbility(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    [Fact]
    public async Task TheProofRejectsMutationsToTheTokenAndItsAbility()
    {
        var reading = Assert.Single(FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(Egg),
            line => line.Reading.Parameters.StartsWith(Partition, StringComparison.Ordinal)).Reading;
        var runner = ProofRunner.For(new TriggeredLineProof());
        var game = TriggeredPartitionGame.For(Partition)!;
        foreach (var changed in game.MutateReadings(reading))
            Assert.True(await runner.Kills(reading, changed), changed.Parameters);
    }

    private sealed class SelfDeathAbilityTokenGame : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, TriggeredAbilityDef? frame)
        {
            var definition = CardDefinition.Creature("Death witness", "", 0, 2);
            if (frame is not null) definition.WithAbility(frame);
            var witness = (Permanent)DefinitionBuild.Build(definition.Build(), game.Alice);
            game.Place(game.Alice, witness);
            return Verify(game, game.Alice, witness);
        }

        internal override Task PlayCard(TestGame game, Table table, string card) =>
            Verify(game, table.You, (Permanent)table.Put(card));

        private static async Task Verify(TestGame game, Player you, Permanent source)
        {
            DiesDrawProof.Kill(game, source);
            await game.ResolveAsync();
            var token = Assert.Single(game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView)
                .OfType<Permanent>(), card => card.IsToken);
            Assert.Same(you, token.Controller);
            Assert.Equal("Dragon Token", token.Name);
            Assert.Equal([CardSubtype.Dragon], token.GetEffectiveSubtypes());
            Assert.Equal([ManaColor.Red], token.GetEffectiveColors());
            Assert.Equal((2, 2), Stats(token));
            Assert.True(token.HasEffectiveKeyword("Flying"));
            await Activate(game, you, token);
            Assert.Equal((3, 2), Stats(token));
        }

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("2/2", "3/3", StringComparison.Ordinal);
            yield return line.Replace("red", "green", StringComparison.Ordinal);
            yield return line.Replace("Dragon creature", "Elf creature", StringComparison.Ordinal);
            yield return line.Replace("with flying and", "with", StringComparison.Ordinal);
            yield return line.Replace("{R}", "{G}", StringComparison.Ordinal);
            yield return line.Replace("+1/+0", "+2/+0", StringComparison.Ordinal);
            yield return line.Replace("a 2/2", "two 2/2", StringComparison.Ordinal)
                .Replace("creature token ", "creature tokens ", StringComparison.Ordinal);
        }
    }
}
