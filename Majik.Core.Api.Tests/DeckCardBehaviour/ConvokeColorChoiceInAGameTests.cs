using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("NotAGuard", "Plays live casts through the facade or TestGame.")]
public sealed class ConvokeColorChoiceInAGameTests
{
    private const string Guardian = "Guardian of Vitu-Ghazi";
    private const string Wolf = "Watchwolf";
    private const string ColorChoice = "Convoke: choose the mana left to pay (CR 702.51a)";

    private static LiveTable GuardianTable(string[] creatures, ZoneType zone = ZoneType.Hand) => LiveTable.Create(
        new Seat(Hand: zone == ZoneType.Hand ? [Guardian] : null,
            Battlefield: ["Plains", "Forest", .. Enumerable.Repeat("Wastes", 6), .. creatures],
            Graveyard: zone == ZoneType.Graveyard ? [Guardian] : null),
        new Seat());

    private static GameCommand? Answer(PromptDto prompt, ICard[] creatures, string? rest) => prompt.Label switch
    {
        ColorChoice => new ChoiceCommand(prompt.ChoiceView!.Kind, rest is null ? []
            : [prompt.ChoiceOptions!.Single(o => o.Label == $"pay {rest}").Id]),
        _ when prompt.Label?.StartsWith("Convoke:", StringComparison.Ordinal) == true
            => new ChoiceCommand(prompt.ChoiceView!.Kind, creatures.Select(c => c.InstanceId).ToList()),
        _ => null,
    };

    private static void PayWithLands(LiveTable table, string colorLand) =>
        table.ManaAnswer = _ => new ChooseManaCommand(table.Alice.Zones.Battlefield.GetCards()
            .Where(c => c.Name == "Wastes" || c.Name == colorLand).Select(c => c.InstanceId).ToList());

    [Theory]
    [InlineData("{6}{W}", true)]
    [InlineData("{6}{G}", false)]
    [InlineData(null, false)]
    public async Task Watchwolf_TheWireChoiceOrEmptyAnswerBindsTheManaPayment(string? choice, bool white)
    {
        var t = GuardianTable([Wolf]);
        using var facade = t.Facade;
        var guardian = t.In(t.Alice, ZoneType.Hand, Guardian);
        var wolf = (Permanent)t.In(t.Alice, ZoneType.Battlefield, Wolf);
        var plains = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Plains");
        var forest = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Forest");
        t.ChoiceAnswer = p => Answer(p, [wolf], choice);
        PayWithLands(t, white ? "Plains" : "Forest");
        var reversed = 0;
        facade.EventBus.Subscribe<CastReversedEvent>(_ => reversed++);

        await t.RunAsync(t.InMain(() => LiveTable.Cast(guardian)));

        t.Problems.Should().BeEmpty();
        var prompt = t.Prompts.Single(p => p.Label == ColorChoice);
        prompt.ChoiceOptions!.Select(o => o.Label).Should().Equal("pay {6}{G}", "pay {6}{W}");
        (prompt.ChoiceView!.Kind, prompt.ChoiceView.Min, prompt.ChoiceView.Max).Should().Be(("PickN", 0, 1));
        prompt.ExpectedKinds.Should().Contain(nameof(CancelCastCommand));
        var payment = t.Prompts.Single(p => p.ManaPayment?.SourceCardId == guardian.InstanceId);
        t.Prompts.IndexOf(prompt).Should().BeLessThan(t.Prompts.IndexOf(payment));
        payment.ManaPayment!.TotalCost.Should().Be(choice ?? "{6}{G}");
        (wolf.IsTapped, plains.IsTapped, forest.IsTapped).Should().Be((true, white, !white));
        guardian.Zone.Should().Be(ZoneType.Battlefield);
        reversed.Should().Be(0);
    }

