using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>Both bots keep a shield against a source of their choice until that source is about to damage them, and then
/// name it (CR 609.7a, 615.8).</summary>
public sealed class ChosenSourceShieldBotTests
{
    private static readonly string[] Cards =
    [
        "Circle of Protection: Red", "Story Circle", "Righteous Aura", "Cho-Arrim Alchemist",
        "Deflecting Palm", "Reverse Damage", "Invulnerability",
    ];

    public static TheoryData<string, bool> Seats()
    {
        var data = new TheoryData<string, bool>();
        foreach (var card in Cards) { data.Add(card, false); data.Add(card, true); }
        return data;
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public async Task NothingIsSpentWhileNoDamageIsComing(string name, bool client)
    {
        using var game = Table(name, life: 20, out _);
        game.SetTurn(game.Alice, turn: 8);
        Assert.Equal(PriorityAction.Pass, await Bot(game, client).ChoosePriorityActionAsync(game.Context(game.Alice)));
        game.SetTurn(game.Bob, StepStateType.End, turn: 8);
        Assert.Equal(PriorityAction.Pass, await Bot(game, client).ChoosePriorityActionAsync(game.Context(game.Alice)));
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public async Task LethalBurnIsStoppedByOneShield(string name, bool client)
    {
        using var game = Table(name, life: 3, out _);
        game.SetTurn(game.Bob, turn: 8);
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Bob, "R");
        Assert.True(await game.CastAsync(game.Bob, bolt, game.Alice));

        Assert.Equal(1, await ActUntilPass(game, client));
        await game.ResolveAsync();

        Assert.Equal(bolt, Assert.Single(ShieldedOrHit(game)));
        Assert.True(game.Alice.LifeTotal > 0);
    }

    // One shield for each source: the second Circle answers a second Bolt and never the first one again.
    [Theory]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public async Task TwoCirclesNameEachSourceOnce(int bolts, bool client)
    {
        using var game = Table("Circle of Protection: Red", life: 20, out _);
        game.Place(game.Alice, "Circle of Protection: Red");
        game.SetTurn(game.Bob, turn: 8);
        for (var i = 0; i < bolts; i++)
        {
            game.AddMana(game.Bob, "R");
            Assert.True(await game.CastAsync(game.Bob, game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand), game.Alice));
        }

        Assert.Equal(bolts, await ActUntilPass(game, client));
        await game.ResolveAsync();
        Assert.Equal(20, game.Alice.LifeTotal);
    }

