using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The bots play the cards that discard the whole hand without asking (CR 608.2c, 701.9a): a hand they can use is
/// kept, an empty one or one out of reach is exchanged.</summary>
[Trait("NotAGuard", "Plays named cards from the bots' seat.")]
[OwnCardRows("whether a bot casts, kicks or chooses the mode with each kind of hand")]
public sealed class WholeHandRedrawBotTests
{
    private const string Wager = "Dangerous Wager";
    private const string Knowledge = "Borrowed Knowledge";
    private const string Mystic = "Battlewing Mystic";

    // Three cards for the next turns and removal that waits for a creature.
    private static readonly string[] Good =
        ["Grizzly Bears", "Swords to Plowshares", "Hill Giant", "Swords to Plowshares", "Swords to Plowshares"];
    private static readonly string[] Waiting = [.. Enumerable.Repeat("Swords to Plowshares", 5)];
    private static readonly string[] OutOfReach =
        ["Craw Wurm", "Colossal Dreadmaw", "Craw Wurm", "Colossal Dreadmaw", "Craw Wurm"];

    public static TheoryData<string, string, bool, bool> Scenes()
    {
        var rows = new TheoryData<string, string, bool, bool>();
        foreach (var card in new[] { Wager, Knowledge, Mystic })
            foreach (var hand in new[] { "good", "waiting", "empty", "out of reach" })
                foreach (var searchBot in new[] { false, true })
                    foreach (var fourSeats in new[] { false, true })
                        rows.Add(card, hand, searchBot, fourSeats);
        return rows;
    }

    // CR 702.33a: the kicker is optional, so the creature is cast either way. The engine's own heuristic bot never kicks.
    [Theory]
    [MemberData(nameof(Scenes))]
    public async Task ABotKeepsAGoodHandAndExchangesABadOne(string name, string hand, bool searchBot, bool fourSeats)
    {
        using var game = Seats(fourSeats);
        foreach (var card in hand switch { "good" => Good, "waiting" => Waiting, "empty" => [], _ => OutOfReach })
            game.Place(game.Alice, card, ZoneType.Hand);
        foreach (var other in game.Players.Skip(1))
            for (var i = 0; i < 4; i++) game.Place(other, "Island", ZoneType.Hand);
        // The mana for the card and its kicker, no more.
        foreach (var land in name switch
                 {
                     Wager => new[] { "Mountain", "Mountain" },
                     Knowledge => ["Mountain", "Plains", "Mountain", "Plains"],
                     _ => ["Island", "Island", "Mountain"],
                 }) game.Place(game.Alice, land);
        Stock(game, 20);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        var bot = SetBot(game, searchBot);
        var casts = game.Record<SpellCastEvent>();
        var discards = game.Record<DiscardedEvent>();
        var drawn = game.Record<CardDrawnEvent>();

        await PlayOut(game, bot);

        var kept = hand is "good" or "waiting";
        var cast = casts.Any(e => ReferenceEquals(e.Spell.Card, spell));
        if (kept)
        {
            Assert.Empty(discards);
            Assert.Empty(drawn);
            Assert.Equal(name == Mystic, cast);
            return;
        }
        Assert.True(cast);
        var kicks = name != Mystic || searchBot;
        Assert.Equal(kicks && hand != "empty" ? OutOfReach.Length : 0, discards.Count);
        // Out of reach, its own five are more than the four of an opponent; the empty hand counts an opponent's.
        Assert.Equal(!kicks ? 0 : name != Knowledge ? 2 : hand == "empty" ? 4 : 5, drawn.Count);
    }

    // Five spells one land away are not worth two cards. For five new ones they are.
    [Theory]
    [InlineData("Hill Giant", 3, 2, false)]
    [InlineData("Hill Giant", 3, 5, true)]
    [InlineData("Craw Wurm", 3, 2, true)]
    [InlineData("Hill Giant", 4, 5, false)]
    public void SpellsOneLandAwayAreHalfAHand(string spell, int lands, int draws, bool redraws)
    {
        using var game = Seats(fourSeats: false);
        for (var i = 0; i < 5; i++) game.Place(game.Alice, spell, ZoneType.Hand);
        for (var i = 0; i < lands; i++) game.Place(game.Alice, "Mountain");
        Stock(game, 20);

        Assert.Equal(redraws, DiscardForDrawPolicy.ShouldRedraw(game.Alice, draws));
    }

