using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class EtaliFreeCastsInAGameTests
{
    private const string Etali = "Etali, Primal Storm";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = AttackExileEachFreeCastsPartition.Name;

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public async Task ARealAttackCastsTheOpponentsSpellsInTheAttackersChosenOrder()
    {
        using var game = new TestGame(carol: new());
        var attacker = (Permanent)game.Place(game.Alice, Etali);
        var drawn = game.Place(game.Alice, "Mountain", ZoneType.Library);
        var aliceTop = game.Place(game.Alice, "Forest", ZoneType.Library);
        var bobTop = game.Place(game.Bob, "Grizzly Bears", ZoneType.Library);
        var carolTop = game.Place(game.Carol, "Hill Giant", ZoneType.Library);
        var casts = game.Record<SpellCastEvent>();
        var moves = game.Record<CardMovedEvent>();
        var reveals = game.Record<CardRevealedEvent>();
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        script.QueueChoice(cards =>
        {
            aliceTop.Zone.Should().Be(ZoneType.Exile);
            bobTop.Zone.Should().Be(ZoneType.Exile);
            carolTop.Zone.Should().Be(ZoneType.Exile);
            return [cards.Single(card => ReferenceEquals(card, carolTop))];
        });
        script.QueueChoice(cards => [cards.Single(card => ReferenceEquals(card, bobTop))]);

        await game.RunTurnAsync(game.Alice);

        casts.Select(cast => cast.Spell.Card).Should().Equal(carolTop, bobTop);
        casts.Should().OnlyContain(cast => cast.Spell.Controller == game.Alice && ((Spell)cast.Spell).ManaSpent.Total == 0);
        drawn.Zone.Should().Be(ZoneType.Hand);
        var exile = moves.Where(move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Exile).ToArray();
        exile.Select(move => move.Card).Should().BeEquivalentTo([aliceTop, bobTop, carolTop]);
        exile[0].Simultaneous.Should().NotBeNull();
        exile.Should().OnlyContain(move => move.Simultaneous == exile[0].Simultaneous);
        reveals.Should().BeEmpty();
        aliceTop.Zone.Should().Be(ZoneType.Exile);
        bobTop.Owner.Should().BeSameAs(game.Bob);
        carolTop.Owner.Should().BeSameAs(game.Carol);
        bobTop.Controller.Should().BeSameAs(game.Alice);
        carolTop.Controller.Should().BeSameAs(game.Alice);
    }

    [Fact]
    public async Task CastingAnOpponentsBackFacePreservesThePhysicalCardsOwner()
    {
        using var game = new TestGame();
        var attacker = (Permanent)game.Place(game.Alice, Etali);
        var birgi = PutOnTop(game, game.Bob, "Birgi, God of Storytelling");
        SetupAttack(game, game.Alice, game.Bob, attacker);
        var script = game.Script(game.Alice);
        script.QueueChoice(cards => [Assert.Single(cards)]);
        script.QueueMode(1);
        var casts = game.Record<SpellCastEvent>();

        await game.RunTurnAsync(game.Alice);

        var harnfel = Assert.Single(game.Alice.Zones.Battlefield.CardsView, c => c.Name == "Harnfel, Horn of Bounty");
        Assert.Same(harnfel, Assert.Single(casts).Spell.Card);
        harnfel.Owner.Should().BeSameAs(game.Bob);
        harnfel.Controller.Should().BeSameAs(game.Alice);
        game.Bob.Zones.Exile.CardsView.Should().NotContain(harnfel);
        game.Leave(harnfel, ZoneType.Graveyard);
        game.Bob.Zones.Graveyard.CardsView.Should().Contain(birgi);
        game.Alice.Zones.Graveyard.CardsView.Should().NotContain(birgi);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheAdmittedCardCastsAHighValueOpponentsSpellAtEitherTableSize(int seats)
    {
        CardPlayability.RefusedIn([Etali], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null, playersGame: true);
        foreach (var player in game.Players.Skip(1).SkipLast(1)) PutOnTop(game, player, "Forest");
        await VerifyAttack(game, game.Alice, game.Players[^1], (Permanent)game.Place(game.Alice, Etali));
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public async Task ChangingControlAfterDeclarationDoesNotChangeTheCaster()
    {
        using var game = new TestGame();
        var attacker = (Permanent)game.Place(game.Alice, Etali);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.Services.Effects.Register(ControlEffects.Gain(attacker, game.Bob));
            return new PriorityAction.PassAction();
        });
        await VerifyAttack(game, game.Alice, game.Bob, attacker);
        attacker.Controller.Should().BeSameAs(game.Bob);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task RemovingTheAttackerLeavesTheTriggerAndItsCastIntact()
    {
        using var game = new TestGame();
        var attacker = (Permanent)game.Place(game.Alice, Etali);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.Leave(attacker, ZoneType.Graveyard);
            return new PriorityAction.PassAction();
        });
        await VerifyAttack(game, game.Alice, game.Bob, attacker);
        attacker.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task ATokenCopyCanCastFromItsOwnAttack()
    {
        using var game = new TestGame();
        var original = (Permanent)game.Place(game.Bob, Etali);
        var copy = Assert.Single(TokenFactory.CreateCopies(original, game.Alice));
        copy.ClearSummoningSickness();
        await VerifyAttack(game, game.Alice, game.Bob, copy);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task ARedirectedCardAndAnOlderExileObjectAreOutsideTheCastCohort()
    {
        using var game = new TestGame(carol: new());
        var attacker = (Permanent)game.Place(game.Alice, Etali);
        var redirected = game.Place(game.Carol, "Hill Giant", ZoneType.Library);
        var older = game.Place(game.Bob, "Grizzly Bears", ZoneType.Exile);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == redirected && move.ToZone == ZoneType.Exile,
            (move, _) => move with { ToZone = ZoneType.Graveyard }, oneShot: true));
        await VerifyAttack(game, game.Alice, game.Bob, attacker);
        redirected.Zone.Should().Be(ZoneType.Graveyard);
        older.Zone.Should().Be(ZoneType.Exile);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFreeCastStillRequiresTheTax(bool canPay)
    {
        using var game = new TestGame();
        var attacker = (Permanent)game.Place(game.Alice, Etali);
        game.Place(game.Bob, "Sphere of Resistance");
        if (canPay) game.Place(game.Alice, "Mountain");
        SetupAttack(game, game.Alice, game.Bob, attacker);
        var hit = PutOnTop(game, game.Bob, "Grizzly Bears");
        var casts = game.Record<SpellCastEvent>();
        var offers = 0;
        game.Script(game.Alice).QueueChoice(cards => { offers++; return [Assert.Single(cards)]; });
        await game.RunTurnAsync(game.Alice);

        offers.Should().Be(canPay ? 1 : 0);
        hit.Zone.Should().Be(canPay ? ZoneType.Battlefield : ZoneType.Exile);
        if (canPay) Assert.IsType<Spell>(Assert.Single(casts).Spell).ManaSpent.Total.Should().Be(1);
        else casts.Should().BeEmpty();
    }

    [Fact]
    public async Task TheAttackCastAndItsApnapTriggersResolveBeforeFirstStrike()
    {
        using var game = new TestGame(carol: new(), dave: new());
        foreach (var player in game.Players) game.Place(player, "Soul Warden");
        var attacker = (Permanent)game.Place(game.Carol, Etali);
        var knight = (Permanent)game.Place(game.Carol, "Youthful Knight");
        var dave = game.Players[3];
        PutOnTop(game, game.Carol, "Forest");
        PutOnTop(game, game.Carol, "Mountain");
        var hit = PutOnTop(game, game.Bob, "Hill Giant");
        PutOnTop(game, game.Alice, "Forest");
        dave.Zones.Library.CardsView.Should().BeEmpty();
        var script = game.Script(game.Carol);
        script.QueueAttackers(new CombatPlan([new(attacker, game.Bob), new(knight, dave)]));
        script.QueueChoice(cards => [Assert.Single(cards)]);
        var casts = game.Record<SpellCastEvent>();
        var stack = game.Record<StackObjectAddedEvent>();
        var resolved = game.Record<StackObjectResolvedEvent>();
        var firstStrike = false;
        game.Services.EventBus.Subscribe<CombatDamageDealtEvent>(damage =>
        {
            if (!damage.IsFirstStrike) return;
            firstStrike = true;
            hit.Zone.Should().Be(ZoneType.Battlefield);
            resolved.Select(e => e.StackObject.Controller)
                .Should().Equal(game.Carol, game.Carol, game.Bob, game.Alice, dave, game.Carol);
        });

        await game.RunTurnAsync(game.Carol);

        firstStrike.Should().BeTrue();
        Assert.Single(casts).Spell.Controller.Should().BeSameAs(game.Carol);
        stack.Select(e => e.StackObject.Controller)
            .Should().Equal(game.Carol, game.Carol, game.Carol, dave, game.Alice, game.Bob);
        hit.Owner.Should().BeSameAs(game.Bob);
    }

    [Fact]
    public async Task DecliningLeavesNoPermissionWhenTheControllerNextHasPriority()
    {
        using var game = new TestGame();
        var attacker = (Permanent)game.Place(game.Alice, Etali);
        SetupAttack(game, game.Alice, game.Bob, attacker);
        var hit = PutOnTop(game, game.Bob, "Grizzly Bears");
        var decisions = new List<Player>();
        game.Services.Decisions.Decided += e =>
        {
            if (e.Decision.Context.Reason == DecisionReason.CastOffer) decisions.Add(e.Decision.For);
        };
        game.Script(game.Alice).QueueChoice(_ => []);
        var casts = game.Record<SpellCastEvent>();

        await game.RunTurnAsync(game.Alice);

        decisions.Should().Equal(game.Alice);
        casts.Should().BeEmpty();
        hit.Zone.Should().Be(ZoneType.Exile);
        game.Alice.Zones.Exile.CardsView.Should().ContainSingle(card => card.Name == "Forest");
        PlayPermissions.Casts(game.Alice, game.Players, game.Alice, game.Context().TurnNumber)
            .Should().NotContain(offer => offer.Card == hit);
    }

    [Fact]
    public async Task ACardThatLeavesAndReentersExileCannotBeCastFromTheOldOffer()
    {
        using var game = new TestGame();
        var attacker = (Permanent)game.Place(game.Alice, Etali);
        SetupAttack(game, game.Alice, game.Bob, attacker);
        var hit = PutOnTop(game, game.Bob, "Grizzly Bears");
        var casts = game.Record<SpellCastEvent>();
        game.Script(game.Alice).QueueChoice(cards =>
        {
            var held = hit.Ref;
            game.Services.Zones.MoveCard(hit, ZoneType.Exile, ZoneType.Graveyard);
            game.Services.Zones.MoveCard(hit, ZoneType.Graveyard, ZoneType.Exile);
            hit.Ref.Should().NotBe(held);
            return [Assert.Single(cards)];
        });

        await game.RunTurnAsync(game.Alice);
        casts.Should().BeEmpty();
        hit.Zone.Should().Be(ZoneType.Exile);
    }

    internal static Task Baseline(TestGame game, TriggeredAbilityDef? frame)
    {
        var definition = CardDefinition.Creature("Attack fixture", "", 6, 6);
        if (frame is not null) definition.WithAbility(frame);
        return VerifyAttack(game, game.Alice, game.Bob,
            (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice)));
    }

    internal static async Task VerifyAttack(TestGame game, Player caster, Player foe, Permanent attacker)
    {
        var hit = (Card)DefinitionBuild.Build(CardDefinition.Creature("Fixture twelve", "{12}", 3, 3).Build(), foe);
        PutOnTop(game, foe, hit);
        SetupAttack(game, caster, foe, attacker);
        var offers = 0;
        game.Script(caster).QueueChoice(cards =>
        {
            offers++;
            cards.Should().Equal([hit]);
            return [hit];
        });
        var casts = game.Record<SpellCastEvent>();
        await game.RunTurnAsync(caster);
        offers.Should().Be(1);
        Assert.IsType<Spell>(Assert.Single(casts).Spell).ManaSpent.Total.Should().Be(0);
        hit.Zone.Should().Be(ZoneType.Battlefield);
        hit.Owner.Should().BeSameAs(foe);
        hit.Controller.Should().BeSameAs(caster);
    }

    private static void SetupAttack(TestGame game, Player caster, Player foe, Permanent attacker)
    {
        PutOnTop(game, caster, "Forest");
        PutOnTop(game, caster, "Mountain");
        game.Script(caster).QueueAttackers(new CombatPlan([new(attacker, foe)]));
    }

    private static Card PutOnTop(TestGame game, Player player, string name) =>
        PutOnTop(game, player, (Card)game.Game.CreateCard(player, name));

    private static Card PutOnTop(TestGame game, Player player, Card card)
    {
        game.Place(player, card, ZoneType.Library);
        player.Zones.Library.RemoveCard(card);
        player.Zones.Library.InsertCardAt(0, card);
        return card;
    }
}