    // The first creature on the battlefield attacks for less; the greatest unblocked attacker is named.
    [Theory]
    [MemberData(nameof(Seats))]
    public async Task TheGreatestUnblockedAttackerIsNamed(string name, bool client)
    {
        using var game = Table(name, life: 20, out var giant);
        var fanatic = game.Bob.Zones.Battlefield.GetCards().OfType<Permanent>().Single(card => card.Name == "Mogg Fanatic");
        game.SetTurn(game.Bob, StepStateType.DeclareBlockers, turn: 8);
        var combat = game.Game.BeginCombat(game.Bob);
        combat.DeclareAttackers([new AttackerDeclaration(fanatic, game.Alice), new AttackerDeclaration(giant, game.Alice)]);
        combat.DeclareBlockers([]);

        Assert.Equal(1, await ActUntilPass(game, client));
        await game.ResolveAsync();

        Assert.Equal(giant, Assert.Single(ShieldedOrHit(game)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACircleOfAnotherColorStaysUnused(bool client)
    {
        using var game = Table("Circle of Protection: Blue", life: 3, out _);
        game.SetTurn(game.Bob, turn: 8);
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Bob, "R");
        Assert.True(await game.CastAsync(game.Bob, bolt, game.Alice));
        Assert.Equal(0, await ActUntilPass(game, client));
    }

    // Four seats that hold only shields and red threats: the game ends and no shield is paid for outside a threat.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASeededFourSeatGameUsesShieldsOnlyAgainstDamage(bool client)
    {
        var order = new Random(1);
        string[] cards = ["Circle of Protection: Red", "Pentagram of the Ages", "Deflecting Palm", "Lightning Bolt", "Hill Giant", "Craw Wurm"];
        TestSeat Seat()
        {
            var deck = Enumerable.Repeat("Plains", 12).Concat(Enumerable.Repeat("Mountain", 14))
                .Concat(cards.SelectMany(card => Enumerable.Repeat(card, 4))).ToArray();
            order.Shuffle(deck);
            return new TestSeat(Deck: deck);
        }

        using var game = new TestGame(Seat(), Seat(), Seat(), seed: 1, dave: Seat());
        foreach (var player in game.Players)
            game.SetAgent(player, client ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: 1)) : new HeuristicBotAgent());
        var idle = new List<string>();
        var used = 0;
        game.Services.EventBus.Subscribe<AbilityActivatedEvent>(e =>
        {
            if (e.Ability.Source is not ICard { Name: "Circle of Protection: Red" or "Pentagram of the Ages" } card) return;
            used++;
            if (game.Services.Stack.Count < 2 && game.Context().CurrentPhase != StepStateType.DeclareBlockers)
                idle.Add($"{card.Name} in {game.Context().CurrentPhase}");
        });

        await game.PlayFromStartAsync(turns: 60).WaitAsync(HangGuard.Bound);

        Assert.Empty(idle);
        Assert.True(used > 0);
    }

    private static TestGame Table(string name, int life, out Permanent giant)
    {
        var game = new TestGame(alice: new(Life: life));
        var you = game.Alice;
        var spell = name is "Deflecting Palm" or "Reverse Damage" or "Invulnerability";
        var source = game.Place(you, name, spell ? ZoneType.Hand : ZoneType.Battlefield);
        if (source is Permanent permanent) permanent.ClearSummoningSickness();
        if (name == "Story Circle") Majik.Core.CardData.ColorChoice.Of(source)!.Choose(ManaColor.Red);
        if (name == "Cho-Arrim Alchemist") game.Place(you, "Colossal Dreadmaw", ZoneType.Hand);
        for (var i = 0; i < 4; i++) game.Place(you, "Plains");
        game.Place(you, "Mountain");
        game.Place(game.Bob, "Mogg Fanatic"); // First on the battlefield, never the greatest threat.
        giant = (Permanent)game.Place(game.Bob, "Hill Giant");
        giant.ClearSummoningSickness();
        return game;
    }

    private static IPlayerAgent Bot(TestGame game, bool client) => client
        ? new BotPlayerAgent(game.Alice, new BotConfig("Burn", RandomSeed: 1, PrioritySearchEnabled: false))
        : new HeuristicBotAgent();

    private static async Task<int> ActUntilPass(TestGame game, bool client)
    {
        var bot = Bot(game, client);
        var acted = 0;
        while (await bot.ChoosePriorityActionAsync(game.Context(game.Alice)) is var action && action != PriorityAction.Pass)
        {
            Assert.True(acted < 5, "the bot does not stop");
            Assert.True(await game.ActAsync(game.Alice, action));
            acted++;
        }
        game.SetAgent(game.Alice, bot);
        return acted;
    }

    // The source the shield names: still waiting, or used up on the damage it stopped.
    private static IEnumerable<Card> ShieldedOrHit(TestGame game)
    {
        var waiting = game.Services.Replacements.Registered<Majik.Core.Effects.DamageIntent>()
            .OfType<Majik.Core.Effects.PreventNextDamageFromChosenSourceShield>().Select(shield => shield.Chosen!.Card).ToArray();
        return waiting.Length > 0 ? waiting : game.Bob.Zones.Graveyard.GetCards().OfType<Card>().Where(card => card.Name == "Lightning Bolt");
    }
}
