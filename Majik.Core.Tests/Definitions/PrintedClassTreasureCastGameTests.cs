using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Tests.Definitions;

/// <summary>
/// CR 603.4, 608.2h: Alchemist's Talent's level 3 line. A trigger on a cast that was paid with mana a Treasure
/// produced deals the spell's mana value to each opponent.
/// </summary>
public sealed partial class PrintedClassTreasureCastGameTests
{
    private const string Talent = "Alchemist's Talent";
    private const string Line = "Whenever you cast a spell, if mana from a Treasure was spent to cast it, "
        + "this Class deals damage equal to that spell's mana value to each opponent.";

    // CR 601.2i, 603.3: one firing for the cast, damage from the Class, none to the caster.
    [Fact]
    public async Task ASpellPaidWithTreasureManaDealsItsManaValueToEachOpponent()
    {
        using var game = new TestGame(carol: new());
        var talent = await TalentAtLevelThree(game);
        var dealt = game.Record<DamageDealtEvent>();

        var bears = await CastBears(game);

        var stack = game.Services.Stack.GetAll().ToArray();
        stack.Should().HaveCount(1, "the trigger is not put on the stack until a player would get priority");
        await PutTriggers(game);
        game.Services.Stack.GetAll().Should().HaveCount(2);
        game.Services.Stack.Top.Should().BeOfType<TriggeredAbility>("the trigger is above the spell");
        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Battlefield);
        Lives(game).Should().Equal(20, 18, 18);
        dealt.Should().HaveCount(2);
        dealt.Should().OnlyContain(e => ReferenceEquals(e.SourceCard, talent) && e.Amount == 2);

        // Every qualifying spell, not only the first of a turn.
        await CastBears(game);
        await game.ResolveAsync();
        Lives(game).Should().Equal(20, 16, 16);

