using Majik.Core.Abilities;
using Majik.Core.Cards.Types;
using Majik.Core.Tokens;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.StateMachine;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

public sealed class WildwoodMentorTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OnlyYourTokensGrowTheMentorAndItsAttackMeasuresThePower(int seats)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        var mentor = (Permanent)game.Place(game.Alice, "Wildwood Mentor");
        var ally = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        await game.EnterAsync(game.Alice, "Ornithopter");
        await game.ResolveAsync();
        await MakeToken(game.Bob);
        await game.ResolveAsync();
        Assert.Equal(0, mentor.Counters.Count(CounterType.PlusOnePlusOne));
        await MakeToken(game.Alice);
        await game.ResolveAsync();
        Assert.Equal(1, mentor.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(2, mentor.GetEffectivePower());

        mentor.ClearSummoningSickness();
        ally.ClearSummoningSickness();
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        game.Script(game.Alice).QueueTargets([ally]);
        using (game.Game.EnterScope())
        {
            LiveAttack.Declare(game.Alice, game.Bob, mentor, ally);
            game.Services.EventBus.Publish(new CreatureAttacksEvent(mentor, game.Bob));
        }
        await game.ResolveAsync();
        Assert.Equal((4, 4), (ally.GetEffectivePower(), ally.GetEffectiveToughness()));
        Assert.Equal((2, 2), (mentor.GetEffectivePower(), mentor.GetEffectiveToughness()));

        async Task MakeToken(Player owner)
        {
            using var scope = game.Game.EnterScope();
            await TokenFactory.CreateOnBattlefieldAsync(new TokenFactory.TokenSpec(1, 1, [CardSubtype.Soldier]), owner,
                ResolutionContext.For(owner, null, game.Context(owner), chosenTargets: null));
        }
    }
}
