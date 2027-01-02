using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The proof of <see cref="TargetedRemovalSpellFamily"/> (line-shape proof design 4.5): an instant whose only instruction is
/// the reading is cast in the board of <see cref="TargetedRemovalSpellGame"/> with a regeneration shield on its target.
/// </summary>
public sealed class TargetedRemovalSpellProof : WholeLineProof<TargetedRemovalSpellFamily>
{
    private const string Fixture = "Removal Fixture";
    private const string Offered = "offered";
    private const string Expected = "expected";
    private const string Picked = "picked";
    private const string TooLarge = "too-large";
    private const string Original = "original";

    public override string PartitionOf(LineReading node) => TargetedRemovalSpellFamily.PartitionOf(node);

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = Fixture, TypeLine = "Instant", Layout = "normal", ManaCost = Mana(node), OracleText = Family.TryRender(node) ?? "",
    };

    private static string Mana(LineReading node)
    {
        var words = TargetedRemovalSpellGame.Parts(node).Words;
        return TargetedRemovalSpellGame.AnnouncesExactCount(words) || TargetedRemovalSpellGame.UsesComparisonX(words) ? "{X}" : "{0}";
    }

    // The bound the games judge by is the reading's own, whatever is played.
    public override void Arrange(LineReading node, Scene scene) => scene.Facts[Original] = node;

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var you = scene.You;
        game.SetTurn(you);
        var (_, originalWords, _) = TargetedRemovalSpellGame.Parts((LineReading)scene.Facts[Original]!);
        // CR 509.1h: the caster can target their own blocked attacker when the words do not restrict control.
        await TargetedRemovalSpellGame.Board(game, you, combat: true, casterAttacks: originalWords == "target blocked creature",
            snowLands: originalWords.Contains("snow land", StringComparison.Ordinal));
        var mana = Mana(node);
        var definition = CardDefinition.Instant(Fixture, mana);
        if (mana == "{X}")
        {
            var words = TargetedRemovalSpellGame.Parts(node).Words;
            game.Script(you).QueueX(TargetedRemovalSpellGame.UsesComparisonX(words)
                ? TargetedRemovalSpellGame.ComparisonX : TargetedRemovalSpellGame.Picks(words));
            game.AddMana(you, "2");
        }
        var spell = Family.DefineSpell(node)!;
        if (!omitLine) definition.Spell(targets => targets.Target(spell.Targets[0]), spell.Effect);
        var card = game.Place(you, DefinitionBuild.Build(definition.Build(), you), ZoneType.Hand);
        game.Script(you).OtherTargets = request =>
        {
            var offered = request.LegalCandidates.OfType<Permanent>().ToList();
            scene.Facts[Offered] = offered;
            var first = TargetedRemovalSpellGame.Aim((LineReading)scene.Facts[Original]!, offered, you);
            var (_, words, _) = TargetedRemovalSpellGame.Parts(node);
            List<Permanent> picked =
                [first, .. offered.Where(p => p != first).Take(TargetedRemovalSpellGame.Picks(words) - 1)];
            foreach (var permanent in picked) permanent.AddRegenerationShield();
            scene.Facts[Picked] = picked;
            return [.. picked];
        };
        (await game.CastAsync(you, card)).Should().BeTrue("the fixture instant is cast");
        await game.ResolveAsync();
        if (TargetedRemovalSpellGame.AtMost((LineReading)scene.Facts[Original]!) is not { } most) return;

        // A second one at the smallest permanent beyond the bound.
        var again = game.Place(you, DefinitionBuild.Build(definition.Build(), you), ZoneType.Hand);
        game.Script(you).OtherTargets = request =>
        {
            var large = TargetedRemovalSpellGame.Pick([.. request.LegalCandidates.OfType<Permanent>()
                .Where(p => p.GetEffectiveManaValue() > most).OrderBy(p => p.GetEffectiveManaValue())], you);
            large.AddRegenerationShield();
            scene.Facts[TooLarge] = large;
            return [large];
        };
        (await game.CastAsync(you, again)).Should().BeTrue("the second fixture instant is cast");
        await game.ResolveAsync();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var (_, words, _) = TargetedRemovalSpellGame.Parts(node);
        var picked = scene.Facts.GetValueOrDefault(Picked) as List<Permanent>;
        picked.Should().NotBeNull("a target is asked for");
        picked.Should().HaveCount(TargetedRemovalSpellGame.Picks(words));
        // What the words name before the spell resolved: what is there now, and the picks wherever they went.
        var named = TargetedRemovalSpellGame.Named(scene.Game, scene.You, words);
        var offered = (IReadOnlyList<Permanent>)scene.Facts[Offered]!;
        offered.Where(p => !picked!.Contains(p) && p.Zone == ZoneType.Battlefield).Select(TargetedRemovalSpellGame.Id).Should()
            .BeEquivalentTo(named.Where(p => !picked!.Contains(p)).Select(TargetedRemovalSpellGame.Id));
        foreach (var permanent in picked!) TargetedRemovalSpellGame.Removed(scene.Game, permanent, node);
        if (scene.Facts.GetValueOrDefault(TooLarge) is Permanent large) TargetedRemovalSpellGame.Removed(scene.Game, large, node);
    }

    /// <summary>The other verb, the regeneration sentence the other way, "you don't control" the other way and the bound the
    /// other way round.</summary>
    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var parts = node.Parameters.Split(';');
        LineReading With(params string[] changed) => node with { Parameters = string.Join(';', changed) };
        var words = parts[1];

        if (TargetedRemovalSpellGame.AnnouncesExactCount(words))
            yield return With([parts[0], "three" + words[1..], .. parts.Skip(2)]);
        yield return With([parts[0] == TargetedRemovalSpellFamily.Destroys ? TargetedRemovalSpellFamily.Exiles
            : TargetedRemovalSpellFamily.Destroys, words]);
        if (TargetedRemovalSpellGame.AtMost(node) is { } most)
        {
            yield return With(parts[0], words);
            yield return With(parts[0], words, $"at-most={most + 1}");
            yield return With(parts[0], words, $"at-most={most - 1}");
        }
        else if (parts[0] == TargetedRemovalSpellFamily.Destroys)
            yield return parts.Length > 2 ? With(parts[0], words) : With(parts[0], words, "no-regeneration");
        // Only the caster's opponent attacks, so for "attacking" alone the words with "you don't control" name the same creatures.
        if (!words.Contains("attacking", StringComparison.Ordinal) || words.Contains("blocking", StringComparison.Ordinal))
            yield return With([parts[0], words.EndsWith(" you don't control", StringComparison.Ordinal)
                ? words[..^" you don't control".Length] : words + " you don't control", .. parts.Skip(2)]);
        if (words.Contains(" or greater", StringComparison.Ordinal))
            yield return With([parts[0], words.Replace(" or greater", " or less", StringComparison.Ordinal), .. parts.Skip(2)]);
        if (words.Contains(" or less", StringComparison.Ordinal))
            yield return With([parts[0], words.Replace(" or less", " or greater", StringComparison.Ordinal), .. parts.Skip(2)]);
    }
}
