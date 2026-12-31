using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Spells;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #350947752 — "Whenever you cast [a kind of] spell" beside the product's pairs (CR 601.2i, 603.3): when it goes on the stack,
/// what counts as a cast, and what the spell is as it is cast. The source gains its controller 1 life for each trigger.
/// </summary>
public sealed class YourCastTriggerRulesTests
{
    private const string Source = "Fixture Listener";

    private static Permanent Listener(TestGame game, Player owner, string kind)
    {
        var card = CardDefinition.Creature(Source, "", 2, 8)
            .WithAbility(TriggerProductGame.Frame($"Whenever you cast {kind} spell", "you gain 1 life"));
        return (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(card.Build(), owner));
    }

    private static Card Held(TestGame game, Player owner, CardDefinitionBuilder definition, ZoneType zone = ZoneType.Hand) =>
        (Card)game.Place(owner, (Card)DefinitionBuild.Build(definition.Build(), owner), zone);

    private static CardDefinitionBuilder Instant(string cost) =>
        CardDefinition.Instant("Fixture Trick", cost).WithKeyword("Flash")
            .WithSpell(new SpellDef(default, new EffectDef.GainLife(new QuantityDef.Fixed(0))));

    private static async Task<Card> Cast(TestGame game, Player player, Card card, params object[] targets)
    {
        game.AddMana(player, card.ManaCost);
        (await game.CastAsync(player, card, targets)).Should().BeTrue(card.Name + " is cast (CR 601.2)");
        return card;
    }

    private static async Task CastWith(TestGame game, Player player, Card card, Func<CastOption, bool> which, string mana)
    {
        var option = CastOptions.Candidates(player, game.Context(player))
            .Single(o => ReferenceEquals(o.Card, card) && which(o));
        game.AddMana(player, mana);
        (await game.ActAsync(player, new PriorityAction.CastSpell(card, [], AlternativeCost: option.Alternative, MdfcBackFace: option.BackFace))).Should().BeTrue();
    }

    private static TestGame New() => new(carol: new(), dave: new());

    private static async Task Gains(TestGame game, Player player, int times, int before = 20)
    {
        await game.ResolveAsync();
        player.LifeTotal.Should().Be(before + times);
    }

    // CR 603.3, 601.2i: the ability is put on the stack above the spell and resolves first.
    [Fact]
    public async Task TheAbilityIsAboveItsSpell_AndResolvesFirst()
    {
        using var game = New();
        Listener(game, game.Alice, "a creature");
        game.SetTurn(game.Alice);
        var bear = await Cast(game, game.Alice, Held(game, game.Alice, CardDefinition.Creature("Fixture Bear", "{G}", 2, 2)));
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);

        game.Services.Stack.Top.Should().NotBeOfType<Majik.Core.Spells.Spell>("the trigger is above the spell");
        bear.Zone.Should().Be(ZoneType.Stack);
        await Gains(game, game.Alice, 1);
        bear.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 113.7a: countering the spell does not counter the ability.
    [Fact]
    public async Task ACounteredSpell_StillTriggered()
    {
        using var game = New();
        Listener(game, game.Alice, "a creature");
        game.SetTurn(game.Alice);
        var bear = await Cast(game, game.Alice, Held(game, game.Alice, CardDefinition.Creature("Fixture Bear", "{G}", 2, 2)));
        var counter = (Card)game.Place(game.Bob, "Counterspell", ZoneType.Hand);
        game.AddMana(game.Bob, "UU");
        (await game.CastAsync(game.Bob, counter, game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>().Single())).Should().BeTrue();

        await Gains(game, game.Alice, 1);
        bear.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 707.10: a copy put on the stack is not cast.
    [Fact]
    public async Task ACopy_IsNotCast()
    {
        using var game = New();
        Listener(game, game.Alice, "an instant");
        game.SetTurn(game.Alice);
        await Cast(game, game.Alice, Held(game, game.Alice, Instant("{R}")));
        using (game.Game.EnterScope())
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>().Single(), game.Alice);

        await Gains(game, game.Alice, 1);
    }

    // CR 702.34a: a spell cast from the graveyard is cast.
    [Fact]
    public async Task AFlashbackCast_Triggers()
    {
        using var game = New();
        Listener(game, game.Alice, "an instant");
        game.SetTurn(game.Alice);
        var card = (Card)game.Place(game.Alice, "Think Twice", ZoneType.Graveyard);
        await CastWith(game, game.Alice, card, o => o.Alternative is FlashbackAlternativeCost, "2U");

        await Gains(game, game.Alice, 1);
    }

