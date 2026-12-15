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

    private static bool IsColorChoice(PromptDto prompt) =>
        prompt.Label?.StartsWith("Convoke: choose the mana left to pay, or none for ", StringComparison.Ordinal) == true;

    private static LiveTable GuardianTable(string[] creatures, ZoneType zone = ZoneType.Hand) => LiveTable.Create(
        new Seat(Hand: zone == ZoneType.Hand ? [Guardian] : null,
            Battlefield: ["Plains", "Forest", .. Enumerable.Repeat("Wastes", 6), .. creatures],
            Graveyard: zone == ZoneType.Graveyard ? [Guardian] : null),
        new Seat());

    private static GameCommand? Answer(PromptDto prompt, ICard[] creatures, string? rest) => prompt.Label switch
    {
        _ when IsColorChoice(prompt) => new ChoiceCommand(prompt.ChoiceView!.Kind, rest is null ? []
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
        var prompt = t.Prompts.Single(IsColorChoice);
        prompt.Label.Should().Be("Convoke: choose the mana left to pay, or none for {6}{G} (CR 702.51a)");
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
        t.Prompts.Single(IsColorChoice).ChoiceOptions!.Select(o => o.Label)
            .Should().Equal("pay {6}{W}", "pay {6}{G}");
        t.Prompts.Single(p => p.ManaPayment?.SourceCardId == guardian.InstanceId)
            .ManaPayment!.TotalCost.Should().Be("{6}{W}");
        (spare.Zone, spare.IsTapped).Should().Be((ZoneType.Battlefield, false));
        guardian.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData("both", "2 chosen, between 0 and 1 allowed")]
    [InlineData("a card that is no option", "not in the offered candidate set")]
    public async Task AnIllegalColorAnswerIsRefusedAndTheSamePromptTakesALegalOne(string answer, string why)
    {
        var t = GuardianTable([Wolf]);
        using var facade = t.Facade;
        var guardian = t.In(t.Alice, ZoneType.Hand, Guardian);
        var wolf = (Permanent)t.In(t.Alice, ZoneType.Battlefield, Wolf);
        var asked = 0;
        t.ChoiceAnswer = p => IsColorChoice(p) && asked++ == 0
            ? new ChoiceCommand(p.ChoiceView!.Kind, answer == "both" ? p.ChoiceOptions!.Select(o => o.Id).ToList() : [wolf.InstanceId])
            : Answer(p, [wolf], "{6}{W}");

        await t.RunAsync(t.InMain(() => LiveTable.Cast(guardian)));

        t.Problems.Should().ContainSingle().Which.Should().StartWith("ChoiceCommand rejected").And.Contain(why);
        t.Prompts.Should().ContainSingle(p => IsColorChoice(p), "the refusal leaves the same prompt open");
        guardian.Zone.Should().Be(ZoneType.Battlefield);
        wolf.IsTapped.Should().BeTrue();
    }

    [Fact]
    public async Task CancellingTheColorChoiceReturnsTheSpellAndPaysNothing()
    {
        var t = GuardianTable([Wolf]);
        using var facade = t.Facade;
        var guardian = t.In(t.Alice, ZoneType.Hand, Guardian);
        var wolf = t.In(t.Alice, ZoneType.Battlefield, Wolf);
        t.ChoiceAnswer = p => Answer(p, [wolf], null);
        t.CancelAt = IsColorChoice;
        var casts = 0;
        facade.EventBus.Subscribe<SpellCastEvent>(_ => casts++);

        await t.RunAsync(t.InMain(() => LiveTable.Cast(guardian)));

        t.Problems.Should().BeEmpty();
        t.Prompts.Should().ContainSingle(p => IsColorChoice(p));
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
        t.Prompts.Should().NotContain(p => IsColorChoice(p));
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
        t.Prompts.Should().NotContain(p => IsColorChoice(p));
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
        t.ChoiceAnswer = p => p.Label?.StartsWith("Convoke:", StringComparison.Ordinal) == true && !IsColorChoice(p)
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
        t.Prompts.Count(IsColorChoice).Should().Be(2);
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
        t.Prompts.Single(IsColorChoice).ChoiceOptions!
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

    [Fact]
    public async Task ACreatureThatLeavesAndReturnsDuringManaProductionCannotPayForConvoke()
    {
        var t = GuardianTable([Wolf]);
        using var facade = t.Facade;
        var guardian = t.In(t.Alice, ZoneType.Hand, Guardian);
        var wolf = (Permanent)t.In(t.Alice, ZoneType.Battlefield, Wolf);
        var source = ManaSourceThatMoves(t, "{G}", wolf, leaves: true);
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

    /// <summary>#6147, CR 400.7, 601.2g-h — the same boundary for each keyword
    /// that pays part of a total: the object chosen pays if it stayed where it
    /// was, and one that left and came back is an object nobody chose.</summary>
    [Theory]
    [InlineData("Convoke", true)]
    [InlineData("Convoke", false)]
    [InlineData("Improvise", true)]
    [InlineData("Improvise", false)]
    [InlineData("Delve", true)]
    [InlineData("Delve", false)]
    public async Task OnlyTheObjectThatWasChosenPaysAfterTheManaAbilities(string keyword, bool leaves)
    {
        var (spellName, payerName, color, wastes, zone) = keyword switch
        {
            "Convoke" => (Guardian, Wolf, "{G}", 6, ZoneType.Battlefield),
            "Improvise" => ("Kappa Cannoneer", "Ornithopter", "{U}", 4, ZoneType.Battlefield),
            _ => ("Gurmag Angler", "Grizzly Bears", "{B}", 5, ZoneType.Graveyard),
        };
        var t = LiveTable.Create(new Seat(Hand: [spellName],
            Battlefield: [.. Enumerable.Repeat("Wastes", wastes), .. zone == ZoneType.Battlefield ? [payerName] : Array.Empty<string>()],
            Graveyard: zone == ZoneType.Graveyard ? [payerName] : null), new Seat());
        using var facade = t.Facade;
        var spell = t.In(t.Alice, ZoneType.Hand, spellName);
        var payer = (Permanent)t.In(t.Alice, zone, payerName);
        var source = ManaSourceThatMoves(t, color, payer, leaves);
        t.ChoiceAnswer = p => p.Label?.StartsWith($"{keyword}:", StringComparison.Ordinal) == true
            ? new ChoiceCommand(p.ChoiceView!.Kind, [payer.InstanceId]) : null;
        t.ManaAnswer = _ => new ChooseManaCommand(t.Alice.Zones.Battlefield.GetCards()
            .Where(c => c.Name == "Wastes").Append(source).Select(c => c.InstanceId).ToList());
        var reversed = 0;
        facade.EventBus.Subscribe<CastReversedEvent>(_ => reversed++);

        await t.RunAsync(t.InMain(() => LiveTable.Cast(spell)));

        t.Problems.Should().BeEmpty();
        t.Prompts.Should().ContainSingle(p => p.Label != null && p.Label.StartsWith($"{keyword}:", StringComparison.Ordinal));
        reversed.Should().Be(leaves ? 1 : 0);
        spell.Zone.Should().Be(leaves ? ZoneType.Hand : ZoneType.Battlefield);
        payer.Zone.Should().Be(!leaves && keyword == "Delve" ? ZoneType.Exile : zone);
        payer.IsTapped.Should().Be(!leaves && keyword != "Delve");
    }

    private static Artifact ManaSourceThatMoves(LiveTable t, string color, ICard moved, bool leaves)
    {
        var mana = ManaCost.Parse(color);
        var source = new Artifact("Blinking mana source", "{0}");
        source.ChangeOwner(t.Alice);
        source.AddAbility(new ManaAbility(source, t.Alice, () =>
        {
            if (leaves)
            {
                var zone = moved.Zone;
                t.Facade.Zones.MoveCard(moved, zone, ZoneType.Exile);
                t.Facade.Zones.MoveCard(moved, ZoneType.Exile, zone);
            }
            return mana;
        }, printedManaGenerated: mana));
        t.PlaceBuilt(t.Alice, source);
        return source;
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
        t.Prompts.Should().ContainSingle(p => IsColorChoice(p));
        reversed.Should().Be(1, "the chosen {6}{W} requires a green creature at payment time");
        guardian.Zone.Should().Be(ZoneType.Hand);
        (wolf.IsTapped, plains.IsTapped, whiteSource.IsTapped).Should().Be((false, false, false));
    }
}
