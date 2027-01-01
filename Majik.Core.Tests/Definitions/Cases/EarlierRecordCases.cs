using Majik.Core.CardData;
using Majik.Core.CardData.Parsing;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using static Majik.Core.Definitions.PrintedTransformCreatureFaces;
using static Majik.Core.Tests.Definitions.Cases.RecordParts;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The examples of the records that came before the registry, one case class each (#6085). The frames are in <c>Frames/</c>, one file for each file that declares them.</summary>
internal static class EarlierRecordCases
{
    internal sealed class CostDefManaCase : RecordCase<CostDef.Mana>
    {
        protected override CostDef.Mana Make() => new CostDef.Mana("{X}{B}");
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

        internal override IEnumerable<object> Different() =>
            [Make() with { Who = new Affected.Target(0, Distributive: true), IsSupport = true }];
    }

    internal sealed class EffectDefBecomeCreatureFormCase : RecordCase<EffectDef.BecomeCreatureForm>
    {
        protected override EffectDef.BecomeCreatureForm Make() => new("This creature", CardSubtype.Dragon, 5, 5, "Flying");

        internal override IEnumerable<object> Different() =>
        [
            Make() with { PrintedReference = "it" },
            new EffectDef.BecomeCreatureForm("This creature", CardSubtype.Shark, 5, 5, "Flying"),
            Make() with { Power = 4 },
            Make() with { Toughness = 4 },
            Make() with { Keyword = "Haste" },
        ];

        internal override IEnumerable<RefusedDefinition> Refused() =>
            [Refuse(() => new EffectDef.BecomeCreatureForm("This creature", CardSubtype.Equipment, 5, 5, "Flying"))];
    }

    internal sealed class EffectDefAnimateSelfCase : RecordCase<EffectDef.AnimateSelf>
    {
        protected override EffectDef.AnimateSelf Make() => new EffectDef.AnimateSelf(4, 4, Seq.Of(CardSubtype.Giant),
            Seq.Of(ManaColor.Red), Seq.Of("Trample"), Seq.Of(CardType.Artifact), ReplaceCreatureSubtypes: true, RetainedType: CardType.Land);
    }

    internal sealed class EffectDefTapCase : RecordCase<EffectDef.Tap>
    {
        protected override EffectDef.Tap Make() => new EffectDef.Tap(new Affected.Target(0));
        internal override IEnumerable<object> Different() =>
            [new EffectDef.Tap(new Affected.AttachedHost(Attachment.Enchanted)) { NamesHostAsIt = true }];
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

        internal override IEnumerable<object> Different() =>
            [new EffectDef.Modal(1, 2, Seq.Of(Mode("a"), Mode("b", "target Pirate"))),
             new EffectDef.Modal(1, 2, Seq.Of(Mode("a"), Mode("b", "target Pirate")), new ModeLimit(new ConditionDef.MaxSpeed(), 1))];
    }

    internal sealed class ModeLimitCase : RecordCase<ModeLimit>
    {
        protected override ModeLimit Make() => new(new ConditionDef.YouControl(ObjectFilter.Is(CardSubtype.Giant)), 1);

        internal override IEnumerable<object> Different() =>
            [new ModeLimit(new ConditionDef.YouControl(ObjectFilter.Is(CardSubtype.Giant)), 2),
             new ModeLimit(new ConditionDef.MaxSpeed(), 1)];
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

        internal override IEnumerable<object> Different() =>
        [
            new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl))
                { ManaValue = new ManaValueBound(new QuantityDef.Fixed(1), AtLeast: false) },
        ];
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

    internal sealed class ConditionDefMaxSpeedCase : RecordCase<ConditionDef.MaxSpeed>
    {
        protected override ConditionDef.MaxSpeed Make() => new ConditionDef.MaxSpeed();
    }

    internal sealed class ConditionDefYouControlAtLeastCase : RecordCase<ConditionDef.YouControlAtLeast>
    {
        protected override ConditionDef.YouControlAtLeast Make() => new ConditionDef.YouControlAtLeast(3, ObjectFilter.Is(CardType.Artifact));
    }

    internal sealed class ConditionDefYouControlCase : RecordCase<ConditionDef.YouControl>
    {
        protected override ConditionDef.YouControl Make() => new ConditionDef.YouControl(ObjectFilter.Is(CardSubtype.Giant) & ObjectFilter.Other);

        internal override IEnumerable<object> Different() =>
            [new ConditionDef.YouControl(ObjectFilter.Is(CardSubtype.Giant) & ObjectFilter.Other, ArticleEach: true)];
    }

    internal sealed class ConditionDefYouControlNoneCase : RecordCase<ConditionDef.YouControlNone>
    {
        protected override ConditionDef.YouControlNone Make() => new ConditionDef.YouControlNone(ObjectFilter.Is(CardType.Creature) & ObjectFilter.Other);
    }

    internal sealed class ConditionDefHasAttachedCase : RecordCase<ConditionDef.HasAttached>
    {
        protected override ConditionDef.HasAttached Make() => new ConditionDef.HasAttached(CardSubtype.Aura);
        internal override IEnumerable<object> Different() => [Make() with { SaysThisCreature = true }];
    }

    internal sealed class ConditionDefPowerIsCase : RecordCase<ConditionDef.PowerIs>
    {
        protected override ConditionDef.PowerIs Make() => new ConditionDef.PowerIs("Her", 1, false);
    }

    internal sealed class ConditionDefSelfHasCountersCase : RecordCase<ConditionDef.SelfHasCounters>
    {
        protected override ConditionDef.SelfHasCounters Make() => new ConditionDef.SelfHasCounters(CounterType.PlusOnePlusOne, 5);
    }

    internal sealed class ConditionDefAttackingAloneCase : RecordCase<ConditionDef.AttackingAlone>
    {
        protected override ConditionDef.AttackingAlone Make() => new ConditionDef.AttackingAlone();
    }

    internal sealed class TriggerDefEntersSelfCase : RecordCase<TriggerDef.EntersSelf>
    {
        protected override TriggerDef.EntersSelf Make() => new TriggerDef.EntersSelf("this land", Untapped: true);
    }

    internal sealed class TriggerDefDiesSelfCase : RecordCase<TriggerDef.DiesSelf>
    {
        protected override TriggerDef.DiesSelf Make() => new TriggerDef.DiesSelf();
    }

    internal sealed class TriggerDefObjectEntersCase : RecordCase<TriggerDef.ObjectEnters>
    {
        private static readonly ObjectFilter Land = ObjectFilter.Is(Majik.Core.Cards.Types.CardType.Land);

        protected override TriggerDef.ObjectEnters Make() => new(TriggerPlayer.You, Land);

        internal override IEnumerable<object> Different() =>
        [
            new TriggerDef.ObjectEnters(TriggerPlayer.AnOpponent, Land),
            new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(Majik.Core.Cards.Types.CardType.Creature)),
            new TriggerDef.ObjectEnters(TriggerPlayer.You, Land, Another: true),
            new TriggerDef.ObjectEnters(TriggerPlayer.You, Land, OrSelf: true),
            new TriggerDef.ObjectEnters(TriggerPlayer.You, Land, OneOrMore: true),
            new TriggerDef.ObjectEnters(TriggerPlayer.You, Land) { NotPutWithThisAbility = true },
            new TriggerDef.ObjectEnters(TriggerPlayer.You, Land, PrintedReference: "this land"),
            new TriggerDef.ObjectEnters(TriggerPlayer.You, Land, Under: true),
            new TriggerDef.ObjectEnters(TriggerPlayer.You, Land) { SaysWhen = true },
        ];
    }

    internal sealed class TriggerDefAttacksSelfCase : RecordCase<TriggerDef.AttacksSelf>
    {
        protected override TriggerDef.AttacksSelf Make() => new TriggerDef.AttacksSelf();
    }

    internal sealed class TriggerDefCombatDamageSelfCase : RecordCase<TriggerDef.CombatDamageSelf>
    {
        protected override TriggerDef.CombatDamageSelf Make() => new TriggerDef.CombatDamageSelf(TriggerPlayer.AnOpponent);
    }

    internal sealed class TriggerDefYourCreaturesHitAPlayerCase : RecordCase<TriggerDef.YourCreaturesHitAPlayer>
    {
        protected override TriggerDef.YourCreaturesHitAPlayer Make() => new TriggerDef.YourCreaturesHitAPlayer(ObjectFilter.PowerAtLeast(7));
    }

    internal sealed class TriggerDefObjectHitsAPlayerCase : RecordCase<TriggerDef.ObjectHitsAPlayer>
    {
        protected override TriggerDef.ObjectHitsAPlayer Make() => new TriggerDef.ObjectHitsAPlayer(ObjectFilter.PowerAtLeast(7));
    }

    internal sealed class TriggerDefYourStepCase : RecordCase<TriggerDef.YourStep>
    {
        protected override TriggerDef.YourStep Make() => new TriggerDef.YourStep(Majik.Core.StateMachine.StepStateType.Upkeep);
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

        internal override IEnumerable<object> Different() =>
            [new EffectDef.Draw(QuantityDef.Of(1)), new EffectDef.Draw(QuantityDef.Of(2), NamesYou: true)];
    }

    internal sealed class EffectDefDiscardCase : RecordCase<EffectDef.Discard>
    {
        // The count and the way out are part of the instruction.
        internal override IEnumerable<object> Different() =>
            [new EffectDef.Discard(2), new EffectDef.Discard(2) { UnlessKind = ObjectFilter.Is(CardType.Land) }];

        // CR 608.2d: one card cannot stand in for one.
        internal override IEnumerable<RefusedDefinition> Refused() => [Refuse(() => new EffectDef.Discard(1) { UnlessKind = ObjectFilter.Is(CardType.Land) })];

        protected override EffectDef.Discard Make() => new EffectDef.Discard(1);
    }

    internal sealed class EffectDefDivideDamageCase : RecordCase<EffectDef.DivideDamage>
    {
        private static readonly QuantityDef.InView Amount = new(
            Quantity.GreatestPower(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl)));

        protected override EffectDef.DivideDamage Make() => new(0, Amount);

        internal override IEnumerable<object> Different() => [new EffectDef.DivideDamage(1, Amount), new EffectDef.DivideDamage(0, new QuantityDef.Fixed(2))];
    }

    internal sealed class EffectDefDealDamageCase : RecordCase<EffectDef.DealDamage>
    {
        protected override EffectDef.DealDamage Make() => new EffectDef.DealDamage(new Affected.Target(0), QuantityDef.Of(4));

        internal override IEnumerable<object> Different()
        {
            var creatures = new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature)));
            return
            [
                new EffectDef.DealDamage(new Affected.Target(1), QuantityDef.Of(4)),
                new EffectDef.DealDamage(new Affected.Target(0), QuantityDef.Of(3)),
                new EffectDef.DealDamage(new Affected.Target(0),
                    new QuantityDef.TriggeringEventAmount(TriggerAmountKind.DamageDealt)) { SaysThatAmount = true },
                new EffectDef.DealDamage(new Affected.Target(0), QuantityDef.Of(4), new Affected.TriggeringPermanent()),
                new EffectDef.DealDamage(new Affected.Target(0), QuantityDef.Of(4), new Affected.Target(1)),
                new EffectDef.DealDamage(creatures, QuantityDef.Of(4)),
                new EffectDef.DealDamage(creatures, QuantityDef.Of(4)) { Players = DamagedPlayers.Each },
                new EffectDef.DealDamage(DamagedPlayers.Opponents, QuantityDef.Of(4)),
                new EffectDef.DealDamage(DamagedPlayers.Opponents, QuantityDef.Of(4), new Affected.TriggeringPermanent()),
            ];
        }
    }

    internal sealed class EffectDefGainLifeCase : RecordCase<EffectDef.GainLife>
    {
        protected override EffectDef.GainLife Make() => new EffectDef.GainLife(QuantityDef.Of(2));

        internal override IEnumerable<object> Different() =>
        [
            Make() with { Who = new Drawers.Target(0) },
            Make() with { Who = new Drawers.Each(DamagedPlayers.Each) },
        ];
    }

    internal sealed class EffectDefCreateCreatureTokensCase : RecordCase<EffectDef.CreateCreatureTokens>
    {
        protected override EffectDef.CreateCreatureTokens Make() => new EffectDef.CreateCreatureTokens(QuantityDef.Of(1), 2, 1, ManaColor.Red,
            Seq.Of(CardSubtype.Warrior), Seq.Of("Haste"))
        {
            Abilities = Seq.Of<FrameDef>(new TriggeredAbilityDef(new TriggerDef.DiesSelf("this token"),
                new EffectDef.Draw(new QuantityDef.Fixed(1)))),
        };
        internal override IEnumerable<object> Different() =>
        [
            Make() with { EachPlayer = true, Abilities = default },
            Make() with { EachPlayer = true, CannotBlock = true, Abilities = default },
            Make() with { Count = QuantityDef.SourcePower.Its, EntersTapped = true, Abilities = default },
            Make() with { Fate = new(TokenFateAction.Exile, TokenFateTiming.EndOfCombat, TokenFateReference.It) },
            Make() with { GrantedHaste = new(CreatedTokenHasteReference.It, UntilEndOfTurn: true) },
            Make() with { Attachment = new EffectDef.AttachSource("this Equipment",
                new Affected.CreatedToken(Affected.TokenAttachWording.Optional)), Abilities = default },
            Make() with { TappedAndAttacking = true, AttackWording = TokenAttackWording.AfterToken },
        ];
    }

    internal sealed class EffectDefReturnToBattlefieldCase : RecordCase<EffectDef.ReturnToBattlefield>
    {
        protected override EffectDef.ReturnToBattlefield Make() => new EffectDef.ReturnToBattlefield(new Affected.Target(0));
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

    internal sealed class EffectDefConvertSelfCase : RecordCase<EffectDef.ConvertSelf>
    {
        protected override EffectDef.ConvertSelf Make() => new EffectDef.ConvertSelf();
    }

    internal sealed class EffectDefRevealTopIfCase : RecordCase<EffectDef.RevealTopIf>
    {
        protected override EffectDef.RevealTopIf Make() => new(ObjectFilter.Is(CardType.Instant), new EffectDef.TransformSelf(), LookFirst: true);

        internal override IEnumerable<object> Different() =>
        [
            Make() with { Filter = ObjectFilter.Is(CardType.Sorcery), MinimumManaValue = 3 },
            Make() with { LookFirst = false, Before = new EffectDef.LibraryLook(LibraryOperation.Surveil, QuantityDef.Of(2)) },
            Make() with { Otherwise = new EffectDef.Draw(QuantityDef.Of(1)) },
            Make() with { MayLook = true },
            Make() with { SharesCreatureType = true },
        ];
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
            TimingDef.Of(ActivationWindow.AnyTime, ActivationLimit.None, anyPlayerMayActivate: true),
            TimingDef.Of(ActivationWindow.Sorcery, ActivationLimit.None, anyPlayerMayActivate: true),
            TimingDef.Of(ActivationWindow.YourTurn, ActivationLimit.None, anyPlayerMayActivate: true),
            TimingDef.Of(ActivationWindow.YourDrawStep, ActivationLimit.None, anyPlayerMayActivate: true),
            TimingDef.Of(ActivationWindow.AnyUpkeepStep, ActivationLimit.None, anyPlayerMayActivate: true),
            TimingDef.Of(ActivationWindow.YourTurn, ActivationLimit.None),
            TimingDef.Of(ActivationWindow.Sorcery, ActivationLimit.OnceEachTurn),
            // The condition, and the order of the clauses it is printed in (#6545).
            TimingDef.Of(ActivationWindow.YourTurn, ActivationLimit.OnceEachTurn, new ConditionDef.YouControl(ObjectFilter.Is(CardType.Creature))),
            TimingDef.Of(ActivationWindow.YourTurn, ActivationLimit.OnceEachTurn, new ConditionDef.YouControl(ObjectFilter.Is(CardType.Creature)), conditionFirst: true),
            TimingDef.Of(ActivationWindow.YourTurn, ActivationLimit.OnceEachTurn, new ConditionDef.YouControl(ObjectFilter.Is(CardType.Land)), conditionFirst: true),
        ];

        internal override IEnumerable<RefusedDefinition> Refused() =>
        [
            Refuse(() => TimingDef.Of((ActivationWindow)99, ActivationLimit.None)),
            Refuse(() => TimingDef.Of(ActivationWindow.AnyTime, (ActivationLimit)99)),
            Refuse(() => TimingDef.Of((ActivationWindow)99, ActivationLimit.None, new ConditionDef.YouAreTheMonarch())),
            Refuse(() => TimingDef.Of(ActivationWindow.AnyTime, (ActivationLimit)99, new ConditionDef.YouAreTheMonarch())),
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
