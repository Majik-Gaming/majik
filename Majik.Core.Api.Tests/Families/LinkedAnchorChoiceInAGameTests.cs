using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(LinkedAnchorTriggerFamily.FamilyName)]
public sealed partial class LinkedAnchorChoiceInAGameTests
{
    private const string Siege = "Outpost Siege";
    private const string Khans = "Khans";
    private const string Dragons = "Dragons";
    private const string Family = "line." + LinkedAnchorTriggerFamily.FamilyName;

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Selects(CardEntity card) => card.Name is Siege or FrontierSiegeInAGameTests.Frontier;

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [ProvesFamily(Family, Scenario.Baseline)]
    public async Task KhansGrantsPlayOfTheTopCardAndNoDepartureTrigger(int seats, bool strict)
    {
        if (strict) CardPlayability.RefusedIn([Siege], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        var seat = new TestSeat(Deck: ["Mountain", "Goblin Piker"], Commanders: ["Lathliss, Dragon Queen"]);
        var extra = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra, format: GameFormat.Commander, playersGame: strict);
        await CastSiege(game, game.Alice, Khans);
        var creature = game.Place(game.Alice, "Grizzly Bears");
        var cards = game.Alice.Zones.Library.GetCards().ToArray();
        game.Leave(creature, ZoneType.Graveyard);
        game.Services.Triggers.PendingCount.Should().Be(0);

        await BeginUpkeep(game, game.Bob);
        game.Alice.Zones.Library.GetCards().Should().Equal(cards);
        await BeginUpkeep(game, game.Alice);

        var top = (Card)cards[0];
        top.Zone.Should().Be(ZoneType.Exile);
        top.RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(game.Alice);
        game.Alice.Zones.Library.GetCards().Should().Equal(cards.Skip(1));
        var playLand = new PriorityAction.PlayLand(top);
        (await game.ActAsync(game.Alice, playLand)).Should().BeFalse();
        await game.BeginStepAsync(StepStateType.PreCombatMain);
        (await game.ActAsync(game.Alice, playLand)).Should().BeTrue();

        await BeginUpkeep(game, game.Alice, turn: 3);
        var spell = (Card)cards[1];
        spell.Zone.Should().Be(ZoneType.Exile);
        var cast = new PriorityAction.CastSpell(spell, [], AlternativeCost:
            new Majik.Core.Costs.ExileCastAlternativeCost("from exile", spell.RuntimeExileCastCost!));
        game.AddMana(game.Alice, "1R");
        (await game.ActAsync(game.Alice, cast)).Should().BeFalse();
        await game.BeginStepAsync(StepStateType.PreCombatMain);
        (await game.ActAsync(game.Alice, cast)).Should().BeFalse();
        game.AddMana(game.Alice, "1R");
        (await game.ActAsync(game.Alice, cast)).Should().BeTrue();
        await game.ResolveAsync();
        spell.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange)]
    public async Task AChoiceFollowsThePermanentAcrossControlAndExpiresAfterCleanup()
    {
        var seat = new TestSeat(Deck: ["Mountain", "Goblin Piker"]);
        using var game = new TestGame(seat, seat);
        var siege = await CastSiege(game, game.Alice, Khans);
        var top = (Card)game.Bob.Zones.Library.GetCards().First();
        var first = (Card)game.Alice.Zones.Library.GetCards().First();
        siege.ChangeController(game.Bob);
        await BeginUpkeep(game, game.Alice);
        first.Zone.Should().Be(ZoneType.Library);
        await BeginUpkeep(game, game.Bob);
        top.RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(game.Bob);
        siege.ChangeController(game.Alice);
        top.RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(game.Bob);
        await game.BeginStepAsync(StepStateType.Cleanup);
        top.Zone.Should().Be(ZoneType.Exile);
        top.RuntimeExileLandPlayAllowedPlayer.Should().BeNull();
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats)]
    [ProvesFamily(Family, Scenario.LastKnownInformation)]
    public async Task DragonsAnnouncesEachControlledDepartureAndNoUpkeepTrigger()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Mountain"]), new TestSeat(Deck: ["Forest"]), carol: new());
        var siege = await CastSiege(game, game.Alice, Dragons);
        var bears = game.Place(game.Alice, "Grizzly Bears");
        var piker = (Permanent)game.Place(game.Bob, "Goblin Piker");
        piker.ChangeController(game.Alice);
        var opponent = (Permanent)game.Place(game.Alice, "Runeclaw Bear");
        opponent.ChangeController(game.Bob);
        var blank = game.Place(game.Alice, "Mind Stone");
        var top = game.Alice.Zones.Library.GetCards().Single();
        await BeginUpkeep(game, game.Alice);
        top.Zone.Should().Be(ZoneType.Library);

        using (game.Game.EnterScope())
        {
            game.Services.Effects.Register(TypeEffects.AddType(siege, CardType.Creature));
            game.Services.Effects.Register(PtEffects.AnimatedBasePt(siege, 2, 2, untilEndOfTurn: false));
            await game.Services.Zones.MoveCardsToAsync(
                [new(bears, ZoneType.Hand), new(siege, ZoneType.Graveyard), new(opponent, ZoneType.Graveyard),
                    new(piker, ZoneType.Exile), new(blank, ZoneType.Exile)],
                ResolutionContext.For(game.Alice, null, game.Context(), chosenTargets: null));
        }

        game.Services.Triggers.PendingCount.Should().Be(3);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Alice).QueueTargets([game.Carol]);
        game.Script(game.Alice).QueueTargets([game.Alice]);
        var aliceLife = game.Alice.LifeTotal;
        var bobLife = game.Bob.LifeTotal;
        var carolLife = game.Carol.LifeTotal;
        var damage = game.Record<DamageDealtEvent>();
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(aliceLife - 1);
        game.Bob.LifeTotal.Should().Be(bobLife - 1);
        game.Carol.LifeTotal.Should().Be(carolLife - 1);
        damage.Should().HaveCount(3).And.OnlyContain(hit => hit.SourceCard == siege && hit.Amount == 1);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy)]
    public async Task EnteringAsACopyChoosesAgainAndAnOverlayCannotUseTheOriginalChoice()
    {
        using var game = new TestGame(bob: new TestSeat(Deck: ["Mountain", "Forest"]));
        var original = await CastSiege(game, game.Alice, Dragons);
        game.Script(game.Bob).QueueFromPile(original);
        QueueAnchor(game, game.Bob, Khans);
        var copier = (Permanent)await game.EnterAsync(game.Bob, "Clever Impersonator");
        copier.GetEffectiveName().Should().Be(Siege);
        copier.ChoicesMade?.AnchorWord?.Word.Should().Be(EntryAnchor.Khans);
        var top = (Card)game.Bob.Zones.Library.GetCards().First();
        await BeginUpkeep(game, game.Bob);
        top.Zone.Should().Be(ZoneType.Exile);
        top.RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(game.Bob);

        CopyEffects.RegisterCopy(game.Services.Effects, original, copier, expiresAtEndOfTurn: true);
        var first = game.Place(game.Alice, "Grizzly Bears");
        game.Leave(first, ZoneType.Graveyard);
        game.Services.Triggers.PendingCount.Should().Be(0);
        game.Services.Effects.ExpireEndOfTurn();
        var second = game.Place(game.Alice, "Runeclaw Bear");
        game.Leave(second, ZoneType.Exile);
        game.Services.Triggers.PendingCount.Should().Be(1);
        var life = game.Bob.LifeTotal;
        game.Script(game.Alice).QueueTargets([game.Bob]);
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(life - 1);

        var oldObject = original.Ref;
        game.Leave(original, ZoneType.Hand);
        QueueAnchor(game, game.Alice, Khans);
        await game.EnterAsync(game.Alice, original);
        original.Ref.Should().NotBe(oldObject);
        original.ChoicesMade?.AnchorWord?.Word.Should().Be(EntryAnchor.Khans);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DragonsPlaysAtStrictSeatsAndAChosenTargetIsRechecked(int seats)
    {
        CardPlayability.RefusedIn([Siege], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        var seat = new TestSeat(Commanders: ["Lathliss, Dragon Queen"]);
        var extra = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra, format: GameFormat.Commander, playersGame: true);
        var you = game.Players[^1];
        var siege = await CastSiege(game, you, Dragons);
        var original = game.Place(you, "Grizzly Bears");
        var second = game.Place(you, "Goblin Piker");
        var target = (Permanent)game.Place(game.Alice, "Runeclaw Bear");
        game.Leave(original, ZoneType.Hand);
        game.Leave(second, ZoneType.Exile);
        game.Script(you).QueueTargets([target]);
        game.Script(you).QueueTargets([game.Alice]);
        using (game.Game.EnterScope())
        {
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(you,
                game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
        }
        var targetRef = target.Ref;
        game.Leave(target, ZoneType.Exile);
        await game.EnterAsync(game.Alice, target);
        target.Ref.Should().NotBe(targetRef);
        var damage = game.Record<DamageDealtEvent>();
        await game.ResolveAsync();
        damage.Should().ContainSingle().Which.Should().Match<DamageDealtEvent>(
            hit => hit.SourceCard == siege && hit.TargetPlayer == game.Alice && hit.Amount == 1);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement)]
    public async Task ReplacingKhansExileWithAnotherDestinationGrantsNoPermission()
    {
        var seat = new TestSeat(Deck: ["Forest"]);
        using var game = new TestGame(seat, seat);
        await CastSiege(game, game.Alice, Khans);
        var forest = (Card)game.Alice.Zones.Library.GetCards().Single();
        game.Services.Replacements.Register<ZoneMoveIntent>(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, forest) && move.ToZone == ZoneType.Exile,
            (move, _) => move with { ToZone = ZoneType.Graveyard }));
        await BeginUpkeep(game, game.Alice);
        forest.Zone.Should().Be(ZoneType.Graveyard);
        forest.RuntimeExileLandPlayAllowedPlayer.Should().BeNull();
        forest.RuntimeExileCastAllowedCaster.Should().BeNull();
    }

    [Fact]
    public async Task AChoiceFromARedirectedEntryDoesNotBelongToTheCardStillInHand()
    {
        using var game = new TestGame();
        var siege = (Permanent)game.Place(game.Alice, Siege, ZoneType.Hand);
        var answered = false;
        var redirect = true;
        game.Script(game.Alice).QueueChoice(options =>
        {
            answered = true;
            return [options.Single(option => option is EntryAnchor.Khans)];
        });
        game.Services.Replacements.Register<ZoneMoveIntent>(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => redirect && answered && move.Card == siege && move.ToZone == ZoneType.Battlefield,
            (move, _) => move with { ToZone = ZoneType.Hand }));

        var handObject = siege.Ref;
        await game.EnterAsync(game.Alice, siege);
        answered.Should().BeTrue();
        siege.Zone.Should().Be(ZoneType.Hand);
        siege.Ref.Should().Be(handObject);
        siege.ChoicesMade?.AnchorWord.Should().BeNull();

        redirect = false;
        QueueAnchor(game, game.Alice, Dragons);
        await game.EnterAsync(game.Alice, siege);
        siege.Zone.Should().Be(ZoneType.Battlefield);
        siege.Ref.Should().NotBe(handObject);
        siege.ChoicesMade?.AnchorWord?.Word.Should().Be(EntryAnchor.Dragons);
    }

    private static async Task<Permanent> CastSiege(TestGame game, Player player, string choice)
    {
        var source = (Permanent)game.Place(player, Siege, ZoneType.Hand);
        game.SetTurn(player);
        QueueAnchor(game, player, choice);
        game.AddMana(player, "3R");
        (await game.CastAsync(player, source)).Should().BeTrue();
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Battlefield);
        return source;
    }

    private static void QueueAnchor(TestGame game, Player player, string choice) =>
        game.Script(player).QueueChoice(options =>
        {
            options.Select(option => option.ToString()).Should().Equal(Khans, Dragons);
            return [options.Single(option => option.ToString() == choice)];
        });

    private static Task BeginUpkeep(TestGame game, Player player, int turn = 2)
    {
        game.SetTurn(player, StepStateType.Untap, turn);
        return game.BeginStepAsync(StepStateType.Upkeep);
    }
}
