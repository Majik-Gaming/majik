using System.Globalization;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Every reading of <see cref="TargetedDamageActivationFamily"/> on a fixture permanent, played by
/// <see cref="TargetedDamageActivationGame"/> against the words of the line.</summary>
public sealed class TargetedDamageActivationProof : WholeLineProof<TargetedDamageActivationFamily>
{
    private const string Fixture = "Damage Activation Fixture";
    private const string Original = "original";

    public override string PartitionOf(LineReading node) => Family.PartitionOf(node);

    private static string Line(LineReading node) => node.Parameters[(node.Parameters.IndexOf(';') + 1)..];

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = node.Self ?? Fixture, TypeLine = "Artifact Enchantment Land Creature — Aura Equipment",
        OracleText = Family.TryRender(node),
    };

    public override void Arrange(LineReading node, Scene scene) => scene.Facts[Original] = node;

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var (game, you) = (scene.Game, scene.You);
        var original = (LineReading)scene.Facts[Original]!;
        // The source's power must differ from the mana value of the sacrificed artifact (Mind Stone).
        var builder = CardDefinition.Creature(Host(original).Name, "{1}", 4, 5)
            .WithType(CardType.Artifact).WithType(CardType.Enchantment).WithType(CardType.Land);
        if (!omitLine) builder.WithAbility(Family.From(node)!);
        var card = builder.Build();
        var source = game.Place(you, (Permanent)DefinitionBuild.Build(card, you));
        await TargetedDamageActivationGame.PlayLine(game, you, source, Line(original));

        var words = TargetedDamageActivationGame.Printed.Of(Line(original));
        // Where the words also name a player, a permanent is dealt it too.
        if (words.MayBeAPlayer && words.MayBeAPermanent)
            await Again(card, Line(original), TargetedDamageActivationGame.Twist.AtAPermanent);
        if (words.Words == "any target")
            await Again(card, Line(original), TargetedDamageActivationGame.Twist.AtABattle);
        // Where a foe attacks, "attacking creature" and its narrowings offer the same ones.
        if (words.Words.Contains("attacking", StringComparison.Ordinal))
            await Again(card, Line(original), TargetedDamageActivationGame.Twist.YouAttack);
    }

    private static async Task Again(CardDefinition card, string line, TargetedDamageActivationGame.Twist twist)
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(card, game.Alice));
        await TargetedDamageActivationGame.PlayLine(game, game.Alice, source, line, twist);
    }

    // The game asserts as it plays.
    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after) { }

    /// <summary>One more damage and one fewer, one more mana, a restriction the other way and the other targets.</summary>
    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var (partition, line) = (Family.PartitionOf(node), Line(node));
        var printed = TargetedDamageActivationGame.Printed.Of(line);
        LineReading With(string changed, string? part = null) => node with { Parameters = $"{part ?? partition};{changed}" };
        var deals = line.IndexOf(" deals ", StringComparison.Ordinal) + " deals ".Length;
        var to = line.IndexOf(" damage to ", StringComparison.Ordinal);
        string Amount(string amount) => line[..deals] + amount + line[to..];
        if (printed.ObjectAmount.Length > 0)
        {
            yield return With(line.Replace("damage equal to " + printed.ObjectAmount, "1 damage", StringComparison.Ordinal));
            var differentObject = printed.ObjectAmount.StartsWith("the sacrificed ", StringComparison.Ordinal)
                ? "its power" : "the sacrificed creature's power";
            yield return With(line.Replace(printed.ObjectAmount, differentObject, StringComparison.Ordinal));
            var differentValue = printed.ObjectAmount switch
            {
                "its power" => "its toughness",
                "its toughness" => "its power",
                "the sacrificed artifact's mana value" => "the sacrificed artifact's power",
                _ => "the sacrificed creature's toughness",
            };
            yield return With(line.Replace(printed.ObjectAmount, differentValue, StringComparison.Ordinal));
        }
        else if (!printed.HasX)
        {
            yield return With(Amount((printed.Amount + 1).ToString(CultureInfo.InvariantCulture)));
            yield return With(Amount((printed.Amount - 1).ToString(CultureInfo.InvariantCulture)));
            yield return With(Amount("X"));
        }
        else yield return With(Amount("3"));
        yield return With("{1}, " + line);
        if (line.Contains(SharedActivationTiming.Rider, StringComparison.Ordinal))
            foreach (var changed in SharedActivationTiming.Mutations(line)) yield return With(changed);
        else
        {
            var restriction = line.IndexOf(" Activate only ", StringComparison.Ordinal);
            yield return With(restriction < 0 ? line + " Activate only as a sorcery." : line[..restriction]);
        }
        var other = printed.Words == "any target" ? "target creature" : "any target";
        yield return With(line.Replace(" to " + printed.Words, " to " + other, StringComparison.Ordinal),
            other == "any target" ? TargetedDamageActivationFamily.AnyTargetPartition
                : TargetedDamageActivationFamily.PermanentPartition);
    }
}
