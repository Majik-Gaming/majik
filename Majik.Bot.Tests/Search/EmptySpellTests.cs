using FluentAssertions;
using Majik.Bot.Search;
using Majik.Bot.Tests.Helpers;
using Majik.Core.Api;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Xunit;
using Majik.Core.Zones;

namespace Majik.Bot.Tests.Search;

/// <summary>
/// #4318 / #3899 — the bot does not propose a spell whose effect is empty now
/// (<see cref="SpellDefinition.WouldChangeSomething"/>, asked through
/// <see cref="EmptySpellRule"/> by <see cref="LegalActionEnumerator"/> and the
/// cascade answer), while the engine's own offer, the one a person's client
/// receives, still lists the cast (CR 601.2, 608.2b). The inventory theory is
/// the guard over every spell the class was found in: each is empty on an
/// empty board and not empty once something is there for it to act on.
/// </summary>
public class EmptySpellTests
{
    private static GameContext Context(BotTestScenario s) => s.Game.Context(s.Self);

    private static ICard InHand(BotTestScenario s, string name) => s.Game.Place(s.Self, name, ZoneType.Hand);

    private static void AddBear(BotTestScenario s, Player p) => s.AddCreatureToBattlefield(p, "Bear", 2, 2);

    /// <summary>Card, whether it is a free cast (X = 0), what puts something in its way.</summary>
    public static IEnumerable<object[]> Inventory() => new[]
    {
        new object[] { "Pyroclasm", false, "creature" },
        new object[] { "Anger of the Gods", false, "creature" },
        new object[] { "Wrath of the Skies", false, "creature" },
        new object[] { "Shatterskull Smashing", false, "creature" },
        new object[] { "Living End", true, "graveyard" },
        // #6518: a group spell with no permanent in its group.
        new object[] { "Day of Judgment", false, "creature" },
        new object[] { "Final Judgment", false, "creature" },
        new object[] { "Gaze of Granite", false, "creature" },
        new object[] { "Ruinous Ultimatum", false, "creature" },
        new object[] { "Disrupt Decorum", false, "creature" },
    };

    [Theory]
    [MemberData(nameof(Inventory))]
    public void TheSpellIsEmptyOnAnEmptyBoard_AndNotOnceItHasSomethingToAct_On(string name, bool free, string filler)
    {
        var s = new BotTestScenario();
        for (var i = 0; i < 5; i++) s.AddLandToBattlefield(s.Self, "Mountain" + i);
        var card = InHand(s, name);
        var ctx = Context(s);

        EmptySpellRule.DoesNothing(ctx, s.Self, card, free: free).Should().BeTrue($"{name} has nothing to act on");

        if (filler == "graveyard")
            s.Game.Place(s.Self, new Majik.Core.Cards.Creature("Bear", "{1}", 2, 2), ZoneType.Graveyard);
        else
            AddBear(s, s.Opponent);
        EmptySpellRule.DoesNothing(ctx, s.Self, card, free: free).Should().BeFalse($"{name} has a creature to act on");
    }

    /// <summary>#6518: a sweeper with only the bot's own creature in its group, and the bot passes rather than cast it.</summary>
    [Theory]
    [InlineData("Day of Judgment")]
    [InlineData("Final Judgment")]
    public async Task TheBotDoesNotCastASweeperOntoOnlyItsOwnCreatures(string name)
    {
        var s = new BotTestScenario();
        for (var i = 0; i < 6; i++) s.AddLandToBattlefield(s.Self, "Plains" + i);
        AddBear(s, s.Self);
        var sweeper = InHand(s, name);
        var bot = new BotPlayerAgent(s.Self, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1));

        var chosen = await bot.ChoosePriorityActionAsync(Context(s));

        (chosen is PriorityAction.CastSpell cast && ReferenceEquals(cast.Card, sweeper)).Should().BeFalse();
    }

    /// <summary>#6518: the same for a sweeper that deals damage.</summary>
    [Theory]
    [InlineData("Pyroclasm")]
    [InlineData("Chain Reaction")]
    [InlineData("Storm's Wrath")]
    public async Task TheBotDoesNotCastADamageSweeperOntoOnlyItsOwnCreatures(string name)
    {
        var s = new BotTestScenario();
        for (var i = 0; i < 6; i++) s.AddLandToBattlefield(s.Self, "Mountain" + i);
        AddBear(s, s.Self);
        var sweeper = InHand(s, name);
        var bot = new BotPlayerAgent(s.Self, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1));

        var chosen = await bot.ChoosePriorityActionAsync(Context(s));

        (chosen is PriorityAction.CastSpell cast && ReferenceEquals(cast.Card, sweeper)).Should().BeFalse();
    }

    /// <summary>#6518: an empty board is something to a sweeper that also names each player.</summary>
    [Fact]
    public void ADamageSweeperThatAlsoNamesEachPlayer_IsNotEmptyOnAnEmptyBoard()
    {
        var s = new BotTestScenario();
        var card = InHand(s, "Inferno");

        EmptySpellRule.DoesNothing(Context(s), s.Self, card, free: true).Should().BeFalse("it damages the players");
    }

    [Fact]
    public void XDamageAtZero_IsEmpty_EvenWithATarget()
    {
        var s = new BotTestScenario();
        AddBear(s, s.Opponent);
        var card = InHand(s, "Shatterskull Smashing");
        EmptySpellRule.DoesNothing(Context(s), s.Self, card, free: true).Should().BeTrue("X = 0 deals no damage");
    }

    [Fact]
    public void TheBotDoesNotProposeAnEmptySweeper_ButTheEnginesOfferStillListsIt()
    {
        var s = new BotTestScenario();
        for (var i = 0; i < 2; i++) s.AddLandToBattlefield(s.Self, "Mountain" + i);
        var pyroclasm = InHand(s, "Pyroclasm");
        var ctx = Context(s);

        OfferedPriorityActions.For(ctx, null).OfType<PriorityAction.CastSpell>()
            .Should().Contain(c => ReferenceEquals(c.Card, pyroclasm), "a person may cast a spell that does nothing");
        LegalActionEnumerator.ForPriority(ctx, s.Self).OfType<PriorityAction.CastSpell>()
            .Should().NotContain(c => ReferenceEquals(c.Card, pyroclasm));

        AddBear(s, s.Opponent);
        LegalActionEnumerator.ForPriority(ctx, s.Self).OfType<PriorityAction.CastSpell>()
            .Should().Contain(c => ReferenceEquals(c.Card, pyroclasm));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFreeCastOfLivingEndNeedsToImproveTheBotsBoard(bool coreAgent)
    {
        var s = new BotTestScenario();
        IPlayerAgent bot = coreAgent ? new HeuristicBotAgent()
            : new BotPlayerAgent(s.Self, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1));
        var livingEnd = s.Game.Place(s.Self, "Living End", ZoneType.Exile);
        var question = new Majik.Core.Decisions.YesNo(s.Self, new Majik.Core.Decisions.DecisionContext(
            Majik.Core.Decisions.DecisionReason.CastOffer, "Cast the exiled spell?")
        {
            View = Context(s),
            CastCard = livingEnd,
            Casting = EffectCast.WithoutPaying(4),
        });
        var decider = new Majik.Core.Decisions.AgentDecider(bot);

        (await decider.Decide(question)).Should().BeFalse();
        var own = s.AddCreatureToBattlefield(s.Self, "Bear", 2, 2);
        (await decider.Decide(question)).Should().BeFalse();
        s.Game.Leave(own, ZoneType.Graveyard);
        (await decider.Decide(question)).Should().BeTrue();
    }
}
