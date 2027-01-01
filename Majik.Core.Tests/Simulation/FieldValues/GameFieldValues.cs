using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Adventures;
using Majik.Core.CardData.Classes;
using Majik.Core.CardData.MDFCs;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Dungeons;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Tests.Simulation;

// Keep reference-bearing witnesses in the game being copied. In particular, every
// player link points to the third seat so copying it as either opponent fails.
internal sealed class PlayerValue : FieldValue<Player>
{
    protected override Player Make(FieldPosition p) => p.Other;
}

internal sealed class CardValue : FieldValue<Card>
{
    protected override Card Make(FieldPosition p) => p.Link;
}

internal sealed class ICardValue : FieldValue<ICard>
{
    protected override ICard Make(FieldPosition p) => p.Link;
}

internal sealed class PermanentValue : FieldValue<Permanent>
{
    protected override Permanent Make(FieldPosition p) => p.Link;
}

internal sealed class TargetValue : FieldValue<object>
{
    protected override object Make(FieldPosition p) => p.Link;
}

internal sealed class AbilityUseKeyValue : FieldValue<AbilityUseKey>
{
    protected override AbilityUseKey Make(FieldPosition p) => new("copy guard", p.Card.Ref, p.Link.Ref, Guid.NewGuid());
}

internal sealed class ObjectRefValue : FieldValue<ObjectRef>
{
    protected override ObjectRef Make(FieldPosition p) => p.Link.Ref;
}

internal sealed class TrackedObjectValue : FieldValue<TrackedObject>
{
    protected override TrackedObject Make(FieldPosition p) => TrackedObject.Of(p.Link)!;
}

internal sealed class TimestampValue : FieldValue<Timestamp>
{
    protected override Timestamp Make(FieldPosition p) => p.Game.Game.Timestamps.ForAnEffect();
}

internal sealed class ManaCostValue : FieldValue<ManaCost>
{
    protected override ManaCost Make(FieldPosition p) => ManaCost.Parse("{3}{U}");
}

internal sealed class LifeTotalValue : FieldValue<LifeTotal>
{
    protected override LifeTotal Make(FieldPosition p) => LifeTotal.Create(17);
}

internal sealed class ManaPoolValue : FieldValue<ManaPool>
{
    protected override ManaPool Make(FieldPosition p)
    {
        p.Game.AddMana(p.Other, "UG");
        return p.Other.ManaPool;
    }
}

internal sealed class TokenValue : FieldValue<TokenFactory.TokenSpec>
{
    protected override TokenFactory.TokenSpec Make(FieldPosition p) => new(3, 5, Named: "Copy guard token");
}

internal sealed class PrintedBuildValue : FieldValue<IPrintedCardBuild>
{
    protected override IPrintedCardBuild Make(FieldPosition p) => (IPrintedCardBuild)new CardDefinitionValue().Create(p);
}

internal sealed class CardDefinitionValue : FieldValue<CardDefinition>
{
    protected override CardDefinition Make(FieldPosition p) => new("Copy guard print", Layout.Normal,
        Seq.Of(new FaceDef(new("Copy guard print", "{1}{G}", Seq.Of(CardType.Creature), default, default, 3, 3), default)));
}

internal sealed class TimingValue : FieldValue<Func<StepStateType, bool>>
{
    protected override Func<StepStateType, bool> Make(FieldPosition p) => static step => step == StepStateType.Upkeep;
}

internal sealed class SplitValue : FieldValue<SplitCardSpec>
{
    protected override SplitCardSpec Make(FieldPosition p) => new("One // Two", new("One", "{U}", false), new("Two", "{R}", true), true);
}

internal sealed class FlashbackValue : FieldValue<FlashbackDescriptor>
{
    protected override FlashbackDescriptor Make(FieldPosition p) => new(ManaCost.Parse("{4}{U}"), default, "{4}{U}");
}

internal sealed class DiscardCastPricesValue : FieldValue<Card.DiscardCastPrices>
{
    protected override Card.DiscardCastPrices Make(FieldPosition p) =>
        new(ManaCost.Parse("{B}"), new MayhemAlternativeCost(ManaCost.Parse("{1}{R}")));
}

internal sealed class SuspendValue : FieldValue<SuspendAlternativeCost>
{
    protected override SuspendAlternativeCost Make(FieldPosition p) => new(3, ManaCost.Parse("{U}"));
}

internal sealed class PaymentPreferenceValue : FieldValue<PaymentPreference>
{
    protected override PaymentPreference Make(FieldPosition p) =>
        p.Second ? new(PaymentMeasure.Colors) : PaymentPreference.OfAmounts("{R}{R}", "{G}{G}");
}

