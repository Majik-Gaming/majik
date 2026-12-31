using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.Core.Definitions.Metadata;

namespace Majik.Core.Definitions;

/// <summary>Which player or players an event record is about (CR 102.1, 109.5).</summary>
public enum TriggerPlayer
{
    /// <summary>"... to an opponent": a player on the other side (CR 102.2-4).</summary>
    AnOpponent,

    /// <summary>"... to a player": any player, the controller among them.</summary>
    APlayer,

    /// <summary>"... you control": the player the ability's "you" is as it triggers (CR 109.5, 603.3a).</summary>
    You,
}

/// <summary>What a pronoun in the effect of a triggered ability stands for (CR 603.2): the one object its event names.</summary>
public enum Referent
{
    /// <summary>The event names no one object, so "it" is not read.</summary>
    None,

    /// <summary>The ability's own source: "Whenever this creature attacks, it ...".</summary>
    Source,

    /// <summary>The other permanent the event is about.</summary>
    TriggeringPermanent,

    /// <summary>The player named by the event, used by "that player".</summary>
    TriggeringPlayer,

    /// <summary>The source after its own death, "it" being the source as it last existed (CR 113.7a, 608.2h). Only damage
    /// reads "it" then; the permanent is gone, so nothing changes it (CR 400.7).</summary>
    DepartedSource,

    /// <summary>The object the discard made (CR 400.7, 701.9a).</summary>
    DiscardedCard,
}

/// <summary>What a triggered ability watches for (CR 603.1), as data.</summary>
public abstract partial record TriggerDef : IDefinitionData
{
    private TriggerDef() { }

    internal const string PutIntoAGraveyard = "is put into a graveyard from the battlefield";

    /// <summary>The condition for the ability of <paramref name="source"/> that
    /// <paramref name="builtFor"/> was given; "you" is read off the ability as it triggers
    /// (CR 603.3a), so a stolen or copied source's ability is its controller's.</summary>
    internal abstract ITriggerCondition Bind(ICard source, Player builtFor);

    /// <summary>The words after the source's name in the ability's description.</summary>
    internal abstract string Words { get; }

    /// <summary>What "it" in the effect of an ability that triggers on this event is.</summary>
    internal virtual Referent Referent => Referent.None;

    internal virtual Referent ReferentInInstruction(string words) => Referent;

    /// <summary>The words used for the source of this event when writing its definition (CR 201.5).</summary>
    internal virtual string? PrintedSourceReference => null;

    /// <summary>Whether the event can supply the actual spell cast to a copy instruction (CR 601.2i, 707.10).</summary>
    internal virtual bool NamesExactCast => false;

    /// <summary>Whether this event has a game proof for the printed once-each-turn rider (CR 603.2).</summary>
    internal virtual bool SupportsOnceEachTurn => false;

    /// <summary>Choices this trigger reads from the object it belongs to (CR 607.2d).</summary>
    internal virtual IEnumerable<LinkDef> Links => [];

    /// <summary>CR 603.12. The resolving creator supplies this trigger's occurrence.</summary>
    internal sealed record Reflexive(string? Instruction = null) : TriggerDef
    {
        internal override string Words => Instruction is null ? "when you do" : $"when you do, {Instruction}";
        internal override ITriggerCondition Bind(ICard source, Player builtFor) => Triggers.Never();
    }

    /// <summary>"When this [permanent] enters [untapped]" (CR 603.6a). Untapped describes the entry,
    /// so tapping the permanent after that event does not change what triggered.</summary>
    public sealed record EntersSelf(string? PrintedReference = null, bool Untapped = false) : TriggerDef
    {
        internal override string Words => Untapped ? "enters untapped" : "enters";

        internal override Referent Referent => Referent.Source;

        internal override ITriggerCondition Bind(ICard source, Player builtFor) => Triggers.OnEnterBattlefieldSelf(source, Untapped);
    }

    /// <summary>"When this [permanent] enters during the [step]" (CR 603.2, 603.6a): the step is part of the event, so it
    /// is asked once, as the permanent enters, and is no intervening "if" (CR 603.4). A record of its own, so that no
    /// reader of a plain entry takes it for one and drops the step.</summary>
    public sealed record EntersSelfDuringStep(StepStateType Step, string? PrintedReference = null) : TriggerDef
    {
        internal override string Words => "enters during the step";

        internal override Referent Referent => Referent.Source;

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new EventTriggerCondition<CardMovedEvent>(
                (e, ability) => ReferenceEquals(e.Card, source) && e.ToZone == ZoneType.Battlefield
                    && ability.Controller.Game?.CurrentStep == Step, ZoneTriggerTiming.Ordinary)
            {
                FiresOnlyOnOwnEntry = true,
            };
    }

    /// <summary>"When this [permanent] dies" (CR 603.6c, 603.10a, 700.4).</summary>
    public sealed record DiesSelf(string? PrintedReference = null) : TriggerDef
    {
        /// <summary>The printed form "is put into a graveyard from the battlefield", which is the same event (CR 700.4).</summary>
        public bool SaysPutIntoAGraveyard { get; init; }

        internal override string Words => SaysPutIntoAGraveyard ? PutIntoAGraveyard : "dies";

        internal override Referent Referent => Referent.DepartedSource;

        internal override ITriggerCondition Bind(ICard source, Player builtFor) => ThisLeavesTheBattlefield.Dies;
    }

    /// <summary>"When this [permanent] leaves the battlefield" (CR 603.6c, 603.10a): to any zone. It looks back at the
    /// permanent as it left, and names it by object identity (CR 400.7).</summary>
    public sealed record LeavesSelf(string? PrintedReference = null) : TriggerDef
    {
        internal override string Words => "leaves the battlefield";

        internal override Referent Referent => Referent.DepartedSource;

        internal override ITriggerCondition Bind(ICard source, Player builtFor) => ThisLeavesTheBattlefield.Leaves;
    }

    /// <summary>"Whenever this creature is dealt damage" (CR 120.4, 603.2): once per damage event to this object.</summary>
    public sealed record DamageReceivedSelf(string? PrintedReference = null, bool CombatOnly = false) : TriggerDef
    {
        internal override string Words => CombatOnly ? "is dealt combat damage" : "is dealt damage";
        internal override Referent Referent => Referent.Source;
        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new EventTriggerCondition<DamageReceivedEvent>((damage, ability) => ability.Source is Permanent bearer
                && ReferenceEquals(damage.Recipient, bearer) && damage.RecipientObject == bearer.Ref
                && (!CombatOnly || damage.IsCombat));
    }

    /// <summary>"When this creature becomes monstrous" (CR 603.1, 701.37).</summary>
    public sealed record BecomesMonstrousSelf : TriggerDef
    {
        internal override string Words => "becomes monstrous";

        internal override Referent Referent => Referent.Source;

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new EventTriggerCondition<BecameMonstrousEvent>((transition, _) =>
                ReferenceEquals(transition.Permanent, source) && transition.Object == transition.Permanent.Ref);
    }

