using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game.Offering;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[PlaysFamily("additional-trigger-firings")]
[Trait("Category", "Guard")]
public sealed partial class AdditionalTriggerFiringsInAGameTests
{
    private const string FamilyId = "line.additional-trigger-firings";
    private const string Veyran = "Veyran, Voice of Duality";

    public static IPlaysLine LineGame => CardLineGame.OfCard(PlayLine);
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => card.Name is Veyran
        or AdditionalEntryTriggerFiringsInAGameTests.Panharmonicon or AdditionalEntryTriggerFiringsInAGameTests.Yarok
        or AncientGreenwardenInAGameTests.Greenwarden;

    private static async Task PlayLine(string name)
    {
        if (name == AdditionalEntryTriggerFiringsInAGameTests.Panharmonicon)
        {
            await AdditionalEntryTriggerFiringsInAGameTests.PlayPanharmonicon();
            return;
        }
        if (name == AdditionalEntryTriggerFiringsInAGameTests.Yarok)
        {
            await AdditionalEntryTriggerFiringsInAGameTests.PlayYarok();
            return;
        }
        if (name == AncientGreenwardenInAGameTests.Greenwarden)
        {
            await AncientGreenwardenInAGameTests.PlayEveryLine();
            return;
        }

        using var game = Table.New();
        game.SetTurn(game.Alice);
        game.Place(game.Alice, name);
        var prowess = (Creature)game.Place(game.Alice, "Monastery Swiftspear");
        var bolt = await Cast(game, game.Alice, "Lightning Bolt", game.Bob);
        Copy(game, bolt, game.Alice);
        await game.ResolveAsync();

        Assert.Equal(3, prowess.GetEffectivePower());
        Assert.Equal(4, prowess.GetEffectiveToughness());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    [Validates(Veyran, 1), Validates(Veyran, 2)]
    public async Task EveryPrintedLineWorksWithANonlegendaryCopy(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var card = game.Place(game.Alice, Veyran, ZoneType.Hand);
        game.AddMana(game.Alice, "1UR");
        Assert.True(await game.CastAsync(game.Alice, card));
        await game.ResolveAsync();
        var veyran = Assert.IsType<Creature>(card);
        Assert.Equal(ZoneType.Battlefield, veyran.Zone);
        Permanent copy;
        using (game.Game.EnterScope())
            copy = Assert.Single(TokenFactory.CreateCopies(veyran, game.Alice, zones: game.Services.Zones,
                except: new CopyExceptions(RemoveSupertypes: [CardSupertype.Legendary])));
        Assert.False(copy.HasEffectiveSupertype(CardSupertype.Legendary));

        var prowess = (Creature)game.Place(game.Alice, "Monastery Swiftspear");
        var opponentProwess = (Creature)game.Place(game.Bob, "Monastery Swiftspear");
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        var bolt = await Cast(game, game.Alice, "Lightning Bolt", game.Bob);
        await Cast(game, game.Alice, "Twincast", bolt);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        await game.ResolveAsync();

        Assert.Equal(18, firings.Count(e => e.TriggeringEvent is SpellCastEvent));
        Assert.Equal(6, firings.Count(e => e.TriggeringEvent is SpellCopiedEvent));
        Assert.All(firings.GroupBy(e => e.TriggeringEvent), group =>
            Assert.Equal(group.Count(), group.Select(e => e.Ability.Id).Distinct().Count()));
        Assert.Equal((11, 11), (veyran.GetEffectivePower(), veyran.GetEffectiveToughness()));
        Assert.Equal((11, 11), (copy.GetEffectivePower(), copy.GetEffectiveToughness()));
        Assert.Equal((7, 8), (prowess.GetEffectivePower(), prowess.GetEffectiveToughness()));
        Assert.Equal(1, opponentProwess.GetEffectivePower());
        Assert.Equal(14, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation)]
    public async Task SeparateFiringsChooseDifferentTargetsAndOneCanBeCountered(bool entry)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var first = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var second = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var rule = Synthetic(game, game.Alice, entry
            ? RuleEffects.StaticBattlefieldTriggerCount(TriggerCountObjects.Land)
            : RuleEffects.StaticCastOrCopyTriggerCount());
        TriggerDef when = entry ? TriggerDef.ObjectEnters.Landfall : new TriggerDef.SpellCast(TriggerPlayer.You, null);
        var trigger = new TriggeredAbilityDef(when,
            new EffectDef.ModifyPt(new Affected.Target(0), new QuantityDef.Fixed(1), new QuantityDef.Fixed(1),
                DurationDef.UntilEndOfTurn), Seq.Of(TargetSpec.Creature()));
        var source = Synthetic(game, game.Alice, trigger);

        if (entry) game.Enter(game.Alice, "Forest");
        else await Cast(game, game.Alice, "Lightning Bolt", game.Bob);
        game.Leave(source, ZoneType.Exile);
        game.Leave(rule, ZoneType.Exile);
        game.Script(game.Alice).QueueTargets([first]);
        game.Script(game.Alice).QueueTargets([second]);
        Assert.True(await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context()));
        var firings = game.Services.Stack.GetAll().OfType<TriggeredAbility>().ToArray();
        Assert.Equal(2, firings.Length);
        Assert.NotEqual(firings[0].Id, firings[1].Id);
        Assert.Contains(firings, firing => firing.ChosenTargets.SelectMany(slot => slot).Contains(first));
        Assert.Contains(firings, firing => firing.ChosenTargets.SelectMany(slot => slot).Contains(second));

