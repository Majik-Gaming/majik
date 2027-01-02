using Majik.Core.Layers;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;

using Majik.Core.Abilities;
using Majik.Core.Cards;

namespace Majik.Core.Definitions;

/// <summary>
/// One instruction of a spell or ability, as the printed words say it. The
/// behaviour is a member of the record, as in every closed data hierarchy of the
/// engine (<see cref="Layers.Quantity.Evaluate"/>, <see cref="Targeting.Selector.Select"/>):
/// the compiler holds each leaf to exactly one, and no file lists them. An effect
/// reads the game only through its <see cref="EffectContext"/> and changes it only
/// through the action API (<c>Fx</c> and the effect constructors).
/// </summary>
public abstract partial record EffectDef : IDefinitionData
{
    // CR 601.2h. A spell instruction can care how its mana was paid.
    internal virtual Payments.PaymentPreference? PaymentWish => null;

    /// <summary>Whether the instruction can perform the same action that caused the ability to trigger (CR 603.2).</summary>
    internal virtual bool CausesWatchedAction(TriggerDef.ActionCompleted trigger) =>
        InnerEffects.Any(inner => inner.CausesWatchedAction(trigger));

    /// <summary>The instructions this one can follow, directly or in an ability it creates. A question about the whole
    /// instruction walks these; an instruction that holds another overrides it.</summary>
    internal virtual IEnumerable<EffectDef> InnerEffects => [];

    /// <summary>Whether this instruction, untargeted, only uses what is already there and finds nothing worth choosing.
    /// The bots hold a spell that would do only that (CR 701.34a, 701.36a).</summary>
    internal virtual bool ActsOnNothing(Cards.ICard source, Game.GameContext game) => false;

    private static IEnumerable<EffectDef> Present(params EffectDef?[] inner) => inner.OfType<EffectDef>();

    private protected EffectDef() { }

    /// <summary>"Gets +p/+t until end of turn."</summary>
    public static EffectDef Pump(Affected who, QuantityDef power, QuantityDef toughness) =>
        new ModifyPt(who, power, toughness, Layers.DurationDef.UntilEndOfTurn);

    /// <summary>"Gains [keywords] until end of turn", in the order given.</summary>
    public static EffectDef Grant(Affected who, params string[] keywords) =>
        new GrantKeywords(who, new Seq<AbilityDef.Keyword>(keywords.Select(name => new AbilityDef.Keyword(name))),
            Layers.DurationDef.UntilEndOfTurn);

    /// <summary>Do what the instruction says, as it resolves.</summary>
    internal abstract ValueTask Resolve(EffectContext context);

    /// <summary>The links this reads (CR 607.2d).</summary>
    internal virtual IEnumerable<LinkDef> Links => [];

    /// <summary>CR 607.2a: this effect with every exile it makes recorded, or not, for a face whose other line reads them
    /// (<see cref="CardText.ExileLinkage"/>); null for an effect that exiles nothing that way.</summary>
    internal virtual EffectDef? WithExileRecorded(bool recorded) => null;

    /// <summary>Whether this effect records what it exiles (CR 607.2a).</summary>
    internal virtual bool RecordsExile => false;

    /// <summary>Whether this instruction exiles cards named by the target requirement in this slot (CR 115.1).</summary>
    internal virtual bool ExilesGraveyardTarget(int slot) => false;

    /// <summary>Whether this effect reads the cards the other line of its face exiled (CR 607.2a).</summary>
    internal virtual bool ReadsExiled => false;

    /// <summary>What this instruction of a becomes-the-target trigger does to whoever aims at <paramref name="aimed"/>
    /// (CR 603.2). <paramref name="itself"/>: what is aimed at is the watcher. <paramref name="side"/> is 1 when the watcher is
    /// the aiming player's side and -1 when it is opposed.</summary>
    internal virtual Players.Agents.BotPolicies.AimPrice PriceOfAim(object aimed, bool itself, bool optional, int side) => default;

    // "That creature" is what was aimed at; "this creature" is only when the watcher was.
    private protected static bool Names(Affected who, bool itself) =>
        who is Affected.TriggeringPermanent || itself && who is Affected.ThisObject;

