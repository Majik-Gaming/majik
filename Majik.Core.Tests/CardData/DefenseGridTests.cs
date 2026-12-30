using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.Core.Effects;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData;

public class DefenseGridTests : IDisposable
{
    private readonly TestGame _game = new(carol: new());
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;

    // -----------------------------------------------------------------------
    // Identity
    // -----------------------------------------------------------------------

    [Fact]
    public void Create_HasCorrectCardShape()
    {
        var grid = (Artifact)_game.Game.CreateCard(_alice, "Defense Grid");

        grid.Name.Should().Be("Defense Grid");
        grid.HasType(CardType.Artifact).Should().BeTrue();
        grid.ManaCost.Should().Be("{2}");
        grid.ManaCostValue.Generic.Should().Be(2);
        grid.Owner.Should().BeSameAs(_alice);
        grid.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void Create_HasCostModifierAbility()
    {
        var grid = (Artifact)_game.Game.CreateCard(_alice, "Defense Grid");

        grid.Abilities.OfType<CostModifierAbility>()
            .Should().HaveCount(1,
                "the spell cost-increase rider must be attached");
    }

    [Fact]
    public void NamedCardFactory_Dispatch_ReturnsDefenseGridShape()
    {
        var card = NamedCardFactory.Create("Defense Grid", _alice);

        card.Should().BeOfType<Artifact>();
        card.Name.Should().Be("Defense Grid");
        card.Abilities.OfType<CostModifierAbility>().Should().HaveCount(1);
    }

    [Fact]
    public void Create_NullOwner_Throws()
    {
        Action act = () => NamedCardFactory.Create("Defense Grid", null!);
        act.Should().Throw<ArgumentNullException>();
    }

    public void Dispose() => _game.Dispose();

    [Fact]
    public void DirectPriceRequiresAPosition_OnlyWhenTheAbilityNeedsIt()
    {
        var bolt = _game.Place(_alice, "Lightning Bolt", ZoneType.Hand);
        _game.Services.Effects.ActivePlayer = null;
        CostReduction.GetEffectiveCost(bolt, _alice).ToBraceString().Should().Be("{R}");
        _game.Place(_game.Carol, "Defense Grid");
        Action quote = () => CostReduction.GetEffectiveCost(bolt, _alice);
        quote.Should().Throw<InvalidOperationException>().WithMessage("*active player*");
    }

    // CR 601.2f. The context at the offer wins, even before the next direct quote.
    [Fact]
    public void PriceReadsTheCallingPosition_AndDirectCallsReadTheAttachedGame()
    {
        var bolt = _game.Place(_alice, "Lightning Bolt", ZoneType.Hand);
        _game.Place(_game.Carol, "Defense Grid");
        _game.SetTurn(_alice);
        var onTurn = _game.Context();
        _game.SetTurn(_bob);
        CastOptions.Candidates(_alice, onTurn).Single().ManaCost.ToBraceString().Should().Be("{R}");
        CostReduction.GetEffectiveCost(bolt, _alice).ToBraceString().Should().Be("{3}{R}");
        _game.SetTurn(_alice);
        CostReduction.GetEffectiveCost(bolt, _alice).ToBraceString().Should().Be("{R}");
    }

    [Theory]
    [InlineData(0, 0, 0, "{R}", 1)]
    [InlineData(1, 1, 2, "{R}", 1)]
    [InlineData(2, 2, 0, "{R}", 1)]
    [InlineData(0, 1, 1, "{3}{R}", 4)]
    [InlineData(1, 2, 0, "{3}{R}", 4)]
    [InlineData(2, 0, 1, "{3}{R}", 4)]
    public async Task ThreeSeats_OnlyTheActiveCasterIsExempt(int active, int caster, int owner, string cost, int paid)
    {
        var source = (Permanent)_game.Place(_game.Players[owner], "Defense Grid");
        _game.SetTurn(_game.Players[active]);
        await CastBolt(_game.Players[caster], _game.Players[(caster + 1) % 3], cost, paid);
        _game.Services.Effects.Register(ControlEffects.Gain(source, _game.Players[(owner + 1) % 3]));
        source.Controller.Should().BeSameAs(_game.Players[(owner + 1) % 3]);
        await CastBolt(_game.Players[caster], _game.Players[(caster + 1) % 3], cost, paid);
    }

    // CR 707.2, 400.7. Each object contributes once. Losing the original leaves its copy intact.
    [Fact]
    public async Task CopyAndReentry_PriceEachNewCast_WithoutRefundingPaidMana()
    {
        _game.SetTurn(_bob);
        var grid = (Permanent)_game.Place(_game.Carol, "Defense Grid");
        var copy = (Permanent)_game.Place(_bob, "Sol Ring");
        CopyEffects.RegisterCopy(_game.Services.Effects, copy, grid);
        await CastBolt(_alice, _bob, "{6}{R}", 7, () => _game.Leave(grid, ZoneType.Exile));
        await CastBolt(_alice, _bob, "{3}{R}", 4);
        _game.Leave(copy, ZoneType.Graveyard);
        await CastBolt(_alice, _bob, "{R}", 1);
        _game.Services.Zones.MoveCard(grid, ZoneType.Exile, ZoneType.Battlefield, _game.Carol);
        await CastBolt(_alice, _bob, "{3}{R}", 4);
    }

    private async Task CastBolt(Player caster, Player target, string expected, int paid, Action? afterPayment = null)
    {
        var bolt = _game.Place(caster, "Lightning Bolt", ZoneType.Hand);
        var context = _game.Context(caster);
        var life = target.LifeTotal;
        CastOptions.Candidates(caster, context).Single().ManaCost.ToBraceString().Should().Be(expected);
        if (paid > 1) _game.AddMana(caster, new string('R', paid - 1));
        new OfferDryRun(context, _game.Services.Effects).WhyNotCast(bolt, null, null).Should().NotBeNull();
        caster.ManaPool.Total.Should().Be(paid - 1);
        _game.AddMana(caster, "R");
        new OfferDryRun(context, _game.Services.Effects).WhyNotCast(bolt, null, null).Should().BeNull();
        (await _game.CastAsync(caster, bolt, target)).Should().BeTrue();
        caster.ManaPool.Total.Should().Be(0);
        afterPayment?.Invoke();
        await _game.ResolveAsync();
        caster.ManaPool.Total.Should().Be(0);
        target.LifeTotal.Should().Be(life - 3);
    }

    [Fact]
    public async Task ForkMapsActiveSeatBeforePricing_AndResumeSetsItsOwnPosition()
    {
        _game.SetTurn(_bob);
        var grid = _game.Place(_game.Carol, "Defense Grid");
        var bolt = _game.Place(_bob, "Lightning Bolt", ZoneType.Hand);
        var fork = SandboxGame.From(_game.Players, new GameRandom(19), _ => new ScriptedAgent { PlainAnswers = true },
            liveTurnState: _game.Services.TurnState);
        var caster = fork.State.PlayerFor(_bob);
        string Quote() => CostReduction.GetEffectiveCost(fork.State.CardMap[bolt.InstanceId], caster).ToBraceString();

        Quote().Should().Be("{R}");
        CostReduction.GetEffectiveCost(bolt, _bob).ToBraceString().Should().Be("{R}");
        _game.SetTurn(_alice);
        CostReduction.GetEffectiveCost(bolt, _bob).ToBraceString().Should().Be("{3}{R}");
        Quote().Should().Be("{R}");
        _game.Leave(grid, ZoneType.Exile);
        await fork.ResumeAsync(PhaseStateType.PreCombatMain, fork.State.PlayerFor(_game.Carol), 2, 2);
        Quote().Should().Be("{3}{R}");
        CostReduction.GetEffectiveCost(bolt, _bob).ToBraceString().Should().Be("{R}");
    }

    public static TheoryData<int, int, int, string, string> ScaleCases()
    {
        var rows = new TheoryData<int, int, int, string, string>();
        foreach (var seats in new[] { 2, 5 })
        foreach (var irrelevant in new[] { 0, 10, 100 })
        {
            rows.Add(seats, irrelevant, 0, "{R}", "{R}");
            rows.Add(seats, irrelevant, 1, "{3}{R}", "{R}");
            rows.Add(seats, irrelevant, 10, "{30}{R}", "{27}{R}");
        }
        return rows;
    }

    [Theory]
    [MemberData(nameof(ScaleCases))]
    public void RepeatedOffersReadCurrentSources(int seats, int irrelevant, int count, string before, string after)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new(), erin: new());
        game.SetTurn(game.Bob);
        game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        foreach (var seat in game.Players)
            for (var i = 0; i < irrelevant; ++i) game.Place(seat, "Forest");
        Card? source = null;
        for (var i = 0; i < count; ++i) source = game.Place(game.Players[i % seats], "Defense Grid");

        var context = game.Context();
        string Offer() => CastOptions.Candidates(game.Alice, context).Single().ManaCost.ToBraceString();
        for (var i = 0; i < 1000; ++i) Assert.Equal(before, Offer());
        if (source is not null) game.Leave(source, ZoneType.Exile);
        else game.Leave(game.Place(game.Bob, "Forest"), ZoneType.Exile);
        Assert.Equal(after, Offer());
    }
}
