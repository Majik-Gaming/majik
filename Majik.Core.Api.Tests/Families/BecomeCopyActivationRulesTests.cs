using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What the rules make of a permanent that is a copy until end of turn: state-based actions, combat, attachments,
/// triggers and later copies (CR 506.4, 704.5, 707.2, 707.3), at two and four seats.</summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed class BecomeCopyActivationRulesTests
{
    private const string Planet = "Shore Leave Planet";
    private const string Mirror = "Mirage Mirror";
    private const string Impossible = "Impossible Man";

    private static readonly string[] Library = ["Island", "Island", "Island", "Island", "Island"];

    private static TestGame Table(int seats)
    {
        var seat = new TestSeat(Deck: Library);
        return seats == 4 ? new TestGame(seat, seat, seat, dave: seat) : new TestGame(seat, seat);
    }

    private static Permanent Put(TestGame game, Player player, string name)
    {
        var permanent = (Permanent)game.Place(player, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }

    private static ActivatedAbility Copying(Permanent source) => source.Abilities.OfType<ActivatedAbility>().Single(
        a => a.Definition is ActivatedAbilityDef { Effect: EffectDef.BecomeCopy });

    private static string CostOf(Permanent source) => source.Name switch { Planet => "4U", Mirror => "2", _ => "2U" };

    private static async Task Become(TestGame game, Permanent source, Permanent target)
    {
        game.AddMana(source.Controller!, CostOf(source));
        (await game.ActivateAsync(source.Controller!, Copying(source), target)).Should().BeTrue();
        await game.ResolveAsync();
    }

    private static string NameOf(TestGame game, Permanent permanent) => game.Services.Effects.Compute(permanent).Name;

    /// <summary>One permanent on the battlefield is copied (CR 707.2). A card elsewhere, several targets, a copy with no end and
    /// the ability the copy keeps are other instructions.</summary>
    [Theory]
    [InlineData("target creature until end of turn", true)]
    [InlineData("target creature card in your graveyard until end of turn", false)]
    [InlineData("up to one target creature until end of turn", false)]
    [InlineData("target up to two creatures until end of turn", false)]
    [InlineData("two target creatures until end of turn", false)]
    [InlineData("target creature", false)]
    [InlineData("target creature until end of turn, except it has this ability", false)]
    [InlineData("target spell until end of turn", false)]
    [InlineData("target player until end of turn", false)]
    public void OnlyACopyOfOnePermanentUntilEndOfTurnIsRead(string copied, bool read)
    {
        var line = $"{{2}}: This artifact becomes a copy of {copied}.";
        (new SimpleActivationFamily().Read(new() { Name = "Fixture", TypeLine = "Artifact", OracleText = line }, line) is not null)
            .Should().Be(read);
    }

    /// <summary>CR 704.5j: the Mirror that becomes a second of its controller's legend leaves one of the two; another player's
    /// legend is no second.</summary>
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task ACopyOfALegendMeetsTheLegendRuleOnlyForItsController(int seats, bool own)
    {
        using var game = Table(seats);
        var mirror = Put(game, game.Alice, Mirror);
        var legend = Put(game, own ? game.Alice : game.Game.PlayersAsSetUp[seats - 1], "Isamaru, Hound of Konda");
        await Become(game, mirror, legend);
        game.CheckStateBasedActions();
        new[] { mirror, legend }.Count(p => p.Zone == ZoneType.Battlefield).Should().Be(own ? 1 : 2);
    }

    /// <summary>CR 306.5b, 704.5i: it did not enter, so it has no loyalty counters and dies; counters it has are its loyalty.</summary>
    [Theory]
    [InlineData(2, 0)]
    [InlineData(4, 0)]
    [InlineData(2, 2)]
    [InlineData(4, 2)]
    public async Task ACopyOfAPlaneswalkerHasOnlyTheLoyaltyCountersItHad(int seats, int counters)
    {
        using var game = Table(seats);
        var man = Put(game, game.Alice, Impossible);
        var walker = Put(game, game.Game.PlayersAsSetUp[seats - 1], "Liliana of the Veil");
        if (counters > 0) using (game.Game.EnterScope()) man.Counters.Add(CounterType.Loyalty, counters);

        await Become(game, man, walker);
        game.CheckStateBasedActions();

        man.Zone.Should().Be(counters == 0 ? ZoneType.Graveyard : ZoneType.Battlefield);
        walker.Zone.Should().Be(ZoneType.Battlefield);
        if (counters == 0) return;
        game.SetTurn(game.Alice);
        var up = man.Abilities.OfType<LoyaltyAbility>().First(a => a.LoyaltyChange > 0);
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateLoyaltyAbility(up, []))).Should().BeTrue();
        man.Counters.Count(CounterType.Loyalty).Should().Be(counters + 1);
        await game.ResolveAsync();
        await game.RunTurnAsync(game.Alice);
        man.Zone.Should().Be(ZoneType.Battlefield, "a creature again: loyalty no longer matters");
        (man.GetEffectivePower(), man.GetEffectiveToughness()).Should().Be((1, 4));
    }

    /// <summary>CR 310.4b, 704.5v: the same for a battle and defense counters.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfABattleHasNoDefenseAndDies(int seats)
    {
        using var game = Table(seats);
        var man = Put(game, game.Alice, Impossible);
        var battle = (Permanent)await game.EnterAsync(game.Game.PlayersAsSetUp[seats - 1], "Invasion of Zendikar");
        await game.ResolveAsync();
        await Become(game, man, battle);
        game.CheckStateBasedActions();
        man.Zone.Should().Be(ZoneType.Graveyard);
        battle.Zone.Should().Be(ZoneType.Battlefield);
    }

    /// <summary>CR 707.2, 305.6: a copy of a land taps for its mana, is no artifact and was not played.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfALandTapsForItsManaUntilTheTurnEnds(int seats)
    {
        using var game = Table(seats);
        var mirror = Put(game, game.Alice, Mirror);
        var land = Put(game, game.Game.PlayersAsSetUp[seats - 1], "Mountain");
        await Become(game, mirror, land);

        game.Services.Effects.Compute(mirror).Types.Should().Equal(CardType.Land);
        var tap = EffectiveManaAbilities.For(mirror, game.Services.Effects, game.Alice).Single();
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(mirror, tap))).Should().BeTrue();
        game.Alice.ManaPool.Counts.Red.Should().Be(1);
        await game.RunTurnAsync(game.Alice);
        NameOf(game, mirror).Should().Be(Mirror);
        EffectiveManaAbilities.For(mirror, game.Services.Effects, game.Alice).Should().BeEmpty();
    }

    /// <summary>CR 506.4: an attacker that stops being a creature is removed from combat and deals no damage; one that becomes
    /// another creature goes on attacking with what it is now.</summary>
    [Theory]
    [InlineData(2, "Mountain", 0)]
    [InlineData(4, "Mountain", 0)]
    [InlineData(2, "Craw Wurm", 6)]
    [InlineData(4, "Craw Wurm", 6)]
    public async Task AnAttackerThatBecomesACopyStaysInCombatOnlyAsACreature(int seats, string target, int damage)
    {
        using var game = Table(seats);
        var man = Put(game, game.Alice, Impossible);
        var other = Put(game, game.Bob, target);
        other.Tap();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(man, game.Bob)]));
        var ability = Copying(man);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, context =>
        {
            game.AddMana(game.Alice, "2U");
            game.Script(game.Alice).QueueTargets([other]);
            return new PriorityAction.ActivateAbility(ability, []);
        });
        var life = game.Bob.LifeTotal;

        await game.RunTurnAsync(game.Alice);

        game.Bob.LifeTotal.Should().Be(life - damage);
        NameOf(game, man).Should().Be(Impossible);
    }

    /// <summary>A noncreature that became a creature before attackers attacks; damage it took wears off as the copy ends
    /// (CR 514.2), and it stays tapped.</summary>
    [Theory]
    [InlineData(2, Mirror)]
    [InlineData(4, Planet)]
    public async Task ANoncreatureAttacksAsTheCreatureItCopies(int seats, string name)
    {
        using var game = Table(seats);
        var source = Put(game, game.Alice, name);
        var wurm = Put(game, game.Alice, "Craw Wurm");
        var blocker = Put(game, game.Bob, "Hill Giant");
        var ability = Copying(source);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.AddMana(game.Alice, CostOf(source));
            game.Script(game.Alice).QueueTargets([wurm]);
            return new PriorityAction.ActivateAbility(ability, []);
        });
        game.Script(game.Alice).QueueAttackers(eligible =>
        {
            eligible.Should().Contain(source);
            return new CombatPlan([new(source, game.Bob)]);
        });
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(blocker, source)]));

        await game.RunTurnAsync(game.Alice);

        blocker.Zone.Should().Be(ZoneType.Graveyard);
        source.Zone.Should().Be(ZoneType.Battlefield);
        source.IsTapped.Should().BeTrue();
        source.MarkedDamage.Should().Be(0);
        source.IsEffectivelyCreature().Should().BeFalse();
    }

    /// <summary>CR 704.5n: a copy of an Equipment comes off as it stops being one.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfAnEquipmentEquipsAndComesOffAsItEnds(int seats)
    {
        using var game = Table(seats);
        var mirror = Put(game, game.Alice, Mirror);
        var sword = Put(game, game.Game.PlayersAsSetUp[seats - 1], "Short Sword");
        var bear = Put(game, game.Alice, "Grizzly Bears");
        await Become(game, mirror, sword);
        game.AddMana(game.Alice, "1");
        (await game.ActivateAsync(game.Alice, mirror.Abilities.OfType<ActivatedAbility>().Single(), bear)).Should().BeTrue();
        await game.ResolveAsync();
        (mirror.AttachedTo, bear.GetEffectivePower()).Should().Be((bear, 3));

        await game.RunTurnAsync(game.Alice);

        mirror.AttachedTo.Should().BeNull();
        bear.GetEffectivePower().Should().Be(2);
        mirror.Zone.Should().Be(ZoneType.Battlefield);
    }

    /// <summary>CR 707.2, 603.10a: a dies trigger and a static ability are the copy's while it is one, for its controller.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCopysTriggerAndStaticAbilityWorkForItsControllerAndEnd(int seats)
    {
        using var game = Table(seats);
        var last = game.Game.PlayersAsSetUp[seats - 1];
        var mirror = Put(game, game.Alice, Mirror);
        var bear = Put(game, game.Alice, "Grizzly Bears");
        var theirs = Put(game, last, "Hill Giant");
        var anthem = Put(game, last, "Glorious Anthem");
        await Become(game, mirror, anthem);
        (bear.GetEffectivePower(), theirs.GetEffectivePower()).Should().Be((3, 4), "each anthem helps its own controller");
        await game.RunTurnAsync(game.Alice);
        bear.GetEffectivePower().Should().Be(2);

        var traveler = Put(game, last, "Doomed Traveler");
        await Become(game, mirror, traveler);
        game.Leave(mirror, ZoneType.Graveyard);
        await game.ResolveAsync();
        game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Count(p => p.IsToken).Should().Be(1);
        last.Zones.Battlefield.GetCards().OfType<Permanent>().Count(p => p.IsToken).Should().Be(0);
        mirror.Name.Should().Be(Mirror);
    }

    /// <summary>CR 707.2, 707.3: the values are taken as it resolves and are copiable: what copies the copy is what the copy is,
    /// with the exceptions, and keeps them after the first copy ends or its original is gone.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfTheCopyHasItsExceptionsAndOutlivesIt(int seats)
    {
        using var game = Table(seats);
        var man = Put(game, game.Alice, Impossible);
        var planet = Put(game, game.Alice, Planet);
        var clone = (Permanent)game.Place(game.Alice, "Clone", ZoneType.Hand);
        var giant = Put(game, game.Alice, "Hill Giant");
        await Become(game, planet, giant);
        await Become(game, man, planet);

        var second = game.Services.Effects.Compute(man);
        second.Name.Should().Be(Impossible);
        second.Types.Should().BeEquivalentTo([CardType.Artifact, CardType.Creature]);
        second.Subtypes.Should().Contain([CardSubtype.Giant, CardSubtype.Robot]);
        (man.GetEffectivePower(), man.GetEffectiveToughness()).Should().Be((3, 3));

        game.Script(game.Alice).QueueFromPile(_ => planet);
        game.AddMana(game.Alice, "3U");
        (await game.CastAsync(game.Alice, clone)).Should().BeTrue();
        await game.ResolveAsync();
        game.Leave(giant, ZoneType.Graveyard);
        game.Services.Effects.Compute(planet).Name.Should().Be("Hill Giant", "its values were taken as it resolved");
        await game.RunTurnAsync(game.Alice);

        NameOf(game, planet).Should().Be(Planet);
        NameOf(game, man).Should().Be(Impossible);
        clone.Zone.Should().Be(ZoneType.Battlefield);
        var lasting = game.Services.Effects.Compute(clone);
        lasting.Name.Should().Be("Hill Giant");
        lasting.Subtypes.Should().Contain(CardSubtype.Robot);
    }

    /// <summary>CR 707.2, 604.3: a size its own ability defines is counted by the copy, for as long as it is one.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyCountsADefinedSizeItself(int seats)
    {
        using var game = Table(seats);
        var planet = Put(game, game.Alice, Planet);
        game.Place(game.Bob, "Mountain", ZoneType.Graveyard);
        var goyf = Put(game, game.Alice, "Tarmogoyf");
        await Become(game, planet, goyf);
        (planet.GetEffectivePower(), planet.GetEffectiveToughness()).Should().Be((1, 2));
        game.Place(game.Bob, "Lightning Bolt", ZoneType.Graveyard);
        (planet.GetEffectivePower(), planet.GetEffectiveToughness()).Should().Be((2, 3));
    }

    /// <summary>CR 707.2, 110.2: a change of control and the original leaving end no copy, and the ability is its new controller's.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOutlivesItsOriginalAndAChangeOfControl(int seats)
    {
        using var game = Table(seats);
        var mirror = Put(game, game.Alice, Mirror);
        var last = game.Game.PlayersAsSetUp[seats - 1];
        var giant = Put(game, last, "Hill Giant");
        await Become(game, mirror, giant);
        game.Services.Effects.Register(ControlEffects.Gain(mirror, game.Bob));
        mirror.Controller.Should().Be(game.Bob);
        NameOf(game, mirror).Should().Be("Hill Giant", "control is not a copiable value and ends no copy");
        game.Leave(giant, ZoneType.Exile);
        NameOf(game, mirror).Should().Be("Hill Giant");
        await game.RunTurnAsync(game.Alice);
        NameOf(game, mirror).Should().Be(Mirror);
        await Become(game, mirror, Put(game, game.Alice, "Grizzly Bears"));
        NameOf(game, mirror).Should().Be("Grizzly Bears");
    }

    /// <summary>CR 709.5, 707.2: unlocked doors are not copiable values: the copy of a Room has neither door open.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfARoomHasNoDoorOpen(int seats)
    {
        using var game = Table(seats);
        var mirror = Put(game, game.Alice, Mirror);
        var room = Put(game, game.Game.PlayersAsSetUp[seats - 1], "Bottomless Pool // Locker Room");
        using (game.Game.EnterScope()) { room.SetDoor(0, true); room.SetDoor(1, true); }
        await Become(game, mirror, room);
        mirror.UnlockedDoors.Should().Be(FaceSelection.Neither);
        mirror.Zone.Should().Be(ZoneType.Battlefield);
        game.Services.Effects.Compute(mirror).Types.Should().Equal(CardType.Enchantment);
        await game.RunTurnAsync(game.Alice);
        NameOf(game, mirror).Should().Be(Mirror);
        room.UnlockedDoors.Should().Be(FaceSelection.Both);
    }

    /// <summary>CR 717.2d, 707.2: a class's level is not a copiable value: the copy of a level 2 Class is level 1, and its
    /// controller can pay for level 2.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfAClassIsLevelOneAndGainsLevels(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        var mirror = Put(game, game.Alice, Mirror);
        var talent = Put(game, game.Game.PlayersAsSetUp[seats - 1], "Innkeeper's Talent");
        using (game.Game.EnterScope()) talent.ClassState!.LevelUpTo(2).Should().BeTrue();
        await Become(game, mirror, talent);
        mirror.ClassState?.CurrentLevel.Should().Be(1);
        var bear = Put(game, game.Alice, "Grizzly Bears");
        using (game.Game.EnterScope()) bear.Counters.Add(CounterType.PlusOnePlusOne, 1);
        bear.HasEffectiveKeyword("Ward").Should().BeFalse("level 2 gives ward");
        var two = mirror.Abilities.OfType<ActivatedAbility>().First(a => a.CanActivateNow(game.Alice, game.Context(game.Alice)));
        game.AddMana(game.Alice, "G");
        (await game.ActivateAsync(game.Alice, two)).Should().BeTrue();
        await game.ResolveAsync();
        bear.HasEffectiveKeyword("Ward").Should().BeTrue();
        game.Script(game.Alice).QueueTargets([bear]);
        await game.RunTurnAsync(game.Alice);
        bear.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2, "its level 1 ability, at the beginning of combat");
        bear.HasEffectiveKeyword("Ward").Should().BeFalse();
        await Become(game, mirror, talent);
        NameOf(game, mirror).Should().Be("Innkeeper's Talent");
    }

    /// <summary>CR 715.3c, 715.4: a copy made in the upkeep gets a lore counter as the main phase begins, and its first chapter
    /// triggers for its controller.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfASagaMadeInTheUpkeepReachesItsFirstChapter(int seats)
    {
        using var game = Table(seats);
        var mirror = Put(game, game.Alice, Mirror);
        var saga = Put(game, game.Game.PlayersAsSetUp[seats - 1], "The Elder Dragon War");
        var bears = game.Players.Where(p => p != game.Alice).Select(p => Put(game, p, "Grizzly Bears")).ToList();
        var ability = Copying(mirror);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            game.AddMana(game.Alice, "2");
            game.Script(game.Alice).QueueTargets([saga]);
            return new PriorityAction.ActivateAbility(ability, []);
        });

        await game.RunTurnAsync(game.Alice);

        bears.Should().OnlyContain(bear => bear.Zone == ZoneType.Graveyard, "2 damage to each creature");
        game.Players.Should().OnlyContain(p => p.LifeTotal == (p == game.Alice ? 20 : 18), "and to each opponent of its controller");
        mirror.Counters.Count(CounterType.Lore).Should().Be(1);
        NameOf(game, mirror).Should().Be(Mirror);
        mirror.Zone.Should().Be(ZoneType.Battlefield);
    }
}
