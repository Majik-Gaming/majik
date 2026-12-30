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
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Plays the printed price and each alternative independently. The witness creatures and their
/// subtypes are placed directly in the graveyard, so the fixture reads no target filter from the engine.</summary>
public sealed class GraveyardReturnActivationProof : WholeLineProof<GraveyardReturnActivationFamily>
{
    private const string Fixture = "Return Fixture";
    private const string Original = "original";

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = Fixture,
        TypeLine = Family.PartitionOf(node) switch
        {
            "bottom-then-draw" => "Artifact",
            "announced-return" or "opponent-picks" => "Creature — Human",
            _ => "Land",
        },
        OracleText = Family.TryRender(node),
    };

    public override void Arrange(LineReading node, Scene scene)
    {
        scene.Facts[Original] = node;
        if (Family.PartitionOf(node) is "bottom-then-draw" or "announced-return" or "opponent-picks")
            PutForeignDecoy(scene.Game, scene.You);
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var you = scene.You;
        var original = (LineReading)scene.Facts[Original]!;
        var shape = Family.PartitionOf(original);
        if (shape is "bottom-then-draw" or "announced-return" or "opponent-picks")
        {
            var shell = shape == "bottom-then-draw" ? CardDefinition.Artifact(Fixture, "{1}")
                : CardDefinition.Creature(Fixture, "{2}", 2, 3);
            if (!omitLine) shell.WithAbility(Family.Define(node)!.Value.Single());
            var bearer = game.Place(you, DefinitionBuild.Build(shell.Build(), you));
            await PlaySharedReturn(game, you, bearer, shape);
            return;
        }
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

    internal static void PutForeignDecoy(TestGame game, Player you) =>
        game.Place(game.Players.Last(seat => seat != you), "Mind Stone", ZoneType.Graveyard);

    internal static async Task PlaySharedReturn(TestGame game, Player you, ICard source, string shape)
    {
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        var foe = game.Players.Last(seat => seat != you);
        game.SetTurn(you);
        if (shape == "bottom-then-draw")
        {
            var choice = game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
            game.Place(you, "Mountain", ZoneType.Library);
            game.Place(you, "Island", ZoneType.Library);
            var was = you.Zones.Library.GetCards().ToArray();
            var taps = game.Record<PermanentTappedEvent>();
            Assert.True(await game.ActivateAsync(you, ability, choice));
            var request = Assert.Single(game.Script(you).TargetRequestsSeen);
            Assert.Equal((0, 1), (request.MinTargets, request.MaxTargets));
            Assert.Same(choice, Assert.Single(request.LegalCandidates));
            Assert.Same(source, Assert.Single(taps).Permanent);
            Assert.DoesNotContain(source, you.Zones.Battlefield.GetCards());
            await game.ResolveAsync();
            Assert.Equal(was.Skip(1).Append(choice), you.Zones.Library.GetCards());
            Assert.Contains(was[0], you.Zones.Hand.GetCards());
        }
        else if (shape == "announced-return")
        {
            var choice = game.Place(you, "Mind Stone", ZoneType.Graveyard);
            var dear = game.Place(you, "Chromatic Lantern", ZoneType.Graveyard);
            var creature = game.Place(you, "Walking Corpse", ZoneType.Graveyard);
            var land = game.Place(you, "Plains");
            game.Place(you, "Island", ZoneType.Library);
            game.AddMana(you, "{2}{W}");
            game.Script(you).QueueX(2);
            Assert.True(await game.ActivateAsync(you, ability, choice));
            Assert.Same(choice, Assert.Single(Assert.Single(game.Script(you).TargetRequestsSeen).LegalCandidates));
            Assert.Equal(ZoneType.Hand, land.Zone);
            await game.ResolveAsync();
            Assert.Contains(choice, you.Zones.Battlefield.GetCards());
            Assert.Equal((ZoneType.Graveyard, ZoneType.Graveyard), (dear.Zone, creature.Zone));
        }
        else
        {
            var old = game.Place(you, "Opt", ZoneType.Graveyard);
            var land = game.Place(you, "Forest", ZoneType.Graveyard);
            game.Place(you, "Mountain", ZoneType.Library);
            game.Place(you, "Shock", ZoneType.Library);
            var before = you.Zones.Library.GetCards().ToArray();
            game.AddMana(you, "{2}{G}{U}");
            if (game.Players.Count > 2) game.Script(you).QueueChoice(options =>
            {
                Assert.Contains(foe, options);
                return [foe];
            });
            game.Script(foe).QueueChoice(options =>
            {
                Assert.Contains(old, options);
                Assert.DoesNotContain(land, options);
                Assert.DoesNotContain(Assert.Single(foe.Zones.Graveyard.GetCards()), options);
                Assert.Contains(before.OfType<ICard>().First(card => card.Name == "Shock"), options);
                return [old];
            });
            Assert.True(await game.ActivateAsync(you, ability));
            await game.ResolveAsync();
            Assert.Contains(old, you.Zones.Hand.GetCards());
            Assert.Equal(before.Skip(2), you.Zones.Library.GetCards());
        }
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var shape = Family.PartitionOf(node);
        if (shape is "bottom-then-draw" or "announced-return" or "opponent-picks")
        {
            foreach (var (before, after) in new[] { ("up to one ", ""), ("bottom", "top"), ("Mill two", "Mill one"),
                         ("nonland card", "land card"), ("X or less", "X or more"), ("a land", "an artifact") })
                if (node.Parameters.Contains(before, StringComparison.Ordinal))
                    yield return node with { Parameters = node.Parameters.Replace(before, after, StringComparison.Ordinal) };
            yield break;
        }
        var parts = node.Parameters.Split(';');
        var price = int.Parse(parts[0], CultureInfo.InvariantCulture);
        yield return node with { Parameters = $"{price + 1};{parts[1]};Ugin" };
        yield return node with { Parameters = $"{price - 1};{parts[1]};Ugin" };
        yield return node with { Parameters = $"{price};{(parts[1] == "Goblin" ? "Dragon" : "Goblin")};Ugin" };
        yield return node with { Parameters = $"{price};{parts[1]};Karn" };
    }
}
