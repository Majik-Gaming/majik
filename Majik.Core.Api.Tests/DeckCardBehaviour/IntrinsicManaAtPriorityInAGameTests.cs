using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Payments;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
public sealed class IntrinsicManaAtPriorityInAGameTests
{
    [Theory]
    [InlineData("Wooded Foothills", "Moon", "R", "R")]
    [InlineData("Steam Vents", "Moon", "R", "R")]
    [InlineData("Wooded Foothills", "Urborg", "B", "B")]
    [InlineData("Forest", "Urborg", "B", "BG")]
    [InlineData("Mutavault", "Urborg", "B", "BC")]
    [InlineData("Wastes", "Leyline", "R", "WUBRGC")]
    [InlineData("Howling Mine", "Types", "R", "R")]
    [InlineData("Mutavault", "Urborg", "C", "BC")]
    [InlineData("Forest", "", "G", "G")]
    [InlineData("Tropical Island", "", "G", "UG")]
    [InlineData("Steam Vents", "", "U", "UR")]
    [InlineData("Raugrin Triome", "", "W", "WUR")]
    [InlineData("Wastes", "", "C", "C")]
    [InlineData("Plains", "", "W", "W")]
    [InlineData("Island", "", "U", "U")]
    [InlineData("Swamp", "", "B", "B")]
    [InlineData("Mountain", "", "R", "R")]
    [InlineData("Snow-Covered Forest", "", "G", "G")]
    [InlineData("Tropical Island", "", "U", "UG")]
    [InlineData("Steam Vents", "", "R", "UR")]
    [InlineData("Raugrin Triome", "", "U", "WUR")]
    [InlineData("Raugrin Triome", "", "R", "WUR")]
    public async Task EffectiveManaCanBeFloated(string name, string effect, string color, string colors)
    {
        var (t, source, urborg) = Position(name, effect);
        PromptDto? before = null, after = null;
        string? displayed = null;
        bool wrongRefused = false;
        var made = new List<ManaAbilityActivatedEvent>();
        t.Facade.EventBus.Subscribe<ManaAbilityActivatedEvent>(made.Add);
        await t.RunAsync(p =>
        {
            if (!t.IsMain || !t.AliceTurn || t.StackCount > 0) return null;
            if (urborg?.Zone == ZoneType.Hand) return new PlayLandCommand(urborg.InstanceId);
            if (before is not null)
            {
                after ??= p;
                return null;
            }
            before = p;
            displayed = Colors(t, source);
            wrongRefused = t.Facade.SubmitAsync(
                new ActivateManaAbilityCommand(source.InstanceId, "invalid") { PlayerId = p.PlayerId }).IsFaulted;
            return new ActivateManaAbilityCommand(source.InstanceId, color);
        });
        before.Should().NotBeNull();
        before!.ExpectedKinds.Should().Contain(nameof(ActivateManaAbilityCommand));
        ManaRefs(before, source).Should().ContainSingle().Which.AbilityId.Should().Be(Guid.Empty);
        displayed.Should().Be(colors);
        wrongRefused.Should().BeTrue();
        t.Problems.Should().BeEmpty();
        source.IsTapped.Should().BeTrue();
        made.Should().ContainSingle().Which.ManaGenerated.ToString().Should().Be(color);
        after.Should().NotBeNull();
        ManaRefs(after!, source).Should().BeEmpty();
    }