    /// <summary>What the bot is told the instruction is for, when it is asked to choose its target.</summary>
    internal virtual Cards.BotIntent Intent => Cards.BotIntent.None;

    /// <summary>A public board valuation for this instruction, shared by the bots.</summary>
    internal virtual bool HasInstructionValue => false;

    /// <summary>What this immediate benefit is worth when it would cost a permanent returned to hand (CR 118.12).</summary>
    internal virtual int WorthReturningPermanent(Players.Player payer, Permanent source) => 0;

    /// <summary>Fixed life loss or damage this instruction directs at its controller (CR 109.5, 119.2, 120.3a).</summary>
    internal virtual int ControllerLifeThreat => 0;
    internal virtual Players.Agents.AttachedHostActionWorth.Action? HostAction => null;
    internal virtual bool TakesHostAction(Players.Agents.AttachedHostActionWorth.Action action) => HostAction == action;
    internal virtual bool GoadsTarget(int slot) => false;

    internal virtual int? InstructionTargetValue(Game.GameContext game, object candidate) => null;
    internal virtual bool? PrefersTiedTarget(Players.Player proposed, Players.Player current, int value) => null;
    internal virtual int InstructionValue(Game.GameContext game, ICard source, Func<Permanent, bool>? givesUp) => 0;
    internal virtual int UntargetedInstructionValue(Game.GameContext game, ICard source) =>
        HasInstructionValue ? InstructionValue(game, source, null)
            : Players.Agents.SequenceWorth.Untargeted(this, game, source);

    internal virtual int ActivationInstructionValue(Game.GameContext game, ICard source, ActivatedAbility activation,
        Func<Permanent, bool>? givesUp) => InstructionValue(game, source, givesUp);

    /// <summary>Value of this instruction from one hit that its source survives (CR 603.2c).</summary>
    internal virtual double SurvivingSourceDamageReward(Players.Player controller) => 0;

    /// <summary>What a watcher's instruction is worth to the attacking player, from public knowledge. Zero counts as nothing:
    /// <c>CombatForecastInstructionGuardTests</c> names every instruction that leaves it so.</summary>
    internal virtual int AttackInstructionValue(in Players.Agents.AttackInstructionWorth worth) => 0;

    /// <summary>The value of tokens this source creates when declared as an attacker (CR 508.3a).</summary>
    internal virtual int SelfAttackBatchValue(Permanent source, Players.Player controller) => 0;

    /// <summary>A creature this attack instruction makes available again to block (CR 509.1a, 701.26b).</summary>
    internal virtual Cards.Permanent? AttackInstructionUntaps(Cards.Permanent source, Cards.Permanent? attacker) => null;

    internal virtual int WatchedDamageInstructionValue(in Players.Agents.AttackInstructionWorth worth, int damage) =>
        AttackInstructionValue(worth);

    /// <summary>The life this takes from the controller of a permanent when its Aura sees it become tapped (CR 603.2e).</summary>
    internal virtual int LifeTakenFromTappedHostsController => 0;

    /// <summary>A size change whose amount a bot can project from a block declaration.</summary>
    internal virtual (ModifyPt Pump, QuantityDef.Scaled? Count)? BlockSizeProjection() => null;

    /// <summary>The public value of this instruction when it watches a permanent leave (CR 603.6c, 603.10a).</summary>
    internal virtual void ProjectDepartureWorth(ref Players.Agents.DepartureWatchValue worth,
        in Players.Agents.DepartureForecast departure) { }

    internal virtual int? CombatHitTargetValue(object target, Players.Player controller) => null;

    internal virtual int WatchedDamageTargetValue(object target, in Players.Agents.WatchedDamageTargetWorth worth) =>
        CombatHitTargetValue(target, worth.Game.Self) ?? 0;

    internal virtual void ProjectSequenceWorth(ref Players.Agents.SequenceWorth worth) { }

