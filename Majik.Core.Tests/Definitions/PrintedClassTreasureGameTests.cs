using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Definitions;

public sealed class PrintedClassTreasureGameTests
{
    private const string Talent = "Alchemist's Talent";
    private const string Entry = "When this Class enters, create two tapped Treasure tokens.";
    private const string LevelTwoBar = "{1}{R}: Level 2";
    private const string LevelThreeBar = "{4}{R}: Level 3";

    // CR 603.6a, 716.3, 111.10a and 614.16.
    [Fact]
    public async Task PrintedEntryCreatesTwoTappedTreasures()
    {
        using var game = new TestGame();
        var talent = BuildTalent(game);

        await game.EnterAsync(game.Alice, talent);
        PutEntryOnStack(game).Controller.Should().BeSameAs(game.Alice);
        Treasures(game.Alice).Should().BeEmpty();
        await game.ResolveAsync();

        CheckTappedTreasures(game.Alice, 2);
        Treasures(game.Bob).Should().BeEmpty();
    }

    [Fact]
    public async Task SimultaneousClassEntriesCreateSeparateBatches()
    {
        using var game = new TestGame();
        var first = game.Place(game.Alice, BuildTalent(game), ZoneType.Hand);
        var second = game.Place(game.Alice, BuildTalent(game), ZoneType.Hand);
        var batches = new List<int>();
        game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (intent, _) => intent.Controller == game.Alice,
            (intent, _) => { batches.Add(intent.Count); return intent; }));

        game.Services.Zones.MoveCardsTo([
            new ZoneMove(first, ZoneType.Battlefield, game.Alice),
            new ZoneMove(second, ZoneType.Battlefield, game.Alice),
        ]);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        game.Services.Stack.GetAll().Should().HaveCount(2);
        await game.ResolveAsync();

        batches.Should().Equal(2, 2);
        CheckTappedTreasures(game.Alice, 4);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StackedEntryKeepsItsControllerAfterTheClassIsStolenOrLeaves(bool leaves)
    {
        using var game = new TestGame(carol: new());
        await game.EnterAsync(game.Bob, "Doubling Season");
        var talent = game.Place(game.Alice, BuildTalent(game), ZoneType.Hand);
        game.Services.Zones.MoveCard(talent, ZoneType.Hand, ZoneType.Battlefield, game.Bob);
        PutEntryOnStack(game).Controller.Should().BeSameAs(game.Bob);

        if (leaves)
            game.Services.Zones.MoveCard(talent, ZoneType.Battlefield, ZoneType.Exile, game.Bob);
        else
            talent.ChangeController(game.Carol);
        await game.ResolveAsync();

        CheckTappedTreasures(game.Bob, 4);
        Treasures(game.Alice).Should().BeEmpty();
        Treasures(game.Carol).Should().BeEmpty();
    }

    [Fact]
    public async Task CounteringTheEntryLeavesTheClassAtLevelOneWithNoTreasures()
    {
        using var game = new TestGame();
        var talent = await game.EnterAsync(game.Alice, BuildTalent(game));

        game.Services.Stack.Remove(PutEntryOnStack(game)).Should().BeTrue();
        await game.ResolveAsync();

        talent.Zone.Should().Be(ZoneType.Battlefield);
        Level(talent).Should().Be(1);
        Treasures(game.Alice).Should().BeEmpty();
    }

    [Theory]
    [InlineData("W", ManaColor.White, "Elite Vanguard")]
    [InlineData("U", ManaColor.Blue, "Merfolk of the Pearl Trident")]
    [InlineData("B", ManaColor.Black, "Typhoid Rats")]
    [InlineData("R", ManaColor.Red, "Goblin Balloon Brigade")]
    [InlineData("G", ManaColor.Green, "Llanowar Elves")]
    public async Task EachTreasureCanPayOneColoredPipOnceAfterUntap(string symbol, ManaColor color, string spellName)
    {
        using var game = new TestGame(alice: new(Deck: ["Mountain"]));
        var you = game.Alice;
        await game.EnterAsync(you, BuildTalent(game));
        await game.ResolveAsync();
        CheckTappedTreasures(you, 2);
        var treasures = Treasures(you);
        var mana = ManaCost.Parse(symbol);
        var activations = treasures.Select(treasure => new PriorityAction.ActivateManaAbility(treasure,
            treasure.Abilities.OfType<IManaAbility>().Single(ability => ability.ManaGenerated.Equals(mana)))).ToArray();
        var taps = game.Record<PermanentTappedEvent>();
        var sacrifices = game.Record<PermanentSacrificedEvent>();

        foreach (var activation in activations)
            (await game.ActAsync(you, activation)).Should().BeFalse();
        you.ManaPool.IsEmpty.Should().BeTrue();
        sacrifices.Should().BeEmpty();

        await game.RunTurnAsync(you);
        treasures.Should().OnlyContain(treasure => !treasure.IsTapped);
        game.SetTurn(you, turn: 2);

        foreach (var activation in activations)
        {
            var spell = game.Place(you, spellName, ZoneType.Hand);
            (await game.ActAsync(you, activation)).Should().BeTrue();
            game.Services.Stack.GetAll().Should().BeEmpty();
            you.ManaPool.Units.Select(unit => unit.Color).Should().Equal(color);
            (await game.ActAsync(you, activation)).Should().BeFalse();
            (await game.CastAsync(you, spell)).Should().BeTrue();
            await game.ResolveAsync();
            spell.Zone.Should().Be(ZoneType.Battlefield);
            you.ManaPool.IsEmpty.Should().BeTrue();
        }

        taps.Select(e => e.Permanent).Should().Equal(treasures);
        sacrifices.Select(e => e.SacrificedCard).Should().Equal(treasures);
        Treasures(you).Should().BeEmpty();
    }

    // CR 716.2a: each level bar has its own cost and sorcery-speed activation.
    [Fact]
    public async Task PaidLevelBarsAdvanceOnlyOnResolutionInOrder()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var talent = await game.EnterAsync(you, BuildTalent(game));
        var levelTwo = LevelUp(talent, LevelTwoBar);
        var levelThree = LevelUp(talent, LevelThreeBar);
        var events = game.Record<ClassLevelUpEvent>();

        game.AddMana(you, "4R");
        PutEntryOnStack(game);
        (await game.ActivateAsync(you, levelTwo)).Should().BeFalse("the entry trigger is still on the stack");
        await game.ResolveAsync();
        (await game.ActivateAsync(you, levelThree)).Should().BeFalse("level 2 has not been reached");
        game.SetTurn(game.Bob);
        (await game.ActivateAsync(you, levelTwo)).Should().BeFalse("it is Bob's turn");
        game.SetTurn(you, StepStateType.Upkeep);
        (await game.ActivateAsync(you, levelTwo)).Should().BeFalse("it is upkeep");

        game.SetTurn(you);
        you.EmptyManaPool();
        game.AddMana(you, "1R");
        (await game.ActivateAsync(you, levelTwo)).Should().BeTrue();
        you.ManaPool.IsEmpty.Should().BeTrue();
        Level(talent).Should().Be(1);
        events.Should().BeEmpty();
        await game.ResolveAsync();
        Level(talent).Should().Be(2);

        game.AddMana(you, "3R");
        (await game.ActivateAsync(you, levelTwo)).Should().BeFalse("level 2 was already reached");
        (await game.ActivateAsync(you, levelThree)).Should().BeFalse("the payment is one mana short");
        game.AddMana(you, "1");
        (await game.ActivateAsync(you, levelThree)).Should().BeTrue();
        you.ManaPool.IsEmpty.Should().BeTrue();
        Level(talent).Should().Be(2);
        events.Should().ContainSingle();
        await game.ResolveAsync();

        Level(talent).Should().Be(3);
        events.Select(e => (e.Source, e.Controller, e.FromLevel, e.ToLevel))
            .Should().Equal((talent, you, 1, 2), (talent, you, 2, 3));
        CheckTappedTreasures(you, 2);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 4)]
    public async Task ACounteredOrBlinkedLevelActivationCannotAdvanceTheClass(bool blink, int treasures)
    {
        using var game = new TestGame();
        var talent = await game.EnterAsync(game.Alice, BuildTalent(game));
        await game.ResolveAsync();
        var events = game.Record<ClassLevelUpEvent>();
        await PayForLevelTwo(game, talent);
        var activation = Assert.IsType<StackActivation>(game.Services.Stack.Top);

        if (blink)
        {
            game.Services.Zones.MoveCard(talent, ZoneType.Battlefield, ZoneType.Exile, game.Alice);
            game.Services.Zones.MoveCard(talent, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        }
        else
            game.Services.Stack.Remove(activation).Should().BeTrue();
        await game.ResolveAsync();

        Level(talent).Should().Be(1);
        events.Should().BeEmpty();
        CheckTappedTreasures(game.Alice, treasures);
    }

    [Fact]
    public async Task CopiedActivationAdvancesOnceAndOnlyTheLevelOfTheNewPermanentStartsOver()
    {
        using var game = new TestGame();
        var talent = await game.EnterAsync(game.Alice, BuildTalent(game));
        await game.ResolveAsync();
        var events = game.Record<ClassLevelUpEvent>();
        await PayForLevelTwo(game, talent);
        OntoTheStack.CopyActivation(game.Services.Stack, Assert.IsType<StackActivation>(game.Services.Stack.Top),
            game.Alice, game.Services.EventBus).Should().NotBeNull();
        await game.ResolveAsync();
        Level(talent).Should().Be(2);
        events.Should().ContainSingle();

        var copy = TokenFactory.CreateCopies(talent, game.Alice, 1, game.Services.Zones).Single();
        await game.ResolveAsync();
        Level(copy).Should().Be(1);
        CheckTappedTreasures(game.Alice, 4);
        CopyEffects.RegisterCopy(game.Services.Effects, talent, copy);
        Level(talent).Should().Be(2);
        await game.ResolveAsync();
        CheckTappedTreasures(game.Alice, 4);

        game.Services.Zones.MoveCard(talent, ZoneType.Battlefield, ZoneType.Exile, game.Alice);
        game.Services.Zones.MoveCard(talent, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        await game.ResolveAsync();
        Level(talent).Should().Be(1);
        CheckTappedTreasures(game.Alice, 6);
        events.Should().ContainSingle();
    }

    [Theory]
    [InlineData(Entry + " Draw a card.")]
    [InlineData("When this Class enters, create two tapped Treasure tokens for each player.")]
    [InlineData("When this Class enters, target opponent creates two tapped Treasure tokens.")]
    [InlineData("When this enchantment enters, create two tapped Treasure tokens.")]
    [InlineData("When this Case enters, create two tapped Treasure tokens.")]
    [InlineData("When another Class enters, create two tapped Treasure tokens.")]
    [InlineData("When this Class enters, create two Treasure tokens.")]
    [InlineData("When this Class enters, create two tapped Food tokens.")]
    [InlineData("\"" + Entry + "\"")]
    [InlineData("Permanents you control have \"\n" + Entry + "\n\".")]
    [InlineData(Entry + "\n• Draw a card.")]
    [InlineData(LevelTwoBar + "\n" + Entry)]
    [InlineData(LevelTwoBar + "\n" + LevelThreeBar + "\n" + Entry)]
    public async Task LookalikesStayUnreadAndDoNotCreateTreasures(string text)
    {
        using var game = new TestGame();
        var print = new CardEntity
        {
            Name = "Test Class",
            TypeLine = "Enchantment — Class",
            OracleText = text,
            Layout = "class",
        };
        var card = (Permanent)DefinitionBuild.Build(print.Print, game.Alice);
        card.AbilitiesOfEveryFace.OfType<UnreadSectionLine>().Should().Contain(line => line.Text.Contains("enters"));

        await game.EnterAsync(game.Alice, card);
        await game.ResolveAsync();

        Treasures(game.Alice).Should().BeEmpty();
        Treasures(game.Bob).Should().BeEmpty();
    }

    [Fact]
    public void TheClassEntryRemainsSectionedAndTheCardIsStillRefused()
    {
        using var game = new TestGame(playersGame: true);
        var row = EmbeddedCardRepository.Shared.GetByName(Talent)!;
        var entry = PrintedLines.Of(row)[1];
        entry.Text.Should().Be(Entry);
        Grammar.Engine.ReadLine<TriggeredAbilityDef>(entry, row, out _).Should().BeNull();
        CardImplementation.RefusalOf(game.Game.CreateCard(game.Alice, Talent)).Should().NotBeNull();

        var printed = BuildTalent(game);
        printed.AbilitiesOfEveryFace.OfType<UnreadSectionLine>().Select(line => line.Text)
            .Should().Equal(PrintedLines.Of(row)[3].Text, PrintedLines.Of(row)[5].Text);
        CardImplementation.IsImplementedInFull(printed, out _).Should().BeFalse();
    }

    private static Permanent BuildTalent(TestGame game) => (Permanent)DefinitionBuild.Build(
        EmbeddedCardRepository.Shared.GetByName(Talent)!.Print, game.Alice);

    private static Permanent[] Treasures(Player player) => player.Zones.Battlefield.GetCards().OfType<Permanent>()
        .Where(card => card.IsToken && card.Name == "Treasure").ToArray();

    private static void CheckTappedTreasures(Player player, int count) =>
        Treasures(player).Should().HaveCount(count).And.AllSatisfy(treasure =>
        {
            treasure.IsTapped.Should().BeTrue();
            treasure.CardTypes.Should().Equal(CardType.Artifact);
            treasure.GetEffectiveSubtypes().Should().Equal(CardSubtype.Treasure);
            treasure.Controller.Should().BeSameAs(player);
            treasure.Owner.Should().BeSameAs(player);
        });

    private static IStackObject PutEntryOnStack(TestGame game)
    {
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        return game.Services.Stack.GetAll().Should().ContainSingle().Which;
    }

    private static int Level(Permanent card) => card.ClassState!.CurrentLevel;

    private static ActivatedAbility LevelUp(Permanent card, string bar) =>
        card.Abilities.OfType<ActivatedAbility>().Single(ability => ability.Label == bar);

    private static async Task PayForLevelTwo(TestGame game, Permanent card)
    {
        game.AddMana(game.Alice, "1R");
        (await game.ActivateAsync(game.Alice, LevelUp(card, LevelTwoBar))).Should().BeTrue();
        Level(card).Should().Be(1);
    }
}
