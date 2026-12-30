using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Api.Tests.Catalog;
using System.Globalization;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 603.6a, 603.3a, 119.3. Play each claimed printed line through the card's normal build path.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[CatalogOwner(typeof(EntersGainLifeFamily))]
[PlaysFamily("enters-gain-life")]
public sealed class EntersGainLifeLinesInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => Plays(name, Variant.Plain));

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    private static WholeLineFamily Family => FamilyRegistry.LineFamily("enters-gain-life");

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EachClaimedPermanent_GainsItsControllerThePrintedLife_WhenItsTriggerResolves(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var amount = Amount(name);
        using (var game = Table.New(Variant.ThreeSeats))
        {
            var life = game.Record<LifeChangedEvent>();
            var card = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
            Permanent? host = null;
            if (LineText.IsA(row, "Land"))
            {
                (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(card))).Should().BeTrue();
            }
            else
            {
                host = EnchantmentHost(game, game.Bob, row);
                var mana = KeywordLines.Mana(row.ManaCost);
                if (card.ManaCostValue.HasX)
                {
                    game.Script(game.Alice).QueueX(1);
                    mana = mana.Replace("X", "1", StringComparison.Ordinal);
                }
                game.AddMana(game.Alice, mana);
                (await game.CastAsync(game.Alice, card, host is null ? [] : [host])).Should().BeTrue();
            }

            await CheckGain(game, card, game.Alice, amount, life);
            card.Zone.Should().Be(ZoneType.Battlefield);
            if (host is not null) card.AttachedTo.Should().BeSameAs(host);

            // CR 603.6a — a permanent already there does not trigger for somebody else's entry.
            await game.EnterAsync(game.Alice, "Grizzly Bears");
            await game.EnterAsync(game.Bob, "Wastes");
            await game.ResolveAsync();
            life.Should().ContainSingle();
        }

        // An Aura is cast attached above. Its other entry scenarios supply a legal host.
        if (!IsAura(row))
        {
            await PlayEntry(name, Variant.Plain, sourceLeaves: true);
            using var game = Table.New();
            var life = game.Record<LifeChangedEvent>();
            var opposing = (Permanent)await game.EnterAsync(game.Bob, name);
            await CheckGain(game, opposing, game.Bob, amount, life);
        }
    }

    internal static Task Plays(string name, Variant variant) => PlayEntry(name, variant);

    private static async Task PlayEntry(string name, Variant variant, bool sourceLeaves = false)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var host = EnchantmentHost(game, table.Foe, row);
        Permanent? original = null;
        if (variant == Variant.Copy) original = table.Stage(name);
        var before = Snapshot.Of(game);
        var life = game.Record<LifeChangedEvent>();
        Permanent card;

        if (variant == Variant.Copy)
        {
            using var scope = game.Game.EnterScope();
            card = TokenFactory.CreateCopies(original!, table.You, zones: game.Services.Zones,
                auraEntry: host is null ? null : AuraEntry.AttachedTo(host)).Should().ContainSingle().Which;
            card.IsToken.Should().BeTrue();
        }
        else if (host is not null)
        {
            card = (Permanent)game.Place(table.Owner, name, ZoneType.Hand);
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Battlefield, table.You,
                auraEntry: AuraEntry.AttachedTo(host));
            card.AttachedTo.Should().BeSameAs(host);
        }
        else if (variant == Variant.ControlChange)
        {
            card = ScenarioKit.Steal(game, table.Owner, table.You, name);
        }
        else
        {
            card = (Permanent)await game.EnterAsync(table.You, name);
        }

        // CR 704.5f. A copied or uncast X creature can have toughness 0. Let it survive long enough for the test
        // to make it leave in response to its trigger.
        if (sourceLeaves && card is Creature && card.GetEffectiveToughness() == 0 && card.ManaCostValue.HasX)
            game.Place(table.You, "Glorious Anthem");
        (card.Controller, card.Owner).Should().Be((table.You, variant == Variant.Copy ? table.You : table.Owner));
        await CheckGain(game, card, table.You, Amount(name), life, sourceLeaves);
        if (variant == Variant.ThreeSeats) ScenarioKit.Unchanged(before, Snapshot.Of(game), 0, 1);
    }

    private static async Task CheckGain(TestGame game, Permanent card, Player controller, int amount,
        List<LifeChangedEvent> life, bool sourceLeaves = false)
    {
        var before = game.Players.Select(p => p.LifeTotal).ToArray();
        var lifeEventsWhenStacked = new List<int>();
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(added =>
        {
            if (added.StackObject is not ITriggeredAbility trigger || !ReferenceEquals(trigger.Source, card)) return;
            lifeEventsWhenStacked.Add(life.Count);
        });
        if (sourceLeaves)
        {
            // CR 113.7a, 603.6c: a separate departure ability may change life as well.
            game.Services.Triggers.AddAbilitySuppression(card, ability => ReferenceEquals(ability.Source, card)
                && ability is TriggeredAbility { Program: TriggerProgram.FrameProgram { Frame.When: TriggerDef.LeavesSelf } });
            game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
            {
                game.Leave(card, ZoneType.Exile);
                return PriorityAction.Pass;
            });
        }

        life.Should().BeEmpty();
        await game.ResolveAsync();
        lifeEventsWhenStacked.Should().NotBeEmpty().And.OnlyContain(count => count == 0,
            "the gain waits for its entry trigger to resolve (CR 603.3)");
        if (sourceLeaves) card.Zone.Should().Be(ZoneType.Exile);
        game.Players.Select((p, i) => p.LifeTotal - before[i]).Should().Equal(
            game.Players.Select(p => p == controller ? amount : 0));
        life.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new { Player = controller, PreviousLife = controller.LifeTotal - amount, NewLife = controller.LifeTotal });
        game.Services.Stack.GetAll().Should().BeEmpty();
    }

    private static int Amount(string name) =>
        int.Parse(Family.LinesOf(name).Should().ContainSingle().Which.Parameters, CultureInfo.InvariantCulture);

    private static bool IsAura(CardEntity row) => row.TypeLine.Contains("Aura", StringComparison.Ordinal);

    private static Permanent? EnchantmentHost(TestGame game, Player player, CardEntity row) =>
        IsAura(row)
            ? (Permanent)game.Place(player, (row.OracleText ?? "").Contains("Enchant land", StringComparison.Ordinal)
                ? "Forest" : "Hill Giant")
            : null;
}
