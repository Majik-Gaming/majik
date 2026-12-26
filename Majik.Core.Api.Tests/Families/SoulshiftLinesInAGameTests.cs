using System.Collections.Frozen;
using System.Globalization;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Majik.Core.Api.Tests.WholeCards;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The named games of <see cref="SoulshiftKeywordFamily"/> (#5995): each playable card plain, under a changed controller, at
/// three seats and as a token copy (CR 603.10a, 707.2). The scenario games are in <see cref="SoulshiftProof"/>.
/// </summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[CatalogOwner(typeof(SoulshiftKeywordFamily))]
[PlaysFamily("soulshift")]
public sealed class SoulshiftLinesInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = FrozenDictionary<string, string>.Empty;
    private static WholeLineFamily Family => FamilyRegistry.LineFamily("soulshift");

    public static TheoryData<string> Cards() => Family.Cards();

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => Play(name, Variant.ThreeSeats));

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryClaimedCard_ReturnsOneSpiritPerInstance(string name) => Play(name, Variant.Plain);

    internal static async Task Play(string name, Variant variant)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var bearer = table.Put(name);
        var values = Family.LinesOf(name).SelectMany(line => PrintedValues(line.Text)).ToArray();
        values.Should().NotBeEmpty();
        await PlayDeath(game, bearer, table.You, values);
    }

    // Derive the expectation from the print, independently of the family reading.
    internal static IEnumerable<int> PrintedValues(string text) => LineText.Bare(text).Split(", ")
        .Select(part => int.Parse(part.AsSpan("Soulshift ".Length), CultureInfo.InvariantCulture));

    internal static Card Spirit(TestGame game, Player owner, string name, int manaValue, ZoneType zone = ZoneType.Graveyard) =>
        game.Place(owner, new Creature(name, $"{{{manaValue}}}", 1, 1, subtypes: [CardSubtype.Spirit]), zone);

    internal static IEnumerable<TriggeredAbility> Firings(TestGame game) =>
        game.Services.Stack.GetAll().OfType<TriggeredAbility>().Where(t => t.KeywordName == "Soulshift");

    // CR 702.46a–b, 603.10a: target after death, using the controller and object from before the move.
    internal static async Task PlayDeath(TestGame game, Permanent bearer, Player controller, int[] values)
    {
        var script = game.Script(controller);
        var owner = bearer.Owner;
        var source = bearer.Ref;
        var token = bearer.IsToken;
        var picks = values.Select((_, i) => Spirit(game, controller, $"Chosen Spirit {i + 1}", 1)).ToArray();
        var limits = values.SelectMany(n => new[] { n, n + 1 }).Distinct().ToArray();
        var nearMisses = limits.Select(n => Spirit(game, controller, $"Spirit of mana value {n}", n)).ToArray();
        var eligible = picks.Select(card => (Card: card, ManaValue: 1))
            .Concat(nearMisses.Zip(limits, (card, n) => (Card: card, ManaValue: n))).ToArray();
        var cheap = game.Place(controller, "Ornithopter", ZoneType.Graveyard);
        var field = Spirit(game, controller, "Spirit on the battlefield", 0, ZoneType.Battlefield);
        foreach (var other in game.Players.Where(p => p != controller))
            Spirit(game, other, "Spirit in another graveyard", 0);
        var unchanged = game.Players.Select((p, i) => (p, i)).Where(s => s.p != controller && s.p != owner)
            .Select(s => s.i).ToArray();
        var before = Snapshot.Of(game);

        foreach (var target in picks)
        {
            script.QueueTargets([target]);
            script.QueueYesNo(true);
        }

        var fired = new List<(int? Value, Player Controller, ObjectRef? Source, object Target)>();
        game.Script(game.Context().ActivePlayer).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            fired.AddRange(Firings(game).Select(trigger => (trigger.KeywordValue, trigger.Controller,
                trigger.SourceObject, Assert.Single(Assert.Single(trigger.ChosenTargets)))));
            return PriorityAction.Pass;
        });

        game.Leave(bearer, ZoneType.Graveyard);
        game.Services.Triggers.PendingCount.Should().Be(values.Length);
        script.TargetRequestsSeen.Should().BeEmpty();
        script.YesNoAsked.Should().BeEmpty();
        await game.ResolveAsync();

        fired.Should().Equal(values.Zip(picks, (n, target) => ((int?)n, controller, (ObjectRef?)source, (object)target)));
        script.TargetRequestsSeen.Should().HaveCount(values.Length);
        for (var i = 0; i < values.Length; i++)
        {
            var request = script.TargetRequestsSeen[i];
            (request.MinTargets, request.MaxTargets).Should().Be((1, 1));
            request.LegalCandidates.Should().BeEquivalentTo(eligible.Where(pair => pair.ManaValue <= values[i])
                .Select(pair => (object)pair.Card));
        }
        script.YesNoAsked.Should().HaveCount(values.Length);
        foreach (var other in game.Players.Where(p => p != controller))
        {
            game.Script(other).TargetRequestsSeen.Should().BeEmpty();
            game.Script(other).YesNoAsked.Should().BeEmpty();
        }
        controller.Zones.Hand.CardsView.Should().Contain(picks);
        controller.Zones.Graveyard.CardsView.Should().Contain(nearMisses.Append(cheap));
        field.Zone.Should().Be(ZoneType.Battlefield);
        owner!.Zones.Graveyard.CardsView.Contains(bearer).Should().Be(!token);
        Firings(game).Should().BeEmpty();
        ScenarioKit.Unchanged(before, Snapshot.Of(game), unchanged);
    }
}
