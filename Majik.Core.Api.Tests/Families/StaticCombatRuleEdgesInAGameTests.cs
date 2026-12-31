using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The edges of a static rule about attacking and blocking: which seat is counted, when the question is
/// asked, what a requirement gives way to, and what a hypothetical read may leave behind.</summary>
[OwnCardRows("a restriction against several requirements at once, and the words of a refusal")]
public sealed class StaticCombatRuleEdgesInAGameTests
{
    // CR 508.5, 702.26b. Each seat's lands are counted for attacks at that seat and at its planeswalkers.
    [Fact]
    public void EachSeatsLandsDecideTheAttacksAtItAndItsPlaneswalkers()
    {
        using var game = Four();
        var dave = game.Players[3];
        var hound = Put(game, game.Alice, "Monstrous Hound");
        foreach (var player in new[] { game.Alice, game.Alice, game.Bob, game.Bob, game.Carol }) Put(game, player, "Forest");
        for (var i = 0; i < 3; i++) Put(game, game.Carol, "Grizzly Bears");
        var bobsWalker = Put(game, game.Bob, "Jace Beleren");
        var carolsWalker = Put(game, game.Carol, "Jace Beleren");
        Assert.Equal(new object[] { game.Carol, carolsWalker, dave }.ToHashSet(), Offer(game, game.Alice).DefendersFor(hound).ToHashSet());
        Assert.NotNull(Offer(game, game.Alice).Check(new([new(hound, bobsWalker)])));
        Assert.Null(Offer(game, game.Alice).Check(new([new(hound, carolsWalker)])));

        // A land that is also a creature is a land. A phased-out one isn't there.
        var arbor = Put(game, game.Carol, "Dryad Arbor");
        Assert.DoesNotContain(game.Carol, Offer(game, game.Alice).DefendersFor(hound));
        arbor.SetPhasedStatus(new(game.Carol.Id));
        Assert.Contains(game.Carol, Offer(game, game.Alice).DefendersFor(hound));
        arbor.SetPhasedStatus(null);
        Assert.DoesNotContain(game.Carol, Offer(game, game.Alice).DefendersFor(hound));
        game.Leave(arbor, ZoneType.Graveyard);

        // Under a new controller the Hound compares that player's lands, for attacks and for blocks.
        hound.ChangeController(game.Carol);
        hound.ClearSummoningSickness();
        Assert.DoesNotContain(game.Alice, Offer(game, game.Carol).DefendersFor(hound));
        Assert.Contains(dave, Offer(game, game.Carol).DefendersFor(hound));
        Assert.False(MayBlock(game, hound, Put(game, game.Alice, "Hill Giant")));
        Assert.True(MayBlock(game, hound, Put(game, dave, "Hill Giant")));
    }

