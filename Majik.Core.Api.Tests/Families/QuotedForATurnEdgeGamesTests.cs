using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Where an ability lent for a turn could be lent to too much or for too long: a land that came this turn, a source
/// that is gone, a copy, a permanent phased out past the turn, a second loan of the same tap, a fork of the game, and what a
/// person at the table is offered.</summary>
[OwnCardRows("Each row is an interaction of the lent ability with another rule, not a line of the card.")]
[Trait("NotAGuard", "Edge games of the quoted-abilities release.")]
public sealed class QuotedForATurnEdgeGamesTests
{
    private static async Task Cast(TestGame game, Player caster, string card, string price, params object[] targets)
    {
        game.AddMana(caster, price);
        Assert.True(await game.CastAsync(caster, game.Place(caster, card, ZoneType.Hand), targets), $"{card} is cast");
        await game.ResolveAsync();
    }

    private static Permanent Ready(TestGame game, Player player, string name)
    {
        var permanent = (Permanent)game.Place(player, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }

    private static ActivatedAbility LentTap(Permanent bearer) => Assert.Single(bearer.Abilities.OfType<ActivatedAbility>());

    // CR 302.6: only a creature waits a turn to tap for an ability.
    [Fact]
    public async Task ALandThatCameThisTurnTapsForFlameFusilladeAndACreatureDoesNot()
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        game.SetTurn(alice);
        var land = (Permanent)game.Enter(alice, "Forest");
        var bears = (Permanent)game.Enter(alice, "Grizzly Bears");
        await Cast(game, alice, "Flame Fusillade", "{3}{R}");

        Assert.False(await game.ActivateAsync(alice, LentTap(bears), bob));
        game.Script(alice).DiscardQueuedAnswers();
        Assert.True(await game.ActivateAsync(alice, LentTap(land), bob));
        await game.ResolveAsync();

        Assert.Equal(19, bob.LifeTotal);
    }

    // CR 113.7a, 608.2h: the ability doesn't need its source, whose last known power and abilities count.
    [Theory]
    [InlineData("Brawl", "{3}{R}{R}", 2)]
    [InlineData("Lightning Volley", "{3}{R}", 1)]
    public async Task TheLentDamageOutlivesItsCreature(string card, string price, int life)
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var nighthawk = Ready(game, alice, "Vampire Nighthawk");
        var dreadmaw = Ready(game, bob, "Colossal Dreadmaw");
        await Cast(game, alice, card, price);

        Assert.True(await game.ActivateAsync(alice, LentTap(nighthawk), dreadmaw));
        game.Leave(nighthawk, ZoneType.Graveyard);
        await game.ResolveAsync();