internal sealed class EscapeValue : FieldValue<EscapeDescriptor>
{
    protected override EscapeDescriptor Make(FieldPosition p) => new(ManaCost.Parse("{U}"), 4);
}

internal sealed class SpliceValue : FieldValue<PrintedSplice>
{
    protected override PrintedSplice Make(FieldPosition p) => new(ManaCost.Parse("{U}"), static _ => []);
}

internal sealed class AlternativeCostValue : FieldValue<PrintedAlternativeCostSpec>
{
    protected override PrintedAlternativeCostSpec Make(FieldPosition p) => new("Pay 3 life", ManaCost.Parse("{0}"), 3, []);
}

internal sealed class AdventureValue : FieldValue<AdventureSpec>
{
    protected override AdventureSpec Make(FieldPosition p) => new("Adventure", ManaCost.Parse("{U}"), CardType.Instant,
        static (_, _) => throw new InvalidOperationException("The copy does not cast the fixture's adventure."));
}

internal sealed class BackFaceValue : FieldValue<MdfcState>
{
    protected override MdfcState Make(FieldPosition p) => new(p.Card.PrintedName, "Copy guard back",
        BackFaceCharacteristics.Creature("Copy guard back", 3, 4));
}

internal sealed class BackFaceCharacteristicsValue : FieldValue<BackFaceCharacteristics>
{
    protected override BackFaceCharacteristics Make(FieldPosition p) => BackFaceCharacteristics.Creature("Other back", 5, 6);
}

internal sealed class CastableFaceValue : FieldValue<MdfcFace>
{
    protected override MdfcFace Make(FieldPosition p) => MdfcFace.Land("Copy guard land",
        static (_, _) => throw new InvalidOperationException("The copy does not play the fixture's back face."));
}

internal sealed class DungeonValue : FieldValue<Dungeon>
{
    protected override Dungeon Make(FieldPosition p)
    {
        var dungeon = new Dungeon(DungeonCatalog.All[0], p.Game.Alice);
        dungeon.MoveTo(1);
        return dungeon;
    }
}

internal sealed class DungeonDefinitionValue : FieldValue<DungeonDefinition>
{
    protected override DungeonDefinition Make(FieldPosition p) => DungeonCatalog.All[p.Second ? 1 : 0];
}

internal sealed class ClassValue : FieldValue<ClassState>
{
    protected override ClassState Make(FieldPosition p) => new(4);
}

internal sealed class DefinedBodyValue : FieldValue<CharacteristicPowerToughness>
{
    protected override CharacteristicPowerToughness Make(FieldPosition p) => CharacteristicPowerToughness.Each(static _ => 4);
}

internal sealed class BodyModifierValue : FieldValue<PowerToughnessModifier>
{
    protected override PowerToughnessModifier Make(FieldPosition p) => PowerToughnessModifier.Each(static _ => -2);
}

internal sealed class KeywordValue : FieldValue<IAbility>
{
    protected override IAbility Make(FieldPosition p) => new KeywordAbility("Reach", p.Card, p.Other);
}

internal sealed class LoyaltyValue : FieldValue<LoyaltyAbility>
{
    protected override LoyaltyAbility Make(FieldPosition p) =>
        new(p.Card, 1, []);
}

internal sealed class ParagraphValue : FieldValue<FaceParagraph>
{
    protected override FaceParagraph Make(FieldPosition p) => new(2, "Printed paragraph");
}

internal sealed class SectionValue : FieldValue<SectionGate>
{
    protected override SectionGate Make(FieldPosition p) => SectionGate.AtLevel(2);
}

internal sealed class SelfGrantValue : FieldValue<ConditionalSelfGrant>
{
    protected override ConditionalSelfGrant Make(FieldPosition p) =>
        new(new KeywordAbility("Reach", p.Card, p.Other), static _ => false, "Reach", "Reach while a condition holds", "Reach");
}

internal sealed class FaceValue : FieldValue<SpellFace>
{
    protected override SpellFace Make(FieldPosition p) => SpellFace.Spell("Copy guard face", ManaCost.Parse("{U}"), CardType.Instant);
}

internal sealed class RevealValue : FieldValue<HiddenZoneReveals.Grant>
{
    protected override HiddenZoneReveals.Grant Make(FieldPosition p) => new(p.Card.Zone, new[] { p.Other }, null);
}

internal sealed class DepartureValue : FieldValue<DepartureHold>
{
    protected override DepartureHold Make(FieldPosition p) => new(p.Link, p.Other, ZoneType.Battlefield, TrackedObject.Of(p.Link));
}

