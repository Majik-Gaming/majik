using Majik.Bot;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(AttackedOpponentsReductionFamily.FamilyName)]
public sealed class AttackedOpponentsReductionLineGames
{
    internal const string FastForward = "Fast Forward";
    private static readonly string[] Deck = ["Forest", "Forest", "Forest", "Forest"];
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => Play(name, 2));

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffectCase]
    public Task AttackingThenCastingWithAnotherReducer(int seats) => Play(FastForward, seats);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Own the Day", 2)]
    [InlineData("Own the Day", 4)]
    public Task TheDiscountPaysForTheExtraCombatSpell(string name, int seats) => Play(name, seats);

    internal static async Task Play(string name, int seats)
    {
        var deck = new TestSeat(Deck: Deck);
        using var game = new TestGame(deck, deck, seats >= 3 ? deck : null, dave: seats >= 4 ? deck : null, playersGame: true);
        Table.Count();
        var alice = game.Alice;
        var bob = game.Bob;
        var spell = game.Place(alice, name, ZoneType.Hand);
        var first = (Permanent)game.Place(alice, "Grizzly Bears");
        var second = (Permanent)game.Place(alice, "Grizzly Bears");
        game.Place(alice, "Goblin Electromancer");
        var opponents = game.Players.Skip(1).Select(player => (Permanent)game.Place(player, "Llanowar Elves")).ToArray();
        var printed = ManaCost.Parse(spell.ManaCost!);
        var lands = Enumerable.Range(0, printed.TotalValue - 1)
            .Select(i => (Land)game.Place(alice, i < printed.Red ? "Mountain" : "Wastes")).ToArray();
        var multiplayer = game.Players.Count >= 4;
        game.Script(alice).QueueAttackers(new CombatPlan([new(first, bob), new(second, multiplayer ? game.Carol : bob)]));
        var prices = new List<string>();
        string Quote() => CastOptions.Candidates(alice, game.Context(alice)).Single(option => option.Card == spell).ManaCost.ToBraceString();

        game.Script(alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            prices.Add(Quote());
            return PriorityAction.Pass;
        });
        if (multiplayer)
            game.Script(alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
            {
                game.Game.Leave(bob, LeaveReason.Conceded);
                return PriorityAction.Pass;
            });
        game.Script(alice).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            prices.Add(Quote());
            return new PriorityAction.CastSpell(spell, []);
        });

        await game.RunTurnAsync(alice);

        var before = printed.WithGeneric(printed.Generic - 1);
        var after = before.WithGeneric(before.Generic - (multiplayer ? 2 : 1));
        Assert.Equal([before.ToBraceString(), after.ToBraceString()], prices);
        Assert.Equal(after.TotalValue, lands.Count(land => land.IsTapped));
        Assert.Equal(multiplayer, bob.HasLost);
        Assert.Null(game.Game.GoaderIdsInTurnOrder(first));
        foreach (var creature in opponents.Skip(multiplayer ? 1 : 0))
            if (name == FastForward) Assert.Equal([alice.Id], game.Game.GoaderIdsInTurnOrder(creature));
            else Assert.Null(game.Game.GoaderIdsInTurnOrder(creature));
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BothBotsTimeTheCastAroundPossibleSavings(bool client, bool attacker)
    {
        using var game = Table.New(deck: Deck);
        var alice = game.Alice;
        var spell = game.Place(alice, FastForward, ZoneType.Hand);
        if (attacker) game.Place(alice, "Hill Giant");
        game.Place(game.Bob, "Llanowar Elves");
        var lands = Enumerable.Range(0, 5).Select(_ => (Land)game.Place(alice, "Mountain")).ToArray();
        StepStateType? castAt = null;
        StepStateType? step = null;
        game.Services.EventBus.Subscribe<StepStartedEvent>(e => step = e.StepType);
        game.Services.EventBus.Subscribe<SpellCastEvent>(e =>
        {
            if (e.Spell.Card == spell) castAt = step;
        });
        game.SetAgent(alice, client
            ? new BotPlayerAgent(alice, new BotConfig("Burn", PrioritySearchEnabled: false))
            : new HeuristicBotAgent());

        await game.RunTurnAsync(alice);

        Assert.Equal(attacker ? StepStateType.PostCombatMain : StepStateType.PreCombatMain, castAt);
        Assert.Equal(attacker ? 4 : 5, lands.Count(land => land.IsTapped));
    }
}
