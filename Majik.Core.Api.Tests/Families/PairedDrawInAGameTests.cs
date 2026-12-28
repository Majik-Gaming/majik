using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(ActivatedPairedDrawFamily.FamilyName)]
public sealed partial class PairedDrawInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static IPlaysLine LineGame => CardLineGame.OfCard(PlayLine);

    private static async Task PlayLine(string name)
    {
        using var game = new TestGame();
        Stock(game, game.Alice, 4);
        Stock(game, game.Bob, 4);
        game.SetTurn(game.Bob);
        game.AddMana(game.Alice, "WWWW");
        var source = (Permanent)game.Place(game.Alice, name);
        source.ClearSummoningSickness();
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        var frame = Assert.IsType<ActivatedAbilityDef>(ability.Definition);
        var draw = Assert.IsType<EffectDef.PlayersDraw>(frame.Effect);
        var amount = Assert.IsType<QuantityDef.Fixed>(draw.Count).Value;
        var drawn = game.Record<CardDrawnEvent>();

        Assert.True(await game.ActivateAsync(game.Alice, ability, game.Bob));
        await game.ResolveAsync();

        Assert.Equal(Enumerable.Repeat(game.Bob, amount).Concat(Enumerable.Repeat(game.Alice, amount)),
            drawn.Select(draw => draw.Player));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Commander William Riker", 2)]
    public async Task RikerDrawsForHisControllerAndOneOpponentInTurnOrder(int seats)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        var controller = game.Alice;
        var target = seats == 2 ? game.Bob : game.Players[3];
        foreach (var player in game.Players)
            Stock(game, player, 3);

        game.SetTurn(game.Bob);
        (var riker, var ability) = await CastRiker(game);
        game.AddMana(controller, "U");
        var drawn = game.Record<CardDrawnEvent>();

        // CR 302.6, 702.10: haste permits the tap even on the turn Riker arrives.
        game.SetTurn(game.Bob);
        (await game.ActivateAsync(controller, ability, target)).Should().BeTrue();
        riker.IsTapped.Should().BeTrue();
        await game.ResolveAsync();

        // CR 121.2c: the targeted opponent comes before Alice from Bob's turn.
        drawn.Select(draw => draw.Player).Should().Equal(target, target, controller, controller);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Commander William Riker", 1)]
    public async Task RikerCanAttackOnArrivalAndStillPayHisTapCost(int seats)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        foreach (var player in game.Players) Stock(game, player, 3);
        var (riker, ability) = await CastRiker(game);
        var attacked = game.Record<CreatureAttacksEvent>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(riker, game.Bob)]));
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            riker.IsTapped.Should().BeFalse("vigilance leaves the tap cost payable");
            game.AddMana(game.Alice, "U");
            return new PriorityAction.ActivateAbility(ability, []);
        });
        var drawn = game.Record<CardDrawnEvent>();

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        attacked.Should().ContainSingle();
        drawn.Select(draw => draw.Player).Should().Equal(game.Alice, game.Alice, game.Bob, game.Bob);
        riker.IsTapped.Should().BeTrue();
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    [Validates("Loran of the Third Path", 1)]
    [Validates("Loran of the Third Path", 2)]
    [Validates("Loran of the Third Path", 3)]
    public async Task LoranMayDestroyOnEntryAndDrawsAfterAttacking(int seats, bool destroy)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        var target = game.Players[^1];
        foreach (var player in game.Players) Stock(game, player, 3);
        var artifact = game.Place(target, seats == 2 ? "Sol Ring" : "Glorious Anthem");
        var loran = (Permanent)game.Place(game.Alice, "Loran of the Third Path", ZoneType.Hand);
        game.AddMana(game.Alice, "WWW");
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueTargets(destroy ? [artifact] : []);
        (await game.CastAsync(game.Alice, loran)).Should().BeTrue();
        await game.ResolveAsync();
        artifact.Zone.Should().Be(destroy ? ZoneType.Graveyard : ZoneType.Battlefield);

        var ability = loran.Abilities.OfType<ActivatedAbility>().Single();
        var attacked = game.Record<CreatureAttacksEvent>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(loran, target)]));
        game.Script(game.Alice).QueueTargets([target]);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            loran.IsTapped.Should().BeFalse();
            return new PriorityAction.ActivateAbility(ability, []);
        });
        var drawn = game.Record<CardDrawnEvent>();

        await game.RunTurnAsync(game.Alice, turn: 3);

        attacked.Should().ContainSingle();
        drawn.Select(draw => draw.Player).Should().Equal(game.Alice, game.Alice, target);
        loran.IsTapped.Should().BeTrue();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Princess Irulan Corrino", 1)]
    [Validates("Princess Irulan Corrino", 2)]
    [Validates("Princess Irulan Corrino", 3)]
    public async Task ThePrincessSeesBothSecondDraws(int seats)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        var target = game.Players[^1];
        foreach (var player in game.Players) Stock(game, player, 3);
        var princess = (Permanent)game.Place(game.Alice, "Princess Irulan Corrino");
        princess.ClearSummoningSickness();
        game.SetTurn(game.Bob);
        var life = game.Players.Select(player => player.LifeTotal).ToArray();
        var drawn = game.Record<CardDrawnEvent>();

        (await game.ActivateAsync(game.Alice, princess.Abilities.OfType<ActivatedAbility>().Single(), target))
            .Should().BeTrue();
        await game.ResolveAsync();

        drawn.Select(draw => draw.Player).Should().Equal(target, target, game.Alice, game.Alice);
        game.Players.Select(player => player.LifeTotal).Should().Equal(
            life.Select((total, seat) => seat == 0 ? total + 2 : seat == seats - 1 ? total - 2 : total));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Sky Crier", 1)]
    [Validates("Sky Crier", 2)]
    public async Task SkyCrierFliesOverGroundBlockersGainsLifeAndCanDrawWhileTapped(int seats)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        var target = game.Players[^1];
        foreach (var player in game.Players) Stock(game, player, 3);
        var crier = (Permanent)game.Place(game.Alice, "Sky Crier");
        crier.ClearSummoningSickness();
        var blocker = (Permanent)game.Place(target, "Grizzly Bears");
        var startingLife = game.Alice.LifeTotal;
        var targetLife = target.LifeTotal;
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(crier, target)]));
        BlockLegality.CanBlock(blocker, crier, game.Services.Effects).Should().BeFalse();
        var drawn = game.Record<CardDrawnEvent>();

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        crier.IsTapped.Should().BeTrue();
        blocker.IsTapped.Should().BeFalse();
        target.LifeTotal.Should().Be(targetLife - 1);
        game.Alice.LifeTotal.Should().Be(startingLife + 1);

        game.SetTurn(game.Bob, turn: 2);
        game.AddMana(game.Alice, "WWWU");
        (await game.ActivateAsync(game.Alice, crier.Abilities.OfType<ActivatedAbility>().Single(), target)).Should().BeTrue();
        await game.ResolveAsync();

        drawn.Select(draw => draw.Player).Should().Equal(target, game.Alice);
    }

    private static async Task<(Permanent Riker, ActivatedAbility Draw)> CastRiker(TestGame game)
    {
        var riker = (Permanent)game.Place(game.Alice, "Commander William Riker", ZoneType.Hand);
        game.AddMana(game.Alice, "WWRRUU");
        game.SetTurn(game.Alice);
        (await game.CastAsync(game.Alice, riker)).Should().BeTrue();
        await game.ResolveAsync();
        return (riker, riker.Abilities.OfType<ActivatedAbility>().Single());
    }

    private static void Stock(TestGame game, Player player, int cards)
    {
        for (var i = 0; i < cards; i++)
            game.Place(player, "Island", ZoneType.Library);
    }
}
