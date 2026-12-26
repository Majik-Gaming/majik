using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class SelfEntryPowerDrawInAGameTests
{
    internal const string Uprising = "Garruk's Uprising";
    internal const string Outcaster = "Beastbond Outcaster";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = TriggeredLineFamily.EntersIf;
    private const string SelfEntry = "When this enchantment enters, if you control a creature with power 4 or greater, draw a card.";
    private const string Recurring = "Whenever a creature you control with power 4 or greater enters, draw a card.";
    private const string Upkeep = "At the beginning of your upkeep, if you control a creature with power 4 or greater, draw a card.";

    // CR 603.4. Compare both sides of the printed threshold in the same game. The witnesses precede the source's entry.
    internal static async Task Verify(TestGame game, Player you, Func<Permanent> enter, int minimum)
    {
        foreach (var foe in game.Players.Where(player => player != you))
            TriggeredUpkeepIf.CreatureWithPower(game, foe, minimum);
        var witness = TriggeredUpkeepIf.CreatureWithPower(game, you, minimum - 1);
        var before = game.Players.Select(player => (player.Zones.Hand.Count, player.Zones.Library.Count)).ToArray();
        var source = enter();
        game.Services.Triggers.PendingCount.Should().Be(0);
        witness.Counters.Add(CounterType.PlusOnePlusOne, 1);
        await game.ResolveAsync();
        game.Services.Stack.Count.Should().Be(0);
        game.Players.Select(player => (player.Zones.Hand.Count, player.Zones.Library.Count)).Should().Equal(before);
        ScenarioKit.Leave(game, source, ZoneType.Exile);

        var enteringAgain = enter();
        await ResolveFiring(game, you, enteringAgain);

        game.Players.Select(player => (player.Zones.Hand.Count, player.Zones.Library.Count)).Should()
            .Equal(game.Players.Select((player, i) => player == you ? (before[i].Item1 + 1, before[i].Item2 - 1) : before[i]));
    }

    [Theory]
    [InlineData(Uprising)]
    [InlineData(Outcaster)]
    public async Task RaisingPowerAfterEntryCannotCreateAMissedTrigger(string name)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library));
        var alice = game.Alice;
        var witness = TriggeredUpkeepIf.CreatureWithPower(game, alice, 3);
        TriggeredUpkeepIf.CreatureWithPower(game, game.Bob, 4);
        var before = alice.Zones.Library.GetCards().ToArray();

        game.Enter(alice, name);
        game.Services.Triggers.PendingCount.Should().Be(0, "the controller had no creature with power 4 at entry");
        witness.Counters.Add(CounterType.PlusOnePlusOne, 1);
        witness.GetEffectivePower().Should().Be(4);
        await game.ResolveAsync();

        game.Services.Stack.Count.Should().Be(0);
        alice.Zones.Library.GetCards().Should().Equal(before);
        alice.Zones.Hand.GetCards().Should().BeEmpty();
    }

    [Theory]
    [InlineData(Uprising, false)]
    [InlineData(Uprising, true)]
    [InlineData(Outcaster, false)]
    [InlineData(Outcaster, true)]
    public async Task AWaitingFiringRechecksItsOwnControllersCurrentWitnesses(string name, bool restore)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), carol: new(),
            dave: new(Deck: ScenarioKit.Library));
        var controller = game.Players[^1];
        var witness = TriggeredUpkeepIf.CreatureWithPower(game, controller, 4);
        var other = TriggeredUpkeepIf.CreatureWithPower(game, controller, 3);
        TriggeredUpkeepIf.CreatureWithPower(game, game.Alice, 4);
        var top = controller.Zones.Library.GetCards().First();
        var countered = game.Record<TriggeredAbilityCounteredEvent>();
        game.SetTurn(controller);
        var source = (Permanent)game.Enter(controller, name);
        game.Services.Triggers.PendingCount.Should().Be(1);

        game.Script(controller).QueuePriorityAt(StepStateType.PreCombatMain, context =>
        {
            var firing = context.Stack.Top.Should().BeOfType<TriggeredAbility>().Which;
            firing.Source.Should().BeSameAs(source);
            firing.ControllerWhenTriggered.Should().BeSameAs(controller);
            game.Services.Effects.Register(ControlEffects.Gain(source, game.Alice));
            source.Controller.Should().BeSameAs(game.Alice);
            ScenarioKit.Leave(game, witness);
            if (restore) other.Counters.Add(CounterType.PlusOnePlusOne, 1);
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();

        game.Services.Stack.Count.Should().Be(0);
        countered.Select(item => item.Reason).Should().Equal(restore
            ? [] : [TriggeredAbilityCounteredEvent.InterveningIfFailed]);
        if (restore) controller.Zones.Hand.GetCards().Should().Equal([top]);
        else
        {
            controller.Zones.Hand.GetCards().Should().BeEmpty();
            controller.Zones.Library.GetCards().First().Should().BeSameAs(top);
        }
        game.Players.Take(3).Should().OnlyContain(player => player.Zones.Hand.Count == 0);
    }

    [Theory]
    [InlineData(Uprising)]
    [InlineData(Outcaster)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task TheSourceCanLeaveWithItsDrawOnTheStack(string name)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library));
        var you = game.Alice;
        TriggeredUpkeepIf.CreatureWithPower(game, you, 4);
        var top = you.Zones.Library.GetCards().First();
        var source = (Permanent)game.Enter(you, name);
        await ResolveFiring(game, you, source, () => ScenarioKit.Leave(game, source));
        source.Zone.Should().Be(ZoneType.Graveyard);
        you.Zones.Hand.GetCards().Should().Equal([top]);
    }

    [Theory]
    [InlineData(Uprising)]
    [InlineData(Outcaster)]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task DredgeCanReplaceTheConditionalDraw(string name)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library));
        var you = game.Alice;
        TriggeredUpkeepIf.CreatureWithPower(game, you, 4);
        var imp = game.Place(you, "Stinkweed Imp", ZoneType.Graveyard);
        var topFive = you.Zones.Library.GetCards().Take(5).ToArray();
        game.Script(you).QueueYesNo(true);

        await ResolveFiring(game, you, (Permanent)game.Enter(you, name));

        you.Zones.Hand.GetCards().Should().Equal([imp]);
        you.Zones.Graveyard.GetCards().Should().BeEquivalentTo(topFive);
    }

    [Theory]
    [InlineData(Uprising, false)]
    [InlineData(Uprising, true)]
    [InlineData(Outcaster, false)]
    [InlineData(Outcaster, true)]
    public async Task TheConditionUsesEffectiveTypeAndPower(string name, bool animated)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library));
        var you = game.Alice;
        if (animated)
        {
            var vault = (Permanent)game.Place(you, "Mutavault");
            vault.Counters.Add(CounterType.PlusOnePlusOne, 2);
            game.AddMana(you, "1");
            (await game.ActivateAsync(you, vault.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
            await game.ResolveAsync();
            CurrentCharacteristics.IsCreatureOnBattlefield(vault).Should().BeTrue();
            vault.GetEffectivePower().Should().Be(4);
        }
        else
        {
            var witness = TriggeredUpkeepIf.CreatureWithPower(game, you, 4);
            game.Services.Effects.Register(TypeEffects.NotACreature(witness));
            CurrentCharacteristics.IsCreatureOnBattlefield(witness).Should().BeFalse();
        }

        var source = (Permanent)game.Enter(you, name);
        if (animated) await ResolveFiring(game, you, source);
        else
        {
            game.Services.Triggers.PendingCount.Should().Be(0);
            await game.ResolveAsync();
        }
        you.Zones.Hand.Count.Should().Be(animated ? 1 : 0);
    }

    [Fact]
    [Validates(Outcaster, 1)]
    public async Task ABoostedOutcasterCanMeetItsOwnCondition()
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library));
        var you = game.Alice;
        game.Place(you, "Anthem of Champions");
        var source = (Permanent)game.Enter(you, Outcaster);
        source.GetEffectivePower().Should().Be(4);

        await ResolveFiring(game, you, source);

        you.Zones.Hand.GetCards().Should().ContainSingle();
    }

    [Theory]
    [InlineData(Variant.ControlChange)]
    [InlineData(Variant.ThreeSeats)]
    [InlineData(Variant.Copy)]
    public async Task TheOutcastersProvedLineWorksWhileItsOtherLineIsIncomplete(Variant variant)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        await Verify(game, table.You, () => TriggeredLineProofTests.Entry(game, table, Outcaster), minimum: 4);
    }

    [Theory]
    [InlineData(Uprising, 2)]
    [InlineData(Outcaster, 1)]
    public async Task ACreatureEnteringAtTheSameTimeCanMeetTheCondition(string name, int draws)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library));
        var you = game.Alice;
        var source = game.Place(you, name, ZoneType.Hand);
        var witness = game.Place(you, "Rumbling Baloth", ZoneType.Hand);
        using (game.Services.Zones.Simultaneously())
        {
            game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Battlefield, you);
            game.Services.Zones.MoveCard(witness, ZoneType.Hand, ZoneType.Battlefield, you);
        }

        game.Services.Triggers.PendingCount.Should().Be(draws);
        await game.ResolveAsync();
        you.Zones.Hand.Count.Should().Be(draws);
    }

    [Theory]
    [InlineData("When this enchantment enters, if you control a creature with power 4 or greater, draw two cards.")]
    [InlineData("When this enchantment enters, if you control a creature with power 4 or less, draw a card.")]
    [InlineData("Landfall — When this enchantment enters, if you control a creature with power 4 or greater, draw a card.")]
    public void AConditionOfTheProductIsClaimedByIt_NotByThisSlice(string line)
    {
        var host = new CardEntity { Name = Uprising, TypeLine = "Enchantment", OracleText = line };
        var family = new TriggeredLineFamily();
        var frame = Grammar.Engine.ReadLine<TriggeredAbilityDef>(line, host, out _);
        frame.Should().NotBeNull();
        // Item 355933058: the watched-event product asks any condition it has a row for, of any instruction it reads.
        family.Read(host, line)!.Parameters.Should().StartWith("watched-event;");
    }

    [Theory]
    [InlineData(SelfEntry, true)]
    [InlineData("STATION 7+\n" + SelfEntry, false)]
    [InlineData("7+ | This permanent is a creature.\n" + SelfEntry, false)]
    [InlineData("Choose one —\n• " + SelfEntry + "\n• Draw a card.", false)]
    [InlineData("Solved — " + SelfEntry, false)]
    [InlineData("Creatures you control have trample.", false)]
    public void TheNewClaimRequiresAnUnconditionalPrintedParagraph(string oracle, bool accepted)
    {
        var card = new CardEntity { Name = Uprising, TypeLine = "Enchantment", OracleText = oracle };
        Assert.Equal(accepted, new TriggeredLineFamily().Read(card, SelfEntry) is not null);
    }

    // CR 113.7. A quoted ability belongs to the recipient of the grant.
    [Theory]
    [InlineData("Other enchantments you control have \"\n" + SelfEntry + "\n\".", false)]
    [InlineData("Other enchantments you control have “\n" + SelfEntry + "\n”.", false)]
    [InlineData("Other enchantments you control have \"\n" + SelfEntry + "\n\".\n" + SelfEntry, false, 4)]
    [InlineData(SelfEntry + "\nOther enchantments you control have “\n" + SelfEntry + "\n”.", false, 1)]
    [InlineData(SelfEntry, true, 1)]
    [InlineData(SelfEntry + "\n" + SelfEntry, true, 1, 2)]
    public async Task OnlyOwnedSelfEntryParagraphsInstallAndDraw(string oracle, bool unambiguous, params int[] ownedLines)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library));
        var you = game.Alice;
        game.Place(you, "Rumbling Baloth");
        var expected = ownedLines.Length;
        var top = you.Zones.Library.GetCards().Take(expected).ToArray();
        var host = new CardEntity { Name = "Fixture Source", TypeLine = "Enchantment", OracleText = oracle };
        var source = EnchantmentShell(host, you);
        var family = new TriggeredLineFamily();
        var reading = family.Read(new CardEntity { Name = host.Name, TypeLine = host.TypeLine, OracleText = SelfEntry }, SelfEntry)!;
        var citation = family.Cite(reading);
        var occurrences = PrintedLines.Of(host);
        occurrences.Where(line => family.Read(host, line) is not null).Select(line => line.Number).Should().Equal(ownedLines);
        occurrences.Where(line => family.Uncite(citation, host, line) is not null).Select(line => line.Number).Should().Equal(ownedLines);
        family.Read(host, SelfEntry).Should().Be(unambiguous ? reading : null);
        family.Uncite(citation, host).Should().Be(unambiguous ? reading : null);
        var abilities = OracleTriggeredAbilityBinder.Bind(source, host, you).ToArray();
        foreach (var ability in abilities) source.AddAbility(ability);

        game.Enter(you, source);
        var pending = game.Services.Triggers.PendingCount;
        await game.ResolveAsync();

        (abilities.Length, pending, you.Zones.Hand.Count).Should().Be((expected, expected, expected));
        you.Zones.Hand.GetCards().Should().BeEquivalentTo(top);
    }

    [Theory]
    [InlineData(Recurring, "Flying", false, 0)]
    [InlineData(Upkeep, "Flying", false, 0)]
    [InlineData(Recurring, "STATION 7+\n{0}", false, 0)]
    [InlineData(Upkeep, "STATION 7+\n{0}", false, 0)]
    [InlineData(Recurring, "7+ | Flying\n{0}", false, 0)]
    [InlineData(Upkeep, "7+ | Flying\n{0}", false, 0)]
    [InlineData(Recurring, "{0}\nSTATION 7+\n{0}", false, 1)]
    [InlineData(Upkeep, "{0}\nSTATION 7+\n{0}", false, 1)]
    [InlineData(Recurring, "{0}", true, 1)]
    [InlineData(Upkeep, "{0}", true, 1)]
    public void RecurringAndUpkeepDrawsRequireOwnedPrintedOccurrences(string line, string template, bool readable, int owned)
    {
        using var game = new TestGame();
        var family = new TriggeredLineFamily();
        var oracle = template.Replace("{0}", line, StringComparison.Ordinal);
        var host = new CardEntity { Name = "Fixture Source", TypeLine = "Enchantment", OracleText = oracle };
        var source = EnchantmentShell(host, game.Alice);
        var bindings = OracleTriggeredAbilityBinder.Bind(source, host, game.Alice).Count();
        var claims = PrintedLines.Of(host).Count(printed => family.Read(host, printed) is not null);
        (family.Read(host, line) is not null, claims, bindings).Should().Be((readable, owned, owned));
    }

    private static Permanent EnchantmentShell(CardEntity host, Player owner) =>
        (Permanent)DefinitionBuild.Build(CardDefinition.Enchantment(host.Name, "{2}").Build(), owner);

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ProductionAdmitsUprisingWhileOutcastersPlotRemainsUnproved(int seats)
    {
        var repo = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([Uprising], repo, seats).Should().BeEmpty();
        CardPlayability.RefusedIn([Outcaster], repo, seats).Should().ContainSingle();
        CardRecords.All[Outcaster].Lines.Single(line => line.Line == 1).IsProved.Should().BeTrue();
        CardRecords.All[Outcaster].Lines.Single(line => line.Line == 2).IsProved.Should().BeFalse();
        var seat = new TestSeat(Deck: ["Forest", "Forest"], Commanders: ["Ghalta, Primal Hunger"]);
        var extra = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra, format: GameFormat.Commander, playersGame: true);
        var you = game.Players[^1];
        game.SetTurn(you);
        var witness = game.Place(you, "Rumbling Baloth");
        var top = you.Zones.Library.GetCards().First();
        var source = await ScenarioKit.Cast(game, you, Uprising, "2G");

        await game.ResolveAsync();

        source.Zone.Should().Be(ZoneType.Battlefield);
        ((Permanent)witness).HasEffectiveKeyword("Trample").Should().BeTrue();
        you.Zones.Hand.GetCards().Should().Equal([top]);
    }

    private static async Task ResolveFiring(TestGame game, Player you, Permanent source, Action? inResponse = null)
    {
        game.Services.Triggers.PendingCount.Should().Be(1);
        game.SetTurn(you);
        game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, context =>
        {
            context.Stack.Count.Should().Be(1);
            var firing = context.Stack.Top.Should().BeOfType<TriggeredAbility>().Which;
            firing.Source.Should().BeSameAs(source);
            firing.ControllerWhenTriggered.Should().BeSameAs(you);
            inResponse?.Invoke();
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();
        game.Services.Stack.Count.Should().Be(0);
    }
}