    /// <summary>"Whenever this creature attacks" (CR 508.3a): declared as an attacker, not one put
    /// onto the battlefield attacking.</summary>
    public sealed record AttacksSelf(string? PrintedReference = null) : TriggerDef
    {
        public bool SaysWhen { get; init; }

        /// <summary>A qualification of the attack event itself (CR 508.3a, 603.2), evaluated at declaration.</summary>
        public ConditionDef? While { get; init; }

        internal override string Words => "attacks";

        internal override Referent Referent => Referent.Source;

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            While is { } condition ? BindQualified(source, builtFor, condition.AsFilter()) : Triggers.OnAttackSelf(source);

        private static ITriggerCondition BindQualified(ICard source, Player builtFor, ObjectFilter filter) =>
            new EventTriggerCondition<CreatureAttacksEvent>((e, ability) => ReferenceEquals(e.Attacker, source)
                && LiveDefinition.Matches(filter, new LiveScope(e.Attacker, Triggers.You(ability, builtFor), e.Attacker.ActiveEffects), e.Attacker));
    }

    /// <summary>One firing per matching creature declared as an attacker (CR 508.3a, 603.2).</summary>
    /// <param name="What">The declared attacker.</param>
    /// <param name="Whose">Whose attacker: the ability's controller's (<see cref="TriggerPlayer.You"/>) or any player's.</param>
    /// <param name="Goaded">"A goaded creature": some player has goaded it as it is declared (CR 701.15, 603.2).</param>
    public sealed record ObjectAttacks(ObjectFilter What, TriggerPlayer Whose = TriggerPlayer.You, bool Goaded = false) : TriggerDef
    {
        /// <summary>"Equipped creature" or "enchanted creature": the permanent the source is attached to as that
        /// creature is declared as an attacker, regardless of either permanent's controller (CR 301.5f, 303.4m, 508.3a).</summary>
        public Affected.AttachedHost? Host { get; init; }

        internal override string Words => (CardText.Families.ObjectAttacksTriggerFamily.AttachedSubject(this)
            ?? (Goaded ? "a goaded creature" : Whose switch
        {
            TriggerPlayer.You => CardText.Families.ObjectAttacksTriggerFamily.Subject(What) ?? "a creature you control",
            TriggerPlayer.AnOpponent => "a creature an opponent controls",
            _ => "a creature",
        })) + " attacks";

        internal override Referent Referent => Host is null ? Referent.TriggeringPermanent : Referent.None;

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new EventTriggerCondition<CreatureAttacksEvent>((attack, ability) =>
            {
                var attacker = attack.Attacker;
                var bearer = ability.Source as Permanent;
                if (Host is not null && !ReferenceEquals(bearer?.AttachedTo, attacker)) return false;
                // CR 109.5, 603.3a: the attachment's controller is "you".
                var you = Triggers.You(ability, builtFor);
                if (Whose == TriggerPlayer.You && !ReferenceEquals(attacker.Controller, you)) return false;
                if (Whose == TriggerPlayer.AnOpponent && !ContextOpponents.AreOpposed(you, attacker.Controller)) return false;
                // CR 603.2, 701.15: asked of this declaration only. A later designation or its end changes nothing.
                if (Goaded && Game.Game.GoadersOf(attacker) == 0) return false;

                var scope = new LiveScope(bearer, you, bearer?.ActiveEffects ?? attacker.ActiveEffects) { AtDeclaration = true };
                if (!LiveDefinition.Matches(What, scope, attacker)) return false;

                if (Host is null && ability is TriggeredAbility firing) firing.SetTriggeringObject(attacker);
                return true;
            });
    }

    /// <summary>One firing when this creature is declared as an attacker or blocker (CR 508.3a, 509.3a).</summary>
    public sealed record AttacksOrBlocksSelf(string? PrintedReference = null) : TriggerDef
    {
        public bool SaysWhen { get; init; }
        public bool OnlyBlocks { get; init; }

        internal override string Words => OnlyBlocks ? "blocks" : "attacks or blocks";

        internal override Referent Referent => Referent.Source;

        internal override ITriggerCondition Bind(ICard source, Player builtFor) => Triggers.AttacksOrBlocksSelf(OnlyBlocks);
    }

    /// <summary>"When this creature enters or dies": one ability that triggers once for each of the two events
    /// (CR 603.2), not two abilities. The entry is read on the board after the move (CR 603.6a); the death looks
    /// back at the creature as it left (CR 603.6c, 603.10a, 700.4).</summary>
    public sealed record EntersOrDiesSelf(string? PrintedReference = null) : TriggerDef
    {
        /// <summary>The printed form "enters or is put into a graveyard from the battlefield" (CR 700.4).</summary>
        public bool SaysPutIntoAGraveyard { get; init; }

        internal override string Words => SaysPutIntoAGraveyard ? "enters or " + PutIntoAGraveyard : "enters or dies";

        internal override Referent Referent => Referent.DepartedSource;

        private static readonly EitherSelfEvent Condition = new(SelfEvent.Enters, SelfEvent.Dies);

        internal override ITriggerCondition Bind(ICard source, Player builtFor) => Condition;
    }

    /// <summary>"Whenever this creature enters or attacks": one ability that triggers once for each of the two
    /// events (CR 603.2). An attack is the declaration of this creature as an attacker (CR 508.3a); one put onto
    /// the battlefield attacking was never declared (CR 508.4).</summary>
    public sealed record EntersOrAttacksSelf(string? PrintedReference = null) : TriggerDef
    {
        internal override string Words => "enters or attacks";

        internal override Referent Referent => Referent.Source;

        private static readonly EitherSelfEvent Condition = new(SelfEvent.Enters, SelfEvent.Attacks);

        internal override ITriggerCondition Bind(ICard source, Player builtFor) => Condition;
    }

