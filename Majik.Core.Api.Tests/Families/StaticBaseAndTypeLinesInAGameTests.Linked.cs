using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StaticBaseAndTypeLinesInAGameTests
{
    private static async Task PlayLinked(string? name, FoundLine line)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        game.SetTurn(game.Alice);
        using var scope = game.Game.EnterScope();
        var own = Sample(game.Alice);
        var enemy = Sample(game.Bob);
        var other = Sample(game.Alice);
        var ability = (AbilityDef.Static)Family.Define(line.Reading)!.Value.Single();
        var fixedPair = ability.Effect.Parts.OfType<LayerPart.PtSet>().Single().Formula;
        var size = (fixedPair.Power!.Fixed!.Value, fixedPair.Toughness!.Fixed!.Value);
        line.Text.Should().Contain($"base power and toughness {size.Item1}/{size.Item2}");

        var usesPlus = line.Text.Contains("+1/+1 counters", StringComparison.Ordinal);
        var usesAura = line.Text.Contains("enchanted by Auras you control", StringComparison.Ordinal);
        var removes = line.Text.Contains("lose all abilities", StringComparison.Ordinal);
        var flies = line.Text.Contains("have flying", StringComparison.Ordinal);
        var angel = line.Text.Contains("Angels in addition", StringComparison.Ordinal);
        Permanent? hostileAura = null;
        Permanent? friendlyAura = null;
        if (usesPlus)
        {
            CountersService.Add(own, CounterType.PlusOnePlusOne);
            CountersService.Add(enemy, CounterType.PlusOnePlusOne);
        }
        if (usesAura)
        {
            friendlyAura = Aura(game.Alice, own);
            hostileAura = Aura(game.Bob, other);
            Aura(game.Alice, enemy);
        }

        var source = name is null
            ? (Permanent)game.Place(game.Alice,
                DefinitionBuild.Build(CardDefinition.Creature("Fixture source", "{1}", 3, 7).WithAbility(ability), game.Alice))
            : await CastLinked(game, name);
        Check(own, true, usesPlus);
        Check(enemy, !usesPlus && !usesAura, usesPlus);
        Check(other, !usesPlus && !usesAura);

        if (usesAura)
        {
            friendlyAura!.AttachTo(source);
            Check(own, false);
            Check(other, false);
            source.GetEffectivePower().Should().Be(name is null ? 3 : 4);
            hostileAura!.ChangeController(game.Alice);
            Check(other, true);
        }
        if (usesPlus)
        {
            own.ChangeController(game.Bob);
            Check(own, false, true);
            own.ChangeController(game.Alice);
            Check(own, true, true);
            var late = Sample(game.Alice);
            Check(late, false);
            CountersService.Add(late, CounterType.PlusOnePlusOne);
            Check(late, true, true);
            CountersService.Remove(own, CounterType.PlusOnePlusOne);
            Check(own, false);
            Check(late, true, true);
        }
        game.Leave(source, ZoneType.Exile);
        Check(own, false);
        Check(enemy, false, usesPlus);
        Check(other, false);
        return;

        Permanent Sample(Player player) => (Permanent)game.Place(player,
            DefinitionBuild.Build(CardDefinition.Creature("Fixture Scout", "{1}", 1, 6)
                .WithSubtype(CardSubtype.Scout).WithAbility(new AbilityDef.Keyword("Vigilance")), player));

        Permanent Aura(Player controller, Permanent host)
        {
            var aura = (Permanent)game.Place(controller, DefinitionBuild.Build(CardDefinition.Enchantment("Fixture Aura", "{1}")
                .WithSubtype(CardSubtype.Aura).WithAbility(new EnchantCreatureFamily.EnchantCreatureDef()).Build(), controller));
            aura.AttachTo(host);
            return aura;
        }

        void Check(Permanent piece, bool included, bool plusCounter = false)
        {
            var counter = plusCounter ? 1 : 0;
            var expected = included ? (size.Item1 + counter, size.Item2 + counter) : (1 + counter, 6 + counter);
            CheckSize(game, piece, expected);
            piece.HasEffectiveKeyword("Vigilance").Should().Be(!(included && removes));
            piece.HasEffectiveKeyword("Flying").Should().Be(included && flies);
            CurrentCharacteristics.HasSubtype(piece, CardSubtype.Angel).Should().Be(included && angel);
            CurrentCharacteristics.HasSubtype(piece, CardSubtype.Scout).Should().BeTrue();
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SigardaKeepsItsLayerFourRecipientsAndLosingTheLastCounterCanBeLethal(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        game.SetTurn(game.Alice);
        using var scope = game.Game.EnterScope();
        var elf = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        CountersService.Add(elf, CounterType.PlusOnePlusOne);
        var summoning = await CastLinked(game, "Sigarda's Summons");
        game.Services.Effects.Register(AbilityEffects.LoseAll(summoning));
        summoning.Abilities.Should().BeEmpty();
        CheckSize(game, elf, (5, 5));
        elf.HasEffectiveKeyword("Flying").Should().BeTrue();
        CurrentCharacteristics.HasSubtype(elf, CardSubtype.Angel).Should().BeTrue();
        CurrentCharacteristics.HasSubtype(elf, CardSubtype.Elf).Should().BeTrue();

        elf.MarkDamage(1);
        CountersService.Remove(elf, CounterType.PlusOnePlusOne);
        CheckSize(game, elf, (1, 1));
        elf.HasEffectiveKeyword("Flying").Should().BeFalse();
        game.CheckStateBasedActions();
        elf.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Archon of the Wild Rose", 1)]
    public async Task ArchonAffectsAnAnimatedLandOnlyWhileTheArchonHasTheAbility(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        game.SetTurn(game.Alice);
        using var scope = game.Game.EnterScope();
        var land = (Permanent)game.Place(game.Alice, "Forest");
        TypeEffects.RegisterLandAnimation(game.Services.Effects, land, CardSubtype.Elemental, 2, 2, false, true);
        var aura = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(CardDefinition.Enchantment("Fixture Aura", "{1}")
            .WithSubtype(CardSubtype.Aura).WithAbility(new EnchantCreatureFamily.EnchantCreatureDef()).Build(), game.Alice));
        aura.AttachTo(land);
        var archon = await CastLinked(game, "Archon of the Wild Rose");
        archon.HasEffectiveKeyword("Flying").Should().BeTrue();
        CheckSize(game, land, (4, 4));
        land.HasEffectiveKeyword("Flying").Should().BeTrue();
        var strips = AbilityEffects.LoseAll(archon);
        game.Services.Effects.Register(strips);
        CheckSize(game, land, (2, 2));
        land.HasEffectiveKeyword("Flying").Should().BeFalse();
        game.Services.Effects.Unregister(strips);
        CheckSize(game, land, (4, 4));
        land.HasEffectiveKeyword("Flying").Should().BeTrue();
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task HumilityFinishesItsEffectAfterStrippingItself(int seats, bool humilityLast)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        game.SetTurn(game.Alice);
        using var scope = game.Game.EnterScope();
        var land = (Permanent)game.Place(game.Bob, "Forest");
        TypeEffects.RegisterLandAnimation(game.Services.Effects, land, CardSubtype.Elemental, 4, 4, false, true);
        land.Abilities.OfType<ManaAbility>().Should().NotBeEmpty();
        var fixture = CardDefinition.Enchantment("Fixture animation", "{2}{W}{W}").WithAbility(
            new AbilityDef.Static(ContinuousEffectDef.Of(
                Selector.Permanents(ObjectFilter.Is(CardType.Enchantment) & !ObjectFilter.Is(CardSubtype.Aura) & ObjectFilter.Other),
                new LayerPart.Type(TypeChange.Add(types: [CardType.Creature])), new LayerPart.PtSet(PtFormula.Of(4, 4)))));

        var first = humilityLast ? Animation() : null;
        var humility = await CastLinked(game, "Humility");
        first ??= Animation();
        CheckSize(game, humility, humilityLast ? (1, 1) : (4, 4));
        CheckSize(game, land, (1, 1));
        humility.Abilities.Should().BeEmpty();
        land.Abilities.OfType<ManaAbility>().Should().BeEmpty();
        CurrentCharacteristics.HasType(first, CardType.Creature).Should().BeFalse();

        if (humilityLast)
        {
            var second = Animation();
            CheckSize(game, first, (4, 4));
            CheckSize(game, humility, (4, 4));
            CheckSize(game, second, (1, 1));
            first.Abilities.Should().BeEmpty();
            second.Abilities.Should().BeEmpty();
        }
        game.Leave(humility, ZoneType.Exile);
        CheckSize(game, land, (4, 4));
        land.Abilities.OfType<ManaAbility>().Should().NotBeEmpty();
        return;

        Permanent Animation() => (Permanent)game.Place(game.Alice, DefinitionBuild.Build(fixture, game.Alice));
    }

    private static async Task<Permanent> CastLinked(TestGame game, string name)
    {
        var row = Majik.Core.CardData.EmbeddedCardRepository.Shared.GetByName(name)!;
        var source = (Permanent)await ScenarioKit.Cast(game, game.Alice, name, SpellLines.Mana(row.ManaCost!));
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Battlefield);
        return source;
    }

    private static void CheckSize(TestGame game, Permanent piece, (int, int) expected)
    {
        (piece.GetEffectivePower(), piece.GetEffectiveToughness()).Should().Be(expected, piece.Name);
        var pure = LegacyBoard.Capture(game.Game).Compute()[piece.Ref];
        var payment = LegacyBoard.DuringManaPayment(game.Game, ManaPaymentState.Start(game.Alice), Sublayer.PtSwitch)
            .View[piece.Ref];
        (pure.Power, pure.Toughness).Should().Be(((int?, int?))expected, piece.Name);
        (payment.Power, payment.Toughness).Should().Be(((int?, int?))expected, piece.Name);
    }
}