    // CR 702.85a: a cascaded spell is cast from exile without paying, so both casts count.
    [Fact]
    public async Task ACascadedSpell_Triggers()
    {
        using var game = New();
        Listener(game, game.Alice, "a");
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        var agent = (Card)game.Place(game.Alice, "Shardless Agent", ZoneType.Hand);
        game.Script(game.Alice).QueueYesNo(true);
        await Cast(game, game.Alice, agent);

        await Gains(game, game.Alice, 2);
    }

    // CR 702.35a: a card cast for its madness cost is cast from exile.
    [Fact]
    public async Task AMadnessCast_Triggers()
    {
        using var game = New();
        Listener(game, game.Alice, "a creature");
        game.SetTurn(game.Alice);
        var rootwalla = (Card)game.Place(game.Alice, "Blazing Rootwalla", ZoneType.Hand);
        Primitives.Fx.DiscardCard(game.Alice, rootwalla, wasCost: false);
        rootwalla.Zone.Should().Be(ZoneType.Exile);
        game.Script(game.Alice).QueueMode(0); // cast it for its madness cost
        await game.ResolveAsync();

        rootwalla.WasCastForMadnessCost.Should().BeTrue("CR 702.35a: it was cast from exile");
        await Gains(game, game.Alice, 1);
    }

    // CR 903.8: a commander cast from the command zone.
    [Fact]
    public async Task ACommanderFromTheCommandZone_Triggers()
    {
        using var game = new TestGame(format: GameFormat.Commander,
            alice: new(Commanders: ["Isamaru, Hound of Konda"]), bob: new(Commanders: ["Isamaru, Hound of Konda"]));
        Listener(game, game.Alice, "a legendary");
        game.SetTurn(game.Alice);
        var commander = game.CommandersOf(game.Alice)[0];
        commander.Zone.Should().Be(ZoneType.Command);
        await Cast(game, game.Alice, commander);

        await Gains(game, game.Alice, 1, 40);
    }

    // CR 709.4, 716.3b: the spell is the half that was cast. Fire is red and not blue; Ice is blue and not red.
    [Theory]
    [InlineData("a red", "split-left", 1)]
    [InlineData("a blue", "split-left", 0)]
    [InlineData("a blue", "split-right", 1)]
    [InlineData("a red", "split-right", 0)]
    public async Task ASplitSpell_HasTheCharacteristicsOfTheHalfCast(string kind, string half, int times)
    {
        using var game = New();
        Listener(game, game.Alice, kind);
        game.SetTurn(game.Alice);
        var card = (Card)game.Place(game.Alice, "Fire // Ice", ZoneType.Hand);
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([bears]);
        game.Script(game.Alice).QueueTargets([bears]);
        game.Place(game.Alice, "Forest", ZoneType.Library);
        await CastWith(game, game.Alice, card, o => o.Id == half, "1UR");

        await Gains(game, game.Alice, times);
    }

    // CR 700.6, 205.4: "legendary" and "historic" ask the supertype of every spell, a sorcery's too.
    [Theory]
    [InlineData("a legendary", true, 1)]
    [InlineData("a historic", true, 1)]
    [InlineData("a legendary", false, 0)]
    [InlineData("a historic", false, 0)]
    public async Task ALegendarySorcery_IsLegendaryAndHistoric(string kind, bool legendary, int times)
    {
        using var game = New();
        Listener(game, game.Alice, kind);
        game.SetTurn(game.Alice);
        var rite = CardDefinition.Sorcery("Fixture Rite", "{R}")
            .WithSpell(new SpellDef(default, new EffectDef.GainLife(new QuantityDef.Fixed(0))));
        if (legendary)
        {
            rite.WithSupertype(CardSupertype.Legendary);
            game.Place(game.Alice, "Isamaru, Hound of Konda");
        }
        await Cast(game, game.Alice, Held(game, game.Alice, rite));

        await Gains(game, game.Alice, times);
    }

    // CR 712.8b: a modal double-faced spell has the characteristics of the face cast: Birgi is a legendary red creature,
    // Harnfel a legendary red artifact.
    [Theory]
    [InlineData("a legendary", 1)]
    [InlineData("a historic", 1)]
    [InlineData("an artifact", 1)]
    [InlineData("a noncreature", 1)]
    [InlineData("a God", 0)]
    public async Task ABackFaceSpell_HasTheBackFacesCharacteristics(string kind, int times)
    {
        using var game = New();
        Listener(game, game.Alice, kind);
        game.SetTurn(game.Alice);
        var birgi = (Card)game.Place(game.Alice, "Birgi, God of Storytelling", ZoneType.Hand);
        await CastWith(game, game.Alice, birgi, o => o.Id == "back-face", "4R");

        await Gains(game, game.Alice, times);
    }

