using Majik.Core.Events;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OptionalTopRevealInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DrawsReplacingSurveilCannotSatisfyTheLaterDraw(int seats)
    {
        using var game = NewGame(seats, "Forest", "Island", Artifact);
        var you = game.Alice;
        var source = Prepare(game, you);
        var library = you.Zones.Library.CardsView.ToArray();
        game.Services.Replacements.Register(new LambdaReplacement<LibraryActionIntent>(
            (intent, _) => intent.AffectedPlayer == you && intent.Operation == LibraryOperation.Surveil,
            (intent, _) => intent with { Operation = LibraryOperation.Draw }));
        var reveals = game.Record<CardRevealedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        game.Script(you).QueueYesNo(false);

        Assert.True(await game.ActivateAsync(you, Ability(source)));
        await game.ResolveAsync();

        Assert.Equal(library[..2], draws.Select(draw => draw.Card));
        Assert.Empty(reveals);
        Assert.Same(library[2], Assert.Single(you.Zones.Library.CardsView));
        Assert.Equal(2, Counters(source));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task ACardDredgedInsteadIsNoDraw(int seats, bool dredge)
    {
        using var game = NewGame(seats, ["Stinkweed Imp", Artifact, .. Enumerable.Repeat("Forest", 6)]);
        var you = game.Alice;
        var source = Prepare(game, you);
        var library = you.Zones.Library.CardsView.ToArray();
        game.Script(you).QueueSurveilDecision(new SurveilAction.SurveilDecision([library[0]], [library[1]]));
        game.Script(you).QueueYesNo(true);
        game.Script(you).QueueYesNo(dredge);
        var draws = game.Record<CardDrawnEvent>();

        Assert.True(await game.ActivateAsync(you, Ability(source)));
        await game.ResolveAsync();

        Assert.Same(library[dredge ? 0 : 1], Assert.Single(you.Zones.Hand.CardsView));
        Assert.Equal(dredge ? 0 : 1, draws.Count);
        Assert.Equal(dredge ? 2 : 0, Counters(source));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ALargerDrawStillCountsAsThisDraw(int seats)
    {
        using var game = NewGame(seats, Artifact, "Forest", "Island");
        var you = game.Alice;
        game.Place(you, "Quantum Riddler");
        var source = Prepare(game, you);
        var library = you.Zones.Library.CardsView.ToArray();
        game.Script(you).QueueSurveilDecision(new SurveilAction.SurveilDecision([], library[..2]));
        game.Script(you).QueueYesNo(true);

        Assert.True(await game.ActivateAsync(you, Ability(source)));
        await game.ResolveAsync();

        Assert.Equal(library[..2], you.Zones.Hand.CardsView);
        Assert.Equal(0, Counters(source));
    }

    [Fact]
    public async Task AnActivatorWhoConcedesBeforeResolutionSurveilsAndRevealsNothing()
    {
        using var game = NewGame(4, Artifact, "Forest", "Island");
        var you = game.Alice;
        var source = Assert.IsAssignableFrom<Permanent>(game.Place(game.Bob, Torres));
        source.ChangeController(you);
        source.ClearSummoningSickness();
        game.AddMana(you, "CC");
        var reveals = game.Record<CardRevealedEvent>();
        var draws = game.Record<CardDrawnEvent>();

        Assert.True(await game.ActivateAsync(you, Ability(source)));
        var departure = game.Game.ConcedeWhenNextChecked(you);
        await game.ResolveAsync();
        await departure.WaitAsync(HangGuard.Bound);

        Assert.True(you.HasLost);
        Assert.Empty(game.Services.Stack.GetAll());
        Assert.Empty(reveals);
        Assert.Empty(draws);
        Assert.Equal(0, Counters(source));
    }
}