    /// <summary>The public value of this instruction's nondraw results, measured against one card for
    /// <see cref="Players.Agents.DrawReplacementJudge"/>. Draws are counted separately (CR 121.6).</summary>
    internal virtual double DrawReplacementValue
    {
        get
        {
            var intent = Intent;
            if (intent.HasAny(BotIntent.CheatIntoPlay)) return 1.5;
            if (intent.HasAny(BotIntent.CardAdvantage | BotIntent.Tutor | BotIntent.Reanimate | BotIntent.Token)) return 1;
            if (intent.HasAny(BotIntent.Heal | BotIntent.Buff | BotIntent.Ramp)) return 0.25;
            return 0;
        }
    }

    /// <summary>The players a dependent verb of the same sentence can inherit (CR 608.2c).</summary>
    internal virtual Drawers? JoinedPlayerSubject => null;

    /// <summary>The keyword whose definition supplies this triggered ability (CR 702.1).</summary>
    internal virtual string? TriggerKeyword => null;

    /// <summary>The single object a following sentence may name by "it" (CR 608.2c), if established by this instruction.</summary>
    internal virtual Referent NextReferent => Referent.None;

    /// <summary>The group of permanents the instruction takes off the battlefield, picked as it resolves; null for an
    /// instruction that takes none.</summary>
    internal virtual Affected.Each? Removes => null;

    /// <summary>Whether this instruction moves the named permanent off the battlefield without destroying it (CR 400.7).</summary>
    internal virtual bool MovesTargetOffBattlefield(int slot) => false;

    /// <summary>The cards this instruction can move out of a graveyard (CR 400.7).</summary>
    internal virtual ReturnFromGraveyard? AsGraveyardReturn() => null;

    /// <summary>Whether a spell of this instruction, cast now, would change anything (#4318): a sweep has something in its
    /// group, for the X that would be announced. Null for an instruction that does not say.</summary>
    internal virtual Func<Game.SpellEmptinessProbe, bool>? WouldChangeSpell =>
        Removes is { } group ? probe => group.PicksAny(probe.Caster, probe.X ?? 0) : null;

    /// <summary>The take from outside the game (CR 400.11b) a spell of this instruction makes, when nothing else it does
    /// is of use to its caster; null for any other instruction.</summary>
    internal virtual Majik.Core.Effects.WishTutorEffect? OnlyTakesFromOutside => null;

    /// <summary>Whether the instruction is of no use to its caster by itself: it exiles the spell or takes the caster's
    /// life.</summary>
    internal virtual bool IsOnlyARider => false;

    /// <summary>Whether the instruction reads the announced X (CR 107.3a), so the cast of its spell must announce one.</summary>
    internal virtual bool ReadsAnnouncedX => Removes?.ManaValue?.Value == QuantityDef.AnnouncedX;

    /// <summary>A single token batch with an announced or resolution-counted amount (CR 107.3, 608.2h).</summary>
    internal virtual bool IsVariableTokenBatch => false;

    internal virtual bool IsTargetPlayerTokenInstruction => false;

    internal virtual QuantityDef? TargetTokenQuantity => null;

    // CR 608.2h: a joined clause can bind a token count before losing access to the named target.
    internal virtual EffectDef WithResolvedTokenCount(int value) => this;

    internal virtual double ProjectTokenBatch(Players.Player creator, int value, Cards.Permanent? leaving) => 0;

    /// <summary>The instruction with a new fixed count of those same tokens (CR 608.2c).</summary>
    internal virtual EffectDef? WithFixedTokenCount(QuantityDef.Fixed count, Seq<Targeting.TargetSpec> targets) => null;

    internal virtual bool OnlyMakesAnnouncedTokens => false;
    internal virtual bool MakesAnnouncedTokens => OnlyMakesAnnouncedTokens;
    internal virtual bool HasValueWithoutAnnouncedTokens(Game.GameContext game) => !OnlyMakesAnnouncedTokens;

    /// <summary>Whether this instruction needs the power of the spell whose cast caused its firing (CR 608.2h).</summary>
    internal virtual bool ReadsCastSpellPower => false;

    /// <summary>Whether this instruction reads the colors of the spell whose cast caused its firing, which are kept with
    /// that spell as it leaves the stack (CR 608.2h).</summary>
    internal virtual bool ReadsCastSpellColors => false;