    [Fact]
    public async Task AColorThatNeedsAnAltarIsOfferedAfterTheColorThatLandsCanPay()
    {
        var t = LiveTable.Create(new Seat(Hand: [Guardian], Battlefield:
            ["Plains", "Phyrexian Altar", Wolf, "Ornithopter", .. Enumerable.Repeat("Wastes", 6)]), new Seat());
        using var facade = t.Facade;
        var guardian = t.In(t.Alice, ZoneType.Hand, Guardian);
        var wolf = t.In(t.Alice, ZoneType.Battlefield, Wolf);
        var spare = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Ornithopter");
        t.ChoiceAnswer = p => Answer(p, [wolf], null);

        await t.RunAsync(t.InMain(() => LiveTable.Cast(guardian)));

        t.Problems.Should().BeEmpty();
        t.Prompts.Single(p => p.Label == ColorChoice).ChoiceOptions!.Select(o => o.Label)
            .Should().Equal("pay {6}{W}", "pay {6}{G}");
        t.Prompts.Single(p => p.ManaPayment?.SourceCardId == guardian.InstanceId)
            .ManaPayment!.TotalCost.Should().Be("{6}{W}");
        (spare.Zone, spare.IsTapped).Should().Be((ZoneType.Battlefield, false));
        guardian.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task CancellingTheColorChoiceReturnsTheSpellAndPaysNothing()
    {
        var t = GuardianTable([Wolf]);
        using var facade = t.Facade;
        var guardian = t.In(t.Alice, ZoneType.Hand, Guardian);
        var wolf = t.In(t.Alice, ZoneType.Battlefield, Wolf);
        t.ChoiceAnswer = p => Answer(p, [wolf], null);
        t.CancelAt = p => p.Label == ColorChoice;
        var casts = 0;
        facade.EventBus.Subscribe<SpellCastEvent>(_ => casts++);

        await t.RunAsync(t.InMain(() => LiveTable.Cast(guardian)));

        t.Problems.Should().BeEmpty();
        t.Prompts.Should().ContainSingle(p => p.Label == ColorChoice);
        t.Prompts.Should().NotContain(p => p.ManaPayment != null && p.ManaPayment.SourceCardId == guardian.InstanceId);
        t.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Should().OnlyContain(c => !c.IsTapped);
        guardian.Zone.Should().Be(ZoneType.Hand);
        casts.Should().Be(0);
    }

    [Fact]
    public async Task TwoWatchwolvesPayBothColorsWithoutASecondChoice()
    {
        var t = GuardianTable([Wolf, Wolf]);
        using var facade = t.Facade;
        var guardian = t.In(t.Alice, ZoneType.Hand, Guardian);
        var wolves = t.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(c => c.Name == Wolf).ToArray();
        t.ChoiceAnswer = p => Answer(p, wolves, null);

        await t.RunAsync(t.InMain(() => LiveTable.Cast(guardian)));

        t.Problems.Should().BeEmpty();
        t.Prompts.Should().NotContain(p => p.Label == ColorChoice);
        t.Prompts.Single(p => p.ManaPayment?.SourceCardId == guardian.InstanceId)
            .ManaPayment!.TotalCost.Should().Be("{6}");
        wolves.Should().OnlyContain(c => c.IsTapped);
    }

    [Fact]
    public async Task SpendAsAnyColorMakesTheTwoRemaindersEquivalent()
    {
        var t = GuardianTable([Wolf], ZoneType.Graveyard);
        using var facade = t.Facade;
        var guardian = (Card)t.In(t.Alice, ZoneType.Graveyard, Guardian);
        t.Facade.Zones.MoveCard(guardian, ZoneType.Graveyard, ZoneType.Exile);
        guardian.GrantRuntimeExileCast(t.Alice, PermittedCastPrice.ItsManaCost, spendAsAnyColor: true);
        t.ChoiceAnswer = p => Answer(p, [t.In(t.Alice, ZoneType.Battlefield, Wolf)], null);

        await t.RunAsync(t.InMain(() => LiveTable.Cast(guardian) with { CastOptionId = "exile" }));

        t.Problems.Should().BeEmpty();
        t.Prompts.Should().NotContain(p => p.Label == ColorChoice);
        guardian.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task AThreeColoredCreatureLeavesThreeDifferentPayableRemainders()
    {
        using var game = new TestGame();
        var caster = game.Alice;
        // Kasla has this price, but its printed trigger needs the card-family work in #5968.
        var spell = new Creature("Convoke test spell", "{3}{U}{R}{W}", 2, 2);
        spell.ChangeOwner(caster);
        spell.AddAbility(new KeywordAbility("Convoke", spell, caster));
        game.Place(caster, spell, ZoneType.Hand);
        var creature = game.Place(caster, new Creature("Three-color test creature", "{U}{R}{W}", 2, 2));
        game.AddMana(caster, "{C}{C}{C}{U}{R}{W}");
        game.Script(caster).QueueChoice(_ => [creature]);
        var offered = new List<string>();
        game.Script(caster).QueueChoice(options =>
        {
            offered.AddRange(options.Select(o => o.ToString()!));
            return [options.Single(o => o.ToString() == "pay {3}{W}{R}")];
        });

        (await game.CastAsync(caster, spell)).Should().BeTrue();

        offered.Should().BeEquivalentTo("pay {3}{U}{R}", "pay {3}{W}{R}", "pay {3}{W}{U}");
        creature.IsTapped.Should().BeTrue();
        game.Alice.ManaPool.Blue.Should().Be(1);
        game.Alice.ManaPool.Total.Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyOfWatchwolfPaysAColorOfTheCopiedCreature(bool token)
    {
        using var game = new TestGame();
        var caster = game.Alice;
        var original = (Permanent)game.Place(caster, Wolf);
        Permanent copy;
        if (token)
        {
            await ScenarioKit.Cast(game, caster, "Cackling Counterpart", "{C}{U}{U}", original);
            await game.ResolveAsync();
            copy = caster.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.IsToken);
        }
        else
        {
            copy = (Permanent)game.Place(caster, "Grizzly Bears");
            CopyEffects.RegisterCopy(game.Services.Effects, copy, original);
        }
        var guardian = game.Place(caster, Guardian, ZoneType.Hand);
        game.AddMana(caster, "{C}{C}{C}{C}{C}{C}{W}{G}");
        game.Script(caster).QueueChoice(_ => [copy]);
        game.Script(caster).QueueChoice(options => [options.Single(o => o.ToString() == "pay {6}{W}")]);

        (await game.CastAsync(caster, guardian)).Should().BeTrue();

        (original.IsTapped, copy.IsTapped).Should().Be((false, true));
        (caster.ManaPool.White, caster.ManaPool.Green).Should().Be((0, 1));
    }

    [Fact]
    public async Task LosingTheBorrowedCreatureDuringManaPaymentReasksBothChoices()
    {
        var t = LiveTable.Create(new Seat(Hand: [Guardian],
                Battlefield: ["Plains", "Forest", .. Enumerable.Repeat("Wastes", 6), Wolf]),
            new Seat(Battlefield: [Wolf]), new Seat());
        using var facade = t.Facade;
        var guardian = t.In(t.Alice, ZoneType.Hand, Guardian);
        var own = (Permanent)t.In(t.Alice, ZoneType.Battlefield, Wolf);
        var borrowed = (Permanent)t.In(t.Bob, ZoneType.Battlefield, Wolf);
        facade.Game.Services.Effects.Register(ControlEffects.Gain(borrowed, t.Alice));
        var waste = t.In(t.Alice, ZoneType.Battlefield, "Wastes");
        Task? departure = null;
        var selections = 0;
        t.ChoiceAnswer = p => p.Label?.StartsWith("Convoke:", StringComparison.Ordinal) == true && p.Label != ColorChoice
            ? Answer(p, [selections++ == 0 ? borrowed : own], null)
            : Answer(p, [], departure is null ? "{6}{W}" : "{6}{G}");
        t.CancelPrompt = p =>
        {
            if (p.ManaPayment?.SourceCardId != guardian.InstanceId || departure is not null) return false;
            departure = facade.ConcedeAsync(t.Bob.Id);
            return true;
        };

        await t.RunAsync(t.InMain(() => new ActivateManaAbilityCommand(waste.InstanceId, "C"),
            () => LiveTable.Cast(guardian)));
        await departure!.WaitAsync(HangGuard.Bound);

        t.Problems.Should().BeEmpty();
        selections.Should().Be(2);
        t.Prompts.Count(p => p.Label == ColorChoice).Should().Be(2);
        var mana = t.Prompts.Where(p => p.ManaPayment?.SourceCardId == guardian.InstanceId)
            .Select(p => p.ManaPayment!).ToList();
        mana.Select(p => p.TotalCost).Should().Equal("{6}{W}", "{6}{G}");
        mana.Select(p => p.RemainingCost).Should().Equal("{5}{W}", "{5}{G}");
        borrowed.HasLeftTheGame.Should().BeTrue();
        own.IsTapped.Should().BeTrue();
        guardian.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task ReplayingTheWireChoicesSpendsTheSameColor()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(5985));
        var t = GuardianTable([Wolf]);
        using var facade = t.Facade;
        t.KeepOpeningHands = true;
        var guardian = t.In(t.Alice, ZoneType.Hand, Guardian);
        var wolf = t.In(t.Alice, ZoneType.Battlefield, Wolf);
        t.ChoiceAnswer = p => Answer(p, [wolf], "{6}{W}");
        PayWithLands(t, "Plains");

        await t.RunAsync(t.InMain(() => LiveTable.Cast(guardian)));
        t.Problems.Should().BeEmpty();
        t.Prompts.Single(p => p.Label == ColorChoice).ChoiceOptions!
            .Select(o => o.Label).Should().Equal("pay {6}{G}", "pay {6}{W}");

        var saved = facade.SaveSnapshot();
        using var replay = await GameFacade.FromSnapshot(saved, () => GuardianTable([Wolf]).Facade)
            .WaitAsync(HangGuard.Bound);
        var battlefield = replay.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().ToList();
        battlefield.Should().ContainSingle(c => c.Name == Guardian);
        battlefield.Single(c => c.Name == Wolf).IsTapped.Should().BeTrue();
        battlefield.Single(c => c.Name == "Plains").IsTapped.Should().BeTrue();
        battlefield.Single(c => c.Name == "Forest").IsTapped.Should().BeFalse();
    }

    [Fact(Skip = "Blocked by Majik-Gaming/majik#6147")]
    public async Task ACreatureThatLeavesAndReturnsDuringManaProductionCannotPayForConvoke()
    {
        var t = GuardianTable([Wolf]);
        using var facade = t.Facade;
        var guardian = t.In(t.Alice, ZoneType.Hand, Guardian);
        var wolf = (Permanent)t.In(t.Alice, ZoneType.Battlefield, Wolf);
        var green = ManaCost.Parse("{G}");
        var source = new Artifact("Blinking mana source", "{0}");
        source.ChangeOwner(t.Alice);
        source.AddAbility(new ManaAbility(source, t.Alice, () =>
        {
            facade.Zones.MoveCard(wolf, ZoneType.Battlefield, ZoneType.Exile);
            facade.Zones.MoveCard(wolf, ZoneType.Exile, ZoneType.Battlefield);
            return green;
        }, printedManaGenerated: green));
        t.PlaceBuilt(t.Alice, source);
        var initialObject = wolf.ZoneChangeCount;
        t.ChoiceAnswer = p => Answer(p, [wolf], "{6}{G}");
        t.ManaAnswer = _ => new ChooseManaCommand(t.Alice.Zones.Battlefield.GetCards()
            .Where(c => c.Name == "Wastes").Append(source).Select(c => c.InstanceId).ToList());

        await t.RunAsync(t.InMain(() => LiveTable.Cast(guardian)));

        t.Problems.Should().BeEmpty();
        wolf.ZoneChangeCount.Should().BeGreaterThan(initialObject);
        wolf.IsTapped.Should().BeFalse("the returned creature is a new object (CR 400.7)");
        guardian.Zone.Should().Be(ZoneType.Hand);
    }

    [Fact]
    public async Task TheChosenRemainderIsRecheckedIfManaProductionChangesTheCreaturesColor()
    {
        var t = GuardianTable([Wolf]);
        using var facade = t.Facade;
        var guardian = t.In(t.Alice, ZoneType.Hand, Guardian);
        var wolf = (Permanent)t.In(t.Alice, ZoneType.Battlefield, Wolf);
        var plains = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Plains");
        var white = ManaCost.Parse("{W}");
        var whiteSource = new Artifact("Color-changing mana source", "{0}");
        whiteSource.ChangeOwner(t.Alice);
        whiteSource.AddAbility(new ManaAbility(whiteSource, t.Alice, () =>
        {
            facade.Game.Services.Effects.Register(ColorEffects.BecomesColors(wolf, [ManaColor.White]));
            return white;
        }, printedManaGenerated: white));
        t.PlaceBuilt(t.Alice, whiteSource);
        t.ChoiceAnswer = p => Answer(p, [wolf], "{6}{W}");
        t.ManaAnswer = _ => new ChooseManaCommand(t.Alice.Zones.Battlefield.GetCards()
            .Where(c => c.Name == "Wastes").Append(whiteSource).Select(c => c.InstanceId).ToList());
        var reversed = 0;
        facade.EventBus.Subscribe<CastReversedEvent>(_ => reversed++);

        await t.RunAsync(t.InMain(() => LiveTable.Cast(guardian)));

        t.Problems.Should().BeEmpty();
        t.Prompts.Should().ContainSingle(p => p.Label == ColorChoice);
        reversed.Should().Be(1, "the chosen {6}{W} requires a green creature at payment time");
        guardian.Zone.Should().Be(ZoneType.Hand);
        (wolf.IsTapped, plains.IsTapped, whiteSource.IsTapped).Should().Be((false, false, false));
    }
}
