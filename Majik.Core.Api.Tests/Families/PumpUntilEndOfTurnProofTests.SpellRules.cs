using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PumpUntilEndOfTurnProofTests
{
    private static async Task<Permanent> Pumped(TestGame game, string name, string mana, Permanent target)
    {
        await ScenarioKit.Cast(game, game.Alice, name, mana, target);
        await game.ResolveAsync();
        return target;
    }

    private static Permanent Ready(TestGame game, Majik.Core.Players.Player player, string name)
    {
        var card = (Permanent)game.Place(player, name);
        card.ClearSummoningSickness();
        return card;
    }

    // CR 702.36b, 702.9b: the real card's keyword keeps an ordinary blocker out, and its power is dealt.
    [Theory, ExpectsContainedFault]
    [InlineData("Breach", "2B", 4)]
    [InlineData("Mighty Leap", "1W", 4)]
    [InlineData("Aerial Boost", "1W", 4)]
    [InlineData("Angelic Blessing", "2W", 5)]
    public async Task AGrantedEvasionKeywordStopsTheBlock(string name, string mana, int damage)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var attacker = Ready(game, game.Alice, "Grizzly Bears");
        var blocker = Ready(game, game.Bob, "Hill Giant");
        game.SetTurn(game.Alice);
        await Pumped(game, name, mana, attacker);
        var fought = await CombatKeywordLinesInAGameTests.Fight(game, game.Alice, [attacker], (blocker, attacker));
        fought.Blocks.Should().BeEmpty();
        fought.DealtBy(attacker, game.Bob).Should().Be(damage);
    }

    // CR 702.17b, 702.2b, 702.12b, 702.15b: a reach blocker stops a flyer, and the others block a 6/7.
    [Theory]
    [InlineData("Silk Net", "G", "Storm Crow", true, 20)]
    [InlineData("Snare the Skies", "G", "Storm Crow", true, 20)]
    [InlineData("Shape the Sands", "G", "Storm Crow", true, 20)]
    [InlineData("Gift of Strength", "1G", "Storm Crow", true, 20)]
    [InlineData("Coat with Venom", "B", "Axebane Stag", false, 20)]
    [InlineData("Lash of Thorns", "B", "Axebane Stag", false, 20)]
    [InlineData("Unlikely Aid", "1B", "Axebane Stag", true, 20)]
    [InlineData("Survive the Night", "2W", "Axebane Stag", true, 20)]
    [InlineData("Mortal's Resolve", "1G", "Axebane Stag", true, 20)]
    [InlineData("Adamant Will", "1W", "Axebane Stag", true, 20)]
    [InlineData("Moment of Heroism", "1W", "Axebane Stag", false, 24)]
    [InlineData("Grotesque Mutation", "1B", "Axebane Stag", false, 25)]
    [InlineData("Give In to Violence", "1B", "Axebane Stag", false, 24)]
    [InlineData("Mortal's Ardor", "W", "Axebane Stag", false, 23)]
    [InlineData("Moment of Defiance", "2B", "Axebane Stag", false, 24)]
    public async Task AGrantedKeywordWorksForTheBlocker(string name, string mana, string attackerName, bool survives, int life)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var blocker = Ready(game, game.Alice, "Grizzly Bears");
        var attacker = Ready(game, game.Bob, attackerName);
        game.SetTurn(game.Bob);
        await Pumped(game, name, mana, blocker);
        var fought = await CombatKeywordLinesInAGameTests.Fight(game, game.Bob, [attacker], (blocker, attacker));
        fought.Blocked(blocker, attacker).Should().BeTrue();
        (blocker.Zone == ZoneType.Battlefield).Should().Be(survives);
        game.Alice.LifeTotal.Should().Be(life);
        (attacker.Zone == ZoneType.Graveyard).Should().Be(attackerName == "Storm Crow" || name is "Coat with Venom" or "Lash of Thorns",
            "only deathtouch lets a small blocker destroy the 6/7");
    }

    // CR 702.4b, 702.90b.
    [Theory]
    [InlineData("Uncaged Fury", "2R", 14, 0)]
    [InlineData("Sangrite Surge", "4RG", 10, 0)]
    [InlineData("Tainted Strike", "B", 20, 3)]
    public async Task AGrantedKeywordChangesTheDamageToThePlayer(string name, string mana, int life, int poison)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var attacker = Ready(game, game.Alice, "Grizzly Bears");
        game.SetTurn(game.Alice);
        await Pumped(game, name, mana, attacker);
        await CombatKeywordLinesInAGameTests.Fight(game, game.Alice, [attacker]);
        game.Bob.LifeTotal.Should().Be(life);
        game.Bob.PoisonCounters.Should().Be(poison);
    }

    // CR 302.6, 702.10b.
    [Theory]
    [InlineData("Reckless Charge", "R", 5)]
    [InlineData("Screaming Fury", "2R", 7)]
    [InlineData("Uncanny Speed", "1R", 5)]
    public async Task GrantedHasteLetsANewCreatureAttack(string name, string mana, int damage)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        game.SetTurn(game.Alice);
        var attacker = (Permanent)await game.EnterAsync(game.Alice, "Grizzly Bears");
        CombatAbilities.HasHaste(attacker).Should().BeFalse();
        await Pumped(game, name, mana, attacker);
        var fought = await CombatKeywordLinesInAGameTests.Fight(game, game.Alice, [attacker]);
        fought.DealtBy(attacker, game.Bob).Should().Be(damage);
    }

    // CR 514.2: damage and the bonus end together, so damage above the printed toughness isn't lethal.
    [Theory]
    [InlineData("Steadfastness", "1W", false, 4)]
    [InlineData("Shape the Sands", "G", true, 6)]
    public async Task CleanupRemovesDamageWithTheToughness(string name, string mana, bool targets, int damage)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var bear = Ready(game, game.Alice, "Grizzly Bears");
        game.SetTurn(game.Alice);
        if (targets) await Pumped(game, name, mana, bear);
        else
        {
            await ScenarioKit.Cast(game, game.Alice, name, mana);
            await game.ResolveAsync();
        }
        ((Creature)bear).TakeDamage(damage);
        await game.RunTurnAsync(game.Alice);
        bear.Zone.Should().Be(ZoneType.Battlefield);
        Stats(bear).Should().Be((2, 2));
    }

    // CR 400.7, 611.2c: the object keeps both parts while it isn't a creature and a returned card has neither.
    [Fact]
    public async Task TheTargetKeepsItsBonusThroughATypeChangeAndLosesItOnABlink()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        game.SetTurn(game.Alice);
        var bear = Ready(game, game.Bob, "Grizzly Bears");
        await Pumped(game, "Moment of Heroism", "1W", bear);
        var off = TypeEffects.NotACreature(bear);
        game.Services.Effects.Register(off);
        bear.IsEffectivelyCreature().Should().BeFalse();
        game.Services.Effects.Unregister(off);
        bear.IsEffectivelyCreature().Should().BeTrue();
        Stats(bear).Should().Be((4, 4));
        CombatAbilities.HasLifelink(bear).Should().BeTrue();
        game.Services.Effects.Register(ControlEffects.Gain(bear, game.Alice));
        Stats(bear).Should().Be((4, 4));
        CombatAbilities.HasLifelink(bear).Should().BeTrue();

        game.Leave(bear, ZoneType.Exile);
        game.Services.Zones.MoveCard(bear, ZoneType.Exile, ZoneType.Battlefield);
        Stats(bear).Should().Be((2, 2));
        CombatAbilities.HasLifelink(bear).Should().BeFalse();
    }

    // CR 608.2b: a target that stopped being a creature is illegal, also for what the second paragraph says.
    [Theory]
    [InlineData("Ancestors' Aid", "1R")]
    [InlineData("Survive the Night", "2W")]
    [InlineData("Violent Urge", "R")]
    [InlineData("Tainted Strike", "B")]
    [InlineData("Silk Net", "G")]
    public async Task ATargetThatIsNoLongerACreatureStopsTheWholeSpell(string name, string mana)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        game.SetTurn(game.Alice);
        foreach (var card in new[] { "Forest", "Grizzly Bears", "Lightning Bolt", "Sol Ring" })
            game.Place(game.Alice, card, ZoneType.Graveyard);
        var bear = Ready(game, game.Bob, "Grizzly Bears");
        await ScenarioKit.Cast(game, game.Alice, name, mana, bear);
        var off = TypeEffects.NotACreature(bear);
        game.Services.Effects.Register(off);
        await game.ResolveAsync();
        game.Services.Effects.Unregister(off);
        Stats(bear).Should().Be((2, 2));
        foreach (var keyword in new[] { "First strike", "Double strike", "Indestructible", "Infect", "Reach" })
            CombatAbilities.HasKeyword(bear, keyword).Should().BeFalse();
        game.Alice.Zones.Battlefield.GetCards().Should().BeEmpty();
    }
}
