using Majik.Bot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

[Trait("Category", "DeckCardBehaviour")]
[Trait("NotAGuard", "Plays seeded games with both bots at two and four seats.")]
public sealed class ReleasedPermanentBotGames
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Imps' Taunt", 2, false)]
    [InlineData("Imps' Taunt", 2, true)]
    [InlineData("Imps' Taunt", 4, false)]
    [InlineData("Imps' Taunt", 4, true)]
    public async Task AForcedAttackSpellWaitsWhenThereIsNoUsefulAttack(string name, int seats, bool client)
    {
        var extra = seats == 4 ? new TestSeat() : null;
        using var game = new TestGame(carol: extra, dave: extra);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        var attacker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        attacker.HasSummoningSickness = true;
        game.Place(game.Alice, "Hill Giant");
        game.AddMana(game.Alice, "4B");
        var bot = Agent(game, client);
        game.SetTurn(game.Bob, StepStateType.BeginningOfCombat, turn: 2);

        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        attacker.ClearSummoningSickness();
        game.SetTurn(game.Bob, StepStateType.End, turn: 2);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Equal(ZoneType.Hand, spell.Zone);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Fiendlash", 2, false)]
    [InlineData("Fiendlash", 4, false)]
    [InlineData("Fiendlash", 2, true)]
    [InlineData("Fiendlash", 4, true)]
    public async Task TheBotEquipsBeforeCombatAndKeepsTheBearer(string name, int seats, bool client)
    {
        var foe = new TestSeat(Life: 4);
        var extra = seats == 4 ? foe : null;
        using var game = new TestGame(new TestSeat(Deck: ["Mountain", name]), foe, extra, dave: extra);
        var bearer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var equipment = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        foreach (var opponent in game.Players.Where(player => player != game.Alice))
            ((Permanent)game.Place(opponent, "Grizzly Bears")).Tap();
        game.SetAgent(game.Alice, Agent(game, client));
        var activations = game.Record<AbilityActivatedEvent>();
        var casts = game.Record<SpellCastEvent>();
        var damage = game.Record<CombatDamageDealtEvent>();

        game.SetTurn(game.Alice, turn: 2);
        // Supply mana in the pool so both agents can pay the activation cost (item 348966503).
        game.AddMana(game.Alice, "3RR");
        await game.ResolveAsync();
        Assert.Single(casts, cast => cast.Spell.Card == equipment);
        Assert.Equal(ZoneType.Battlefield, equipment.Zone);
        Assert.Same(bearer, equipment.AttachedTo);

        await game.RunTurnAsync(game.Alice).WaitAsync(HangGuard.Bound);

        Assert.Same(bearer, equipment.AttachedTo);
        Assert.Single(activations, item => item.Ability.Source == equipment);
        Assert.Contains(damage, hit => hit.SourceCard == bearer && hit.TargetPlayer != null && hit.Amount == 4);
    }

    // CR 508.3a, 509.1c. The Hook's block is for a blocker its bearer beats, never the bearer itself.
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Grappling Hook", 2, false)]
    [InlineData("Grappling Hook", 2, true)]
    // The heuristic bot attacks another player at four seats, where Bob's creature cannot block.
    [InlineData("Grappling Hook", 4, true)]
    public async Task TheBotPullsABlockerItsBearerBeats(string name, int seats, bool client)
    {
        // Lethal on Bob, and walls elsewhere, keep both bots' attack on the player whose creature the Hook can make block.
        var extra = seats == 4 ? new TestSeat() : null;
        using var game = new TestGame(new TestSeat(Deck: ["Mountain", "Mountain"]), new TestSeat(Life: 4), extra, dave: extra);
        var bearer = (Permanent)game.Place(game.Alice, "Hill Giant");
        bearer.ClearSummoningSickness();
        ((Permanent)game.Place(game.Alice, name)).AttachTo(bearer);
        var beaten = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        foreach (var opponent in game.Players.Where(player => player != game.Alice && player != game.Bob))
            game.Place(opponent, "Wall of Stone");
        game.SetAgent(game.Alice, Agent(game, client));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new BlockerDeclaration(beaten, bearer)]));
        var aims = game.Record<TargetsChosenEvent>();

        await game.RunTurnAsync(game.Alice).WaitAsync(HangGuard.Bound);

        var aim = Assert.IsType<Target>(Assert.Single(Assert.Single(aims).Targets));
        Assert.Same(beaten, aim.TargetObject);
        Assert.Equal(ZoneType.Graveyard, beaten.Zone);
        Assert.Equal(ZoneType.Battlefield, bearer.Zone);
    }

    private static IPlayerAgent Agent(TestGame game, bool client) => client
        ? new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 83, PrioritySearchEnabled: false))
        : new HeuristicBotAgent();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Blightbelly Rat", 2, 17)]
    [InlineData("Blightbelly Rat", 4, 19)]
    [InlineData("Blood Petal Celebrant", 2, 23)]
    [InlineData("Blood Petal Celebrant", 4, 29)]
    [InlineData("Core Prowler", 2, 31)]
    [InlineData("Core Prowler", 4, 37)]
    [InlineData("Burning Sun Cavalry", 2, 41)]
    [InlineData("Burning Sun Cavalry", 4, 43)]
    [InlineData("La'An Noonien-Singh, Security", 2, 47)]
    [InlineData("La'An Noonien-Singh, Security", 4, 53)]
    [InlineData("Burning-Tree Vandal", 2, 59)]
    [InlineData("Burning-Tree Vandal", 4, 61)]
    [InlineData("Null Group Biological Assets", 2, 67)]
    [InlineData("Null Group Biological Assets", 4, 71)]
    [InlineData("Pardic Firecat", 2, 73)]
    [InlineData("Pardic Firecat", 4, 79)]
    public async Task BothBotsCastTheCardInASeededGame(string name, int seats, int seed)
    {
        var seat = new TestSeat(Deck: ["Mountain", "Swamp", "Mountain"], Life: 8);
        var multiplayer = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, multiplayer, dave: multiplayer, seed: seed, playersGame: true);
        var hands = new List<Card[]>();
        for (var i = 0; i < seats; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, i % 2 == 0
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + i, PrioritySearchEnabled: false))
                : new HeuristicBotAgent());
            for (var land = 0; land < 3; land++)
            {
                game.Place(player, "Mountain");
                game.Place(player, "Swamp");
            }
            Card[] hand = [game.Place(player, name, ZoneType.Hand), game.Place(player, name, ZoneType.Hand)];
            Assert.All(hand, card => Assert.True(CardImplementation.IsPlayable(card, out var refusal), refusal));
            hands.Add(hand);
        }

        using var faults = EngineDiagnostics.Collect();
        var casts = game.Record<SpellCastEvent>();
        var played = Assert.IsType<GameDriver.GameResult>(
            await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 40).WaitAsync(HangGuard.Bound));
        Assert.All(hands, hand => Assert.Contains(casts, cast => hand.Contains(cast.Spell.Card)));
        Assert.NotNull(played.Winner);
        Assert.Empty(faults.Faults);
    }
}
