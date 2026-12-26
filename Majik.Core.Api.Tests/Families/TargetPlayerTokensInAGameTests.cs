using FluentAssertions;
using Majik.Bot;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class TargetPlayerTokensInAGameTests
{
    internal const string Prismari = "Prismari Command";
    private const string Family = "line.spell-instruction";
    private const int Damage = 0, Loot = 1, Treasure = 2, Destroy = 3;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = TargetPlayerCreatesSpellGame.Partition)]
    public async Task LootAndTreasureHaveIndependentTargets(bool samePlayer)
    {
        using var game = Table(4);
        var creator = samePlayer ? game.Bob : game.Carol;
        game.Services.Replacements.Register(TokenDoublerReplacement.ForController(game.Alice));
        var draws = game.Record<CardDrawnEvent>();
        var discards = game.Record<DiscardedEvent>();
        var moves = game.Record<CardMovedEvent>();

        await Cast(game, [Loot, Treasure], [game.Bob], [creator]);
        await game.ResolveAsync();

        draws.Select(e => e.Player).Should().Equal(game.Bob, game.Bob);
        discards.Select(e => e.Player).Should().Equal(game.Bob, game.Bob);
        AssertTreasure(game, creator, 1);
        moves.Count(move => move.Card.Name == PredefinedToken.Treasure.TokenName
            && move.ToZone == ZoneType.Battlefield).Should().Be(1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesFamily(Family, Scenario.Replacement, Partition = TargetPlayerCreatesSpellGame.Partition)]
    public async Task AllModesResolveBesideAnotherPlayersEffect(int seats)
    {
        using var game = Table(seats);
        var creator = game.Players[^1];
        await ScenarioKit.PutReplacement(game, creator, "Rest in Peace");
        game.Services.Replacements.Register(TokenDoublerReplacement.ForController(creator));
        var artifact = game.Place(game.Bob, "Sol Ring");
        var creature = game.Place(game.Bob, "Grizzly Bears");
        var moves = game.Record<CardsMovedTogetherEvent>();

        await Cast(game, [Loot, Treasure], [game.Bob], [creator]);
        await game.ResolveAsync();
        AssertTreasure(game, creator, 2);
        moves.Select(e => e.Moves.Moves.Count(move => move.Card.Name == PredefinedToken.Treasure.TokenName))
            .Where(count => count > 0).Should().Equal(2);

        var token = creator.Zones.Battlefield.GetCards().OfType<Permanent>()
            .First(c => c.Name == PredefinedToken.Treasure.TokenName);
        var mana = token.Abilities.OfType<IManaAbility>().First();
        (await game.ActAsync(creator, new PriorityAction.ActivateManaAbility(token, mana))).Should().BeTrue();
        token.Zone.Should().NotBe(ZoneType.Battlefield);
        creator.ManaPool.IsEmpty.Should().BeFalse();

        await Cast(game, [Damage, Destroy], [creature], [artifact]);
        await game.ResolveAsync();
        creature.Zone.Should().Be(ZoneType.Exile);
        artifact.Zone.Should().Be(ZoneType.Exile);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [SecondEffectCase]
    public async Task EachModeRequiresItsOwnStillLegalPlayer(bool loseLoot, bool loseTreasure)
    {
        using var game = Table(4);
        var draws = game.Record<CardDrawnEvent>();
        await Cast(game, [Loot, Treasure], [game.Bob], [game.Carol]);
        if (loseLoot) game.Place(game.Bob, "Leyline of Sanctity");
        if (loseTreasure) _ = game.Game.ConcedeWhenNextChecked(game.Carol);
        await game.ResolveAsync();

        draws.Should().HaveCount(loseLoot ? 0 : 2).And.OnlyContain(e => e.Player == game.Bob);
        AssertTreasure(game, game.Carol, loseTreasure ? 0 : 1);
        game.Carol.HasLost.Should().Be(loseTreasure);
    }

    [Fact]
    [SecondEffectCase]
    public async Task HexproofExcludesAnOpponentFromTheCreatorOfferButAllowsSelf()
    {
        using var game = Table(4);
        game.Place(game.Bob, "Leyline of Sanctity");

        await Cast(game, [Loot, Treasure], [game.Carol], [game.Alice]);
        var offer = game.Script(game.Alice).TargetRequestsSeen[1];
        offer.LegalCandidates.Should().Contain(game.Alice).And.Contain(game.Carol).And.NotContain(game.Bob);
        await game.ResolveAsync();

        AssertTreasure(game, game.Alice, 1);
    }

    [Fact]
    [SecondEffectCase]
    [ProvesFamily(Family, Scenario.Copy, Partition = TargetPlayerCreatesSpellGame.Partition)]
    public async Task ACopyCanChangeEachPlayerIndependently()
    {
        using var game = Table(4);
        var dave = game.Players[3];
        var draws = game.Record<CardDrawnEvent>();
        await Cast(game, [Loot, Treasure], [game.Bob], [game.Carol]);
        await ScenarioKit.Cast(game, game.Carol, "Twincast", "UU", game.Services.Stack.Top!);
        game.Script(game.Carol).QueueTargets([dave]);
        game.Script(game.Carol).QueueTargets([game.Alice]);
        await game.ResolveAsync();

        draws.Select(e => e.Player).Should().Equal(dave, dave, game.Bob, game.Bob);
        AssertTreasure(game, game.Alice, 1, game.Carol);
    }

    [Fact]
    public async Task TheBotTakesTreasureForItselfAndRemovesAnOpposingArtifact()
    {
        using var game = Table(4);
        await ScenarioKit.PutReplacement(game, game.Bob, "Rest in Peace");
        game.Services.Replacements.Register(TokenDoublerReplacement.ForController(game.Bob));
        var ring = game.Place(game.Bob, "Sol Ring");
        var spell = game.Place(game.Alice, Prismari, ZoneType.Hand);
        game.AddMana(game.Alice, "1UR");
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, BotSeat.ConfigFor("Default", seed: 3, "heuristic")));

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        ring.Zone.Should().Be(ZoneType.Exile);
        AssertTreasure(game, game.Alice, 1);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = TargetPlayerCreatesSpellGame.Partition)]
    public async Task ASpellCastFromAnotherPlayersExileStillMakesTreasureForTheThirdPlayer()
    {
        using var game = Table(4);
        var spell = game.Place(game.Bob, Prismari, ZoneType.Exile);
        ExilePlayPermission.Grant(spell, game.Alice, PermittedCastPrice.ItsManaCost);
        game.AddMana(game.Alice, "1UR");
        game.Script(game.Alice).QueueModes(Loot, Treasure);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Alice).QueueTargets([game.Carol]);
        var way = PlayPermissions.Casts(game.Alice, game.Players, game.Alice, 1).Single(w => w.Card == spell).Cost;

        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [], AlternativeCost: way))).Should().BeTrue();
        await game.ResolveAsync();

        AssertTreasure(game, game.Carol, 1);
        game.Bob.Zones.Graveyard.GetCards().Should().Contain(spell);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = TargetPlayerCreatesSpellGame.Partition)]
    public async Task AReplacementSourceLeavingOrBlinkingChangesWhereLootDiscardsGo(bool blink)
    {
        using var game = Table(4);
        var replacement = await ScenarioKit.PutReplacement(game, game.Carol, "Rest in Peace");
        var discards = game.Record<DiscardedEvent>();
        await Cast(game, [Loot, Treasure], [game.Bob], [game.Carol]);
        if (blink) await ScenarioKit.Cast(game, game.Bob, "Flicker of Fate", "1W", replacement);
        else await ScenarioKit.Cast(game, game.Bob, "Disenchant", "1W", replacement);
        await game.ResolveAsync();

        discards.Should().HaveCount(2).And.OnlyContain(e => e.Card.Zone == (blink ? ZoneType.Exile : ZoneType.Graveyard));
        AssertTreasure(game, game.Carol, 1);
    }

    [Theory]
    [InlineData(0, 4)]
    [InlineData(1, 3)]
    public async Task TheCreatorOrdersCompetingTokenReplacements(int first, int expected)
    {
        using var game = Table(4);
        ArrangeCompetingReplacements(game);
        game.Script(game.Carol).QueueReplacementOrder(first);

        await Cast(game, [Loot, Treasure], [game.Bob], [game.Carol]);
        await game.ResolveAsync();

        AssertTreasure(game, game.Carol, expected);
    }

    [Fact]
    public async Task ACreatorWhoLeavesDuringReplacementOrderingCreatesNothing()
    {
        using var game = Table(4);
        ArrangeCompetingReplacements(game);
        await Cast(game, [Loot, Treasure], [game.Bob], [game.Carol]);
        var choice = new DeferredReplacementChoice();
        game.SetAgent(game.Carol, choice);

        var resolving = game.ResolveAsync();
        try
        {
            Assert.Same(choice.Asked.Task, await Task.WhenAny(resolving, choice.Asked.Task).WaitAsync(HangGuard.Bound));
            AssertTreasure(game, game.Carol, 0);
            _ = game.Game.ConcedeWhenNextChecked(game.Carol);
        }
        finally
        {
            choice.Answer.TrySetResult(0);
        }
        await resolving.WaitAsync(HangGuard.Bound);

        game.Carol.HasLost.Should().BeTrue();
        AssertTreasure(game, game.Carol, 0);
    }

    private static void ArrangeCompetingReplacements(TestGame game)
    {
        game.Services.Replacements.Register(TokenDoublerReplacement.ForController(game.Carol));
        game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (intent, _) => intent.Controller == game.Carol,
            (intent, _) => intent with { Count = intent.Count + 1 }, tag: "Add one token"));
    }

    private sealed class DeferredReplacementChoice : StubAgent, IPlayerAgent
    {
        internal TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<int> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext ctx, CancellationToken ct) =>
            Task.FromResult(PriorityAction.Pass);

        public Task<int> ChooseReplacementOrderAsync(GameContext ctx, IReadOnlyList<string> options, CancellationToken ct)
        {
            options.Should().HaveCount(2);
            Asked.TrySetResult();
            return Answer.Task.WaitAsync(ct);
        }
    }

    private static TestGame Table(int seats)
    {
        var deck = new TestSeat(Deck: ["Forest", "Island", "Mountain", "Plains"]);
        var game = new TestGame(deck, deck, seats > 2 ? deck : null, dave: seats > 3 ? deck : null);
        game.SetTurn(game.Alice);
        return game;
    }

    private static async Task Cast(TestGame game, int[] modes, params object[][] targets)
    {
        var spell = game.Place(game.Alice, Prismari, ZoneType.Hand);
        game.AddMana(game.Alice, "1UR");
        game.Script(game.Alice).QueueModes(modes);
        foreach (var slot in targets) game.Script(game.Alice).QueueTargets(slot);
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
    }

    private static void AssertTreasure(TestGame game, Player creator, int count, Player? second = null)
    {
        foreach (var player in game.Players)
        {
            var tokens = player.Zones.Battlefield.GetCards().Where(c => c.Name == PredefinedToken.Treasure.TokenName);
            tokens.Should().HaveCount(player == creator || player == second ? count : 0)
                .And.OnlyContain(c => c.Owner == player && c.Controller == player);
        }
    }
}
