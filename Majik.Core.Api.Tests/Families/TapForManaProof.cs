using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Each reading of "{T}: Add [mana]." (CR 605.1a) on a one-faced artifact built from the family's definition: every option the
/// original reading prints is made by one activation of the one ability that makes it, taps the permanent, uses no stack and
/// changes nothing else (CR 605.3b, 106.4, 107.5). A reading with an ability the line does not print, or with one of its
/// options missing, fails. The order of a choice means nothing in a game, so it is not mutated here: the render test of the
/// reader holds the printed order.
/// </summary>
/// <remarks>
/// The named cards of the family are played by <see cref="TapForManaLinesInAGameTests"/>; the games here need no card, so a
/// reading is proved even when the card that prints it has another line the engine does not build yet.
/// </remarks>
public sealed class TapForManaProof : WholeLineProof<TapForManaFamily>
{
    private const string Fixture = "Tap Mana Fixture";
    private const string Original = "original reading";
    private const string Played = "activations";
    private const string Payments = "payments";
    private const string Colours = "WUBRG";

    /// <summary>What one activation of one option did, read from a game of its own.</summary>
    private sealed record Activation(
        string Option, int Abilities, int Making, bool Activated, ManaCounts Pool, ManaCounts PoolAfterAgain, bool Tapped,
        ZoneType Zone, int OnStack, bool OthersEmpty, bool LivesUnchanged);

    public override string PartitionOf(LineReading node) => TapForManaFamily.PartitionOf(node);

    // The artifact stands for a permanent whose own ordinary paragraph prints the line.
    protected override CardEntity Host(LineReading node) => new()
    {
        Name = Fixture, TypeLine = "Artifact",
        OracleText = (ChosenColor(node.Parameters) ? "As this artifact enters, choose a color.\n" : "") + Family.TryRender(node),
    };