    /// <summary>
    /// "Whenever [another] [permanent] [you control] enters" (CR 603.6a, 603.2c): once for each permanent that enters and
    /// matches <see cref="What"/> under <see cref="Whose"/> control, as it is on the battlefield after the move with the effects
    /// that apply to it, so a counter it enters with, a layer and a face-down status count (CR 614.12, 708.2). The permanent is
    /// this firing's "it". <see cref="What"/> holds the noun with its words and its qualifier; the controller and "another" are
    /// the fields, so the words have one form.
    /// </summary>
    /// <param name="Whose">Whose permanent: "you control" (<see cref="TriggerPlayer.You"/>), "an opponent controls", or any.</param>
    /// <param name="What">The permanent: types, subtype, supertype, color, token, keyword, power (<see cref="ObjectFilter"/>).</param>
    /// <param name="Another">"Another": not the source itself (CR 603.2).</param>
    /// <param name="OrSelf">"This creature or another ...": the source's own entry triggers it, whatever <see cref="What"/> says.
    /// One event, one trigger.</param>
    /// <param name="OneOrMore">"One or more ... enter": one trigger for the objects that enter together (CR 603.2c). There is
    /// no one "it".</param>
    /// <param name="PrintedReference">The words that name the source in "this creature or another" (CR 201.5).</param>
    /// <param name="Under">The printed form "enters under your control" (or an opponent's), not "you control enters".</param>
    public sealed record ObjectEnters(TriggerPlayer Whose, ObjectFilter What, bool Another = false, bool OrSelf = false,
        bool OneOrMore = false, string? PrintedReference = null, bool Under = false) : TriggerDef
    {
        /// <summary>Whether a single entry is introduced with "When" in the printed line.</summary>
        public bool SaysWhen { get; init; }

        /// <summary>"... if it wasn't put onto the battlefield with this ability" (CR 603.4): an entry this ability made
        /// does not trigger it. How a permanent entered never changes, so the check on resolution always agrees.</summary>
        public bool NotPutWithThisAbility { get; init; }

        /// <summary>"Whenever a land you control enters": landfall, the record of the pool's thirty landfall lines.</summary>
        public static ObjectEnters Landfall { get; } = new(TriggerPlayer.You, ObjectFilter.Is(CardType.Land));

        /// <summary>"Landfall": a land you control enters.</summary>
        internal bool IsLandfall => Whose == TriggerPlayer.You && !Another && !OrSelf && !OneOrMore
            && What.Equals(ObjectFilter.Is(CardType.Land));

        internal override string Words => CardText.Families.ObjectEntersWords.Of(this) ?? "an object enters";

        internal override Referent Referent => OneOrMore ? Referent.None : Referent.TriggeringPermanent;

        internal override ITriggerCondition Bind(ICard source, Player builtFor)
        {
            var perObject = Triggers.AfterZoneChange((e, ability) => Matches(e, ability, source, builtFor));
            return OneOrMore ? new BatchedTriggerCondition(perObject) : perObject;
        }

        // The order is the cheap tests first: the zone, whose it is, "another", and only then the layered reads of the filter.
        private bool Matches(CardMovedEvent e, ITriggeredAbility ability, ICard source, Player builtFor)
        {
            if (e.ToZone != ZoneType.Battlefield || e.Card is not Card entered) return false;
            // The ability is this source object with its copy effect (CR 400.7, 707.2): the source's current object, as
            // its firing's object is not named yet.
            if (NotPutWithThisAbility && e.PutWith is { } put && ability is TriggeredAbility asked
                && asked.Source is Card asking && put.Source == asking.Ref && put.CopyEffect == asked.CopyEffect) return false;
            var isSource = ReferenceEquals(entered, source);
            if (!(OrSelf && isSource))
            {
                var you = Triggers.You(ability, builtFor);
                if (!WhoseIsMet(entered.Controller, you) || Another && isSource) return false;
                var bearer = ability.Source as Permanent;
                // Every object has moved and no layer pass is running, so the settled characteristics the game already holds for
                // the permanent are read: many triggers that watch one entry share one pass.
                var scope = new Effects.LiveScope(bearer, you, bearer?.ActiveEffects ?? (entered as Permanent)?.ActiveEffects)
                    { AtDeclaration = true };
                if (!Effects.LiveDefinition.Matches(What, scope, entered)) return false;
            }

            if (!OneOrMore && ability is TriggeredAbility firing && e.ArrivedCard is Card arrived) firing.SetTriggeringObject(arrived);
            return true;
        }

        // CR 109.5, 102.3: "you" is the ability's controller as it triggers, and an opponent is on the other side.
        private bool WhoseIsMet(Player? controller, Player you) => controller is not null && Whose switch
        {
            TriggerPlayer.You => ReferenceEquals(controller, you),
            TriggerPlayer.AnOpponent => ContextOpponents.AreOpposed(you, controller),
            _ => true,
        };
    }

    /// <summary>"Whenever this creature deals combat damage to a player" or "to an opponent" (CR 510.2, 603.2). The
    /// player and the amount are this firing's "that player" and "that much".</summary>
    public sealed record CombatDamageSelf(TriggerPlayer To, string? PrintedReference = null) : TriggerDef
    {
        /// <summary>The player dealt the damage: a player or an opponent. "To you" is another event, which this one does not match.</summary>
        public TriggerPlayer To { get; init; } = To != TriggerPlayer.You ? To
            : throw new ArgumentOutOfRangeException(nameof(To), To, "Combat damage to you is not this event.");

        internal override string Words => To == TriggerPlayer.AnOpponent
            ? "deals combat damage to an opponent" : "deals combat damage to a player";

        internal override Referent Referent => Referent.Source;

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new EventTriggerCondition<CombatDamageDealtEvent>((e, ability) =>
            {
                if (ability is not TriggeredAbility firing || e.Amount <= 0 || !ReferenceEquals(e.SourceCard, source)
                    || e.TargetPlayer is not { } damaged)
                    return false;
                if (!Triggers.IsDamagedSeat(To, Triggers.You(ability, builtFor), damaged)) return false;
                firing.SetTriggeringPlayer(damaged);
                firing.SetTriggeringAmount(e.Amount);
                return true;
            });
    }

    /// <summary>"Whenever one or more creatures you control [that match] deal combat damage to a
    /// player" (CR 510.2, 603.2c): once for each player hit at one time, matched as the damage has
    /// been dealt.</summary>
    public sealed record YourCreaturesHitAPlayer(ObjectFilter Creatures, TriggerPlayer To = TriggerPlayer.APlayer) : TriggerDef
    {
        public TriggerPlayer To { get; } = To is TriggerPlayer.APlayer or TriggerPlayer.AnOpponent
            ? To : throw new ArgumentOutOfRangeException(nameof(To));

        internal override string Words => "your creatures deal combat damage to "
            + (To == TriggerPlayer.AnOpponent ? "an opponent" : "a player");

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new EventTriggerCondition<CreaturesHitPlayer>((e, ability) =>
            {
                var you = Triggers.You(ability, builtFor);
                if (!ReferenceEquals(e.Controller, you) || !Triggers.IsDamagedSeat(To, you, e.Damaged)) return false;
                var bearer = ability.Source as Permanent;
                var scope = new Effects.LiveScope(bearer, you, bearer?.ActiveEffects ?? e.Creatures[0].ActiveEffects);
                if (!e.Creatures.Any(creature => Effects.LiveDefinition.Matches(Creatures, scope, creature))) return false;
                if (ability is TriggeredAbility firing) firing.SetTriggeringPlayer(e.Damaged);
                return true;
            });
    }

    /// <summary>"Whenever a [noun] you control deals combat damage to a player" or "whenever a creature deals
    /// combat damage to you" (CR 510.2, 603.2c). Each hit supplies its creature and, where the words introduce one,
    /// the damaged player to its firing (CR 109.5, 608.2c).</summary>
    public sealed record ObjectHitsAPlayer(ObjectFilter What, TriggerPlayer To = TriggerPlayer.APlayer) : TriggerDef
    {
        public TriggerPlayer To { get; } = To is TriggerPlayer.APlayer or TriggerPlayer.AnOpponent
            || To == TriggerPlayer.You && What is ObjectFilter.HasCardType { Type: CardType.Creature }
            ? To : throw new ArgumentOutOfRangeException(nameof(To));

