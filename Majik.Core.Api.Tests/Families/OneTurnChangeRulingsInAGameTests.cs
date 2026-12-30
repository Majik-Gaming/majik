using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Chosen protection, an animated land, an additional block and a condition on lost life beside a second effect.</summary>
public sealed class OneTurnChangeRulingsInAGameTests
{
    private static ActivatedAbility Ability(ICard card, int index = 0) =>
        card.Abilities.OfType<ActivatedAbility>().Where(ability => ability is not IManaAbility).ElementAt(index);

    private static Permanent Ready(TestGame game, Player player, string name)
    {
        var permanent = (Permanent)game.Place(player, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }

    private static async Task<bool> Use(TestGame game, Player player, ICard card, string mana, int index = 0, params object[] targets)
    {
        if (mana.Length > 0) game.AddMana(player, mana);
        var done = await game.ActivateAsync(player, Ability(card, index), targets);
        await game.ResolveAsync();
        return done;
    }

    private static void Choose(TestGame game, Player player, string answer) =>
        game.Script(player).QueueChoice(options => [.. options.Where(option => option.ToString() == answer)]);

    // CR 115.1, 702.16a: what each line may aim at.
    [Theory]
    [InlineData("Alseid of Life's Bounty", "Grizzly Bears|Honor of the Pure|Alseid of Life's Bounty", "Sol Ring|Forest|Hill Giant")]
    [InlineData("Sygg, River Guide", "Sygg, River Guide", "Grizzly Bears|Hill Giant")]
    [InlineData("Razor Barrier", "Grizzly Bears|Honor of the Pure|Forest", "Hill Giant")]
    [InlineData("Stave Off", "Grizzly Bears|Hill Giant", "Honor of the Pure|Forest")]
    [InlineData("Apostle's Blessing", "Grizzly Bears|Sol Ring", "Honor of the Pure|Forest|Hill Giant")]
    [InlineData("Avalanche Caller", "Snow-Covered Forest", "Forest|Snow-Covered Island")]
    [InlineData("Balduvian Conjurer", "Snow-Covered Forest|Snow-Covered Island", "Forest")]
    public async Task OnlyWhatTheLineNamesIsALegalTarget(string card, string legal, string refused)
    {
        using var game = new TestGame();
        var spell = card is "Razor Barrier" or "Stave Off" or "Apostle's Blessing";
        foreach (var name in new[] { "Grizzly Bears", "Honor of the Pure", "Forest", "Snow-Covered Forest", "Sol Ring" }) game.Place(game.Alice, name);
        foreach (var name in new[] { "Hill Giant", "Snow-Covered Island" }) game.Place(game.Bob, name);
        var source = spell ? game.Place(game.Alice, card, ZoneType.Hand) : Ready(game, game.Alice, card);
        game.AddMana(game.Alice, "WWWUUU");
        var first = game.Players.SelectMany(p => p.Zones.Battlefield.GetCards()).First(c => c.Name == legal.Split('|')[0]);
        (spell ? await game.CastAsync(game.Alice, source, first) : await game.ActivateAsync(game.Alice, Ability(source), first)).Should().BeTrue();

        var offered = game.Script(game.Alice).TargetRequestsSeen[^1].LegalCandidates.Cast<ICard>().Select(c => c.Name).ToList();
        offered.Should().Contain(legal.Split('|')).And.NotContain(refused.Split('|'));
    }

    // CR 702.16c, 702.16d: the player's own Equipment comes off, and two qualities hold beside each other until cleanup.
    [Fact]
    public async Task ProtectionFromArtifactsUnattachesItsOwnEquipment_AndTwoQualitiesHoldTogether()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var bears = Ready(game, game.Alice, "Grizzly Bears");
        var axe = game.Place(game.Alice, "Bonesplitter");
        (await Use(game, game.Alice, axe, "1", 0, bears)).Should().BeTrue();
        bears.GetEffectivePower().Should().Be(4);

        Choose(game, game.Alice, "Artifacts");
        await ScenarioKit.Cast(game, game.Alice, "Razor Barrier", "1W", bears);
        await game.ResolveAsync();
        game.CheckStateBasedActions();
        bears.GetEffectivePower().Should().Be(2);
        axe.Zone.Should().Be(ZoneType.Battlefield);

        Choose(game, game.Alice, "Black");
        await Use(game, game.Alice, Ready(game, game.Alice, "Mother of Runes"), "", 0, bears);
        Choose(game, game.Alice, "Red");
        await Use(game, game.Alice, Ready(game, game.Alice, "Mother of Runes"), "", 0, bears);
        (Protection.HasProtectionFromColor(bears, ManaColor.Black), Protection.HasProtectionFromColor(bears, ManaColor.Red)).Should().Be((true, true));

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);
        bears.Abilities.OfType<ProtectionAbility>().Should().BeEmpty("both end in cleanup (CR 514.2)");
    }

    // CR 702.16e, 702.16f, 509.1h: protection after blocks prevents the damage; the block stays.
    [Fact]
    public async Task ProtectionAfterBlocks_PreventsTheDamage_AndTheAttackerStaysBlocked()
    {
        using var game = new TestGame();
        var mother = Ready(game, game.Alice, "Mother of Runes");
        var bears = Ready(game, game.Alice, "Grizzly Bears");
        var giant = Ready(game, game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(bears, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new BlockerDeclaration(giant, bears)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            game.Script(game.Alice).QueueTargets([bears]);
            return new PriorityAction.ActivateAbility(Ability(mother), []);
        });
        Choose(game, game.Alice, "Red");

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        mother.IsTapped.Should().BeTrue();
        bears.Zone.Should().Be(ZoneType.Battlefield);
        game.Bob.LifeTotal.Should().Be(20, "it stays blocked");
    }

    // CR 613.7, 613.4b, 613.4c, 611.2c, 205.1b, 105.2c.
    [Fact]
    public async Task TheLaterSizeWins_CountersAndBonusesStandOnTop_AndALaterLandGetsNone()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var kamahl = Ready(game, game.Alice, "Kamahl, Fist of Krosa");
        var speaker = Ready(game, game.Alice, "Llanowar Loamspeaker");
        var land = Ready(game, game.Alice, "Forest");
        var other = Ready(game, game.Alice, "Forest");

        await Use(game, game.Alice, kamahl, "G", 0, land);
        await Use(game, game.Alice, speaker, "", 0, land);
        (land.GetEffectivePower(), land.GetEffectiveToughness()).Should().Be((3, 3));
        await Use(game, game.Alice, kamahl, "G", 0, land);
        (land.GetEffectivePower(), land.GetEffectiveToughness()).Should().Be((1, 1), "the later size wins (CR 613.7)");
        CurrentCharacteristics.HasSubtype(land, CardSubtype.Elemental).Should().BeTrue("the creature type of the earlier effect stays");
        CombatAbilities.HasHaste(land).Should().BeTrue();
        game.Services.Effects.EffectiveColors(land).Should().BeEmpty();

        land.Counters.Add(CounterType.PlusOnePlusOne, 1);
        await Use(game, game.Alice, kamahl, "2GGG", 1);
        (land.GetEffectivePower(), land.GetEffectiveToughness()).Should().Be((5, 5));
        await Use(game, game.Alice, kamahl, "G", 0, other);
        (other.GetEffectivePower(), other.GetEffectiveToughness()).Should().Be((1, 1), "it was no creature as the bonus resolved (CR 611.2c)");
        await Use(game, game.Alice, kamahl, "G", 0, land);
        (land.GetEffectivePower(), land.GetEffectiveToughness()).Should().Be((5, 5), "the size is set below the bonus (CR 613.4b, 613.4c)");

        await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", land);
        await game.ResolveAsync();
        land.MarkedDamage.Should().Be(3);
        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);
        land.Zone.Should().Be(ZoneType.Battlefield, "damage and the effects end together (CR 514.2)");
        CurrentCharacteristics.HasType(land, CardType.Creature).Should().BeFalse();
        land.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
    }

    // CR 302.6: the {T} ability of a creature without haste.
    [Theory]
    [InlineData("Vivify", "2G", false)]
    [InlineData("Hydroform", "GU", false)]
    [InlineData("Llanowar Loamspeaker", "", true)]
    public async Task ALandThatCameThisTurnTapsForManaOnlyWithHaste(string card, string mana, bool taps)
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library));
        game.SetTurn(game.Alice);
        var land = (Permanent)await game.EnterAsync(game.Alice, "Forest");
        if (mana.Length == 0) await Use(game, game.Alice, Ready(game, game.Alice, card), "", 0, land);
        else await ScenarioKit.Cast(game, game.Alice, card, mana, land);
        await game.ResolveAsync();

        CurrentCharacteristics.HasType(land, CardType.Creature).Should().BeTrue();
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(land, land.Abilities.OfType<IManaAbility>().First()))).Should().Be(taps);
    }

    // CR 509.1a, 509.1b, 611.2a: each activation is one more, before blocks only.
    [Theory]
    [InlineData("Mounted Archers", "WW", 2, 3)]
    [InlineData("Anurid Swarmsnapper", "1G1G", 2, 3)]
    [InlineData("Luminous Guardian", "2", 1, 2)]
    [InlineData("Palace Guard", "", 0, 3)]
    public async Task EachActivationAddsABlock(string card, string mana, int times, int blocks)
    {
        using var game = new TestGame();
        var blocker = Ready(game, game.Alice, card);
        var attackers = Enumerable.Range(0, 3).Select(_ => Ready(game, game.Bob, "Memnite")).ToList();
        game.Script(game.Bob).QueueAttackers(new CombatPlan([.. attackers.Select(a => new AttackerDeclaration(a, game.Alice))]));
        for (var i = 0; i < times; i++)
            game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
            {
                game.AddMana(game.Alice, mana[..(mana.Length / times)]);
                return new PriorityAction.ActivateAbility(Ability(blocker, card == "Luminous Guardian" ? 1 : 0), []);
            });
        game.Script(game.Alice).QueueBlockers(new BlockPlan([.. attackers.Take(blocks).Select(a => new BlockerDeclaration(blocker, a))]));
        var capacity = new List<long?>();
        game.Services.EventBus.Subscribe<Majik.Core.Domain.DomainEvents.BlockersDeclaredEvent>(
            _ => capacity.Add(game.Services.Effects.BlockingCapacity(blocker)));

        await game.PlayOnAsync(game.Bob, turn: 2, lastTurn: 2);

        capacity.Should().ContainSingle();
        if (times == 0) return;
        capacity.Should().Equal((long)blocks);
        game.Services.Effects.BlockingCapacity(blocker).Should().Be(1, "it ends in cleanup (CR 514.2)");
    }

    // CR 119.2, 119.4, 602.5b, 800.4a: paid life counts, of any one opponent, before the creature came, and after that player left.
    [Fact]
    public async Task ALossOfAnyOpponentCounts_BeforeTheCreatureCame_AndAfterThatPlayerLeft()
    {
        using var game = new TestGame(carol: new TestSeat(), dave: new TestSeat(Life: 7));
        game.SetTurn(game.Alice);
        var early = Ready(game, game.Alice, "Hired Claw");
        (await Use(game, game.Alice, early, "1R")).Should().BeFalse();
        await ScenarioKit.Cast(game, game.Alice, "Shock", "R", game.Alice);
        await game.ResolveAsync();
        (await Use(game, game.Alice, early, "")).Should().BeFalse("its controller is no opponent");

        var dave = game.Players[3];
        var bears = Ready(game, game.Bob, "Grizzly Bears");
        var dismember = game.Place(dave, "Dismember", ZoneType.Hand);
        game.SetTurn(dave);
        game.Script(dave).QueueManaFrom([], [ManaColor.Black, ManaColor.Black]);
        game.AddMana(dave, "1");
        (await game.CastAsync(dave, dismember, bears)).Should().BeTrue();
        dave.LifeTotal.Should().Be(3, "four life was paid (CR 119.4)");
        await game.ResolveAsync();

        var late = Ready(game, game.Alice, "Hired Claw");
        (await Use(game, game.Alice, late, "1R")).Should().BeTrue();
        (await Use(game, game.Alice, late, "1R")).Should().BeFalse("once each turn");
        late.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        game.SetTurn(game.Alice);
        await ScenarioKit.Cast(game, game.Alice, "Lightning Bolt", "R", dave);
        await game.ResolveAsync();
        dave.HasLost.Should().BeTrue();
        (await Use(game, game.Alice, early, "1R")).Should().BeTrue("the life was lost this turn all the same (CR 800.4i)");
    }

    // CR 113.6b, 602.5b.
    [Theory]
    [InlineData(true, "Bob", true)]
    [InlineData(true, "Alice", false)]
    [InlineData(true, null, false)]
    [InlineData(false, "Bob", false)]
    public async Task GutterbonesReturnsInItsOwnersTurnAfterAnOpponentsLoss(bool ownTurn, string? loser, bool returns)
    {
        using var game = new TestGame();
        game.SetTurn(ownTurn ? game.Alice : game.Bob);
        var bones = game.Place(game.Alice, "Gutterbones", ZoneType.Graveyard);
        if (loser is not null)
        {
            await ScenarioKit.Cast(game, game.Alice, "Shock", "R", loser == "Bob" ? game.Bob : game.Alice);
            await game.ResolveAsync();
        }
        (await Use(game, game.Alice, bones, "1B")).Should().Be(returns);
        bones.Zone.Should().Be(returns ? ZoneType.Hand : ZoneType.Graveyard);
        if (returns) ((Permanent)await game.EnterAsync(game.Alice, "Gutterbones")).IsTapped.Should().BeTrue();
    }

    // CR 702.46a: mana value 4 is more than soulshift 3 returns, so the Strider can't return itself.
    [Fact]
    public async Task MoonlitStriderSavesACreature_AndReturnsASmallerSpirit()
    {
        using var game = new TestGame();
        var strider = Ready(game, game.Alice, "Moonlit Strider");
        var bears = Ready(game, game.Alice, "Grizzly Bears");
        var spirit = game.Place(game.Alice, "Soilshaper", ZoneType.Graveyard);
        await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", bears);
        Choose(game, game.Alice, "Red");
        (await game.ActivateAsync(game.Alice, Ability(strider), bears)).Should().BeTrue();
        game.Script(game.Alice).QueueTargets([spirit]);
        game.Script(game.Alice).QueueYesNo(true);
        await game.ResolveAsync();

        strider.Zone.Should().Be(ZoneType.Graveyard);
        bears.Zone.Should().Be(ZoneType.Battlefield);
        spirit.Zone.Should().Be(ZoneType.Hand);
        game.Script(game.Alice).TargetRequestsSeen[^1].LegalCandidates.Should().Equal(spirit);
    }

    // CR 119.4: life that isn't there can't be paid.
    [Theory]
    [InlineData(2, true)]
    [InlineData(1, false)]
    [ExpectsContainedFault]
    public async Task ApostlesBlessingAsksTwoLifeForItsPhyrexianMana(int life, bool cast)
    {
        using var game = new TestGame(new TestSeat(Life: life));
        var bears = Ready(game, game.Alice, "Grizzly Bears");
        game.AddMana(game.Alice, "1");
        var card = game.Place(game.Alice, "Apostle's Blessing", ZoneType.Hand);
        game.Script(game.Alice).QueueManaFrom([], [ManaColor.White]);
        Func<Task<bool>> casting = () => game.CastAsync(game.Alice, card, bears);
        if (cast) (await casting()).Should().BeTrue();
        else await casting.Should().ThrowAsync<Majik.Core.Players.Agents.CastCancelledException>();
        game.Alice.LifeTotal.Should().Be(cast ? 0 : 1);
    }

    // CR 109.5, 608.2d: "your choice" is the caster's, though another player controls the creature.
    [Fact]
    public async Task TheCasterChooses_ForAnotherPlayersCreature()
    {
        using var game = new TestGame();
        var giant = Ready(game, game.Bob, "Hill Giant");
        Choose(game, game.Alice, "Black");
        Choose(game, game.Bob, "White");
        await ScenarioKit.Cast(game, game.Alice, "Stave Off", "W", giant);
        await game.ResolveAsync();
        Protection.HasProtectionFromColor(giant, ManaColor.Black).Should().BeTrue();
    }

    // CR 608.2b: a stolen creature is no longer one "you control", so the ability doesn't resolve and nobody is asked.
    [Fact]
    public async Task AStolenTargetAsksNobody()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var mother = Ready(game, game.Alice, "Mother of Runes");
        var bears = Ready(game, game.Alice, "Grizzly Bears");
        (await game.ActivateAsync(game.Alice, Ability(mother), bears)).Should().BeTrue();
        await ScenarioKit.Cast(game, game.Bob, "Act of Aggression", "3RR", bears);
        foreach (var player in game.Players) game.Script(player).QueueChoice(_ => throw new InvalidOperationException("asked"));
        await game.ResolveAsync();
        bears.Controller.Should().Be(game.Bob);
        bears.Abilities.OfType<ProtectionAbility>().Should().BeEmpty();
    }
}
