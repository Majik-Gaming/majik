using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Pack tactics reads the total power of the declaration that made the firing (CR 508.3a, 603.4).</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class PackTacticsInAGameTests
{
    private const string Leader = "Werewolf Pack Leader";
    private static readonly TestSeat Seat = new(Deck: Enumerable.Repeat("Island", 12).ToArray());

    [Theory]
    [InlineData("nothing")]
    [InlineData("the other attacker leaves")]
    [InlineData("the source leaves")]
    [InlineData("the other attacker shrinks")]
    public async Task SixPowerDeclaredDrawsWhateverHappensBeforeItResolves(string response)
    {
        using var game = new TestGame(Seat, Seat);
        var leader = Attacker(game, game.Alice, Leader);
        var other = Creature(game, game.Alice, 3);

        var drawn = await Attack(game, [new(leader, game.Bob), new(other, game.Bob)], () =>
        {
            if (response == "the other attacker leaves") game.Leave(other, ZoneType.Hand);
            if (response == "the source leaves") game.Leave(leader, ZoneType.Graveyard);
            if (response == "the other attacker shrinks") other.Counters.Add(Counters.CounterType.MinusOneMinusOne);
        });

        Assert.Equal((1, 1), drawn);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(-1, 3)]
    public async Task LessThanSixPowerDeclaredDoesNotTrigger(params int[] others)
    {
        using var game = new TestGame(Seat, Seat);
        var leader = Attacker(game, game.Alice, Leader);
        var attacks = others.Select(power => new AttackerDeclaration(Creature(game, game.Alice, power), game.Bob));
        Creature(game, game.Alice, 9);

        var drawn = await Attack(game, [new(leader, game.Bob), .. attacks], () => { });

        Assert.Equal((0, 0), drawn);
    }

    [Fact]
    public async Task TheTotalCountsEveryDefender()
    {
        using var game = new TestGame(Seat, Seat, Seat);
        var leader = Attacker(game, game.Alice, Leader);
        var other = Creature(game, game.Alice, 3);

        var drawn = await Attack(game, [new(leader, game.Bob), new(other, game.Carol)], () => { });

        Assert.Equal((1, 1), drawn);
    }

    [Fact]
    public async Task ABonusThatAppliesToAttackingCreaturesIsCounted()
    {
        using var game = new TestGame(Seat, Seat);
        var leader = Attacker(game, game.Alice, Leader);
        var vanguard = Attacker(game, game.Alice, "Adanto Vanguard");
        Assert.Equal(1, vanguard.GetEffectivePower());

        // 3 + 1 as they stood; "as long as this creature is attacking, it gets +2/+0" makes it 6.
        var drawn = await Attack(game, [new(leader, game.Bob), new(vanguard, game.Bob)], () => { });

        Assert.Equal((1, 1), drawn);
    }

    [Fact]
    public async Task ACreatureThatEntersAttackingWasNotAttackedWith()
    {
        using var game = new TestGame(Seat, Seat);
        var leader = Attacker(game, game.Alice, Leader);
        var garrison = Attacker(game, game.Alice, "Hanweir Garrison");
        var attacks = game.Record<Domain.DomainEvents.AttackersDeclaredEvent>();

        var drawn = await Attack(game, [new(leader, game.Bob), new(garrison, game.Bob)], () => { });

        Assert.Single(attacks);
        Assert.Equal(2, game.Alice.Zones.Battlefield.GetCards().Count(card => card.Name.Contains("Human")));
        Assert.Equal((0, 0), drawn);
    }

    [Fact]
    public async Task ACopyOfTheGameKeepsTheDeclaredTotal()
    {
        using var game = new TestGame(Seat, Seat);
        var leader = Attacker(game, game.Alice, Leader);
        var other = Creature(game, game.Alice, 3);
        SandboxGame? fork = null;

        await Attack(game, [new(leader, game.Bob), new(other, game.Bob)], () =>
        {
            game.Leave(other, ZoneType.Hand);
            fork = Copy(game.Game);
        });

        var child = Copy(fork!.Game);
        Assert.True(child.State.IsComplete);
        var you = child.Game.Players[0];
        var before = you.Zones.Hand.GetCards().Count();
        using (child.UncheckedDriver.Open())
            await child.UncheckedDriver.PriorityRoundAsync();

        Assert.Equal(before + 1, you.Zones.Hand.GetCards().Count());
    }

    /// <summary>Attacks, runs <paramref name="respond"/> with the triggers on the stack, and answers how many Leader
    /// abilities were there and how many cards the attacker drew from declaring until after combat.</summary>
    private static async Task<(int Triggers, int Drawn)> Attack(TestGame game, AttackerDeclaration[] attackers, Action respond)
    {
        var you = game.Alice;
        int triggers = 0, held = 0, after = 0;
        var script = game.Script(you);
        script.QueueAttackers(new CombatPlan(attackers));
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            triggers = game.Services.Stack.GetAll().OfType<TriggeredAbility>()
                .Count(ability => ((ICard)ability.Source).Name == Leader);
            respond();
            held = you.Zones.Hand.GetCards().Count();
            return PriorityAction.Pass;
        });
        script.QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            after = you.Zones.Hand.GetCards().Count();
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        return (triggers, after - held);
    }

    private static Permanent Attacker(TestGame game, Player you, string name)
    {
        var card = (Permanent)game.Place(you, name);
        ((Creature)card).ClearSummoningSickness();
        return card;
    }

    private static Creature Creature(TestGame game, Player you, int power)
    {
        var creature = game.Place(you, new Creature($"Attacker of {power}", "", power, 4));
        creature.ClearSummoningSickness();
        return creature;
    }

    private static SandboxGame Copy(Game.Game source) =>
        SandboxGame.From(source.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            source.Services.Stack, source.Services.TurnState, EmbeddedCardRepository.Shared);
}