    /// <summary>Whether this instruction names the exact spell whose cast caused its firing, to copy or counter it
    /// (CR 608.2h, 707.10, 701.6a).</summary>
    internal virtual bool NamesTriggeringCast => false;

    /// <summary>The instruction names "that spell or ability" whose choice of targets fired the trigger (CR 603.2, 608.2h).</summary>
    internal virtual bool NamesTargetingEntry => false;

    /// <summary>When adding mana that is lost as the step ends (CR 106.4) is all this would do if it resolved now, the
    /// payloads it could add, one for each color its caster may choose; null otherwise. <paramref name="spell"/> is the
    /// card being looked at.</summary>
    internal virtual IReadOnlyList<ValueObjects.ManaCost>? ManaForThisStep(Players.Player caster, ICard spell,
        IReadOnlyList<Players.Player> players) => null;

    /// <summary>The source form for an instruction whose frame supplies the triggering cast (CR 603.2).</summary>
    internal virtual string? SourceInCastTrigger(DefinitionSourceWriter writer) => null;

    /// <summary>What the triggering event must supply when this instruction reads its amount (CR 608.2h). An instruction
    /// that holds a number or another instruction says what that part needs (<c>EventAmountNeedsGuardTests</c>).</summary>
    internal virtual TriggerOffer EventAmountNeeds => Removes?.ManaValue?.Value.EventAmountOffer ?? TriggerOffer.None;

    /// <summary>The printed instruction when it uses "that many" of this firing's own event (CR 608.2h), shown beside the
    /// event while the ability waits; null for every other instruction.</summary>
    internal virtual string? EventAmountWords => null;

    /// <summary>The number of cards or life this instruction gives to or takes from its controller or each of their
    /// opponents; null for any other instruction.</summary>
    internal virtual QuantityDef? PlayerAmount => null;

    internal virtual QuantityDef? LifeQuantity => null;
    internal virtual TriggerOffer LifeRecipientNeeds => TriggerOffer.None;

    // A joined instruction fixes the amount before it switches to the recipient's context (CR 608.2h).
    internal virtual EffectDef WithFixedLifeQuantity(int value) => this;

    /// <summary>Whether the instruction needs a mode chosen at announcement (CR 700.2).</summary>
    internal virtual bool ContainsModalChoice => InnerEffects.Any(static inner => inner.ContainsModalChoice);

    /// <summary>A known effect on a target or group, as seen by the recipient's controller. <c>Destroys</c>: an indestructible
    /// one stays (CR 702.12b). <c>Returns</c>: its owner has the card again (CR 400.3). <c>Holds</c>: it stays tapped through
    /// an untap step (CR 502.3), so one that is tapped and stays so anyway is not changed.</summary>
    public readonly record struct RecipientChange(Affected Who, bool Helps, bool Temporary, int? Damage = 0, int Shrink = 0,
        bool? LeavesTapped = null, bool Destroys = false, bool Returns = false, bool Holds = false,
        bool OffersControllerAFreeSpell = false, bool CantBePrevented = false, bool AddsShield = false);

    /// <summary>Describes the effect for bot scoring without adding a field to the rules definition.</summary>
    public virtual RecipientChange? DescribeRecipientChange() => null;

    /// <summary>Whether the instruction, or one inside it, puts counters that help on each of the several targets of
    /// <paramref name="slot"/> (CR 122.6). Another slot of the same instruction may be harmed.</summary>
    internal virtual bool HelpsEachWithCounters(int slot) => false;

    /// <summary>The target slot this instruction takes control of until cleanup before any riders (CR 608.2c, 514.2).</summary>
    public virtual int? DescribeBorrowedTarget() => null;

    /// <summary>What paying buys for the recipients already chosen (CR 603.3d, 608.2b).</summary>
    internal virtual RecipientChange? DescribePaymentBenefit() => DescribeRecipientChange();

    /// <summary>The value this effect buys with the selected permanent (CR 118.12), or null to use its recipients.</summary>
    internal virtual int? ResolutionSacrificeValue(EffectContext context, Permanent fodder) => null;

    /// <summary>A reward this instruction can value directly in a resolution payment (CR 118.12).</summary>
    internal virtual int? ResolutionTradeValue(EffectContext context) => null;

