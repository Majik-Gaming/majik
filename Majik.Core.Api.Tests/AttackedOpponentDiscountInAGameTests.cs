using FluentAssertions;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class AttackedOpponentDiscountInAGameTests
{
    private const string Wording = "This spell costs {1} less to cast for each opponent you attacked this turn.";

    [Theory]
    [InlineData(2, "{4}{R}{R}", 6)]
    [InlineData(4, "{3}{R}{R}", 5)]
    public async Task OfferAndPaymentCountDistinctPlayersAcrossCombats(int seats, string finalPrice, int landsPaid)
    {
        var deck = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest", "Forest", "Forest"]);
        using var table = new TestGame(deck, deck, seats == 4 ? deck : null, dave: seats == 4 ? deck : null);
        var alice = table.Alice;
        var bob = table.Bob;
        var spell = PlaceDiscountSpell(table);
        var first = (Permanent)table.Place(alice, "Grizzly Bears");
        var second = (Permanent)table.Place(alice, "Grizzly Bears");
        var walker = table.Place(bob, new Planeswalker("Fixture walker", "", 4));
        table.Place(bob, "Thalia, Guardian of Thraben");
        var lands = Enumerable.Range(0, 7)
            .Select(i => (Permanent)table.Place(alice, i < 2 ? "Mountain" : "Wastes")).ToArray();
        table.Services.Registries.AdditionalCombats.EnqueueAdditional();
        table.Services.Registries.AdditionalCombats.EnqueueAdditional();
        table.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType != StepStateType.EndOfCombat) return;
            // CR 701.26b. Untap each creature that actually tapped in this combat.
            if (first.IsTapped) first.Untap();
            if (second.IsTapped) second.Untap();
        });
        if (seats == 4)
        {
            table.Script(alice).QueueChoice(_ => [table.Carol]);
            var battle = await table.EnterAsync(alice, "Invasion of Gobakhan // Lightshield Array");
            await table.ResolveAsync();
            table.Script(alice).QueueAttackers(new CombatPlan([new(first, walker), new(second, battle)]));
        }
        else table.Script(alice).QueueAttackers(new CombatPlan([new(first, walker)]));
        table.Script(alice).QueueAttackers(new CombatPlan([new(first, bob), new(second, bob)]));
        table.Script(alice).QueueAttackers(new CombatPlan([new(first, bob), new(second, seats == 4 ? table.Carol : bob)]));

        var prices = new List<string>();
        string Quote() => CastOptions.Candidates(alice, table.Context(alice))
            .Single(option => option.Card == spell).ManaCost.ToBraceString();

        for (var i = 0; i < 3; i++)
            table.Script(alice).QueuePriorityAt(StepStateType.DeclareAttackers, context =>
            {
                prices.Add(Quote());
                if (seats == 4 && prices.Count == 2)
                {
                    var (_, fork) = GameBuilder.BuildCopy(table.Players, table.Services.Stack, context.TurnState, table.Services.Cards);
                    var (_, nested) = GameBuilder.BuildCopy(fork.Players, fork.Stack!, fork.TurnState!, table.Services.Cards);
                    fork.TurnState!.Reset();
                    PriceIn(fork.Players, fork.CardMap[spell.InstanceId]).Should().Be("{5}{R}{R}");
                    PriceIn(nested.Players, nested.CardMap[spell.InstanceId]).Should().Be("{4}{R}{R}");
                    Quote().Should().Be("{4}{R}{R}");
                }
                if (seats == 4 && prices.Count == 3)
                    table.Game.Leave(table.Carol, LeaveReason.Conceded);
                return PriorityAction.Pass;
            });
        table.Script(alice).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            prices.Add(Quote());
            return new PriorityAction.CastSpell(spell, []);
        });

        await table.RunTurnAsync(alice);

        prices.Should().Equal("{5}{R}{R}", "{4}{R}{R}", finalPrice, finalPrice);
        lands.Count(land => land.IsTapped).Should().Be(landsPaid);
        lands.Take(2).Should().OnlyContain(land => land.IsTapped);
        spell.Zone.Should().Be(ZoneType.Graveyard);
        if (seats == 4) table.Carol.HasLost.Should().BeTrue();

        static string PriceIn(IReadOnlyList<Player> players, ICard card) =>
            CostReduction.TotalCost(card, players[0], players).ToBraceString();
    }

    private static Card PlaceDiscountSpell(TestGame table)
    {
        var builder = CardDefinition.Instant("Fixture attack discount", "{4}{R}{R}")
            .WithAbility(CostModifierFamily.ReadPrinted(1, Wording))
            .Spell(static _ => { }, new EffectDef.GainLife(new QuantityDef.Fixed(1)));
        return table.Place(table.Alice, (Card)DefinitionBuild.Build(builder, table.Alice), ZoneType.Hand);
    }

    [Fact]
    public async Task ADiscountFloorsAtTheRedPipAndClearsOnTheNextTurn()
    {
        var deck = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest"]);
        using var table = new TestGame(deck, deck, deck);
        var alice = table.Alice;
        var bob = table.Bob;
        var first = (Permanent)table.Place(alice, "Grizzly Bears");
        var second = (Permanent)table.Place(alice, "Grizzly Bears");
        var builder = CardDefinition.Instant("Fixture steep discount", "{1}{R}")
            .WithAbility(CostModifierFamily.ReadPrinted(1, Wording.Replace("{1}", "{2147483647}", StringComparison.Ordinal)))
            .Spell(static _ => { }, new EffectDef.GainLife(new QuantityDef.Fixed(1)));
        var spell = table.Place(alice, (Card)DefinitionBuild.Build(builder, alice), ZoneType.Hand);
        table.Script(alice).QueueAttackers(new CombatPlan([new(first, bob), new(second, table.Carol)]));
        var prices = new List<string>();
        PriorityAction Quote()
        {
            prices.Add(CostReduction.TotalCost(spell, alice, table.Players).ToBraceString());
            return PriorityAction.Pass;
        }
        table.Script(alice).QueuePriorityAt(StepStateType.PostCombatMain, _ => Quote());
        table.Script(alice).QueuePriorityAt(StepStateType.Upkeep, _ => Quote());

        await table.RunTurnAsync(alice);
        table.Script(alice).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            Quote();
            table.AddMana(alice, "1R");
            return new PriorityAction.CastSpell(spell, []);
        });
        await table.RunTurnAsync(bob, turn: 3);

        prices.Should().Equal("{1}{R}", "{R}", "{1}{R}");
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }
}
