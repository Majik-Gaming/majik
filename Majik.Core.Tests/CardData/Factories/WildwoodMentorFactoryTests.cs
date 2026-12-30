using Majik.Core.Abilities;
using Majik.Core.Cards.Types;
using Majik.Core.Tokens;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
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
        var bystander = (Permanent)game.Place(game.Alice, "Hill Giant");
        await game.EnterAsync(game.Alice, "Ornithopter");
        await game.ResolveAsync();
        await MakeToken(game.Bob);
        await game.ResolveAsync();
        Assert.Equal(0, mentor.Counters.Count(CounterType.PlusOnePlusOne));
        await MakeToken(game.Alice);
        await game.ResolveAsync();
        Assert.Equal(1, mentor.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(2, mentor.GetEffectivePower());

        game.Services.Effects.Register(PtEffects.BecomesPt(mentor, 2, 5));
        var power = mentor.GetEffectivePower();
        mentor.ClearSummoningSickness();
        ally.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan(
            [new AttackerDeclaration(mentor, game.Bob), new AttackerDeclaration(ally, game.Bob)]));
        game.Script(game.Alice).QueueTargets([ally]);
        game.Script(game.Bob).QueueBlockers(BlockPlan.None);
        (int Power, int Toughness)? allyAtEnd = null;
        (int Power, int Toughness)? mentorAtEnd = null;
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType != StepStateType.End) return;
            allyAtEnd = (ally.GetEffectivePower(), ally.GetEffectiveToughness());
            mentorAtEnd = (mentor.GetEffectivePower(), mentor.GetEffectiveToughness());
        });
        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        var offer = Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Equal((1, 1), (offer.MinTargets, offer.MaxTargets));
        Assert.Same(ally, Assert.Single(offer.LegalCandidates));
        Assert.DoesNotContain(mentor, offer.LegalCandidates);
        Assert.DoesNotContain(bystander, offer.LegalCandidates);
        Assert.Equal((2 + power, 2 + power), allyAtEnd);
        Assert.Equal((3, 6), mentorAtEnd);
        Assert.Equal((2, 2), (ally.GetEffectivePower(), ally.GetEffectiveToughness()));

        async Task MakeToken(Player owner)
        {
            using var scope = game.Game.EnterScope();
            await TokenFactory.CreateOnBattlefieldAsync(new TokenFactory.TokenSpec(1, 1, [CardSubtype.Soldier]), owner,
                ResolutionContext.For(owner, null, game.Context(owner), chosenTargets: null));
        }
    }
}
