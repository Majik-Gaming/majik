using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Combat.Declarations;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers.Legacy;
using Majik.Core.Players.Agents;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("Plays both printed keywords together in combat and changes both characteristic-defining counts.")]
public sealed class ReleasedKeywordListsInAGameTests
{
    [InlineData("Lu Bu, Master-at-Arms", true, 2)]
    [InlineData("Lu Bu, Master-at-Arms", true, 4)]
    [InlineData("Shu General", false, 2)]
    [InlineData("Shu General", false, 4)]
    [InlineData("Zhang Fei, Fierce Warrior", false, 2)]
    [InlineData("Zhang Fei, Fierce Warrior", false, 4)]
    [Trait("ReleaseCohortFiltered", "check")]
    [ReleaseCardTheory]
    public async Task BothKeywordsApplyAndChangingHorsemanshipKeepsDeclaredBlocks(string name, bool haste, int seats)
    {
        Assert.True(EmbeddedCardRepository.Shared.GetByName(name)!.IsImplemented);
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        game.SetTurn(game.Alice, turn: 2);
        var rider = (Permanent)await game.EnterAsync(game.Alice, name);
        var mounted = (Permanent)game.Place(game.Bob, "Shu Cavalry");
        var flying = (Permanent)game.Place(game.Bob, "Ornithopter");
        var reach = (Permanent)game.Place(game.Bob, "Giant Spider");
        var ordinary = (Permanent)game.Place(game.Alice, "Grizzly Bears");

        // CR 302.6, 702.10b: only haste lets it attack the turn it came in.
        Assert.Equal(haste, BlockLegality.CanAttack(rider, out _));
        if (!haste) rider.ClearSummoningSickness();
        await WatchedAttackCohortInAGameTests.Declare(game, game.Alice, (rider, game.Bob), (ordinary, game.Bob));
        Assert.Equal(haste, rider.IsTapped);
        Assert.True(ordinary.IsTapped);

        // CR 702.31b: the restriction belongs to the attacker, independently of flying and reach.
        var blocks = new BlockRequest(game.Bob, [rider, ordinary], [mounted, flying, reach]);
        Assert.NotNull(blocks.Check(new([new(flying, rider)])));
        Assert.NotNull(blocks.Check(new([new(reach, rider)])));
        Assert.Null(blocks.Check(new([new(mounted, ordinary)])));
        var chosen = new BlockPlan([new(mounted, rider)]);
        Assert.Null(blocks.Check(chosen));
        using var scope = game.Game.EnterScope();
        BlockDeclaring.Commit([new BlockProposal(blocks) { Declared = chosen, Checked = true }], game.Game.Combat!,
            game.Services.EventBus);
        game.Services.Effects.Register(AbilityEffects.RemoveUntilEndOfTurn(mounted, "Horsemanship"));
        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(flying, "Horsemanship"));
        Assert.Same(mounted, Assert.Single(game.Game.Combat!.BlockersOf(rider)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AbominationCountsItselfAndChangelingsAndAttacksWithVigilanceAndMenace(int seats)
    {
        const string name = "Abomination of Llanowar";
        Assert.True(EmbeddedCardRepository.Shared.GetByName(name)!.IsImplemented);
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        var you = game.Alice;
        var elf = (Permanent)game.Place(you, "Llanowar Elves");
        game.Place(game.Bob, "Llanowar Elves");
        game.Place(you, "Woodland Changeling", ZoneType.Graveyard);
        var changeling = (Permanent)game.Place(you, "Changeling Outcast");
        var first = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Bob, "Centaur Courser");
        var card = (Permanent)game.Place(you, name, ZoneType.Hand);
        using var scope = game.Game.EnterScope();

        // CR 604.3: in hand it counts the other Elves, and in play it counts itself too.
        AssertSize(card, 3, 3);
        game.SetTurn(you, turn: 2);
        game.AddMana(you, "1BG");
        Assert.True(await game.CastAsync(you, card));
        await game.ResolveAsync();
        AssertSize(card, 4, 4);
        var token = Assert.Single(TokenFactory.CreateCopies(elf, you, 1, game.Services.Zones));
        AssertSize(card, 5, 5);
        game.Leave(token, ZoneType.Graveyard);
        AssertSize(card, 4, 4);
        game.CheckStateBasedActions();
        changeling.ChangeController(game.Bob);
        AssertSize(card, 3, 3);

        card.ClearSummoningSickness();
        await WatchedAttackCohortInAGameTests.Declare(game, you, (card, game.Bob));
        Assert.False(card.IsTapped);
        var blocks = new BlockRequest(game.Bob, [card], [first, second]);
        Assert.NotNull(blocks.Check(new([new(first, card)])));
        Assert.Null(blocks.Check(new([new(first, card), new(second, card)])));

        game.Leave(card, ZoneType.Graveyard);
        AssertSize(card, 3, 3);
        game.Leave(elf, ZoneType.Exile);
        AssertSize(card, 2, 2);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TraprootKamiCountsForestsAcrossSeatsAndDiesWhenTheLastLeavesInCombat(int seats)
    {
        const string name = "Traproot Kami";
        Assert.True(EmbeddedCardRepository.Shared.GetByName(name)!.IsImplemented);
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        var forest = game.Place(game.Players.Last(), "Forest");
        var dual = game.Place(game.Bob, "Temple Garden");
        game.Place(game.Alice, "Island");
        var yavimaya = game.Place(game.Bob, "Yavimaya, Cradle of Growth");
        var windDrake = (Permanent)game.Place(game.Bob, "Wind Drake");
        windDrake.ClearSummoningSickness();
        var kami = (Permanent)await game.EnterAsync(game.Alice, name);
        using var scope = game.Game.EnterScope();
        AssertSize(kami, 0, 4);
        game.Leave(yavimaya, ZoneType.Exile);
        AssertSize(kami, 0, 2);
        Assert.True(kami.HasEffectiveKeyword("Defender"));

        await WatchedAttackCohortInAGameTests.Declare(game, game.Bob, (windDrake, game.Alice));
        var blocks = new BlockRequest(game.Alice, [windDrake], [kami]);
        var chosen = new BlockPlan([new(kami, windDrake)]);
        Assert.Null(blocks.Check(chosen));
        BlockDeclaring.Commit([new BlockProposal(blocks) { Declared = chosen, Checked = true }], game.Game.Combat!,
            game.Services.EventBus);
        Assert.Same(kami, Assert.Single(game.Game.Combat!.BlockersOf(windDrake)));
        game.Leave(dual, ZoneType.Exile);
        AssertSize(kami, 0, 1);
        game.Leave(forest, ZoneType.Exile);
        AssertSize(kami, 0, 0);
        Assert.Equal(0, LegacyBoard.Capture(game.Game).Compute()[kami.Ref].Toughness);
        Assert.True(game.CheckStateBasedActions()); // CR 704.5f.
        Assert.Equal(ZoneType.Graveyard, kami.Zone);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 2)]
    [InlineData(true, 4)]
    public async Task BothBotsReconsiderABlockAfterLosingAForest(bool client, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        game.Place(game.Alice, "Forest");
        game.Place(game.Bob, "Forest");
        var third = game.Place(game.Players.Last(), "Forest");
        var kami = (Permanent)await game.EnterAsync(game.Alice, "Traproot Kami");
        var drake = (Permanent)game.Place(game.Bob, "Wind Drake");
        drake.ClearSummoningSickness();
        await WatchedAttackCohortInAGameTests.Declare(game, game.Bob, (drake, game.Alice));
        using var scope = game.Game.EnterScope();
        IPlayerAgent bot = client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 1238, PrioritySearchEnabled: false))
            : new HeuristicBotAgent();