    // The hand counted is the biggest one the library can pay for (CR 402.3, 704.5b), not the biggest threat's.
    [Theory]
    [InlineData(false, 20, 6)]
    [InlineData(true, 20, 6)]
    [InlineData(false, 6, 5)]
    [InlineData(true, 6, 5)]
    public async Task ABotCountsTheHandItGainsTheMostBy(bool searchBot, int library, int expected)
    {
        using var game = Seats(fourSeats: true);
        game.Place(game.Bob, "Craw Wurm");
        game.Place(game.Bob, "Craw Wurm");
        foreach (var (player, count) in new[] { (game.Bob, 5), (game.Carol!, 6), (game.Players[3], 3) })
            for (var i = 0; i < count; i++) game.Place(player, "Island", ZoneType.Hand);
        foreach (var land in new[] { "Mountain", "Plains", "Mountain", "Plains" }) game.Place(game.Alice, land);
        Stock(game, library);
        game.Place(game.Alice, Knowledge, ZoneType.Hand);
        var bot = SetBot(game, searchBot);
        var drawn = game.Record<CardDrawnEvent>();

        await PlayOut(game, bot);

        Assert.Equal(expected, drawn.Count);
    }

    // CR 121.2b: with one draw a turn the two cards are not to be had.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABotDoesNotPayForDrawsItCannotMake(bool searchBot)
    {
        using var game = Seats(fourSeats: false);
        game.Place(game.Bob, "Spirit of the Labyrinth");
        game.Place(game.Alice, "Craw Wurm", ZoneType.Hand);
        game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Mountain");
        Stock(game, 20);
        var wager = game.Place(game.Alice, Wager, ZoneType.Hand);

        await PlayOut(game, SetBot(game, searchBot));

        Assert.Equal(ZoneType.Hand, wager.Zone);
    }

    // The same judgement for an activation and for a redraw beside another instruction.
    [Theory]
    [InlineData("good", false)]
    [InlineData("empty", true)]
    [InlineData("out of reach", true)]
    public void AnActivationAndAJoinedInstructionAreJudgedAlike(string hand, bool worth)
    {
        using var game = Seats(fourSeats: false);
        foreach (var card in hand switch { "good" => Good, "empty" => [], _ => OutOfReach })
            game.Place(game.Alice, card, ZoneType.Hand);
        game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Mountain");
        Stock(game, 20);
        var redraw = new EffectDef.DiscardThenDrawThatMany(EffectDef.RedrawDiscard.WholeHand, new QuantityDef.Fixed(2));
        var witness = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(CardDefinition.Artifact("Witness", "")
            .WithAbility(new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.TapSelf()), default, redraw, TimingDef.AnyTime)).Build(), game.Alice));
        var ability = Assert.Single(witness.Abilities.OfType<ActivatedAbility>());
        var context = game.Context(game.Alice);
        var joined = new EffectDef.Sequence(Seq.Of<EffectDef>(new EffectDef.GainLife(new QuantityDef.Fixed(3)), redraw));

        Assert.Equal(worth, HandRedrawPolicy.WorthActivating(ability, context));
        Assert.Equal(worth, HandRedrawPolicy.WorthDoing(context, witness, joined, Array.Empty<TargetSpec>()));
    }

    private static TestGame Seats(bool fourSeats) =>
        fourSeats ? new TestGame(carol: new(), dave: new()) : new TestGame();

    private static void Stock(TestGame game, int cards)
    {
        for (var i = 0; i < cards; i++) game.Place(game.Alice, "Mountain", ZoneType.Library);
    }

    private static IPlayerAgent SetBot(TestGame game, bool searchBot)
    {
        IPlayerAgent bot = searchBot
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", PrioritySearchEnabled: false))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        return bot;
    }

    private static async Task PlayOut(TestGame game, IPlayerAgent bot)
    {
        for (var i = 0; i < 6; i++)
        {
            var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
            if (action is not PriorityAction.CastSpell || !await game.ActAsync(game.Alice, action)) break;
            await game.ResolveAsync();
        }
    }
}
