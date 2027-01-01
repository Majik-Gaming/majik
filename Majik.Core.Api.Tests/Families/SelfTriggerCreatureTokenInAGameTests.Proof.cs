using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SelfTriggerCreatureTokenInAGameTests
{
    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(TriggerFamily, Scenario.Baseline, Partition = Partition)]
    public Task EveryReadingMakesItsTokensOnItsEvent(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    // One card of each event, so every event and count is mutated.
    [Theory]
    [InlineData(Aeronaut)]
    [InlineData(Thrinax)]
    [InlineData(Darling)]
    [InlineData(Captain)]
    [InlineData(Titan)]
    [InlineData(Queen)]
    public async Task TheProofRejectsMutationsToTheEventAndTheTokens(string card)
    {
        var reading = Line(card);
        var runner = ProofRunner.For(new TriggeredLineProof());
        foreach (var changed in TriggeredPartitionGame.For(Partition)!.MutateReadings(reading))
            Assert.True(await runner.Kills(reading, changed), changed.Parameters);
    }

    // Every card a record cites the partition for, built as a deck builds it: hand-written factories are played too.
    [Fact]
    public Task EveryCitedCardMakesItsTokens() =>
        new TriggeredLineProof().Sweep(Partition, Variant.Plain, TriggeredLineProofTests.Plays, output);

    // A card of this partition listed as not holding would need its own stale-row check here again.
    [Fact]
    public void NoCardOfThisPartitionIsListedAsNotHolding() =>
        Assert.DoesNotContain(new TriggeredLineFamily().All(), line =>
            line.Reading.Parameters.StartsWith(Partition + ";", StringComparison.Ordinal)
            && TriggeredLineProofTests.NotYet.ContainsKey(line.Card));

    private static LineReading Line(string card) =>
        Assert.Single(new TriggeredLineFamily().LinesOf(card),
            line => line.Reading.Parameters.StartsWith(Partition + ";", StringComparison.Ordinal)).Reading;

    private enum Event
    {
        Enters,
        EntersUntapped,
        Dies,
        Attacks,
        EntersOrAttacks,
        CombatDamage,
    }

    // What the printed words say is made, read from the words and not from the frame.
    private sealed partial record Expected(Event When, int Count, int Power, int Toughness, ManaColor[] Colors,
        CardSubtype[] Subtypes, CardType? Extra, string[] Keywords, string? Name)
    {
        // CR 110.5b: "create a tapped ..." is read from the words too.
        internal bool Tapped { get; init; }

        private static readonly string[] Counts = ["a", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];

        [GeneratedRegex(@"(?<when>enters or attacks|enters untapped|enters|dies|is put into a graveyard from the battlefield|attacks|deals combat damage to a player), create (?:(?<name>[A-Z][^.!?]*?), a legendary|(?<count>an|a|two|three|four|five|six|seven|eight|nine|ten)) (?<tapped>tapped )?(?<p>[0-9]+)/(?<t>[0-9]+) (?<colors>colorless|[a-z]+(?:(?:, and |, | and )[a-z]+)*) (?<types>[A-Z][A-Za-z'-]*(?: [A-Z][A-Za-z'-]*)*) (?:(?<type>artifact|enchantment) )?creature tokens?(?: with (?<keywords>[a-z][a-z, ]*))?\.")]
        private static partial Regex Printed();

        internal static Expected Of(string line)
        {
            var match = Printed().Match(line.Replace('^', ','));
            Assert.True(match.Success, line);
            var number = match.Groups["count"].Value;
            var name = match.Groups["name"] is { Success: true } named ? named.Value : null;
            return new(match.Groups["when"].Value switch
                {
                    "enters or attacks" => Event.EntersOrAttacks,
                    "enters" => Event.Enters,
                    "enters untapped" => Event.EntersUntapped,
                    "dies" or "is put into a graveyard from the battlefield" => Event.Dies,
                    "attacks" => Event.Attacks,
                    _ => Event.CombatDamage,
                },
                name is not null || number == "an" ? 1 : Array.IndexOf(Counts, number) + 1,
                Number("p"), Number("t"),
                match.Groups["colors"].Value == "colorless" ? []
                    : [.. Words(match.Groups["colors"].Value).Select(word => Enum.Parse<ManaColor>(word, ignoreCase: true))],
                [.. match.Groups["types"].Value.Replace("Time Lord", "TimeLord", StringComparison.Ordinal).Split(' ')
                    .Select(Enum.Parse<CardSubtype>)],
                match.Groups["type"].Success ? Enum.Parse<CardType>(match.Groups["type"].Value, ignoreCase: true) : null,
                match.Groups["keywords"].Success ? Words(match.Groups["keywords"].Value) : [], name)
            { Tapped = match.Groups["tapped"].Success };

            int Number(string group) => int.Parse(match.Groups[group].Value, System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string[] Words(string list) => list.Split([", and ", ", ", " and "], StringSplitOptions.None);
    }

    private sealed class SelfTriggerTokenGame : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, LineReading printed, TriggeredAbilityDef? frame)
        {
            var type = TriggeredLineFamily.Host(printed.Self).TypeLine;
            var definition = type switch
            {
                "Enchantment" or "Aura" => CardDefinition.Enchantment("Token witness", ""),
                "Artifact" or "Vehicle" or "Equipment" => CardDefinition.Artifact("Token witness", ""),
                "Land" => CardDefinition.Land("Token witness"),
                _ => CardDefinition.Creature("Token witness", "", 2, 8),
            };
            if (frame is not null) definition.WithAbility(frame);
            var card = (Card)DefinitionBuild.Build(definition.Build(), game.Alice);
            return Verify(game, game.Alice, game.Bob, Expected.Of(printed.Parameters),
                () => (Permanent)game.Enter(game.Alice, card), () => (Permanent)game.Place(game.Alice, card), alone: true);
        }

        internal override Task PlayCard(TestGame game, Table table, string card)
        {
            var lines = new TriggeredLineFamily().LinesOf(card).ToArray();
            var line = Assert.Single(lines, found => found.Reading.Parameters.StartsWith(Partition + ";", StringComparison.Ordinal));
            TriggeredLineProofTests.IsolatePrintedTrigger(game, line, lines);
            // An Aura put onto the battlefield needs something to enchant (CR 303.4f, 303.4g).
            if (EmbeddedCardRepository.Shared.GetByName(card)!.TypeLine.Contains("Aura", StringComparison.Ordinal))
                game.Place(table.You, "Grizzly Bears");
            return Verify(game, table.You, table.Foe, Expected.Of(line.Reading.Parameters),
                () => TriggeredLineProofTests.Entry(game, table, card),
                () => CreatureAuraEnchantGame.PlaceSource(game, table, card), alone: false);
        }

        // The source arrives by the event the words name, or is already there when it is about to leave or attack.
        private static async Task Verify(TestGame game, Player you, Player foe, Expected expected,
            Func<Permanent> enter, Func<Permanent> place, bool alone)
        {
            var before = Made(game).ToHashSet();
            var made = 0;
            Permanent? source = null;
            if (expected.When is Event.Enters or Event.EntersUntapped or Event.EntersOrAttacks)
            {
                source = enter();
                await game.ResolveAsync();
                made += expected.Count;
                Check();
            }

            if (expected.When is Event.Enters or Event.EntersUntapped)
            {
                // Its death is not its entry. An Aura with nothing to enchant is in the graveyard already.
                if (source!.Zone == ZoneType.Battlefield) DiesDrawProof.Kill(game, source);
                await game.ResolveAsync();
                Check();
                return;
            }

            if (source is null)
            {
                // Being there is not the event.
                source = place();
                await game.ResolveAsync();
                Check();
            }

            if (expected.When == Event.Dies) DiesDrawProof.Kill(game, source);
            else await Attack(game, source, foe);
            await game.ResolveAsync();
            made += expected.Count;
            Check();

            void Check()
            {
                // A token copy as the source is not a token it made.
                var tokens = Made(game).Where(token => token != source && !before.Contains(token)).ToArray();
                Assert.Equal(made, tokens.Length);
                Assert.All(tokens, token => Matches(token, you, expected, alone));
                if (expected.Tapped) Assert.All(tokens, token => Assert.True(token.IsTapped));
            }
        }

        private static IEnumerable<Permanent> Made(TestGame game) => game.Players
            .SelectMany(seat => seat.Zones.Battlefield.CardsView).OfType<Permanent>().Where(card => card.IsToken);

        private static async Task Attack(TestGame game, Permanent attacker, Player defender)
        {
            var controller = attacker.Controller!;
            attacker.ClearSummoningSickness();
            game.Script(controller).QueueAttackers(new CombatPlan([new(attacker, defender)]));
            await game.RunTurnAsync(controller);
        }

        // Every mutant differs from the line it came from.
        internal override IEnumerable<string> Mutations(string line)
        {
            var text = line.Replace('^', ',');
            var expected = Expected.Of(text);
            var (old, changed) = expected.When switch
            {
                Event.EntersOrAttacks => ("enters or attacks", "enters"),
                Event.Enters => ("enters", "dies"),
                Event.EntersUntapped => ("enters untapped", "dies"),
                Event.Dies => (text.Contains("graveyard", StringComparison.Ordinal)
                    ? "is put into a graveyard from the battlefield" : "dies", "enters"),
                Event.Attacks => ("attacks", "enters"),
                _ => ("deals combat damage to a player", "enters"),
            };
            yield return Once(old, changed);
            var stats = $"{expected.Power}/{expected.Toughness}";
            yield return Once(stats, expected.Power == 7 ? "6/6" : "7/7");
            var color = Regex.Match(text, " (white|blue|black|red|green|colorless) ").Groups[1].Value;
            yield return Once(" " + color + " ", color == "red" ? " white " : " red ");
            var subtype = SubtypeNames.Printed(expected.Subtypes[^1]);
            yield return Once(subtype + " ", (subtype == "Goblin" ? "Bird" : "Goblin") + " ");
            yield return expected.Keywords.Length > 0
                ? Once(" with " + Regex.Match(text, " with ([a-z, ]+)\\.").Groups[1].Value, "")
                : Once("creature token" + (expected.Count > 1 ? "s" : ""),
                    "creature token" + (expected.Count > 1 ? "s" : "") + " with vigilance");
            if (expected.Name is { } name)
                yield return Once($"create {name}, a legendary ", $"create {name} Twin, a legendary ");
            else
            {
                var count = Regex.Match(text, "create (an|a|two|three|four|five|six|seven|eight|nine|ten) ").Groups[1].Value;
                yield return expected.Count == 1
                    ? Once("create " + count + " ", "create two ").Replace("creature token", "creature tokens", StringComparison.Ordinal)
                    : Once("create " + count + " ", "create a ").Replace("creature tokens", "creature token", StringComparison.Ordinal);
            }

            string Once(string found, string put)
            {
                var at = text.IndexOf(found, StringComparison.Ordinal);
                Assert.True(at >= 0, $"{text} has no {found}");
                return string.Concat(text.AsSpan(0, at), put, text.AsSpan(at + found.Length)).Replace(',', '^');
            }
        }
    }

    // A card beside its own anthem changes its token: with the line alone the token is exactly as printed, and on the card
    // it has at least what the line prints.
    private static void Matches(Permanent token, Player you, Expected expected, bool alone)
    {
        Assert.Same(you, token.Controller);
        Assert.Equal(expected.Name ?? string.Join(' ', expected.Subtypes.Select(SubtypeNames.Printed)) + " Token", token.Name);
        Assert.Equal(expected.Name is not null, token.HasEffectiveSupertype(CardSupertype.Legendary));
        var made = Assert.IsType<Creature>(token);
        Assert.Equal((expected.Power, expected.Toughness), alone
            ? (token.GetEffectivePower(), token.GetEffectiveToughness()) : (made.BasePower, made.BaseToughness));
        Assert.Equal(expected.Colors.Order(), token.GetEffectiveColors().Order());
        var types = expected.Extra is { } extra ? new[] { CardType.Creature, extra } : [CardType.Creature];
        Assert.Equal(types.Order(), CurrentCharacteristics.Types(token).Order());
        if (expected.Keywords.Contains("changeling"))
            Assert.All(expected.Subtypes, subtype => Assert.Contains(subtype, token.GetEffectiveSubtypes()));
        else
            Assert.Equal(expected.Subtypes.Order(), token.GetEffectiveSubtypes().Order());
        foreach (var keyword in alone ? Keywords : expected.Keywords)
            Assert.Equal(expected.Keywords.Contains(keyword),
                token.HasEffectiveKeyword(char.ToUpperInvariant(keyword[0]) + keyword[1..]));
    }

    private static readonly string[] Keywords =
    [
        "flying", "reach", "vigilance", "trample", "haste", "first strike", "double strike", "deathtouch", "lifelink",
        "menace", "hexproof", "indestructible", "defender", "prowess", "changeling",
    ];
}