    /// <summary>What the spell buys for a bot weighing a required extra payment (CR 118.8).</summary>
    internal virtual int? CastPaymentValue(Game.GameContext game, ICard card, Game.SpellDefinition spell) => null;

    /// <summary>What doing this is worth to a bot choosing a mode (<see cref="Players.Agents.ModeJudge"/>).</summary>
    internal virtual double ModeWorth(Players.Agents.ModeJudge.View view) => view.Recipients(this) ?? view.Unread;

    /// <summary>The value bought by a kicked permanent's entry, in cards, when the reward can be forecast.</summary>
    internal virtual double? KickedEntryWorth(Game.GameContext game, Permanent entrant) => null;

    internal virtual (CreateTokenCopies Copies, bool Exiles)? DescribeTokenCopies() => null;

    /// <summary>The bot value of a fixed reward for an open combat hit, or zero when the reward is not forecast.</summary>
    internal virtual double OpenHitReward => 0;

    /// <summary>The group this takes off the battlefield, sized by X; null when X sizes none.</summary>
    public virtual XGroup? DescribeXGroup() => null;

    /// <summary>What has to be so before a spell of this instruction is worth casting.</summary>
    public enum CastNeed
    {
        /// <summary>A permanent of another player to act on, or one of the caster's under threat (CR 608.2b).</summary>
        OpposingOrThreatened,
        /// <summary>A permanent of the caster's that something could destroy (CR 701.19a).</summary>
        ThreatenedOwn,
        /// <summary>An attack on the caster, before its combat damage (CR 510.2, 615.1).</summary>
        OpposingAttack,
        /// <summary>Another player's untapped permanent (CR 701.26a).</summary>
        OpposingUntapped,
        /// <summary>A permanent of the caster's under threat, or one with an ability for entering to use again
        /// (CR 400.7, 603.6a).</summary>
        ThreatenedOwnOrEnters,
    }

    /// <summary>The need and whom the instruction names, null where it names no one.</summary>
    public readonly record struct CastMoment(CastNeed Need, Affected? Who);

    /// <summary>When the bot should cast it; null: at any time.</summary>
    public virtual CastMoment? DescribeCastMoment() => null;

    /// <summary>Whether it draws the X announced for the spell (CR 107.3a), which the library must hold (CR 704.5b).</summary>
    public virtual bool DrawsAnnouncedX() => false;

    /// <summary>This as C#, for a generated definition (#6076); null when it has no spelling there.</summary>
    internal virtual string? SourceIn(DefinitionSourceWriter writer) => null;

