using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class RegaliaInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task AJustCastRegaliaCrewsAndAttacksEvenIfItsTriggerOutlivesIt(int seats, bool leaves)
    {
        using var game = new TestGame(new(Deck: ["Island", "Hill Giant", "Forest", "Swamp"]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var player = game.Alice;
        if (leaves) await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        var pilot = (Permanent)game.Place(player, "Llanowar Elves");
        ICard[]? beforeAttack = null;
        var reveals = game.Record<CardRevealedEvent>();
        var source = (Permanent)game.Place(player, "The Regalia", ZoneType.Hand);
        var script = game.Script(player);
        script.QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.AddMana(player, "CCCC");
            return new PriorityAction.CastSpell(source, []);
        });
        script.QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
        {
            Assert.Equal(ZoneType.Battlefield, source.Zone);
            Assert.False(source.IsEffectivelyCreature());
            var crew = Assert.Single(source.Abilities.OfType<ActivatedAbility>(), ability => ability.Label == "Crew 1");
            script.QueueChoice(_ => [pilot]);
            return new PriorityAction.ActivateAbility(crew, []);
        });
        script.QueueAttackers(new CombatPlan([new(source, game.Players[^1])]));
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            beforeAttack = player.Zones.Library.CardsView.ToArray();
            Assert.True(pilot.IsTapped);
            Assert.Same(source, Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).Source);
            if (leaves) ScenarioKit.Leave(game, source);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(player);

        Assert.NotNull(beforeAttack);
        Assert.Equal(leaves ? ZoneType.Exile : ZoneType.Battlefield, source.Zone);
        var match = Array.FindIndex(beforeAttack, card => CurrentCharacteristics.HasType(card, CardType.Land));
        Assert.InRange(match, 0, beforeAttack.Length - 2);
        Assert.Equal(beforeAttack[..(match + 1)], reveals.Select(e => e.Card));
        Assert.Equal(ZoneType.Battlefield, beforeAttack[match].Zone);
        Assert.True(Assert.IsAssignableFrom<Permanent>(beforeAttack[match]).IsTapped);
        Assert.Equal(beforeAttack[(match + 1)..].Concat(beforeAttack[..match]), player.Zones.Library.CardsView);
        Assert.Equal(0, game.Services.LandDrops.DropsUsedThisTurn(player));
    }
}
