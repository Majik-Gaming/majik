using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The proof of <see cref="FlashPermissionFamily"/>. A permanent with the reading's ability is on the battlefield on an
/// opponent's turn, and the caster holds spells of many types, subtypes and colours: exactly those the printed words name
/// are offered. The expectation is worked from the words and the probes' own characteristics, not from the engine's
/// filter, so a mutant that names another set of spells gives another offer.
/// </summary>
public sealed class FlashPermissionProof : WholeLineProof<FlashPermissionFamily>
{
    private const string Fixture = "Flash Permission Fixture";
    private const string Probes = "probes";

    /// <summary>The probe spells and what is printed on each.</summary>
    internal static readonly (string Name, string Characteristics)[] Held =
    [
        ("Rampant Growth", "sorcery green"),
        ("Divination", "sorcery blue"),
        ("Grizzly Bears", "creature green"),
        ("Hill Giant", "creature red"),
        ("Brimstone Dragon", "creature Dragon red"),
        ("The Whizzer, Classic Speedster", "creature Hero red"),
        ("Gnarled Mass", "creature Spirit green"),
        ("Coral Merfolk", "creature Merfolk blue"),
        ("Stonework Puma", "artifact creature Ally colorless"),
        ("Affa Protector", "creature Ally white"),
        ("Eldrazi Devastator", "creature colorless"),
        ("Mind Stone", "artifact colorless"),
        ("Adventuring Gear", "artifact Equipment colorless"),
        ("Pacifism", "enchantment Aura white"),
    ];

    /// <summary>Whether a spell with these characteristics is one of the words' spells: "A spells and B" is either,
    /// "A and B" is either, and a colour before a type is both.</summary>
    internal static bool Names(string words, string characteristics)
    {
        var has = characteristics.Split(' ');
        return words.Split([" spells and ", " and "], StringSplitOptions.None).Any(term => term.Split(' ').All(has.Contains));
    }

    public override string PartitionOf(LineReading node) => FlashPermissionFamily.PartitionOf(node);

    protected override CardEntity Host(LineReading node) => new() { Name = Fixture, TypeLine = "Artifact" };

    public override void Arrange(LineReading node, Scene scene)
    {
        var game = scene.Game;
        game.Place(game.Bob, "Grizzly Bears");
        game.SetTurn(game.Bob, StepStateType.Upkeep, turn: 2);
        scene.Facts[Probes] = Held.Select(probe => game.Place(scene.You, probe.Name, ZoneType.Hand)).ToList();
        game.AddMana(scene.You, "9WWUUBBRRRGG");
    }

    protected override Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var definition = CardDefinition.Artifact(Fixture, "{0}");
        if (!omitLine) definition.WithAbility(Family.Define(node)!.Value.Single());
        scene.Game.Place(scene.You, DefinitionBuild.Build(definition.Build(), scene.You));
        var held = (IReadOnlyList<ICard>)scene.Facts[Probes]!;
        scene.Facts["offered"] = held.Select(card => YevaInAGameTests.Offered(scene.Game, scene.You, card)).ToList();
        return Task.CompletedTask;
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var offered = (IReadOnlyList<bool>)scene.Facts["offered"]!;
        offered.Should().Equal(Held.Select(probe => Names(node.Parameters, probe.Characteristics)),
            $"only {node.Parameters} spells have the permission");
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node) =>
        new[] { "sorcery", "creature", "artifact", "Hero", "Dragon", "green creature", "sorcery spells and Dragon" }
            .Where(words => words != node.Parameters)
            .Select(words => node with { Parameters = words });
}