    // CR 506.4a, 508.1c. The rule is asked at the declaration only, and asked anew in the next combat.
    [Fact]
    public async Task ADeclaredAttackStandsAndTheNextCombatAsksAgain()
    {
        using var game = Four();
        var goon = Put(game, game.Alice, "Goblin Goon");
        Permanent[] helpers = [Put(game, game.Alice, "Grizzly Bears"), Put(game, game.Alice, "Mogg Toady")];
        Put(game, game.Bob, "Grizzly Bears");
        Put(game, game.Bob, "Grizzly Bears");
        game.Place(game.Alice, "Forest", ZoneType.Library);
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(goon, game.Bob)]));
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            foreach (var helper in helpers) game.Leave(helper, ZoneType.Graveyard);
            Assert.True(game.Game.Combat!.IsAttacking(goon));
            Assert.DoesNotContain(game.Bob, Offer(game, game.Alice).DefendersFor(goon));
            AdditionalCombatRegistryProvider.Current.EnqueueAdditional();
            return PriorityAction.Pass;
        });
        IReadOnlyList<object>? second = null;
        script.QueuePriorityAt(StepStateType.BeginningOfCombat, _ => PriorityAction.Pass);
        script.QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
        {
            goon.Untap();
            second = Offer(game, game.Alice).DefendersFor(goon);
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(14, game.Bob.LifeTotal);
        Assert.NotNull(second);
        Assert.DoesNotContain(game.Bob, second);
        Assert.Contains(game.Carol, second);
    }

    // CR 508.1d. No requirement, however many there are, beats a restriction.
    [Theory]
    [InlineData("Moat")]
    [InlineData("Magus of the Moat")]
    [InlineData("Peacekeeper")]
    public void ARestrictionBeatsEveryRequirement(string restriction)
    {
        using var game = Four();
        Put(game, game.Bob, restriction);
        Put(game, game.Bob, "Avatar of Slaughter");
        Put(game, game.Alice, "Hellraiser Goblin");
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var angel = Put(game, game.Alice, "Serra Angel");
        Put(game, game.Alice, "Tormentor's Trident").AttachTo(bears);
        var offer = Offer(game, game.Alice);
        Assert.DoesNotContain(bears, offer.MustAttack);
        Assert.Equal(restriction == "Peacekeeper" ? [] : [angel], offer.Eligible);
        Assert.Equal(offer.Eligible, offer.MustAttack);
        Assert.Equal(restriction == "Peacekeeper", offer.Check(CombatPlan.None) is null);
        Assert.Equal(5, bears.GetEffectivePower());
    }

    // CR 708.2, 706.10, 601.2i. A countered historic spell was cast. A face-down one wasn't historic, and a copy wasn't cast.
    [Fact]
    public async Task ACounteredHistoricSpellCountsButAFaceDownLegendDoesNot()
    {
        using var game = Four();
        var runner = Put(game, game.Alice, "Relic Runner");
        var blocker = Put(game, game.Bob, "Grizzly Bears");
        game.SetTurn(game.Alice);
        var legend = (Permanent)game.Place(game.Alice, "Isamaru, Hound of Konda", ZoneType.Hand);
        legend.AddAbility(new FaceDownCastDef(FaceDownKind.Morph, new CostDef.Mana("{0}")).CreateAbility(legend, game.Alice));
        game.AddMana(game.Alice, "CCC");
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(legend, [], AlternativeCost: FaceDownCastCost.Of(legend))));
        await game.ResolveAsync();
        Assert.True(legend.IsFaceDown);
        Assert.Equal(1, game.Services.TurnState.SpellsCastByPlayer(game.Alice));
        Assert.True(MayBlock(game, blocker, runner));

        var relic = game.Place(game.Alice, "Ornithopter", ZoneType.Hand);
        var counter = game.Place(game.Bob, "Counterspell", ZoneType.Hand);
        game.AddMana(game.Bob, "UU");
        Assert.True(await game.CastAsync(game.Alice, relic));
        Assert.True(await game.CastAsync(game.Bob, counter, game.Services.Stack.Top!));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, relic.Zone);
        Assert.False(MayBlock(game, blocker, runner));
    }

    [Fact]
    public async Task ACopyOfASpellIsNotASecondCast()
    {
        using var game = Four();
        var caster = Put(game, game.Alice, "Illvoi Infiltrator");
        var copier = Put(game, game.Carol, "Illvoi Infiltrator");
        var carols = Put(game, game.Carol, "Grizzly Bears");
        var alices = Put(game, game.Alice, "Grizzly Bears");
        game.SetTurn(game.Alice);
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        Assert.True(await game.CastAsync(game.Alice, bolt, game.Bob));
        var twincast = game.Place(game.Carol, "Twincast", ZoneType.Hand);
        game.AddMana(game.Carol, "UU");
        Assert.True(await game.CastAsync(game.Carol, twincast, game.Services.Stack.Top!));
        game.Script(game.Carol).QueueTargets([game.Bob]);
        await game.ResolveAsync();
        Assert.Equal(14, game.Bob.LifeTotal);
        Assert.True(MayBlock(game, alices, copier));
        Assert.True(MayBlock(game, carols, caster));

        bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        Assert.True(await game.CastAsync(game.Alice, bolt, game.Bob));
        await game.ResolveAsync();
        Assert.False(MayBlock(game, carols, caster));
    }

    // CR 509.1b. The blocker's controller at the declaration is the defending player, whoever had the creature before.
    [Fact]
    public void AStolenBlockerAnswersForItsNewController()
    {
        using var game = Four();
        var spy = Put(game, game.Alice, "Neurok Spy");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        Put(game, game.Bob, "Mind Stone");
        Assert.False(MayBlock(game, bears, spy));
        bears.ChangeController(game.Carol);
        Assert.True(MayBlock(game, bears, spy));
        Put(game, game.Carol, "Mind Stone");
        Assert.False(MayBlock(game, bears, spy));
    }

    // A read of the board as it might be must not leave its answer behind for the real one, nor use the real one's.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AConditionAboutItsControllerIsReadAnewInAProjection(bool liveFirst)
    {
        using var game = new TestGame();
        using var scope = game.Game.EnterScope();
        var bears = Put(game, game.Alice, "Grizzly Bears");
        Put(game, game.Alice, "Way of the Thief").AttachTo(bears);
        var gate = Put(game, game.Alice, "Boros Guildgate");
        var giant = Put(game, game.Bob, "Hill Giant");
        var face = SpellFace.Spell("Other face", ManaCost.Parse("{2}"), CardType.Artifact) with { Selection = FaceSelection.Back };
        if (liveFirst) Assert.False(MayBlock(game, giant, bears));
        using (gate.ReadAsFace(face)) Assert.True(MayBlock(game, giant, bears));
        Assert.False(MayBlock(game, giant, bears));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFlashbackGrantIsReadAnewInAProjection(bool liveFirst)
    {
        using var game = new TestGame();
        using var scope = game.Game.EnterScope();
        var lier = Put(game, game.Alice, "Lier, Disciple of the Drowned");
        game.SetTurn(game.Alice);
        if (liveFirst) Assert.True(Grants());
        Assert.True(game.Services.Effects.Observe(Grants));
        Assert.True(Grants());
        game.Services.Effects.Register(AbilityEffects.LoseAll(lier));
        Assert.False(Grants());

        bool Grants() => ContinuousEffectsService.HasStaticFlashbackProvider(game.Alice);
    }

    // CR 611.3a, 509.1b. The Aura's clause follows the creature's color until blockers are declared.
    [Fact]
    public async Task LosingTheColorAfterTheAttackLetsTheCreatureBeBlocked()
    {
        using var game = Four();
        var bears = Put(game, game.Alice, "Grizzly Bears");
        Put(game, game.Alice, "Steel of the Godhead").AttachTo(bears);
        var blue = ColorEffects.BecomesColors(bears, [ManaColor.Blue]);
        game.Services.Effects.Register(blue);
        var giant = Put(game, game.Bob, "Hill Giant");
        game.Place(game.Alice, "Forest", ZoneType.Library);
        Assert.Equal(3, bears.GetEffectivePower());
        Assert.False(MayBlock(game, giant, bears));
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(bears, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.Services.Effects.Unregister(blue);
            return PriorityAction.Pass;
        });
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(giant, bears)]));
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, bears.Zone);
    }

    // The hand is counted at the declaration, and the ability's own discard can open the attack.
    [Fact]
    public async Task HazoretWaitsForASmallHandAndHerAbilityEmptiesIt()
    {
        using var game = Four();
        var hazoret = Put(game, game.Alice, "Hazoret the Fervent");
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var giant = Put(game, game.Bob, "Hill Giant");
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        Assert.Contains(hazoret, Offer(game, game.Alice).Eligible);
        Assert.True(MayBlock(game, hazoret, giant));
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        Assert.Equal([bears], Offer(game, game.Alice).Eligible);
        Assert.False(MayBlock(game, hazoret, giant));

        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "RRR");
        Assert.True(await game.ActivateAsync(game.Alice, hazoret.Abilities.OfType<IActivatedAbility>().Single(a => a is not IManaAbility)));
        Assert.Single(game.Alice.Zones.Hand.CardsView);
        await game.ResolveAsync();
        Assert.Equal([20, 18, 18, 18], game.Players.Select(player => player.LifeTotal));
        Assert.Contains(hazoret, Offer(game, game.Alice).Eligible);
    }

    // CR 508.5. Seven cards in the defending player's graveyard, not in the Gargoyle's controller's.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VantressGargoyleReadsTheDefendersGraveyardAndItsOwnHand(bool fourSeats)
    {
        using var game = fourSeats ? Four() : new TestGame();
        var gargoyle = Put(game, game.Alice, "Vantress Gargoyle");
        var drake = Put(game, game.Bob, "Wind Drake");
        Fill(game.Alice, ZoneType.Graveyard, 7);
        Fill(game.Bob, ZoneType.Graveyard, 6);
        Fill(game.Alice, ZoneType.Hand, 3);
        Fill(game.Bob, ZoneType.Hand, 5);
        foreach (var player in game.Players) Fill(player, ZoneType.Library, 1);
        Assert.Empty(Offer(game, game.Alice).DefendersFor(gargoyle));
        Assert.False(MayBlock(game, gargoyle, drake));
        Fill(game.Alice, ZoneType.Hand, 1);
        Assert.True(MayBlock(game, gargoyle, drake));

        game.SetTurn(game.Alice);
        Assert.True(await game.ActivateAsync(game.Alice, gargoyle.Abilities.OfType<IActivatedAbility>().Single()));
        await game.ResolveAsync();
        Assert.True(gargoyle.IsTapped);
        Assert.All(game.Players, player => Assert.Empty(player.Zones.Library.CardsView));
        gargoyle.Untap();
        Assert.Equal([game.Bob], Offer(game, game.Alice).DefendersFor(gargoyle));

        void Fill(Player player, ZoneType zone, int cards)
        {
            for (var i = 0; i < cards; i++) game.Place(player, "Forest", zone);
        }
    }

    // A refusal names the rule in the player's words. It never says only that the creature "matches it".
    [Theory]
    [InlineData("Vantress Gargoyle")]
    [InlineData("Monstrous Hound")]
    [InlineData("Harbor Serpent")]
    [InlineData("Hazoret the Fervent")]
    public void ARefusedAttackSaysWhichConditionIsMissing(string name)
    {
        using var game = new TestGame();
        var creature = Put(game, game.Alice, name);
        for (var i = 0; i < 2; i++) game.Place(game.Alice, "Forest", ZoneType.Hand);
        var refusal = Offer(game, game.Alice).Check(new([new(creature, game.Bob)]));
        Assert.NotNull(refusal);
        Assert.Contains(name, refusal, StringComparison.Ordinal);
        Assert.DoesNotContain("matches it", refusal, StringComparison.Ordinal);
    }

    // CR 704.5a. The bot keeps a rule that stops its own larger army, unless that rule is what keeps it alive.
    [Theory]
    [InlineData("Moat", 20, true)]
    [InlineData("Moat", 3, false)]
    [InlineData("Peacekeeper", 20, true)]
    [InlineData("Peacekeeper", 3, false)]
    public void ABotAboutToDieCastsTheRuleThatStopsTheAttack(string name, int life, bool holds)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        for (var i = 0; i < 6; i++) Put(game, game.Alice, "Grizzly Bears");
        for (var i = 0; i < 5; i++) Put(game, game.Bob, "Grizzly Bears");
        game.Alice.LoseLife(20 - life);
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        Assert.Equal(holds, StaticDeclarationPolicy.HoldsPermanent(game.Context(game.Alice), card));
    }

    // What a bot expects of the next turn: an attacker that must stay home isn't a threat, and an evasive one can't be stopped.
    [Fact]
    public void ForecastsFollowTheRules()
    {
        using var game = new TestGame();
        var serpent = Put(game, game.Alice, "Harbor Serpent");
        var graxiplon = Put(game, game.Alice, "Graxiplon");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        for (var i = 0; i < 5; i++)
        {
            Assert.False(OpponentThreat.CanAttackSeat(serpent, game.Bob));
            Put(game, i < 2 ? game.Alice : game.Bob, "Island");
        }
        Assert.True(OpponentThreat.CanAttackSeat(serpent, game.Bob));
        Assert.False(BlockLegality.CanBlock(bears, graxiplon, null));
        Put(game, game.Bob, "Grizzly Bears");
        Put(game, game.Bob, "Grizzly Bears");
        Assert.True(BlockLegality.CanBlock(bears, graxiplon, null));
    }

    private static TestGame Four() => new(carol: new(), dave: new());

    private static Permanent Put(TestGame game, Player player, string name)
    {
        var permanent = (Permanent)game.Place(player, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }

    private static AttackRequest Offer(TestGame game, Player player) =>
        new(player, CombatDeclarationRules.EligibleAttackers(player, game.Players, game.Services.Effects),
            game.Players, game.Services.Effects, game.Services.AttackRestrictions);

    private static bool MayBlock(TestGame game, Permanent blocker, Permanent attacker) =>
        ConditionalCombatRestrictionInAGameTests.CanBlock(game, blocker, attacker);
}