        internal override string Words => CardText.Families.ObjectHitsAPlayerTriggerFamily.Subject(What, To)
            + CardText.Families.ObjectHitsAPlayerTriggerFamily.DamageTo(To);

        internal override Referent Referent => Referent.TriggeringPermanent;

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new EventTriggerCondition<CombatDamageDealtEvent>((hit, ability) =>
            {
                if (hit.Amount <= 0 || hit.TargetPlayer is not { } damaged || ability is not TriggeredAbility firing)
                    return false;
                var you = Triggers.You(ability, builtFor);
                if (!Triggers.IsDamagedSeat(To, you, damaged)
                    || To != TriggerPlayer.You && !ReferenceEquals(hit.Source.Controller, you)
                    || !hit.Source.IsEffectivelyCreature()) return false;
                var bearer = ability.Source as Permanent;
                var scope = new Effects.LiveScope(bearer, you, bearer?.ActiveEffects ?? hit.Source.ActiveEffects);
                if (!Effects.LiveDefinition.Matches(What, scope, hit.Source)) return false;
                firing.SetTriggeringObject(hit.Source);
                if (To != TriggerPlayer.You) firing.SetTriggeringPlayer(damaged);
                firing.SetTriggeringAmount(hit.Amount);
                return true;
            });
    }

    /// <summary>"Whenever a [creature subtype] you control deals combat damage to a player" (CR 510.2, 603.2c).
    /// Each qualifying damage source gives its own firing, even when several damage the same player at once.</summary>
    public sealed record YourCreatureSubtypeHitsAPlayer(CardSubtype Subtype) : TriggerDef
    {
        public CardSubtype Subtype { get; } = CreatureTypes.IsCreatureType(Subtype)
            ? Subtype : throw new ArgumentOutOfRangeException(nameof(Subtype));

        internal override string Words => YourCreatureSubtypeHitsAPlayerTriggerFamily.Subject(Subtype)
            + " deals combat damage to a player";

        internal override Referent Referent => Referent.TriggeringPermanent;

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new EventTriggerCondition<CombatDamageDealtEvent>((hit, ability) =>
            {
                if (hit.Amount <= 0 || hit.TargetPlayer is not { } damaged
                    || !ReferenceEquals(hit.Source.Controller, Triggers.You(ability, builtFor))
                    || !hit.Source.IsEffectivelyCreature() || !CurrentCharacteristics.HasSubtype(hit.Source, Subtype))
                    return false;
                if (ability is TriggeredAbility firing)
                {
                    firing.SetTriggeringObject(hit.Source);
                    firing.SetTriggeringPlayer(damaged);
                    firing.SetTriggeringAmount(hit.Amount);
                }
                return true;
            });
    }

    /// <summary>CR 510.2, 603.2c. One firing per damaged player, saving the damage dealt by your creatures
    /// of the printed subtype in that simultaneous occurrence.</summary>
    public sealed record YourCreatureSubtypeGroupHitsAPlayer(CardSubtype Subtype, TriggerPlayer To = TriggerPlayer.APlayer) : TriggerDef
    {
        public CardSubtype Subtype { get; } = CreatureTypes.IsCreatureType(Subtype)
            ? Subtype : throw new ArgumentOutOfRangeException(nameof(Subtype));

        public TriggerPlayer To { get; } = To is TriggerPlayer.APlayer or TriggerPlayer.AnOpponent
            ? To : throw new ArgumentOutOfRangeException(nameof(To));

        internal override string Words => YourCreatureSubtypeGroupHitsAPlayerTriggerFamily.Subject(Subtype)
            + YourCreatureSubtypeGroupHitsAPlayerTriggerFamily.DamageTo(To);

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new EventTriggerCondition<CreaturesHitPlayer>((hit, ability) =>
            {
                if (ability is not TriggeredAbility firing) return false;
                var you = Triggers.You(ability, builtFor);
                if (!ReferenceEquals(hit.Controller, you)) return false;
                if (!Triggers.IsDamagedSeat(To, you, hit.Damaged)) return false;

                var damage = 0;
                for (var i = 0; i < hit.Hits.Count; i++)
                {
                    var dealt = hit.Hits[i];
                    if (dealt.Subtypes.Contains(Subtype)) damage += dealt.Amount;
                }
                if (damage == 0) return false;

                firing.SetTriggeringPlayer(hit.Damaged);
                firing.SetTriggeringAmount(damage);
                return true;
            });
    }

    /// <summary>"Whenever you expend N" (CR 700.14, 603.2): the cast whose payment takes the mana you have spent on
    /// spells this turn from below N to N or more. N is the printed number.</summary>
    public sealed record Expend(int Threshold) : TriggerDef
    {
        /// <summary>The mana spent on spells this turn that the cast must reach: at least one.</summary>
        public int Threshold { get; } = Threshold >= 1
            ? Threshold : throw new ArgumentOutOfRangeException(nameof(Threshold), Threshold, "A threshold of mana is at least 1.");

        internal override string Words => $"you expend {Threshold}";

        internal override ITriggerCondition Bind(ICard source, Player builtFor) => Triggers.OnExpend(builtFor, Threshold);
    }

    /// <summary>A spell cast by a player the trigger names, optionally filtered on the announced spell (CR 601.2i, 603.2).</summary>
    public sealed partial record SpellCast : TriggerDef
    {
        /// <summary>CR 601.2i, 603.2: the spell as cast and the controller who cast it.</summary>
        public SpellCast(TriggerPlayer who, CostSpellFilter? spell) : this(who, spell, null) { }

        /// <summary>CR 603.2: fire at the exact ordinal of qualifying spells cast by this player in the turn.</summary>
        public SpellCast(TriggerPlayer who, CostSpellFilter? spell, int? nth) : this(who, spell, nth, NoTargetTest) { }

        private static AnnouncedTargetTest NoTargetTest { get; } = new AnnouncedTargetTest.None();

        internal SpellCast(TriggerPlayer who, CostSpellFilter? spell, int? nth, AnnouncedTargetTest targetsAtCast)
        {
            if (who is not (TriggerPlayer.You or TriggerPlayer.AnOpponent or TriggerPlayer.APlayer))
                throw new ArgumentOutOfRangeException(nameof(who));
            if (spell is not null && !ReadsTheSpellAlone(spell))
                throw new ArgumentOutOfRangeException(nameof(spell));
            if (nth is < 1 or > 4) throw new ArgumentOutOfRangeException(nameof(nth));
            if (nth is not null && !HasOrdinalTally(spell))
                throw new ArgumentOutOfRangeException(nameof(spell));
            if (nth is not null && targetsAtCast is not AnnouncedTargetTest.None)
                throw new ArgumentOutOfRangeException(nameof(targetsAtCast), "No cast ordinal tallies announced targets.");
            Who = who;
            Spell = spell;
            Nth = nth;
            TargetsAtCast = targetsAtCast ?? throw new ArgumentNullException(nameof(targetsAtCast));
        }

        public TriggerPlayer Who { get; }
        public CostSpellFilter? Spell { get; }
        public bool SaysWhen { get; init; }

