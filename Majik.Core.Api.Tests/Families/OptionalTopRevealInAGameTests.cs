using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("NotAGuard", "plays optional library reveals and draw results")]
[PlaysFamily(ActivatedOptionalTopRevealFamily.FamilyName)]
public sealed partial class OptionalTopRevealInAGameTests
{
    private const string Torres = "B'Elanna Torres, Scrapper";
    private const string Artifact = "Sol Ring";

    public static IPlaysLine LineGame { get; } = CardLineGame.OfCard(name =>
        PlaySurveilThenDraw(name, 2));

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Plays(CardEntity row, PrintedLine line) =>
        FamilyRegistry.LineFamily(ActivatedOptionalTopRevealFamily.FamilyName).Read(row, line) is not null
        && NamedCardFactory.DefinitionOf(row.Name) is not null;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public Task SurveilBothAwayThenRevealAndDrawTheNewTop(int seats) => PlaySurveilThenDraw(Torres, seats);

    private static async Task PlaySurveilThenDraw(string name, int seats)
    {
        using var game = Table.New(deck: ["Forest", "Island", Artifact], atLeast: seats);
        var player = game.Alice;
        var source = Prepare(game, player, name);
        var top = player.Zones.Library.CardsView.ToArray();
        var decisions = Watch(game);
        var revealed = game.Record<CardRevealedEvent>();
        var drawn = game.Record<CardDrawnEvent>();
        game.Script(player).QueueSurveilDecision(new SurveilAction.SurveilDecision(top[..2], []));
        game.Script(player).QueueYesNo(true);

        Assert.True(await game.ActivateAsync(player, Ability(source)));
        Assert.True(source.IsTapped);
        Assert.True(player.ManaPool.IsEmpty);
        Assert.Empty(revealed);
        await game.ResolveAsync();

        Assert.Equal(top[..2], player.Zones.Graveyard.CardsView);
        var prompt = Assert.Single(RevealOffers(decisions));
        Assert.Same(player, prompt.Decision.For);
        Assert.Equal("Reveal the top card of your library?", prompt.Decision.Context.Prompt);
        Assert.Same(top[2], Assert.Single(revealed, e => e.Viewers is null).Card);
        Assert.Same(top[2], Assert.Single(drawn).Card);
        Assert.Same(top[2], Assert.Single(player.Zones.Hand.CardsView));
        Assert.All(game.Players, viewer => Assert.True(SeatCardView.Of(viewer, top[2]).MayKnowFace));
        Assert.Equal(0, Counters(source));
        Assert.False(player.HasLost);
    }

    [Theory]
    [InlineData(2, false, true, true)]
    [InlineData(4, false, true, true)]
    [InlineData(4, true, false, false)]
    [InlineData(4, false, false, true)]
    [InlineData(4, true, false, true)]
    public async Task DecliningOrMissingDoesNotDraw(int seats, bool accept, bool publicTop, bool nonempty)
    {
        var name = accept ? "Forest" : Artifact;
        using var game = NewGame(seats, nonempty ? [name] : []);
        var player = game.Alice;
        var source = Prepare(game, player);
        var deck = player.Zones.Library.CardsView.ToArray();
        if (publicTop)
        {
            var rule = CardDefinition.Enchantment("Play with the top card revealed", "{1}")
                .WithAbility(new LibraryTopLookDef(Public: true)).Build();
            game.Place(player, DefinitionBuild.Build(rule, player));
            Assert.True(SeatCardView.Of(game.Bob, deck[0]).MayKnowFace);
        }
        game.Script(player).QueueSurveilDecision(new SurveilAction.SurveilDecision([], deck));
        game.Script(player).QueueYesNo(accept);
        var decisions = Watch(game);
        var revealed = game.Record<CardRevealedEvent>();
        var drawn = game.Record<CardDrawnEvent>();

        Assert.True(await game.ActivateAsync(player, Ability(source)));
        await game.ResolveAsync();

        Assert.Equal(accept && nonempty ? 1 : 0, revealed.Count(e => e.Viewers is null));
        Assert.Equal(nonempty ? 1 : 0, RevealOffers(decisions).Count());
        Assert.Empty(drawn);
        Assert.Empty(player.Zones.Hand.CardsView);
        Assert.Equal(2, Counters(source));
        Assert.False(player.HasLost);
        if (nonempty && !publicTop) Assert.False(SeatCardView.Of(game.Bob, deck[0]).MayKnowFace);
    }

