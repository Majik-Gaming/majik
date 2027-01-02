using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Layers;

/// <summary>
/// #4588 — the engine's power and toughness effects are data. The legacy service,
/// which still answers the game, reads the same data from the live game
/// (<c>LiveDefinition</c>), so the two readings are held to each other here for
/// every kind of filter and quantity until the switch (6.10, #4592).
/// </summary>
[Trait("Category", "LayerEngine")]
[Trait("Category", "Guard")]
public sealed class PtEffectsAsDataTests
{
    private static readonly Quantity GreatestControlledCreaturePower =
        Quantity.GreatestPower(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl));

    private static readonly Quantity GreatestControlledArtifactManaValue =
        Quantity.GreatestManaValue(Selector.Permanents(ObjectFilter.Is(CardType.Artifact) & ObjectFilter.YouControl));

    private static readonly Quantity DistinctControlledLandNames =
        Quantity.DistinctNamesAmong(Selector.Permanents(ObjectFilter.Is(CardType.Land) & ObjectFilter.YouControl));

    private static ObjectFilter[] Filters(PlayerRef otherPlayer) =>
    [
        ObjectFilter.Any,
        ObjectFilter.Named("Elf"),
        ObjectFilter.OfChosenCreatureType,
        ObjectFilter.OfChosenColor,
        ObjectFilter.Is(CardType.Creature),
        ObjectFilter.Is(CardSubtype.Elf),
        ObjectFilter.Is(CardSupertype.Legendary),
        ObjectFilter.Historic,
        ObjectFilter.PermanentCard,
        new ConditionDef.GraveyardCount(Quantity.Count(Selector.CardsIn(ZoneType.Graveyard,
            ObjectFilter.OwnedByYou & ObjectFilter.PermanentCard)), ConditionDef.CountComparison.AtLeast, 1).AsFilter(),
        ObjectFilter.Is(ManaColor.Green),
        ObjectFilter.HasKeyword("Flying"),
        ObjectFilter.PermanentManaValueAtLeast(2),
        ObjectFilter.CardManaValueAtMost(2),
        ObjectFilter.YouControl,
        ObjectFilter.For(otherPlayer, ObjectFilter.YouControl),
        ObjectFilter.OpponentControls,
        ObjectFilter.AnOpponentControls,
        ObjectFilter.Other,
        ObjectFilter.Token,
        ObjectFilter.Tapped,
        ObjectFilter.Monstrous,
        new ObjectFilter.IsModified(),
        ObjectFilter.Suspected,
        new ObjectFilter.IsTransformed(),
        ObjectFilter.Attacking,
        new ObjectFilter.EnteredThisTurn(),
        new ObjectFilter.SourceMatches(new ObjectFilter.EnteredThisTurn()),
        new ObjectFilter.PricePaidWas(AlternativePriceKeyword.Dash),
        new ObjectFilter.Blocking(),
        ObjectFilter.Blocked,
        ObjectFilter.Named("Goblin"),
        ObjectFilter.SharesNameWithSource,
        ObjectFilter.HasAttached(ObjectFilter.Is(CardType.Artifact)),
        new ObjectFilter.AttachedToMatching(ObjectFilter.Is(CardSubtype.Elf)),
        new ObjectFilter.ReadAsController(ObjectFilter.DuringYourTurn),
        new ObjectFilter.IsAttackingAlone(),
        new ObjectFilter.BlocksSource(),
        new ObjectFilter.IsCommander(),
        ObjectFilter.Enchanted,
        ObjectFilter.Modified,
        new ObjectFilter.ExactPt(2, 2),
        new ObjectFilter.BaseSize(1, 2),
        new ObjectFilter.PowerEqualsToughness(),
        ObjectFilter.DuringYourTurn,
        new ObjectFilter.InAnotherTurn(),
        ObjectFilter.YouHaveCastNoSpellThisTurn,
        new ConditionDef.PlayerCount(ConditionDef.CountSubject.You, ConditionDef.CountMeasure.Life, ConditionDef.CountComparison.AtLeast, 20).AsFilter(),
        new ConditionDef.PlayerCount(ConditionDef.CountSubject.You, ConditionDef.CountMeasure.Life, ConditionDef.CountComparison.AtLeast, 21).AsFilter(),
        new ObjectFilter.TurnCountAtLeast(new QuantityDef.TurnCount(QuantityDef.TurnFact.SpellsCast), 1),
        new ObjectFilter.TurnCountAtLeast(new QuantityDef.TurnCount(QuantityDef.TurnFact.SpellsCast), 2),
        ObjectFilter.YouHadNonlandEntries(1),
        ObjectFilter.OwnedByYou,
        ObjectFilter.SourceHasCounters(CounterType.Charge, 2, 4),
        ObjectFilter.HasCounters(),
        ObjectFilter.HasCounters(atLeast: 3),
        ObjectFilter.HasCounters(atLeast: 4),
        ObjectFilter.HasCounters(CounterType.Charge),
        ObjectFilter.HasCounters(CounterType.Charge, 3),
        ObjectFilter.HasCounters(CounterType.Charge, 4),
        ObjectFilter.PowerAtLeast(3),
        ObjectFilter.PowerAtMost(2),
        ObjectFilter.ToughnessAtLeast(3),
        ObjectFilter.ToughnessAtMost(2),
        ObjectFilter.Multicolored,
        ObjectFilter.Monocolored,
        ObjectFilter.PowerLessThanSource,
        ObjectFilter.PowerGreaterThanSource,
        ObjectFilter.AttachedHost,
        ObjectFilter.SharesCreatureTypeWithAttachedHost,
        new ObjectFilter.ExiledWithIt(ObjectFilter.Is(CardType.Creature)),
        ObjectFilter.SourceAttached,
        ObjectFilter.YouControlA(ObjectFilter.Is(CardSubtype.Elf)),
        ObjectFilter.YouControlA(ObjectFilter.Is(CardSubtype.Forest) & ObjectFilter.Tapped),
        ObjectFilter.YouControlAtLeast(2, ObjectFilter.Is(CardSubtype.Elf)),
        ObjectFilter.YouControlAtLeast(3, ObjectFilter.Is(CardSubtype.Elf)),
        new ObjectFilter.DeclarationBattlefieldCount(ObjectFilter.Is(CardType.Artifact), 2),
        ObjectFilter.YouControlTotalPower(6),
        ObjectFilter.YouControlTotalPower(7), // Alice's effective powers are 2 + 4
        ObjectFilter.YouHaveMaxSpeed,
        ObjectFilter.YouArePoisoned,
        ObjectFilter.YouAreTheMonarch,
        ObjectFilter.YouHaveCompletedDungeon,
        ObjectFilter.YouHaveTheInitiative,
        ObjectFilter.YouHaveTheCitysBlessing,
        ObjectFilter.OnTheBattlefield(ObjectFilter.Is(CardType.Creature)),
        ObjectFilter.AttachedToSource,
        ObjectFilter.UnspentBelow(ManaColor.Green, 2),
        ObjectFilter.UnspentBelow(ManaColor.White, 1, ManaColor.Green),
        ObjectFilter.YourDevotionBelow(2, ManaColor.Green),
        ObjectFilter.YourDevotionBelow(3, ManaColor.White, ManaColor.Green),
        ObjectFilter.Is(CardSubtype.Elf) | ObjectFilter.Tapped,
        ObjectFilter.Is(CardType.Creature) & !ObjectFilter.Tapped,
    ];

    private static Quantity[] Quantities =>
    [
        Quantity.Of(3),
        new Quantity.OfLastExiled(ObjectFilter.Is(CardType.Creature), false),
        new Quantity.OfLastExiled(ObjectFilter.Is(CardType.Creature), true),
        Quantity.Count(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl)),
        Quantity.Count(Selector.CardsIn(ZoneType.Graveyard, ObjectFilter.OwnedByYou)),
        Quantity.ManaValuesAmong(Selector.CardsIn(ZoneType.Graveyard, ObjectFilter.OwnedByYou)),
        GreatestControlledCreaturePower,
        GreatestControlledArtifactManaValue,
        Quantity.GreatestManaValue(Selector.CardsIn(ZoneType.Graveyard, ObjectFilter.OwnedByYou)),
        Quantity.TotalManaValue(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl)),
        Quantity.YourLife,
        Quantity.YourParty,
        Quantity.Nonnegative(Quantity.YourLife),
        Quantity.YourGreatestCommanderManaValue,
        Quantity.Unspent(),
        Quantity.Unspent(ManaColor.Green),
        Quantity.CountersOnSource(CounterType.Charge),
        Quantity.ByCountersOnSource(CounterType.Charge, [(0, 2, 5), (3, int.MaxValue, 7)]),
        Quantity.Of(10) - Quantity.CountersOnSource(CounterType.Charge),
        Quantity.BasicLandTypesAmong(Selector.Permanents(ObjectFilter.YouControl)),
        DistinctControlledLandNames,
        Quantity.ColorsAmong(Selector.Permanents(ObjectFilter.YouControl)),
        Quantity.Count(Selector.Permanents(ObjectFilter.YouControl)) * 2,
    ];

    [Fact]
    public void EveryFilterAndQuantity_ReadsTheSameFromTheGameAsFromTheView()
    {
        using var game = new TestGame();
        var elf = game.Enter(game.Alice, Creature("Elf", CardSubtype.Elf));
        var other = game.Place(game.Alice, Creature("Other Elf", CardSubtype.Elf, power: 1));
        var theirs = game.Place(game.Bob, Creature("Goblin", CardSubtype.Goblin, power: 5));
        theirs.IsMonstrous = true;
        theirs.PricePaid = AlternativePriceKeyword.Dash;
        var token = game.Place(game.Bob, Creature("Token", CardSubtype.Elf));
        token.IsToken = true;
        var source = game.Place(game.Alice, new Artifact("Blade", "{2}"));
        source.AttachTo(elf);
        new CreatureTypeChoice(source).Choose("Elf");
        source.ChoicesToWrite.Color = ManaColor.Green;
        var aura = game.Place(game.Alice, new Enchantment("Aura", "{G}", subtypes: [CardSubtype.Aura]));
        aura.AttachTo(elf);
        game.Game.Commanders.Designate(elf, game.Alice, cards: null);
        source.Counters.Add(CounterType.Charge, 3);
        game.Place(game.Alice, Creature("Dead", CardSubtype.Elf), ZoneType.Graveyard);
        game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        game.Place(game.Alice, "Ornithopter", ZoneType.Graveyard); // Same mana value as Forest.
        game.Place(game.Bob, "Colossal Dreadmaw", ZoneType.Graveyard);
        game.SetTurn(game.Alice);
        other.Tap();
        other.IsMonstrous = true;
        game.Place(game.Alice, new Artifact("Chalice", "{4}"));
        game.Place(game.Bob, new Artifact("Blade", "{7}"));
        LiveAttack.Declare(game.Alice, game.Bob, elf);
        LiveAttack.Block(theirs, elf);

        using var scope = game.Game.EnterScope();
        game.Services.TurnState.RecordSpellCast(game.Alice, new HashSet<ManaColor>());
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(other, 3, 0));
        var island = (Permanent)game.Place(game.Alice, "Island");
        game.Place(game.Alice, "Island");
        game.Place(game.Alice, "Plains");
        var copied = (Permanent)game.Place(game.Alice, "Mountain");
        CopyEffects.RegisterCopy(game.Services.Effects, copied, island);
        game.Place(game.Bob, "Swamp");

        var legend = (Permanent)game.Place(game.Alice, "Isamaru, Hound of Konda");
        var saga = game.Place(game.Alice, new Enchantment("Saga", "{2}", subtypes: [CardSubtype.Saga]));
        var delver = (Permanent)game.Place(game.Bob, "Delver of Secrets // Insectile Aberration");
        Transforming.Transform(ResolutionContext.For(game.Bob, null, game.Context(), null), delver).Should().BeTrue();
        game.Services.Effects.Register(TypeEffects.AddSubtype(other, CardSubtype.Cleric));
        game.Services.Effects.Register(TypeEffects.AddType(theirs, CardType.Artifact));
        var capture = LegacyBoard.Capture(game.Game);
        var view = LayerEngine.ComputeWithBaseSizes(capture.Board, capture.Effects);
        GreatestControlledCreaturePower.Evaluate(new EffectScope(view, source.Ref, game.Alice.Ref), source.Ref)
            .Should().Be(4, "Alice's 1/2 gains 3 power and Bob's 5/2 is outside her group");
        GreatestControlledArtifactManaValue.Evaluate(new EffectScope(view, source.Ref, game.Alice.Ref), source.Ref)
            .Should().Be(4, "Alice's Chalice is greater than her Blade, and Bob's Blade is outside her group");
        Quantity.YourGreatestCommanderManaValue.Evaluate(new EffectScope(view, source.Ref, game.Alice.Ref), source.Ref)
            .Should().Be(2, "the designated Elf has mana cost {1}{G}");
        DistinctControlledLandNames.Evaluate(new EffectScope(view, source.Ref, game.Alice.Ref), source.Ref)
            .Should().Be(2, "Alice's land names are Island and Plains after the copy");
        Permanent[] permanents = [elf, other, theirs, token, source, aura, legend, saga, delver];

        var chosenColor = new EffectScope(view, source.Ref, game.Alice.Ref);
        Selector.Permanents(ObjectFilter.OfChosenColor).Select(chosenColor).Should().Contain(elf.Ref).And.NotContain(source.Ref);
        var filters = Filters(game.Bob.Ref);
        Selector.Permanents(new ObjectFilter.AttachedToMatching(ObjectFilter.Is(CardSubtype.Elf)))
            .Select(chosenColor).Should().Contain(source.Ref).And.NotContain(elf.Ref);
        Selector.Permanents(new ObjectFilter.ReadAsController(ObjectFilter.DuringYourTurn))
            .Select(chosenColor).Should().Contain(elf.Ref).And.NotContain(theirs.Ref);
        foreach (var bearer in new Permanent[] { source, elf })
        {
            var live = new LiveScope(bearer, game.Alice, game.Services.Effects);
            var data = new EffectScope(view, bearer.Ref, game.Alice.Ref);
            foreach (var filter in filters)
            {
                var picked = Selector.Permanents(filter).Select(data);
                foreach (var permanent in permanents)
                    LiveDefinition.Matches(filter, live, permanent)
                        .Should().Be(picked.Contains(permanent.Ref), $"{filter} of {permanent.Name}");
            }
            foreach (var quantity in Quantities)
                LiveDefinition.Evaluate(quantity, live)
                    .Should().Be(quantity.Evaluate(data, bearer.Ref), quantity.ToString());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OtherTurnAgreesBetweenLiveAndCapturedData(bool opponentsTurn)
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, new Artifact("Source", "{2}"));
        var filter = new ObjectFilter.InAnotherTurn();
        game.SetTurn(opponentsTurn ? game.Bob : game.Alice);
        using var scope = game.Game.EnterScope();

        var view = LegacyBoard.Capture(game.Game).Compute();
        var live = new LiveScope(source, game.Alice, game.Services.Effects);
        var data = new EffectScope(view, source.Ref, game.Alice.Ref);
        LiveDefinition.Matches(filter, live, source).Should().Be(opponentsTurn);
        Selector.Permanents(filter).Select(data).Contains(source.Ref).Should().Be(opponentsTurn);
    }

    [Fact]
    public void DeclarationCountAgreesWithTheLayersAfterTypeChangesAndPhasing()
    {
        using var game = new TestGame();
        using var context = game.Game.EnterScope();
        var source = game.Place(game.Alice, Creature("Source", CardSubtype.Elf));
        var creature = game.Place(game.Bob, Creature("Animated", CardSubtype.Elf));
        var artifact = game.Place(game.Alice, new Artifact("Present", "{2}"));
        var phased = game.Place(game.Bob, new Artifact("Phased", "{2}"));
        phased.SetPhasedStatus(new(game.Bob.Id));
        var effects = game.Services.Effects;
        var live = new LiveScope(source, game.Alice, effects) { AtDeclaration = true };
        var filter = new ObjectFilter.DeclarationBattlefieldCount(ObjectFilter.Is(CardType.Artifact), 2);

        Check(false);
        effects.Register(TypeEffects.AddType(creature, CardType.Artifact));
        Check(true);
        artifact.SetPhasedStatus(new(game.Alice.Id));
        Check(false);

        void Check(bool expected)
        {
            var capture = LegacyBoard.Capture(game.Game);
            var view = capture.Compute();
            var layer = new EffectScope(view, source.Ref, game.Alice.Ref);
            Selector.Permanents(filter).Select(layer).Contains(source.Ref).Should().Be(expected);
            LiveDefinition.Matches(filter, live, source).Should().Be(expected);
            LiveDefinition.Matches(filter, live, source).Should().Be(expected, "the cached answer agrees too");
        }
    }

    [Fact]
    public void HistoricAndLegendaryAgreeWhenAnAttackerLosesAndRegainsItsSupertype()
    {
        using var game = new TestGame();
        var legend = (Permanent)game.Place(game.Alice, "Isamaru, Hound of Konda");
        var effects = game.Services.Effects;
        LiveAttack.Declare(game.Alice, game.Bob, legend);
        var scope = new LiveScope(legend, game.Alice, effects) { AtDeclaration = true };
        Check(true);
        var removes = TypeEffects.RemoveSupertype(legend, CardSupertype.Legendary);
        effects.Register(removes);
        Check(false);
        effects.Unregister(removes);
        Check(true);

        void Check(bool expected)
        {
            LiveDefinition.Matches(ObjectFilter.Historic, scope, legend).Should().Be(expected);
            LiveDefinition.Matches(ObjectFilter.Is(CardSupertype.Legendary), scope, legend).Should().Be(expected);
            var capture = LegacyBoard.Capture(game.Game);
            var view = capture.Compute();
            ObjectFilter.Historic.Matches(new EffectScope(view, legend.Ref, game.Alice.Ref),
                capture.Board.Find(legend.Ref)!, view[legend.Ref]).Should().Be(expected);
        }
    }

    [Theory]
    [InlineData("Wear // Tear", ZoneType.Hand, "Wear", "Tear")]
    [InlineData("Bottomless Pool // Locker Room", ZoneType.Battlefield, "Bottomless Pool", "Locker Room")]
    [InlineData("Island // Island", ZoneType.Hand, "Island", "Island")]
    public void BothEvaluatorsMatchTheActiveNamesOfAnObject_CR201_2a_CR709(
        string display, ZoneType zone, string first, string second)
    {
        using var game = new TestGame();
        var card = (Card)game.Place(game.Alice, display, zone);
        if (zone == ZoneType.Battlefield && card is Permanent room)
        {
            room.SetDoor(0, true);
            room.SetDoor(1, true);
        }
        var source = game.Place(game.Alice, new Artifact(second, "{2}"));
        using var scope = game.Game.EnterScope();

        Check(ObjectFilter.Named(first), true);
        Check(ObjectFilter.Named(second), true);
        Check(ObjectFilter.SharesNameWithSource, true);
        Check(ObjectFilter.Named(display), false);

        if (zone == ZoneType.Battlefield && card is Permanent locking)
        {
            locking.SetDoor(1, false);
            Check(ObjectFilter.Named(first), true);
            Check(ObjectFilter.Named(second), false);
            Check(ObjectFilter.SharesNameWithSource, false);
            locking.MarkFaceDown();
            Check(ObjectFilter.Named(first), false);
        }

        void Check(ObjectFilter filter, bool expected)
        {
            var live = new LiveScope(source, game.Alice, game.Services.Effects);
            LiveDefinition.Matches(filter, live, card).Should().Be(expected);
            var capture = LegacyBoard.Capture(game.Game);
            var view = capture.Compute();
            var data = new EffectScope(view, source.Ref, game.Alice.Ref);
            filter.Matches(data, capture.Board.Find(card.Ref)!, view[card.Ref]).Should().Be(expected);
        }
    }

    [Fact]
    public void ADepartedRoomKeepsOnlyTheNamesItLastHad_CR608_2h()
    {
        using var game = new TestGame();
        using var scope = game.Game.EnterScope();
        var room = (Permanent)game.Place(game.Alice, "Bottomless Pool // Locker Room");
        var copy = game.Place(game.Alice, new Artifact("Copy", "{2}"));
        var locker = game.Place(game.Alice, new Artifact("Locker Room", "{2}"));
        var pool = game.Place(game.Alice, new Artifact("Bottomless Pool", "{2}"));
        room.SetDoor(0, true);
        CopyEffects.RegisterCopy(game.Services.Effects, copy, room);
        copy.SetDoor(1, true);
        var departed = copy.Ref;
        game.Services.Zones.MoveCard(copy, ZoneType.Battlefield, ZoneType.Graveyard, game.Alice);
        var known = game.Game.Memory.Of(departed)!;

        var live = new LiveScope(copy, game.Alice, game.Services.Effects, AttachmentState: known.Status, SourceHasLeft: true) { LastNames = known.Names };
        var capture = LegacyBoard.Capture(game.Game);
        var view = capture.Compute();
        var data = new EffectScope(view, departed, game.Alice.Ref);
        var filter = ObjectFilter.SharesNameWithSource;
        foreach (var (card, expected) in new[] { (locker, true), (pool, false) })
        {
            LiveDefinition.Matches(filter, live, card).Should().Be(expected);
            filter.Matches(data, capture.Board.Find(card.Ref)!, view[card.Ref]).Should().Be(expected);
        }
    }

    /// <summary>A kind added without a case above is not held to anything.</summary>
    [Fact]
    public void EveryKindOfFilterAndQuantity_IsComparedAbove()
    {
        var seen = new HashSet<Type>();
        foreach (var filter in Filters(default)) Walk(filter, typeof(ObjectFilter));
        foreach (var quantity in Quantities) Walk(quantity, typeof(Quantity));

        // A function, and the card-type count that only a characteristic-defining
        // ability uses (6.9), are not read from the live game.
        Kinds(typeof(ObjectFilter)).Concat(Kinds(typeof(Quantity)))
            .Where(t => t.Name is not ("CustomQuantity" or "CardTypesOf") && !t.IsAssignableTo(typeof(ObjectFilter.LiveOnly)))
            .Should().BeSubsetOf(seen);

        void Walk(object node, Type kind)
        {
            seen.Add(node.GetType());
            foreach (var inner in node.GetType().GetProperties().Where(p => p.PropertyType == kind))
                Walk(inner.GetValue(node)!, kind);
        }

        static IEnumerable<Type> Kinds(Type closed) =>
            closed.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).Where(t => t.IsSubclassOf(closed));
    }

    /// <summary>CR 613.4c-d — a counter applies in 7c, before power and toughness are
    /// switched: a 2/2 with a -0/-1 counter is 2/1, and switched it is 1/2.</summary>
    [Fact]
    public void Rule613_4_ACounterAppliesBeforeTheSwitch()
    {
        using var game = new TestGame();
        var bear = game.Place(game.Alice, Creature("Bear", CardSubtype.Bear));
        bear.Counters.Add(new CounterType("-0/-1"), 1);

        using var scope = game.Game.EnterScope();
        game.Services.Effects.Register(PtEffects.SwitchPt(bear));

        (bear.Power, bear.Toughness).Should().Be((1, 2));
        var view = LegacyBoard.Capture(game.Game).Compute();
        (view[bear.Ref].Power, view[bear.Ref].Toughness).Should().Be((1, 2));
    }

    /// <summary>CR 613.1f — a keyword a "gets +1/+1 and has ..." effect gives is an
    /// ability of layer 6, so the reads that stop there (hexproof for targeting) see it (#4645).</summary>
    [Fact]
    public void Rule613_1f_AKeywordGivenWithABonus_IsThereInLayer6()
    {
        using var game = new TestGame();
        var lord = game.Place(game.Alice, Creature("Lord", CardSubtype.Elf));
        var elf = game.Place(game.Alice, Creature("Elf", CardSubtype.Elf));
        var blade = game.Place(game.Alice, new Artifact("Blade", "{2}"));
        blade.AttachTo(elf);

        using var scope = game.Game.EnterScope();
        game.Services.Effects.Register(PtEffects.Lord(lord, CardSubtype.Elf, grantedKeywords: ["Hexproof"]));
        game.Services.Effects.Register(PtEffects.AttachedBoost(blade, 1, 0, ["Flying"]));

        elf.HasEffectiveKeyword("Hexproof").Should().BeTrue();
        elf.HasEffectiveKeyword("Flying").Should().BeTrue();
        (elf.Power, elf.Toughness).Should().Be((4, 3));
        game.Services.Effects.Compute(elf).Keywords.Should().Contain(["Hexproof", "Flying"]);
    }

    /// <summary>The engine's power and toughness effects are definitions: no class of
    /// the engine's own is in a layer 7 sublayer. A card factory's own classes are
    /// ported by step 6.9 (#4591).</summary>
    [Fact]
    public void NoEngineClass_IsAPowerOrToughnessEffect()
    {
        var declares = new Regex(@"override\s+Layer\s+Layer\b[^;{]*(=>|\{)[^;]*Layer\.PT_");
        var offenders = Ratchet.Working.Files("Majik.Core")
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) && !f.Contains("/CardData/Factories/", StringComparison.Ordinal))
            .Where(f => declares.IsMatch(Ratchet.Working.Read(f) ?? string.Empty))
            .ToList();

        offenders.Should().BeEmpty("write the effect with PtEffects, which makes data the layer engine reads");
        declares.IsMatch("public override Layer Layer => Layer.PT_Modify;").Should().BeTrue("the scan finds one");
    }

    private static Creature Creature(string name, CardSubtype subtype, int power = 2)
    {
        var creature = new Creature(name, "{1}{G}", power, 2);
        creature.AddSubtype(subtype);
        return creature;
    }
}
