using System.Globalization;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Plays the printed price and each alternative independently. The witness creatures and their
/// subtypes are placed directly in the graveyard, so the fixture reads no target filter from the engine.</summary>
public sealed class GraveyardReturnActivationProof : WholeLineProof<GraveyardReturnActivationFamily>
{
    private const string Fixture = "Return Fixture";
    private const string Original = "original";

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = Fixture, TypeLine = "Land", OracleText = Family.TryRender(node),
    };

    public override void Arrange(LineReading node, Scene scene) => scene.Facts[Original] = node;

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var you = scene.You;
        var original = (LineReading)scene.Facts[Original]!;
        var parts = original.Parameters.Split(';');
        var subtype = Enum.Parse<CardSubtype>(parts[1]);
        var builder = CardDefinition.Land(Fixture);
        if (!omitLine) builder.WithAbility(Family.Define(node)!.Value.Single());
        var source = game.Place(you, DefinitionBuild.Build(builder.Build(), you));
        var creature = CardDefinition.Creature("Matching Creature", "{R}", 1, 1).WithSubtype(subtype).Build();
        var eligible = game.Place(you, DefinitionBuild.Build(creature, you), ZoneType.Graveyard);
        var ugin = game.Place(you, GraveyardReturnActivationInAGameTests.Ugin, ZoneType.Graveyard);
        var walker = CardDefinition.Planeswalker("Matching Planeswalker", "{0}", 3).WithSubtype(CardSubtype.Ugin).Build();
        var subtypeOnly = game.Place(you, DefinitionBuild.Build(walker, you), ZoneType.Graveyard);
        game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(you, "Karn Liberated", ZoneType.Graveyard);
        game.AddMana(you, parts[0]);
        var taps = game.Record<PermanentTappedEvent>();
        var activation = source.Abilities.OfType<ActivatedAbility>().Should().ContainSingle().Subject;
        var targets = activation.TargetRequests.Should().ContainSingle().Subject.Spec;

        TargetEvaluator.Candidates(targets, game.Context(), new TargetChooser(you, source)).Should().Equal(eligible, ugin, subtypeOnly);
        (await game.ActivateAsync(you, activation, eligible)).Should().BeTrue();
        source.Zone.Should().Be(ZoneType.Graveyard);
        taps.Should().ContainSingle().Which.Permanent.Should().BeSameAs(source);
        you.ManaPool.IsEmpty.Should().BeTrue();
        eligible.Zone.Should().Be(ZoneType.Graveyard);
        await game.ResolveAsync();
        eligible.Zone.Should().Be(ZoneType.Hand);
        ugin.Zone.Should().Be(ZoneType.Graveyard);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after) =>
        ScenarioKit.Unchanged(before, after, 1);

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var parts = node.Parameters.Split(';');
        var price = int.Parse(parts[0], CultureInfo.InvariantCulture);
        yield return node with { Parameters = $"{price + 1};{parts[1]};Ugin" };
        yield return node with { Parameters = $"{price - 1};{parts[1]};Ugin" };
        yield return node with { Parameters = $"{price};{(parts[1] == "Goblin" ? "Dragon" : "Goblin")};Ugin" };
        yield return node with { Parameters = $"{price};{parts[1]};Karn" };
    }
}
