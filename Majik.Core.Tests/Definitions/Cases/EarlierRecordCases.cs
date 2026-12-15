using Majik.Core.CardData;
using Majik.Core.CardData.Parsing;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using static Majik.Core.Definitions.PrintedTransformCreatureFaces;
using static Majik.Core.Tests.Definitions.Cases.RecordParts;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The examples of the records that came before the registry, one case class each (#6085).</summary>
internal static class EarlierRecordCases
{
    // The three frames below are made through FrameDef: two are private types a test cannot name with typeof.

    internal sealed class AdditionalBlocksCase : RecordCase<FrameDef>
    {
        protected override FrameDef Make() => RuleEffects.AdditionalBlocks(Selector.Source, 1);
    }

    internal sealed class StaticGoadCase : RecordCase<FrameDef>
    {
        protected override FrameDef Make() => RuleEffects.StaticGoad(Selector.AttachedTo);
    }

    internal sealed class StaticVentureLimitCase : RecordCase<FrameDef>
    {
        protected override FrameDef Make() => RuleEffects.StaticVentureLimit();
    }

    internal sealed class CostDefManaCase : RecordCase<CostDef.Mana>
    {
        protected override CostDef.Mana Make() => new CostDef.Mana("{X}{B}");
    }

    internal sealed class CostModifierDefCase : RecordCase<CostModifierDef>
    {
        protected override CostModifierDef Make() => new CostModifierDef(ModifierLifetime.Battlefield, AffectedCaster.Any,
            CostCondition.OutsideCastersTurn, CostOperation.Increase, Generic: 3);
    }

    internal sealed class CostDefTapSelfCase : RecordCase<CostDef.TapSelf>
    {
        protected override CostDef.TapSelf Make() => new CostDef.TapSelf();
    }

    internal sealed class CostDefSacrificeSelfCase : RecordCase<CostDef.SacrificeSelf>
    {
        protected override CostDef.SacrificeSelf Make() => new CostDef.SacrificeSelf();
    }

    internal sealed class CostDefSacrificeCase : RecordCase<CostDef.Sacrifice>
    {
        protected override CostDef.Sacrifice Make() => new CostDef.Sacrifice(Artifact(), 1, "an artifact");
    }

    internal sealed class CostDefDiscardCase : RecordCase<CostDef.Discard>
    {
        protected override CostDef.Discard Make() => new CostDef.Discard(1);
    }

    internal sealed class EffectDefModifyPtCase : RecordCase<EffectDef.ModifyPt>
    {
        protected override EffectDef.ModifyPt Make() => (EffectDef.ModifyPt)(EffectDef.Pump(new Affected.ThisObject(), QuantityDef.Of(2), QuantityDef.AnnouncedX));
    }

    internal sealed class EffectDefGrantKeywordsCase : RecordCase<EffectDef.GrantKeywords>
    {
        protected override EffectDef.GrantKeywords Make() => (EffectDef.GrantKeywords)(EffectDef.Grant(new Affected.ThisObject(), "Flying", "Reach"));
    }

    internal sealed class EffectDefBlockCapacityThisTurnCase : RecordCase<EffectDef.BlockCapacityThisTurn>
    {
        protected override EffectDef.BlockCapacityThisTurn Make() => new EffectDef.BlockCapacityThisTurn(new Affected.ThisObject(), 1);
    }

    internal sealed class EffectDefRegenerateCase : RecordCase<EffectDef.Regenerate>
    {
        protected override EffectDef.Regenerate Make() => new EffectDef.Regenerate(new Affected.ThisObject());
    }

    internal sealed class EffectDefPutCountersCase : RecordCase<EffectDef.PutCounters>
    {
        protected override EffectDef.PutCounters Make() => new EffectDef.PutCounters(new Affected.Target(0), Majik.Core.Counters.CounterType.PlusOnePlusOne, 1);
    }

    internal sealed class EffectDefAnimateSelfCase : RecordCase<EffectDef.AnimateSelf>
    {
        protected override EffectDef.AnimateSelf Make() => new EffectDef.AnimateSelf(4, 4, CardSubtype.Giant, ManaColor.Red, "Trample");
    }

    internal sealed class EffectDefTapCase : RecordCase<EffectDef.Tap>
    {
        protected override EffectDef.Tap Make() => new EffectDef.Tap(new Affected.Target(0));
    }

    internal sealed class EffectDefUntapCase : RecordCase<EffectDef.Untap>
    {
        protected override EffectDef.Untap Make() => new EffectDef.Untap(new Affected.Target(0));
    }

    internal sealed class EffectDefSkipNextUntapStepCase : RecordCase<EffectDef.SkipNextUntapStep>
    {
        protected override EffectDef.SkipNextUntapStep Make() => new EffectDef.SkipNextUntapStep(0, Seq.Of(CardType.Creature, CardType.Land));
    }

    internal sealed class EffectDefSequenceCase : RecordCase<EffectDef.Sequence>
    {
        protected override EffectDef.Sequence Make() => new EffectDef.Sequence(Seq.Of(
            EffectDef.Pump(new Affected.ThisObject(), QuantityDef.Of(1), QuantityDef.Of(1)),
            EffectDef.Grant(new Affected.ThisObject(), "Flying")));
    }

    internal sealed class EffectDefModalCase : RecordCase<EffectDef.Modal>
    {
        protected override EffectDef.Modal Make() => new EffectDef.Modal(1, 1, Seq.Of(Mode("a"), Mode("b", "target Pirate")));
    }

    internal sealed class AffectedThisObjectCase : RecordCase<Affected.ThisObject>
    {
        protected override Affected.ThisObject Make() => new Affected.ThisObject();
    }

    internal sealed class AffectedTriggeringPermanentCase : RecordCase<Affected.TriggeringPermanent>
    {
        protected override Affected.TriggeringPermanent Make() => new Affected.TriggeringPermanent();
    }

    internal sealed class AffectedTargetCase : RecordCase<Affected.Target>
    {
        protected override Affected.Target Make() => new Affected.Target(0);
    }

    internal sealed class AffectedLinkedCase : RecordCase<Affected.Linked>
    {
        protected override Affected.Linked Make() => new Affected.Linked(new LinkDef.Chosen(ChoiceSlot.Creature));
    }

    internal sealed class AffectedEachCase : RecordCase<Affected.Each>
    {
        protected override Affected.Each Make() => new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl));
    }

    internal sealed class AffectedAttachedHostCase : RecordCase<Affected.AttachedHost>
    {
        protected override Affected.AttachedHost Make() => new Affected.AttachedHost(Attachment.Enchanted);
    }

    internal sealed class QuantityDefFixedCase : RecordCase<QuantityDef.Fixed>
    {
        protected override QuantityDef.Fixed Make() => new QuantityDef.Fixed(3);
    }

    internal sealed class QuantityDefXCase : RecordCase<QuantityDef.X>
    {
        protected override QuantityDef.X Make() => new QuantityDef.X();
    }

    internal sealed class QuantityDefSpeedCase : RecordCase<QuantityDef.Speed>
    {
        protected override QuantityDef.Speed Make() => new QuantityDef.Speed();
    }

    internal sealed class QuantityDefNegatedCase : RecordCase<QuantityDef.Negated>
    {
        protected override QuantityDef.Negated Make() => new QuantityDef.Negated(QuantityDef.AnnouncedX);
    }

    internal sealed class LinkDefChosenCase : RecordCase<LinkDef.Chosen>
    {
        protected override LinkDef.Chosen Make() => new LinkDef.Chosen(ChoiceSlot.Creature);
    }

    internal sealed class ActivatedAbilityDefCase : RecordCase<ActivatedAbilityDef>
    {
        protected override ActivatedAbilityDef Make() => new ActivatedAbilityDef(
            Seq.Of<CostDef>(new CostDef.Mana("{R}"), new CostDef.TapSelf()), Seq.Of(TargetSpec.Target("target creature")),
            EffectDef.Pump(new Affected.Target(0), QuantityDef.Of(1), QuantityDef.Of(1)), TimingDef.AnyTime);
    }

    internal sealed class LevelBandActivationCase : RecordCase<LevelBandActivation>
    {
        protected override LevelBandActivation Make() => new LevelBandActivation(new PtEffects.Band(2, 4, 3, 3),
            Seq.Of(new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.TapSelf()), default,
                EffectDef.Grant(new Affected.ThisObject(), "Flying"), TimingDef.AnyTime)));
    }

    internal sealed class PrintedTransformCreatureFacesPrintedMarkerCase : RecordCase<PrintedMarker>
    {
        protected override PrintedMarker Make() => new PrintedMarker(new PrintedKeyword("Trample", null, null));
    }

    internal sealed class PrintedTransformCreatureFacesManaWardCase : RecordCase<ManaWard>
    {
        protected override ManaWard Make() => new ManaWard(new PrintedKeyword("Ward", "{3}", 3), new CostDef.Mana("{3}"));
    }

    internal sealed class PrintedTransformCreatureFacesPrintedActivationCase : RecordCase<PrintedActivation>
    {
        protected override PrintedActivation Make() => new PrintedActivation(new ActivatedAbilityDef(
            Seq.Of<CostDef>(new CostDef.Mana("{1}")), default, new EffectDef.TransformSelf(), TimingDef.AnyTime),
            "{1}: Transform this creature.");
    }

    internal sealed class EquipDefCase : RecordCase<EquipDef>
    {
        protected override EquipDef Make() => new EquipDef("{2}");
    }

    internal sealed class StaticKeywordGrantCase : RecordCase<StaticKeywordGrant>
    {
        protected override StaticKeywordGrant Make() => new StaticKeywordGrant(ObjectFilter.Is(CardType.Creature), "Vigilance");
    }

    internal sealed class GrantedCombatHitCase : RecordCase<GrantedCombatHit>
    {
        protected override GrantedCombatHit Make() => new GrantedCombatHit(ObjectFilter.Is(CardType.Creature), new CombatHitConsequence.Draw(1));
    }

    internal sealed class PrintedTransformCreatureFacesTapManaCase : RecordCase<TapMana>
    {
        protected override TapMana Make() => new TapMana(Seq.Of("{C}{C}"));
    }

    internal sealed class PrintedTransformCreatureFacesBinderActivationCase : RecordCase<BinderActivation>
    {
        protected override BinderActivation Make() => new BinderActivation(
            "{T}: This creature deals 1 damage to any target.", "Face");
    }

    internal sealed class PrintedTransformCreatureFacesTapTransformCase : RecordCase<TapTransform>
    {
        protected override TapTransform Make() => new TapTransform("creature", "{T}, Tap an untapped creature you control: Transform this creature.");
    }

    internal sealed class PrintedTransformCreatureFacesEndStepTransformCase : RecordCase<EndStepTransform>
    {
        protected override EndStepTransform Make() => new EndStepTransform(3,
            "At the beginning of your end step, if you gained 3 or more life this turn, transform this creature.");
    }

    internal sealed class AsEntersChoiceDefCase : RecordCase<AsEntersChoiceDef>
    {
        protected override AsEntersChoiceDef Make() => Choice();
    }

    internal sealed class GraveyardCastPermissionDefCase : RecordCase<GraveyardCastPermissionDef>
    {
        protected override GraveyardCastPermissionDef Make() => new GraveyardCastPermissionDef();
    }

    internal sealed class MaxSpeedDefCase : RecordCase<MaxSpeedDef>
    {
        protected override MaxSpeedDef Make() => new MaxSpeedDef(new GraveyardCastPermissionDef());
    }

    internal sealed class ChapterDefCase : RecordCase<ChapterDef>
    {
        protected override ChapterDef Make() => new ChapterDef(Seq.Of(1, 2), "I, II — Target creature gains flying until end of turn.",
            EffectDef.Grant(new Affected.Target(0), "Flying"), Seq.Of(TargetSpec.Target("target creature")));
    }

    internal sealed class ReadAheadDefCase : RecordCase<ReadAheadDef>
    {
        protected override ReadAheadDef Make() => new ReadAheadDef();
    }

    internal sealed class ClassLevelDefCase : RecordCase<ClassLevelDef>
    {
        protected override ClassLevelDef Make() => new ClassLevelDef(2, new CostDef.Mana("{1}{R}"),
            Seq.Of<FrameDef>(new UnreadSectionLineDef("You have no maximum hand size.")));
    }

    internal sealed class BecomesClassLevelDefCase : RecordCase<BecomesClassLevelDef>
    {
        protected override BecomesClassLevelDef Make() => new BecomesClassLevelDef(2, "When this Class becomes level 2, target creature gains flying until end of turn.",
            EffectDef.Grant(new Affected.Target(0), "Flying"), Seq.Of(TargetSpec.Target("target creature")));
    }

    internal sealed class CaseToSolveDefCase : RecordCase<CaseToSolveDef>
    {
        protected override CaseToSolveDef Make() => new CaseToSolveDef("To solve: You control three or more artifacts.",
            new ConditionDef.YouControlAtLeast(3, ObjectFilter.Is(CardType.Artifact)));
    }

    internal sealed class CaseSolvedDefCase : RecordCase<CaseSolvedDef>
    {
        protected override CaseSolvedDef Make() => new CaseSolvedDef(Seq.Of<FrameDef>(new UnreadSectionLineDef("Solved: You win.")));
    }

    internal sealed class UnreadSectionLineDefCase : RecordCase<UnreadSectionLineDef>
    {
        protected override UnreadSectionLineDef Make() => new UnreadSectionLineDef("You have no maximum hand size.");
    }

    internal sealed class ConditionDefMaxSpeedCase : RecordCase<ConditionDef.MaxSpeed>
    {
        protected override ConditionDef.MaxSpeed Make() => new ConditionDef.MaxSpeed();
    }

    internal sealed class ConditionDefYouControlAtLeastCase : RecordCase<ConditionDef.YouControlAtLeast>
    {
        protected override ConditionDef.YouControlAtLeast Make() => new ConditionDef.YouControlAtLeast(3, ObjectFilter.Is(CardType.Artifact));
    }

    internal sealed class UnlockBounceDefCase : RecordCase<UnlockBounceDef>
    {
        protected override UnlockBounceDef Make() => new UnlockBounceDef(0);
    }

    internal sealed class CombatHitDrawDefCase : RecordCase<CombatHitDrawDef>
    {
        protected override CombatHitDrawDef Make() => new CombatHitDrawDef(1);
    }

    internal sealed class TriggeredAbilityDefCase : RecordCase<TriggeredAbilityDef>
    {
        protected override TriggeredAbilityDef Make() => new TriggeredAbilityDef(new TriggerDef.YourStep(Majik.Core.StateMachine.StepStateType.Upkeep), new EffectDef.TransformSelf());
    }

    internal sealed class TriggerDefEntersSelfCase : RecordCase<TriggerDef.EntersSelf>
    {
        protected override TriggerDef.EntersSelf Make() => new TriggerDef.EntersSelf();
    }

    internal sealed class TriggerDefDiesSelfCase : RecordCase<TriggerDef.DiesSelf>
    {
        protected override TriggerDef.DiesSelf Make() => new TriggerDef.DiesSelf();
    }

    internal sealed class TriggerDefLandEntersUnderYourControlCase : RecordCase<TriggerDef.LandEntersUnderYourControl>
    {
        protected override TriggerDef.LandEntersUnderYourControl Make() => new TriggerDef.LandEntersUnderYourControl();
    }

    internal sealed class TriggerDefAttacksSelfCase : RecordCase<TriggerDef.AttacksSelf>
    {
        protected override TriggerDef.AttacksSelf Make() => new TriggerDef.AttacksSelf();
    }

    internal sealed class TriggerDefCombatDamageToAnOpponentCase : RecordCase<TriggerDef.CombatDamageToAnOpponent>
    {
        protected override TriggerDef.CombatDamageToAnOpponent Make() => new TriggerDef.CombatDamageToAnOpponent();
    }

    internal sealed class TriggerDefYourCreaturesHitAPlayerCase : RecordCase<TriggerDef.YourCreaturesHitAPlayer>
    {
        protected override TriggerDef.YourCreaturesHitAPlayer Make() => new TriggerDef.YourCreaturesHitAPlayer(ObjectFilter.PowerAtLeast(7));
    }

    internal sealed class TriggerDefYourStepCase : RecordCase<TriggerDef.YourStep>
    {
        protected override TriggerDef.YourStep Make() => new TriggerDef.YourStep(Majik.Core.StateMachine.StepStateType.Upkeep);
    }

    internal sealed class StaticNoncombatDamagePreventionDefCase : RecordCase<StaticNoncombatDamagePreventionDef>
    {
        protected override StaticNoncombatDamagePreventionDef Make() => new StaticNoncombatDamagePreventionDef(ObjectFilter.Is(CardSubtype.Spirit));
    }

    internal sealed class QuantityDefOpponentsCase : RecordCase<QuantityDef.Opponents>
    {
        protected override QuantityDef.Opponents Make() => new QuantityDef.Opponents();
    }

    internal sealed class QuantityDefPlayersAttackedThisCombatCase : RecordCase<QuantityDef.PlayersAttackedThisCombat>
    {
        protected override QuantityDef.PlayersAttackedThisCombat Make() => new QuantityDef.PlayersAttackedThisCombat();
    }

    internal sealed class QuantityDefPlayersDealtCombatDamageThisTurnCase : RecordCase<QuantityDef.PlayersDealtCombatDamageThisTurn>
    {
        protected override QuantityDef.PlayersDealtCombatDamageThisTurn Make() => new QuantityDef.PlayersDealtCombatDamageThisTurn();
    }

    internal sealed class EffectDefBecomeArtifactCreaturesCase : RecordCase<EffectDef.BecomeArtifactCreatures>
    {
        protected override EffectDef.BecomeArtifactCreatures Make() => new EffectDef.BecomeArtifactCreatures(new Affected.Target(0), 3, 3);
    }

    internal sealed class EffectDefSacrificeAtNextEndStepCase : RecordCase<EffectDef.SacrificeAtNextEndStep>
    {
        protected override EffectDef.SacrificeAtNextEndStep Make() => new EffectDef.SacrificeAtNextEndStep(new Affected.Target(0));
    }

    internal sealed class EffectDefAtNextMainPhaseCase : RecordCase<EffectDef.AtNextMainPhase>
    {
        protected override EffectDef.AtNextMainPhase Make() => new EffectDef.AtNextMainPhase(new EffectDef.Draw(QuantityDef.Of(1)));
    }

    internal sealed class EffectDefDrawCase : RecordCase<EffectDef.Draw>
    {
        protected override EffectDef.Draw Make() => new EffectDef.Draw(QuantityDef.Of(2));
    }

    internal sealed class EffectDefDiscardCase : RecordCase<EffectDef.Discard>
    {
        internal override IEnumerable<object> Different() => [new EffectDef.Discard(2)]; // the count is part of the instruction

        protected override EffectDef.Discard Make() => new EffectDef.Discard(1);
    }

    internal sealed class EffectDefDealDamageCase : RecordCase<EffectDef.DealDamage>
    {
        protected override EffectDef.DealDamage Make() => new EffectDef.DealDamage(new Affected.Target(0), QuantityDef.Of(4));
    }

    internal sealed class EffectDefGainLifeCase : RecordCase<EffectDef.GainLife>
    {
        protected override EffectDef.GainLife Make() => new EffectDef.GainLife(QuantityDef.Of(2));
    }

    internal sealed class EffectDefCreateCreatureTokensCase : RecordCase<EffectDef.CreateCreatureTokens>
    {
        protected override EffectDef.CreateCreatureTokens Make() => new EffectDef.CreateCreatureTokens(QuantityDef.Of(1), 2, 1, ManaColor.Red,
            Seq.Of(CardSubtype.Warrior), Seq.Of("Haste"));
    }

    internal sealed class EffectDefReturnToBattlefieldCase : RecordCase<EffectDef.ReturnToBattlefield>
    {
        protected override EffectDef.ReturnToBattlefield Make() => new EffectDef.ReturnToBattlefield(new Affected.Target(0));
    }

    internal sealed class EffectDefDealThatMuchToEachOtherOpponentCase : RecordCase<EffectDef.DealThatMuchToEachOtherOpponent>
    {
        protected override EffectDef.DealThatMuchToEachOtherOpponent Make() => new EffectDef.DealThatMuchToEachOtherOpponent();
    }

    internal sealed class EffectDefAdditionalCombatIfFirstCase : RecordCase<EffectDef.AdditionalCombatIfFirst>
    {
        protected override EffectDef.AdditionalCombatIfFirst Make() => new EffectDef.AdditionalCombatIfFirst();
    }

    internal sealed class EffectDefPayLifeForManaUntilEndOfTurnCase : RecordCase<EffectDef.PayLifeForManaUntilEndOfTurn>
    {
        protected override EffectDef.PayLifeForManaUntilEndOfTurn Make() => new EffectDef.PayLifeForManaUntilEndOfTurn(1, "{C}");
    }

    internal sealed class EffectDefExileTopForPlayCase : RecordCase<EffectDef.ExileTopForPlay>
    {
        protected override EffectDef.ExileTopForPlay Make() => new EffectDef.ExileTopForPlay(2);
    }

    internal sealed class EffectDefTransformSelfCase : RecordCase<EffectDef.TransformSelf>
    {
        protected override EffectDef.TransformSelf Make() => new EffectDef.TransformSelf();
    }

    internal sealed class EffectDefFlipSelfCase : RecordCase<EffectDef.FlipSelf>
    {
        protected override EffectDef.FlipSelf Make() => new EffectDef.FlipSelf();
    }

    internal sealed class EffectDefTokenAndFlipCase : RecordCase<EffectDef.TokenAndFlip>
    {
        protected override EffectDef.TokenAndFlip Make() => new EffectDef.TokenAndFlip(1, 1, ManaColor.Green, CardSubtype.Snake, 10);
    }

    internal sealed class EffectDefDrawAndFlipCase : RecordCase<EffectDef.DrawAndFlip>
    {
        protected override EffectDef.DrawAndFlip Make() => new EffectDef.DrawAndFlip(9);
    }

    internal sealed class OracleTriggeredAbilityBinderPrintedDiesTriggerCase : RecordCase<OracleTriggeredAbilityBinder.PrintedDiesTrigger>
    {
        protected override OracleTriggeredAbilityBinder.PrintedDiesTrigger Make() => new OracleTriggeredAbilityBinder.PrintedDiesTrigger(
            "return it to the battlefield flipped");
    }

    internal sealed class PrintedFlipFacesCreatureBoostAndGrantCase : RecordCase<PrintedFlipFaces.CreatureBoostAndGrant>
    {
        protected override PrintedFlipFaces.CreatureBoostAndGrant Make() => new PrintedFlipFaces.CreatureBoostAndGrant(2, 2, "Flying",
            new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{R}")), default,
                EffectDef.Pump(new Affected.ThisObject(), QuantityDef.Of(1), QuantityDef.Of(0)), TimingDef.AnyTime),
            "{R}: This creature gets +1/+0 until end of turn.");
    }

    internal sealed class PrintedFlipFacesFlipTriggerCase : RecordCase<PrintedFlipFaces.FlipTrigger>
    {
        protected override PrintedFlipFaces.FlipTrigger Make() => new PrintedFlipFaces.FlipTrigger(PrintedFlipFaces.TriggerKind.Life, 30,
            "When you have 30 or more life, flip this creature.");
    }

    internal sealed class PrintedFlipFacesSpiritOrArcaneCounterCase : RecordCase<PrintedFlipFaces.SpiritOrArcaneCounter>
    {
        protected override PrintedFlipFaces.SpiritOrArcaneCounter Make() => new PrintedFlipFaces.SpiritOrArcaneCounter(
            "Whenever you cast a Spirit or Arcane spell, you may put a ki counter on this creature.");
    }

    internal sealed class EffectDefConvertSelfCase : RecordCase<EffectDef.ConvertSelf>
    {
        protected override EffectDef.ConvertSelf Make() => new EffectDef.ConvertSelf();
    }

    internal sealed class EffectDefRevealTopIfCase : RecordCase<EffectDef.RevealTopIf>
    {
        protected override EffectDef.RevealTopIf Make() => new EffectDef.RevealTopIf(Seq.Of(CardType.Instant), new EffectDef.TransformSelf());
    }

    internal sealed class SpellDefCase : RecordCase<SpellDef>
    {
        protected override SpellDef Make() => new SpellDef(Seq.Of(TargetSpec.Target("target creature")),
            EffectDef.Grant(new Affected.Target(0), "Flying"));
    }

    internal sealed class ModeDefCase : RecordCase<ModeDef>
    {
        protected override ModeDef Make() => Mode("a");
    }

    internal sealed class TimingDefCase : RecordCase<TimingDef>
    {
        // Each window and limit has one shared instance (TimingDef.Of, #6145).
        internal override bool OneInstance => true;

        protected override TimingDef Make() => TimingDef.Of(ActivationWindow.YourTurn, ActivationLimit.OnceEachTurn);

        internal override IEnumerable<object> Different() =>
        [
            TimingDef.AnyTime, TimingDef.Sorcery, TimingDef.OncePerTurn,
            TimingDef.Of(ActivationWindow.YourTurn, ActivationLimit.None),
            TimingDef.Of(ActivationWindow.Sorcery, ActivationLimit.OnceEachTurn),
        ];

        internal override IEnumerable<Action> Refused() =>
        [
            () => _ = TimingDef.Of((ActivationWindow)99, ActivationLimit.None),
            () => _ = TimingDef.Of(ActivationWindow.AnyTime, (ActivationLimit)99),
        ];
    }

    internal sealed class PrintedFaceCase : RecordCase<PrintedFace>
    {
        protected override PrintedFace Make() => new PrintedFace("Name", "{1}{R}", Seq.Of(CardType.Creature), Seq.Of(CardSubtype.Human),
            Seq<CardSupertype>.Empty, 1, 2);
    }

    internal sealed class FaceDefCase : RecordCase<FaceDef>
    {
        protected override FaceDef Make() => new FaceDef(
            new PrintedFace("Name", "{1}{R}", Seq.Of(CardType.Creature), Seq<CardSubtype>.Empty, Seq<CardSupertype>.Empty, 1, 2),
            Seq.Of<AbilityDef>(new AbilityDef.Keyword("Flying")));
    }

    internal sealed class CardDefinitionCase : RecordCase<CardDefinition>
    {
        protected override CardDefinition Make() => CardDefinition.Creature("Name", "{1}{R}", 1, 2).WithKeyword("Flying").Build();
    }
}
