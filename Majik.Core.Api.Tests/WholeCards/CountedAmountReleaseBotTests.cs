using Majik.Bot;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class CountedAmountReleaseBotTests
{
    [Theory]
    [InlineData("Rush of Knowledge", false)]
    [InlineData("Bishop of the Bloodstained", true)]
    [InlineData("Kithkeeper", false)]
    public Task BothBotsFinishFourSeatGamesWithRepeatedCopies(string name, bool desktopFirst) =>
        ModalTriggersAndDamageBotGames.Play(name, desktopFirst, seats: 4);

    [Theory]
    [InlineData("Rush of Knowledge", null, 8, false)]
    [InlineData("Rush of Knowledge", "Grizzly Bears", 3, false)]
    [InlineData("Rush of Knowledge", "Grizzly Bears", 4, true)]
    [InlineData("Rush of Knowledge", "Grizzly Bears", 8, true)]
    [InlineData("One with the Machine", null, 8, false)]
    [InlineData("Traverse Eternity", null, 8, false)]
    [InlineData("Torrent of Fire", null, 8, false)]
    public async Task BothBotsCastOnlyUsefulSafeSpells(string name, string? permanent, int library, bool shouldCast)
    {
        foreach (var desktop in new[] { false, true })
        {
            var youDeck = new TestSeat(Deck: Enumerable.Repeat("Island", library).ToArray());
            var theirDeck = new TestSeat(Deck: Enumerable.Repeat("Island", 8).ToArray());
            using var game = Table(desktop, youDeck, theirDeck);
            var you = game.Alice;
            if (permanent is not null) game.Place(you, permanent);
            for (var i = 0; i < 5; i++) game.Place(you, name == "Torrent of Fire" ? "Mountain" : "Island");
            var spell = game.Place(you, name, ZoneType.Hand);
            var casts = game.Record<SpellCastEvent>();

            await game.RunTurnAsync(you, 2).WaitAsync(HangGuard.Bound);

            Assert.True(shouldCast == casts.Any(cast => cast.Spell.Card == spell),
                $"{(desktop ? "Desktop" : "Engine")} bot, {name}, {permanent ?? "no qualifying permanent"}, {library} cards before the turn");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotReadsThePowerOfAnOpposingCreatureToGainLife(bool desktop)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Plains", 12).ToArray());
        using var game = Table(desktop, deck with { Life = 4 }, deck);
        var you = game.Alice;
        var foe = game.Bob;
        game.Place(you, "Grizzly Bears");
        var foeCreature = game.Place(foe, "Ancient Brontodon");
        for (var i = 0; i < 6; i++) game.Place(you, "Plains");
        var grace = game.Place(you, "Soul's Grace", ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();

        await game.RunTurnAsync(you, 2).WaitAsync(HangGuard.Bound);

        Assert.Equal(foeCreature, Assert.Single(Assert.IsType<Spell>(Assert.Single(casts, cast => cast.Spell.Card == grace).Spell).ChosenTargets));
        Assert.Equal(13, you.LifeTotal);
    }

    [Theory]
    [InlineData(5, 1)]
    [InlineData(6, 2)]
    public async Task ASecondDrawInTheTurnLeavesACardForTheNextDrawStep(int library, int casts)
    {
        foreach (var desktop in new[] { false, true })
        {
            var deck = new TestSeat(Deck: Enumerable.Repeat("Island", library).ToArray());
            using var game = Table(desktop, deck, deck);
            var you = game.Alice;
            game.Place(you, "Grizzly Bears");
            for (var i = 0; i < 10; i++) game.Place(you, "Island");
            for (var i = 0; i < 2; i++) game.Place(you, "Rush of Knowledge", ZoneType.Hand);
            var cast = game.Record<SpellCastEvent>();

            await game.RunTurnAsync(you, 2).WaitAsync(HangGuard.Bound);

            Assert.True(casts == cast.Count, $"{(desktop ? "Desktop" : "Engine")} bot cast {cast.Count} from {library} cards");
            Assert.True(you.Zones.Library.Count >= 1);
        }
    }

    [Theory]
    [InlineData("Soul's Grace", "Plains", null, 0)]
    [InlineData("Soul's Grace", "Plains", "Ornithopter", 0)]
    [InlineData("Soul's Grace", "Plains", "Grizzly Bears", 2)]
    [InlineData("Pledge of Unity", "Savannah", null, 0)]
    [InlineData("Pledge of Unity", "Savannah", "Grizzly Bears", 1)]
    public async Task TheBotHoldsALifeSpellThatWouldGiveNothing(string name, string land, string? creature, int gain)
    {
        foreach (var desktop in new[] { false, true })
        {
            var deck = new TestSeat(Deck: Enumerable.Repeat(land, 12).ToArray());
            using var game = Table(desktop, deck with { Life = 4 }, deck);
            var you = game.Alice;
            if (creature is not null) game.Place(you, creature);
            for (var i = 0; i < 4; i++) game.Place(you, land);
            var spell = game.Place(you, name, ZoneType.Hand);

            await game.RunTurnAsync(you, 2).WaitAsync(HangGuard.Bound);
            await game.RunTurnAsync(game.Bob, 3).WaitAsync(HangGuard.Bound);

            Assert.Equal(gain == 0 ? ZoneType.Hand : ZoneType.Graveyard, spell.Zone);
            Assert.Equal(4 + gain, you.LifeTotal);
        }
    }

    [Theory]
    [InlineData(2, 3)]
    [InlineData(4, 4)]
    public async Task TheBotReadsAWardedCreatureOnlyWhenItCanPay(int lands, int gain)
    {
        foreach (var desktop in new[] { false, true })
        {
            var deck = new TestSeat(Deck: Enumerable.Repeat("Plains", 12).ToArray());
            using var game = Table(desktop, deck with { Life = 4 }, deck);
            var you = game.Alice;
            game.Place(you, "Hill Giant");
            game.Place(game.Bob, "Archive Dragon");
            for (var i = 0; i < lands; i++) game.Place(you, "Plains");
            game.Place(you, "Soul's Grace", ZoneType.Hand);

            await game.RunTurnAsync(you, 2).WaitAsync(HangGuard.Bound);

            Assert.Equal(4 + gain, you.LifeTotal); // CR 702.21a: the Dragon's ward asks for two more mana.
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotTargetsItselfWithCongregate(bool desktop)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Plains", 12).ToArray());
        using var game = Table(desktop, deck with { Life = 3 }, deck);
        var you = game.Alice;
        foreach (var player in game.Players) game.Place(player, "Grizzly Bears");
        for (var i = 0; i < 4; i++) game.Place(you, "Plains");
        var card = game.Place(you, "Congregate", ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();

        await game.RunTurnAsync(you, 2).WaitAsync(HangGuard.Bound);

        Assert.Equal(you, Assert.Single(Assert.IsType<Spell>(Assert.Single(casts, cast => cast.Spell.Card == card).Spell).ChosenTargets));
        Assert.Equal(11, you.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AShepherdShouldNotTapToKillItselfAndLeaveEveryOpponentAlive(bool desktop)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Swamp", 8).ToArray());
        using var game = Table(desktop, deck with { Life = 2 }, deck);
        var you = game.Alice;
        var shepherd = (Permanent)game.Place(you, "Shepherd of Rot");
        game.Place(you, "Walking Corpse");
        game.Place(game.Bob, "Walking Corpse");
        var activations = game.Record<AbilityActivatedEvent>();
        await game.RunTurnAsync(you, 2).WaitAsync(HangGuard.Bound);
        Assert.Empty(activations);
        Assert.Equal(2, you.LifeTotal);
        Assert.True(shepherd.IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(false, "Chastise")]
    [InlineData(true, "Chastise")]
    [InlineData(false, "Exile")]
    [InlineData(true, "Exile")]
    public async Task TheBotRemovesTheMostDangerousLegalAttacker(bool desktop, string name)
    {
        using var game = CountedAmountReleaseSpellTests.NewGame(4);
        var you = game.Alice;
        var foe = game.Players[^1];
        var small = (Permanent)game.Place(foe, "Hill Giant");
        var large = (Permanent)game.Place(foe, "Colossal Dreadmaw");
        game.Place(foe, "Ancient Brontodon");
        var spell = game.Place(you, name, ZoneType.Hand);
        for (var i = 0; i < 4; i++) game.Place(you, "Plains");
        you.SetLifeTotal(7);
        game.SetTurn(foe, StepStateType.DeclareBlockers);
        LiveAttack.Declare(foe, you, small, large);
        LiveAttack.NoBlocks(foe);
        var casts = game.Record<SpellCastEvent>();
        game.SetAgent(you, Agent(you, desktop, 41));

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Equal(large, Assert.Single(Assert.IsType<Spell>(Assert.Single(casts, cast => cast.Spell.Card == spell).Spell).ChosenTargets));
        Assert.Equal(ZoneType.Battlefield, small.Zone);
        Assert.Equal(name == "Exile" ? ZoneType.Exile : ZoneType.Graveyard, large.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotUsesAccelerationToWinBlockedCombat(bool desktop)
    {
        using var game = CountedAmountReleaseSpellTests.NewGame(4);
        var you = game.Alice;
        var foe = game.Players[^1];
        var attacker = (Permanent)game.Place(you, "Grizzly Bears");
        var blocker = (Permanent)game.Place(foe, "Hill Giant");
        var spell = game.Place(you, "Accelerated Mutation", ZoneType.Hand);
        for (var i = 0; i < 5; i++) game.Place(you, "Forest");
        game.SetTurn(you, StepStateType.DeclareBlockers);
        LiveAttack.Declare(you, foe, attacker);
        LiveAttack.Block(blocker, attacker);
        var casts = game.Record<SpellCastEvent>();
        game.SetAgent(you, Agent(you, desktop, 41));

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Equal(attacker, Assert.Single(Assert.IsType<Spell>(Assert.Single(casts, cast => cast.Spell.Card == spell).Spell).ChosenTargets));
        Assert.Equal((4, 4), (attacker.GetEffectivePower(), attacker.GetEffectiveToughness()));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task TheBotSacrificesGristlebackWhenItWouldDieAnyway(bool desktop, bool doomed)
    {
        using var game = CountedAmountReleaseSpellTests.NewGame(4);
        var you = game.Alice;
        var foe = game.Players[^1];
        var boar = (Permanent)game.Place(you, "Gristleback");
        game.SetTurn(foe, StepStateType.PostCombatMain);
        if (doomed) await ScenarioKit.Cast(game, foe, "Shock", "R", boar);
        game.SetAgent(you, Agent(you, desktop, 41));

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Equal(doomed ? 22 : 20, you.LifeTotal);
        Assert.Equal(doomed ? ZoneType.Graveyard : ZoneType.Battlefield, boar.Zone);
    }

    private static TestGame Table(bool desktop, TestSeat yours, TestSeat theirs)
    {
        var game = new TestGame(yours, theirs, theirs, seed: 41, dave: theirs, playersGame: true);
        foreach (var (player, seat) in game.Players.Select((player, seat) => (player, seat)))
            game.SetAgent(player, Agent(player, desktop == (seat % 2 == 0), 41 + seat));
        return game;
    }

    private static IPlayerAgent Agent(Majik.Core.Players.Player player, bool desktop, int seed) => desktop
        ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed, Strategy: "heuristic"))
        : new HeuristicBotAgent();
}