        /// <summary>The caster's exact ordinal this turn, or null to match every qualifying spell (CR 603.2).</summary>
        public int? Nth { get; }

        /// <summary>CR 115.9a–c, 601.2c: the target test asked when the spell becomes cast.</summary>
        internal AnnouncedTargetTest TargetsAtCast { get; }

        // Only filters with a cast-time tally can serve as the basis of an ordinal.
        internal static bool HasOrdinalTally(CostSpellFilter? filter) =>
            filter is null || IsInstantOrSorceryFilter(filter) || IsNoncreatureFilter(filter);

        internal static bool ReadsTheSpellAlone(CostSpellFilter filter) => filter switch
        {
            CostSpellFilter.Type or CostSpellFilter.Subtype or CostSpellFilter.Supertype or CostSpellFilter.Color
                or CostSpellFilter.Multicolored or CostSpellFilter.Monocolored or CostSpellFilter.Historic
                or CostSpellFilter.PermanentCard => true,
            CostSpellFilter.Except except => ReadsTheSpellAlone(except.Filter),
            CostSpellFilter.Both both => ReadsTheSpellAlone(both.Left) && ReadsTheSpellAlone(both.Right),
            CostSpellFilter.Either either => ReadsTheSpellAlone(either.Left) && ReadsTheSpellAlone(either.Right),
            _ => false,
        };

        /// <summary>The filters the draw of the older proof was played with (<c>ProvedBefore</c>).</summary>
        internal bool IsOlderDrawFilter => IsNoncreature
            || Spell is CostSpellFilter.Type { Value: CardType.Artifact or CardType.Creature or CardType.Enchantment };

        internal bool IsNoncreature => IsNoncreatureFilter(Spell);
        internal bool IsNoncreatureOrDragon => IsNoncreatureOrDragonFilter(Spell);
        internal bool IsInstantOrSorcery => IsInstantOrSorceryFilter(Spell);

        private static bool IsInstantOrSorceryFilter(CostSpellFilter? filter) => filter is CostSpellFilter.Either
        {
            Left: CostSpellFilter.Type { Value: CardType.Instant },
            Right: CostSpellFilter.Type { Value: CardType.Sorcery },
            UsesAnd: false,
        };

        private static bool IsNoncreatureFilter(CostSpellFilter? filter) =>
            filter is CostSpellFilter.Except { Filter: CostSpellFilter.Type { Value: CardType.Creature } };

        private static bool IsNoncreatureOrDragonFilter(CostSpellFilter? filter) => filter is CostSpellFilter.Either
        {
            Left: CostSpellFilter.Except { Filter: CostSpellFilter.Type { Value: CardType.Creature } },
            Right: CostSpellFilter.Subtype { Value: CardSubtype.Dragon },
            UsesAnd: false,
        };

        // CR 603.2: "that player" is the caster named by the other-caster heads.
        internal override Referent Referent => Who != TriggerPlayer.You ? Referent.TriggeringPlayer
            : TargetsAtCast is AnnouncedTargetTest.Matching { Source: not null } ? Referent.Source : Referent.None;

        internal override bool NamesExactCast => true;

        internal override string Words => CardText.Families.SpellCastTriggerFamily.WordsOf(this);

        internal override ITriggerCondition Bind(ICard source, Player builtFor)
        {
            // CR 601.2i: the typed event handler records the current cast before the trigger manager reads it.
            // The turn's cast record keeps each spell's types as cast, including spells that have left the stack.
            Func<Player, bool>? atOrdinal = Nth is not { } nth ? null
                : IsInstantOrSorcery ? caster => caster.Game?.Services.TurnState.InstantOrSorcerySpellsCastByPlayer(caster) == nth
                : IsNoncreature ? caster => caster.Game?.Services.TurnState.NoncreatureSpellsCastByPlayer(caster) == nth
                : caster => caster.Game?.Services.TurnState.SpellsCastByPlayer(caster) == nth;
            return Who switch
            {
                TriggerPlayer.You => Triggers.OnYouCastSpell(builtFor, Spell, atOrdinal, TargetsAtCast, ManaValue),
                TriggerPlayer.AnOpponent => Triggers.OnOpponentCastSpell(builtFor, Spell, atOrdinal, TargetsAtCast, ManaValue),
                _ => Triggers.OnSpellCast(Spell, atOrdinal, TargetsAtCast, ManaValue),
            };
        }
    }

    /// <summary>CR 601.2a, 603.2. A spell its source's controller actually cast from their hand.</summary>
    public sealed record SpellCastFromHand : TriggerDef
    {
        internal override string Words => "you cast a spell from your hand";

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new EventTriggerCondition<SpellCastEvent>((cast, ability) => cast.FromHand
                && ReferenceEquals(cast.Spell.Controller, Triggers.You(ability, builtFor)));
    }

    /// <summary>The source or a permanent you control becomes a target (CR 115.7, 603.2c, 707.10c).</summary>
    public sealed record BecomesTarget(ObjectFilter What, string? PrintedReference = null, TriggerPlayer Who = TriggerPlayer.AnOpponent,
        bool SpellOnly = false, bool FirstEachTurn = false) : TriggerDef
    {
        public bool SaysWhen { get; init; }
        public bool EnchantedCreature { get; init; }

        internal override string? PrintedSourceReference => PrintedReference;
        internal override Referent Referent => EnchantedCreature ? Referent.TriggeringPermanent
            : PrintedReference is null ? Referent.TriggeringPlayer : Referent.Source;

        internal override string Words => CardText.Families.BecomesTargetTriggerFamily.WordsOf(this);

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new PermanentsBecomeTargetsCondition(What, builtFor, PrintedReference is not null, Who, SpellOnly,
                FirstEachTurn, EnchantedCreature);
    }

    // CR 102.1, 603.2. A step of every player's turn names the player whose turn it is, for any instruction to read.
    private static bool Begins(StepStartedEvent e, ITriggeredAbility ability, StepStateType step)
    {
        if (e.StepType != step) return false;
        if (ability is TriggeredAbility firing) firing.SetTriggeringPlayer(e.Player);
        return true;
    }

    /// <summary>The beginning of combat on any active player's turn (CR 507.2, 603.2).</summary>
    public sealed record EachCombat : TriggerDef
    {
        private static readonly ITriggerCondition Condition =
            new EventTriggerCondition<StepStartedEvent>(static (e, ability) => Begins(e, ability, StepStateType.BeginningOfCombat));

        internal override Referent Referent => Referent.TriggeringPlayer;
        internal override string Words => "beginning of each combat";
        internal override ITriggerCondition Bind(ICard source, Player builtFor) => Condition;
    }

    /// <summary>The beginning of upkeep on any active player's turn (CR 503.1a, 603.2).</summary>
    public sealed record EachUpkeep(bool NamesEachPlayer = false) : TriggerDef
    {
        private static readonly ITriggerCondition Condition =
            new EventTriggerCondition<StepStartedEvent>(static (e, ability) => Begins(e, ability, StepStateType.Upkeep));

