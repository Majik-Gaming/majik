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
    public async Task AnEvokeIsPaid_OnlyForATargetItsEntryCanUse(bool clientBot, int seats)
    {
        Task<string> With(string name, string land, string? theirs) => Way(clientBot, seats, name, [land, "Wastes"],
            arrange: game => { if (theirs is not null) game.Place(game.Bob, theirs); });

        // A black creature is no target of Shriekmaw, and a creature none of Ingot Chewer or Wispmare.
        Assert.Equal("none", await With("Shriekmaw", "Swamp", "Walking Corpse"));
        Assert.Equal("none", await With("Ingot Chewer", "Mountain", "Grizzly Bears"));
        Assert.Equal("none", await With("Wispmare", "Plains", "Grizzly Bears"));
        Assert.Equal("Evoke", await With("Ingot Chewer", "Mountain", "Ornithopter"));
        Assert.Equal("Evoke", await With("Wispmare", "Plains", "Glorious Anthem"));
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task AnEvokeThatExilesFromAGraveyard_WaitsForACardThere(bool clientBot, int seats)
    {
        Assert.Equal("none", await Way(clientBot, seats, "Offalsnout", ["Swamp"]));
        Assert.Equal("Evoke", await Way(clientBot, seats, "Offalsnout", ["Swamp"],
            arrange: game => game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard)));
    }

    // CR 601.2c: "any number" may be none, so the price is paid only when there is one of the others' to take.
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task AnEvokeWithACardFromHand_IsNotPaidToAimAtItsOwn(bool clientBot, int seats)
    {
        Task<string> With(bool theirs) => Way(clientBot, seats, "Fury", [], arrange: game =>
        {
            game.Place(game.Alice, "Raging Goblin", ZoneType.Hand);
            game.Place(game.Alice, "Grizzly Bears");
            if (theirs) game.Place(game.Bob, "Grizzly Bears");
        });

        Assert.Equal("none", await With(theirs: false));
        Assert.Equal("Evoke", await With(theirs: true));
    }

    // Its target is a player, so an empty board is no reason to hold it.
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task AnEvokeAimedAtAPlayer_IsPaidOnAnEmptyBoard(bool clientBot, int seats) =>
        Assert.Equal("Evoke", await Way(clientBot, seats, "Grief", [], arrange: game =>
        {
            game.Place(game.Alice, "Walking Corpse", ZoneType.Hand);
            game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        }));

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

    // CR 119.4, 704.5a. "Pay 2 life" can be paid with 2 life, and loses the game.
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task APriceWithLife_IsNotPaidWithTheLastOfIt(bool clientBot, int seats)
    {
        foreach (var name in new[] { "Tenacious Underdog", "Timeline Culler" })
            foreach (var life in new[] { 2, 3 })
                Assert.Equal(life == 2 ? "none" : name == "Timeline Culler" ? "Warp" : "Blitz",
                    await Way(clientBot, seats, name, ["Swamp", "Swamp", "Wastes", "Wastes"],
                        arrange: game => game.Alice.LoseLife(game.Alice.LifeTotal - life), from: ZoneType.Graveyard));
    }

    // CR 601.2b. The bot names the card it exiles: the one its hand misses least, here a second copy.
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task AnEvokeWithACardFromHand_NamesTheCardTheHandMissesLeast(bool clientBot, int seats)
    {
        ICard? named = null;
        var way = await Way(clientBot, seats, "Grief", [], arrange: game =>
        {
            foreach (var other in new[] { "Hypnotic Specter", "Walking Corpse", "Walking Corpse" })
                game.Place(game.Alice, other, ZoneType.Hand);
            game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        }, chosen: cast => named = (cast.AlternativeCost as PrintedAlternativeCost)?.NamedCard);

        Assert.Equal("Evoke", way);
        Assert.Equal("Walking Corpse", named?.Name);
    }

    // The way the bot casts the one card in its hand: a keyword's name, "mana", or "none".
    private static async Task<string> Way(bool clientBot, int seats, string name, string[] lands,
        StepStateType step = StepStateType.PreCombatMain, Action<TestGame>? arrange = null,
        ZoneType from = ZoneType.Hand, Action<PriorityAction.CastSpell>? chosen = null)
    {
        var seat = new TestSeat(Deck: ["Island", "Island", "Island"]);
        var extra = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra);
        game.SetTurn(game.Alice, step);
        foreach (var land in lands) game.Place(game.Alice, land);
        arrange?.Invoke(game);
        var card = game.Place(game.Alice, name, from);
        IPlayerAgent bot = clientBot ? new BotPlayerAgent(game.Alice, new BotConfig("Default"))
            : new HeuristicBotAgent(AlternativeCostProbeRegistry.CreateDefault());
        game.SetAgent(game.Alice, bot);
        using var scope = game.Game.EnterScope();
        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        if (action is PriorityAction.CastSpell taken) chosen?.Invoke(taken);
        return action switch
        {
            PriorityAction.CastSpell cast when ReferenceEquals(cast.Card, card) =>
                cast.AlternativeCost is PrintedAlternativeCost { Spec.Keyword: { } keyword } ? keyword.ToString() : "mana",
            _ => "none",
        };
    }
}
