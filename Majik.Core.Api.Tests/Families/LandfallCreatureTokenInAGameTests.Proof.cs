using System.Text.RegularExpressions;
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

public sealed partial class LandfallCreatureTokenInAGameTests
{
    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(TriggerFamily, Scenario.Baseline, Partition = Partition)]
    public Task EverySupportedLandfallMakesItsTokens(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    [Fact]
    public async Task TheProofRejectsMutationsToTheTokens()
    {
        var reading = Assert.Single(FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(Sporemound),
            line => line.Reading.Parameters.StartsWith(Partition, StringComparison.Ordinal)).Reading;
        var runner = ProofRunner.For(new TriggeredLineProof());
        foreach (var changed in TriggeredPartitionGame.For(Partition)!.MutateReadings(reading))
            Assert.True(await runner.Kills(reading, changed), changed.Parameters);
    }

    // What the printed line says the landfall makes.
    private sealed partial record Expected(int Count, int Power, int Toughness, ManaColor Color, CardSubtype[] Subtypes,
        bool Flying, bool Defender)
    {
        [GeneratedRegex(@"create (?<count>a|two) (?<p>[0-9]+)/(?<t>[0-9]+) (?<color>[a-z]+) (?<types>[A-Za-z]+(?: [A-Za-z]+)?) creature tokens?(?<keyword> with (?:flying|defender))?")]
        private static partial Regex Line();

        internal static Expected Of(string line)
        {
            var match = Line().Match(line.Replace('^', ','));
            Assert.True(match.Success, line);
            return new(match.Groups["count"].Value == "two" ? 2 : 1, int.Parse(match.Groups["p"].Value, System.Globalization.CultureInfo.InvariantCulture),
                int.Parse(match.Groups["t"].Value, System.Globalization.CultureInfo.InvariantCulture),
                Enum.Parse<ManaColor>(match.Groups["color"].Value, ignoreCase: true),
                [.. match.Groups["types"].Value.Split(' ').Select(Enum.Parse<CardSubtype>)],
                match.Groups["keyword"].Value.EndsWith("flying", StringComparison.Ordinal),
                match.Groups["keyword"].Value.EndsWith("defender", StringComparison.Ordinal));
        }
    }

    private sealed class LandfallCreatureTokenGame : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, LineReading printed, TriggeredAbilityDef? frame)
        {
            var definition = CardDefinition.Creature("Landfall witness", "", 0, 2);
            if (frame is not null) definition.WithAbility(frame);
            game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
            return Verify(game, game.Alice, Expected.Of(printed.Parameters));
        }

        internal override Task PlayCard(TestGame game, Table table, string card)
        {
            table.Put(card);
            var line = EmbeddedCardRepository.Shared.GetByName(card)!.OracleText!.Split('\n')
                .Single(l => l.StartsWith("Landfall", StringComparison.Ordinal));
            return Verify(game, table.You, Expected.Of(line));
        }

        private static async Task Verify(TestGame game, Player you, Expected expected)
        {
            game.Enter(you, "Forest");
            await game.ResolveAsync();
            var tokens = game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView)
                .OfType<Permanent>().Where(card => card.IsToken).ToArray();
            Assert.Equal(expected.Count, tokens.Length);
            Assert.All(tokens, token =>
            {
                Assert.Same(you, token.Controller);
                Assert.Equal(string.Join(' ', expected.Subtypes) + " Token", token.Name);
                Assert.Equal(expected.Subtypes.Order(), token.GetEffectiveSubtypes().Order());
                Assert.Equal([expected.Color], token.GetEffectiveColors());
                Assert.Equal((expected.Power, expected.Toughness), (token.GetEffectivePower(), token.GetEffectiveToughness()));
                Assert.Equal(expected.Flying, token.HasEffectiveKeyword("Flying"));
                Assert.Equal(expected.Defender, token.HasEffectiveKeyword("Defender"));
            });
        }

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("1/1", "2/2", StringComparison.Ordinal);
            yield return line.Replace("green", "white", StringComparison.Ordinal);
            yield return line.Replace("Saproling creature", "Elf creature", StringComparison.Ordinal);
            yield return line.Replace("creature token.", "creature token with flying.", StringComparison.Ordinal);
            yield return line.Replace("a 1/1", "two 1/1", StringComparison.Ordinal)
                .Replace("creature token.", "creature tokens.", StringComparison.Ordinal);
        }
    }
}
