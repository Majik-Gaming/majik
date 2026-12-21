using System.Linq;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Unit tests for <see cref="WerewolfPackLeaderFactory"/>.
///
/// Card (Innistrad: Midnight Hunt, {G}{G}), Creature — Human Werewolf 3/3.
/// Oracle text (verified against Scryfall 2026-05-29):
///   "Pack tactics — Whenever Werewolf Pack Leader attacks, if you attacked
///    with creatures with total power 6 or greater this combat, draw a card.
///    {3}{G}: Until end of turn, Werewolf Pack Leader has base power and
///    toughness 5/3, gains trample, and isn't a Human."
///
/// Covers:
/// - Identity (name, {G}{G}, Human + Werewolf subtypes, 3/3, owner/controller).
/// - NamedCardFactory dispatch.
/// - Pack-tactics attack trigger present, keyed on this creature attacking.
/// - The intervening "if" and the draw are proved in real games (PackTacticsInAGameTests).
/// - {3}{G} activated ability becomes base 5/3, gains trample, isn't a Human.
/// </summary>
[Trait("Color", "G")]
public class WerewolfPackLeaderFactoryTests
{
    private readonly Player _alice = new("Alice", 20);
    private readonly Player _bob = new("Bob", 20);

    private static Creature MakeAttacker(Player owner, int power, string name)
    {
        var c = new Creature(name, "1G", power, power);
        c.SetOwner(owner);
        c.SetController(owner);
        c.SetZone(ZoneType.Battlefield);
        return c;
    }

    private static TriggeredAbility GetAttackTrigger(Creature c) =>
        c.Abilities.OfType<TriggeredAbility>()
            .Single(t => t.Condition is EventTriggerCondition<CreatureAttacksEvent>);

    // ── Identity ─────────────────────────────────────────────────────────

    [Fact]
    public void WerewolfPackLeader_Identity()
    {
        var c = WerewolfPackLeaderFactory.Create(_alice);

        c.Name.Should().Be("Werewolf Pack Leader");
        c.ManaCost.Should().Be("{G}{G}");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.HasSubtype(CardSubtype.Human).Should().BeTrue();
        c.HasSubtype(CardSubtype.Werewolf).Should().BeTrue();
        c.BasePower.Should().Be(3);
        c.BaseToughness.Should().Be(3);
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }
    // ── Pack tactics attack trigger ──────────────────────────────────────

    [Fact]
    public void PackTactics_TriggerFiresOnSelfAttack()
    {
        var leader = WerewolfPackLeaderFactory.Create(_alice);
        leader.SetZone(ZoneType.Battlefield);

        var trigger = GetAttackTrigger(leader);
        trigger.IsTriggered(new CreatureAttacksEvent(leader, _bob)).Should().BeTrue(
            "pack tactics triggers when Werewolf Pack Leader itself attacks.");
    }

    [Fact]
    public void PackTactics_TriggerDoesNotFireOnOtherAttacker()
    {
        var leader = WerewolfPackLeaderFactory.Create(_alice);
        leader.SetZone(ZoneType.Battlefield);
        var other = MakeAttacker(_alice, 2, "Grizzly Bears");

        var trigger = GetAttackTrigger(leader);
        trigger.IsTriggered(new CreatureAttacksEvent(other, _bob)).Should().BeFalse(
            "pack tactics keys on Werewolf Pack Leader attacking, not other creatures.");
    }

    // ── {3}{G} activated ability ─────────────────────────────────────────

    [Fact]
    public void Activated_BecomesFiveThree_GainsTrample_NotHuman()
    {
        var svc = new ContinuousEffectsService();

        var leader = WerewolfPackLeaderFactory.Create(_alice, effects: svc);
        leader.SetZone(ZoneType.Battlefield);
        leader.ActiveEffects = svc;

        var activated = leader.Abilities.OfType<ActivatedAbility>().Single();

        // Run the ability's effect (resolution) — registers the EOT effects.
        foreach (var e in activated.Effects) e.Execute();

        leader.GetPower().Should().Be(5, "base power becomes 5 until end of turn.");
        leader.GetToughness().Should().Be(3, "base toughness becomes 3 until end of turn.");

        var chars = svc.Compute(leader);
        chars.Keywords.Should().Contain("Trample", "the ability grants trample.");
        chars.Subtypes.Should().NotContain(CardSubtype.Human,
            "the animated form isn't a Human.");
        chars.Subtypes.Should().Contain(CardSubtype.Werewolf,
            "only the Human subtype is removed; Werewolf stays.");
    }

    [Fact]
    public void Activated_Expires_AtEndOfTurn()
    {
        var svc = new ContinuousEffectsService();
        var leader = WerewolfPackLeaderFactory.Create(_alice, effects: svc);
        leader.SetZone(ZoneType.Battlefield);
        leader.ActiveEffects = svc;

        var activated = leader.Abilities.OfType<ActivatedAbility>().Single();
        foreach (var e in activated.Effects) e.Execute();

        svc.ExpireEndOfTurn();

        leader.GetPower().Should().Be(3, "the set-base P/T expires in the cleanup step.");
        leader.GetToughness().Should().Be(3);
        svc.Compute(leader).Subtypes.Should().Contain(CardSubtype.Human,
            "the 'isn't a Human' rider expires at end of turn.");
    }
}