    public override void Arrange(LineReading node, Scene scene)
    {
        scene.Facts[Original] = node;
        scene.Facts[Played] = new List<Activation>();
        scene.Facts[Payments] = new List<(bool Expected, bool Paid)>();
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var original = (LineReading)scene.Facts[Original]!;
        var played = (List<Activation>)scene.Facts[Played]!;
        var options = Expected(original.Parameters);

        // One game for each option: a permanent taps once, so each option needs a permanent that has not. The scene's own
        // game holds nothing, and its snapshot says no seat changed.
        foreach (var option in options)
        {
            var maximum = original.Parameters == CommanderCountedTapManaInAGameTests.CountWords;
            using var game = new TestGame(carol: IsCounted(original.Parameters) && !maximum ? new TestSeat() : null);
            if (maximum)
            {
                var commander = (Card)game.Place(game.Alice, "Grizzly Bears");
                game.Game.Commanders.Designate(commander, game.Alice, cards: null);
                // CR 903.3d. A greater permanent that is no commander, and a greater commander of another player, do not count.
                game.Place(game.Alice, "Hill Giant");
                var rival = (Card)game.Place(game.Bob, "Serra Angel");
                game.Game.Commanders.Designate(rival, game.Bob, cards: null);
            }
            else if (IsCounted(original.Parameters))
            {
                // The named card plays the declarations. Seed the same history here so that this game
                // can also measure the original reading against a mutant with no counted frame.
                var attacker = game.Place(game.Alice, "Grizzly Bears");
                foreach (var opponent in game.Players.Skip(1))
                    game.Services.TurnState.RecordAttackerDeclared(game.Alice.Id, attacker.Ref, opponent.Id);
            }
            played.Add(await Activate(game, option, node, omitLine));
        }

        if (Restricted(original.Parameters) is not { } subtype) return;
        var otherType = subtype == CardSubtype.Goblin ? CardSubtype.Dragon : CardSubtype.Goblin;
        var payments = (List<(bool, bool)>)scene.Facts[Payments]!;
        foreach (var (type, expected) in new[] { (subtype, true), (otherType, false) })
        {
            using var game = new TestGame();
            var source = await PutFixture(game, node, omitLine);
            var red = source.Abilities.OfType<ManaAbility>().SingleOrDefault(a => a.ManaGenerated == ManaCost.Parse("R"));
            if (red is not null) await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(source, red));
            var spell = CardDefinition.Creature("Creature Fixture", "{R}", 1, 1).WithSubtype(type).Build();
            var card = game.Place(game.Alice, DefinitionBuild.Build(spell, game.Alice), ZoneType.Hand);
            payments.Add((expected, await game.CastAsync(game.Alice, card)));
        }
    }

    private static async Task<Permanent> PutFixture(TestGame game, LineReading node, bool omitLine, string option = "")
    {
        var definition = CardDefinition.Artifact(Fixture, "{0}");
        // CR 607.2d — a color that is chosen is chosen as the artifact enters, by a real move.
        if (ChosenColor(node.Parameters)) definition.WithAbility(AsEntersChoiceDef.OfColor());
        if (!omitLine)
            foreach (var ability in new TapForManaFamily().Define(node)!.Value)
                definition.WithAbility(ability);
        var built = DefinitionBuild.Build(definition.Build(), game.Alice);
        if (!ChosenColor(node.Parameters)) return (Permanent)game.Place(game.Alice, built);
        game.Script(game.Alice).QueueChoice(_ => [(ManaColor)((int)ManaColor.White + Colours.IndexOf(option[0]))]);
        return (Permanent)await game.EnterAsync(game.Alice, built);
    }

    private static async Task<Activation> Activate(TestGame game, string option, LineReading node, bool omitLine)
    {
        var you = game.Alice;
        var artifact = await PutFixture(game, node, omitLine, option);

        var mana = ManaCost.Parse(option);
        var abilities = artifact.Abilities.ToList();
        var manaAbilities = abilities.OfType<ManaAbility>().ToList();
        var making = manaAbilities.Where(a => a.ManaGenerated == mana).ToList();
        var activated = making.Count == 1
            && await game.ActAsync(you, new PriorityAction.ActivateManaAbility(artifact, making[0]));
        var pool = you.ManaPool.Counts;
        var tapped = artifact.IsTapped;
        var zone = artifact.Zone;
        var onStack = game.Services.Stack.GetAll().Count();
        var othersEmpty = game.Players.Where(p => !ReferenceEquals(p, you)).All(p => p.ManaPool.IsEmpty);
        var livesUnchanged = game.Players.All(p => p.LifeTotal == 20);

        // Tapped, it pays {T} for nothing more (CR 107.5, 602.5b): no ability of it adds anything on a second try.
        foreach (var ability in manaAbilities)
            await game.ActAsync(you, new PriorityAction.ActivateManaAbility(artifact, ability));

        return new Activation(option, abilities.Count, making.Count, activated, pool, you.ManaPool.Counts, tapped,
            zone, onStack, othersEmpty, livesUnchanged);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var original = (LineReading)scene.Facts[Original]!;
        var played = (List<Activation>)scene.Facts[Played]!;
        var options = Expected(original.Parameters);
        var payments = (List<(bool Expected, bool Paid)>)scene.Facts[Payments]!;
        foreach (var (expected, paid) in payments)
            paid.Should().Be(expected, "the mana can pay only for the creature type printed on the line (CR 106.4)");

        played.Select(a => a.Option).Should().Equal(options, "each printed option is played once");
        foreach (var a in played)
        {
            var expected = ManaCounts.Of(ManaCost.Parse(a.Option));
            a.Abilities.Should().Be(ChosenColor(original.Parameters) ? 1 : options.Count,
                "the line makes one ability for each option and nothing else, or one for the chosen color (CR 605.1a, 607.2d)");
            a.Making.Should().Be(1, $"exactly one ability makes {a.Option}");
            a.Activated.Should().BeTrue($"the controller activates the ability that makes {a.Option}");
            a.Pool.Should().Be(expected, $"one activation adds exactly {a.Option} (CR 106.4)");
            a.Tapped.Should().BeTrue("{T} is the cost (CR 107.5)");
            a.Zone.Should().Be(ZoneType.Battlefield, "the line leaves its permanent on the battlefield");
            a.OnStack.Should().Be(0, "a mana ability does not use the stack (CR 605.3b)");
            a.OthersEmpty.Should().BeTrue("only its controller gets the mana (CR 109.5)");
            a.LivesUnchanged.Should().BeTrue("the line costs and does nothing else");
            a.PoolAfterAgain.Should().Be(expected, "a tapped permanent makes no more mana, and a choice is made once (CR 107.5)");
        }

        ScenarioKit.Unchanged(before, after, 0, 1);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        if (ChosenColor(node.Parameters))
        {
            yield return node with { Parameters = "any color" };
            yield return node with { Parameters = "W" };
            yield return node with { Parameters = "W or U" };
            yield break;
        }
        if (IsCounted(node.Parameters))
        {
            yield return node with { Parameters = "any color" };
            yield return node with { Parameters = "WW" };
            yield return node with
            {
                Parameters = node.Parameters == CommanderCountedTapManaInAGameTests.CountWords
                    ? "the number of opponents you attacked this turn" : CommanderCountedTapManaInAGameTests.CountWords,
            };
            yield break;
        }
        if (Restricted(node.Parameters) is { } subtype)
        {
            yield return node with { Parameters = subtype == CardSubtype.Goblin ? "any color;Dragon" : "any color;Goblin" };
            yield return node with { Parameters = "any color" };
            yield return node with { Parameters = "WUBRG" };
            yield break;
        }
        var options = Expected(node.Parameters).ToList();
        var mutants = new List<string?>();

        if (node.Parameters == "any color")
        {
            // Any colour as a choice of three or four, as all five at once, and as a choice of the last three. Its five colours in
            // another order are the same choice in a game, so that is no mutant.
            mutants.Add(Of(Colours.Select(c => c.ToString()).Take(3)));
            mutants.Add(Of(Colours.Select(c => c.ToString()).Take(4)));
            mutants.Add(Colours);
            mutants.Add(Of(Colours.Select(c => c.ToString()).Skip(2)));
            mutants.Add("2 of any one color");
        }
        else if (AnyOneAmount(node.Parameters) is { } amount)
        {
            // One more and one fewer mana of one colour; one mana of any colour for the least amount, which has no fewer.
            if (amount < 9) mutants.Add($"{amount + 1} of any one color");
            mutants.Add(amount > 2 ? $"{amount - 1} of any one color" : "any color");
            // The amount made at once of one colour only, as a choice of the colours, and all of them at once.
            mutants.Add(new string('W', amount));
            mutants.Add(Of(Colours.Select(c => c.ToString()).Take(3)));
            mutants.Add(Colours);
        }
        else
        {
            // Another colour, one more and one fewer of a symbol.
            var other = Colours.Concat("C").First(c => c != options[0][0] && !options.Contains(c.ToString()));
            mutants.Add(Of(options.Select((o, i) => i == 0 ? other + o[1..] : o)));
            mutants.Add(Of(options.Select((o, i) => i == options.Count - 1 ? o + o[^1] : o)));
            if (options[0].Length > 1) mutants.Add(Of(options.Select((o, i) => i == 0 ? o[..^1] : o)));
            // One option removed, one added, and a choice made at once.
            if (options.Count > 1) mutants.Add(Of(options.Take(options.Count - 1)));
            if (options.Count < 5) mutants.Add(Of(options.Append(other.ToString())));
            if (options.Count > 1) mutants.Add(string.Concat(options));
            // A fixed mana that is a choice instead, and a choice of colours that is any colour or an amount of one.
            if (options.Count == 1 && options[0].Length > 1) mutants.Add(Of(options[0].Select(c => c.ToString())));
            if (options.Count > 1) mutants.Add("any color");
            if (options.Count > 1) mutants.Add("2 of any one color");
        }

        foreach (var parameters in mutants.Where(p => p is not null && p != node.Parameters).Distinct())
            yield return node with { Parameters = parameters! };
    }

    /// <summary>The options a printed reading makes, read here and not from the family: "any color" is the five colours (CR 105.1),
    /// "3 of any one color" is each of them three times over, a choice is its options, and anything else is the one mana it
    /// prints.</summary>
    private static IReadOnlyList<string> Expected(string parameters) =>
        parameters == "any color" || ChosenColor(parameters) || Restricted(parameters) is not null ? [.. Colours.Select(c => c.ToString())]
        : IsCounted(parameters) ? [.. Colours.Select(c => new string(c, 2))]
        : AnyOneAmount(parameters) is { } amount ? [.. Colours.Select(c => new string(c, amount))]
        : parameters.Split(" or ");

    /// <summary>The number in "3 of any one color", or null for any other parameters.</summary>
    private static int? AnyOneAmount(string parameters) =>
        parameters.EndsWith(" of any one color", StringComparison.Ordinal) ? int.Parse(parameters[..parameters.IndexOf(' ')]) : null;

    private static bool IsCounted(string parameters) => parameters is "the number of opponents you attacked this turn"
        or "the number of opponents you attacked this turn;Battlefront" or CommanderCountedTapManaInAGameTests.CountWords;

    // "Of the chosen color": any of the five, chosen as the permanent entered (CR 105.4, 607.2d).
    private static bool ChosenColor(string parameters) => parameters == TapForManaFamily.ChosenColorMana;

    private static string Of(IEnumerable<string> options) => string.Join(" or ", options);

    private static CardSubtype? Restricted(string parameters) =>
        parameters.Split(';') is ["any color", var subtype] ? Enum.Parse<CardSubtype>(subtype) : null;
}
