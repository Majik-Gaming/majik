using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Every reading of <see cref="TargetedRemovalActivationFamily"/> on a fixture permanent, played by
/// <see cref="TargetedRemovalActivationGame"/> against the words of the line.</summary>
public sealed class TargetedRemovalActivationProof : WholeLineProof<TargetedRemovalActivationFamily>
{
    private const string Fixture = "Removal Activation Fixture";
    private const string Original = "original";

    public override string PartitionOf(LineReading node) => Family.PartitionOf(node);

    private static string Line(LineReading node) => node.Parameters[(node.Parameters.IndexOf(';') + 1)..];

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = node.Self ?? Fixture,
        TypeLine = "Artifact Enchantment Land Creature — Aura",
        OracleText = Family.TryRender(node),
    };

    public override void Arrange(LineReading node, Scene scene) => scene.Facts[Original] = node;

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var (game, you) = (scene.Game, scene.You);
        var original = (LineReading)scene.Facts[Original]!;
        var aura = Line(original).Contains("Sacrifice this Aura", StringComparison.Ordinal);
        var name = Host(original).Name;
        var builder = aura
            ? CardDefinition.Enchantment(name, "{1}").WithSubtype(CardSubtype.Aura)
                .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef())
            : CardDefinition.Creature(name, "{1}", 2, 2)
                .WithType(CardType.Artifact).WithType(CardType.Enchantment).WithType(CardType.Land);
        if (!omitLine) builder.WithAbility(Family.From(node)!);
        var card = builder.Build();
        var source = game.Place(you, (Permanent)DefinitionBuild.Build(card, you));
        if (aura) source.AttachTo((Permanent)game.Place(you, "Hill Giant"));
        await TargetedRemovalActivationGame.PlayLine(game, you, source, Line(original));

        // Where a foe attacks, "attacking creature" and "attacking creature you don't control" offer the same ones.
        var words = TargetedRemovalActivationGame.Printed.Of(Line(original)).Words;
        if (!words.Contains("attacking", StringComparison.Ordinal)
            || words.EndsWith(" you don't control", StringComparison.Ordinal)) return;
        using var again = new TestGame();
        var second = again.Place(again.Alice, (Permanent)DefinitionBuild.Build(card, again.Alice));
        await TargetedRemovalActivationGame.PlayLine(again, again.Alice, second, Line(original),
            TargetedRemovalActivationGame.Twist.YouAttack);
    }

    // The game asserts as it plays.
    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after) { }

    /// <summary>The other verb, the regeneration sentence the other way, one more mana, a restriction the other way and
    /// "you don't control" the other way.</summary>
    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var (partition, line) = (Family.PartitionOf(node), Line(node));
        var colon = line.IndexOf(": ", StringComparison.Ordinal);
        var (costs, effect) = (line[..colon], line[colon..]);
        LineReading With(string changed, string? part = null) => node with { Parameters = $"{part ?? partition};{changed}" };
        var destroys = partition == TargetedRemovalActivationFamily.Destroys;

        yield return With(costs + (destroys ? effect.Replace(": Destroy ", ": Exile ", StringComparison.Ordinal)
                .Replace(" It can't be regenerated.", "", StringComparison.Ordinal)
                : effect.Replace(": Exile ", ": Destroy ", StringComparison.Ordinal)),
            destroys ? TargetedRemovalActivationFamily.Exiles : TargetedRemovalActivationFamily.Destroys);
        yield return With("{1}, " + line);
        const string rider = " It can't be regenerated.";
        var sentence = effect.IndexOf('.') + 1;
        if (destroys)
            yield return With(costs + (effect.Contains(rider, StringComparison.Ordinal)
                ? effect.Replace(rider, "", StringComparison.Ordinal) : effect.Insert(sentence, rider)));
        var restriction = line.IndexOf(" Activate only ", StringComparison.Ordinal);
        const string blocksSource = " blocking this creature";
        if (effect.Contains(blocksSource, StringComparison.Ordinal))
        {
            yield return With(costs + effect.Replace(blocksSource, "", StringComparison.Ordinal));
            yield break;
        }
        yield return With(restriction < 0 ? line + " Activate only as a sorcery." : line[..restriction]);
        var words = effect[..effect.IndexOf('.')];
        const string theirs = " you don't control";
        yield return With(costs + (words.EndsWith(theirs, StringComparison.Ordinal) ? words[..^theirs.Length] : words + theirs)
            + effect[words.Length..]);
    }
}