        internal override Referent Referent => Referent.TriggeringPlayer;
        internal override string Words => NamesEachPlayer ? "beginning of each player's upkeep" : "beginning of each upkeep";
        internal override ITriggerCondition Bind(ICard source, Player builtFor) => Condition;
    }

    /// <summary>"At the beginning of [step] on your turn" (CR 503.1a, 507.2, 603.2).</summary>
    public sealed record YourStep(StepStateType Step) : TriggerDef
    {
        internal override string Words => $"beginning of your {Step}";

        internal override ITriggerCondition Bind(ICard source, Player builtFor) => Step == StepStateType.PostCombatMain
            ? Triggers.OnSecondMainBegin(builtFor) : Triggers.OnStepBegin(builtFor, Step);
    }

    /// <summary>CR 505.1, 505.1a. One firing for each main phase the controller begins.</summary>
    internal sealed record YourMainPhase : TriggerDef
    {
        internal override string Words => "beginning of each of your main phases";

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new EventTriggerCondition<Events.StepStartedEvent>((step, ability) =>
                step.StepType is StepStateType.PreCombatMain or StepStateType.PostCombatMain
                && ReferenceEquals(step.Player, Triggers.You(ability, builtFor)));
    }
}

/// <summary>
/// "When/Whenever/At [event], [effect]" (CR 603.1), with its targets chosen as it is put on the
/// stack (CR 603.3d). The one frame of a definition card's triggered ability.
/// </summary>
public sealed record TriggeredAbilityDef : FrameDef
{
    public TriggeredAbilityDef(TriggerDef when, EffectDef effect, Seq<TargetSpec> targets = default)
    {
        ArgumentNullException.ThrowIfNull(when);
        ArgumentNullException.ThrowIfNull(effect);
        if (effect is EffectDef.CounterTriggeringCast { TargetingSpell: true }
            && when is not TriggerDef.BecomesTarget { SpellOnly: true })
            throw new ArgumentException("Naming the targeting spell requires a trigger that watches its targets.", nameof(when));
        if (effect.NamesTriggeringCast && !when.NamesExactCast)
            throw new ArgumentException("Naming the triggering spell requires a trigger that names the cast.", nameof(when));
        if (when is TriggerDef.SpellCast { TargetsAtCast: TriggerDef.SpellCast.AnnouncedTargetTest.OneOrMoreWithCount }
            && (TriggerProduct.AmountNeeds(effect, targets) & TriggerOffer.SpellManaValueAmount) == TriggerOffer.SpellManaValueAmount)
            throw new ArgumentException("A cast trigger cannot capture both its target count and its mana value.", nameof(when));
        DefinitionTargets.RefuseRuntimeBound(targets, effect);
        When = when;
        Targets = targets;
        Effect = effect;
        NamesGranter = Affected.Granter.IsNamedBy(effect);
    }

    public TriggerDef When { get; }

    // CR 614.12c, 607.2m. Once fired, a linked trigger resolves independently of
    // the source's choice or abilities (CR 113.7a).
    internal EntryAnchor? RequiredAnchor { get; init; }

    // The generator alone replaces it, to mark an exile as linked (ExileLinkage); the checks above do not ask that.
    public EffectDef Effect
    {
        get => _effect;
        internal init
        {
            ArgumentNullException.ThrowIfNull(value);
            var needs = value.EventAmountNeeds;
            ReadsTriggeringCastTypes = (needs & TriggerOffer.CastSpellTypes) != 0;
            if (ReadsTriggeringCastTypes && When is not TriggerDef.SpellCast)
                throw new ArgumentException("The triggering spell's card types require a cast trigger.", nameof(value));
            if ((needs & TriggerOffer.CastManaSpent) != 0 && When is not
                (TriggerDef.SpellCast or TriggerDef.SpellCastFromHand or TriggerDef.SpellCastOfChosenCreatureType))
                throw new ArgumentException("The mana spent on the triggering spell requires a cast trigger.", nameof(value));
            ReadsTriggeringCastManaSpent = (needs & TriggerOffer.CastManaSpent) != 0
                || _if is ConditionDef.NoManaSpentOnTriggeringSpell;
            _effect = value;
        }
    }

    private readonly EffectDef _effect = null!;

    [DefinitionDerived("The cast mana requirement comes from the instruction or intervening condition.")]
    internal bool ReadsTriggeringCastManaSpent { get; private init; }
    [DefinitionDerived("The Effect initializer projects the cast type requirement from the instruction.")]
    internal bool ReadsTriggeringCastTypes { get; private init; }

    /// <summary>Whether the effect names the object that granted the ability (CR 201.5a). Only a static ability's grant
    /// can give that object, so no card can print such a frame.</summary>
    [DefinitionDerived("The constructor checks whether the effect names the granter.")]
    internal bool NamesGranter { get; }

    public Seq<TargetSpec> Targets { get; }

    internal bool HasLiveAttackReturn => this is
    {
        If: null, When: TriggerDef.AttacksSelf { While: null },
        Effect: EffectDef.ReturnFromGraveyard { Who: Affected.Target, To: ReturnTo.Battlefield },
        Targets: [{ Filter: GraveyardManaValueSelector
            { Maximum: QuantityDef.SourcePower or QuantityDef.ModifiedCreatures } }],
    };

    /// <summary>Choose one mode that this ability of this object has not already chosen this turn
    /// (CR 400.7, 603.3c, 700.2b).</summary>
    public bool EachModeOncePerTurn { get; init; }

    /// <summary>Count at most one firing of this ability of this object on each turn (CR 400.7, 603.2).</summary>
    public bool OnceEachTurn { get; init; }

    internal int TargetRequestCount => Effect is EffectDef.Modal modal
        ? modal.Modes.Sum(mode => mode.Targets.Count) : Targets.Count;

    internal Game.DamageDivisionSpec? DamageDivision => (Effect as EffectDef.DivideDamage)?.Division;

    /// <summary>The standing registration zone (CR 113.6, 113.6m). Self-cycling matches its discard's destination
    /// directly (CR 702.29c).</summary>
    public ZoneType FunctionsIn { get; init; } = ZoneType.Battlefield;

    /// <summary>The ability word or flavor word printed before a dash, kept only to print the line back: it has no rules
    /// meaning (CR 207.2c, 207.2d), and an ability word's condition is printed in the line.</summary>
    public string? Word { get; init; }

    /// <summary>The intervening "if" (CR 603.4): "When [event], if [condition], [effect]". The ability triggers only if it holds as
    /// the event happens, and does nothing on resolution if it no longer does. One slot of the frame, asked through the one
    /// engine check (<see cref="TriggeredAbility.InterveningIf"/>); an "if" later in the effect is not this one (CR 608.2c).</summary>
    public ConditionDef? If
    {
        get => _if;
        init
        {
            if (value is ConditionDef.TreasureManaSpentOnTriggeringSpell or ConditionDef.NoManaSpentOnTriggeringSpell
                && When is not (TriggerDef.SpellCast or TriggerDef.SpellCastFromHand))
                throw new ArgumentException("The mana spent on the triggering spell requires a cast trigger.", nameof(value));
            _if = value;
            ReadsTriggeringCastManaSpent = (Effect.EventAmountNeeds & TriggerOffer.CastManaSpent) != 0
                || value is ConditionDef.NoManaSpentOnTriggeringSpell;
        }
    }

