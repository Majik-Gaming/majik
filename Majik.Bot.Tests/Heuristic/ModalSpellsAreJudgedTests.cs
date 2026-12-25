using Majik.Bot.Search;
using Majik.Core.CardText;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

/// <summary>A modal spell passes its effect to the bots' rules, and a mode is chosen by what it does on the board, not in
/// printed order (CR 601.2b, 700.2).</summary>
[Trait("Category", "Guard")]
public sealed class ModalSpellsAreJudgedTests
{
    private static TestGame Game(int seats)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Forest", 20).ToArray());
        return new(deck, deck, seats > 2 ? deck : null, dave: seats > 3 ? deck : null);
    }

    private static (bool Held, int? Mode) Judge(TestGame game, string name, string mana)
    {
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        game.SetTurn(game.Alice);
        var context = game.Context(game.Alice);
        var held = EmptySpellRule.DoesNothing(context, game.Alice, spell, free: false);
        var definition = context.SpellDefinitions!.Invoke(spell, game.Alice)!;
        var best = ModeJudge.Choose(context, game.Alice, spell, definition, [.. Enumerable.Range(0, definition.Modes.Count)], 1,
            mode => EmptySpellRule.DoesNothing(context, game.Alice, spell, mode, free: false, freeX: null, pools: null));
        return (held, best is [var mode] ? mode : null);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void WhenEveryModeDoesNothing_TheSpellIsHeld(int seats)
    {
        using var game = Game(seats);

        Assert.True(Judge(game, "Cleansing Nova", "{3}{W}{W}").Held);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void WhenEveryModeOnlyHurtsItsCaster_TheSpellIsHeld(int seats)
    {
        using var game = Game(seats);
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Loxodon Warhammer");

        Assert.True(Judge(game, "Cleansing Nova", "{3}{W}{W}").Held);
    }

    [Theory]
    [InlineData(2, "Grizzly Bears", 0)]
    [InlineData(4, "Grizzly Bears", 0)]
    [InlineData(2, "Loxodon Warhammer", 1)]
    [InlineData(4, "Loxodon Warhammer", 1)]
    public void TheModeIsChosenByWhatItDoesOnTheBoard(int seats, string opposing, int mode)
    {
        using var game = Game(seats);
        game.Place(seats > 2 ? game.Carol! : game.Bob, opposing);

        var judged = Judge(game, "Cleansing Nova", "{3}{W}{W}");

        Assert.False(judged.Held);
        Assert.Equal(mode, judged.Mode);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheBotCastsItForTheModeItJudged(int seats)
    {
        using var game = Game(seats);
        var relic = game.Place(seats > 2 ? game.Carol! : game.Bob, "Loxodon Warhammer");
        var spell = game.Place(game.Alice, "Cleansing Nova", ZoneType.Hand);
        game.AddMana(game.Alice, "{3}{W}{W}");
        game.SetTurn(game.Alice);
        var bot = new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 1));
        game.SetAgent(game.Alice, bot);

        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        Assert.True(action is PriorityAction.CastSpell cast && ReferenceEquals(cast.Card, spell));
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, relic.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ADrawModeThatWouldLoseTheGameIsNotChosen(int seats)
    {
        var empty = new TestSeat();
        using var game = new TestGame(empty, new TestSeat(), seats > 2 ? new TestSeat() : null,
            dave: seats > 3 ? new TestSeat() : null);

        var judged = Judge(game, "Sultai Charm", "{B}{G}{U}");

        Assert.True(judged.Held);
        Assert.NotEqual(2, judged.Mode);
    }

    // The card's words are the test's: no claimed card has such a mode yet (CR 119.3, 704.5a).
    private static TestGame Paying(int seats, string card, params ModeDef[] modes)
    {
        var deck = new TestSeat(Life: 2, Deck: [.. Enumerable.Repeat("Forest", 20)]);
        return new(deck, deck, seats > 2 ? deck : null, dave: seats > 3 ? deck : null,
            definitions: new Dictionary<string, CardDefinition>
            {
                [card] = CardDefinition.Sorcery(card, "{1}{B}")
                    .WithSpell(new SpellDef(Seq<TargetSpec>.Empty, new EffectDef.Modal(1, 1, Seq.Of(modes)))).Build(),
            });
    }

    private static ModeDef DrawAndPay => new("You draw three cards and you lose 2 life.", default,
        new EffectDef.Sequence(Seq.Of<EffectDef>(new EffectDef.Draw(QuantityDef.Of(3)),
            new EffectDef.LoseLife(LifeLosers.You, QuantityDef.Of(2)))));

    private static ModeDef Gain => new("You gain 1 life.", default, new EffectDef.GainLife(QuantityDef.Of(1)));

    private static ModeDef Wreck => new("Destroy all artifacts.", default,
        new EffectDef.Destroy(new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Artifact)))));

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task AModeThatTakesItsCastersLastLife_IsNotChosenByEitherBot(int seats, bool client)
    {
        using var game = Paying(seats, "Read the Bones", DrawAndPay, Gain);
        var spell = game.Place(game.Alice, "Read the Bones", ZoneType.Hand);
        game.AddMana(game.Alice, "{1}{B}");
        game.SetTurn(game.Alice);
        game.SetAgent(game.Alice, client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 1))
            : new HeuristicBotAgent());

        Assert.False(EmptySpellRule.DoesNothing(game.Context(game.Alice), game.Alice, spell, free: false));
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();
        game.CheckStateBasedActions();

        Assert.False(game.Alice.HasLost);
        Assert.Equal(3, game.Alice.LifeTotal);
    }

    // Prowess makes an empty cast worth it, never one whose only mode left loses the game (CR 702.108a, 704.5a).
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ProwessDoesNotBuyALosingMode(int seats)
    {
        using var losing = Paying(seats, "Read the Bones", DrawAndPay, DrawAndPay);
        losing.Place(losing.Alice, "Monastery Swiftspear");
        Assert.True(Judge(losing, "Read the Bones", "{1}{B}").Held);

        using var empty = Paying(seats, "Read the Bones", DrawAndPay, Wreck);
        empty.Place(empty.Alice, "Monastery Swiftspear");
        var judged = Judge(empty, "Read the Bones", "{1}{B}");
        Assert.False(judged.Held);
        Assert.Equal(1, judged.Mode);

        // One that takes only the bot's own is no reason to cast either.
        empty.Place(empty.Alice, "Sol Ring");
        Assert.True(Judge(empty, "Read the Bones", "{1}{B}").Held);
    }

    // The next draw step counts, as for a spell of the same words (DrawRule).
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ADrawModeThatLeavesNoCardForTheNextTurnIsHeld(int seats)
    {
        var deck = new TestSeat(Deck: ["Forest", "Forest"]);
        using var game = new TestGame(deck, deck, seats > 2 ? deck : null, dave: seats > 3 ? deck : null);

        Assert.True(Judge(game, "Sultai Charm", "{B}{G}{U}").Held);
    }

    [Theory]
    [InlineData(2, "Grizzly Bears", 0)]
    [InlineData(4, "Grizzly Bears", 0)]
    [InlineData(2, "Craw Wurm", 1)]
    [InlineData(4, "Craw Wurm", 1)]
    public void DamageThatKillsNothing_IsWorthLessThanAnArtifact(int seats, string creature, int mode)
    {
        using var game = Game(seats);
        var other = seats > 2 ? game.Carol! : game.Bob;
        game.Place(other, creature);
        game.Place(other, "Sol Ring");

        Assert.Equal(mode, Judge(game, "Abrade", "{1}{R}").Mode);
    }

    // With only the bot's own creature to name, Abrade is held; with an artifact beside it, the artifact is destroyed.
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task AModeThatCouldOnlyTakeTheBotsOwn_IsNotChosenByEitherBot(int seats, bool client)
    {
        using var game = Game(seats);
        var bears = game.Place(game.Alice, "Grizzly Bears");
        var spell = game.Place(game.Alice, "Abrade", ZoneType.Hand);
        game.AddMana(game.Alice, "{1}{R}");
        for (var i = 0; i < 2; i++) game.Place(game.Alice, "Mountain");
        game.SetTurn(game.Alice);
        IPlayerAgent bot = client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 1)) : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);

        Assert.False(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)) is PriorityAction.CastSpell);
        Assert.False(((ICastJudgingAgent)bot).WouldCast(game.Context(game.Alice), spell));

        var ring = game.Place(seats > 2 ? game.Carol! : game.Bob, "Sol Ring");
        Assert.True(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)) is PriorityAction.CastSpell cast
            && ReferenceEquals(cast.Card, spell));
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal((ZoneType.Graveyard, ZoneType.Battlefield), (ring.Zone, bears.Zone));
    }
}