    // CR 716.3b: an Adventure spell has only the Adventure's characteristics.
    [Theory]
    [InlineData("an instant", 1)]
    [InlineData("a creature", 0)]
    public async Task AnAdventureSpell_IsNoCreatureSpell(string kind, int times)
    {
        using var game = New();
        Listener(game, game.Alice, kind);
        game.SetTurn(game.Alice);
        var borrower = (Card)game.Place(game.Alice, "Brazen Borrower", ZoneType.Hand);
        game.Script(game.Alice).QueueTargets([(Permanent)game.Place(game.Bob, "Grizzly Bears")]);
        await CastWith(game, game.Alice, borrower, o => o.Alternative is AdventureAlternativeCost, "1U");

        await Gains(game, game.Alice, times);
    }

    // CR 708.4: a face-down spell is a colorless creature spell with no name or subtype.
    [Theory]
    [InlineData("a colorless", 1)]
    [InlineData("a creature", 1)]
    [InlineData("a red", 0)]
    public async Task AFaceDownSpell_IsAColorlessCreatureSpell(string kind, int times)
    {
        using var game = New();
        Listener(game, game.Alice, kind);
        game.SetTurn(game.Alice);
        var morph = Held(game, game.Alice, CardDefinition.Creature("Fixture Lurker", "{R}{R}", 4, 3)
            .WithAbility(new FaceDownCastDef(FaceDownKind.Morph, new CostDef.Mana("{3}{R}"))));
        await CastWith(game, game.Alice, morph, o => o.Alternative is FaceDownCastCost, "3");

        await Gains(game, game.Alice, times);
    }

    // CR 613.1d, 613.1e: the colour and types an ability of the card sets are the spell's on the stack too.
    [Theory]
    [InlineData("a colorless", "Devoid", 1)]
    [InlineData("a blue", "Devoid", 0)]
    [InlineData("a Wizard", "Changeling", 1)]
    public async Task ACharacteristicChangedByAnEffect_Counts(string kind, string keyword, int times)
    {
        using var game = New();
        Listener(game, game.Alice, kind);
        game.SetTurn(game.Alice);
        await Cast(game, game.Alice, Held(game, game.Alice,
            CardDefinition.Creature("Fixture Shifter", "{1}{U}", 1, 1).WithKeyword(keyword)));

        await Gains(game, game.Alice, times);
    }

    // CR 113.6: the source works on the battlefield only, so its own casting is not seen.
    [Fact]
    public async Task TheSourceBeingCast_DoesNotSeeItself()
    {
        using var game = New();
        game.SetTurn(game.Alice);
        var card = Held(game, game.Alice, CardDefinition.Creature(Source, "{G}", 2, 8)
            .WithAbility(TriggerProductGame.Frame("Whenever you cast a creature spell", "you gain 1 life")));
        await Cast(game, game.Alice, card);

        await Gains(game, game.Alice, 0);
    }

