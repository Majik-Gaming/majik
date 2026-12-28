using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GroupHitJoinedInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsUseTheSamePublicGroupedHitReward(int seats, bool shipped)
    {
        using var game = Seats(seats);
        game.Place(game.Alice, Janeway);
        var first = Officer(game, "First");
        var second = Officer(game, "Second");
        var other = Officer(game, "Non-Officer", CardSubtype.Human);
        Permanent[] attackers = [first, second, other];
        var forecast = Assert.IsType<GroupedHitAttackValue>(GroupedHitAttackValue.For(game.Alice));
        var request = new AttackRequest(game.Alice, attackers, game.Players);
        var focuses = AttackRewardPolicy.ByDefender(game.Context(game.Alice), game.Alice, request);
        Assert.NotNull(focuses);
        foreach (var opponent in game.Players.Skip(1))
        {
            var open = Assert.IsType<GroupedHitAttackValue.Forecast>(forecast.Against(opponent, attackers, request));
            Assert.Equal(4, open.Score([first]));
            Assert.Equal(4, open.Score(attackers));
            Assert.Equal(0, open.Score([other]));
            Assert.Equal(4, focuses[opponent]);
        }
        var firing = game.Record<TriggeredAbilityTriggeredEvent>();
        var damage = game.Record<CombatDamageDealtEvent>();
        game.SetAgent(game.Alice, shipped ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent());

        await game.RunTurnAsync(game.Alice);

        var hitPlayers = damage.Where(hit => hit.TargetPlayer is not null && (hit.Source == first || hit.Source == second))
            .Select(hit => hit.TargetPlayer).Distinct().ToArray();
        Assert.NotEmpty(hitPlayers);
        Assert.Equal(hitPlayers.Length, firing.Count(record => record.Ability is TriggeredAbility
        {
            Definition.When: TriggerDef.YourCreatureSubtypeGroupHitsAPlayer,
        }));
        Assert.Equal(hitPlayers.Length, OfficerTokens(game.Alice).Count());
    }

    [Fact]
    public void OpenHitRewardsTreatStrikeStepsSeparatelyAndSkipPreventedDamage()
    {
        using var game = Seats(4);
        game.Place(game.Alice, Janeway);
        var first = Officer(game, "First");
        var second = Officer(game, "Second");
        var third = Officer(game, "Third");
        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(first, "First strike"));
        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(second, "Double strike"));
        game.Services.Replacements.Register(new PreventAllDamageToPlayerShield((Permanent)game.Place(game.Carol, "Sol Ring")));
        Permanent[] attackers = [first, second, third];

        var forecast = Assert.IsType<GroupedHitAttackValue>(GroupedHitAttackValue.For(game.Alice));
        var bob = Assert.IsType<GroupedHitAttackValue.Forecast>(forecast.Against(game.Bob, attackers));
        Assert.Equal(4, bob.Score([first]));
        Assert.Equal(8, bob.Score([first, third]));
        Assert.Equal(8, bob.Score([second]));
        Assert.Equal(8, bob.Score(attackers));
        Assert.Null(forecast.Against(game.Carol, attackers));
    }

    [Fact]
    public void GroupedHitRewardsAccountForWhatTheDefendersCanBlock()
    {
        using var game = Seats(2);
        game.Place(game.Alice, Janeway);
        var officers = Enumerable.Range(1, 5).Select(i => Officer(game, $"Officer {i}")).ToArray();
        var outsider = Officer(game, "Non-Officer", CardSubtype.Human);
        var blocker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var value = Assert.IsType<GroupedHitAttackValue>(GroupedHitAttackValue.For(game.Alice));
        var offered = officers.Append(outsider).ToArray();
        var forecast = Assert.IsType<GroupedHitAttackValue.Forecast>(value.Against(game.Bob, offered));

        Assert.Equal(0, forecast.Score([officers[0]]));
        Assert.Equal(0, forecast.Score([officers[0], outsider]));
        Assert.Equal(4, forecast.Score(officers));

        game.Services.Effects.Register(RuleEffects.AdditionalBlocksThisTurn(blocker, officers.Length - 1));
        var additional = Assert.IsType<GroupedHitAttackValue.Forecast>(value.Against(game.Bob, offered));
        Assert.Equal(0, additional.Score(officers));
    }

    [Fact]
    public void AGroupedHitWithOneInstructionEarnsItsRewardOnce()
    {
        using var game = Seats(2);
        game.Place(game.Alice, Tactics);
        var first = Officer(game, "First Ally", CardSubtype.Ally);
        var second = Officer(game, "Second Ally", CardSubtype.Ally);
        Permanent[] attackers = [first, second, Officer(game, "Non-Ally")];
        var value = Assert.IsType<GroupedHitAttackValue>(GroupedHitAttackValue.For(game.Alice));
        var forecast = Assert.IsType<GroupedHitAttackValue.Forecast>(value.Against(game.Bob, attackers));

        Assert.Equal(2, forecast.Score([first]));
        Assert.Equal(2, forecast.Score(attackers));
        Assert.Equal(0, forecast.Score([attackers[2]]));
    }

    [Fact]
    public async Task TheGroupedEventPlaysEveryJoinedExampleTheProductSupplies()
    {
        var on = new GroupCombatDamageEventGame();
        var then = new JoinedInstructionGame();
        foreach (var head in on.Heads)
        foreach (var words in then.Words.Where(words => TriggerProductGame.Allowed(head, words)))
        {
            using var game = Seats(4);
            await TriggerProductGame.Play(game, game.Alice, game.Alice, on, head, then, words);
        }
    }
}
