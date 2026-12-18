using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Exercises every reading in one game. Each land that a reading does not read makes a color none of the lands it does
/// read makes, and there is a Wastes on each side, so reading another scope, or types for colors, gives another set.
/// </summary>
public sealed class CouldProduceManaProof : WholeLineProof<CouldProduceManaFamily>
{
    private const string Fixture = "Mana Fixture";
    private const string Made = "made";

    public override string PartitionOf(LineReading node) => CouldProduceManaFamily.PartitionOf(node);

    protected override CardEntity Host(LineReading node) => new() { Name = Fixture, TypeLine = "Artifact" };

    public override void Arrange(LineReading node, Scene scene)
    {
        CouldProduceManaGames.Place(scene.Game, scene.You, CouldProduceManaGames.Mine);
        CouldProduceManaGames.Place(scene.Game, scene.Game.Bob, CouldProduceManaGames.Theirs);
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var definition = CardDefinition.Artifact(Fixture, "{0}");
        if (!omitLine)
            definition.WithAbility(Family.Define(node)!.Value.Single());
        var artifact = (Permanent)scene.Game.Place(scene.You, DefinitionBuild.Build(definition.Build(), scene.You));
        scene.Facts[Made] = await CouldProduceManaGames.TapForEach(scene.Game, scene.You, artifact);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after) =>
        scene.Facts[Made].Should().Be(node.Parameters switch
        {
            "opponent;colors" => "R",
            "opponent;types" => "RC",
            "you;colors" => "UBG",
            "you;types" => "UBGC",
            "basic;colors" => "G",
            "basic;types" => "GC",
            _ => throw new NotSupportedException(node.Parameters),
        });

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var parts = node.Parameters.Split(';');
        foreach (var scope in new[] { "opponent", "you", "basic" }.Where(scope => scope != parts[0]))
            yield return node with { Parameters = $"{scope};{parts[1]}" };
        yield return node with { Parameters = $"{parts[0]};{(parts[1] == "colors" ? "types" : "colors")}" };
    }
}

/// <summary>The lands of the family's games, and one activation of each mana ability a permanent can use.</summary>
internal static class CouldProduceManaGames
{
    /// <summary>A basic land, a Wastes and a nonbasic land of two other colors.</summary>
    public static readonly string[] Mine = ["Forest", "Wastes", "Dimir Guildgate"];

    /// <summary>A color none of <see cref="Mine"/> makes, and a Wastes.</summary>
    public static readonly string[] Theirs = ["Mountain", "Wastes"];

    public static void Place(TestGame game, Player player, IEnumerable<string> lands)
    {
        foreach (var land in lands) game.Place(player, land);
    }

    public static List<ManaAbility> Usable(TestGame game, Permanent source)
    {
        using var scope = game.Game.EnterScope();
        return [.. source.Abilities.OfType<ManaAbility>().Where(a => a.CanActivate())];
    }

    private static void Untap(TestGame game, Permanent source)
    {
        using var scope = game.Game.EnterScope();
        if (source.IsTapped) source.Untap();
    }

    /// <summary>
    /// Taps <paramref name="source"/> once for each mana ability it can use now, untapping it in between, and returns the
    /// types of mana that reached <paramref name="you"/>'s pool, in WUBRGC order. Each activation makes one mana, or none
    /// when it is the only one and the set it reads is empty (CR 605.2, 106.5).
    /// </summary>
    public static async Task<string> TapForEach(TestGame game, Player you, Permanent source)
    {
        var made = new HashSet<char>();
        Untap(game, source);
        var usable = Usable(game, source);
        foreach (var ability in usable)
        {
            Untap(game, source);
            var before = you.ManaPool.Counts;
            (await game.ActAsync(you, new PriorityAction.ActivateManaAbility(source, ability))).Should().BeTrue();
            source.IsTapped.Should().BeTrue("{T} is the cost");
            var after = you.ManaPool.Counts;
            game.Services.Stack.IsEmpty.Should().BeTrue("a mana ability does not use the stack (CR 605.3b)");
            var added = after.Total - before.Total;
            if (added == 0)
            {
                usable.Should().ContainSingle("tapping for nothing is offered only while the set is empty");
                continue;
            }

            added.Should().Be(1);
            made.Add(after.White > before.White ? 'W' : after.Blue > before.Blue ? 'U' : after.Black > before.Black ? 'B'
                : after.Red > before.Red ? 'R' : after.Green > before.Green ? 'G' : 'C');
        }

        return new string([.. "WUBRGC".Where(made.Contains)]);
    }
}