    [Theory, SecondEffectCase]
    [InlineData(2, "prohibited", 0, 0)]
    [InlineData(4, "prohibited", 0, 0)]
    [InlineData(2, "hand", 0, 0)]
    [InlineData(4, "hand", 0, 0)]
    [InlineData(2, "double", 2, 0)]
    [InlineData(4, "double", 2, 0)]
    [InlineData(2, "redirect", 0, 1)]
    [InlineData(4, "redirect", 0, 1)]
    public async Task BranchUsesOnlyActualDrawsOfTheActivatingPlayer(int seats, string replacement, int own, int opponent)
    {
        var deck = replacement == "prohibited" ? new[] { "Mountain", Artifact, "Island" } : [Artifact, "Island", "Forest"];
        using var game = NewGame(seats, deck);
        var player = game.Alice;
        if (replacement == "prohibited")
        {
            game.Place(game.Bob, "Narset, Parter of Veils");
            await Fx.DrawCardsAsync(player, 1, ResolutionContext.For(player, null, game.Context(player), null));
        }
        else game.Services.Replacements.Register(new ReplaceDraw(player, game.Bob, replacement));

        var source = Prepare(game, player);
        var top = player.Zones.Library.CardsView[0];
        var looked = player.Zones.Library.CardsView.Take(2).ToArray();
        game.Script(player).QueueSurveilDecision(new SurveilAction.SurveilDecision([], looked));
        game.Script(player).QueueYesNo(true);
        var drawn = game.Record<CardDrawnEvent>();
        var revealed = game.Record<CardRevealedEvent>();

        Assert.True(await game.ActivateAsync(player, Ability(source)));
        await game.ResolveAsync();

        Assert.Same(top, Assert.Single(revealed, e => e.Viewers is null).Card);
        Assert.Equal(own, drawn.Count(e => e.Player == player));
        Assert.Equal(opponent, drawn.Count(e => e.Player == game.Bob));
        Assert.Equal(own, player.CardsDrawnThisTurn - (replacement == "prohibited" ? 1 : 0));
        Assert.Equal(own > 0 ? 0 : 2, Counters(source));
        if (replacement == "hand") Assert.Same(top, Assert.Single(player.Zones.Hand.CardsView));
    }

    private sealed class ReplaceDraw(Player player, Player opponent, string kind) : IReplacementEffect<DrawCardIntent>
    {
        public bool OneShot => false;
        public object Tag => this;
        public bool Applies(DrawCardIntent intent, IReadOnlyList<object> history) => intent.Player == player;
        public DrawCardIntent Replace(DrawCardIntent intent, IReadOnlyList<object> history) => intent;

        public async ValueTask<DrawCardIntent?> ReplaceAsync(
            DrawCardIntent intent, IReadOnlyList<object> history, ResolutionContext context)
        {
            if (kind == "redirect") return intent with { Player = opponent };
            if (kind == "double") await Fx.DrawCardsAsync(intent.Player, 2, context);
            else await LibrarySearch.MoveToHandAsync(context, player, [player.Zones.Library.CardsView[0]]);
            return null;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyDrawsForItsControllerAndTheOriginalCannotPutCountersOnANewSource(bool blink)
    {
        using var game = NewGame(4, Artifact, "Forest", "Island");
        var source = Prepare(game, game.Alice);
        Assert.True(await game.ActivateAsync(game.Alice, Ability(source)));
        var stack = game.Services.Stack;
        using (game.Game.EnterScope())
            OntoTheStack.CopyActivation(stack, Assert.IsType<StackActivation>(stack.Top), game.Carol, game.Services.EventBus);
        source.ChangeController(game.Bob);
        if (blink)
        {
            game.Services.Zones.MoveCard(source, ZoneType.Battlefield, ZoneType.Exile);
            game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield);
        }

        game.Script(game.Carol).QueueSurveilDecision(new SurveilAction.SurveilDecision([], game.Carol.Zones.Library.CardsView.Take(2).ToArray()));
        game.Script(game.Carol).QueueYesNo(true);
        game.Script(game.Alice).QueueSurveilDecision(new SurveilAction.SurveilDecision([], game.Alice.Zones.Library.CardsView.Take(2).ToArray()));
        game.Script(game.Alice).QueueYesNo(false);
        await game.ResolveAsync();

        Assert.Equal(Artifact, Assert.Single(game.Carol.Zones.Hand.CardsView).Name);
        Assert.Empty(game.Alice.Zones.Hand.CardsView);
        Assert.Equal(blink ? 0 : 2, Counters(source));
    }

    private static DecisionLog Watch(TestGame game)
    {
        var log = new DecisionLog();
        log.Attach(game.Game);
        return log;
    }

    private static IEnumerable<DecisionLogEntry> RevealOffers(DecisionLog log) =>
        log.Entries.Where(entry => entry.Decision is YesNo { Context.Reason: DecisionReason.May });

    private static TestGame NewGame(int seats, params string[] deck)
    {
        var seat = new TestSeat(Deck: deck);
        return new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
    }

    private static Creature Prepare(TestGame game, Player controller, string name = Torres)
    {
        var source = Assert.IsAssignableFrom<Creature>(game.Place(controller, name));
        source.ClearSummoningSickness();
        game.AddMana(controller, "CC");
        return source;
    }

    private static ActivatedAbility Ability(Permanent source) => Assert.Single(source.Abilities.OfType<ActivatedAbility>());

    private static int Counters(Permanent source) => source.Counters.Count(CounterType.PlusOnePlusOne);
}
