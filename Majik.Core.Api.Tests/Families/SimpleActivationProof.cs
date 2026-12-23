using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Every reading of <see cref="SimpleActivationFamily"/> on a fixture card: the costs its words ask for are
/// arranged, the ability is activated and resolved, and every seat is compared with what the words say.</summary>
public sealed partial class SimpleActivationProof : WholeLineProof<SimpleActivationFamily>
{
    private const string Original = "original";

    [GeneratedRegex(@"You gain (?<n>[0-9]+) life")]
    private static partial Regex Gain();

    public override string PartitionOf(LineReading node) => Family.PartitionOf(node);

    private static string Line(LineReading node) => node.Parameters[(node.Parameters.IndexOf(';') + 1)..];

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = node.Self ?? "Activation fixture",
        TypeLine = "Artifact Enchantment Land Creature — Aura",
        OracleText = Family.TryRender(node),
    };

    public override void Arrange(LineReading node, Scene scene) => scene.Facts[Original] = node;

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var (game, you) = (scene.Game, scene.You);
        var original = (LineReading)scene.Facts[Original]!;
        var line = Line(original);
        // The source is every kind of permanent the line may call itself.
        var builder = CardDefinition.Creature(Host(original).Name, "{1}", 2, 2);
        foreach (var (word, type) in new[] { ("this artifact", CardType.Artifact), ("this enchantment", CardType.Enchantment),
            ("this land", CardType.Land) })
            if (line.Contains(word, StringComparison.Ordinal)) builder.WithType(type);
        if (!omitLine) builder.WithAbility(Family.From(node)!);
        var source = game.Place(you, (Permanent)DefinitionBuild.Build(builder.Build(), you));

        var run = new SimpleActivationGame(game, you, source, line);
        run.Arrange();
        if (source.Abilities.OfType<Majik.Core.Abilities.ActivatedAbility>().SingleOrDefault() is { } ability
            && await run.ActivateAsync(ability))
            await game.ResolveAsync();
        scene.Facts["run"] = run;
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after) =>
        ((SimpleActivationGame)scene.Facts["run"]!).Check();

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var (partition, line) = (Family.PartitionOf(node), Line(node));
        LineReading With(string changed, string? part = null) => node with { Parameters = $"{part ?? partition};{changed}" };

        yield return With("{1}, " + line);
        var colon = line.IndexOf(": ", StringComparison.Ordinal);
        var (costs, effect) = (line[..colon], line[colon..]);
        if (!costs.Contains("{T}", StringComparison.Ordinal)) yield return With("{T}, " + line);
        yield return With(line.Contains(" Activate only ", StringComparison.Ordinal)
            ? line[..line.IndexOf(" Activate only ", StringComparison.Ordinal)]
            : line + " Activate only as a sorcery.");
        if (effect.Contains("Draw a card", StringComparison.Ordinal))
            yield return With(costs + effect.Replace("Draw a card", "Draw two cards", StringComparison.Ordinal));
        else if (effect.Contains("Draw ", StringComparison.Ordinal))
            yield return With(costs + Regex.Replace(effect, "Draw [a-z]+ cards", "Draw a card"));
        else
            yield return With(costs + Gain().Replace(effect, m => $"You gain {int.Parse(m.Groups["n"].Value) + 1} life"));
        yield return With(line, partition == SimpleInstructionRows.Draw ? SimpleInstructionRows.GainLife : SimpleInstructionRows.Draw);
    }
}
