using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Plays the reading in a Commander game. "You" have partners of two colors each, the other seat has a commander of
/// colors none of theirs share with it, so the mana made is exactly the colors of the combined identity (CR 903.4,
/// 702.124c): taking the other seat's identity, one commander's alone, or any color, gives another set.
/// </summary>
public sealed class CommanderIdentityManaProof : WholeLineProof<CommanderIdentityManaFamily>
{
    private const string Fixture = "Mana Fixture";
    private const string Made = "made";

    public override string PartitionOf(LineReading node) => "";

    protected override CardEntity Host(LineReading node) => new() { Name = Fixture, TypeLine = "Artifact" };

    /// <summary>Partners of {G}{U} and {W}{B}, against a commander of {R}{W}.</summary>
    public override Scene NewScene() => new([CommanderIdentityManaGames.Partners, [CommanderIdentityManaGames.Aurelia]]);

    public override void Arrange(LineReading node, Scene scene) { }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var definition = CardDefinition.Artifact(Fixture, "{0}");
        if (!omitLine)
            definition.WithAbility(Family.Define(node)!.Value.Single());
        var artifact = (Permanent)scene.Game.Place(scene.You, DefinitionBuild.Build(definition.Build(), scene.You));
        scene.Facts[Made] = await CouldProduceManaGames.TapForEach(scene.Game, scene.You, artifact);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after) =>
        scene.Facts[Made].Should().Be("WUBG");

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = "any color" };
        yield return node with { Parameters = node.Parameters + "s" };
        yield return node with { Parameters = "" };
    }
}

/// <summary>The commanders of the family's games, and the colors of each.</summary>
internal static class CommanderIdentityManaGames
{
    /// <summary>Partners (CR 702.124): {G}{U} and {W}{B}.</summary>
    public static readonly string[] Partners = ["Thrasios, Triton Hero", "Tymna the Weaver"];

    /// <summary>{R}{W}.</summary>
    public const string Aurelia = "Aurelia, the Warleader";

    /// <summary>{U}{B}{G}.</summary>
    public const string Tasigur = "Tasigur, the Golden Fang";

    /// <summary>{W}{U}{B}.</summary>
    public const string Zur = "Zur the Enchanter";

    /// <summary>No color at all.</summary>
    public const string Kozilek = "Kozilek, the Great Distortion";

    /// <summary>The colors of each seat of a game made by <see cref="Seats"/>, in seat order, in WUBRG order.</summary>
    public static readonly string[] Identities = ["WR", "UBG", "WUB"];

    /// <summary>The first three seats' commanders: no two seats share an identity, and no seat's is another's subset.</summary>
    public static string[]?[] Seats => [[Aurelia], [Tasigur], [Zur]];

    /// <summary>The colors of <paramref name="you"/>'s identity as a sorted WUBRG string.</summary>
    public static string Sorted(string colors) => new([.. "WUBRG".Where(colors.Contains)]);

    /// <summary>What a seat of <see cref="Seats"/> makes: its identity in WUBRG order.</summary>
    public static string MadeBy(TestGame game, Player you) => Sorted(Identities[game.Game.PlayersAsSetUp.ToList().IndexOf(you)]);
}