    [Theory]
    [InlineData("Wooded Foothills", "Moon", "Lightning Bolt")]
    [InlineData("Steam Vents", "Moon", "Lightning Bolt")]
    [InlineData("Wooded Foothills", "Urborg", "Duress")]
    [InlineData("Forest", "Urborg", "Duress")]
    [InlineData("Mutavault", "Urborg", "Duress")]
    [InlineData("Wastes", "Leyline", "Lightning Bolt")]
    [InlineData("Howling Mine", "Types", "Lightning Bolt")]
    public async Task EffectiveManaCanPayFromNamedSource(string name, string effect, string spellName)
    {
        var (t, source, urborg) = Position(name, effect, spellName);
        var spell = t.In(t.Alice, ZoneType.Hand, spellName);
        t.ManaAnswer = _ => new ChooseManaCommand([source.InstanceId]);
        await t.RunAsync(t.InMain(
            () => urborg is null ? LiveTable.Cast(spell) : new PlayLandCommand(urborg.InstanceId),
            () => spell.Zone == ZoneType.Hand ? LiveTable.Cast(spell) : null));
        t.Problems.Should().BeEmpty();
        source.IsTapped.Should().BeTrue();
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(false, 20)]
    [InlineData(true, 19)]
    public async Task SameColourAbilitiesLetPlayerChooseWhetherToTakeDamage(bool damage, int expectedLife)
    {
        var (t, source, urborg) = Position("Llanowar Wastes", "Urborg");
        bool choiceSeen = false, invalidRefused = false;
        t.ChoiceAnswer = p =>
        {
            var options = p.ChoiceOptions;
            if (options?.Count != 2) return null;
            choiceSeen = true;
            invalidRefused = t.Facade.SubmitAsync(
                new ChoiceCommand(p.ChoiceView!.Kind, [Guid.Empty]) { PlayerId = p.PlayerId }).IsFaulted;
            var selected = options.Single(option =>
                option.Label.Contains("damage", StringComparison.OrdinalIgnoreCase) == damage);
            return new ChoiceCommand(p.ChoiceView!.Kind, [selected.Id]);
        };
        await t.RunAsync(t.InMain(() => new PlayLandCommand(urborg!.InstanceId),
            () => new ActivateManaAbilityCommand(source.InstanceId, "B")));
        choiceSeen.Should().BeTrue($"the source has two black mana abilities (life was {t.Alice.LifeTotal})");
        invalidRefused.Should().BeTrue();
        t.Alice.LifeTotal.Should().Be(expectedLife);
        source.IsTapped.Should().BeTrue();
        t.Problems.Should().BeEmpty();
    }

    [Theory]
    [InlineData("Forest", CardSubtype.Forest, "G", "", false)]
    [InlineData("Snow-Covered Forest", CardSubtype.Forest, "G", "", false)]
    [InlineData("Dryad Arbor", CardSubtype.Forest, "G", "", false)]
    [InlineData("Tropical Island", CardSubtype.Forest, "G", "U", false)]
    [InlineData("Steam Vents", CardSubtype.Island, "U", "R", false)]
    [InlineData("Steam Vents", CardSubtype.Mountain, "R", "", true)]
    public async Task LosingLandOrJustOneTypeRemovesOnlyItsIntrinsicMana(
        string cardName, CardSubtype type, string lost, string remaining, bool removeLand)
    {
        var (t, source, _) = Position(cardName, "");
        var layers = t.Facade.ContinuousEffects;
        var reference = source.Abilities.OfType<ManaAbility>().Single(a => a.ManaGenerated.ToString() == lost);
        reference.GivenBy.Should().Be(type);
        var remove = RemoveType(source, type, removeLand);
        var activator = new ManaAbilityActivator();
        var step = 0;
        var restored = false;
        await t.RunAsync(prompt =>
        {
            if (!t.AliceTurn || !t.IsMain) return null;
            if (step++ == 0)
            {
                layers.Register(remove);
                Payment.AbilitiesOf(source, layers).Select(a => a.ManaGenerated.ToString()).Should()
                    .Equal(remaining.Select(c => c.ToString()));
                activator.CanActivateManaAbility(reference, t.Alice).Should().BeFalse();
                Payment.UseOf(reference, layers).Ability.Should().BeNegative();
                t.Facade.SubmitAsync(new ActivateManaAbilityCommand(source.InstanceId, lost) { PlayerId = prompt.PlayerId })
                    .IsFaulted.Should().BeTrue("the previously offered colour is gone");
                source.IsTapped.Should().BeFalse();
                t.Alice.ManaPool.Total.Should().Be(0);
            }
            else if (step == 2)
            {
                Colors(t, source).Should().Be(remaining);
                ManaRefs(prompt, source).Count().Should().Be(remaining.Length);
                layers.Unregister(remove);
            }
            else if (step == 3)
            {
                var again = Payment.AbilitiesOf(source, layers);
                again.Count(a => a.ManaGenerated.ToString() == lost).Should().Be(1);
                ManaRefs(prompt, source).Should().ContainSingle();
                restored = true;
                return new ActivateManaAbilityCommand(source.InstanceId, lost);
            }
            return null;
        }, maxTurns: 3);
        t.Problems.Should().BeEmpty();
        restored.Should().BeTrue();
        source.IsTapped.Should().BeTrue();
    }

