using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class ManaPromptBudgetInAGameTests
{
    private const string NineRed = "{R}{R}{R}{R}{R}{R}{R}{R}{R}";
    private static readonly string[] Outlets =
        ["Phyrexian Altar", "Springleaf Drum", "Phyrexian Tower", "Ashnod's Altar", "Cryptolith Rite"];

    [Theory]
    [InlineData(20, 5)]
    [InlineData(14, 5)]
    [InlineData(10, 3)]
    [InlineData(8, 2)]
    [InlineData(40, 5)]
    [InlineData(10, 2)]
    [InlineData(10, 5)]
    [InlineData(20, 2)]
    [InlineData(20, 3)]
    [InlineData(40, 2)]
    [InlineData(40, 3)]
    [ExpectsContainedFault]
    public void OnePromptSharesAStateBudget(int lands, int outlets)
    {
        using var game = new TestGame();
        Arrange(game, lands, outlets);
        var cost = TotalCost.OfMana(ManaCost.Parse(NineRed), ManaSpendContext.None);
        var request = new PaymentRequest(cost, PaymentContext.For(game.Alice), null);
        var before = ManaPaymentResolver.SearchStatesTotal;
        _ = request.Proposal;
        _ = request.Affordability;
        _ = request.Options;
        // Leave room for small boards with several source or life-split probes while capping the whole prompt.
        Assert.InRange(ManaPaymentResolver.SearchStatesTotal - before, 1, 6_000);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(50)]
    [ExpectsContainedFault]
    public void AStoppedPromptKeepsPossibleSourcesAndReportsOnce(int cap)
    {
        using var game = new TestGame();
        Arrange(game, 20, 5);
        var tapped = (Permanent)game.Place(game.Alice, "Mountain");
        tapped.Tap();
        var cost = TotalCost.OfMana(ManaCost.Parse(NineRed), ManaSpendContext.None);
        game.Services.Decisions.Seat(game.Alice, new AgentDecider(new ScriptedAgent()), SeatKind.Remote);
        var request = new PaymentRequest(cost, PaymentContext.For(game.Alice), null,
            new ManaPaymentResolver.PromptSearchBudget(cap));
        using var diagnostics = EngineDiagnostics.Collect();
        var before = ManaPaymentResolver.SearchStatesTotal;
        _ = request.Proposal;
        _ = request.Affordability;
        var options = request.Options;
        Assert.InRange(ManaPaymentResolver.SearchStatesTotal - before, 0, cap);
        Assert.All(game.Alice.Zones.Battlefield.GetCards().Where(card => card != tapped && card.Name != "Cryptolith Rite"),
            card => Assert.Contains(options.Sources, option => option.Source == card));
        Assert.DoesNotContain(options.Sources, option => option.Source == tapped);
        Assert.Same(options, request.Options);
        Assert.Same(request.AutoPayAvailable ? ManaPaymentResolver.ListIncomplete : ManaPaymentResolver.SearchStopped,
            options.AutoPayUnavailable);
        Assert.StartsWith("Ordered mana search limit", Assert.Single(diagnostics.Faults).Context);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ExpectsContainedFault]
    public async Task TheListedSourcesCanBeNamedOrUsedInAPlan(bool plan)
    {
        var table = LiveTable.Create(new Seat(Battlefield: Board(20, 5).ToArray()), new Seat(), new Seat(), new Seat());
        using var facade = table.Facade;
        BindFixture(table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>(), facade.ContinuousEffects);
        var spell = new Artifact("Nine red payment", NineRed);
        table.StartInHand(table.Alice, spell);
        var lands = table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Where(card => card.Name == "Mountain").Take(9).ToArray();
        var ids = lands.Select(card => card.InstanceId).ToArray();
        var asked = false;
        table.ManaAnswer = prompt =>
        {
            asked = true;
            var view = Assert.IsType<ManaPaymentViewDto>(prompt.ManaPayment);
            var listed = view.PayableSources!.Select(option => option.PermanentId).ToHashSet();
            Assert.All(table.Alice.Zones.Battlefield.GetCards().Where(card =>
                card.Name is "Mountain" or "Unknown Shores" || Outlets.Take(4).Contains(card.Name)),
                card => Assert.Contains(card.InstanceId, listed));
            return plan
                ? new ChooseManaCommand([], Plan: new PaymentPlanDto(ids.Select(id =>
                    new ManaAbilityUseDto(id, Assert.Single(view.Abilities!, option => option.PermanentId == id).Ability)).ToArray()))
                : new ChooseManaCommand(ids);
        };
        var sent = false;
        await table.RunAsync(prompt =>
        {
            if (sent || !table.AliceTurn || !table.IsMain) return null;
            sent = true;
            return LiveTable.Cast(spell);
        }, maxTurns: 1);
        Assert.True(asked);
        Assert.True(table.Problems.Count == 0, string.Join("\n", table.Problems));
        Assert.Equal(ZoneType.Battlefield, spell.Zone);
        Assert.All(lands, land => Assert.True(land.IsTapped));
        Assert.Equal(0, table.Alice.ManaPool.Total);
    }

    private static void Arrange(TestGame game, int lands, int outlets)
    {
        foreach (var name in Board(lands, outlets))
            ((Permanent)game.Enter(game.Alice, name)).ClearSummoningSickness();
        if (outlets == 5) BindFixture(game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>(), game.Services.Effects);
        game.SetTurn(game.Alice);
    }

    private static void BindFixture(IEnumerable<Permanent> board, ContinuousEffectsService effects)
    {
        // CR 605.1a. The two unbound cards are given their typed mana lines for this fixture.
        var rite = board.Single(card => card.Name == "Cryptolith Rite");
        new StaticTapManaGrant(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl,
            new TapManaDef(Seq.Of("{W}", "{U}", "{B}", "{R}", "{G}"))).Materialize(new FrameBuildContext(rite, 0, effects));
        var altar = board.Single(card => card.Name == "Ashnod's Altar");
        var sacrifice = SacrificeFilteredCost.ACreature(altar);
        altar.AddAbility(new ManaAbility(altar, altar.Controller!, ManaCost.Parse("{C}{C}"),
            canActivateCheck: ManaRead.Cost(static () => true), additionalCostPayer: ManaAbilityCosts.Pays(sacrifice),
            tapsAsCost: false) { SacrificeChoiceCost = sacrifice });
    }

    private static IEnumerable<string> Board(int lands, int outlets) =>
        Outlets.Take(outlets).Concat(Enumerable.Repeat("Mountain", outlets == 5 ? lands - 1 : lands))
            .Concat(outlets == 5 ? ["Unknown Shores"] : Array.Empty<string>())
            .Concat(Enumerable.Repeat("Grizzly Bears", 8));
}
