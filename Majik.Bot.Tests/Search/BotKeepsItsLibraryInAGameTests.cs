using FluentAssertions;
using Majik.Bot.Search;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Search;

/// <summary>
/// The bot and a short library, in real games (CR 121.4, 704.5b): it keeps one card for its next draw step, draws as
/// ever from a healthy one, finishes an opponent who holds less than a draw gives, and casts no draw of nothing. The
/// search strategy is offered to two seats only; at four the same setting seats the heuristic bot.
/// </summary>
[Trait("NotAGuard", "plays real games")]
public sealed class BotKeepsItsLibraryInAGameTests
{
    private static string[] Cards(int count) => [.. Enumerable.Repeat("Island", count)];

    private static (TestGame Game, BotPlayerAgent Bot) NewGame(int library, int opponents = 1, int bobLibrary = 20,
        string strategy = "heuristic", int carolLibrary = 20)
    {
        var game = new TestGame(alice: new(Deck: Cards(library)), bob: new(Deck: Cards(bobLibrary)),
            carol: opponents > 1 ? new(Deck: Cards(carolLibrary)) : null,
            dave: opponents > 2 ? new(Deck: Cards(20)) : null);
        var bot = new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: strategy, RandomSeed: 1));
        game.SetAgent(game.Alice, bot);
        for (var i = 0; i < 10; i++) game.Place(game.Alice, "Island");
        return (game, bot);
    }

    private static async Task<bool> BotCasts(TestGame game, BotPlayerAgent bot, ICard card)
    {
        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        if (action is not PriorityAction.CastSpell cast || !ReferenceEquals(cast.Card, card)) return false;
        (await game.ActAsync(game.Alice, action)).Should().BeTrue();
        await game.ResolveAsync();
        return true;
    }

    private static int Library(Player player) => player.Zones.Library.CardsView.Count;

    [Fact]
    public void AnOptionalDrawReplacementLiftsTheLibraryBoundWhileItsConditionHolds()
    {
        var (game, _) = NewGame(library: 1);
        using var open = game;
        var frame = new DrawReplacementDef(TriggerPlayer.You, new EffectDef.GainLife(QuantityDef.Of(4)),
            May: "Gain life instead of drawing?", While: new ConditionDef.EachPlayerHasNoCardsInHand());
        var rule = CardDefinition.Enchantment("Draw replacement fixture", "{0}").WithAbility(frame).Build();
        game.Place(game.Alice, DefinitionBuild.Build(rule, game.Alice));

        DrawRule.Spare(game.Context(game.Alice), game.Alice).Should().Be(int.MaxValue);

        game.Place(game.Bob, "Island", ZoneType.Hand);
        DrawRule.Spare(game.Context(game.Alice), game.Alice).Should().Be(0);
        Library(game.Alice).Should().Be(1);
    }

    [Theory]
    [InlineData("heuristic", 1, 1)]
    [InlineData("heuristic", 1, 2)]
    [InlineData("heuristic", 3, 2)]
    [InlineData("mcts", 1, 2)]
    [InlineData("mcts", 3, 2)]
    public async Task Divination_IsHeld_WhenItWouldLeaveNothingToDrawNextTurn(string strategy, int opponents, int library)
    {
        var (game, bot) = NewGame(library, opponents, strategy: strategy);
        using var open = game;
        var spell = game.Place(game.Alice, "Divination", ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeFalse();

        Library(game.Alice).Should().Be(library);
        game.Alice.HasLost.Should().BeFalse();
    }

    [Theory]
    [InlineData("heuristic", 1)]
    [InlineData("heuristic", 3)]
    public async Task Divination_IsCast_FromALibraryThatCanSpareIt(string strategy, int opponents)
    {
        var (game, bot) = NewGame(3, opponents, strategy: strategy);
        using var open = game;
        var spell = game.Place(game.Alice, "Divination", ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeTrue();

        Library(game.Alice).Should().Be(1);
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(5, true)]
    public async Task AWaitingCombatDrawReservesItsPublicDamageAmount(int library, bool casts)
    {
        var (game, bot) = NewGame(library);
        using var open = game;
        game.SetTurn(game.Alice);
        var source = (Permanent)game.Place(game.Alice, "Fear of Failed Tests");
        using (game.Game.EnterScope())
            DamageFunnel.Deal(game.Bob, 3, source, combat: true);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        var spell = game.Place(game.Alice, "Opt", ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().Be(casts);
        await game.ResolveAsync();
        Library(game.Alice).Should().Be(1);
        game.Alice.HasLost.Should().BeFalse();
    }

    // Its simulated seat aims and sizes the draw as the real seat does.
    [Theory]
    [InlineData("Divination")]
    [InlineData("Braingeyser")]
    [InlineData("Ancestral Recall")]
    public async Task TheSearchBot_Draws_FromAFullLibrary(string name)
    {
        var (game, bot) = NewGame(20, strategy: "mcts");
        using var open = game;
        var spell = game.Place(game.Alice, name, ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeTrue();
    }

    [Theory]
    [InlineData("Sift", 3)]
    [InlineData("Careful Study", 2)]
    [InlineData("Harmonize", 3)]
    [InlineData("Vision Skeins", 2)]
    [InlineData("Prosperity", 1)]
    public async Task ADrawTheLibraryCanNotSpare_IsHeld(string name, int library)
    {
        var (game, bot) = NewGame(library);
        using var open = game;
        for (var i = 0; i < 6; i++) game.Place(game.Alice, "Forest");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeFalse();

        game.Alice.HasLost.Should().BeFalse();
    }

    [Theory]
    [InlineData("heuristic", 1)]
    [InlineData("heuristic", 3)]
    public async Task Braingeyser_DrawsNoMoreThanTheLibraryCanSpare(string strategy, int opponents)
    {
        var (game, bot) = NewGame(4, opponents, strategy: strategy);
        using var open = game;
        var spell = game.Place(game.Alice, "Braingeyser", ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeTrue();

        Library(game.Alice).Should().Be(1);
        game.Alice.HasLost.Should().BeFalse();
    }

    [Theory]
    [InlineData("heuristic", 1)]
    [InlineData("heuristic", 3)]
    [InlineData("mcts", 1)]
    public async Task Braingeyser_FinishesAnOpponentWithAShortLibrary(string strategy, int opponents)
    {
        var (game, bot) = NewGame(20, opponents, bobLibrary: 3, strategy: strategy);
        using var open = game;
        var spell = game.Place(game.Alice, "Braingeyser", ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeTrue();

        game.Bob.HasLost.Should().BeTrue();
        Library(game.Alice).Should().Be(20);
    }

    [Theory]
    [InlineData("heuristic", 1)]
    [InlineData("heuristic", 3)]
    [InlineData("mcts", 1)]
    public async Task AncestralRecall_GoesToTheOpponentItFinishes(string strategy, int opponents)
    {
        var (game, bot) = NewGame(20, opponents, bobLibrary: 2, strategy: strategy);
        using var open = game;
        var spell = game.Place(game.Alice, "Ancestral Recall", ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeTrue();

        game.Bob.HasLost.Should().BeTrue();
    }

    // CR 121.2b, 614.17, 704.5b: a draw that can't be made is not an attempt to draw from an empty library.
    [Theory]
    [InlineData("heuristic", 1, false)]
    [InlineData("heuristic", 1, true)]
    [InlineData("heuristic", 3, false)]
    [InlineData("mcts", 1, false)]
    public async Task AncestralRecall_IsTheBotsOwn_WhenADrawLimitKeepsTheOpponentFromAnEmptyLibrary(
        string strategy, int opponents, bool savedAnyway)
    {
        var (game, bot) = NewGame(20, opponents, bobLibrary: 3, strategy: strategy);
        using var open = game;
        game.Place(game.Alice, "Narset, Parter of Veils");
        // Bob is at the limit already, so a Laboratory Maniac would save nobody this turn (CR 614.17c).
        await Fx.DrawCardsAsync(game.Bob, 1, ResolutionContext.For(game.Bob, null, game.Context(game.Bob), null));
        if (savedAnyway) game.Place(game.Bob, "Laboratory Maniac");
        var spell = game.Place(game.Alice, "Ancestral Recall", ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeTrue();

        Library(game.Alice).Should().Be(17);
        Library(game.Bob).Should().Be(2);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task AncestralRecall_IsTheBotsOwnFromAHealthyLibrary(int opponents)
    {
        var (game, bot) = NewGame(20, opponents);
        using var open = game;
        var spell = game.Place(game.Alice, "Ancestral Recall", ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeTrue();

        Library(game.Alice).Should().Be(17);
    }

    [Theory]
    [InlineData("Braingeyser", 2)]
    [InlineData("Prosperity", 1)]
    public async Task ADrawForXZero_IsNotCast_WithOneOpponent(string name, int lands)
    {
        using var game = new TestGame(alice: new(Deck: Cards(20)));
        var bot = new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1));
        game.SetAgent(game.Alice, bot);
        for (var i = 0; i < lands; i++) game.Place(game.Alice, "Island");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeFalse();
    }

    [Fact]
    public async Task NaturesResurgence_WithOnlyTheOpponentsCreaturesToCount_IsNotCast()
    {
        var (game, bot) = NewGame(20);
        using var open = game;
        for (var i = 0; i < 6; i++) game.Place(game.Alice, "Forest");
        for (var i = 0; i < 4; i++) game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var spell = game.Place(game.Alice, "Nature's Resurgence", ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeFalse();
    }

    [Theory]
    [InlineData("Secret Rendezvous", 3)]
    [InlineData("Bargain", 1)]
    public async Task ADrawThatIsSharedOrGiven_IsHeld_WhenTheBotCanNotSpareIt(string name, int library)
    {
        // Bargain's card goes to the opponent: only the shared one is the bot's own.
        var (game, bot) = NewGame(library);
        using var open = game;
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Plains");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().Be(name == "Bargain");

        game.Alice.HasLost.Should().BeFalse();
    }

    [Fact]
    public async Task ASharedDraw_GoesToTheLeastThreateningOpponent()
    {
        var (game, bot) = NewGame(20, opponents: 3);
        using var open = game;
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Plains");
        for (var i = 0; i < 3; i++) game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Carol, "Grizzly Bears");
        var spell = game.Place(game.Alice, "Secret Rendezvous", ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeTrue();

        Library(game.Bob).Should().Be(20);
        Library(game.Carol).Should().Be(20);
        Library(game.Game.Players[3]).Should().Be(17);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(3, true)]
    public async Task AnEntersDraw_IsNotCommittedToFromAShortLibrary(int library, bool casts)
    {
        var (game, bot) = NewGame(library);
        using var open = game;
        var creature = game.Place(game.Alice, "Cloudkin Seer", ZoneType.Hand);

        (await BotCasts(game, bot, creature)).Should().Be(casts);
    }

    // CR 603.6a, 608.2h: an ability of an entering permanent counts it too, unless it says "other".
    [Theory]
    [InlineData("Regal Force", 3, false)]
    [InlineData("Regal Force", 4, true)]
    [InlineData("Tishana, Voice of Thunder", 3, false)]
    [InlineData("Tishana, Voice of Thunder", 4, true)]
    [InlineData("Airborne Aid", 2, false)]
    [InlineData("Airborne Aid", 3, true)]
    public async Task ACountedDraw_IsNotCommittedToFromAShortLibrary(string name, int library, bool casts)
    {
        var (game, bot) = NewGame(library);
        using var open = game;
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Forest");
        for (var i = 0; i < 2; i++) game.Place(game.Alice, name == "Airborne Aid" ? "Storm Crow" : "Grizzly Bears");
        // Tishana is as large as the hand (CR 704.5f).
        if (name.StartsWith("Tishana", StringComparison.Ordinal)) game.Place(game.Alice, "Island", ZoneType.Hand);
        var card = game.Place(game.Alice, name, ZoneType.Hand);

        (await BotCasts(game, bot, card)).Should().Be(casts);

        if (casts) Library(game.Alice).Should().Be(1);
        game.Alice.HasLost.Should().BeFalse();
    }

    // CR 608.2h: a count of nothing now is a wasted card.
    [Theory]
    [InlineData("Airborne Aid", 0, false)]
    [InlineData("Festival of Trokin", 0, false)]
    [InlineData("Festival of Trokin", 1, true)]
    [InlineData("Gerrard's Wisdom", 0, false)]
    public async Task ACountOfNothing_IsNotCast(string name, int creatures, bool casts)
    {
        var (game, bot) = NewGame(20);
        using var open = game;
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Plains");
        for (var i = 0; i < creatures; i++) game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Bob, "Grizzly Bears");
        var card = game.Place(game.Alice, name, ZoneType.Hand);

        (await BotCasts(game, bot, card)).Should().Be(casts);
    }

    // "Draw three", "you draw X" and "draw a card for each": a number the text does not print
    // is held for from a short library.
    [Theory]
    [InlineData("Brainstorm", 2, false)]
    [InlineData("Brainstorm", 20, true)]
    [InlineData("Inspiring Call", 2, false)]
    [InlineData("Inspiring Call", 20, true)]
    public async Task AHandWrittenDrawSpell_IsHeldByItsText(string name, int library, bool casts)
    {
        var (game, bot) = NewGame(library);
        using var open = game;
        foreach (var land in new[] { "Swamp", "Mountain", "Forest" })
            for (var i = 0; i < 3; i++) game.Place(game.Alice, land);
        for (var i = 0; i < 2; i++)
            game.Place(game.Alice, "Grizzly Bears").Should().BeAssignableTo<Permanent>().Subject.Counters
                .Add(Majik.Core.Counters.CounterType.PlusOnePlusOne, 1);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().Be(casts);

        game.Alice.HasLost.Should().BeFalse();
    }

    // CR 601.2h, 707.10: a converge spell that waits on the stack takes a card and a life for each color paid for it, and
    // its copy takes none. The bot adds that to a second spell's two cards and two life.
    [Theory]
    [InlineData("BGU", 5, 20, true)]
    [InlineData("BBB", 5, 20, false)]
    [InlineData("BGU", 20, 5, true)]
    [InlineData("BBB", 20, 5, false)]
    public async Task AWaitingConvergeSpell_CountsTheColorsPaidForIt(string mana, int life, int library, bool holds)
    {
        using var game = new TestGame(alice: new(Deck: Cards(library), Life: life), bob: new(Deck: Cards(20)));
        var truths = game.Place(game.Alice, "Painful Truths", ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        (await game.CastAsync(game.Alice, truths)).Should().BeTrue();
        using (game.Game.EnterScope())
            Majik.Core.Services.SpellCopier.PushCopyOfTopSpell(game.Services.Stack,
                (Majik.Core.Spells.Spell)game.Services.Stack.Top!, game.Alice);
        var whisper = game.Place(game.Alice, "Night's Whisper", ZoneType.Hand);

        Majik.Bot.Search.EmptySpellRule.DoesNothing(game.Context(game.Alice), game.Alice, whisper, free: false)
            .Should().Be(holds);
    }

    // Milling an opponent's last cards wins nothing now (CR 701.17b, 704.5b): "each player mills two cards".
    [Theory]
    [InlineData(2, true)]
    [InlineData(20, false)]
    public void AMillOfEverybody_IsNoFinish(int library, bool refuses)
    {
        var (game, _) = NewGame(library, bobLibrary: 1);
        using var open = game;
        var mill = game.Place(game.Alice, "Whetstone").Abilities.OfType<Majik.Core.Abilities.ActivatedAbility>().Single();

        Majik.Bot.Search.DrawRule.RefusesActivation(game.Context(game.Alice), game.Alice, mill).Should().Be(refuses);
    }

    [Theory]
    [InlineData(4, true)]
    [InlineData(5, false)]
    public async Task AnOfferToDraw_CountsADrawThatWaits_AlsoOfTheSameCard(int library, bool declines)
    {
        var (game, _) = NewGame(library);
        using var open = game;
        var first = game.Place(game.Alice, "Ancestral Recall", ZoneType.Hand);
        (await game.CastAsync(game.Alice, first, game.Alice)).Should().BeTrue();

        Majik.Bot.Heuristic.YesNoPolicy.Accepts(game.Alice, game.Context(game.Alice), "Draw a card?",
            Majik.Core.Cards.BotIntent.Draw, "Ancestral Recall").Should().Be(!declines);
    }

    [Fact]
    public async Task WithLaboratoryManiac_TheLibraryIsNoBound()
    {
        var (game, bot) = NewGame(1);
        using var open = game;
        game.Place(game.Alice, "Laboratory Maniac");
        var spell = game.Place(game.Alice, "Divination", ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeTrue();
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task AnOfferToDraw_IsDeclinedOnTheLastCard(int library, bool accepts)
    {
        var (game, bot) = NewGame(library);
        using var open = game;

        (await bot.ChooseYesNoAsync("Draw a card?", Majik.Core.Cards.BotIntent.Draw)).Should().Be(accepts);
    }

    private static async Task<PriorityAction> Choice(TestGame game, BotPlayerAgent bot) =>
        await bot.ChoosePriorityActionAsync(game.Context(game.Alice));

    private static bool Activates(PriorityAction action, ICard source) =>
        action is PriorityAction.ActivateAbility activate && ReferenceEquals(activate.Ability.Source, source);

    [Theory]
    [InlineData(1, false)]
    [InlineData(5, true)]
    public async Task ATapToDraw_IsNotActivatedOnTheLastCard(int library, bool activates)
    {
        var (game, bot) = NewGame(library);
        using var open = game;
        var archivist = (Creature)game.Place(game.Alice, "Archivist");
        archivist.ClearSummoningSickness();

        Activates(await Choice(game, bot), archivist).Should().Be(activates);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(5, true)]
    public async Task Cycling_IsNotActivatedOnTheLastCard(int library, bool activates)
    {
        // Two lands: enough to cycle, not to cast it.
        using var game = new TestGame(alice: new(Deck: Cards(library)));
        var bot = new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1));
        game.SetAgent(game.Alice, bot);
        for (var i = 0; i < 2; i++) game.Place(game.Alice, "Forest");
        var mauler = game.Place(game.Alice, "Barkhide Mauler", ZoneType.Hand);

        Activates(await Choice(game, bot), mauler).Should().Be(activates);
    }

    // No printed planeswalker is defined with a draw yet: one is defined here under a printed name.
    [Theory]
    [InlineData(1, false)]
    [InlineData(5, true)]
    public async Task ALoyaltyDraw_IsNotActivatedOnTheLastCard(int library, bool activates)
    {
        const string walker = "Arlinn, Voice of the Pack";
        var definition = CardDefinition.Planeswalker(walker, "{4}{G}{G}", 7).WithAbility(new LoyaltyAbilityDef(
            1, Seq<TargetSpec>.Empty, new EffectDef.Draw(new QuantityDef.Fixed(1))));
        using var game = new TestGame(alice: new(Deck: Cards(library)),
            definitions: new Dictionary<string, CardDefinition> { [walker] = definition });
        var bot = new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1));
        game.SetAgent(game.Alice, bot);
        game.Place(game.Alice, walker);

        (await Choice(game, bot) is PriorityAction.ActivateLoyaltyAbility).Should().Be(activates);
    }

    [Theory]
    [InlineData(5, false)]
    [InlineData(20, true)]
    public async Task ADrawAlreadyOnTheStack_IsCountedBeforeAnother(int library, bool casts)
    {
        var (game, bot) = NewGame(library);
        using var open = game;
        var first = game.Place(game.Alice, "Ancestral Recall", ZoneType.Hand);
        var second = game.Place(game.Alice, "Ancestral Recall", ZoneType.Hand);
        (await game.CastAsync(game.Alice, first, game.Alice)).Should().BeTrue();

        var action = await Choice(game, bot);

        // With 5 cards the waiting three leave two; the second may still be aimed at the opponent, so it is the
        // target that must not be the bot.
        if (action is PriorityAction.CastSpell cast && ReferenceEquals(cast.Card, second))
        {
            (await game.ActAsync(game.Alice, action)).Should().BeTrue();
            await game.ResolveAsync();
            game.Alice.HasLost.Should().BeFalse();
            Library(game.Alice).Should().Be(casts ? library - 6 : library - 3);
        }
        else casts.Should().BeFalse();
    }
}
