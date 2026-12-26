using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Each reading on a definition-built 2/2 (CR 702.73a): in the hand Gilt-Leaf Palace reveals it as an Elf card, and on the
/// battlefield it is every creature type and Elvish Archdruid pumps it.
/// </summary>
/// <remarks>
/// A characteristic is not an event, so the family has no replacement scenario: the games read the types where the card is
/// (library, graveyard, exile, hand, then the battlefield or the stack) and nothing replaces them (#5994).
/// </remarks>
public sealed class ChangelingProof : WholeLineProof<ChangelingFamily>
{
    private const string HostName = "Changeling Creature";
    private const string CaseKey = "changeling games";

    private sealed record ChangelingCase(LineReading Reading, CardDefinition Definition)
    {
        public List<Action> Checks { get; } = [];
    }

    // The written-out ability names its own card (CR 201.5), so the host has that name.
    protected override CardEntity Host(LineReading node) => new() { Name = node.Self ?? HostName, TypeLine = "Creature" };

    public override void Arrange(LineReading node, Scene scene) =>
        scene.Facts.Add(CaseKey, new ChangelingCase(node, DefinitionOf(node)));

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var games = (ChangelingCase)scene.Facts[CaseKey]!;
        var definition = omitLine ? CardDefinition.Creature(HostName, "{0}", 2, 2).Build()
            : node == games.Reading ? games.Definition : DefinitionOf(node);
        var game = scene.Game;
        var you = scene.You;
        game.Place(you, DefinitionBuild.Build(definition, you), ZoneType.Hand);
        var palace = (Permanent)game.Place(you, "Gilt-Leaf Palace", ZoneType.Hand);
        game.SetTurn(you);
        // Asked only when the hand holds an Elf card.
        game.Script(you).QueueYesNo(true);
        var played = await game.ActAsync(you, new PriorityAction.PlayLand(palace));
        var host = game.Place(you, (Creature)DefinitionBuild.Build(definition, you));
        var every = CreatureTypes(host);
        game.Place(you, "Elvish Archdruid");
        var pumped = (host.Power, host.Toughness);

        games.Checks.Add(() =>
        {
            played.Should().BeTrue();
            palace.IsTapped.Should().BeFalse("the card in the hand is an Elf card (CR 604.3)");
            every.Should().Be(Effects.CreatureTypes.AllSubtypes.Count, "it is every creature type (CR 702.73a)");
            pumped.Should().Be((3, 3), "it is another Elf");
        });
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var games = (ChangelingCase)scene.Facts[CaseKey]!;
        games.Checks.Should().NotBeEmpty();
        foreach (var check in games.Checks) check();
        ScenarioKit.Unchanged(before, after, 1);
    }

    private static int CreatureTypes(ICard card) =>
        Effects.CreatureTypes.AllSubtypes.Count(type => CurrentCharacteristics.HasSubtype(card, type));

    private CardDefinition DefinitionOf(LineReading node)
    {
        var builder = CardDefinition.Creature(HostName, "{0}", 2, 2);
        foreach (var ability in Family.Define(node)!.Value) builder.WithAbility(ability);
        return builder.Build();
    }

    /// <summary>The other reading's parameters without its words, and a parameter the family does not read.</summary>
    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with
        {
            Parameters = node.Parameters == ChangelingFamily.Printed ? ChangelingFamily.EveryType : ChangelingFamily.Printed,
        };
        yield return node with { Parameters = node.Parameters + "s" };
    }
}
