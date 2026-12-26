using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("The released token makers play beside a damage modifier, blocker, other attacker, or attachment control change.")]
public sealed partial class EventAmountTokensInAGameTests
{
    [Theory]
    [InlineData(2, "Living Hive", "Insect Token", 10)]
    [InlineData(4, "Living Hive", "Insect Token", 10)]
    [InlineData(2, "Tana, the Bloodsower", "Saproling Token", 2)]
    [InlineData(4, "Tana, the Bloodsower", "Saproling Token", 2)]
    [InlineData(2, "Shroofus Sproutsire", "Saproling Token", 0)]
    [InlineData(4, "Shroofus Sproutsire", "Saproling Token", 0)]
    public async Task TheTokenBatchFollowsOnlyTheDamageThatTramplesPastABlocker(int seats, string card, string token, int count)
    {
        using var game = NewGame(seats);
        var defender = game.Players[^1];
        game.Place(game.Alice, "Furnace of Rath");
        var source = (Permanent)game.Place(game.Alice, card);
        var blocker = (Permanent)game.Place(defender, "Llanowar Elves");
        game.Script(defender).QueueBlockers(new BlockPlan([new(blocker, source)]));

        await Attack(game, source, defender);

        Assert.Equal(20 - count, defender.LifeTotal);
        Assert.Equal(count, Tokens(game.Alice).Length);
        Assert.All(Tokens(game.Alice), made => Assert.Equal(token, made.Name));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GnawboneFliesAndTwoAttackersProduceTwoDifferentBatches(int seats)
    {
        using var game = NewGame(seats);
        var defender = game.Players[^1];
        game.Place(defender, "Furnace of Rath");
        var dragon = (Permanent)game.Place(game.Alice, "Old Gnawbone");
        var ground = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var blocker = (Permanent)game.Place(defender, "Grizzly Bears");
        Assert.False(BlockLegality.CanBlock(blocker, dragon, out _));
        dragon.ClearSummoningSickness();
        ground.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(dragon, defender), new(ground, defender)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.SetAgent(game.Alice, Majik.Bot.BotSeat.Create(game.Alice, "Token trigger fixture", seed: 65));
            return PriorityAction.Pass;
        });
        var batches = game.Record<CardsMovedTogetherEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(2, defender.LifeTotal);
        Assert.Equal([4, 14], BatchSizes(batches, "Treasure Token").Order());
        Assert.Equal(18, Tokens(game.Alice).Length);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ShroofusWatchesEachSaprolingButPassesOverAnUnrelatedHit(int seats)
    {
        using var game = NewGame(seats);
        var defender = game.Players[^1];
        var shroofus = (Permanent)game.Place(game.Alice, "Shroofus Sproutsire");
        var ground = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var grow = game.Place(game.Alice, "Saproling Migration", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{1}{G}");
        Assert.True(await game.CastAsync(game.Alice, grow));
        await game.ResolveAsync();
        var saproling = Tokens(game.Alice)[0];
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(saproling, 2, 0));
        foreach (var attacker in new[] { shroofus, ground, saproling }) attacker.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(shroofus, defender), new(ground, defender), new(saproling, defender)]));
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(14, defender.LifeTotal);
        Assert.Equal(new int?[] { 1, 3 }, firings.Select(e => Assert.IsType<TriggeredAbility>(e.Ability).TriggeringAmount).Order());
        Assert.Equal(6, Tokens(game.Alice).Length);
        Assert.All(Tokens(game.Alice), token => Assert.Contains(CardSubtype.Saproling, token.GetEffectiveSubtypes()));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task AnAttachedCombatHitCreatesTokensForTheAttachmentController(int seats, bool aura)
    {
        using var game = NewGame(seats);
        var foe = game.Players[^1];
        game.Place(foe, "Forest", ZoneType.Library);
        var host = (Permanent)game.Place(aura ? foe : game.Alice, "Grizzly Bears");
        var source = (Permanent)game.Place(game.Alice, aura ? "Pollenbright Wings" : "Scepter of Celebration", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, aura ? "{4}{G}{W}" : "{5}{G}");
        Assert.True(await game.CastAsync(game.Alice, source, aura ? [host] : []));
        await game.ResolveAsync();
        if (!aura)
        {
            Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>()), host));
            await game.ResolveAsync();
            host.ChangeController(foe);
        }
        Assert.Same(host, source.AttachedTo);
        Assert.True(host.HasEffectiveKeyword(aura ? "Flying" : "Trample"));
        Assert.Equal(aura ? 2 : 4, host.GetEffectivePower());
        if (!aura)
        {
            var blocker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
            game.Script(game.Alice).QueueBlockers(new BlockPlan([new(blocker, host)]));
        }
        else
        {
            var blocker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
            Assert.False(BlockLegality.CanBlock(blocker, host, out _));
        }
        game.Place(game.Alice, "Furnace of Rath");
        game.Script(foe).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            Assert.Same(game.Alice, firing.Controller);
            Assert.Equal(4, firing.TriggeringAmount);
            source.ChangeController(foe);
            game.Leave(source, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });

        await Attack(game, host, game.Alice);

        Assert.Equal(16, game.Alice.LifeTotal);
        Assert.Equal(4, Tokens(game.Alice).Length);
        Assert.All(Tokens(game.Alice), token => Assert.Equal(aura ? "Saproling Token" : "Citizen Token", token.Name));
        Assert.Empty(Tokens(foe));
    }

    private static IEnumerable<int> BatchSizes(IEnumerable<CardsMovedTogetherEvent> batches, string name) =>
        batches.Select(batch => batch.Moves.Moves.Count(move => move.Card.Name == name && move.ToZone == ZoneType.Battlefield))
            .Where(count => count != 0);
}
