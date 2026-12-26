using FluentAssertions;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CastManaDrawInAGameTests
{
    private const string Truths = CastManaDrawSpellGame.Truths;
    private const string Spectrum = CastManaDrawSpellGame.Spectrum;
    internal const string Tax = "Sphere of Resistance";

    [Theory]
    [InlineData("BGU", 3)]
    [InlineData("BB{C}", 1)]
    [InlineData("BG{C}", 2)]
    public async Task PainfulTruthsDrawsThenLosesLifeForTheColorsPaid(string mana, int colors)
    {
        using var game = NewGame();
        var draws = game.Record<CardDrawnEvent>();
        var lifeChanges = game.Record<LifeChangedEvent>();
        var drawnBeforeLoss = -1;
        game.Services.EventBus.Subscribe<LifeChangedEvent>(_ => drawnBeforeLoss = draws.Count);
        var spell = await ScenarioKit.Cast(game, game.Alice, Truths, mana);
        await game.ResolveAsync();

        draws.Should().HaveCount(colors).And.OnlyContain(draw => draw.Player == game.Alice);
        game.Alice.LifeTotal.Should().Be(20 - colors);
        lifeChanges.Should().ContainSingle();
        drawnBeforeLoss.Should().Be(colors);
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory, SecondEffectCase]
    [InlineData(Truths, 2, "BGUR", 4)]
    [InlineData(Truths, 4, "BGUR", 4)]
    [InlineData(Spectrum, 2, "UBRGW", 5)]
    [InlineData(Spectrum, 4, "UBRGW", 5)]
    public async Task ANewColorPaidForATaxCounts(string name, int seats, string mana, int colors)
    {
        using var game = NewGame(seats);
        game.Place(game.Bob, Tax);
        var draws = game.Record<CardDrawnEvent>();
        var discards = game.Record<DiscardedEvent>();
        var card = await ScenarioKit.Cast(game, game.Alice, name, mana);
        var spell = (Majik.Core.Spells.Spell)game.Services.Stack.Top!;
        spell.ManaSpent.Total.Should().Be(colors);
        game.Leave(game.Bob.Zones.Battlefield.GetCards().Single(), ZoneType.Graveyard);
        await game.ResolveAsync();

        draws.Should().HaveCount(colors);
        game.Alice.LifeTotal.Should().Be(name == Truths ? 20 - colors : 20);
        discards.Should().HaveCount(name == Spectrum ? 2 : 0);
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(Truths, "Jet Medallion", "BG", 2)]
    [InlineData(Spectrum, "Sapphire Medallion", "UBR", 3)]
    public async Task ADiscountReducesTheReceipt(string name, string reducer, string mana, int colors)
    {
        using var game = NewGame();
        game.Place(game.Alice, reducer);
        var draws = game.Record<CardDrawnEvent>();
        await ScenarioKit.Cast(game, game.Alice, name, mana);
        await game.ResolveAsync();
        draws.Should().HaveCount(colors);
        game.Alice.LifeTotal.Should().Be(name == Truths ? 20 - colors : 20);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task PainfulTruthsWithoutItsManaCostCountsOnlyTheTax(bool taxed, int colors)
    {
        using var game = NewGame();
        if (taxed)
        {
            game.Place(game.Bob, Tax);
            game.AddMana(game.Alice, "W");
        }
        var truth = game.Place(game.Alice, Truths, ZoneType.Exile);
        var draws = game.Record<CardDrawnEvent>();
        await new SpellCastFlow(game.Services.Stack, game.Services.Zones, game.Services.EventBus).CastAsync(
            game.Alice, truth, game.Context().SpellDefinitions!(truth, game.Alice)!, game.Script(game.Alice), game.Context(),
            alternativeCost: new Majik.Core.Costs.CastFromExileAlternativeCost("Cast without paying its mana cost", Majik.Core.ValueObjects.ManaCost.Zero),
            payment: CastPayment.InFlow(Majik.Core.Payments.PaymentContext.For(game.Alice)),
            byEffect: EffectCast.WithoutPaying());
        await game.ResolveAsync();
        draws.Should().HaveCount(colors);
        game.Alice.LifeTotal.Should().Be(20 - colors);
    }

    [Fact]
    public async Task PreventedLifeLossStillLetsPainfulTruthsDraw()
    {
        using var game = NewGame();
        game.Services.Replacements.Register<LifeLossIntent>(
            new LambdaReplacement<LifeLossIntent>(static (_, _) => true, static (_, _) => null, prohibition: true));
        var draws = game.Record<CardDrawnEvent>();
        await ScenarioKit.Cast(game, game.Alice, Truths, "BGU");
        await game.ResolveAsync();
        draws.Should().HaveCount(3);
        game.Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task AnEmptyLibraryAndLethalLifeLossAreCheckedAfterTheInstruction()
    {
        using var game = new TestGame(alice: new(Deck: [], Life: 3), bob: new(Deck: ScenarioKit.Library));
        var changes = game.Record<LifeChangedEvent>();
        await ScenarioKit.Cast(game, game.Alice, Truths, "BGU");
        await game.ResolveAsync();
        changes.Should().ContainSingle().Which.NewLife.Should().Be(0);
        game.CheckStateBasedActions();
        game.Alice.HasLost.Should().BeTrue();
        game.Bob.HasLost.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DredgePausesBeforeLifeLossAndFinishesOrLetsTheCasterDepart(bool concede)
    {
        using var game = NewGame(4);
        var imp = game.Place(game.Alice, "Stinkweed Imp", ZoneType.Graveyard);
        var changes = game.Record<LifeChangedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        await ScenarioKit.Cast(game, game.Alice, Truths, "BGU");
        var agent = new PendingDredge();
        game.SetAgent(game.Alice, agent);
        var resolving = game.ResolveAsync();
        try
        {
            (await Task.WhenAny(resolving, agent.Asked.Task).WaitAsync(HangGuard.Bound)).Should().BeSameAs(agent.Asked.Task);
            changes.Should().BeEmpty();
            draws.Should().BeEmpty();
            if (concede) _ = game.Game.ConcedeWhenNextChecked(game.Alice);
        }
        finally
        {
            agent.Answer.TrySetResult(true);
            await resolving.WaitAsync(HangGuard.Bound);
        }

        draws.Should().HaveCount(2);
        changes.Should().ContainSingle().Which.NewLife.Should().Be(17);
        game.Alice.HasLost.Should().Be(concede);
        if (!concede) imp.Zone.Should().Be(ZoneType.Hand);
        game.Players.Skip(1).Should().OnlyContain(p => p.Zones.Library.Count == ScenarioKit.Library.Length);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    [Fact, SecondEffectCase]
    public async Task AStackCopyDrawsNothingButTheOriginalStillDraws()
    {
        using var game = NewGame(4);
        var draws = game.Record<CardDrawnEvent>();
        var losses = game.Record<LifeChangedEvent>();
        await ScenarioKit.CastAndCopy(game, game.Alice, game.Carol, Truths, "BGU");
        draws.Should().HaveCount(3).And.OnlyContain(draw => draw.Player == game.Alice);
        losses.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Alice);
        game.Carol.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task TheReceiptStaysWhenTheLandsThatPaidLeaveTheBattlefield()
    {
        using var game = NewGame(4);
        var lands = new[] { "Swamp", "Forest", "Island" }.Select(name => game.Place(game.Alice, name)).ToArray();
        var spell = game.Place(game.Alice, Truths, ZoneType.Hand);
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        var oldIsland = lands[^1].Ref;
        foreach (var land in lands) game.Leave(land, ZoneType.Exile);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(lands[^1], ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        lands[^1].Ref.Should().NotBe(oldIsland);
        game.Place(game.Alice, "Mountain");

        var draws = game.Record<CardDrawnEvent>();
        await game.ResolveAsync();
        draws.Should().HaveCount(3);
        game.Alice.LifeTotal.Should().Be(17);
    }

    private static TestGame NewGame(int seats = 2) => Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);

    private sealed class PendingDredge : StubAgent, IPlayerAgent
    {
        public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext ctx, CancellationToken ct) =>
            Task.FromResult(PriorityAction.Pass);

        public Task<bool> ChooseOptionalAsync(string question, BotIntent intent, string? sourceCardName, CancellationToken ct)
        {
            Asked.TrySetResult();
            return Answer.Task.WaitAsync(ct);
        }
    }
}