    /// <summary>What "you may" before this instruction asks as a trigger resolves (CR 603.5), a verb phrase such as "destroy
    /// target artifact"; null for an instruction no trigger offers.</summary>
    internal virtual string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) => null;

    /// <summary>The action shown after a cast event on the stack (CR 113.3c, 603.1), when available.</summary>
    internal virtual string? CastInstructionOnStack(IReadOnlyList<Targeting.TargetSpec> targets) => null;

    /// <summary>The same power, toughness or keyword change about <paramref name="who"/>: only the changes of
    /// <c>TurnChangeRows</c> have it.</summary>
    internal virtual EffectDef ChangeAbout(Affected who) =>
        throw new InvalidOperationException($"{GetType().Name} is not a change of this turn.");

    /// <summary>What this must return to hand or put into a library when it is a permanent's own entry, and how many; null
    /// when it takes nothing it must. A bot holds a cast that would only take the permanent itself back.</summary>
    internal virtual (Targeting.ObjectFilter Filter, int Count)? MustReturn(IReadOnlyList<Targeting.TargetSpec> targets) => null;

    /// <summary>The target this must deal damage to, or null: for bot cast choices of a permanent whose entry does.</summary>
    internal virtual Targeting.TargetSpec? MustDamage(IReadOnlyList<Targeting.TargetSpec> targets) => null;

    /// <summary>The target slot a damage sentence names first, where it is more than one recipient: its first amount's,
    /// or the slot of the player whose permanents it hits.</summary>
    internal virtual int? DamageSentenceSlot => null;

    /// <summary>What casting a spell of this damage would take now, with the X or the colors that earn it, weighed in one
    /// walk of the board (CR 608.2f); null for an effect a bot does not judge this way.</summary>
    internal virtual Players.Agents.SweepForecast.Forecast? ForecastSweep(Game.GameContext game, Cards.ICard source,
        Costs.IAlternativeCost? alternative) => null;

    /// <summary>The damage instruction whose amount is fixed by this effect on resolution (CR 608.2h).</summary>
    internal virtual DealDamage? CountedDamage() => null;

    /// <summary>Whether the instruction can deal damage to a recipient the supplied test recognizes (CR 120.8).</summary>
    internal virtual bool IncludesDamage(Func<DealDamage, bool> includes) => false;

    /// <summary>Whether this instruction registers prevention through cleanup, including as an ordered step.</summary>
    internal virtual bool IncludesTurnDamagePrevention() => false;

    /// <summary>Whether a bot that joins this to a turn-long shield still waits for the damage: this is not worth the shield
    /// on its own.</summary>
    internal virtual bool WaitsForTurnDamage => false;

    /// <summary>The counted damage dealt to the target in <paramref name="slot"/>: this instruction, or one of its ordered steps.</summary>
    internal virtual WhereX? CountedDamageAt(int slot) => null;

    /// <summary>The printed words this names its source by (CR 201.5), or null for none.</summary>
    internal virtual string? SelfWords => null;

    /// <summary>Self-reference in the printed spell line when the rules record does not need to store it (CR 201.5).</summary>
    internal virtual string? SelfWordsIn(string words) => SelfWords;

    /// <summary>Whether a real game of this effect as a Saga chapter proves <c>line.chapter</c> (CR 715.2).</summary>
    internal virtual bool HasChapterGame => false;

    /// <summary>Whether resolving the instruction on its source now would change something, for bot activation choices.</summary>
    internal virtual Func<Game.GameContext, object, bool>? WouldChangeSource => null;

    /// <summary>The counter placement this is, with or without a follow-up that counts what it placed, or null: for bot
    /// activation choices.</summary>
    internal virtual PutCounters? CountersPlaced() => null;

    /// <summary>The target slot of the player this is about, for a later step that names no subject (CR 608.2c).</summary>
    internal virtual int? TargetPlayerSlot => null;

    /// <summary>This instruction about the player of <paramref name="slot"/>; null where it is not about a target player.</summary>
    internal virtual EffectDef? AboutTargetPlayer(int slot) => null;

    /// <summary>The target slot whose permanent this changes and leaves where it is (CR 400.7), for a later "it".</summary>
    internal virtual int? ChangedTargetSlot => null;

    /// <summary>The target of an independent step in an instruction (CR 115.3, 608.2c).</summary>
    internal virtual int? JoinedTargetSlot => TargetPlayerSlot ?? ChangedTargetSlot;

    /// <summary>The fixed change of power and toughness that the creature in this slot fights with this turn.</summary>
    internal virtual Players.Agents.AttackChange SizeChangeAt(int slot) =>
        CardText.Families.TurnChangeRows.Of(this, anySlot: true) is { Amount: null, Who: Affected.Target target } pump
            && target.Slot == slot ? new(pump.Power, pump.Toughness) : default;

    /// <summary>This step with its request at another slot, when it can be read on its own.</summary>
    internal virtual EffectDef? AtJoinedTarget(int slot) => null;

    /// <summary>The permanent of a tap, untap or counter instruction, which a later step may name (CR 608.2c).</summary>
    internal virtual Affected? PermanentForFollowingStep() => null;

    internal virtual string? PermanentStepWords(string subject, bool continues) => null;

    internal virtual void ProjectBoundStep(ref Players.Agents.BoundStepWorth worth) => worth.Change(this);

    /// <summary>This change of the permanent of <paramref name="slot"/>, for "it" and "that creature"; null where a pronoun
    /// does not carry it.</summary>
    internal virtual EffectDef? OfEarlierTarget(int slot) => null;

    /// <summary>The power and toughness change that takes an activation's announced X, with only what may stand beside it
    /// (CR 107.3a); null where this is no such change.</summary>
    internal virtual ModifyPt? AnnouncedPump() => null;
}