        var countered = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        var canceledTarget = Assert.IsType<Creature>(Assert.Single(countered.ChosenTargets.SelectMany(slot => slot)));
        await Cast(game, game.Bob, "Tale's End", countered);
        await game.ResolveAsync();
        Assert.Equal(2, canceledTarget.GetEffectivePower());
        Assert.Equal(3, (canceledTarget == first ? second : first).GetEffectivePower());
    }

    [Fact]
    public async Task DenialOverridesAdditionAndAOnceEachTurnAbilityFiresOnce()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        Synthetic(game, game.Alice, RuleEffects.StaticCastOrCopyTriggerCount());
        var denial = Synthetic(game, game.Alice, RuleEffects.StaticCastOrCopyTriggerCount(TriggerCountChange.Deny));
        var observer = Synthetic(game, game.Alice);
        var limited = new TriggeredAbility(observer, game.Alice, Triggers.OnSpellCast())
        {
            OnceEachTurnLine = "Whenever a player casts a spell, this ability triggers only once each turn.",
        };
        observer.AddAbility(limited);
        game.Services.Triggers.RegisterTriggeredAbility(limited);
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();

        await Cast(game, game.Alice, "Lightning Bolt", game.Bob);
        Assert.Empty(firings);
        game.Leave(denial, ZoneType.Exile);
        var first = await Cast(game, game.Alice, "Lightning Bolt", game.Bob);
        Copy(game, first, game.Alice);
        await Cast(game, game.Alice, "Lightning Bolt", game.Bob);
        Assert.Same(limited, Assert.Single(firings).Ability);
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    public async Task OnlyTheCurrentControllerGetsAdditionsAndAbilityLossStopsThem()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var veyran = (Creature)game.Place(game.Alice, Veyran);
        var aliceProwess = (Creature)game.Place(game.Alice, "Monastery Swiftspear");
        var bobProwess = (Creature)game.Place(game.Bob, "Monastery Swiftspear");
        game.Services.Effects.Register(ControlEffects.Gain(veyran, game.Bob));
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();

        var bolt = await Cast(game, game.Alice, "Lightning Bolt", game.Bob);
        Assert.Same(aliceProwess, ((TriggeredAbility)Assert.Single(firings).Ability).Source);
        await Cast(game, game.Bob, "Narset's Reversal", bolt);
        game.Script(game.Bob).QueueTargets([game.Alice]);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, bolt.Card.Zone);
        Assert.Equal(2, firings.Count(e => e.TriggeringEvent is SpellCopiedEvent));

        firings.Clear();
        await Cast(game, game.Bob, "Lightning Bolt", game.Alice);
        Assert.Equal(2, firings.Count(e => e.TriggeringEvent is SpellCastEvent
            && ((TriggeredAbility)e.Ability).Source == bobProwess));

        game.Services.Effects.Register(AbilityEffects.LoseAll(veyran));
        firings.Clear();
        await Cast(game, game.Bob, "Lightning Bolt", game.Alice);
        Assert.Same(bobProwess, ((TriggeredAbility)Assert.Single(firings).Ability).Source);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OtherSeatsAndAbilitiesOutsideTheOrdinaryBattlefieldRulesFireOnce(bool concede)
    {
        using var floor = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var active = game.Players[3];
        game.SetTurn(active);
        Synthetic(game, game.Alice, RuleEffects.StaticCastOrCopyTriggerCount());
        var spellCast = new TriggeredAbilityDef(new TriggerDef.SpellCast(TriggerPlayer.APlayer, null),
            new EffectDef.GainLife(new QuantityDef.Fixed(1)));
        var observers = game.Players.ToDictionary(seat => seat, seat => Synthetic(game, seat, spellCast));
        var outside = Synthetic(game, game.Alice, spellCast with { FunctionsIn = ZoneType.Exile });
        game.Leave(outside, ZoneType.Exile);
        var delayed = new DelayedTriggeredAbility(observers[game.Alice], game.Alice, Triggers.OnSpellCast(), About.NoObject);
        var reflexive = new TriggeredAbility(observers[game.Alice], game.Alice, Triggers.OnSpellCast()) { IsReflexive = true };
        game.Services.Triggers.RegisterTriggeredAbility(delayed);
        game.Services.Triggers.RegisterTriggeredAbility(reflexive);

        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        await Cast(game, game.Alice, "Lightning Bolt", game.Bob);
        Assert.Equal(8, fired.Count);
        Assert.Single(fired, e => e.Ability == delayed);
        Assert.Single(fired, e => e.Ability == reflexive);
        Assert.Single(fired, e => ((TriggeredAbility)e.Ability).Source == outside);
        Task? departure = null;
        if (concede)
            game.Script(game.Alice).QueueTriggerOrder(order =>
            {
                departure = game.Game.ConcedeWhenNextChecked(game.Alice);
                return order;
            });
        Assert.True(await game.Services.Triggers.PutPendingTriggersOnStackAsync(active,
            game.Players.ToDictionary(seat => seat, seat => (IPlayerAgent)game.Script(seat)), game.Context()));

        if (departure is not null) await departure.WaitAsync(HangGuard.Bound);
        Assert.Equal(concede, game.Alice.HasLost);
        var expected = concede ? new[] { active, game.Bob, game.Carol }
            : new[] { active, game.Alice, game.Alice, game.Alice, game.Alice, game.Alice, game.Bob, game.Carol };
        Assert.Equal(expected,
            game.Services.Stack.GetAll().OfType<TriggeredAbility>().Select(ability => ability.Controller));
    }

    // CR 114.4, 114.5: an emblem is not a permanent, whatever made it.
    [Fact]
    public async Task AnEmblemsAbilityFiresOnceWhileThePlaneswalkerThatMadeItStays()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        Synthetic(game, game.Alice, RuleEffects.StaticCastOrCopyTriggerCount());
        var walker = (Planeswalker)game.Place(game.Alice, "Chandra, Torch of Defiance");
        walker.AddLoyalty(6);
        Assert.True(await game.ActAsync(game.Alice,
            new PriorityAction.ActivateLoyaltyAbility(walker.Abilities.OfType<LoyaltyAbility>().Last(), [])));
        await game.ResolveAsync();
        var emblem = Assert.Single(game.Alice.Emblems);
        Assert.Equal(ZoneType.Battlefield, walker.Zone);

        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        await Cast(game, game.Alice, "Lightning Bolt", game.Bob);
        Assert.Contains(Assert.Single(fired).Ability, emblem.Abilities);
    }

    // CR 601.2h–i, 603.10: the costs are paid before the spell becomes cast, and a cast trigger doesn't look back.
    [Fact]
    public async Task ASourceSacrificedToPayForTheSpellAddsNothing()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var veyran = game.Place(game.Alice, Veyran);
        var prowess = game.Place(game.Alice, "Monastery Swiftspear");
        var rites = game.Place(game.Alice, "Village Rites", ZoneType.Hand);
        game.AddMana(game.Alice, "B");
        game.Script(game.Alice).QueueChoice(_ => [veyran]);
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        Assert.True(await game.CastAsync(game.Alice, rites));
        Assert.Equal(ZoneType.Graveyard, veyran.Zone);
        Assert.Same(prowess, ((TriggeredAbility)Assert.Single(fired).Ability).Source);
    }

    [Fact]
    public async Task TheBotAnswersBothTargetChoices()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var rule = Synthetic(game, game.Alice, RuleEffects.StaticCastOrCopyTriggerCount());
        var target = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var frame = new TriggeredAbilityDef(new TriggerDef.SpellCast(TriggerPlayer.You, null),
            new EffectDef.ModifyPt(new Affected.Target(0), new QuantityDef.Fixed(1), new QuantityDef.Fixed(1),
                DurationDef.UntilEndOfTurn), Seq.Of(TargetSpec.Creature()));
        var grant = AbilityEffects.Gains(target, GrantedAbility.Triggered(frame));
        game.Services.Effects.Register(grant);
        await Cast(game, game.Alice, "Lightning Bolt", game.Bob);
        game.Services.Effects.Unregister(grant);
        game.SetAgent(game.Alice, Majik.Bot.BotSeat.Create(game.Alice, "Default", 70));
        var targeted = game.Record<TargetsChosenEvent>();
        await game.ResolveAsync();

        Assert.Equal(2, targeted.Count(e => e.StackObject is TriggeredAbility));
        Assert.Equal(6, target.GetEffectivePower() + rule.GetEffectivePower());
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        Assert.Empty(game.Services.Stack.GetAll());
    }

    [Fact]
    public async Task TheAdventureFaceQualifiesAndTheCreatureFaceDoesNot()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        Synthetic(game, game.Alice, RuleEffects.StaticCastOrCopyTriggerCount());
        Synthetic(game, game.Alice, new TriggeredAbilityDef(new TriggerDef.SpellCast(TriggerPlayer.You, null),
            new EffectDef.GainLife(new QuantityDef.Fixed(1))));
        var giant = game.Place(game.Alice, "Bonecrusher Giant", ZoneType.Hand);
        game.AddMana(game.Alice, "1R");
        game.Script(game.Alice).QueueTargets([game.Bob]);
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(giant, [],
            AlternativeCost: new AdventureAlternativeCost(giant.AdventureSpec!))));
        Assert.Equal(2, fired.Count);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, giant.Zone);
        game.AddMana(game.Alice, "2R");
        var way = CastOptions.Candidates(game.Alice, game.Context()).Single(option => ReferenceEquals(option.Card, giant));
        fired.Clear();
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(giant, [], AlternativeCost: way.Alternative)));
        Assert.Single(fired);
    }

    [Fact]
    public async Task IndependentModeChoicesAndAnAbilityCopyDoNotTriggerAgain()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        Synthetic(game, game.Alice, RuleEffects.StaticCastOrCopyTriggerCount());
        var modes = new EffectDef.Modal(1, 1, Seq.Of(
            new ModeDef("You gain 1 life.", default, new EffectDef.GainLife(new QuantityDef.Fixed(1))),
            new ModeDef("You gain 3 life.", default, new EffectDef.GainLife(new QuantityDef.Fixed(3)))));
        Synthetic(game, game.Alice, new TriggeredAbilityDef(new TriggerDef.SpellCast(TriggerPlayer.You, null), modes));
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        await Cast(game, game.Alice, "Lightning Bolt", game.Bob);
        game.Script(game.Alice).QueueMode(0);
        game.Script(game.Alice).QueueMode(1);
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(seat => seat, seat => (IPlayerAgent)game.Script(seat)), game.Context());
        var entries = game.Services.Stack.TargetableEntries().OfType<StackEntry>().ToArray();
        Assert.Equal(2, entries.Length);
        Assert.Equal(new[] { 0, 1 }, entries.Select(entry =>
            Assert.Single(((TriggeredAbility)entry.Object).ModeOfEntry(entry.EntryId)?.Choice ?? [])));
        using (game.Game.EnterScope())
            OntoTheStack.CopyTriggeredMode(game.Services.Stack, entries[1], game.Alice, game.Services.EventBus);
        Assert.Equal(2, fired.Count);

        await game.ResolveAsync();
        Assert.Equal(27, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task AReturnedPermanentDoesNotReceiveItsFormerObjectsPumps()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var source = (Creature)game.Place(game.Alice, Veyran);
        var old = source.Ref;
        await Cast(game, game.Alice, "Lightning Bolt", game.Bob);
        game.Leave(source, ZoneType.Exile);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCardTo(source, ZoneType.Battlefield, game.Alice);
        Assert.NotEqual(old, source.Ref);
        Assert.Equal(2, game.Services.Triggers.PendingCount);

        await game.ResolveAsync();
        Assert.Equal(2, source.GetEffectivePower());
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public async Task EveryReadingAddsAFiringForTheCastAndTheCopy()
    {
        var proof = ProofRunner.For(new AdditionalTriggerFiringsProof());
        foreach (var reading in proof.PoolReadings)
            await proof.Baseline(reading);
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    public async Task AThirdSeatsCopyDoesNotUseTheOriginalCastersRule()
    {
        using var floor = TestGame.AtLeastSeats(3);
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        game.Place(game.Alice, Veyran);
        var bystander = (Creature)game.Place(game.Carol, Veyran);
        var spell = await Cast(game, game.Alice, "Lightning Bolt", game.Bob);
        Copy(game, spell, game.Carol);
        await game.ResolveAsync();
        Assert.Equal(4, bystander.GetEffectivePower());
        Assert.Equal(4, ((Creature)game.Alice.Zones.Battlefield.CardsView.Single()).GetEffectivePower());
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement)]
    public async Task AReplacedEntryDoesNotInstallTheStaticAbility()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        game.Place(game.Bob, "Containment Priest");
        var veyran = game.Enter(game.Alice, Veyran);
        Assert.Equal(ZoneType.Exile, veyran.Zone);
        var prowess = (Creature)game.Place(game.Alice, "Monastery Swiftspear");
        await Cast(game, game.Alice, "Lightning Bolt", game.Bob);
        await game.ResolveAsync();
        Assert.Equal(2, prowess.GetEffectivePower());
    }

    internal static Permanent Synthetic(TestGame game, Player owner, params AbilityDef[] abilities)
    {
        var builder = CardDefinition.Creature("Fixture Permanent", "", 2, 2);
        foreach (var ability in abilities) builder.WithAbility(ability);
        return (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(builder.Build(), owner));
    }

    internal static async Task<Spell> Cast(TestGame game, Player who, string name, params object[] targets)
    {
        var card = game.Place(who, name, ZoneType.Hand);
        game.AddMana(who, card.ManaCost);
        Assert.True(await game.CastAsync(who, card, targets));
        return Assert.Single(game.Services.Stack.GetAll().OfType<Spell>(), spell => spell.Card == card);
    }

    internal static void Copy(TestGame game, Spell original, Player controller)
    {
        using (game.Game.EnterScope()) SpellCopier.PushCopyOfTopSpell(game.Services.Stack, original, controller);
    }
}