        // Deathtouch and lifelink are its own (CR 702.2b, 702.15b).
        Assert.Equal(ZoneType.Graveyard, dreadmaw.Zone);
        Assert.Equal(20 + life, alice.LifeTotal);
    }

    // CR 707.2: a copy takes what is printed. CR 400.7: a card that left and came back is another object.
    [Fact]
    public async Task ACopyAndAReturnedCardHaveNothingLent()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var bears = Ready(game, alice, "Grizzly Bears");
        await Cast(game, alice, "Retraction Helix", "{U}", bears);

        var clone = (Permanent)game.Place(alice, "Clone", ZoneType.Hand);
        game.AddMana(alice, "{3}{U}");
        game.Script(alice).QueueFromPile(bears);
        Assert.True(await game.CastAsync(alice, clone));
        await game.ResolveAsync();
        Assert.Equal(2, clone.GetEffectivePower());
        Assert.Empty(clone.Abilities.OfType<ActivatedAbility>());

        Assert.Single(bears.Abilities.OfType<ActivatedAbility>());
        game.Leave(bears, ZoneType.Exile);
        game.Enter(alice, bears);
        Assert.Empty(bears.Abilities.OfType<ActivatedAbility>());
    }

    // CR 514.2, 702.26f: the turn ends for a phased-out permanent too.
    [Fact]
    public async Task APermanentPhasedOutPastTheTurnComesBackWithoutIt()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        for (var i = 0; i < 3; i++) game.Place(alice, "Forest", ZoneType.Library);
        for (var i = 0; i < 3; i++) game.Place(game.Bob, "Forest", ZoneType.Library);
        var bears = Ready(game, alice, "Grizzly Bears");
        await Cast(game, alice, "Retraction Helix", "{U}", bears);
        using (game.Game.EnterScope()) bears.SetPhasedStatus(new(alice.Id));

        await game.PlayOnAsync(alice, 1, 3);

        Assert.True(bears.IsPresentOnBattlefield);
        Assert.Empty(bears.Abilities.OfType<ActivatedAbility>());
    }

    // CR 113.2c, 602.2b: two instances, one tap to pay with.
    [Fact]
    public async Task TwoLentTapsAreOneUse()
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var bears = Ready(game, alice, "Grizzly Bears");
        await Cast(game, alice, "Lightning Volley", "{3}{R}");
        await Cast(game, alice, "Lightning Volley", "{3}{R}");
        var lent = bears.Abilities.OfType<ActivatedAbility>().ToList();
        Assert.Equal(2, lent.Count);

        Assert.True(await game.ActivateAsync(alice, lent[0], bob));
        await game.ResolveAsync();
        Assert.False(await game.ActivateAsync(alice, lent[1], bob));
        game.Script(alice).DiscardQueuedAnswers();

        Assert.Equal(19, bob.LifeTotal);
    }

    // CR 605.1a, 107.5: "any color" is five answers to one tap.
    [Fact]
    public async Task OneForestUnderDivergentGrowthPaysForOneMana()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var forest = (Permanent)game.Place(alice, "Forest");
        await Cast(game, alice, "Divergent Growth", "{G}");

        Assert.False(await game.CastAsync(alice, game.Place(alice, "Watchwolf", ZoneType.Hand)));
        Assert.False(forest.IsTapped);
        Assert.True(await game.CastAsync(alice, game.Place(alice, "Lightning Bolt", ZoneType.Hand), game.Bob));
        Assert.True(forest.IsTapped);
    }

    // A payment made for the player takes the tap, not the land (CR 601.2g).
    [Fact]
    public async Task AnAutomaticPaymentUnderRainOfFilthTapsTheLandItCanTap()
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        for (var i = 0; i < 2; i++) game.Place(alice, "Swamp");
        await Cast(game, alice, "Rain of Filth", "{B}");

        Assert.True(await game.CastAsync(alice, game.Place(alice, "Sign in Blood", ZoneType.Hand), bob));

        Assert.Equal(2, alice.Zones.Battlefield.GetCards().Count(card => card.Name == "Swamp"));
    }

    // CR 603.10a, 400.7: the card is gone before the trigger resolves. The price may still be paid, and buys
    // nothing; a borrowed one comes back to its owner.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ABotPaysNothingForATenaciousDeadItDoesNotGet(bool borrowed, bool desktop)
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var dead = (Permanent)game.Place(borrowed ? game.Bob : alice, "Tenacious Dead");
        if (borrowed) dead.ChangeController(alice);
        var swamps = new[] { (Permanent)game.Place(alice, "Swamp"), (Permanent)game.Place(alice, "Swamp") };
        game.SetAgent(alice, desktop
            ? new BotPlayerAgent(alice, new BotConfig("Default", RandomSeed: 1, PrioritySearchEnabled: false)) : new HeuristicBotAgent());
        game.Leave(dead, ZoneType.Graveyard);
        game.Services.Triggers.PutPendingTriggersOnStack(alice);
        Assert.False(game.Services.Stack.IsEmpty);

        if (!borrowed) using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(dead, ZoneType.Graveyard, ZoneType.Exile, alice);
        await game.ResolveAsync();

        Assert.Equal(borrowed ? ZoneType.Graveyard : ZoneType.Exile, dead.Zone);
        Assert.All(swamps, swamp => Assert.False(swamp.IsTapped));
    }

    // The bots search in copies of the game: the lent ability is there, and is the copy's own.
    [Fact]
    public async Task AForkHasTheLentTapAndTheLentMana()
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        game.SetTurn(alice);
        var bears = Ready(game, alice, "Grizzly Bears");
        var forest = (Permanent)game.Place(alice, "Forest");
        var giant = Ready(game, bob, "Hill Giant");
        await Cast(game, alice, "Retraction Helix", "{U}", bears);
        await Cast(game, alice, "Divergent Growth", "{G}");

        var agents = new Dictionary<Player, ScriptedAgent>();
        var fork = SandboxGame.From(game.Players, new GameRandom(7593),
            seat => agents[seat] = new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Context().TurnState, game.Services.Cards);
        using (fork.Driver.Open())
        {
            var me = fork.State.PlayerFor(alice);
            fork.Driver.SetPosition(me, 1, StepStateType.PreCombatMain);
            var bearer = (Permanent)fork.State.CardMap[bears.InstanceId];
            var theirs = fork.State.CardMap[giant.InstanceId];
            var land = (Permanent)fork.State.CardMap[forest.InstanceId];
            Assert.Equal(forest.Abilities.OfType<ManaAbility>().Count(), land.Abilities.OfType<ManaAbility>().Count());

            agents[me].QueueTargets([theirs]);
            Assert.True(await fork.Driver.ActAsync(me, new PriorityAction.ActivateAbility(LentTap(bearer), [])));
            await fork.Driver.PriorityRoundAsync();
            Assert.Equal(ZoneType.Hand, theirs.Zone);
            Assert.True(bearer.IsTapped);
        }

        Assert.Equal(ZoneType.Battlefield, giant.Zone);
        Assert.False(bears.IsTapped);
    }

    // CR 113.8, 514.2: a person at the table is offered the ability, sees its words, and has it this turn only.
    [Fact]
    public async Task APersonIsOfferedTheLentTapWithItsWordsUntilTheTurnEnds()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Retraction Helix"], Battlefield: ["Grizzly Bears", "Island"]),
            new Seat(Battlefield: ["Hill Giant"]));
        var helix = table.In(table.Alice, ZoneType.Hand, "Retraction Helix");
        var bears = table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var giant = table.In(table.Bob, ZoneType.Battlefield, "Hill Giant");
        ((Permanent)bears).ClearSummoningSickness();
        table.TargetOrder.Enqueue(bears.InstanceId);
        table.TargetOrder.Enqueue(giant.InstanceId);
        IReadOnlyList<AbilityDto>? words = null;
        var (cast, used, offeredLater) = (false, false, false);

        IReadOnlyList<AbilityDto> Shown() => table.Facade.GetStateFor(table.Alice.Id)!.Players
            .SelectMany(player => player.Battlefield.Cards).Single(card => card.InstanceId == bears.InstanceId).Abilities;
        await table.RunAsync(prompt =>
        {
            var offer = prompt.LegalActions?.ActivatableAbilities.FirstOrDefault(a => a.PermanentInstanceId == bears.InstanceId);
            if (!table.AliceTurn || used)
            {
                offeredLater |= offer is not null || !table.AliceTurn && Shown().Count > 0;
                return null;
            }
            if (!table.IsMain || table.StackCount > 0) return null;
            if (!cast)
            {
                Assert.Null(offer);
                cast = true;
                return LiveTable.Cast(helix);
            }
            Assert.NotNull(offer);
            words = Shown();
            used = true;
            return new ActivateAbilityCommand(bears.InstanceId, offer.AbilityId);
        }, maxTurns: 2);

        Assert.Empty(table.Problems);
        Assert.Equal(ZoneType.Hand, giant.Zone);
        var lent = Assert.Single(words!);
        Assert.Contains("nonland permanent", lent.Text ?? lent.Description, StringComparison.OrdinalIgnoreCase);
        Assert.False(offeredLater);
    }
}