    private readonly ConditionDef? _if;

    /// <summary>The controller can choose to perform the instruction as the trigger resolves (CR 603.5).</summary>
    public bool Optional { get; init; }

    internal EffectDef.PutCounters? OptionalCastCounters => this is
        {
            Optional: true, When: TriggerDef.SpellCast { Spell: null, ManaValue: null }, Word: null, If: null, Targets.Count: 0,
            Effect: EffectDef.PutCounters { Who: Affected.ThisObject { PrintedReference: "this creature" }, Count: 1 } put,
        } && put.Counter == CounterType.PlusOnePlusOne ? put : null;

    internal bool CanOfferOptionalDraw => Effect is EffectDef.Draw { Count: QuantityDef.Fixed { Value: 1 } } && Targets.Count == 0;

    /// <summary>"You may have it fight ...": an optional fight whose two fighters the effect names (CR 603.5, 701.14).</summary>
    internal INamedFight? OptionalFight =>
        Optional && Effect is INamedFight fight && fight.OfferedBy(this) ? fight : null;

    internal EffectDef.BecomeCopyOfTriggeringPermanent? OptionalEntryCopy => this is
        {
            Optional: true, When: TriggerDef.ObjectEnters { OneOrMore: false }, Targets.Count: 0,
            Effect: EffectDef.BecomeCopyOfTriggeringPermanent copy,
        } ? copy : null;

    internal override IEnumerable<LinkDef> Reads => When.Links.Concat(Effect.Links);

    internal bool NamesTriggeringCast => Effect.NamesTriggeringCast;

    /// <summary>"[When], this creature gets +P/+T until end of turn": fixed amounts, no targets, and
    /// only the object the ability triggered from (CR 400.7, 611.2c, 613.4c, 514.2).</summary>
    internal static TriggeredAbilityDef SelfPump(TriggerDef when, int power, int toughness) => new(when,
        new EffectDef.ModifyPt(new Affected.ThisObject(), new QuantityDef.Fixed(power),
            new QuantityDef.Fixed(toughness), DurationDef.UntilEndOfTurn));

    // A Class section's cast and enter triggers (CR 717.3). A record with anything more than these words has no spelling.
    internal override string? SourceIn(CardText.DefinitionSourceWriter writer)
    {
        if (When is TriggerDef.YourStep) return TriggeredLineFamily.SourceOf(this, writer);
        var trigger = When switch
        {
            TriggerDef.EntersSelf { PrintedReference: { } self, Untapped: false } => $"new TriggerDef.EntersSelf({writer.Self(self)})",
            TriggerDef.SpellCast { Who: TriggerPlayer.You, Spell: null, Nth: null, ManaValue: null,
                TargetsAtCast: TriggerDef.SpellCast.AnnouncedTargetTest.None } =>
                writer.Using("Majik.Core.Definitions", "new TriggerDef.SpellCast(TriggerPlayer.You, null)"),
            _ => null,
        };
        var condition = If is null ? "" : writer.Condition(If) is { } spelled ? $" {{ If = {spelled} }}" : null;
        return trigger is not null && condition is not null && Targets.Count == 0
            && this with { SourceParagraph = null } == new TriggeredAbilityDef(When, Effect) { If = If }
            && Effect.SourceIn(writer) is { } effect
            ? $"new TriggeredAbilityDef({trigger}, {effect}){condition}"
            : null;
    }

    internal override string? TokenAbilitySourceIn(CardText.DefinitionSourceWriter writer) =>
        TriggeredLineFamily.SourceOf(this, writer);

    internal override void Materialize(FrameBuildContext context)
    {
        if (When is TriggerDef.Reflexive)
            throw new InvalidOperationException("A resolving instruction creates a reflexive firing (CR 603.12).");
        if (Effect is EffectDef.MayPay { Form: EffectDef.PaymentForm.Echo })
            context.AddMarker(new KeywordAbility("Echo", context.Card, context.Owner));
        context.Add(Build(context.Card, context.Owner));
    }

    /// <summary>The ability this frame gives <paramref name="card"/>, built for
    /// <paramref name="builtFor"/>: what <see cref="Materialize"/> adds, and what a card factory
    /// that still builds its own card adds (#5964).</summary>
    internal TriggeredAbility Build(ICard card, Player builtFor) => Build(card, builtFor, restored: null);