    [Fact]
    public async Task CopyKeepsItsOwnTypesWhenTheOriginalChanges()
    {
        var t = LiveTable.Create(new Seat(Battlefield: ["Tropical Island", "Wastes"]), new Seat());
        var original = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Tropical Island");
        var copy = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Wastes");
        var layers = t.Facade.ContinuousEffects;
        CopyEffects.RegisterCopy(layers, copy, original);
        layers.Register(RemoveType(original, CardSubtype.Forest, removeLand: false));

        var checkedOffer = false;
        await t.RunAsync(t.InMain(() =>
        {
            Colors(t, original).Should().Be("U");
            Colors(t, copy).Should().Be("UG");
            Payment.AbilitiesOf(copy, layers).Select(a => a.ManaGenerated.ToString()).Should().Equal("G", "U");
            checkedOffer = true;
            return new ActivateManaAbilityCommand(copy.InstanceId, "G");
        }));
        t.Problems.Should().BeEmpty();
        checkedOffer.Should().BeTrue();
        original.IsTapped.Should().BeFalse();
        copy.IsTapped.Should().BeTrue();
    }

    [Fact]
    public async Task PrintedManaSurvivesLosingAnIntrinsicType()
    {
        var (t, source, _) = Position("Murmuring Bosk", "");
        t.Facade.ContinuousEffects.Register(RemoveType(source, CardSubtype.Forest, removeLand: false));
        var checkedOffer = false;
        await t.RunAsync(t.InMain(() =>
        {
            Colors(t, source).Should().Be("WB");
            checkedOffer = true;
            return new ActivateManaAbilityCommand(source.InstanceId, "B");
        }));
        t.Problems.Should().BeEmpty();
        checkedOffer.Should().BeTrue();
        t.Alice.LifeTotal.Should().Be(19);
    }

    [Fact]
    public async Task PassOnlySkippingStillOffersADerivedManaAbility()
    {
        var (t, source, _) = Position("Wooded Foothills", "Moon");
        var offered = false;
        await t.RunAsync(p =>
        {
            if (offered || !t.AliceTurn) return null;
            p.ExpectedKinds.Should().Equal(nameof(PassPriorityCommand), nameof(ActivateManaAbilityCommand));
            ManaRefs(p, source).Should().ContainSingle();
            offered = true;
            return new ActivateManaAbilityCommand(source.InstanceId, "");
        }, autoPassPrefs: _ => new AutoPassPrefs(false, new Dictionary<string, string>()));
        t.Problems.Should().BeEmpty();
        offered.Should().BeTrue();
        source.IsTapped.Should().BeTrue();
    }

