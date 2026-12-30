using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Play the exact generated operation for each printed target reading. The original reading supplies the
/// expected targets independently of the played definition, including a land that is also an artifact (CR 110.4, 115.1a).</summary>
public sealed class DestroyTargetProof : WholeLineProof<DestroyTargetFamily>
{
    private const string Fixture = "Destruction Fixture";

    public override string PartitionOf(LineReading node) => DestroyTargetFamily.PartitionOf(node);

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = Fixture, TypeLine = IsActivation(node) ? "Creature" : "Instant", Layout = "normal",
        ManaCost = "{1}", OracleText = Family.TryRender(node) ?? "",
    };

    public override void Arrange(LineReading node, Scene scene) => scene.Facts[Fixture] = node;

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var original = (LineReading)scene.Facts[Fixture]!;
        var activation = IsActivation(original);
        if (IsActivation(node) != activation || node.Rest != original.Rest) throw new NotSupportedException("A spell reading is not an activated ability.");
        var kinds = Kinds(original);
        var game = scene.Game;
        var board = new Dictionary<string, Permanent>(StringComparer.Ordinal);
        foreach (var (kind, name) in DestroyTargetLinesInAGameTests.Example)
            board.Add(kind, await DestroyTargetLinesInAGameTests.Arrive(game, game.Bob, name));
        var artifactLand = game.Place(game.Bob, "Darksteel Citadel");
        var selected = board[kinds[0]];
        var expected = kinds.Select(kind => (ICard)board[kind]).ToList();
        if (original.Parameters != Nonland && (kinds.Contains("artifact") || kinds.Contains("land"))) expected.Add(artifactLand);

        var builder = activation ? CardDefinition.Creature(Fixture, "{1}", 2, 2) : CardDefinition.Instant(Fixture, "{1}");
        if (!omitLine)
        {
            if (activation) builder.WithAbility(Family.Define(node)!.Value.Single());
            else builder.WithSpell(Family.DefineSpell(node)!);
        }
        var source = game.Place(scene.You, (Card)DefinitionBuild.Build(builder.Build(), scene.You),
            activation ? ZoneType.Battlefield : ZoneType.Hand);
        (await Use(game, scene.You, source, selected, activation)).Should().BeTrue();
        selected.Zone.Should().Be(ZoneType.Battlefield, "the target waits for resolution (CR 608.2b)");
        source.Zone.Should().Be(activation ? ZoneType.Graveyard : ZoneType.Stack, "sacrifice is paid during activation (CR 602.2b)");
        var request = game.Script(scene.You).TargetRequestsSeen.Should().ContainSingle().Which;
        (request.MinTargets, request.MaxTargets).Should().Be((1, 1));
        request.LegalCandidates.ToHashSet(ReferenceEqualityComparer.Instance).SetEquals(expected).Should().BeTrue();
        await game.ResolveAsync();

        selected.Zone.Should().Be(ZoneType.Graveyard);
        board.Values.Where(card => !ReferenceEquals(card, selected)).Should().OnlyContain(card => card.Zone == ZoneType.Battlefield);
        artifactLand.Zone.Should().Be(ZoneType.Battlefield);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        after[0].Graveyard.Should().ContainSingle().Which.Should().Be(Fixture);
        after[1].Graveyard.Should().ContainSingle().Which.Should().Be(DestroyTargetLinesInAGameTests.Example[Kinds(node)[0]]);
        after.Seats.Select(seat => seat.Life).Should().Equal(before.Seats.Select(seat => seat.Life));
        scene.You.ManaPool.IsEmpty.Should().BeTrue();
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        if (!IsActivation(node))
        {
            var kinds = Kinds(node);
            var other = DestroyTargetLinesInAGameTests.Types.FirstOrDefault(type => !kinds.Contains(type));
            if (other is not null) yield return node with { Parameters = other };
            if (kinds.Count > 1) yield return node with { Parameters = kinds[0] };
            if (node.Parameters == Nonland) yield return node with { Parameters = "listed " + Nonland };
        }
        yield return node with { Parameters = "paid-sacrifice;creature" };
        yield return node with { Parameters = "artifact or instant" };
    }

    private static readonly string Nonland = string.Join(" or ", DestroyTargetLinesInAGameTests.Types.Where(type => type != "land"));

    private static IReadOnlyList<string> Kinds(LineReading reading) => IsActivation(reading) ? ["artifact", "enchantment"]
        : reading.Parameters.StartsWith("listed ", StringComparison.Ordinal)
            ? reading.Parameters["listed ".Length..].Split(" or ") : reading.Parameters.Split(" or ");

    internal static bool IsActivation(LineReading node) => DestroyTargetFamily.PartitionOf(node) == DestroyTargetFamily.SacrificePartition;

    internal static async Task<bool> Use(TestGame game, Player caster, Card source, Permanent target, bool activation)
    {
        game.AddMana(caster, activation ? "{1}" : SpellLines.Mana(source.ManaCost));
        if (!activation) return await game.CastAsync(caster, source, target);
        return source is Permanent permanent && permanent.EffectiveAbilities.OfType<ActivatedAbility>().SingleOrDefault() is { } ability
            && await game.ActivateAsync(caster, ability, target);
    }
}
