using System.Text.Json;
using System.Threading.Channels;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class WatchedDamageReviewGames
{
    // CR 109.2c. A creature card is a creature source in any zone; an Adventure instant on the stack isn't one.
    [Fact]
    public async Task ACreatureCardOutsideTheBattlefieldIsNoNoncreatureSource()
    {
        using var game = Table.New();
        game.Place(game.Alice, "Tamanoa");
        var discarded = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        DamageFunnel.Deal(game.Bob, 2, discarded);
        await game.ResolveAsync();
        Assert.Equal(20, game.Alice.LifeTotal);

        var giant = game.Place(game.Alice, "Bonecrusher Giant", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "1R");
        game.Script(game.Alice).QueueTargets([game.Bob]);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(giant, [],
            AlternativeCost: new AdventureAlternativeCost(giant.AdventureSpec!))));
        await game.ResolveAsync();
        Assert.Equal(16, game.Bob.LifeTotal);
        Assert.Equal(22, game.Alice.LifeTotal);
    }

    // CR 603.2c. One source hitting two opponents at once is two pairs, each with its own amount.
    [Fact]
    public async Task OneSourceHittingTwoOpponentsDrawsForEach()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        game.Place(game.Alice, "Niv-Mizzet, Visionary");
        var dealer = game.Place(game.Alice, new Creature("Dealer", "", 1, 1));
        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(game.Bob, 1, dealer);
            DamageFunnel.Deal(game.Carol, 3, dealer);
        }
        Assert.Equal(new int?[] { 1, 3 }, game.Services.Triggers.WaitingOrDelayed
            .OfType<TriggeredAbility>().Select(trigger => trigger.TriggeringAmount));
        await game.ResolveAsync();
        Assert.Equal(4, game.Alice.Zones.Hand.CardsView.Count);
    }

    // CR 120.8, 615.1. Prevented damage is not dealt, so nothing watches it; the rest of the same spell counts.
    [Fact]
    public async Task PreventedDamageFiresNothing()
    {
        using var game = Table.New();
        game.Place(game.Bob, "Death Pits of Rath");
        var shielded = game.Place(game.Bob, new Creature("Shielded", "", 1, 7));
        var open = game.Place(game.Bob, new Creature("Open", "", 1, 7));
        var dealer = game.Place(game.Alice, new Creature("Dealer", "", 1, 1));
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>((hit, _) => hit.Target == shielded, (_, _) => null));
        DamageFunnel.Deal(shielded, 2, dealer);
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);
        game.SetTurn(game.Alice);
        await ScenarioKit.Cast(game, game.Alice, "Pyroclasm", "1R");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, shielded.Zone);
        Assert.Equal(ZoneType.Graveyard, open.Zone);
    }

    // CR 608.2h. A dealer can be gone when its damage is matched, so a filter its last information can't answer is refused.
    [Theory]
    [InlineData("a creature you control", true)]
    [InlineData("a creature you control with flying", false)]
    [InlineData("a creature you control with power 4 or greater", false)]
    [InlineData("an attacking creature", false)]
    public void ADealerWhoseLastInformationCannotAnswerStaysUnread(string dealer, bool read)
    {
        var frame = TriggerProductGame.TryFrame($"Whenever {dealer} deals combat damage", "you gain 1 life");
        Assert.Equal(read, frame?.When is TriggerDef.WatchedDamage);
    }

    // CR 114.5. The event names the emblem that dealt the damage and its controller.
    [Fact]
    public void AnEmblemsDamageCarriesItsLabel()
    {
        using var game = new TestGame();
        var emblem = new Emblem(game.Alice, "Chandra emblem", []);
        game.Alice.AddEmblem(emblem);
        var hits = game.Record<DamageDealtEvent>();
        DamageFunnel.Deal(game.Bob, 5, emblem);
        var hit = Assert.Single(hits);
        Assert.Same(game.Alice, hit.SourcePlayer);
        var payload = EventPayloadBuilder.Build(hit);
        Assert.Equal("Chandra emblem", payload.GetProperty("sourceName").GetString());
        Assert.Equal(emblem.Id, payload.GetProperty("sourceInstanceId").GetGuid());
    }

    public static TheoryData<bool, int> Bots() => new() { { false, 2 }, { false, 4 }, { true, 2 }, { true, 4 } };

    // Where any damage destroys a creature, a small one trades with a big one and no toughness makes a block safe.
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task BothBotsBlockForTheTradeWhereAnyDamageDestroys(bool client, int seats)
    {
        Assert.Empty(await Blocks(client, seats, "Death Pits of Rath", (1, 1), (6, 6)));
        Assert.Empty(await Blocks(client, seats, "Death Pits of Rath", (4, 4), (0, 5)));
        Assert.Single(await Blocks(client, seats, "Death Pits of Rath", (4, 4), (1, 1)));
        Assert.Single(await Blocks(client, seats, "Death Pits of Rath", (1, 1), (6, 6), life: 1));
        Assert.Single(await Blocks(client, seats, "No Mercy", (4, 4), (1, 1), life: 2));
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task BothBotsAttackForTheTradeWhereAnyDamageDestroys(bool client, int seats)
    {
        Assert.Single(await Attacks(client, seats, "Death Pits of Rath", (1, 1), (6, 6)));
        Assert.Empty(await Attacks(client, seats, "Death Pits of Rath", (4, 4), (1, 1)));
    }

    // Guilty Conscience deals the creature its own damage back.
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task BothBotsKeepHomeACreatureThatWouldKillItself(bool client, int seats)
    {
        Assert.Empty(await Attacks(client, seats, "Guilty Conscience", (4, 4), null));
        Assert.Single(await Attacks(client, seats, "Guilty Conscience", (2, 4), null));
    }

    // CR 603.3. The saved game holds the waiting trigger with its amount and replays to the same life totals.
    [Fact]
    public async Task ASavedGameReplaysFromTheWaitingTrigger()
    {
        var table = Position();
        using var facade = table.Facade;
        var bolt = table.In(table.Alice, ZoneType.Hand, "Lightning Bolt");
        table.PreferTargets.Add(table.In(table.Bob, ZoneType.Battlefield, "Hill Giant").InstanceId);
        GameSnapshot? waiting = null;
        var cast = false;
        await table.RunAsync(prompt =>
        {
            if (waiting is null && facade.LiveStack.GetAll().OfType<TriggeredAbility>().Any())
                waiting = facade.SaveSnapshot();
            if (cast || prompt.LegalActions?.CastableCardIds.Contains(bolt.InstanceId) != true) return null;
            cast = true;
            return LiveTable.Cast(bolt);
        }).WaitAsync(HangGuard.Bound);
        Assert.Empty(table.Problems);
        Assert.Equal(17, table.Bob.LifeTotal);
        Assert.NotNull(waiting);

        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(
            JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(waiting))!,
            () => Position().Facade, g => g.SubscribePrompts(p => prompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        Assert.Equal(3, Assert.Single(replay.LiveStack.GetAll().OfType<TriggeredAbility>()).TriggeringAmount);
        Assert.Equal(20, replay.Bob.LifeTotal);
        for (var pass = 0; pass < replay.Seats.Count; pass++)
        {
            var priority = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            await replay.SubmitAsync(new PassPriorityCommand { PlayerId = priority.PlayerId }).WaitAsync(HangGuard.Bound);
        }
        await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        Assert.Equal(17, replay.Bob.LifeTotal);

        static LiveTable Position()
        {
            var table = LiveTable.Create(new Seat(Hand: ["Lightning Bolt"], Battlefield: ["Mountain"]),
                new Seat(Battlefield: ["Hill Giant"]), new Seat(Battlefield: ["Repercussion"]), new Seat());
            table.KeepOpeningHands = true;
            return table;
        }
    }

    private static async Task<List<CreatureBlocksEvent>> Blocks(bool client, int seats, string watcher,
        (int Power, int Toughness) attacker, (int Power, int Toughness) blocker, int life = 20)
    {
        using var game = Arrange(seats, watcher, attacker, blocker);
        if (life < 20) game.Bob.LoseLife(20 - life);
        game.Script(game.Alice).QueueAttackers(able => new CombatPlan([.. able.Select(a => new AttackerDeclaration(a, game.Bob))]));
        game.SetAgent(game.Bob, Bot(game.Bob, client));
        var blocks = game.Record<CreatureBlocksEvent>();
        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2).WaitAsync(HangGuard.Bound);
        Assert.False(game.Bob.HasLost);
        return blocks;
    }

    // Every opponent has the same blocker, so no seat is open to the attack.
    private static async Task<List<CreatureAttacksEvent>> Attacks(bool client, int seats, string watcher,
        (int Power, int Toughness) attacker, (int Power, int Toughness)? blocker)
    {
        using var game = Arrange(seats, watcher, attacker, blocker);
        game.SetAgent(game.Alice, Bot(game.Alice, client));
        var attacks = game.Record<CreatureAttacksEvent>();
        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2).WaitAsync(HangGuard.Bound);
        return attacks;
    }

    private static TestGame Arrange(int seats, string watcher, (int Power, int Toughness) attacker, (int Power, int Toughness)? blocker)
    {
        var library = new TestSeat(Deck: Enumerable.Repeat("Forest", 30).ToArray());
        var game = new TestGame(library, library, seats == 4 ? library : null, 5, dave: seats == 4 ? library : null, playersGame: true);
        var sent = Ready(game, game.Alice, attacker);
        if (blocker is { } size)
            foreach (var opponent in game.Players.Skip(1)) Ready(game, opponent, size);
        var card = (Permanent)game.Place(game.Bob, watcher, ZoneType.Hand);
        game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Battlefield, game.Bob,
            auraEntry: card is Enchantment { IsAura: true } ? AuraEntry.AttachedTo(sent) : null);
        return game;
    }

    private static Permanent Ready(TestGame game, Player player, (int Power, int Toughness) size)
    {
        var creature = game.Place(player, new Creature("Creature", $"{{{(size.Power + size.Toughness) / 2}}}", size.Power, size.Toughness));
        creature.ClearSummoningSickness();
        return creature;
    }

    private static IPlayerAgent Bot(Player player, bool client) => client
        ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: 11, PrioritySearchEnabled: false))
        : new HeuristicBotAgent();
}
