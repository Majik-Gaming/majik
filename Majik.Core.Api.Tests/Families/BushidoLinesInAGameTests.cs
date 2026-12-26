using System.Globalization;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The games of <see cref="BushidoKeywordFamily"/> (#5993). Each firing and its bonus are checked through cleanup, with a
/// changed controller, at three seats, on a token copy, with the source leaving before the trigger resolves, and with
/// regeneration (CR 702.45).
/// </summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[CatalogOwner(typeof(BushidoKeywordFamily))]
[PlaysFamily("bushido")]
public sealed class BushidoLinesInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    private static WholeLineFamily Family => FamilyRegistry.LineFamily("bushido");

    public static TheoryData<string> Cards() => Family.Cards();

    public static WholeCards.IPlaysLine LineGame => WholeCards.CardLineGame.OfCard(name => Plays(name, Variant.Plain));

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryClaimedCard_PumpsTheCreatureThatBlocked(string name) => Plays(name, Variant.Plain);

    internal static async Task Plays(string name, Variant variant)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var bearer = table.Put(name);
        var expected = Family.LinesOf(name).SelectMany(line => PrintedValues(line.Text)).ToArray();
        expected.Should().NotBeEmpty();
        var attacker = Body(game, table.Foe);
        var bystanderSeats = table.Bystanders.Select(p => game.Players.ToList().IndexOf(p)).ToArray();
        var before = Snapshot.Of(game);

        var result = await PlayCombat(game, bearer, attacker, table.Foe, table.You, bearerAttacks: false);
        result.Check(expected);

        ScenarioKit.Unchanged(before, Snapshot.Of(game), bystanderSeats);
    }

    // The expected numbers come from the printed words, independently of the family reading.
    internal static IEnumerable<int> PrintedValues(string text) =>
        LineText.Bare(text).Split(", ").Select(part => int.Parse(part.AsSpan("Bushido ".Length), CultureInfo.InvariantCulture));

    internal static Permanent Body(TestGame game, Player player) =>
        game.Place(player, (Permanent)DefinitionBuild.Build(CardDefinition.Creature("Combat partner", "{0}", 0, 30)
            .WithKeyword("Reach"), player));

    internal static (int Power, int Toughness) Stats(Permanent card) => (card.GetEffectivePower(), card.GetEffectiveToughness());

    internal static IEnumerable<TriggeredAbility> Firings(TestGame game) =>
        game.Services.Stack.GetAll().OfType<TriggeredAbility>().Where(t => t.KeywordName == "Bushido");

    internal static void QueueCombat(TestGame game, Player active, Player defender, Permanent attacker, params Permanent[] blockers)
    {
        game.Script(active).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, defender)]));
        game.Script(defender).QueueBlockers(new BlockPlan([.. blockers.Select(b => new BlockerDeclaration(b, attacker))]));
    }

    // CR 509.3, 702.45, 514.2: declare, check the pending triggers, resolve, and play through cleanup.
    internal static async Task<CombatResult> PlayCombat(TestGame game, Permanent bearer, Permanent other, Player active,
        Player defender, bool bearerAttacks)
    {
        var controller = bearer.Controller;
        var original = bearer.Ref;
        var start = Stats(bearer);
        var side = Stats(other);
        var fired = new List<(int? Value, Player Controller, ObjectRef? Source)>();
        var resolved = new List<((int, int) Bearer, (int, int) Other)>();
        int? waiting = null;
        (int, int)? pendingStats = null;
        game.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (e.Ability is TriggeredAbility { KeywordName: "Bushido" } trigger)
                fired.Add((trigger.KeywordValue, trigger.Controller, trigger.TriggeringObject?.Object));
        });
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(e =>
        {
            if (e.StackObject is TriggeredAbility { KeywordName: "Bushido" }) resolved.Add((Stats(bearer), Stats(other)));
        });
        game.Script(active).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            waiting = Firings(game).Count();
            pendingStats = Stats(bearer);
            return PriorityAction.Pass;
        });

        if (bearerAttacks)
            QueueCombat(game, active, defender, bearer, other, Body(game, defender));
        else
            QueueCombat(game, active, defender, other, bearer);

        await game.RunTurnAsync(active);

        return new(controller!, original, start, side, fired, waiting, pendingStats, resolved, bearer.Zone, Stats(bearer));
    }

    internal sealed record CombatResult(Player Controller, ObjectRef Original, (int Power, int Toughness) Start,
        (int, int) Other, List<(int? Value, Player Controller, ObjectRef? Source)> Fired, int? Waiting, (int, int)? PendingStats,
        List<((int, int) Bearer, (int, int) Other)> Resolved, ZoneType FinalZone, (int, int) FinalStats)
    {
        internal void Check(int[] values)
        {
            Fired.Should().Equal(values.Select(value => ((int?)value, Controller, (ObjectRef?)Original)));
            Waiting.Should().Be(values.Length);
            PendingStats.Should().Be(Start);
            Resolved.Should().HaveCount(values.Length);
            var bonus = values.Sum();
            Resolved[^1].Bearer.Should().Be((Start.Power + bonus, Start.Toughness + bonus));
            Resolved.Should().OnlyContain(r => r.Other.Equals(Other));
            FinalZone.Should().Be(ZoneType.Battlefield);
            FinalStats.Should().Be(Start, "combat bonuses expire during cleanup (CR 514.2)");
        }
    }
}
