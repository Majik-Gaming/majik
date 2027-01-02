using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The proof of <see cref="TargetControllerSpellFamily"/> (line-shape proof design 4.5): an instant whose only paragraph is
/// the reading is cast on a foe's permanent in the board of <see cref="TargetControllerSpellGame"/>.
/// </summary>
public sealed class TargetControllerSpellProof : WholeLineProof<TargetControllerSpellFamily>
{
    private const string Fixture = "Rider Fixture";
    private const string Picked = "picked";
    private const string Controller = "controller";
    private const string Counted = "counted";
    private const string Before = "before";

    public override string PartitionOf(LineReading node) => TargetControllerSpellFamily.PartitionOf(node);

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = node.Self ?? Fixture, TypeLine = "Instant", Layout = "normal", ManaCost = "{0}",
        OracleText = Family.TryRender(node) ?? "",
    };

    public override void Arrange(LineReading node, Scene scene) => scene.Facts["printed"] = Words(node);

    private static string Words(LineReading node) => node.Parameters[(node.Parameters.IndexOf(';') + 1)..];

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var words = (string)scene.Facts["printed"]!;
        if (words.Contains(" discards ", StringComparison.Ordinal))
        {
            var frame = omitLine ? null : Family.DefineSpell(node);
            await TargetControllerDiscardGame.Play(words, Variant.Plain, async (g, caster, targets) =>
            {
                var fixture = CardDefinition.Instant(Fixture, "{0}");
                if (frame is not null) fixture.Spell(t => t.Target(frame.Targets[0]), frame.Effect);
                var spellCard = g.Place(caster, DefinitionBuild.Build(fixture.Build(), caster), ZoneType.Hand);
                (await g.CastAsync(caster, spellCard, frame is null ? [] : targets)).Should().BeTrue();
                return spellCard.Should().BeAssignableTo<Card>().Subject;
            });
            return;
        }
        var game = scene.Game;
        var you = scene.You;
        game.SetTurn(you);
        var stackTarget = TargetControllerSpellGame.IsCounter(words);
        if (stackTarget)
        {
            await TargetSpellBatchGame.CastTarget(game, game.Bob, 3);
            game.Script(you).QueueTargets([game.Services.Stack.GetAll().Single()]);
        }
        else await TargetControllerSpellGame.Board(game, TargetControllerSpellGame.BoardExtra(words));
        await TargetControllerSpellGame.DeclareAttackers(game, you, game.Bob, words);
        // Named apart from any card: a name in the records is refused or played by them.
        var definition = CardDefinition.Instant(Fixture, "{0}");
        var spell = Family.DefineSpell(node)!;
        if (!omitLine) definition.Spell(targets => targets.Target(spell.Targets[0]), spell.Effect);
        var card = game.Place(you, DefinitionBuild.Build(definition.Build(), you), ZoneType.Hand);
        Permanent? picked = null;
        if (!stackTarget) game.Script(you).OtherTargets = request =>
        {
            picked = TargetControllerSpellGame.Pick([.. request.LegalCandidates.OfType<Permanent>()], you);
            return [picked];
        };
        (await game.CastAsync(you, card)).Should().BeTrue("the fixture instant is cast");
        if (picked is not null)
        {
            var controller = picked.Controller!;
            scene.Facts[Picked] = picked;
            var debt = TargetControllerSpellGame.Owed(words);
            if (picked is Creature && debt.CountedLife is "its power" or "its toughness")
                ObjectAmountWitness.SeparateBody(game, picked);
            scene.Facts[Controller] = debt.ForCaster ? you : controller;
            scene.Facts[Counted] = debt.AmountOf(picked);
            if (Words(node).Contains("may search", StringComparison.Ordinal))
                TargetControllerSpellGame.Searches(game, controller);
        }

        scene.Facts[Before] = new TargetControllerSpellGame.Before(game);
        await game.ResolveAsync();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var words = Words(node);
        if (words.Contains(" discards ", StringComparison.Ordinal)) return;
        if (TargetControllerSpellGame.IsCounter(words))
        {
            scene.Game.Bob.Zones.Graveyard.GetCards().Should().Contain(card => card.Name == "Stonecoil Serpent");
            TargetControllerSpellGame.Paid(scene.Game, (TargetControllerSpellGame.Before)scene.Facts[Before]!,
                TargetControllerSpellGame.Owed(words), scene.You, 3);
            return;
        }
        var picked = scene.Facts.GetValueOrDefault(Picked) as Permanent;
        picked.Should().NotBeNull("a target is asked for");
        picked!.Zone.Should().Be(TargetControllerSpellGame.Destination(words));
        TargetControllerSpellGame.Paid(scene.Game, (TargetControllerSpellGame.Before)scene.Facts[Before]!,
            TargetControllerSpellGame.Owed(words), (Player)scene.Facts[Controller]!, (int)scene.Facts[Counted]!);
    }

    /// <summary>The other verb, the other number or way of the second instruction, and a token of another size, colour or
    /// keyword.</summary>
    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var words = Words(node);
        var partition = PartitionOf(node);
        LineReading With(string changed) => node with { Parameters = $"{partition};{changed}" };
        LineReading Changed(string from, string to) => With(words.Replace(from, to, StringComparison.Ordinal));

        if (partition == TargetControllerSpellFamily.Discards)
        {
            yield return words.Contains(" discards a card", StringComparison.Ordinal)
                ? Changed(" discards a card", " discards two cards")
                : Changed(" discards two cards", " discards a card");
            yield break;
        }

        var destroys = words.StartsWith("destroy ", StringComparison.OrdinalIgnoreCase);
        yield return With((destroys ? "exile" : "destroy") + words[words.IndexOf(' ')..]);
        if (Regex.Match(words, @"(gains|loses|deals) (\d+) ") is { Success: true } number)
        {
            var next = (int.Parse(number.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) + 1)
                .ToString(System.Globalization.CultureInfo.InvariantCulture);
            yield return Changed(number.Value, $"{number.Groups[1].Value} {next} ");
            if (number.Groups[1].Value != "deals")
                yield return Changed(number.Value,
                    $"{(number.Groups[1].Value == "gains" ? "loses" : "gains")} {number.Groups[2].Value} ");
        }

        if (partition == TargetControllerSpellFamily.GainsLife && words.EndsWith("gains life equal to its power", StringComparison.Ordinal))
            yield return Changed("gains life equal to its power", "gains 9 life");
        if (words.EndsWith("gain life equal to its power", StringComparison.OrdinalIgnoreCase))
            yield return Changed("its power", "its toughness");
        if (words.EndsWith("gain life equal to its toughness", StringComparison.OrdinalIgnoreCase))
            yield return Changed("its toughness", "its power");
        if (Regex.IsMatch(words, " creates an? "))
            yield return With(Regex.Replace(words, @" creates an? (.+?) token\b", " creates two $1 tokens"));
        if (words.Contains(" creates two ", StringComparison.Ordinal))
            yield return With(Regex.Replace(words, @" creates two (.+?) tokens\b", " creates a $1 token"));
        if (Regex.Match(words, @" \d+/\d+ ") is { Success: true } size)
            yield return Changed(size.Value, size.Value == " 4/4 " ? " 5/5 " : " 4/4 ");
        if (Regex.Match(words, @" (white|blue|black|red|green) ") is { Success: true } color)
            yield return Changed(color.Value, color.Groups[1].Value == "green" ? " white " : " green ");
        if (words.EndsWith(" with flying", StringComparison.Ordinal)) yield return With(words[..^" with flying".Length]);
        if (partition == TargetControllerSpellFamily.Search)
            yield return words.Contains(" tapped", StringComparison.Ordinal) ? Changed(" tapped", "")
                : Changed("onto the battlefield", "onto the battlefield tapped");
    }
}
