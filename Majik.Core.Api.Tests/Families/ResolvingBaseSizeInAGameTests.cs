using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed partial class ResolvingBaseSizeInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DiminishSetsTheBaseUnderAnExistingPumpAndCounter(int seats)
    {
        using var game = Table.New(deck: ["Island", "Island"], atLeast: seats);
        game.SetTurn(game.Alice);
        var creature = (Permanent)game.Place(game.Bob, new Creature("Size fixture", "", 6, 6));
        using (game.Game.EnterScope()) creature.Counters.Add(CounterType.PlusOnePlusOne, 1);
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(creature, 3, 3));
        Size(10, 10);

        var face = EmbeddedCardRepository.Shared.GetByName("Diminish")!;
        var family = new InstructionSpellFamily();
        var reading = family.Read(face, face.OracleText!);
        Assert.NotNull(reading);
        var spell = family.DefineSpell(reading);
        Assert.NotNull(spell);
        var definition = CardDefinition.Instant(face.Name, face.ManaCost!).WithSpell(spell).Build();
        var card = game.Place(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        game.AddMana(game.Alice, "U");
        Assert.True(await game.CastAsync(game.Alice, card, creature));
        await game.ResolveAsync();
        Size(5, 5);

        await game.RunTurnAsync(game.Alice, 1);
        Size(7, 7);

        void Size(int power, int toughness)
        {
            Assert.Equal((power, toughness), (creature.GetEffectivePower(), creature.GetEffectiveToughness()));
            var row = LegacyBoard.Capture(game.Game).Compute()[creature.Ref];
            Assert.Equal((power, toughness), (row.Power, row.Toughness));
        }
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheLastSetterWinsAndCountersStay(int seats, bool growLast)
    {
        using var game = Table.New(deck: [], atLeast: seats);
        game.SetTurn(game.Alice);
        var creature = (Permanent)game.Place(game.Bob, "Ancient Brontodon");
        using (game.Game.EnterScope()) creature.Counters.Add(CounterType.PlusOnePlusOne);
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(creature, 2, 1));
        var shrink = game.Place(game.Alice, "Diminish", ZoneType.Hand);
        var grow = game.Place(game.Alice, "Square Up", ZoneType.Hand);
        game.AddMana(game.Alice, "1UU");
        Assert.True(await game.CastAsync(game.Alice, growLast ? grow : shrink, creature));
        Assert.True(await game.CastAsync(game.Alice, growLast ? shrink : grow, creature));
        await game.ResolveAsync();

        Assert.Equal(growLast ? (7, 6) : (4, 3),
            (creature.GetEffectivePower(), creature.GetEffectiveToughness()));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ZeroToughnessKillsAnIndestructibleCreature(int seats)
    {
        using var game = Table.New(deck: [], atLeast: seats);
        game.SetTurn(game.Alice);
        var creature = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Services.Effects.Register(AbilityEffects.Grant(creature, "Indestructible"));
        var spell = game.Place(game.Alice, "Multiply by Zero", ZoneType.Hand);
        Assert.True(CombatAbilities.HasKeyword(creature, "Indestructible"));
        game.AddMana(game.Alice, "1B");
        Assert.True(await game.CastAsync(game.Alice, spell, creature));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, creature.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MarkedDamageBecomesLethalAfterDiminish(int seats)
    {
        using var game = Table.New(deck: [], atLeast: seats);
        game.SetTurn(game.Alice);
        var creature = (Permanent)game.Place(game.Bob, "Ancient Brontodon");
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        var shrink = game.Place(game.Alice, "Diminish", ZoneType.Hand);
        game.AddMana(game.Alice, "RU");
        Assert.True(await game.CastAsync(game.Alice, bolt, creature));
        await game.ResolveAsync();
        Assert.Equal(3, creature.MarkedDamage);
        Assert.True(creature.IsPresentOnBattlefield);

        Assert.True(await game.CastAsync(game.Alice, shrink, creature));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, creature.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACantripDoesNotDrawWhenItsOnlyTargetLeaves(int seats)
    {
        using var game = Table.New(deck: ["Island"], atLeast: seats);
        game.SetTurn(game.Alice);
        var creature = (Permanent)game.Place(game.Bob, "Ancient Brontodon");
        var spell = game.Place(game.Alice, "Zhalfirin Shapecraft", ZoneType.Hand);
        var draws = game.Record<CardDrawnEvent>();
        game.AddMana(game.Alice, "1U");
        Assert.True(await game.CastAsync(game.Alice, spell, creature));
        game.Leave(creature, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Empty(draws);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ItsActivationAndItsCastTriggerSetTheSourceUnderLaterModifiers(int seats)
    {
        using var game = Table.New(deck: ["Island", "Island"], atLeast: seats);
        game.SetTurn(game.Alice);
        var initiate = (Permanent)game.Place(game.Alice, "Brokers Initiate");
        var stature = (Permanent)game.Place(game.Alice, "Stature, Young Avenger");
        game.AddMana(game.Alice, "4UU");
        Assert.True(await game.ActivateAsync(game.Alice, initiate.Abilities.OfType<ActivatedAbility>().Single()));
        await game.ResolveAsync();
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(initiate, 2, 1));
        Assert.Equal((7, 6), (initiate.GetEffectivePower(), initiate.GetEffectiveToughness()));

        var spell = game.Place(game.Alice, "Diminish", ZoneType.Hand);
        var enemy = (Permanent)game.Place(game.Bob, "Ancient Brontodon");
        Assert.True(await game.CastAsync(game.Alice, spell, enemy));
        await game.ResolveAsync();
        Assert.Equal((4, 4), (stature.GetEffectivePower(), stature.GetEffectiveToughness()));
        Assert.True(CombatAbilities.HasKeyword(stature, "Reach"));

        await game.RunTurnAsync(game.Alice, 1);
        Assert.Equal((0, 4), (initiate.GetEffectivePower(), initiate.GetEffectiveToughness()));
        Assert.Equal((2, 2), (stature.GetEffectivePower(), stature.GetEffectiveToughness()));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task FrogRetainsArtifactAndLegendaryAndCanGainAbilitiesAfterBlanking(int seats, bool group)
    {
        using var game = Table.New(deck: ["Island", "Island", "Island"], atLeast: seats);
        game.SetTurn(game.Alice);
        var definition = CardDefinition.Creature("Legendary Construct", "", 7, 7)
            .WithType(CardType.Artifact).WithSupertype(CardSupertype.Legendary).WithSubtype(CardSubtype.Construct)
            .WithAbility(new AbilityDef.Keyword("Trample")).Build();
        var creature = game.Place(game.Bob, (Permanent)DefinitionBuild.Build(definition, game.Bob));
        var spell = game.Place(game.Alice, group ? "Polymorphist's Jest" : "Turn to Frog", ZoneType.Hand);
        AssertMembership(creature, CardSubtype.Construct, CardSubtype.Frog);
        Assert.True(CombatAbilities.HasKeyword(creature, "Trample"));
        game.AddMana(game.Alice, group ? "1UU" : "1U");
        Assert.True(group ? await game.CastAsync(game.Alice, spell, game.Bob)
            : await game.CastAsync(game.Alice, spell, creature));
        await game.ResolveAsync();

        AssertMembership(creature, CardSubtype.Frog, CardSubtype.Construct);
        Assert.Equal((1, 1), (creature.GetEffectivePower(), creature.GetEffectiveToughness()));
        Assert.Equal([CardType.Artifact, CardType.Creature], CurrentCharacteristics.Types(creature).Order());
        Assert.True(CurrentCharacteristics.HasSupertype(creature, CardSupertype.Legendary));
        Assert.Equal([CardSubtype.Frog], CurrentCharacteristics.Subtypes(creature));
        Assert.Equal([ManaColor.Blue], CurrentCharacteristics.Colors(creature));
        Assert.False(CombatAbilities.HasKeyword(creature, "Trample"));

        game.Services.Effects.Register(AbilityEffects.Grant(creature, "Flying"));
        Assert.True(CombatAbilities.HasKeyword(creature, "Flying"));
        await game.RunTurnAsync(game.Alice, 1);
        AssertMembership(creature, CardSubtype.Construct, CardSubtype.Frog);
        Assert.Equal((7, 7), (creature.GetEffectivePower(), creature.GetEffectiveToughness()));
        Assert.True(CombatAbilities.HasKeyword(creature, "Trample"));

        static void AssertMembership(Permanent subject, CardSubtype present, CardSubtype absent)
        {
            foreach (var type in Enum.GetValues<CardType>())
                Assert.Equal(CurrentCharacteristics.Types(subject).Contains(type), CurrentCharacteristics.HasType(subject, type));
            Assert.True(CurrentCharacteristics.HasSubtype(subject, present));
            Assert.False(CurrentCharacteristics.HasSubtype(subject, absent));
            Assert.Equal([present], CurrentCharacteristics.Subtypes(subject));
        }
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(4, 3)]
    public async Task BiomassMutationUsesTheAnnouncedXForTheWholeGroup(int seats, int x)
    {
        using var game = Table.New(deck: [], atLeast: seats);
        game.SetTurn(game.Alice);
        var countered = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var unmodified = (Permanent)game.Place(game.Alice, "Ancient Brontodon");
        var opponent = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        using (game.Game.EnterScope()) countered.Counters.Add(CounterType.PlusOnePlusOne);
        var spell = game.Place(game.Alice, "Biomass Mutation", ZoneType.Hand);
        game.AddMana(game.Alice, new string('C', x) + "GG");
        game.Script(game.Alice).QueueX(x);
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();
        Assert.Equal((x + 1, x + 1), (countered.GetEffectivePower(), countered.GetEffectiveToughness()));
        Assert.Equal((2, 2), (opponent.GetEffectivePower(), opponent.GetEffectiveToughness()));
        if (x == 0) Assert.Equal(ZoneType.Graveyard, unmodified.Zone);
        else Assert.Equal((x, x), (unmodified.GetEffectivePower(), unmodified.GetEffectiveToughness()));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FlatlineKeepsTheGroupItFoundAtResolution(int seats)
    {
        using var game = Table.New(deck: [], atLeast: seats);
        game.SetTurn(game.Alice);
        var ally = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var enemies = game.Players.Skip(1).Select(player => (Permanent)game.Place(player, "Hill Giant")).ToArray();
        var spell = game.Place(game.Alice, "Flatline", ZoneType.Hand);
        game.AddMana(game.Alice, "2U");
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        var late = (Permanent)game.Place(game.Bob, "Hill Giant");
        enemies[0].ChangeController(game.Alice);
        Assert.All(enemies, enemy => Assert.Equal((0, 1), (enemy.GetEffectivePower(), enemy.GetEffectiveToughness())));
        Assert.Equal((2, 2), (ally.GetEffectivePower(), ally.GetEffectiveToughness()));
        Assert.Equal((3, 3), (late.GetEffectivePower(), late.GetEffectiveToughness()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task FlatlineRegistersOneSizeChangePerAffectedCreature(int creatures)
    {
        using var game = Table.New(deck: [], atLeast: 4);
        game.SetTurn(game.Alice);
        var ally = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var enemies = Enumerable.Range(0, creatures)
            .Select(i => (Permanent)game.Place(game.Players[1 + i % 3], "Hill Giant")).ToArray();
        var spell = game.Place(game.Alice, "Flatline", ZoneType.Hand);
        var changes = game.Record<ContinuousEffectAddedEvent>();
        game.AddMana(game.Alice, "2U");

        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(creatures, changes.Count);
        Assert.Equal((2, 2), (ally.GetEffectivePower(), ally.GetEffectiveToughness()));
        Assert.All(enemies, enemy => Assert.Equal((0, 1), (enemy.GetEffectivePower(), enemy.GetEffectiveToughness())));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Mass Diminish", 1), Validates("Mass Diminish", 2)]
    public async Task MassDiminishTargetsAPlayerAndEndsOnTheCastersNextTurn(int seats)
    {
        using var game = Table.New(deck: ["Island", "Island", "Island"], atLeast: seats);
        game.SetTurn(game.Alice);
        game.Services.Effects.CurrentTurnNumber = 1;
        var creature = (Permanent)game.Place(game.Bob, "Ancient Brontodon");
        var spell = game.Place(game.Alice, "Mass Diminish", ZoneType.Hand);
        game.AddMana(game.Alice, "1U");
        Assert.True(await game.CastAsync(game.Alice, spell, game.Bob));
        await game.ResolveAsync();
        Assert.Equal((1, 1), (creature.GetEffectivePower(), creature.GetEffectiveToughness()));
        await game.RunTurnAsync(game.Alice, 1);
        await game.RunTurnAsync(game.Bob, 2);
        Assert.Equal((1, 1), (creature.GetEffectivePower(), creature.GetEffectiveToughness()));
        await game.RunTurnAsync(game.Alice, 3);
        Assert.Equal((9, 9), (creature.GetEffectivePower(), creature.GetEffectiveToughness()));

        game.SetTurn(game.Alice, turn: 3);
        game.AddMana(game.Alice, "3U");
        game.Script(game.Alice).QueueTargets([game.Bob]);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [],
            AlternativeCost: new FlashbackAlternativeCost(ManaCost.Parse("{3}{U}")))));
        await game.ResolveAsync();
        Assert.Equal((1, 1), (creature.GetEffectivePower(), creature.GetEffectiveToughness()));
        Assert.Equal(ZoneType.Exile, spell.Zone);
    }

    [Fact]
    public async Task MassDiminishOutlastsTheCasterUntilTheirTurnWouldBegin()
    {
        using var game = Table.New(deck: ["Island", "Island", "Island"], atLeast: 3);
        game.SetTurn(game.Alice);
        var creature = (Permanent)game.Place(game.Bob, "Ancient Brontodon");
        var spell = game.Place(game.Alice, "Mass Diminish", ZoneType.Hand);
        game.AddMana(game.Alice, "1U");
        Assert.True(await game.CastAsync(game.Alice, spell, game.Bob));
        await game.ResolveAsync();

        game.Game.Leave(game.Alice, LeaveReason.Conceded);
        Assert.Equal((1, 1), (creature.GetEffectivePower(), creature.GetEffectiveToughness()));
        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 4);
        Assert.Equal((9, 9), (creature.GetEffectivePower(), creature.GetEffectiveToughness()));
    }

    [Theory]
    [InlineData(2, "Serendib Sorcerer")]
    [InlineData(2, "Sorceress Queen")]
    [InlineData(4, "Serendib Sorcerer")]
    [InlineData(4, "Sorceress Queen")]
    public async Task ExcludesTheSourceAndStillResolvesAfterItLeaves(int seats, string name)
    {
        using var game = Table.New(deck: [], atLeast: seats);
        game.SetTurn(game.Alice);
        var mage = (Permanent)game.Place(game.Alice, name);
        mage.ClearSummoningSickness();
        var target = (Permanent)game.Place(game.Bob, "Ancient Brontodon");
        Assert.True(await game.ActivateAsync(game.Alice, mage.Abilities.OfType<ActivatedAbility>().Single(), target));
        var prompt = Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Same(target, Assert.Single(prompt.LegalCandidates));
        Assert.True(mage.IsTapped);
        game.Leave(mage, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Equal((0, 2), (target.GetEffectivePower(), target.GetEffectiveToughness()));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheArtifactBecomesACreatureThroughCleanupAndKeepsItsManaAbility(int seats)
    {
        using var game = Table.New(deck: ["Island", "Island"], atLeast: seats);
        game.SetTurn(game.Alice);
        var ring = (Permanent)game.Place(game.Alice, "Sol Ring");
        var spell = game.Place(game.Alice, "Mind Transfer Protocol", ZoneType.Hand);
        var mana = Assert.Single(EffectiveManaAbilities.For(ring, game.Services.Effects)).ManaGenerated;
        game.AddMana(game.Alice, "2U");
        Assert.True(await game.CastAsync(game.Alice, spell, ring));
        await game.ResolveAsync();

        Assert.Equal((4, 5), (ring.GetEffectivePower(), ring.GetEffectiveToughness()));
        Assert.True(CurrentCharacteristics.HasType(ring, CardType.Artifact));
        Assert.True(CurrentCharacteristics.HasType(ring, CardType.Creature));
        Assert.Equal(mana, Assert.Single(EffectiveManaAbilities.For(ring, game.Services.Effects)).ManaGenerated);

        await game.RunTurnAsync(game.Alice, 1);
        Assert.True(CurrentCharacteristics.HasType(ring, CardType.Artifact));
        Assert.False(CurrentCharacteristics.HasType(ring, CardType.Creature));
        Assert.Equal(mana, Assert.Single(EffectiveManaAbilities.For(ring, game.Services.Effects)).ManaGenerated);
    }
}
