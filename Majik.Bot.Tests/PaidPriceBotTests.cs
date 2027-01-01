using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>Which price both bots pay for a creature with dash, blitz, evoke or warp.</summary>
public sealed class PaidPriceBotTests
{
    public static TheoryData<bool, int> Bots => new() { { false, 2 }, { false, 4 }, { true, 2 }, { true, 4 } };

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ACreatureItCannotPayFor_IsDashedInToAttack(bool clientBot, int seats) =>
        Assert.Equal("Dash", await Way(clientBot, seats, "Mardu Scout", ["Mountain", "Wastes"]));

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ACreatureItCanPayFor_Stays(bool clientBot, int seats) =>
        Assert.Equal("mana", await Way(clientBot, seats, "Mardu Scout", ["Mountain", "Mountain"]));

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ADashThatWins_IsTakenOverTheManaCost(bool clientBot, int seats) =>
        Assert.Equal("Dash", await Way(clientBot, seats, "Mardu Scout", ["Mountain", "Mountain"],
            arrange: game => { foreach (var opponent in game.Players.Skip(1)) opponent.LoseLife(17); }));

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ADashIntoBiggerBlockers_IsNotCast(bool clientBot, int seats) =>
        Assert.Equal("none", await Way(clientBot, seats, "Mardu Scout", ["Mountain", "Wastes"],
            arrange: game => { foreach (var opponent in game.Players.Skip(1)) game.Place(opponent, "Colossal Dreadmaw"); }));

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ADashAfterCombat_IsNotCast(bool clientBot, int seats) =>
        Assert.Equal("none", await Way(clientBot, seats, "Mardu Scout", ["Mountain", "Wastes"], StepStateType.PostCombatMain));

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ABlitzIsPaid_OnlyWhenTheCreatureCannotBePaidFor(bool clientBot, int seats)
    {
        Assert.Equal("Blitz", await Way(clientBot, seats, "Plasma Jockey", ["Mountain", "Wastes", "Wastes"]));
        Assert.Equal("mana", await Way(clientBot, seats, "Plasma Jockey", ["Mountain", "Wastes", "Wastes", "Wastes"]));
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task AnEvokeThatDraws_IsPaidWhileTheCreatureCannotBe(bool clientBot, int seats)
    {
        Assert.Equal("Evoke", await Way(clientBot, seats, "Mulldrifter", ["Island", "Wastes", "Wastes"]));
        Assert.Equal("mana", await Way(clientBot, seats, "Mulldrifter", ["Island", "Wastes", "Wastes", "Wastes", "Wastes"]));
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task AnEvokeWithNothingToHit_IsNotCast(bool clientBot, int seats)
    {
        Assert.Equal("none", await Way(clientBot, seats, "Shriekmaw", ["Swamp", "Wastes"]));
        Assert.Equal("Evoke", await Way(clientBot, seats, "Shriekmaw", ["Swamp", "Wastes"],
            arrange: game => game.Place(game.Bob, "Grizzly Bears")));
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task AWarpWithAnEntryEffect_IsPaidEarly(bool clientBot, int seats)
    {
        Assert.Equal("Warp", await Way(clientBot, seats, "Sinister Cryologist", ["Island"],
            arrange: game => game.Place(game.Bob, "Grizzly Bears")));
        Assert.Equal("mana", await Way(clientBot, seats, "Sinister Cryologist", ["Island", "Wastes", "Wastes"],
            arrange: game => game.Place(game.Bob, "Grizzly Bears")));
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task AWarpThatWouldDoNothing_IsNotCast(bool clientBot, int seats) =>
        Assert.Equal("none", await Way(clientBot, seats, "Bygone Colossus", ["Wastes", "Wastes", "Wastes"]));

    // The way the bot casts the one card in its hand: a keyword's name, "mana", or "none".
    private static async Task<string> Way(bool clientBot, int seats, string name, string[] lands,
        StepStateType step = StepStateType.PreCombatMain, Action<TestGame>? arrange = null)
    {
        var seat = new TestSeat(Deck: ["Island", "Island", "Island"]);
        var extra = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra);
        game.SetTurn(game.Alice, step);
        foreach (var land in lands) game.Place(game.Alice, land);
        arrange?.Invoke(game);
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        IPlayerAgent bot = clientBot ? new BotPlayerAgent(game.Alice, new BotConfig("Default"))
            : new HeuristicBotAgent(AlternativeCostProbeRegistry.CreateDefault());
        game.SetAgent(game.Alice, bot);
        using var scope = game.Game.EnterScope();
        return await bot.ChoosePriorityActionAsync(game.Context(game.Alice)) switch
        {
            PriorityAction.CastSpell cast when ReferenceEquals(cast.Card, card) =>
                cast.AlternativeCost is PrintedAlternativeCost { Spec.Keyword: { } keyword } ? keyword.ToString() : "mana",
            _ => "none",
        };
    }
}
