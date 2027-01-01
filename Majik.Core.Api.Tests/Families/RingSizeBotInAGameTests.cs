using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Both bots and "base power and toughness 5/5 until end of turn" (CR 613.4b): for a creature of their own that it
/// makes bigger in a fight, never for one of an opponent.</summary>
[OwnCardRows("which ability of its own creature a bot keeps, and how it fights with it")]
public sealed class RingSizeBotInAGameTests
{
    private const int Seed = 527;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotCastsItOnItsOwnBlockerThatThenWinsTheFight(bool client)
    {
        using var game = Table(client);
        game.Alice.SetLifeTotal(3);
        var blocker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var attacker = (Permanent)game.Place(game.Bob, "Hill Giant");
        var bystander = game.Place(game.Bob, "Memnite");
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Island");
        var trick = game.Place(game.Alice, "Dreadful as the Storm", ZoneType.Hand);
        attacker.ClearSummoningSickness();
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(attacker, game.Alice)]));
        var casts = game.Record<SpellCastEvent>();

        await game.RunTurnAsync(game.Bob);

        Assert.Same(blocker, Assert.IsType<Spell>(Assert.Single(casts).Spell).ChosenTargets[0]);
        Assert.Equal(ZoneType.Graveyard, trick.Zone);
        Assert.Equal(ZoneType.Graveyard, attacker.Zone);
        Assert.Equal(ZoneType.Battlefield, blocker.Zone);
        Assert.Equal(ZoneType.Battlefield, bystander.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotKeepsItWhenOnlyAnOpposingCreatureWouldGrow(bool client)
    {
        using var game = Table(client);
        var own = game.Place(game.Alice, new Creature("Large creature", "", 6, 6));
        var attacker = (Permanent)game.Place(game.Bob, "Memnite");
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Island");
        var trick = game.Place(game.Alice, "Dreadful as the Storm", ZoneType.Hand);
        attacker.ClearSummoningSickness();
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(attacker, game.Alice)]));
        var casts = game.Record<SpellCastEvent>();

        await game.RunTurnAsync(game.Bob);
        await game.RunTurnAsync(game.Alice, 3);

        Assert.Empty(casts);
        Assert.Equal(ZoneType.Hand, trick.Zone);
        Assert.Equal(ZoneType.Battlefield, own.Zone);
    }

    // CR 613.1f: the bigger creature loses every ability it had, also the one that wins or survives this fight.
    [Theory]
    [InlineData("Darksteel Myr", false, false)]
    [InlineData("Darksteel Myr", true, false)]
    [InlineData("Typhoid Rats", false, false)]
    [InlineData("Typhoid Rats", true, false)]
    [InlineData("Grizzly Bears", false, true)]
    public async Task TheBotDoesNotTakeAwayTheAbilityThatItsBlockerFightsWith(string name, bool client, bool casts)
    {
        using var game = Table(client);
        game.Alice.SetLifeTotal(3);
        var blocker = (Permanent)game.Place(game.Alice, name);
        var attacker = (Permanent)game.Place(game.Bob, name == "Grizzly Bears" ? "Hill Giant" : "Ancient Brontodon");
        for (var i = 0; i < 2; i++) game.Place(game.Alice, "Island");
        var trick = game.Place(game.Alice, "Dance of the Skywise", ZoneType.Hand);
        attacker.ClearSummoningSickness();
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(attacker, game.Alice)]));

        await game.RunTurnAsync(game.Bob);

        Assert.Equal(casts ? ZoneType.Graveyard : ZoneType.Hand, trick.Zone);
        Assert.Equal(name == "Typhoid Rats" ? ZoneType.Graveyard : ZoneType.Battlefield, blocker.Zone);
        Assert.Equal(name == "Darksteel Myr" ? ZoneType.Battlefield : ZoneType.Graveyard, attacker.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotShrinksTheEnemyAttackerInsteadOfItsOwnBlocker(bool client)
    {
        using var game = Table(client);
        game.Alice.SetLifeTotal(3);
        var blocker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var attacker = (Permanent)game.Place(game.Bob, "Hill Giant");
        var bystander = game.Place(game.Bob, "Ancient Brontodon");
        attacker.ClearSummoningSickness();
        var trick = game.Place(game.Alice, "Diminish", ZoneType.Hand);
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType is StepStateType.DeclareAttackers or StepStateType.DeclareBlockers)
                game.AddMana(game.Alice, "U");
        });
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(attacker, game.Alice)]));
        var casts = game.Record<SpellCastEvent>();

        await game.RunTurnAsync(game.Bob);

        Assert.Same(attacker, Assert.IsType<Spell>(Assert.Single(casts).Spell).ChosenTargets[0]);
        Assert.Equal(ZoneType.Graveyard, trick.Zone);
        Assert.Equal(ZoneType.Battlefield, blocker.Zone);
        Assert.Equal(ZoneType.Battlefield, bystander.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotNamesThePlayerWhoseCreatureItNeedsToShrink(bool client)
    {
        var seat = new TestSeat(Deck: ["Wastes", "Wastes", "Wastes"], Life: 3);
        using var game = new TestGame(seat, seat, seat, seed: Seed);
        game.SetAgent(game.Alice, Bot(game.Alice, client, Seed));
        game.Carol.SetLifeTotal(1);
        var blocker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var attacker = (Permanent)game.Place(game.Bob, "Hill Giant");
        attacker.ClearSummoningSickness();
        var trick = game.Place(game.Alice, "Polymorphist's Jest", ZoneType.Hand);
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType is StepStateType.DeclareAttackers or StepStateType.DeclareBlockers)
                game.AddMana(game.Alice, "1UU");
        });
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(attacker, game.Alice)]));
        var casts = game.Record<SpellCastEvent>();

        await game.RunTurnAsync(game.Bob);

        var cast = Assert.IsType<Spell>(Assert.Single(casts).Spell);
        Assert.Same(trick, cast.Card);
        Assert.Same(game.Bob, Assert.Single(cast.ChosenTargets));
        Assert.Equal(ZoneType.Battlefield, blocker.Zone);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Diminish", false)]
    [InlineData("Square Up", true)]
    public async Task FourSeededBotsFinishAfterACombatSizeChange(string name, bool client)
    {
        var seat = new TestSeat(Deck: ["Wastes", "Wastes", "Wastes"], Life: 3);
        using var game = new TestGame(seat, seat, seat, dave: seat, seed: Seed, playersGame: true);
        game.SetAgent(game.Alice, Bot(game.Alice, client, Seed));
        var blocker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var attacker = (Permanent)game.Place(game.Bob, "Hill Giant");
        attacker.ClearSummoningSickness();
        var trick = game.Place(game.Alice, name, ZoneType.Hand);
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType is StepStateType.DeclareAttackers or StepStateType.DeclareBlockers)
                game.AddMana(game.Alice, name == "Diminish" ? "U" : "1U");
        });
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(attacker, game.Alice)]));
        var casts = game.Record<SpellCastEvent>();
        using var faults = EngineDiagnostics.Collect();

        await game.RunTurnAsync(game.Bob);
        var cast = Assert.IsType<Spell>(Assert.Single(casts).Spell);
        Assert.Same(trick, cast.Card);
        Assert.Same(name == "Diminish" ? attacker : blocker, Assert.Single(cast.ChosenTargets));

        for (var i = 1; i < game.Players.Count; i++)
            game.SetAgent(game.Players[i], Bot(game.Players[i], client: i % 2 == 0, Seed + i));
        await game.PlayOnAsync(game.Carol, turn: 3, lastTurn: 24).WaitAsync(HangGuard.Bound);

        Assert.Empty(faults.Faults);
        Assert.Single(game.Players, player => !player.HasLost);
    }

    private static TestGame Table(bool client)
    {
        var game = new TestGame(new TestSeat(Deck: [.. Enumerable.Repeat("Wastes", 9)]),
            new TestSeat(Deck: [.. Enumerable.Repeat("Wastes", 9)]), seed: Seed);
        game.SetAgent(game.Alice, Bot(game.Alice, client, Seed));
        return game;
    }
    private static IPlayerAgent Bot(Player player, bool client, int seed) => client
        ? BotSeat.Create(player, "Default", seed, "heuristic")
        : new HeuristicBotAgent();
}