    // CR 603.3a: a waiting ability stays its controller's; the source's new controller has the next one.
    [Fact]
    public async Task ASourceStolenWithItsAbilityOnTheStack_KeepsThatOne_AndTheNewControllerHasTheNext()
    {
        using var game = New();
        var source = Listener(game, game.Alice, "an instant");
        game.SetTurn(game.Alice);
        await Cast(game, game.Alice, Held(game, game.Alice, Instant("{R}")));
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));

        await Cast(game, game.Alice, Held(game, game.Alice, Instant("{R}")));
        await Cast(game, game.Bob, Held(game, game.Bob, Instant("{R}")));
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(21, "the first ability is hers and her next spell is not seen");
        game.Bob.LifeTotal.Should().Be(21);
    }

    // CR 113.7a, 400.7: the source leaving does not stop the ability.
    [Fact]
    public async Task ASourceThatLeft_StillResolvesItsAbility()
    {
        using var game = New();
        var source = Listener(game, game.Alice, "an instant");
        game.SetTurn(game.Alice);
        await Cast(game, game.Alice, Held(game, game.Alice, Instant("{R}")));
        game.Leave(source, ZoneType.Exile);

        await Gains(game, game.Alice, 1);
    }

    // CR 603.3b: two sources of one player trigger once each, and so does a copy of a source (CR 707.2).
    [Fact]
    public async Task TwoSources_TriggerOnceEach()
    {
        using var game = New();
        Listener(game, game.Alice, "an instant");
        var second = Listener(game, game.Alice, "an instant");
        using (game.Game.EnterScope())
            Majik.Core.Tokens.TokenFactory.CreateCopies(second, game.Alice, 1, game.Services.Zones);
        game.SetTurn(game.Alice);
        await Cast(game, game.Alice, Held(game, game.Alice, Instant("{R}")));

        await Gains(game, game.Alice, 3);
    }

    // CR 601.2i, 603.3b: two players with a source, each casting in turn, have one ability each and no other.
    [Fact]
    public async Task ASourceOfEachOfTwoPlayers_SeesOnlyItsControllersSpells()
    {
        using var game = New();
        Listener(game, game.Alice, "an instant");
        Listener(game, game.Carol, "an instant");
        game.SetTurn(game.Alice);
        await Cast(game, game.Alice, Held(game, game.Alice, Instant("{R}")));
        await Cast(game, game.Carol, Held(game, game.Carol, Instant("{R}")));
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(21);
        game.Carol.LifeTotal.Should().Be(21);
        game.Bob.LifeTotal.Should().Be(20);
    }

    // CR 800.4a: a caster who leaves with the ability waiting leaves nothing behind.
    [Fact]
    public async Task ACasterWhoLeavesTheGame_LeavesNoAbility()
    {
        using var game = New();
        Listener(game, game.Bob, "an instant");
        game.SetTurn(game.Alice);
        await Cast(game, game.Bob, Held(game, game.Bob, Instant("{R}")));
        _ = game.Game.ConcedeWhenNextChecked(game.Bob);
        await game.ResolveAsync();

        game.Services.Stack.Count.Should().Be(0);
        game.Services.Triggers.PendingCount.Should().Be(0);
        game.Bob.LifeTotal.Should().Be(20);
    }

    // The search's copy of the game carries the ability, waiting or stacked (CR 603.2, 603.3a).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyOfTheGame_CarriesTheAbility(bool stacked)
    {
        using var game = New();
        Listener(game, game.Alice, "a");
        game.SetTurn(game.Alice);
        await Cast(game, game.Alice, Held(game, game.Alice, Instant("{R}")));
        if (stacked)
            using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);

        var fork = Majik.Core.Simulation.SandboxGame.From(game.Players, new Majik.Core.Random.GameRandom(1),
            _ => new ScriptedAgent { PlainAnswers = true }, liveStack: game.Services.Stack,
            liveTurnState: game.Services.TurnState, cardRepo: Majik.Core.CardData.EmbeddedCardRepository.Shared);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);

        fork.State.Players[0].LifeTotal.Should().Be(21);
        game.Alice.LifeTotal.Should().Be(20);
    }

    // CR 702.108a, 702.15b: both printed lines of Seeker of the Way, in one game. The kit has no game for prowess yet.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SeekerOfTheWay_GrowsAndGainsLifelink_OnYourNoncreatureSpellsOnly(int seats)
    {
        using var game = seats == 2 ? new TestGame() : New();
        var seeker = (Creature)game.Place(game.Alice, "Seeker of the Way");
        game.SetTurn(game.Alice);
        await Cast(game, game.Alice, Held(game, game.Alice, CardDefinition.Creature("Fixture Bear", "{G}", 2, 2)));
        await game.ResolveAsync();
        game.Services.Effects.Compute(seeker).Power.Should().Be(2, "a creature spell is neither line's");

        await Cast(game, game.Alice, Held(game, game.Alice, Instant("{R}")));
        await game.ResolveAsync();
        game.Services.Effects.Compute(seeker).Power.Should().Be(3);
        game.Services.Effects.Compute(seeker).Toughness.Should().Be(3);
        game.Services.Effects.Compute(seeker).Keywords.Should().Contain("Lifelink");

        seeker.ClearSummoningSickness();
        foreach (var seat in game.Players) game.Place(seat, "Plains", ZoneType.Library);
        var bobAt = -1;
        game.Script(game.Alice).QueuePriorityAt(Majik.Core.StateMachine.StepStateType.PostCombatMain, _ =>
        {
            bobAt = game.Bob.LifeTotal;
            return PriorityAction.Pass;
        });
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(seeker, game.Bob)]));
        await game.RunTurnAsync(game.Alice);

        bobAt.Should().Be(17);
        game.Alice.LifeTotal.Should().Be(23, "lifelink");
        game.Services.Effects.Compute(seeker).Power.Should().Be(2, "until end of turn");
        game.Services.Effects.Compute(seeker).Keywords.Should().NotContain("Lifelink");
    }
}