        Assert.Same(kami, Assert.Single((await bot.DeclareBlockersAsync(game.Context(game.Alice), [drake], [kami])).Blockers).Blocker);
        game.Leave(third, ZoneType.Exile);
        AssertSize(kami, 0, 2);
        Assert.Empty((await bot.DeclareBlockersAsync(game.Context(game.Alice), [drake], [kami])).Blockers);
    }

    [Fact]
    public async Task BothBotsCastTheReleasedCreaturesInASeededFourSeatGame()
    {
        const int seed = 1237;
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 7).ToArray(), Life: 12);
        using var game = new TestGame(seat, seat, seat, dave: seat, seed: seed, playersGame: true);
        for (var i = 0; i < game.Players.Count; ++i)
        {
            var player = game.Players[i];
            game.SetAgent(player, i % 2 == 0
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + i, PrioritySearchEnabled: false))
                : new HeuristicBotAgent());
            game.Place(player, "Llanowar Elves");
        }

        var spells = new[]
        {
            game.Place(game.Alice, "Abomination of Llanowar", ZoneType.Hand),
            game.Place(game.Bob, "Lu Bu, Master-at-Arms", ZoneType.Hand),
            game.Place(game.Carol, "Traproot Kami", ZoneType.Hand),
            game.Place(game.Players[3], "Shu General", ZoneType.Hand),
            game.Place(game.Players[3], "Zhang Fei, Fierce Warrior", ZoneType.Hand),
        };
        foreach (var land in new[] { "Forest", "Swamp", "Forest" }) game.Place(game.Alice, land);
        foreach (var land in new[] { "Mountain", "Mountain", "Mountain", "Mountain", "Mountain", "Mountain" })
            game.Place(game.Bob, land);
        game.Place(game.Carol, "Forest");
        for (var i = 0; i < 6; ++i) game.Place(game.Players[3], "Plains");
        var casts = game.Record<SpellCastEvent>();
        using var faults = EngineDiagnostics.Collect();

        var result = await game.PlayOnAsync(game.Alice, turn: 3, lastTurn: 25).WaitAsync(HangGuard.Bound);

        Assert.Equal(4, result.Standing.Rows.Count);
        Assert.Empty(faults.Faults);
        Assert.All(spells, card => Assert.Contains(casts, cast => cast.Spell.Card == card));
    }

    private static void AssertSize(Permanent card, int power, int toughness) =>
        Assert.Equal((power, toughness), (card.GetEffectivePower(), card.GetEffectiveToughness()));
}
