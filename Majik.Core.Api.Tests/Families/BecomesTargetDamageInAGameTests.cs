using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class BecomesTargetDamageInAGameTests
{
    private const string Regent = "Thunderbreak Regent";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = TriggeredLineFamily.BecomesTargetDamage;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TheProductionGateAdmitsTheCard(int seats) =>
        CardPlayability.RefusedIn([Regent], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();

    [Theory]
    [InlineData("a Dragon you control", "a creature you control")]
    [InlineData("a Dragon you control", "another Dragon you control")]
    [InlineData("a Dragon you control", "one or more Dragons you control")]
    [InlineData("a spell or ability", "a spell")]
    [InlineData("an opponent controls", "you control")]
    [InlineData("deals 3 damage", "deals 2 damage")]
    [InlineData("deals 3 damage", "may deal 3 damage")]
    [InlineData("that player", "target opponent")]
    [InlineData("that player", "each opponent")]
    public void AChangedWholeLineStaysUnread(string printed, string alternate)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Regent)!;
        var line = PrintedLines.Of(card).Single(l => l.Number == 2).RecordText;
        var family = new TriggeredLineFamily();
        family.Read(card, line).Should().NotBeNull();
        family.Read(card, line.Replace(printed, alternate, StringComparison.Ordinal)).Should().BeNull();
    }

    // CR 115.7, 603.2c: one announcement, two distinct Dragons, and a third target which is not a Dragon.
    [Fact]
    public async Task OneSpellDealsTwoSeparateHitsToItsFourthSeatController()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var source = (Permanent)game.Place(game.Alice, Regent);
        var dragon = game.Place(game.Alice, "Universal Automaton");
        var bear = game.Place(game.Alice, "Grizzly Bears");
        var caster = game.Players[3];
        var targeting = game.Record<TargetsChosenEvent>();
        var damage = game.Record<DamageDealtEvent>();

        await Cast(game, caster, "Panic Attack", "2R", source, dragon, bear);
        var firings = game.Services.Triggers.QueuedSince(0).Cast<TriggeredAbility>().ToArray();
        firings.Should().HaveCount(2);
        firings.Select(a => a.Id).Should().OnlyHaveUniqueItems();
        firings.Should().OnlyContain(a => a.Firing.Player == caster && a.Firing.TargetingEntry == null
            && a.TargetRequests.Count == 0 && a.Controller == game.Alice);
        await game.ResolveAsync();

        targeting.Should().ContainSingle().Which.Targets.Should().HaveCount(3);
        CheckDamage(damage, source, caster, 3, 3);
        game.Players.Select(p => p.LifeTotal).Should().Equal(20, 20, 20, 14);
    }

    [Fact]
    public async Task OwnSpellsAndAnOpposingDragonDoNotTrigger()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Regent);
        var otherDragon = game.Place(game.Bob, "Universal Automaton");
        var damage = game.Record<DamageDealtEvent>();

        await Cast(game, game.Alice, "Lightning Bolt", "R", source);
        game.Services.Triggers.PendingCount.Should().Be(0);
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Battlefield);
        await Cast(game, game.Bob, "Lightning Bolt", "R", otherDragon);
        game.Services.Triggers.PendingCount.Should().Be(0);
        await game.ResolveAsync();
        damage.Should().HaveCount(2).And.OnlyContain(e => e.TargetPlayer == null);
    }

    [Fact]
    public async Task ActivatedAndTriggeredAbilitiesUseTheirOwnController()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, Regent);
        var mage = (Permanent)game.Place(game.Bob, "Blinding Mage");
        mage.ClearSummoningSickness();
        var damage = game.Record<DamageDealtEvent>();

        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "W");
        (await game.ActivateAsync(game.Bob, mage.Abilities.OfType<ActivatedAbility>().Single(), source)).Should().BeTrue();
        await game.ResolveAsync();
        CheckDamage(damage, source, game.Bob, 3);

        game.SetTurn(game.Carol);
        game.Script(game.Carol).QueueTargets([source]);
        await game.EnterAsync(game.Carol, "Frost Lynx");
        await game.ResolveAsync();
        CheckDamage(damage.Skip(1), source, game.Carol, 3);
        game.Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task RepeatedSlotsCountOnceAndTheCopyGetsItsOwnFiring()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, Regent);
        var targeting = game.Record<TargetsChosenEvent>();
        var damage = game.Record<DamageDealtEvent>();
        var targets = Seq.Of(TargetSpec.CreaturePermanent, TargetSpec.CreaturePermanent);
        var card = (Card)DefinitionBuild.Build(CardDefinition.Instant("Two target slots", "{R}")
            .WithSpell(new SpellDef(targets, new EffectDef.Tap(new Affected.Target(0)))).Build(), game.Bob);
        game.Place(game.Bob, card, ZoneType.Hand);
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "R");
        (await game.CastAsync(game.Bob, card, source, source)).Should().BeTrue();
        game.Services.Triggers.PendingCount.Should().Be(1);

        using (game.Game.EnterScope())
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!, game.Carol);
        game.Services.Triggers.PendingCount.Should().Be(2);
        await game.ResolveAsync();

        targeting.Should().HaveCount(2).And.OnlyContain(e => e.Targets.Count == 2);
        damage.Select(e => e.TargetPlayer).Should().BeEquivalentTo([game.Bob, game.Carol]);
        damage.Should().OnlyContain(e => e.SourceCard == source && e.Amount == 3);
    }

    [Fact]
    public async Task RedirectingToADragonFiresAndKeepingThatTargetDoesNot()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, Regent);
        var bear = game.Place(game.Alice, "Grizzly Bears");
        var damage = game.Record<DamageDealtEvent>();
        var targeting = game.Record<TargetsChosenEvent>();

        await Cast(game, game.Carol, "Lightning Bolt", "R", bear);
        game.Services.Triggers.PendingCount.Should().Be(0);
        using (game.Game.EnterScope())
        {
            SpellRedirector.RedirectTopSpellSingleTarget(game.Services.Stack, source, game.Context(game.Carol)).Should().BeTrue();
            SpellRedirector.RedirectTopSpellSingleTarget(game.Services.Stack, source, game.Context(game.Carol)).Should().BeFalse();
        }
        game.Services.Triggers.PendingCount.Should().Be(1);
        targeting.Should().HaveCount(2);
        await game.ResolveAsync();
        CheckDamage(damage.Where(e => e.TargetIsPlayer), source, game.Carol, 3);
        damage.Should().ContainSingle(e => e.TargetCard == source && e.DamageType == DamageType.Spell);
    }

    [Fact]
    public async Task RemovingTheAbilityLeavesItsExistingFiringWithItsOriginalController()
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), carol: new());
        var source = (Permanent)game.Place(game.Alice, Regent);
        var damage = game.Record<DamageDealtEvent>();
        await Cast(game, game.Carol, "Lightning Bolt", "R", source);
        var firing = (TriggeredAbility)game.Services.Triggers.QueuedSince(0).Single();
        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(source, game.Carol));
        var dressDown = game.Enter(game.Alice, "Dress Down");
        source.EffectiveAbilities.OfType<TriggeredAbility>().Should().BeEmpty();
        firing.Controller.Should().BeSameAs(game.Alice);
        await game.ResolveAsync();
        CheckDamage(damage.Where(e => e.TargetIsPlayer), source, game.Carol, 3);

        var dragon = game.Place(game.Carol, "Shivan Dragon");
        await Cast(game, game.Bob, "Lightning Bolt", "R", dragon);
        game.Services.Triggers.PendingCount.Should().Be(0);
        await game.ResolveAsync();

        game.Leave((Card)dressDown, ZoneType.Exile);
        var nextDragon = game.Place(game.Carol, "Shivan Dragon");
        await Cast(game, game.Bob, "Lightning Bolt", "R", nextDragon);
        var nextFiring = (TriggeredAbility)game.Services.Triggers.QueuedSince(0).Single();
        nextFiring.Controller.Should().BeSameAs(game.Carol);
        await game.ResolveAsync();
        CheckDamage(damage.Where(e => e.TargetIsPlayer).Skip(1), source, game.Bob, 3);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task TheDepartedSourceStillDealsTheDamage()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Regent);
        // Lifelink is part of the source's last known characteristics (CR 702.15c).
        using (game.Game.EnterScope()) EffectDef.GrantKeywords.GrantTo(source, "Lifelink");
        var damage = game.Record<DamageDealtEvent>();
        await Cast(game, game.Bob, "Lightning Bolt", "R", source);
        game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();
        CheckDamage(damage, source, game.Bob, 3);
        game.Alice.LifeTotal.Should().Be(23);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task PreventionAppliesToTheDamageToTheUntargetablePlayer()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Regent);
        game.Place(game.Bob, "Leyline of Sanctity");
        game.Services.Replacements.Register(new PreventNextNDamageToAnyTargetShield(1));
        var damage = game.Record<DamageDealtEvent>();

        await Cast(game, game.Bob, "Lightning Bolt", "R", source);
        await game.ResolveAsync();
        CheckDamage(damage.Where(e => e.TargetIsPlayer), source, game.Bob, 2);
    }

    // Used by the family baseline (including omission) and each per-card seating, copy and control-change game.
    internal static async Task Verify(TestGame game, Player you, Player foe, Permanent source)
    {
        var dragon = game.Place(you, "Universal Automaton");
        var otherDragon = game.Place(foe, "Universal Automaton");
        var bear = game.Place(you, "Grizzly Bears");
        var damage = game.Record<DamageDealtEvent>();
        await Cast(game, foe, "Panic Attack", "2R", dragon, otherDragon, bear);
        await game.ResolveAsync();
        CheckDamage(damage, source, foe, 3);
        game.Players.Where(p => p != foe).Should().OnlyContain(p => p.LifeTotal == 20);
        foe.LifeTotal.Should().Be(17);
    }

    private static async Task Cast(TestGame game, Player caster, string name, string mana, params object[] targets)
    {
        game.SetTurn(caster);
        var card = game.Place(caster, name, ZoneType.Hand);
        game.AddMana(caster, mana);
        game.Script(caster).QueueTargets(targets);
        (await game.ActAsync(caster, new PriorityAction.CastSpell(card, []))).Should().BeTrue();
    }

    private static void CheckDamage(IEnumerable<DamageDealtEvent> events, Permanent source, Player foe, params int[] amounts)
    {
        var damage = events.ToArray();
        damage.Select(e => e.Amount).Should().Equal(amounts);
        damage.Should().OnlyContain(e => e.SourceCard == source && e.TargetPlayer == foe && e.DamageType == DamageType.Ability);
    }
}
