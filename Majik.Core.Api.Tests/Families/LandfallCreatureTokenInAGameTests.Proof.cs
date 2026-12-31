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

    [Theory]
    [InlineData(Sporemound)]
    [InlineData(Nesting)]
    public async Task TheProofRejectsMutationsToTheTokens(string card)
    {
        var reading = Assert.Single(FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card),
            line => line.Reading.Parameters.StartsWith(Partition, StringComparison.Ordinal)).Reading;
        var runner = ProofRunner.For(new TriggeredLineProof());
        foreach (var changed in TriggeredPartitionGame.For(Partition)!.MutateReadings(reading))
            Assert.True(await runner.Kills(reading, changed), changed.Parameters);
    }

    // What the printed line says the landfall makes.
    private sealed partial record Expected(int Count, int Power, int Toughness, ManaColor Color, CardSubtype[] Subtypes,
        bool Flying, bool Defender, Inner? Dies)
    {
        [GeneratedRegex(@"create (?<count>a|two) (?<p>[0-9]+)/(?<t>[0-9]+) (?<color>[a-z]+) (?<types>[A-Za-z]+(?: [A-Za-z]+)?) creature tokens?(?<keyword> with (?:flying|defender))?")]
        private static partial Regex Line();

        // What the quote says the token leaves as it dies, and what the pump in the quote inside it costs and gives.
        [GeneratedRegex(@"""When this token dies, create a (?<p>[0-9]+)/(?<t>[0-9]+) (?<color>[a-z]+) (?<types>[A-Za-z]+) creature token with flying and '\{(?<cost>[A-Z])\}: This token gets \+(?<up>[0-9]+)/\+(?<side>[0-9]+) until end of turn\.'""")]
        private static partial Regex Quote();

        internal static Expected Of(string line)
        {
            var match = Line().Match(line.Replace('^', ','));
            Assert.True(match.Success, line);
            return new(match.Groups["count"].Value == "two" ? 2 : 1, int.Parse(match.Groups["p"].Value, System.Globalization.CultureInfo.InvariantCulture),
                int.Parse(match.Groups["t"].Value, System.Globalization.CultureInfo.InvariantCulture),
                Enum.Parse<ManaColor>(match.Groups["color"].Value, ignoreCase: true),
                [.. match.Groups["types"].Value.Split(' ').Select(Enum.Parse<CardSubtype>)],
                match.Groups["keyword"].Value.EndsWith("flying", StringComparison.Ordinal),
                match.Groups["keyword"].Value.EndsWith("defender", StringComparison.Ordinal),
                Quote().Match(line.Replace('^', ',')) is { Success: true } quote ? Inner.Of(quote) : null);
        }
    }

    private sealed record Inner(int Power, int Toughness, ManaColor Color, CardSubtype Subtype, string Cost, int Up, int Side)
    {
        internal static Inner Of(Match match)
        {
            int Number(string group) => int.Parse(match.Groups[group].Value, System.Globalization.CultureInfo.InvariantCulture);
            return new(Number("p"), Number("t"), Enum.Parse<ManaColor>(match.Groups["color"].Value, ignoreCase: true),
                Enum.Parse<CardSubtype>(match.Groups["types"].Value), match.Groups["cost"].Value, Number("up"), Number("side"));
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
            return VerifyPrinted(game, game.Alice, printed.Parameters);
        }

        internal override Task PlayCard(TestGame game, Table table, string card)
        {
            var source = table.Put(card);
            var printing = EmbeddedCardRepository.Shared.GetByName(card)!;
            var line = printing.OracleText!.Split('\n')
                .Single(l => l.StartsWith("Landfall", StringComparison.Ordinal));
            // CR 611.3a: a team bonus changes even the tokens this trigger just made.
            var bonus = PrintedLines.Of(printing).Where(printed => printed.Text.StartsWith("Other creatures you control get ", StringComparison.Ordinal))
                .Select(printed => StaticBonusLinesInAGameTests.Family.Read(printing, printed))
                .OfType<LineReading>().Select(reading => StaticBonusFamily.Parse(reading.Parameters)?.Change ?? (0, 0)).ToArray();
            return VerifyPrinted(game, table.You, line, source, (bonus.Sum(change => change.Item1), bonus.Sum(change => change.Item2)));
        }

        private static async Task VerifyPrinted(TestGame game, Player you, string line, Permanent? source = null,
            (int Power, int Toughness) bonus = default)
        {
            var at = line.IndexOf("create ", StringComparison.Ordinal);
            if (at < 0 || QuotedTokenEvidence.Read(line[at..].Replace('^', ',')) is not { } quoted
                || quoted.Quote.Contains("dies, create ", StringComparison.Ordinal))
            {
                await Verify(game, you, Expected.Of(line), source, bonus);
                return;
            }
            var before = BoardTokens(game).ToHashSet();
            game.Enter(you, "Forest");
            await game.ResolveAsync();
            var tokens = BoardTokens(game).Where(card => !before.Contains(card)).ToArray();
            if (bonus != default)
            {
                var expected = (quoted.Token.Power + bonus.Power, quoted.Token.Toughness + bonus.Toughness);
                Assert.All(tokens, token => Assert.Equal(expected, (token.GetEffectivePower(), token.GetEffectiveToughness())));
                game.Leave(source!, ZoneType.Exile);
            }
            quoted.Check(you, tokens, quoted.Token.Count);
        }

        private static async Task Verify(TestGame game, Player you, Expected expected, Permanent? source = null,
            (int Power, int Toughness) bonus = default)
        {
            var before = BoardTokens(game).ToHashSet();
            game.Enter(you, "Forest");
            await game.ResolveAsync();
            var tokens = BoardTokens(game).Where(card => !before.Contains(card)).ToArray();
            Assert.Equal(expected.Count, tokens.Length);
            Assert.All(tokens, token =>
            {
                Assert.Same(you, token.Controller);
                Assert.Equal(string.Join(' ', expected.Subtypes) + " Token", token.Name);
                Assert.Equal(expected.Subtypes.Order(), token.GetEffectiveSubtypes().Order());
                Assert.Equal([expected.Color], token.GetEffectiveColors());
                Assert.Equal((expected.Power, expected.Toughness), token.PrintedPowerToughness);
                Assert.Equal((expected.Power + bonus.Power, expected.Toughness + bonus.Toughness),
                    (token.GetEffectivePower(), token.GetEffectiveToughness()));
                Assert.Equal(expected.Flying, token.HasEffectiveKeyword("Flying"));
                Assert.Equal(expected.Defender, token.HasEffectiveKeyword("Defender"));
            });
            if (bonus != default)
            {
                game.Leave(source!, ZoneType.Exile);
                Assert.All(tokens, token => Assert.Equal((expected.Power, expected.Toughness),
                    (token.GetEffectivePower(), token.GetEffectiveToughness())));
            }
            if (expected.Dies is { } dies) await VerifyDeath(game, you, tokens[0], dies);
        }

        private static async Task VerifyDeath(TestGame game, Player you, Permanent token, Inner expected)
        {
            var before = BoardTokens(game).ToHashSet();
            DiesDrawProof.Kill(game, token);
            await game.ResolveAsync();
            var made = Assert.Single(BoardTokens(game), card => !before.Contains(card));
            Assert.Same(you, made.Controller);
            Assert.Equal([expected.Subtype], made.GetEffectiveSubtypes());
            Assert.Equal([expected.Color], made.GetEffectiveColors());
            Assert.Equal((expected.Power, expected.Toughness), (made.GetEffectivePower(), made.GetEffectiveToughness()));
            Assert.True(made.HasEffectiveKeyword("Flying"));
            game.AddMana(you, expected.Cost);
            Assert.True(await game.ActivateAsync(you, Assert.Single(made.Abilities.OfType<Majik.Core.Abilities.ActivatedAbility>())));
            await game.ResolveAsync();
            Assert.Equal((expected.Power + expected.Up, expected.Toughness + expected.Side),
                (made.GetEffectivePower(), made.GetEffectiveToughness()));
        }

        private static IEnumerable<Permanent> BoardTokens(TestGame game) =>
            game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView).OfType<Permanent>().Where(card => card.IsToken);

        // Every mutant changes the line it came from: an unchanged one would be no mutant.
        internal override IEnumerable<string> Mutations(string line)
        {
            // The last power and toughness of a nested line are the inner token's, the first the token's own.
            var printed = Regex.Matches(line, "[0-9]+/[1-9][0-9]*");
            foreach (var match in printed.Select(found => found).DistinctBy(found => found.Index))
                yield return string.Concat(line.AsSpan(0, match.Index), "7/7", line.AsSpan(match.Index + match.Length));
            var color = Regex.Match(line, "white|blue|black|red|green").Value;
            yield return Once(line, color, color == "white" ? "black" : "white");
            var type = Regex.Match(line, "([A-Z][a-z]+) creature").Groups[1].Value;
            yield return Once(line, type + " creature", (type == "Goblin" ? "Bird" : "Goblin") + " creature");
            if (line.Contains("defender", StringComparison.Ordinal))
            {
                // The landfall Forest pays green, so the cost mutant asks for a colour the board cannot make.
                yield return Once(line, "{R}", "{U}");
                yield return Once(line, "+1/+0", "+2/+0");
                yield break;
            }

            if (line.Contains(" with flying", StringComparison.Ordinal))
                yield return Once(line, " with flying", "");
            else if (line.Contains(" with \"", StringComparison.Ordinal))
                yield return Once(line, " with \"", " with flying and \"");
            else
                yield return Regex.Replace(line, "creature (tokens?)", "creature $1 with flying");
            yield return line.Contains("create a ", StringComparison.Ordinal)
                ? Once(Once(line, "create a ", "create two "), "creature token", "creature tokens")
                : Once(Once(line, "create two ", "create a "), "creature tokens", "creature token");
        }

        private static string Once(string line, string old, string changed)
        {
            var at = line.IndexOf(old, StringComparison.Ordinal);
            Assert.True(at >= 0, $"{line} has no {old}");
            return string.Concat(line.AsSpan(0, at), changed, line.AsSpan(at + old.Length));
        }
    }
}
