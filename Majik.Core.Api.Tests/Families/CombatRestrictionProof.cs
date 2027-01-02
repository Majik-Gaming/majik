using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// An activation restricts one object until cleanup: it can't be blocked, can't block, or can't attack or block
/// (CR 508.1c, 509.1b, 514.2). The games ask what the engine's combat rules say of that object and of one beside it.
/// </summary>
public sealed partial class CombatRestrictionProof : WholeLineProof<CombatRestrictionThisTurnFamily>
{
    internal const string Partition = CombatRestrictionThisTurnFamily.ActivatedPartition;

    internal static string Head(LineReading reading) => reading.Parameters.Split(';')[1];

    internal static string Subject(LineReading reading) => reading.Parameters.Split(';')[2];

    internal static string Verb(LineReading reading) => reading.Parameters.Split(';')[3];

    internal static string? Rider(LineReading reading) => reading.Parameters.Split(';') is [_, _, _, _, var rider] ? rider : null;

    /// <summary>The printed costs, without a flavor word.</summary>
    internal static string Costs(LineReading reading)
    {
        var head = Head(reading);
        var dash = head.IndexOf(" — ", StringComparison.Ordinal);
        return dash < 0 ? head : head[(dash + 3)..];
    }

    /// <summary>The restrictions the printed verb stands for, spelled out here rather than read from the family.</summary>
    internal static CombatRestriction[] Restrictions(string verb) => verb switch
    {
        "can't be blocked" => [CombatRestriction.CannotBeBlocked],
        "can't block" => [CombatRestriction.CannotBlock],
        "can't attack or block" => [CombatRestriction.CannotAttack, CombatRestriction.CannotBlock],
        _ => throw new ArgumentException($"'{verb}' is not a printed verb of the family.", nameof(verb)),
    };

    public override string PartitionOf(LineReading node) => node.Parameters.Split(';', 2)[0];

    private bool IsAnimation(LineReading node) =>
        PartitionOf(node) is CombatRestrictionThisTurnFamily.AnimationPartition or CombatRestrictionThisTurnFamily.LandAnimationPartition;

    // A line that names its card is read on a card of that name (CR 201.5); the others on one with any name.
    protected override CardEntity Host(LineReading node) => SpellOrBeside(node) ? SpellOrBesideHost(node) : new()
    {
        Name = node.Self is null or "This creature" or WholeLineFamily.OwnName ? "Restriction fixture" : node.Self,
        TypeLine = PartitionOf(node) switch
        {
            CombatRestrictionThisTurnFamily.AnimationPartition => "Artifact",
            CombatRestrictionThisTurnFamily.LandAnimationPartition => "Land",
            _ => Subject(node) switch
            {
                "enchanted creature" => "Enchantment — Aura",
                "equipped creature" => "Artifact — Equipment",
                // "Sacrifice this land" names the kind of fixture (CR 201.5).
                _ when Costs(node).Contains("Sacrifice this land", StringComparison.Ordinal) => "Land",
                _ when Costs(node).Contains("Sacrifice this artifact", StringComparison.Ordinal) => "Artifact",
                _ => "Creature",
            },
        },
        OracleText = Family.TryRender(node),
    };

    public override void Arrange(LineReading node, Scene scene) => scene.Facts["original"] = node;

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var (game, you, foe) = (scene.Game, scene.You, scene.Game.Bob);
        var original = (LineReading)scene.Facts["original"]!;
        if (IsAnimation(original))
        {
            await PlayAnimation(node, scene, omitLine);
            return;
        }
        if (SpellOrBeside(original))
        {
            await PlaySpellOrBeside(node, scene, omitLine);
            return;
        }
        var attached = Subject(original) == "enchanted creature";
        // Only an Aura stays on the creature it enchants (CR 704.5m, 704.5p).
        var builder = attached ? CardDefinition.Enchantment("Restriction fixture", "{1}").WithSubtype(CardSubtype.Aura)
            : Costs(original).Contains("Sacrifice this artifact", StringComparison.Ordinal)
                ? CardDefinition.Artifact("Restriction fixture", "{1}")
                : CardDefinition.Creature("Restriction fixture", "{1}", 1, 1);
        if (!omitLine) builder.WithAbility(Family.Define(node)!.Value[0]);
        var source = game.Place(you, (Permanent)DefinitionBuild.Build(builder, you));
        if (attached) source.AddAbility(new KeywordAbility("Enchant creature", source, you));
        source.ClearSummoningSickness();