    /// <summary>
    /// As <see cref="Build(ICard, Player)"/>. With <paramref name="restored"/>, the ability is the firing a
    /// copy of the game carries (#6048): it takes the identity that firing had and none from the copy's own
    /// id sequence, replay slots or clock. The frame is the whole of the ability, so the one built over the
    /// copy's bearer is the one the live game built (CR 113.7a, 603.3a); its program is this frame.
    /// </summary>
    internal TriggeredAbility Build(ICard card, Player builtFor, TriggerIdentity? restored, TriggerProgram.FrameProgram? carriedProgram = null,
        ObjectRef? granter = null, (TriggerProgram.TurnScopedProgram Program, DelayedObjectOperands Operands)? delayed = null)
    {
        var effect = Effect;
        if (If is ConditionDef.EchoAcquisition && builtFor.Game is { } game) game.TracksUpkeepControl = true;
        granter ??= carriedProgram?.Granter;
        if (NamesGranter && granter is null)
            throw new InvalidOperationException(
                $"{card.Name}: only an ability a static ability grants can name its granter (CR 201.5a).");
        if (EachModeOncePerTurn && (effect is not EffectDef.Modal || card is not Card))
            throw new InvalidOperationException("Per-turn mode choices require a typed choose-one ability of a card.");
        var targetRequests = Targets.Select(spec => TargetRequest.For(spec, effect)).ToList();
        var modeRequest = effect is EffectDef.Modal modal ? BindModes(modal, targetRequests) : null;
        OptionalTriggerPrompt? prompt = null;
        if (Optional)
        {
            var restoredPrompt = carriedProgram?.Optional ?? delayed?.Program.Optional;
            if (OptionalCastCounters is { } put)
                prompt = restoredPrompt ?? new OptionalTriggerPrompt($"{card.Name}: put a +1/+1 counter on this creature?", put.Intent);
            else if (CanOfferOptionalDraw)
                prompt = restoredPrompt ?? CardData.OptionalTriggerBinder.PromptForEffect(card.Name, "draw a card");
            else if (effect is EffectDef.Draw { Count: QuantityDef.TriggeringCombatDamage or QuantityDef.TriggeringCastTargetCount
                or QuantityDef.TriggeringEventAmount })
                prompt = restoredPrompt ?? CardData.OptionalTriggerBinder.PromptForEffect(card.Name, "draw that many cards");
            else if (OptionalFight is { } fight)
                prompt = restoredPrompt ?? new OptionalTriggerPrompt(fight.Question, Cards.BotIntent.Removal);
            else if (OptionalEntryCopy is { } copy)
                prompt = restoredPrompt
                    ?? new OptionalTriggerPrompt($"Have {card.Name} become a copy of that permanent?", copy.Intent);
            else if (effect.OptionalQuestion(Targets) is { } question)
                prompt = restoredPrompt ?? new OptionalTriggerPrompt($"{card.Name}: {question}?", effect.Intent);
            else
                throw new InvalidOperationException("This frame cannot offer its optional instruction.");
        }
        var description = $"{card.Name}: {carriedProgram?.Keyword ?? When.Words}";
        if (effect is EffectDef.GivePromisedCardGift)
            description = $"{card.Name}: {PermanentCardGiftDef.GiftKeyword}";
        else if (effect is EffectDef.ConniveSelf connive)
            description += connive.Amount == 1 ? ", this creature connives" : $", this creature connives {connive.Amount}";
        else if (effect is EffectDef.ExploreTriggeringPermanent { Who: Affected.ThisObject } explore)
            description += explore.Count == 1 ? ", it explores" : $", it explores {explore.Count} times";
        else if (effect is EffectDef.KeywordAction action)
            description += $", {action.WordsOnTheStack(Targets)}";
        else if (When is TriggerDef.SpellCast or TriggerDef.EntersOrWatched { Watched: TriggerDef.SpellCast }
            or TriggerDef.BecomesTarget { SpellOnly: true } && CastInstructionOnStack() is { } instruction)
            description += $", {instruction}";
        else if (If is ConditionDef.GiftWasPromised && effect is EffectDef.Destroy && Targets.Count == 1)
            description += $", destroy {Targets[0].Description}";
        // #5964 — a landfall self-pump says what it does: it has no target and no linked choice (CR 603.3).
        if (When is TriggerDef.ObjectEnters { IsLandfall: true } && Targets.Count == 0
            && effect is EffectDef.ModifyPt
            {
                Who: Affected.ThisObject, Power: QuantityDef.Fixed power, Toughness: QuantityDef.Fixed toughness,
            } pump && pump.Duration == DurationDef.UntilEndOfTurn)
            description += $", it gets {power.Value:+#;-#;+0}/{toughness.Value:+#;-#;+0} until end of turn";
        // CR 113.3c, 608.2h: "that many" of the event is said beside it, so both players see what waits.
        if (effect.EventAmountWords is { } counted) description += $", {counted}";

        var condition = When.Bind(card, builtFor);
        if (RequiredAnchor is { } anchor) condition = new LinkedAnchorCondition(anchor, condition);
        var body = new Effect(description, resolution => effect.Resolve(new EffectContext(resolution, card)));
        if (delayed is { } registration)
            return new RepeatingDelayedTriggeredAbility(restored, registration.Operands, builtFor, condition, [body],
                targetRequests, prompt, If?.BindTriggerCheck())
            {
                Program = registration.Program with { Prompt = prompt },
                ReadsCastSpellPower = When is TriggerDef.SpellCast && effect.ReadsCastSpellPower,
            };

        var trigger = new TriggeredAbility(
            source: card, controller: builtFor, condition: condition,
            targets: null,
            effects: [body],
            interveningIf: null,
            activeZones: When is TriggerDef.SelfCycles ? [] : [FunctionsIn],
            targetRequests: targetRequests,
            activeWhen: null, modeRequest: modeRequest, damageDivision: DamageDivision, optionalPrompt: prompt,
            interveningIfFor: If?.BindTriggerCheck(),
            targetRequestsFor: null, restored: restored)
        {
            IsReflexive = When is TriggerDef.Reflexive,
            ReadsCastSpellPower = When is TriggerDef.SpellCast && effect.ReadsCastSpellPower,
            OnceEachTurnLine = OnceEachTurn
                ? Grammar.Engine.Start().Render(NodeKind.Ability, this with { OnceEachTurn = false })
                : null,
            // CR 702.1. The keyword supplied the ability.
            KeywordName = carriedProgram?.Keyword ?? effect.TriggerKeyword,
        };
        trigger.Program = carriedProgram ?? (EachModeOncePerTurn
            ? new TriggerProgram.ModeHistoryFrameProgram(this, trigger.Id, modeRequest!.Modes.Count) { Granter = granter }
            : TriggerProgram.OfFrame(this, prompt, granter));
        return trigger;
    }

    // CR 113.3c, 603.1, 603.4, 603.5. Keep the instruction beside the cast event, including any
    // intervening condition. The question's words describe the action without asking it early.
    private string? CastInstructionOnStack()
    {
        var words = Effect.CastInstructionOnStack(Targets);
        if (words is null) return null;
        if (Optional) words = "you may " + words;
        if (If is null) return words;
        return If is ConditionDef.NoManaSpentOnTriggeringSpell ? "if no mana was spent to cast it, " + words : null;
    }

    // CR 603.3c, 700.2b: the existing announcement asks for the selected mode before the trigger is stacked.
    private ModeRequest BindModes(EffectDef.Modal modal, List<TargetRequest> requests)
    {
        if (Targets.Count != 0 || Optional || !CanBindModes(modal))
            throw new InvalidOperationException("A typed modal trigger requires independent mode-local targets.");

        for (var index = 0; index < modal.Modes.Count; index++)
        {
            var mode = modal.Modes[index];
            foreach (var target in mode.Targets)
                requests.Add((TargetRequest.For(target, mode.Effect.Intent, printedMinTargets: target.Min, modeIndex: index)
                    with { Effect = mode.Effect }).WithCountedDamagePrompt(target));
        }

        return new ModeRequest([.. modal.Modes.Select(mode => mode.Text)], modal.Min, modal.Max,
            ModeIntents: [.. modal.Modes.Select(mode => mode.Effect.Intent)]);
    }

    internal static bool CanBindModes(EffectDef.Modal modal) => modal.Limit is null
        && !modal.Modes.Any(mode => mode.Effect.ContainsModalChoice || mode.Effect.ReadsCastSpellPower
            || mode.Effect is EffectDef.DivideDamage || mode.Targets.Any(target =>
                target.Rules is { DistinctFromRequest: not null } or { ControlledByRequest: not null }));

    private sealed class LinkedAnchorCondition(EntryAnchor anchor, ITriggerCondition inner) : ICopiableRulesTrigger
    {
        public Type EventType => inner.EventType;
        ZoneTriggerTiming ITriggerCondition.ZoneTiming => inner.ZoneTiming;
        ZoneTriggerTiming ITriggerCondition.TimingFor(GameEvent occurrence) => inner.TimingFor(occurrence);

        public bool Matches(GameEvent occurrence, ITriggeredAbility ability) =>
            ability is TriggeredAbility { Source: Card source } firing
            && source.ChoicesMade?.AnchorWord is { } choice
            && choice.CopyEffect == firing.CopyEffect && choice.Word == anchor
            && inner.Matches(occurrence, ability);
    }
}
