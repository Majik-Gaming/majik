using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class CombatTargetedDamageTests
{
    [Theory]
    [InlineData("2W", true)]
    [InlineData("2R", true)]
    [InlineData("1R", false)]
    [InlineData("2U", false)]
    public async Task ArrowsOfJusticeAcceptsEitherHybridColorAndRequiresTheFullPrice(string mana, bool cast)
    {
        using var game = new TestGame();
        var wall = (Permanent)game.Place(game.Bob, "Wall of Stone");
        TargetedDamageSpellGame.PutInCombat(game, wall, blocker: true, game.Alice);
        var spell = game.Place(game.Alice, "Arrows of Justice", ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        var startingMana = game.Alice.ManaPool.Total;

        (await game.CastAsync(game.Alice, spell, wall)).Should().Be(cast);
        await game.ResolveAsync();

        spell.Zone.Should().Be(cast ? ZoneType.Graveyard : ZoneType.Hand);
        game.Alice.ManaPool.Total.Should().Be(cast ? 0 : startingMana);
        wall.MarkedDamage.Should().Be(cast ? 4 : 0);
    }

    [Fact]
    [ExpectsRefusedAnswer(typeof(ChooseTargets))]
    public async Task AnIdleTappedCreatureIsIllegalEvenWhenThereIsACombatTarget()
    {
        using var game = new TestGame();
        var idle = (Permanent)game.Place(game.Bob, "Wall of Stone");
        Fx.Tap(idle, game.Bob);
        var attacker = (Permanent)game.Place(game.Bob, "Forest");
        TypeEffects.RegisterLandAnimation(game.Services.Effects, attacker, CardSubtype.Shapeshifter, 2, 2, grantsHaste: false);
        var hexproof = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        EffectDef.GrantKeywords.GrantTo(hexproof, "hexproof");
        game.Place(game.Bob, "Karn Liberated");
        game.Place(game.Bob, "Invasion of Gobakhan // Lightshield Array");
        var spell = game.Place(game.Alice, "Righteous Blow", ZoneType.Hand);
        game.AddMana(game.Alice, "W");
        SpellLines.WasRefused(game, spell, await game.CastAsync(game.Alice, spell), "no creature is in combat");
        LiveAttack.Declare(game.Bob, game.Alice, attacker, hexproof);
        SpellLines.WasRefused(game, spell, await game.CastAsync(game.Alice, spell, idle), "the tapped creature is idle");
        game.Alice.ManaPool.Total.Should().Be(1);

        (await game.CastAsync(game.Alice, spell, attacker)).Should().BeTrue();
        game.Script(game.Alice).TargetRequestsSeen.Last().LegalCandidates.Should().Equal(attacker);
        await game.ResolveAsync();
        attacker.Zone.Should().Be(ZoneType.Graveyard);
        idle.MarkedDamage.Should().Be(0);
    }

    [Theory]
    [InlineData("removed")]
    [InlineData("controlled")]
    [InlineData("noncreature")]
    [InlineData("regenerated")]
    public async Task TheTargetMustStillBeACombatCreatureEvenWhenTheSameObjectRemains(string change)
    {
        using var game = new TestGame(carol: new());
        var wall = (Permanent)game.Place(game.Bob, "Wall of Stone");
        TargetedDamageSpellGame.PutInCombat(game, wall, blocker: true, game.Carol);
        var spell = game.Place(game.Alice, "Righteous Blow", ZoneType.Hand);
        game.AddMana(game.Alice, "W");
        var hits = game.Record<DamageDealtEvent>();
        var before = wall.Ref;

        (await game.CastAsync(game.Alice, spell, wall)).Should().BeTrue();
        switch (change)
        {
            case "controlled": wall.ChangeController(game.Carol); break;
            case "noncreature": game.Services.Effects.Register(TypeEffects.NotACreature(wall)); break;
            case "regenerated":
                wall.AddRegenerationShield();
                wall.ConsumeRegenerationShield().Should().BeTrue();
                break;
            default: wall.RemoveFromCombat(); break;
        }
        await game.ResolveAsync();

        wall.Ref.Should().Be(before);
        wall.Zone.Should().Be(ZoneType.Battlefield);
        wall.MarkedDamage.Should().Be(0);
        hits.Should().BeEmpty("the sole target is no longer blocking (CR 506.4, 608.2b)");
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task AVigilantAttackerIsLegalAtEndOfCombatAndIllegalInPostcombatMain()
    {
        using var game = new TestGame(alice: new(Deck: ["Plains", "Plains"]));
        var angel = (Permanent)game.Place(game.Alice, "Serra Angel");
        var first = game.Place(game.Alice, "Righteous Blow", ZoneType.Hand);
        var second = game.Place(game.Alice, "Slash of Talons", ZoneType.Hand);
        game.Place(game.Alice, "Plains");
        game.Place(game.Alice, "Plains");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(angel, game.Bob)]));
        // The current turn driver gives end-of-combat priority when a trigger is waiting.
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.Services.Triggers.RegisterDelayed(new DelayedTriggeredAbility(angel, game.Alice,
                Triggers.OnStepBegin(game.Alice, StepStateType.EndOfCombat), About.NoObject,
                effects: [new Effect("Open end-of-combat priority", () => { })]));
            return PriorityAction.Pass;
        });
        var during = (Attacking: false, Tapped: true);
        var after = true;
        game.Script(game.Alice).QueueTargets([angel]);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.EndOfCombat, _ =>
        {
            during = (angel.IsAttacking(), angel.IsTapped);
            return new PriorityAction.CastSpell(first, [angel]);
        });
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            after = angel.IsAttacking();
            return new PriorityAction.CastSpell(second, []);
        });
        var hits = game.Record<DamageDealtEvent>();

        await game.RunTurnAsync(game.Alice);

        during.Should().Be((true, false));
        after.Should().BeFalse();
        var hit = hits.Where(h => h.SourceCard == first).Should().ContainSingle().Which;
        (hit.TargetCard, hit.Amount, hit.DamageType).Should().Be((angel, 2, DamageType.Spell));
        second.Zone.Should().Be(ZoneType.Hand);
        game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Count(permanent => permanent.IsTapped).Should().Be(1);
    }
}
