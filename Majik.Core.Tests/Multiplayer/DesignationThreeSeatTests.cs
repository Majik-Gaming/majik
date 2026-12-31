using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class DesignationThreeSeatTests
{
    private const OpponentWordings Opponent = OpponentWordings.AnOpponent;
    private const OpponentWordings Defender = OpponentWordings.DefendingPlayer;

    [Theory]
    [ThreeSeatCase("Absolving Lammasu", 3, Opponent, "dies")]
    [ThreeSeatCase("Coveted Peacock", 2, Defender, "attacks", true)]
    [ThreeSeatCase("Goblin Racketeer", 1, Defender, "attacks", true)]
    [ThreeSeatCase("Insufferable Balladeer", 1, Opponent, "enters")]
    [ThreeSeatCase("Oceanus Dragon", 2, Opponent, "enters")]
    [ThreeSeatCase("Taunting Kobold", 2, Opponent, "attacks")]
    [ThreeSeatCase("Taunting Sliver", 1, Opponent, "sliver")]
    public async Task DesignatesOnlyTheCreatureChosenByTheTrigger(string name, string when, bool defendingOnly = false)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 10)]);
        using var game = new TestGame(seat, seat, seat);
        var ours = game.Place(game.Alice, "Grizzly Bears");
        var ignored = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var chosen = (Permanent)game.Place(game.Carol, "Hill Giant");
        var source = when == "enters" ? null : (Permanent)game.Place(game.Alice, name);
        game.Script(game.Alice).OtherTargets = request =>
        {
            Assert.Contains(chosen, request.LegalCandidates);
            Assert.DoesNotContain(ours, request.LegalCandidates);
            Assert.Equal(!defendingOnly, request.LegalCandidates.Contains(ignored));
            return [chosen];
        };
        switch (when)
        {
            case "enters":
                await game.EnterAsync(game.Alice, name);
                break;
            case "dies":
                game.Leave(source!, ZoneType.Graveyard);
                break;
            case "sliver":
                await game.EnterAsync(game.Alice, "Metallic Sliver");
                break;
            case "attacks":
                source!.ClearSummoningSickness();
                game.Script(game.Alice).QueueYesNo(true);
                game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(source, game.Carol)]));
                await game.RunTurnAsync(game.Alice);
                break;
        }
        await game.ResolveAsync();
        Assert.Equal(when == "dies", chosen.IsSuspected);
        Assert.Equal(when != "dies", game.Game.IsGoadedBy(game.Alice, chosen));
        Assert.False(ignored.IsSuspected);
        Assert.False(game.Game.IsGoadedBy(game.Alice, ignored));
    }

    [Theory]
    [ThreeSeatCase("Sly Instigator", 1, Opponent)]
    public async Task ActivationDesignatesItsChosenCreature(string name)
    {
        using var game = new TestGame(carol: new TestSeat());
        var source = (Permanent)game.Place(game.Alice, name);
        source.ClearSummoningSickness();
        var ignored = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var chosen = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        game.AddMana(game.Alice, "U");
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        Assert.True(await game.ActivateAsync(game.Alice, ability, [chosen]));
        await game.ResolveAsync();
        Assert.True(game.Game.IsGoadedBy(game.Alice, chosen));
        Assert.False(game.Game.IsGoadedBy(game.Alice, ignored));
    }

    [Theory]
    [ThreeSeatCase("Kaima, the Fractured Calm", 1, Opponent, true)]
    [ThreeSeatCase("Taunt from the Rampart", 1, Opponent, false)]
    public async Task AGroupCanReachBothOpponents(string name, bool enchantedOnly)
    {
        using var game = new TestGame(carol: new TestSeat());
        var ours = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var bare = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var marked = new[] { game.Bob, game.Carol }.Select(seat => (Permanent)game.Place(seat, "Hill Giant")).ToArray();
        if (enchantedOnly)
        {
            foreach (var creature in marked.Append(ours))
                ((Permanent)game.Place(game.Alice, "Holy Strength")).AttachTo(creature);
            var kaima = (Permanent)game.Place(game.Alice, name);
            await game.BeginStepAsync(StepStateType.End);
            Assert.Equal(2, kaima.Counters.Count(CounterType.PlusOnePlusOne));
        }
        else
        {
            var spell = game.Place(game.Alice, name, ZoneType.Hand);
            game.AddMana(game.Alice, "3RW");
            Assert.True(await game.CastAsync(game.Alice, spell));
            await game.ResolveAsync();
        }
        Assert.All(marked, creature => Assert.True(game.Game.IsGoadedBy(game.Alice, creature)));
        Assert.Equal(!enchantedOnly, game.Game.IsGoadedBy(game.Alice, bare));
        Assert.False(game.Game.IsGoadedBy(game.Alice, ours));
    }
}