    [Fact]
    public async Task FloatInResponseToLandDestructionAndSpendAfterTheLandIsGone()
    {
        var t = LiveTable.Create(new Seat(Hand: ["Lightning Bolt"], Battlefield: ["Wooded Foothills"]),
            new Seat(Hand: ["Stone Rain"], Battlefield: ["Blood Moon", "Mountain", "Mountain", "Mountain"]));
        var source = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Wooded Foothills");
        var bolt = t.In(t.Alice, ZoneType.Hand, "Lightning Bolt");
        var rain = t.In(t.Bob, ZoneType.Hand, "Stone Rain");
        t.PreferTargets.Add(source.InstanceId);
        StepStateType? floatedIn = null;
        var castWithFloat = false;
        await t.RunAsync(alice: p =>
        {
            if (t.AliceTurn || !t.IsMain) return null;
            if (rain.Zone == ZoneType.Stack && floatedIn is null)
            {
                ManaRefs(p, source).Should().ContainSingle();
                floatedIn = t.Facade.CurrentPhase;
                return new ActivateManaAbilityCommand(source.InstanceId, "R");
            }
            if (source.Zone == ZoneType.Graveyard && bolt.Zone == ZoneType.Hand)
            {
                t.Facade.CurrentPhase.Should().Be(floatedIn);
                t.Alice.ManaPool.Red.Should().Be(1);
                p.LegalActions!.CastableCardIds.Should().Contain(bolt.InstanceId);
                castWithFloat = true;
                return LiveTable.Cast(bolt);
            }
            return null;
        }, bob: _ => !t.AliceTurn && t.IsMain && rain.Zone == ZoneType.Hand ? LiveTable.Cast(rain) : null,
            maxTurns: 2);
        t.Problems.Should().BeEmpty();
        castWithFloat.Should().BeTrue();
        bolt.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task AResolutionPaymentCanUseTheDerivedSourceWithoutGrantingPriority()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Lightning Bolt"], Battlefield: ["Mountain", "Wooded Foothills"]),
            new Seat(Hand: ["Mana Tithe"], Battlefield: ["Plains", "Blood Moon"]));
        var bolt = t.In(t.Alice, ZoneType.Hand, "Lightning Bolt");
        var tithe = t.In(t.Bob, ZoneType.Hand, "Mana Tithe");
        var mountain = t.In(t.Alice, ZoneType.Battlefield, "Mountain");
        var fetch = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Wooded Foothills");
        var paidOnResolution = false;
        t.ManaAnswer = p =>
        {
            if (p.PlayerId != t.Alice.Id) return null;
            if (p.ManaPayment?.TotalCost == "{R}")
                return new ChooseManaCommand([mountain.InstanceId]);
            if (p.ManaPayment?.TotalCost != "{1}") return null;
            p.ExpectedKinds.Should().NotContain(nameof(PassPriorityCommand));
            p.ManaPayment.PayableSources.Should().Contain(s => s.PermanentId == fetch.InstanceId);
            paidOnResolution = true;
            return new ChooseManaCommand([fetch.InstanceId]);
        };
        await t.RunAsync(t.InMain(() => LiveTable.Cast(bolt)),
            _ => bolt.Zone == ZoneType.Stack && tithe.Zone == ZoneType.Hand ? LiveTable.Cast(tithe) : null);
        t.Problems.Should().BeEmpty();
        paidOnResolution.Should().BeTrue();
        fetch.IsTapped.Should().BeTrue();
        t.Bob.LifeTotal.Should().Be(17);
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public async Task FreshLandMustHaveHasteIfItIsACreature(bool animate, bool haste, bool canTap)
    {
        var t = LiveTable.Create(new Seat(Hand: ["Forest", "Llanowar Elves"]), new Seat());
        var forest = (Permanent)t.In(t.Alice, ZoneType.Hand, "Forest");
        var elves = t.In(t.Alice, ZoneType.Hand, "Llanowar Elves");
        t.Facade.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (animate && ReferenceEquals(e.Card, forest) && e.ToZone == ZoneType.Battlefield)
                TypeEffects.RegisterLandAnimation(t.Facade.ContinuousEffects, forest, null, 2, 2, haste);
        });
        var seen = false;
        await t.RunAsync(t.InMain(() => new PlayLandCommand(forest.InstanceId), () =>
        {
            var prompt = t.Prompts.Last();
            seen = true;
            ManaRefs(prompt, forest).Any().Should().Be(canTap);
            prompt.LegalActions!.CastableCardIds.Contains(elves.InstanceId).Should().Be(canTap);
            return canTap ? new ActivateManaAbilityCommand(forest.InstanceId, "G") : null;
        }));
        t.Problems.Should().BeEmpty();
        seen.Should().BeTrue();
        forest.IsTapped.Should().Be(canTap);
    }

    [Fact]
    public async Task ALandWithRestrictedAndUnrestrictedOutputOffersBothAbilities()
    {
        var (t, source, _) = Position("Ancient Ziggurat", "Leyline");
        var offered = false;
        t.ChoiceAnswer = p =>
        {
            var options = p.ChoiceOptions!;
            options.Should().HaveCount(2);
            options.Should().ContainSingle(o => o.Label.Contains("creature", StringComparison.OrdinalIgnoreCase));
            offered = true;
            return new ChoiceCommand(p.ChoiceView!.Kind,
                [options.Single(o => o.Label.Contains("Mountain", StringComparison.Ordinal)).Id]);
        };
        await t.RunAsync(t.InMain(() => new ActivateManaAbilityCommand(source.InstanceId, "R"), () =>
        {
            t.Alice.ManaPool.Units.Should().ContainSingle().Which.Restriction.Should().BeNull();
            return null;
        }));
        t.Problems.Should().BeEmpty();
        offered.Should().BeTrue();
    }

    [Fact]
    public async Task ACollisionAtThreeSeatsIsAnIndependentChoice()
    {
        var t = LiveTable.Create(new Seat(Hand: ["Urborg, Tomb of Yawgmoth"], Battlefield: ["Llanowar Wastes"]),
            new Seat(), new Seat());
        var source = t.In(t.Alice, ZoneType.Battlefield, "Llanowar Wastes");
        var urborg = t.In(t.Alice, ZoneType.Hand, "Urborg, Tomb of Yawgmoth");
        var answered = false;
        t.ChoiceAnswer = p =>
        {
            answered = true;
            var choice = p.ChoiceOptions!.Single(o => o.Label.Contains("Swamp", StringComparison.Ordinal));
            return new ChoiceCommand(p.ChoiceView!.Kind, [choice.Id]);
        };
        await t.RunAsync(t.InMain(() => new PlayLandCommand(urborg.InstanceId),
            () => new ActivateManaAbilityCommand(source.InstanceId, "B"),
            () =>
            {
                t.Alice.ManaPool.Black.Should().Be(1);
                return null;
            }));
        t.Problems.Should().BeEmpty();
        answered.Should().BeTrue();
        t.Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task LosingTheGrantOwnerDuringTheChoiceLeavesPriorityWithTheActivator()
    {
        var t = LiveTable.Create(new Seat(Battlefield: ["Llanowar Wastes"]), new Seat(),
            new Seat(Hand: ["Urborg, Tomb of Yawgmoth"]));
        var source = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Llanowar Wastes");
        var urborg = t.In(t.Carol, ZoneType.Hand, "Urborg, Tomb of Yawgmoth");
        t.Facade.Zones.MoveCard(urborg, ZoneType.Hand, ZoneType.Battlefield);
        Task? departure = null;
        t.CancelPrompt = p =>
        {
            if (p.ChoiceView?.Kind != "PickOne" || departure is not null) return false;
            departure = t.Facade.ConcedeAsync(t.Carol.Id);
            return true;
        };
        bool checkedPriority = false;
        await t.RunAsync(t.InMain(() => new ActivateManaAbilityCommand(source.InstanceId, "B"), () =>
        {
            t.Carol.HasLost.Should().BeTrue();
            source.IsTapped.Should().BeFalse();
            t.Alice.ManaPool.Total.Should().Be(0);
            checkedPriority = true;
            return new ActivateManaAbilityCommand(source.InstanceId, "C");
        }));
        t.Problems.Should().BeEmpty();
        departure.Should().NotBeNull();
        await departure!.WaitAsync(HangGuard.Bound);
        checkedPriority.Should().BeTrue();
        t.Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task ASourceThatReturnsDuringTheColourChoicePaysNothing()
    {
        var (t, source, urborg) = Position("Llanowar Wastes", "Urborg");
        var chose = false;
        t.ChoiceAnswer = p =>
        {
            var options = p.ChoiceOptions!;
            if (options.Count != 2) return null;
            chose = true;
            t.Facade.Zones.MoveCard(source, ZoneType.Battlefield, ZoneType.Exile);
            t.Facade.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield);
            return new ChoiceCommand(p.ChoiceView!.Kind,
                [options.Single(o => o.Label.Contains("damage", StringComparison.OrdinalIgnoreCase)).Id]);
        };
        await t.RunAsync(t.InMain(() => new PlayLandCommand(urborg!.InstanceId),
            () => new ActivateManaAbilityCommand(source.InstanceId, "B"),
            () =>
            {
                source.IsTapped.Should().BeFalse();
                t.Alice.ManaPool.Total.Should().Be(0);
                return null;
            }));
        t.Problems.Should().BeEmpty();
        chose.Should().BeTrue();
        t.Alice.LifeTotal.Should().Be(20);
        source.IsTapped.Should().BeFalse();
    }

    [Fact]
    public async Task ReplayAtCollisionAndAfterTheFloatRebindsTheSourceAndChoice()
    {
        static LiveTable Setup()
        {
            var (table, _, _) = Position("Llanowar Wastes", "Urborg");
            table.KeepOpeningHands = true;
            return table;
        }
        var t = Setup();
        using var facade = t.Facade;
        var land = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Llanowar Wastes");
        var urborg = t.In(t.Alice, ZoneType.Hand, "Urborg, Tomb of Yawgmoth");
        GameSnapshot? before = null, choice = null, after = null;
        Guid? pick = null;
        t.ChoiceAnswer = p =>
        {
            choice = facade.SaveSnapshot();
            pick = p.ChoiceOptions!.Single(o => o.Label.Contains("Swamp", StringComparison.Ordinal)).Id;
            return new ChoiceCommand(p.ChoiceView!.Kind, [pick.Value]);
        };
        await t.RunAsync(t.InMain(() => new PlayLandCommand(urborg.InstanceId), () =>
        {
            before = facade.SaveSnapshot();
            return new ActivateManaAbilityCommand(land.InstanceId, "B");
        }, () =>
        {
            after = facade.SaveSnapshot();
            return null;
        }));
        t.Problems.Should().BeEmpty();

        static async Task<GameFacade> Restore(GameSnapshot? saved, Action<GameFacade>? subscribe = null)
        {
            saved.Should().NotBeNull();
            var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
            return await GameFacade.FromSnapshot(snapshot, () => Setup().Facade, onFacadeCreated: subscribe).WaitAsync(HangGuard.Bound);
        }
        static CardSnapshotDto Land(GameFacade game) => game.GetState().Players[0].Battlefield.Cards
            .Single(card => card.Name == "Llanowar Wastes");

        using var undo = await Restore(before);
        Land(undo).Tapped.Should().BeFalse();
        undo.Alice.ManaPool.Black.Should().Be(0);
        var choices = Channel.CreateUnbounded<PromptDto>();
        using var atChoice = await Restore(choice, f => f.SubscribePrompts(p => choices.Writer.TryWrite(p)));
        Land(atChoice).Tapped.Should().BeFalse();
        PromptDto prompt;
        do { prompt = await choices.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound); }
        while (!prompt.ExpectedKinds.Contains(nameof(ChoiceCommand)));
        prompt.ChoiceOptions!.Select(o => o.Id).Should().Contain(pick!.Value);
        await atChoice.SubmitAsync(new ChoiceCommand(prompt.ChoiceView!.Kind, [pick.Value]) { PlayerId = atChoice.Alice.Id });
        using var floated = await Restore(after);
        Land(floated).Tapped.Should().BeTrue();
        floated.Alice.ManaPool.Black.Should().Be(1);
        floated.Alice.LifeTotal.Should().Be(20);
        floated.LiveStack.Count.Should().Be(0);
    }

    private static DefinedEffect RemoveType(Permanent source, CardSubtype type, bool removeLand) =>
        new(ContinuousEffectDef.Of(Selector.Source, new LayerPart.Type(removeLand
            ? TypeChange.Remove(types: [CardType.Land])
            : TypeChange.Remove(subtypes: [type]))), Layer.Type, source);

    private static (LiveTable Table, Permanent Source, ICard? Urborg) Position(
        string name, string effect, string? spell = null)
    {
        var hand = new List<string>();
        if (effect == "Urborg") hand.Add("Urborg, Tomb of Yawgmoth");
        if (spell is not null) hand.Add(spell);
        var t = LiveTable.Create(
            new Seat(Hand: hand.ToArray(), Battlefield: effect == "Leyline" ? [name, "Leyline of the Guildpact"] : [name]),
            new Seat(Battlefield: effect == "Moon" ? ["Blood Moon"] : []));
        var source = (Permanent)t.In(t.Alice, ZoneType.Battlefield, name);
        if (effect == "Types")
        {
            t.Facade.ContinuousEffects.Register(TypeEffects.AddType(source, CardType.Land));
            t.Facade.ContinuousEffects.Register(TypeEffects.AddSubtype(source, CardSubtype.Mountain));
        }
        var urborg = effect == "Urborg" ? t.In(t.Alice, ZoneType.Hand, hand[0]) : null;
        return (t, source, urborg);
    }

    private static IEnumerable<AbilityRefDto> ManaRefs(PromptDto prompt, Permanent source) =>
        prompt.LegalActions!.ActivatableAbilities.Where(a =>
            a.PermanentInstanceId == source.InstanceId && a.Kind == PriorityLegalActions.ManaKind);

    private static string Colors(LiveTable t, Permanent source) =>
        t.Facade.GetState().Players.SelectMany(p => p.Battlefield.Cards!)
            .Single(c => c.InstanceId == source.InstanceId).ProducedManaColors;
}
