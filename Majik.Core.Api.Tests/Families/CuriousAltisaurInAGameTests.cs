using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 510.2 and 603.2c: each Dinosaur's actual combat hit on a player has its own firing.</summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed class CuriousAltisaurInAGameTests
{
    internal const string Altisaur = "Curious Altisaur";
    private const string Family = "line.triggered";
    private const string Partition = TriggeredLineFamily.SubtypeCombatHitDraw;

    internal static CardSubtype SubtypeOf(string line)
    {
        const string lead = "Whenever ";
        const string tail = " you control deals combat damage to a player, draw a card.";
        var subject = line.AsSpan(lead.Length, line.Length - lead.Length - tail.Length);
        return Enum.Parse<CardSubtype>(subject[(subject.IndexOf(' ') + 1)..]);
    }

    internal static Task Baseline(TestGame game, CardSubtype subtype, TriggeredAbilityDef? frame)
    {
        var definition = CardDefinition.Creature("Fixture Bearer", "", 2, 5).WithSubtypes(subtype);
        if (frame is not null) definition.WithAbility(frame);
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
        return PlayHits(game, game.Alice, game.Bob, source, subtype);
    }

    internal static Task PlayHits(TestGame game, Player you, Player foe, Permanent source, CardSubtype subtype)
    {
        var gainsSubtype = (Permanent)game.Place(you, "Grizzly Bears");
        var dealer = CardDefinition.Creature("Fixture Dealer", "", 2, 2).WithSubtypes(subtype).Build();
        var losesSubtype = (Permanent)game.Place(you, DefinitionBuild.Build(dealer, you));
        game.Services.Effects.Register(TypeEffects.AddSubtype(gainsSubtype, subtype));
        game.Services.Effects.Register(TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(losesSubtype));
        return VerifyHits(game, you, source,
            [new(source, foe), new(gainsSubtype, foe), new(losesSubtype, foe)], [source, gainsSubtype]);
    }

    [Theory]
    [InlineData(Altisaur, CardSubtype.Dinosaur)]
    [InlineData("Ezio, Blade of Vengeance", CardSubtype.Assassin)]
    [InlineData("Seafloor Oracle", CardSubtype.Merfolk)]
    public async Task EachNamedCardUsesItsOwnPrintedSubtype(string name, CardSubtype subtype)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var bearer = (Permanent)game.Place(game.Alice, name);
        bearer.HasEffectiveKeyword("Deathtouch").Should().Be(name == "Ezio, Blade of Vengeance");
        await PlayHits(game, game.Alice, game.Bob, bearer, subtype);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStrictCommanderGameCastsTheWholeCardAndDrawsForEachDinosaur(int seats)
    {
        const string commander = "Ghalta, Primal Hunger";
        var repo = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([Altisaur], repo, seats).Should().BeEmpty();
        DeckCheck.Problems([new(commander, 1, IsCommander: true), new(Altisaur, 1), new("Forest", 98)],
            [], GameFormat.Commander, repo, seats).Should().BeEmpty();

        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library, Commanders: [commander]),
            bob: new(Deck: ScenarioKit.Library, Commanders: ["Lathliss, Dragon Queen"]),
            carol: seats == 4 ? new(Deck: ScenarioKit.Library, Commanders: ["Tasigur, the Golden Fang"]) : null,
            dave: seats == 4 ? new(Deck: ScenarioKit.Library, Commanders: ["Aurelia, the Warleader"]) : null,
            format: GameFormat.Commander, playersGame: true);
        var source = (Permanent)await ScenarioKit.Cast(game, game.Alice, Altisaur, "3G");
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Battlefield);
        source.HasEffectiveKeyword("Reach").Should().BeTrue();
        source.HasEffectiveKeyword("Vigilance").Should().BeTrue();
        var changeling = (Permanent)game.Place(game.Alice, "Universal Automaton");

        await VerifyHits(game, game.Alice, source,
            [new(source, game.Players[^1]), new(changeling, game.Players[^1])], [source, changeling]);

        source.IsTapped.Should().BeFalse("vigilance kept the attacking Altisaur untapped");
        changeling.IsTapped.Should().BeTrue();
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public async Task AThirdSeatsDinosaursCanHitBothOtherPlayersInTheSameCombat()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var table = Table.Of(game);
        var source = table.Put(Altisaur);
        var changeling = (Permanent)game.Place(table.You, "Universal Automaton");
        var defenders = game.Players.Where(player => player != table.You).ToArray();

        await VerifyHits(game, table.You, source,
            [new(source, defenders[0]), new(changeling, defenders[1])], [source, changeling]);

        defenders.Select(seat => seat.LifeTotal).Should().Equal(18, 19);
        defenders.Should().OnlyContain(seat => seat.Zones.Hand.Count == 0);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public async Task ControlAtDamageDeterminesWhoDrawsEvenIfBothCardsChangeHandsBeforeResolution()
    {
        using var game = Table.New(Variant.ControlChange, ScenarioKit.Library, atLeast: 3);
        var table = Table.Of(game);
        var source = table.Put(Altisaur);
        var dealer = ScenarioKit.Steal(game, game.Bob, game.Alice, "Ranging Raptors");

        await VerifyHits(game, game.Alice, source, [new(dealer, game.Carol)], [dealer], () =>
        {
            game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
            game.Services.Effects.Register(ControlEffects.Gain(dealer, game.Carol));
        });

        source.Controller.Should().BeSameAs(game.Bob);
        dealer.Controller.Should().BeSameAs(game.Carol);
        game.Bob.Zones.Hand.Count.Should().Be(0);
        game.Carol.Zones.Hand.Count.Should().Be(0);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task ACopyFiresForItselfWhileTheOpponentRetainsTheOriginal()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var original = (Permanent)game.Place(game.Bob, Altisaur);
        var copy = TokenFactory.CreateCopies(original, game.Carol, zones: game.Services.Zones).Single();

        await VerifyHits(game, game.Carol, copy, [new(copy, game.Alice)], [copy]);
        game.Bob.Zones.Hand.Count.Should().Be(0);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task AHitStillDrawsAfterTheSourceAndDealerLeave()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = (Permanent)game.Place(game.Alice, Altisaur);
        var dealer = (Permanent)game.Place(game.Alice, "Universal Automaton");
        var oldDealer = dealer.Ref;

        await VerifyHits(game, game.Alice, source, [new(dealer, game.Bob)], [dealer], () =>
        {
            game.Leave(source, ZoneType.Graveyard);
            game.Leave(dealer, ZoneType.Exile);
        });

        source.Zone.Should().Be(ZoneType.Graveyard);
        dealer.Ref.Should().NotBe(oldDealer);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task PreventedDamageDoesNotFireWhileAnotherHitStillDraws()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var source = (Permanent)game.Place(game.Alice, Altisaur);
        var unprevented = (Permanent)game.Place(game.Alice, "Universal Automaton");
        var shield = (Permanent)game.Place(game.Bob, "Sol Ring");
        game.Services.Replacements.Register(new PreventAllDamageToPlayerShield(shield));

        await VerifyHits(game, game.Alice, source,
            [new(source, game.Bob), new(unprevented, game.Carol)], [unprevented]);

        game.Bob.LifeTotal.Should().Be(20);
        game.Carol.LifeTotal.Should().Be(19);
    }

    [Fact]
    public async Task TheGroupedTriggerStillFiresOnceForTheSameTwoHits()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = (Permanent)game.Place(game.Alice, Altisaur);
        var changeling = (Permanent)game.Place(game.Alice, "Universal Automaton");
        var grouped = CardDefinition.Enchantment("Grouped Hit Fixture", "")
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.YourCreaturesHitAPlayer(ObjectFilter.Is(CardType.Creature)),
                new EffectDef.GainLife(QuantityDef.Of(3)))).Build();
        game.Place(game.Alice, DefinitionBuild.Build(grouped, game.Alice));

        await VerifyHits(game, game.Alice, source, [new(source, game.Bob), new(changeling, game.Bob)], [source, changeling]);

        game.Alice.LifeTotal.Should().Be(23);
    }

    [Fact]
    public async Task DamageFromAnOpponentsDinosaurDoesNotDrawForTheAltisaurController()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var source = (Permanent)game.Place(game.Alice, Altisaur);
        var opponent = (Permanent)game.Place(game.Bob, "Ranging Raptors");

        await VerifyHits(game, game.Bob, source, [new(opponent, game.Carol)], []);
        game.Carol.LifeTotal.Should().Be(18);
    }

    [Fact]
    public async Task ReachBlocksAFlyerAndNeitherCreatureDamageNorNoncombatPlayerDamageFires()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = (Permanent)game.Place(game.Alice, Altisaur);
        var flyer = (Permanent)game.Place(game.Bob, "Wind Drake");
        using (game.Game.EnterScope())
            DamageFunnel.Deal(game.Bob, 1, source, events: game.Services.EventBus).Should().Be(1);
        game.Services.Triggers.QueuedSince(0).Should().BeEmpty();

        game.Script(game.Alice).QueueBlockers(new BlockPlan([new(source, flyer)]));
        var combat = game.Record<CombatDamageDealtEvent>();
        await VerifyHits(game, game.Bob, source, [new(flyer, game.Alice)], []);

        combat.Should().ContainSingle(hit => hit.Source == source && hit.Target == flyer);
        game.Alice.LifeTotal.Should().Be(20);
        game.Bob.LifeTotal.Should().Be(19);
    }

    private static async Task VerifyHits(TestGame game, Player active, Permanent source, AttackerDeclaration[] attacks,
        IReadOnlyList<Permanent> matching, Action? respond = null)
    {
        var you = source.Controller!;
        var hand = you.Zones.Hand.Count;
        var matched = matching.Select(dealer => dealer.Ref).ToArray();
        foreach (var attack in attacks) attack.Attacker.ClearSummoningSickness();
        game.Script(active).QueueAttackers(new CombatPlan(attacks));
        var sawCombat = false;
        game.Script(active).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            sawCombat = true;
            var firings = game.Services.Stack.GetAll().OfType<TriggeredAbility>()
                .Where(firing => ReferenceEquals(firing.Source, source)).ToArray();
            firings.Select(firing => firing.TriggeringObject!.Object).Should().BeEquivalentTo(matched);
            foreach (var firing in firings)
            {
                firing.ControllerWhenTriggered.Should().BeSameAs(you);
                firing.SourceObject.Should().Be(source.Ref);
            }
            respond?.Invoke();
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(active);

        sawCombat.Should().BeTrue();
        var turnDraw = ReferenceEquals(you, active) ? 1 : 0;
        you.Zones.Hand.Count.Should().Be(hand + turnDraw + matching.Count);
    }
}
