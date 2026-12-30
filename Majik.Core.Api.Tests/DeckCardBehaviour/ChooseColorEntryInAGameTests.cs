using System.Text.RegularExpressions;
using System.Text.Json;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[OwnCardRows("Checks prompt timing and duplicate registrations in cast and land-play paths, as well as copy, control and suppression interactions between lines.")]
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed class ChooseColorEntryInAGameTests
{
    private const string Temple = "Temple of the Dragon Queen";
    private const string Citadel = "Sunken Citadel";

    public static TheoryData<string> ImplementedEntries()
    {
        var data = new TheoryData<string>();
        foreach (var row in EmbeddedCardRepository.Shared.SearchWithRules())
            if (row.OracleText is { } oracle && Regex.IsMatch(oracle, @"(?:^|\. |\n)As [^,\r\n]+ enters, choose a color\."))
                data.Add(row.Name);
        return data;
    }

    [Theory]
    [MemberData(nameof(ImplementedEntries))]
    public async Task EveryImplementedPermanentWithThePrintedChoiceAsksExactlyOnceAsItEnters(string name)
    {
        using var game = new TestGame(new(Deck: [name]));
        var permanent = DeckCardInHand(game, game.Alice, name);
        var asks = 0;
        QueueColor(game, game.Alice, ManaColor.Blue, () => asks++);
        QueueColor(game, game.Alice, ManaColor.Blue, () => asks++);
        if (CurrentCharacteristics.HasType(permanent, CardType.Land))
            await Play(game, game.Alice, permanent);
        else
        {
            var forest = game.Place(game.Alice, "Forest");
            game.AddMana(game.Alice, permanent.ManaCost);
            var cast = CurrentCharacteristics.HasSubtype(permanent, CardSubtype.Aura)
                ? await game.CastAsync(game.Alice, permanent, forest)
                : await game.CastAsync(game.Alice, permanent);
            cast.Should().BeTrue();
            asks.Should().Be(0);
            await game.ResolveAsync();
        }
        permanent.Zone.Should().Be(ZoneType.Battlefield);
        asks.Should().Be(1);
        ColorChoice.Of(permanent)!.Chosen.Should().Be(ManaColor.Blue);
    }

    [Theory]
    [InlineData(Temple, ManaColor.Green, "G")]
    [InlineData(Citadel, ManaColor.Red, "R")]
    public async Task ADeckBuiltLandChoosesANonwhiteColorAndCanSpendItsSingleMana(string name, ManaColor color, string mana)
    {
        var creature = color == ManaColor.Green ? "Llanowar Elves" : "Monastery Swiftspear";
        using var game = new TestGame(new(Deck: [name, creature]));
        var land = DeckCardInHand(game, game.Alice, name);
        var spell = DeckCardInHand(game, game.Alice, creature);
        var asks = 0;
        QueueColor(game, game.Alice, color, () => asks++);

        await Play(game, game.Alice, land);

        asks.Should().Be(1);
        land.IsTapped.Should().BeTrue();
        var ability = ManaAbilityOf(land, 1);
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(land, ability))).Should().BeFalse();
        Fx.Untap(land).Should().BeTrue();
        ability.ManaGenerated.Should().Be(ManaCost.Parse(mana));
        await Tap(game, game.Alice, land, ability, mana);
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();
        spell.Zone.Should().Be(ZoneType.Battlefield);
        game.Alice.ManaPool.Total.Should().Be(0);
    }

    [Theory]
    [InlineData(null, false, false, true, 0)]
    [InlineData("Glorybringer", false, false, true, 0)]
    [InlineData("Glorybringer", true, false, false, 0)]
    [InlineData("Glorybringer", true, false, false, 1)]
    [InlineData("Universal Automaton", true, false, false, 0)]
    [InlineData(null, false, true, false, 0)]
    [InlineData("Glorybringer", false, true, false, 1)]
    [Validates(Temple, 1)]
    public async Task TempleSeparatelyOffersADragonRevealAndChecksItsControllersBattlefield(
        string? handName, bool reveal, bool control, bool tapped, int order)
    {
        using var game = new TestGame(new(Deck: [Temple]), carol: new());
        var land = DeckCardInHand(game, game.Alice, Temple);
        game.Place(game.Carol, "Glorybringer");
        if (control) game.Place(game.Alice, "Glorybringer");
        // A card with Dragon in its name and a Dragon controlled by another
        // seat cannot satisfy either half of the printed entry replacement.
        game.Place(game.Alice, Temple, ZoneType.Hand);
        var candidate = handName is null ? null : game.Place(game.Alice, handName, ZoneType.Hand);
        var reveals = game.Record<CardRevealedEvent>();
        game.Script(game.Alice).QueueYesNo(reveal);
        game.Script(game.Alice).QueueReplacementOrder(order);
        QueueColor(game, game.Alice, ManaColor.Blue);

        await Play(game, game.Alice, land);

        land.IsTapped.Should().Be(tapped);
        ColorChoice.Of(land)!.Chosen.Should().Be(ManaColor.Blue);
        if (reveal)
        {
            var seen = reveals.Should().ContainSingle().Which;
            seen.Card.Should().BeSameAs(candidate);
            seen.Player.Should().BeSameAs(game.Alice);
            seen.Viewers.Should().BeNull();
            seen.From.Should().Be(ZoneType.Hand);
            candidate!.Zone.Should().Be(ZoneType.Hand);
        }
        else reveals.Should().BeEmpty();
    }

    [Fact]
    [Validates(Temple, 2)]
    [Validates(Temple, 3)]
    public async Task TempleUsesTheNewControllersNewChoiceOnReentry()
    {
        using var game = new TestGame(new(Deck: [Temple]), carol: new());
        var land = DeckCardInHand(game, game.Alice, Temple);
        game.Place(game.Alice, "Glorybringer", ZoneType.Hand);
        var reveals = game.Record<CardRevealedEvent>();
        game.Script(game.Alice).QueueYesNo(true);
        QueueColor(game, game.Alice, ManaColor.Green);

        await Play(game, game.Alice, land);
        land.IsTapped.Should().BeFalse();
        await Tap(game, game.Alice, land, ManaAbilityOf(land, 1), "G");
        var old = land.Ref;
        game.Leave(land, ZoneType.Exile);
        var carolChoices = 0;
        var bobChoices = 0;
        QueueColor(game, game.Carol, ManaColor.Red, () => carolChoices++);
        QueueColor(game, game.Bob, ManaColor.Black, () => bobChoices++);
        var ctx = ResolutionContext.For(game.Bob, game.Script(game.Bob), game.Context(game.Bob), chosenTargets: null);

        await game.Services.Zones.MoveCardAsync(land, ZoneType.Exile, ZoneType.Battlefield, ctx, game.Carol);

        land.Ref.Should().NotBe(old);
        land.Owner.Should().BeSameAs(game.Alice);
        land.Controller.Should().BeSameAs(game.Carol);
        land.IsTapped.Should().BeTrue();
        reveals.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Alice);
        carolChoices.Should().Be(1);
        bobChoices.Should().Be(0);
        Fx.Untap(land).Should().BeTrue();
        game.SetTurn(game.Carol);
        await Tap(game, game.Carol, land, ManaAbilityOf(land, 1), "R");

        var current = land.Ref;
        game.Services.Effects.Register(ControlEffects.Gain(land, game.Bob));
        land.Ref.Should().Be(current);
        land.Controller.Should().BeSameAs(game.Bob);
        Fx.Untap(land).Should().BeTrue();
        game.SetTurn(game.Bob);
        await Tap(game, game.Bob, land, ManaAbilityOf(land, 1), "R");
        bobChoices.Should().Be(0);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TempleIsAdmittedInStrictCommander(int seats)
    {
        var repo = EmbeddedCardRepository.Shared;
        DeckListEntry[] deck = [new("Eshki, Temur's Roar", 1, IsCommander: true), new(Temple, 1), new("Mountain", 98)];
        CardPlayability.RefusedIn([Temple], repo, seats).Should().BeEmpty();
        DeckCheck.Problems(deck, [], GameFormat.Commander, repo, seats).Should().BeEmpty();
    }

    [Fact]
    public async Task CitadelsTwoChosenPipsPayALandAbilityButCannotPayASpell()
    {
        using var game = new TestGame(new(Deck: [Citadel, "Monastery Swiftspear"]));
        var land = DeckCardInHand(game, game.Alice, Citadel);
        var spell = DeckCardInHand(game, game.Alice, "Monastery Swiftspear");
        var nexus = (Permanent)game.Place(game.Alice, "Blinkmoth Nexus");
        QueueColor(game, game.Alice, ManaColor.Red);

        await Play(game, game.Alice, land);
        land.IsTapped.Should().BeTrue();
        Fx.Untap(land).Should().BeTrue();
        await Tap(game, game.Alice, land, ManaAbilityOf(land, 2), "RR");

        (await game.CastAsync(game.Alice, spell)).Should().BeFalse();
        spell.Zone.Should().Be(ZoneType.Hand);
        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse("RR")));

        var animate = nexus.Abilities.OfType<ActivatedAbility>().First();
        (await game.ActivateAsync(game.Alice, animate)).Should().BeTrue();
        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse("R")));
        await game.ResolveAsync();
        nexus.IsEffectivelyCreature().Should().BeTrue();
    }

    [Theory]
    [InlineData(Temple)]
    [InlineData(Citadel)]
    public async Task AnAcceptedColorSurvivesAConcessionBeforePickupAndReplays(string name)
    {
        LiveTable Position() => LiveTable.Create(new Seat(Hand: [name]), new Seat(), new Seat());
        var table = Position();
        using var facade = table.Facade;
        var land = table.In(table.Alice, ZoneType.Hand, name);
        var remote = facade.AliceAgent();
        var choices = 0;
        Task? conceded = null;
        table.PreferNames.Add("Green");
        table.Observe = prompt =>
        {
            if (prompt.ChoiceOptions?.Any(option => option.Label == "Green") != true) return;
            choices++;
            remote.BeforeAnswerPickupForTest = () =>
            {
                remote.BeforeAnswerPickupForTest = null;
                conceded = facade.ConcedeAsync(table.Carol.Id);
                return Task.CompletedTask;
            };
        };

        await table.RunAsync(table.InMain(() => new PlayLandCommand(land.InstanceId)));

        table.Problems.Should().BeEmpty();
        await (conceded ?? throw new InvalidOperationException("No color decision was accepted.")).WaitAsync(HangGuard.Bound);
        choices.Should().Be(1);
        var log = facade.Log.Actions.Select(action => action.Command).ToList();
        log.IndexOf(log.OfType<ChoiceCommand>().Should().ContainSingle().Which).Should()
            .BeLessThan(log.IndexOf(log.OfType<LoggedDeparture>().Should().ContainSingle().Which));
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(facade.SaveSnapshot()))!;
        using var restored = await GameFacade.FromSnapshot(snapshot, () => Position().Facade).WaitAsync(HangGuard.Bound);
        var replayedLand = restored.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == name);
        foreach (var entered in new[] { land, replayedLand })
        {
            entered.Zone.Should().Be(ZoneType.Battlefield);
            ColorChoice.Of(entered)!.Chosen.Should().Be(ManaColor.Green);
            entered.Abilities.OfType<ManaAbility>().Select(ability => ability.ManaGenerated.Green).Should()
                .BeEquivalentTo(name == Citadel ? [1, 2] : new[] { 1 });
        }
    }

    [Theory]
    [InlineData(Temple)]
    [InlineData(Citadel)]
    public async Task AnEntryWithItsChoiceAbilitySuppressedProducesNoManaAfterBloodMoonLeaves(string name)
    {
        using var game = new TestGame(new(Deck: [name]));
        var land = DeckCardInHand(game, game.Alice, name);
        var moon = game.Place(game.Bob, "Blood Moon");
        var asks = 0;
        QueueColor(game, game.Alice, ManaColor.Green, () => asks++);

        await Play(game, game.Alice, land);

        asks.Should().Be(0);
        land.IsTapped.Should().BeFalse();
        CurrentCharacteristics.HasSubtype(land, CardSubtype.Mountain).Should().BeTrue();
        game.Leave(moon, ZoneType.Exile);
        var abilities = land.Abilities.OfType<ManaAbility>().ToArray();
        abilities.Should().HaveCount(name == Citadel ? 2 : 1);
        foreach (var ability in abilities)
        {
            ability.ManaGenerated.Should().Be(ManaCost.Zero);
            await Tap(game, game.Alice, land, ability, "");
            land.IsTapped.Should().BeTrue();
            Fx.Untap(land).Should().BeTrue();
        }
    }

    [Fact]
    public async Task BecomingACopyDoesNotReuseTheOriginalChoiceAndUncoveringTheOriginalRestoresIt()
    {
        using var game = new TestGame(new(Deck: [Temple]), new(Deck: [Citadel]));
        var land = DeckCardInHand(game, game.Alice, Temple);
        var citadel = DeckCardInHand(game, game.Bob, Citadel);
        QueueColor(game, game.Alice, ManaColor.Green);
        await Play(game, game.Alice, land);
        game.SetTurn(game.Bob);
        QueueColor(game, game.Bob, ManaColor.Blue);
        await Play(game, game.Bob, citadel);
        game.SetTurn(game.Alice);
        Fx.Untap(land).Should().BeTrue();
        var objectAtEntry = land.Ref;

        var effect = CopyEffects.RegisterCopy(game.Services.Effects, land, citadel);

        var restricted = land.Abilities.OfType<ManaAbility>().Single(ability => ability.SpendRestriction is not null);
        restricted.ManaGenerated.Should().Be(ManaCost.Zero);
        await Tap(game, game.Alice, land, restricted, "");
        Fx.Untap(land).Should().BeTrue();
        var fork = SandboxGame.From(game.Players, new GameRandom(19), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        fork.State.IsComplete.Should().BeTrue();
        var forkLand = (Permanent)fork.State.CardMap[land.InstanceId];
        var forkAbilities = forkLand.Abilities.OfType<ManaAbility>().Where(ability => ability.SpendRestriction is not null);
        forkAbilities.Should().ContainSingle().Which.ManaGenerated.Should().Be(ManaCost.Zero);
        var forkEffect = fork.Game.Services.Effects.RegisteredEffects.OfType<DefinedEffect>()
            .Single(candidate => ReferenceEquals(candidate.Anchor, forkLand) && candidate.Layer == Layer.Copy);
        fork.Game.Services.Effects.Unregister(forkEffect);
        ManaAbilityOf(forkLand, 1).ManaGenerated.Should().Be(ManaCost.Parse("G"));

        game.Services.Effects.Unregister(effect);
        land.Ref.Should().Be(objectAtEntry);
        await Tap(game, game.Alice, land, ManaAbilityOf(land, 1), "G");
    }

    [Theory]
    [InlineData("Coldsteel Heart", "2")]
    [InlineData("Heraldic Banner", "3")]
    public async Task TempleCannotPayWithItsOldColorWhileItCopiesAnArtifact(string artifactName, string cost)
    {
        using var game = new TestGame(new(Deck: [Temple, artifactName, "Llanowar Elves"]));
        var seat = game.Alice;
        var artifact = DeckCardInHand(game, seat, artifactName);
        var land = DeckCardInHand(game, seat, Temple);
        var elves = DeckCardInHand(game, seat, "Llanowar Elves");
        game.Place(seat, "Shivan Dragon");
        game.AddMana(seat, cost);
        QueueColor(game, seat, ManaColor.Blue);
        (await game.CastAsync(seat, artifact)).Should().BeTrue();
        await game.ResolveAsync();

        QueueColor(game, seat, ManaColor.Green);
        await Play(game, seat, land);
        await CopyWithSaheeli(game, seat, land, artifact);
        land.GetEffectiveName().Should().Be(artifactName);

        (await game.CastAsync(seat, elves)).Should().BeFalse();
        elves.Zone.Should().Be(ZoneType.Hand);
        var mana = land.EffectiveAbilities.OfType<ManaAbility>().Single();
        mana.ManaGenerated.Should().Be(ManaCost.Zero);
        await Tap(game, seat, land, mana, "");
        land.IsTapped.Should().BeTrue();

        game.Services.Effects.ExpireEndOfTurn();
        land.GetEffectiveName().Should().Be(Temple);
        Fx.Untap(land).Should().BeTrue();
        await Tap(game, seat, land, ManaAbilityOf(land, 1), "G");
    }

    [Fact]
    public async Task TempleCannotApplyItsOldColorToACopiedCagedSun()
    {
        using var game = new TestGame(new(Deck: [Temple, "Caged Sun"]));
        var seat = game.Alice;
        var sun = DeckCardInHand(game, seat, "Caged Sun");
        var land = DeckCardInHand(game, seat, Temple);
        var bears = (Creature)game.Place(seat, "Grizzly Bears");
        var merfolk = (Creature)game.Place(seat, "Coral Merfolk");
        var forest = (Permanent)game.Place(seat, "Forest");
        var island = (Permanent)game.Place(seat, "Island");
        game.Place(seat, "Shivan Dragon");
        game.AddMana(seat, "6");
        QueueColor(game, seat, ManaColor.Blue);
        (await game.CastAsync(seat, sun)).Should().BeTrue();
        await game.ResolveAsync();
        merfolk.GetEffectivePower().Should().Be(3);

        QueueColor(game, seat, ManaColor.Green);
        await Play(game, seat, land);
        await CopyWithSaheeli(game, seat, land, sun);

        land.GetEffectiveName().Should().Be("Caged Sun");
        bears.GetEffectivePower().Should().Be(2);
        merfolk.GetEffectivePower().Should().Be(3);
        await Tap(game, seat, forest, ManaAbilityOf(forest, 1), "G");
        await Tap(game, seat, island, ManaAbilityOf(island, 1), "GUU");
    }

    [Fact]
    public async Task TempleCannotSupplyItsOldColorThroughACopiedUtopiaSprawl()
    {
        using var game = new TestGame(new(Deck: [Temple, "Utopia Sprawl", "Monastery Swiftspear"]));
        var seat = game.Alice;
        var land = DeckCardInHand(game, seat, Temple);
        var sprawl = DeckCardInHand(game, seat, "Utopia Sprawl");
        var swiftspear = DeckCardInHand(game, seat, "Monastery Swiftspear");
        var forest = (Permanent)game.Place(game.Bob, "Forest");
        var arbor = (Permanent)game.Place(seat, "Dryad Arbor");
        arbor.ClearSummoningSickness();
        var shuko = (Permanent)game.Place(seat, "Shuko");
        game.Place(seat, "Shivan Dragon");
        game.AddMana(seat, "G");
        QueueColor(game, seat, ManaColor.Blue);
        (await game.CastAsync(seat, sprawl, forest)).Should().BeTrue();
        await game.ResolveAsync();

        QueueColor(game, seat, ManaColor.Red);
        await Play(game, seat, land);
        await CopyWithSaheeli(game, seat, land, shuko);
        (await game.ActivateAsync(seat, land.EffectiveAbilities.OfType<ActivatedAbility>().Single(), arbor))
            .Should().BeTrue();
        await game.ResolveAsync();
        CopyEffects.RegisterCopy(game.Services.Effects, land, sprawl, expiresAtEndOfTurn: true);
        land.GetEffectiveName().Should().Be("Utopia Sprawl");
        land.AttachedTo.Should().BeSameAs(arbor);

        var tap = ManaAbilityOf(arbor, 1);
        ProjectedManaAbility.For(tap, null).Select(ProjectedManaAbility.CountsOf).Should().ContainSingle()
            .Which.Should().Be(ManaCounts.Of(ManaCost.Parse("G")));
        ProjectedManaAbility.For(ManaAbilityOf(forest, 1), null).Select(ProjectedManaAbility.CountsOf).Should().ContainSingle()
            .Which.Should().Be(ManaCounts.Of(ManaCost.Parse("GU")));
        (await game.CastAsync(seat, swiftspear)).Should().BeFalse();
        swiftspear.Zone.Should().Be(ZoneType.Hand);
        await Tap(game, seat, arbor, tap, "G");
    }

    [Fact]
    public async Task TempleCannotTriggerACopiedDiamondMareUsingItsOldColor()
    {
        using var game = new TestGame(new(Deck: [Temple, "Diamond Mare", "Monastery Swiftspear"]));
        var seat = game.Alice;
        var land = DeckCardInHand(game, seat, Temple);
        var mare = DeckCardInHand(game, seat, "Diamond Mare");
        var swiftspear = DeckCardInHand(game, seat, "Monastery Swiftspear");
        game.Place(seat, "Shivan Dragon");
        game.AddMana(seat, "2");
        QueueColor(game, seat, ManaColor.Blue);
        (await game.CastAsync(seat, mare)).Should().BeTrue();
        await game.ResolveAsync();

        QueueColor(game, seat, ManaColor.Red);
        await Play(game, seat, land);
        await CopyWithSaheeli(game, seat, land, mare);
        land.GetEffectiveName().Should().Be("Diamond Mare");
        var life = seat.LifeTotal;
        game.AddMana(seat, "R");
        (await game.CastAsync(seat, swiftspear)).Should().BeTrue();
        await game.ResolveAsync();
        seat.LifeTotal.Should().Be(life);
    }

    private static async Task CopyWithSaheeli(TestGame game, Player seat, Permanent target, Permanent model)
    {
        var coating = (Permanent)game.Place(seat, "Liquimetal Coating");
        var saheeli = (Permanent)game.Place(seat, "Saheeli, Sublime Artificer");
        (await game.ActivateAsync(seat, coating.EffectiveAbilities.OfType<ActivatedAbility>().Single(), target))
            .Should().BeTrue();
        await game.ResolveAsync();
        var copy = saheeli.EffectiveAbilities.OfType<LoyaltyAbility>().Single(ability => ability.LoyaltyChange == -2);
        game.Script(seat).QueueTargets([target]);
        game.Script(seat).QueueTargets([model]);
        (await game.ActAsync(seat, new PriorityAction.ActivateLoyaltyAbility(copy, []))).Should().BeTrue();
        await game.ResolveAsync();
    }

    [Fact]
    public async Task ACopyMadeDuringEntryChoosesAndKeepsItsColorThroughASecondCopyOfTheSameLand()
    {
        using var game = new TestGame(new(Deck: ["Vesuva"]), new(Deck: [Citadel]));
        var land = DeckCardInHand(game, game.Alice, "Vesuva");
        var citadel = DeckCardInHand(game, game.Bob, Citadel);
        game.SetTurn(game.Bob);
        QueueColor(game, game.Bob, ManaColor.Blue);
        await Play(game, game.Bob, citadel);
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueFromPile(offers => offers.Single(card => ReferenceEquals(card, citadel)));
        var asks = 0;
        QueueColor(game, game.Alice, ManaColor.Red, () => asks++);

        await Play(game, game.Alice, land);

        asks.Should().Be(1);
        Fx.Untap(land).Should().BeTrue();
        await Tap(game, game.Alice, land, ManaAbilityOf(land, 2), "RR");
        var cover = CopyEffects.RegisterCopy(game.Services.Effects, land, citadel);
        land.Abilities.OfType<ManaAbility>().Single(ability => ability.SpendRestriction is not null)
            .ManaGenerated.Should().Be(ManaCost.Zero);
        game.Services.Effects.Unregister(cover);
        ManaAbilityOf(land, 2).ManaGenerated.Should().Be(ManaCost.Parse("RR"));
        ManaAbilityOf(citadel, 2).ManaGenerated.Should().Be(ManaCost.Parse("UU"));
    }

    private static Permanent DeckCardInHand(TestGame game, Player seat, string name)
    {
        var permanent = (Permanent)seat.Zones.Library.CardsView.Single(card => card.Name == name);
        return game.Place(seat, permanent, ZoneType.Hand);
    }

    private static void QueueColor(TestGame game, Player seat, ManaColor answer, Action? observed = null) =>
        game.Script(seat).QueueChoice(candidates =>
        {
            observed?.Invoke();
            candidates.OfType<ManaColor>().Should().BeEquivalentTo(ColorChoice.ChoosableColors);
            return [answer];
        });

    private static async Task Play(TestGame game, Player seat, Permanent land)
    {
        (await game.ActAsync(seat, new PriorityAction.PlayLand(land))).Should().BeTrue();
        land.Zone.Should().Be(ZoneType.Battlefield);
    }

    private static ManaAbility ManaAbilityOf(Permanent land, int quantity) =>
        land.Abilities.OfType<ManaAbility>().Single(ability => ability.ManaGenerated.TotalValue == quantity);

    private static async Task Tap(TestGame game, Player seat, Permanent land, ManaAbility ability, string expected)
    {
        (await game.ActAsync(seat, new PriorityAction.ActivateManaAbility(land, ability))).Should().BeTrue();
        seat.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse(expected)));
    }
}