internal sealed class CounterValue : FieldValue<CounterCollection>
{
    protected override CounterCollection Make(FieldPosition p)
    {
        p.Card.Counters.Add(CounterType.PlusOnePlusOne, 3);
        return p.Card.Counters;
    }
}

internal sealed class ManaPermissionValue : FieldValue<ManaPaymentPermission>
{
    protected override ManaPaymentPermission Make(FieldPosition p) => new(p.Game.Alice, "Copy guard permission", ManaCost.Parse("{C}"), 1);
}

internal sealed class ReductionValue : FieldValue<SpellCostReductionAbility>
{
    protected override SpellCostReductionAbility Make(FieldPosition p) =>
        new(static _ => true, static (_, _) => 2, p.Second ? "Second reduction" : "Copy guard reduction");
}

internal sealed class EmblemValue : FieldValue<Emblem>
{
    protected override Emblem Make(FieldPosition p) => new(p.Game.Alice, p.Second ? "Second emblem" : "Copy guard emblem", []);
}

internal sealed class DealtDeckValue : FieldValue<DealtDeck>
{
    protected override DealtDeck Make(FieldPosition p) => DealtDeck.Of([p.Link]);
}

internal sealed class RingValue : FieldValue<RingState>
{
    protected override RingState Make(FieldPosition p)
    {
        p.Game.Alice.TheRingTemptsYou(p.Card);
        return p.Game.Alice.Ring!;
    }
}

internal sealed class VentureValue : FieldValue<VentureState>
{
    protected override VentureState Make(FieldPosition p)
    {
        p.Game.Alice.Venture.AddCompleted("Lost Mine of Phandelver");
        p.Game.Alice.Venture.VenturesThisTurn = 2;
        return p.Game.Alice.Venture;
    }
}

internal sealed class ObjectStateValue : FieldValue<ObjectState>
{
    protected override ObjectState Make(FieldPosition p) => new()
    {
        AttackedOnTurn = 3, Targeted = new TargetingTurn(3, [p.Other.Id]),
    };
}

internal sealed class TargetingTurnValue : FieldValue<TargetingTurn>
{
    protected override TargetingTurn Make(FieldPosition p) => new(3, [p.Other.Id]);
}

internal sealed class PermanentStateValue : FieldValue<PermanentState>
{
    protected override PermanentState Make(FieldPosition p) => new(p.Card) { IsTapped = true };
}

internal sealed class CastStampsValue : FieldValue<CastStamps>
{
    protected override CastStamps Make(FieldPosition p) => new() { Kicks = new(1), CasterSeatId = p.Other.Id, WasCastDuringOwnMainPhase = true };
}

internal sealed class OffspringPaymentsValue : FieldValue<ImmutableArray<OffspringPayment>>
{
    protected override ImmutableArray<OffspringPayment> Make(FieldPosition p) =>
        [new(p.Card.PrintedName, 0, ManaCost.Parse("{2}")), new(p.Card.PrintedName, 1, ManaCost.Parse("{1}{U}"))];
}

internal sealed class ManaSpentValue : FieldValue<Majik.Core.Mana.ManaSpent>
{
    protected override Majik.Core.Mana.ManaSpent Make(FieldPosition p) => Majik.Core.Mana.ManaSpent.Of(
        Majik.Core.Mana.ManaUnit.Of(ManaCost.Parse("{R}"), default, Majik.Core.Mana.ManaDuration.Step));
}

internal sealed class SpellStampsValue : FieldValue<SpellStamps>
{
    protected override SpellStamps Make(FieldPosition p) => new() { ExileOnResolution = true };
}

internal sealed class ColorSetValue : FieldValue<ImmutableHashSet<ManaColor>>
{
    protected override ImmutableHashSet<ManaColor> Make(FieldPosition p) => [ManaColor.Blue, ManaColor.Red];
}

internal sealed class PermissionValue : FieldValue<CastPermissions>
{
    protected override CastPermissions Make(FieldPosition p) => new()
    {
        RuntimeExileCastCost = ManaCost.Parse("{1}"),
        RuntimeExileCastAllowedCaster = p.Other,
    };
}

internal sealed class ExileStatusValue : FieldValue<ExileStatus>
{
    protected override ExileStatus Make(FieldPosition p) => new() { ExiledFaceDown = true };
}

internal sealed class ChoiceSlotsValue : FieldValue<ChoiceSlots>
{
    protected override ChoiceSlots Make(FieldPosition p) => new() { Player = p.Other };
}

internal sealed class CounterTypeValue : FieldValue<CounterType>
{
    protected override CounterType Make(FieldPosition p) => p.Second ? CounterType.MinusOneMinusOne : CounterType.PlusOnePlusOne;
}