        // Another player's turn, an instant.
        game.SetTurn(game.Bob);
        await Tap(game, game.Alice, Treasure(game, game.Alice), ManaColor.Red);
        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand), game.Carol))
            .Should().BeTrue();
        await game.ResolveAsync();
        Lives(game).Should().Equal(20, 15, 12);
    }

    // CR 601.2h: the units spent are one fact about one cast; a unit left over pays for another cast.
    [Fact]
    public async Task TwoTreasureUnitsGiveOneTriggerAndALeftoverUnitAnotherForItsOwnSpell()
    {
        using var game = new TestGame(carol: new());
        await TalentAtLevelThree(game);
        await Tap(game, game.Alice, Treasure(game, game.Alice), ManaColor.Green);
        await Tap(game, game.Alice, Treasure(game, game.Alice), ManaColor.Green);
        await Tap(game, game.Alice, Treasure(game, game.Alice), ManaColor.Green);

        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand))).Should().BeTrue();
        await PutTriggers(game);
        game.Services.Stack.GetAll().OfType<TriggeredAbility>().Should().ContainSingle();
        game.Services.Stack.GetAll().Should().HaveCount(2);
        await game.ResolveAsync();
        Lives(game).Should().Equal(20, 18, 18);

        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Llanowar Elves", ZoneType.Hand)))
            .Should().BeTrue();
        await game.ResolveAsync();
        Lives(game).Should().Equal(20, 17, 17);
    }

    [Fact]
    public async Task NothingTriggersWithoutASpellYouCastWithTreasureMana()
    {
        using var game = new TestGame(carol: new());
        var talent = await TalentAtLevelThree(game);

        // Mana of another source.
        await Tap(game, game.Alice, (Permanent)game.Place(game.Alice, "Mountain"), ManaColor.Red);
        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Goblin Balloon Brigade", ZoneType.Hand)))
            .Should().BeTrue();
        await Quiet(game);

        // Floating Treasure mana, and a spell that costs nothing.
        await Tap(game, game.Alice, Treasure(game, game.Alice), ManaColor.Red);
        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Ornithopter", ZoneType.Hand))).Should().BeTrue();
        await Quiet(game);
        game.Alice.EmptyManaPool();

        // A cast that cannot be paid for is taken back.
        await Tap(game, game.Alice, Treasure(game, game.Alice), ManaColor.Green);
        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand))).Should().BeFalse();
        await Quiet(game);
        game.Alice.EmptyManaPool();

        // Another caster.
        game.SetTurn(game.Bob);
        await Tap(game, game.Bob, Treasure(game, game.Bob), ManaColor.Red);
        (await game.CastAsync(game.Bob, game.Place(game.Bob, "Goblin Balloon Brigade", ZoneType.Hand)))
            .Should().BeTrue();
        await Quiet(game);

        Lives(game).Should().Equal(20, 20, 20);
        talent.ClassState!.CurrentLevel.Should().Be(3);
    }

    // CR 717.2a: the line is the Class's at level 3 only; paying to level up casts nothing.
    [Fact]
    public async Task TheAbilityIsNotThereBelowLevelThreeAndPayingToLevelIsNoCast()
    {
        using var game = new TestGame();
        var talent = await game.EnterAsync(game.Alice, BuildTalent(game));
        await game.ResolveAsync();
        await LevelUp(game, talent, "{1}{R}: Level 2", "1R");
        await CastBears(game);
        await Quiet(game);

        for (var i = 0; i < 4; i++) await Tap(game, game.Alice, Treasure(game, game.Alice), ManaColor.Green);
        await Tap(game, game.Alice, Treasure(game, game.Alice), ManaColor.Red);
        (await game.ActivateAsync(game.Alice, Bar(talent, "{4}{R}: Level 3"))).Should().BeTrue();
        await Quiet(game);

        talent.ClassState!.CurrentLevel.Should().Be(3);
        Lives(game).Should().Equal(20, 20);
    }

    // CR 107.3, 202.3e, 601.2f: the mana value, never the amount paid.
    [Theory]
    [InlineData("Blaze", "", 3, 4, 4)]
    [InlineData("Walking Ballista", "", 2, 4, 4)]
    [InlineData("Skizzik", "kicked", null, 5, 4)]
    [InlineData("Lightning Strike", "Goblin Electromancer", null, 1, 2)]
    [InlineData("Grizzly Bears", "Sphere of Resistance", null, 3, 2)]
    [InlineData("Ornithopter", "Sphere of Resistance", null, 1, 0)]
    public async Task TheDamageIsTheSpellsManaValue(string name, string with, int? x, int treasures, int damage)
    {
        using var game = new TestGame(carol: new());
        await TalentAtLevelThree(game);
        if (with is "Goblin Electromancer" or "Sphere of Resistance") game.Place(game.Alice, with);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        // Every pip of these costs is red, green or generic; the last Treasure pays the coloured one.
        for (var i = 0; i < treasures; i++)
            await Tap(game, game.Alice, Treasure(game, game.Alice),
                name == "Grizzly Bears" ? ManaColor.Green : ManaColor.Red);
        if (x is { } value) game.Script(game.Alice).QueueX(value);

        object[] targets = name is "Blaze" or "Lightning Strike" ? [game.Alice] : [];
        foreach (var target in targets) game.Script(game.Alice).QueueTargets([target]);
        var additional = with == "kicked"
            ? Majik.Core.Game.Offering.CastOptions.Candidates(game.Alice, game.Context())
                .Single(option => ReferenceEquals(option.Card, spell) && option.Kind == "Kicked").Additional
            : null;
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [], AdditionalCosts: additional)))
            .Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue("the test pays with exactly these Treasures");
        await PutTriggers(game);
        game.Services.Stack.GetAll().OfType<TriggeredAbility>()
            .Count(t => t.TriggeringSpellManaValue == damage).Should().Be(1);
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(20 - damage);
        game.Carol.LifeTotal.Should().Be(20 - damage);
    }

    // CR 601.2a, 702.34a: a spell cast from a graveyard for its flashback cost.
    [Fact]
    public async Task ACastFromTheGraveyardForAnotherCostQualifies()
    {
        using var game = new TestGame(alice: new(Deck: ["Island", "Island", "Island"]));
        await TalentAtLevelThree(game);
        var twice = game.Place(game.Alice, "Think Twice", ZoneType.Graveyard);
        for (var i = 0; i < 3; i++) await Tap(game, game.Alice, Treasure(game, game.Alice), ManaColor.Blue);

        var way = Majik.Core.Game.Offering.CastOptions.Candidates(game.Alice, game.Context())
            .Single(option => ReferenceEquals(option.Card, twice));
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(twice, [], AlternativeCost: way.Alternative)))
            .Should().BeTrue();
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(18);
    }

    // CR 400.7, 608.2h: the spell is countered before the trigger resolves.
    [Fact]
    public async Task ASpellThatLeftTheStackStillGivesItsManaValue()
    {
        using var game = new TestGame(carol: new());
        await TalentAtLevelThree(game);
        var bears = await CastBears(game);
        await PutTriggers(game);
        game.AddMana(game.Bob, "UU");
        var counter = game.Place(game.Bob, "Counterspell", ZoneType.Hand);
        (await game.CastAsync(game.Bob, counter,
            game.Services.Stack.GetAll().OfType<Spell>().Single(s => s.Card == bears))).Should().BeTrue();

        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Graveyard);
        Lives(game).Should().Equal(20, 18, 18);
    }

    // CR 603.3: each firing keeps its own spell's value.
    [Fact]
    public async Task OverlappingCastsEachKeepTheirOwnValue()
    {
        using var game = new TestGame(carol: new());
        await TalentAtLevelThree(game);
        await CastBears(game);
        await PutTriggers(game);
        await Tap(game, game.Alice, Treasure(game, game.Alice), ManaColor.Red);
        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand), game.Alice))
            .Should().BeTrue();
        await PutTriggers(game);
        game.Services.Stack.GetAll().OfType<TriggeredAbility>().Select(t => t.TriggeringSpellManaValue)
            .Should().BeEquivalentTo(new int?[] { 2, 1 });

        await game.ResolveAsync();

        Lives(game).Should().Equal(17, 17, 17);
    }

    // CR 707.10: a copy put on the stack is not cast.
    [Fact]
    public async Task ACopyOfTheSpellGivesNoNewTrigger()
    {
        using var game = new TestGame(carol: new());
        await TalentAtLevelThree(game);
        await Tap(game, game.Alice, Treasure(game, game.Alice), ManaColor.Red);
        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand), game.Alice))
            .Should().BeTrue();
        await PutTriggers(game);
        using (game.Game.EnterScope())
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack,
                game.Services.Stack.GetAll().OfType<Spell>().Single(), game.Alice);

        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(19);
    }

    // CR 113.7a, 603.3a: the ability on the stack is its controller's, whatever becomes of the Class.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheFiredAbilityOutlivesTheClassAndKeepsItsController(bool leaves)
    {
        using var game = new TestGame(carol: new());
        var talent = await TalentAtLevelThree(game);
        await CastBears(game);
        await PutTriggers(game);

        using (game.Game.EnterScope())
        {
            if (leaves)
                game.Services.Zones.MoveCard(talent, ZoneType.Battlefield, ZoneType.Exile, game.Alice);
            else
                talent.ChangeController(game.Bob);
        }
        await game.ResolveAsync();

        Lives(game).Should().Equal(20, 18, 18);
    }

    [Fact]
    public async Task TwoClassesTriggerSeparately()
    {
        using var game = new TestGame(carol: new());
        await TalentAtLevelThree(game);
        await TalentAtLevelThree(game);

        await CastBears(game);
        await PutTriggers(game);
        game.Services.Stack.GetAll().OfType<TriggeredAbility>().Should().HaveCount(2);
        await game.ResolveAsync();

        Lives(game).Should().Equal(20, 16, 16);
    }

    // CR 800.4a: a player who has left is no longer an opponent to damage.
    [Fact]
    public async Task APlayerWhoConcededBeforeResolutionIsNotDamaged()
    {
        using var game = new TestGame(carol: new());
        await TalentAtLevelThree(game);
        await CastBears(game);
        await PutTriggers(game);

        game.Game.Leave(game.Carol, Majik.Core.Game.LeaveReason.Conceded);
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(18);
        game.Carol.LifeTotal.Should().Be(20);
    }

    // CR 120.4, 704.5a: every opponent is dealt the damage at once.
    [Fact]
    public async Task LethalDamageTakesBothOpponentsTogether()
    {
        using var game = new TestGame(carol: new());
        await TalentAtLevelThree(game);
        game.Bob.LoseLife(18);
        game.Carol.LoseLife(18);
        await CastBears(game);

        await game.ResolveAsync();
        game.CheckStateBasedActions();

        game.Bob.HasLost.Should().BeTrue();
        game.Carol.HasLost.Should().BeTrue();
        game.Alice.HasLost.Should().BeFalse();
    }

    // CR 615: prevention for one recipient leaves the others' damage.
    [Fact]
    public async Task PreventionForOneOpponentLeavesTheOthers()
    {
        using var game = new TestGame(carol: new());
        await TalentAtLevelThree(game);
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (intent, _) => ReferenceEquals(intent.Target, game.Carol),
            (intent, _) => null));
        await CastBears(game);

        await game.ResolveAsync();

        Lives(game).Should().Equal(20, 18, 20);
    }

    [Fact]
    public void TheLevelThreeLineIsReadUnderItsBar()
    {
        using var game = new TestGame();
        var talent = BuildTalent(game);

        talent.AbilitiesOfEveryFace.OfType<UnreadSectionLine>().Select(line => line.Text)
            .Should().NotContain(Line);
    }

    [Theory]
    [InlineData(Line + " Draw a card.")]
    [InlineData("Whenever you cast a creature spell, if mana from a Treasure was spent to cast it, this Class deals damage equal to that spell's mana value to each opponent.")]
    [InlineData("Whenever a player casts a spell, if mana from a Treasure was spent to cast it, this Class deals damage equal to that spell's mana value to each opponent.")]
    [InlineData("Whenever you cast a spell, if mana from a Treasure was spent to cast it, this Class deals damage equal to that spell's mana value to any target.")]
    [InlineData("Whenever you cast a spell, this Class deals damage equal to that spell's mana value to each opponent.")]
    [InlineData("Whenever you cast a spell, if mana from a Treasure was spent to cast it, this Class deals 2 damage to each opponent.")]
    [InlineData("\"" + Line + "\"")]
    public async Task LookalikesUnderTheBarStayUnread(string text)
    {
        using var game = new TestGame();
        var print = new CardEntity
        {
            Name = "Test Class",
            TypeLine = "Enchantment — Class",
            OracleText = "{1}{R}: Level 2\n" + text,
            Layout = "class",
        };
        var card = (Permanent)DefinitionBuild.Build(print.Print, game.Alice);

        card.AbilitiesOfEveryFace.OfType<UnreadSectionLine>().Should().NotBeEmpty();
        await Task.CompletedTask;
    }

    private static Permanent BuildTalent(TestGame game) => (Permanent)DefinitionBuild.Build(
        EmbeddedCardRepository.Shared.GetByName(Talent)!.Print, game.Alice);

    private static async Task<Permanent> TalentAtLevelThree(TestGame game)
    {
        var talent = await game.EnterAsync(game.Alice, BuildTalent(game));
        await game.ResolveAsync();
        await LevelUp(game, talent, "{1}{R}: Level 2", "1R");
        await LevelUp(game, talent, "{4}{R}: Level 3", "4R");
        return talent;
    }

    private static ActivatedAbility Bar(Permanent talent, string bar) =>
        talent.Abilities.OfType<ActivatedAbility>().Single(ability => ability.Label == bar);

    private static async Task LevelUp(TestGame game, Permanent talent, string bar, string mana)
    {
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, mana);
        (await game.ActivateAsync(game.Alice, Bar(talent, bar))).Should().BeTrue();
        await game.ResolveAsync();
    }

    private static Permanent Treasure(TestGame game, Player owner)
    {
        var treasure = (Permanent)TokenFactory.CreateTreasure(owner);
        if (treasure.Zone != ZoneType.Battlefield) game.Place(owner, treasure);
        return treasure;
    }

    private static async Task Tap(TestGame game, Player player, Permanent source, ManaColor color)
    {
        var ability = source.Abilities.OfType<IManaAbility>().First(a => ManaCounts.Of(a.ManaGenerated)[color] > 0);
        (await game.ActAsync(player, new PriorityAction.ActivateManaAbility(source, ability))).Should().BeTrue();
    }

    /// <summary>Grizzly Bears paid with one Forest and one Treasure.</summary>
    private static async Task<Card> CastBears(TestGame game)
    {
        await Tap(game, game.Alice, (Permanent)game.Place(game.Alice, "Forest"), ManaColor.Green);
        await Tap(game, game.Alice, Treasure(game, game.Alice), ManaColor.Red);
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        (await game.CastAsync(game.Alice, bears)).Should().BeTrue();
        return bears;
    }

    private static async Task PutTriggers(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
    }

    private static async Task Quiet(TestGame game)
    {
        await PutTriggers(game);
        game.Services.Stack.GetAll().OfType<TriggeredAbility>().Should().BeEmpty();
        await game.ResolveAsync();
    }

    private static int[] Lives(TestGame game) => game.Players.Select(player => player.LifeTotal).ToArray();
}