        Permanent subject;
        if (Subject(original) == "this") subject = source;
        else
        {
            var seat = CombatRestrictionGames.ControllerOf(Subject(original), you, foe);
            subject = CombatRestrictionGames.Match(game, seat, Subject(original));
            // The host of the fixture, a creature, is named by the word the line prints (CR 301.5f, 303.4m).
            if (attached) source.AttachTo(subject);
        }

        var bystander = (Permanent)game.Place(subject.Controller!, "Grizzly Bears");
        var targets = CombatRestrictionGames.Targets(game, Subject(original), subject);
        scene.Facts["targets"] = targets;
        scene.Facts["bystander"] = bystander;
        CombatRestrictionGames.Fodder(game, you, Costs(original));
        CombatRestrictionGames.PayMana(game, you, Costs(original));
        CombatRestrictionGames.AnnounceX(game, you, Costs(original));
        if (source.Abilities.OfType<ActivatedAbility>().SingleOrDefault() is { } activation)
        {
            scene.Facts["sorcery"] = activation.IsSorcerySpeed;
            if (Subject(original) is not ("this" or "enchanted creature"))
                game.Script(you).QueueTargets([.. targets]);
            await game.ActivateAsync(you, activation);
        }

        await game.ResolveAsync();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var original = (LineReading)scene.Facts["original"]!;
        if (IsAnimation(original))
        {
            CheckAnimation(scene);
            return;
        }
        if (SpellOrBeside(original))
        {
            CheckSpellOrBeside(original, scene);
            return;
        }
        var expected = Restrictions(Verb(original));
        var targets = (Permanent[])scene.Facts["targets"]!;
        var effects = scene.Game.Services.Effects;
        foreach (var subject in targets)
        foreach (var restriction in Enum.GetValues<CombatRestriction>())
            effects.HasRestriction(subject, restriction).Should().Be(expected.Contains(restriction), $"{restriction} of the subject");
        var bystander = (Permanent)scene.Facts["bystander"]!;
        foreach (var restriction in expected)
            effects.HasRestriction(bystander, restriction).Should().BeFalse("only the chosen objects are restricted (CR 611.2c)");
        ((bool)scene.Facts["sorcery"]!).Should().Be(Rider(original) == "Activate only as a sorcery.");
        scene.You.ManaPool.Total.Should().Be(0);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        if (IsAnimation(node))
        {
            var land = PartitionOf(node) == CombatRestrictionThisTurnFamily.LandAnimationPartition;
            yield return node with { Parameters = node.Parameters.Replace(land ? "3/2" : "2/2", "3/3", StringComparison.Ordinal) };
            var separator = node.Parameters.IndexOf(';') + 1;
            yield return node with { Parameters = node.Parameters.Insert(separator, "{1}") };
            yield break;
        }
        if (SpellOrBeside(node))
        {
            yield return node with { Parameters = node.Parameters.Replace(" this turn.", " this combat.", StringComparison.Ordinal) };
            var verb = node.Parameters.Contains("can't be blocked", StringComparison.Ordinal) ? "can't be blocked"
                : node.Parameters.Contains("can't attack or block", StringComparison.Ordinal) ? "can't attack or block" : "can't block";
            var other = verb == "can't be blocked" ? "can't block" : "can't be blocked";
            yield return node with { Parameters = node.Parameters.Replace(verb, other, StringComparison.Ordinal) };
            yield break;
        }
        var parts = node.Parameters.Split(';');
        LineReading With(int at, string value)
        {
            var copy = parts.ToArray();
            copy[at] = value;
            return node with { Parameters = string.Join(';', copy) };
        }

        foreach (var verb in new[] { "can't be blocked", "can't block", "can't attack or block" })
            if (verb != Verb(node)) yield return With(3, verb);
        var head = Head(node);
        yield return With(1, head.EndsWith(Costs(node), StringComparison.Ordinal)
            ? head[..^Costs(node).Length] + "{1}, " + Costs(node) : "{1}, " + head);
        // Another subject: the object the reading restricts is not one of these.
        yield return With(2, Subject(node) switch
        {
            "this" => "target creature",
            "enchanted creature" => "target creature",
            _ => "target artifact creature",
        });
        yield return Rider(node) is null
            ? node with { Parameters = node.Parameters + ";Activate only as a sorcery." }
            : node with { Parameters = string.Join(';', parts.Take(4)) };
    }
}
