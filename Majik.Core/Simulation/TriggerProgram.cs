using System.Collections.Immutable;
using System.Globalization;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Keywords;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;

namespace Majik.Core.Simulation;

/// <summary>
/// Where a firing of a triggered ability is when a game is copied (#6048, step 5a of #5533).
/// </summary>
internal enum TriggerSite
{
    /// <summary>Triggered and waiting to be put on the stack (CR 603.3).</summary>
    Waiting,
    /// <summary>On a stack the caller supplied.</summary>
    StackSupplied,
    /// <summary>On the stack the copied game is seated with, when the caller supplied none.</summary>
    StackSeated,
}

/// <summary>How a firing goes into a copy of the game.</summary>
internal enum TriggerCarry
{
    /// <summary>Not at all: it is reported where the route reports.</summary>
    Unsupported,
    /// <summary>A legacy firing is copied under its remaining registration or stack flag.</summary>
    Rebind,
    /// <summary>A <see cref="TriggerProgram"/> builds it again for the copy's seats and cards
    /// (<see cref="TriggerBinder"/>).</summary>
    Build,
}

/// <summary>Inherent triggers that carry a rule key and any fixed operands.</summary>
internal enum RuleTrigger
{
    IncreaseSpeed,
    SiegeDefeat,
    MonarchDraw,
    MonarchTransfer,
    InitiativeUpkeep,
    InitiativeTaken,
    InitiativeTakeover,
    DungeonRoom,
    Flanking,
    RingAttack,
    RingBlocked,
    RingCombatDamage,
}

/// <summary>
/// The shapes of "When/Whenever/At [event], [effect]" the Oracle text binder
/// (<see cref="CardData.OracleTriggeredAbilityBinder"/>) builds from a line of a card's text (#6048). The
/// event is one of these and the effect is the text after the comma; a line of any other shape is not here.
/// </summary>
internal enum TextWhen
{
    /// <summary>"When this enters, …" (CR 603.6a).</summary>
    EntersSelf,
    /// <summary>"When this dies, …" (CR 603.6c, 700.4).</summary>
    DiesSelf,
    /// <summary>"Whenever this attacks, …" (CR 508.3a).</summary>
    AttacksSelf,
    /// <summary>"Whenever this deals combat damage to a player, …" (CR 510.2).</summary>
    DealsCombatDamageToAPlayerSelf,
    /// <summary>"At the beginning of your upkeep, …" (CR 503.1a).</summary>
    YourUpkeep,
    /// <summary>"At the beginning of your end step, …" (CR 513.1).</summary>
    YourEndStep,
    /// <summary>"Whenever a land enters under your control, …" (CR 603.6a, 603.2c).</summary>
    LandEntersUnderYourControl,
    /// <summary>"Whenever another creature enters under your control, …" (CR 603.6a, 603.2c).</summary>
    AnotherCreatureYouControlEnters,
}

/// <summary>The identity a firing had in the game it is copied from (CR 113.7a, 603.3): the copy's
/// ability takes it and none from the copy's own id sequence, replay slots or clock (#6048).</summary>
internal readonly record struct TriggerIdentity(Guid Id, DateTime Timestamp, int? ReplaySlot);

/// <summary>
/// Where a triggered ability's behaviour came from, as data (#6048): the exact builder that made it
/// and what it was given. A copy of the game builds the same ability again for its own bearer and
/// seats from this, instead of copying the closures of the live ability (CR 113.7a, 603.3a). It
/// holds no object, service, delegate or effect of any game, so every copy shares it.
/// </summary>
/// <remarks>
/// The origin is set where the ability is built (<see cref="Melee.Build"/>,
/// <see cref="Definitions.TriggeredAbilityDef.Build"/>) and travels with it through every copy of
/// the ability: a firing (<c>NewFiring</c>), a copied ability (<c>RebindTo</c>), a copy of the game. An
/// ability with no program, or one this build does not restore, is still selected by the markers it
/// has always had, behind <see cref="Select"/>.
/// </remarks>
internal abstract partial record TriggerProgram
{
    private TriggerProgram() { }

    /// <summary>The program of the keyword trigger <paramref name="keyword"/> (<see cref="KeywordTriggers"/>).</summary>
    internal static TriggerProgram OfKeyword(string keyword, int? value = null) => new KeywordProgram(keyword, value);

    internal static FrameProgram OfKeyword(SuspendTrigger kind) => new SuspendProgram(kind);

    internal static TriggerProgram OfRule(RuleTrigger kind, int roomIndex = 0, int targets = 0) =>
        new RuleProgram(kind, roomIndex, targets);

    /// <summary>The program of a definition's triggered ability (<see cref="Definitions.TriggeredAbilityDef"/>):
    /// its frame, the immutable record the card printed.</summary>
    internal static TriggerProgram OfFrame(Definitions.TriggeredAbilityDef frame, OptionalTriggerPrompt? prompt = null,
        Cards.ObjectRef? granter = null) =>
        prompt is { } question
            ? new OptionalFrameProgram(frame, question) { Granter = granter }
            : new FrameProgram(frame) { Granter = granter };

    /// <summary>The program of one chapter of a definition's chapter line (CR 715.2): the line and the number.</summary>
    internal static TriggerProgram OfChapter(Definitions.ChapterDef chapter, int number) => new ChapterProgram(chapter, number);

    /// <summary>The program of a line of a card's text, "[When], [effect]" (<see cref="CardData.OracleTriggeredAbilityBinder"/>):
    /// the shape the binder read it as and the effect text after the comma, with the "you may" question the card's
    /// text gives it, when it does (<see cref="CardData.OptionalTriggerBinder"/>). Never an object of a game.</summary>
    internal static TextProgram OfText(TextWhen when, string effect) =>
        new(when, effect, CardData.OracleTriggeredAbilityBinder.TargetsOf(when, effect), Prompt: null);

    /// <summary>The "you may" question the ability asks as it resolves (CR 603.5), when this program asks one: what a
    /// program adds to the ability it builds, and so what the ability may hold beyond it.</summary>
    internal virtual OptionalTriggerPrompt? Optional => null;

    /// <summary>Whether a copy of the game can build this program for its own bearer. A program is
    /// restored only once its whole behaviour is known to be: its condition, its effect, and every
    /// target, mode, division, "may" or limit it has.</summary>
    internal abstract bool CanBuild { get; }

    internal virtual bool HasInterveningIf => false;

    internal virtual bool IsReflexive => false;

    internal virtual bool NamesTriggeringCast => false;

    /// <summary>Whether a firing keeps the stack entry whose choice of targets caused it (CR 115.7, 702.21a).</summary>
    internal virtual bool NamesTargetingEntry => false;

    internal virtual TriggeredAbilityDef? FiringFrame => null;

    /// <summary>The ability this program stands for, with <paramref name="bearer"/> as its source and,
    /// when <paramref name="identity"/> is given, the identity of the firing a copy of the game carries.</summary>
    internal abstract TriggeredAbility Build(object bearer, Player builtFor, TriggerIdentity? identity);

    internal object? PrepareCardBearer(TriggeredAbility original, ICard card, About? about = null) => this switch
    {
        DelayedProgram => original is DelayedTriggeredAbility delayed ? delayed.OperandsFor(card, about) : null,
        ChapterProgram { Chapter.Effect: null } => null,
        FrameProgram or KeywordProgram { IsCastKeyword: true } => card,
        RuleProgram { Kind: not (RuleTrigger.SiegeDefeat or RuleTrigger.Flanking) } => null,
        _ => card as Permanent,
    };

    internal TriggeredAbility Materialize(object bearer, Player builtFor, TriggerOccurrence occurrence)
    {
        var shell = Build(bearer, builtFor, occurrence.Identity);
        shell.ImportOccurrence(occurrence);
        return shell;
    }

    /// <summary>How many target requirements this program builds (CR 603.3d): what the ability
    /// holds beyond them was chosen for the firing, and is not the program's.</summary>
    internal abstract int Targets { get; }

    // CR 603.7c–e: the binder supplies the original source incarnation and named objects
    // in the game where the program is being built.
    internal abstract record DelayedProgram : TriggerProgram
    {
        internal sealed override bool CanBuild => true;

        internal sealed override TriggeredAbility Build(object bearer, Player builtFor, TriggerIdentity? identity) =>
            Build((DelayedObjectOperands)bearer, builtFor, identity);

        internal abstract DelayedTriggeredAbility Build(DelayedObjectOperands operands, Player controller, TriggerIdentity? identity);
    }

    // CR 603.7b: a delayed ability with a duration sees every matching event after its creation.
    internal abstract record RepeatingProgram(DateTime Created, int X) : DelayedProgram;

    internal sealed record TurnScopedProgram(TriggeredAbilityDef Frame, DateTime Created, int X,
        OptionalTriggerPrompt? Prompt = null) : RepeatingProgram(Created, X)
    {
        internal override TriggeredAbilityDef FiringFrame => Frame;
        internal override int Targets => Frame.TargetRequestCount;
        internal override bool HasInterveningIf => Frame.If is not null;
        internal override bool NamesTriggeringCast => Frame.NamesTriggeringCast;
        internal override OptionalTriggerPrompt? Optional => Prompt;

        internal override DelayedTriggeredAbility Build(DelayedObjectOperands operands, Player controller, TriggerIdentity? identity) =>
            (DelayedTriggeredAbility)Frame.Build(operands.Source, controller, identity, delayed: (this, operands));
    }

    internal abstract record DelayedObjectProgram(DateTime Created, string Text) : DelayedProgram
    {
        internal sealed override int Targets => 0;
        protected virtual StepStateType Step =>
            throw new InvalidOperationException("This ability does not wait for a step.");

        /// <summary>What the ability waits for: the next such step after it was made.</summary>
        protected virtual ITriggerCondition Waits(Player controller) =>
            new EventTriggerCondition<StepStartedEvent>((e, _) => e.StepType == Step && e.Timestamp > Created
                && (!ControllersStepOnly || ReferenceEquals(e.Player, controller)));

        /// <summary>Whether "your next [step]": only a step of the ability's controller counts (CR 603.7e).</summary>
        protected virtual bool ControllersStepOnly => false;

        protected virtual ITriggerCondition Waits(Player controller, DelayedObjectOperands operands) => Waits(controller);

        protected abstract ValueTask Resolve(About about, ResolutionContext ctx);

        internal override DelayedTriggeredAbility Build(DelayedObjectOperands operands, Player controller, TriggerIdentity? identity)
        {
            var about = operands.About;
            return new(identity, operands.Source, controller, Waits(controller, operands), about, [new Effect(Text, ctx => Resolve(about, ctx))], operands.CreationSource)
            {
                Program = this,
                ExpiresAtCleanup = operands.ExpiresAtCleanup,
            };
        }
    }

    // CR 103.6b, 500.2, 603.7b, 605.5a. These step triggers use the stack even if they add mana.
    // Only the instruction and timing belong to the program. The copy supplies
    // the revealing player and source object. The first main phase actually reached counts (CR 505.1a).
    internal sealed record OpeningHandProgram(OpeningHandMoment Moment, EffectDef Instruction, string Text)
        : DelayedObjectProgram(default, Text)
    {
        protected override ITriggerCondition Waits(Player controller) => Moment switch
        {
            OpeningHandMoment.YourFirstUpkeep => Triggers.OnStepBegin(controller, StepStateType.Upkeep),
            OpeningHandMoment.YourFirstMainPhase =>
                new EventTriggerCondition<StepStartedEvent>((e, _) => e.Player == controller && e.StepType.IsMain()),
            OpeningHandMoment.TheFirstUpkeep =>
                new EventTriggerCondition<StepStartedEvent>(static (e, _) => e.StepType == StepStateType.Upkeep),
            _ => throw new InvalidOperationException($"{Moment} schedules no opening-hand trigger."),
        };

        protected override ValueTask Resolve(About about, ResolutionContext ctx) =>
            Instruction.Resolve(new EffectContext(ctx, ctx.SourceCard));
    }

    internal sealed record EndOfCombatExileProgram(DateTime Created, string Text) : DelayedObjectProgram(Created, Text)
    {
        protected override StepStateType Step => StepStateType.EndOfCombat;
        protected override ValueTask Resolve(About about, ResolutionContext ctx) => Primitives.EndOfCombat.ExileTracked(about, ctx);
    }

    internal sealed record EndOfCombatSacrificeProgram(DateTime Created, string Text) : DelayedObjectProgram(Created, Text)
    {
        protected override StepStateType Step => StepStateType.EndOfCombat;
        protected override ValueTask Resolve(About about, ResolutionContext ctx) => Primitives.NextEndStep.SacrificeTracked(about, ctx);
    }

    // CR 603.7b: even another inserted combat in the same turn is a different phase.
    internal sealed record InsertedCombatUntapProgram(long Grant, Affected Who)
        : DelayedObjectProgram(default, "Untap at the beginning of that combat")
    {
        protected override ITriggerCondition Waits(Player controller) =>
            new EventTriggerCondition<StepStartedEvent>((e, _) => e.StepType == StepStateType.BeginningOfCombat
                && e.Player.Game?.Services.Registries.AdditionalCombats.ActiveCombatGrantId == Grant);

        protected override ValueTask Resolve(About about, ResolutionContext ctx) =>
            new EffectDef.Untap(Who).Resolve(new EffectContext(ctx, ctx.SourceCard));
    }

    // CR 603.7b, 707.10c: the first matching cast supplies the exact spell to this firing.
    internal sealed record NextInstantOrSorceryCopyProgram() : DelayedObjectProgram(default, "Copy that spell")
    {
        private static readonly EffectDef.CopySpell Copy = new(new SpellCopySubject.TriggeringCast(),
            Services.SpellCopyTargetPolicy.MayChooseNew);

        internal override bool NamesTriggeringCast => true;

        protected override ITriggerCondition Waits(Player controller) =>
            Triggers.OnYouCastSpell(controller, EffectDef.CopyNextInstantOrSorcery.CastFilter, atOrdinal: null);

        protected override ValueTask Resolve(About about, ResolutionContext ctx) =>
            Copy.Resolve(new EffectContext(ctx, ctx.SourceCard));
    }

    /// <summary>CR 702.35a. It is put on the pending queue as the card is exiled (<see cref="Keywords.Madness"/>),
    /// so it waits for no event.</summary>
    internal sealed record MadnessProgram(string Text, ValueObjects.ManaCost Cost)
        : DelayedObjectProgram(default, Text)
    {
        protected override ITriggerCondition Waits(Player controller) => Triggers.Never();
        protected override ValueTask Resolve(About about, ResolutionContext ctx) => Keywords.Madness.Resolve(about, ctx, Cost);
    }

    internal sealed record ReboundProgram(DateTime Created, string Text) : DelayedObjectProgram(Created, Text)
    {
        protected override StepStateType Step => StepStateType.Upkeep;
        protected override bool ControllersStepOnly => true;
        protected override ValueTask Resolve(About about, ResolutionContext ctx) => Keywords.Rebound.Resolve(about, ctx);
    }

    /// <summary>"At the beginning of the next end step, …" (CR 513.1, 603.7b): a step that began before the ability was
    /// made is not it.</summary>
    internal abstract record NextEndStepProgram(DateTime Created, string Text) : DelayedObjectProgram(Created, Text)
    {
        protected sealed override StepStateType Step => StepStateType.End;
    }

    internal sealed record NextEndStepExileProgram(DateTime Created, string Text, bool YourStep = false) : NextEndStepProgram(Created, Text)
    {
        protected override bool ControllersStepOnly => YourStep;
        protected override ValueTask Resolve(About about, ResolutionContext ctx) => Primitives.EndOfCombat.ExileTracked(about, ctx);
    }

    internal sealed record NextEndStepBottomThenDrawProgram(DateTime Created, string Text) : NextEndStepProgram(Created, Text)
    {
        protected override ValueTask Resolve(About about, ResolutionContext ctx) =>
            Primitives.NextEndStep.BottomTrackedThenDraw(about, ctx);
    }

    internal sealed record NextEndStepToHandProgram(DateTime Created, string Text) : NextEndStepProgram(Created, Text)
    {
        protected override ValueTask Resolve(About about, ResolutionContext ctx) => Primitives.NextEndStep.ReturnTrackedToHand(about, ctx);
    }

    internal sealed record NextEndStepWarpProgram(DateTime Created, string Text) : NextEndStepProgram(Created, Text)
    {
        protected override ValueTask Resolve(About about, ResolutionContext ctx) => Primitives.NextEndStep.ExileWarped(about, ctx);
    }

    internal sealed record NextEndStepCommandReturnProgram(DateTime Created, string Text) : NextEndStepProgram(Created, Text)
    {
        protected override ValueTask Resolve(About about, ResolutionContext ctx) => Primitives.NextEndStep.ReturnTrackedToCommand(about, ctx);
    }

    /// <summary>The cards one instruction exiled, returned together from exile (CR 603.7c).</summary>
    internal sealed record NextEndStepReturnProgram(DateTime Created, string Text, Definitions.ReturnedUnder Under, bool Tapped,
        (Counters.CounterType Type, int Amount)? With) : NextEndStepProgram(Created, Text)
    {
        protected override ValueTask Resolve(About about, ResolutionContext ctx) =>
            Primitives.ExileAndReturn.ReturnTracked(about, ctx, Zones.ZoneType.Exile, Under, Tapped, With);
    }

    internal sealed record YourNextEndStepStillExiledProgram(DateTime Created, string Text, int DamagePerCard)
        : DelayedObjectProgram(Created, Text)
    {
        protected override StepStateType Step => StepStateType.End;
        protected override bool ControllersStepOnly => true;
        protected override ValueTask Resolve(About about, ResolutionContext ctx) =>
            Primitives.YourNextEndStep.DealForStillExiled(about, ctx, DamagePerCard);
    }

    /// <summary>A keyword whose builder in <see cref="KeywordTriggers"/> made the ability.</summary>
    /// <param name="Keyword">The keyword.</param>
    /// <param name="Value">The number of a keyword that takes one, else null.</param>
    internal sealed record KeywordProgram(string Keyword, int? Value) : TriggerProgram
    {
        internal bool IsCastKeyword => Keyword is StormHelper.Keyword or Demonstrate.Keyword or CascadeHelper.Keyword;

        internal override bool CanBuild => Keyword switch
        {
            CascadeHelper.Keyword or StormHelper.Keyword or Demonstrate.Keyword or EvokeFactory.Keyword
                or PaidPriceAbilities.Blitz => true,
            _ => EquipmentEntry.PrintedToken(Keyword) is not null
                || KeywordTriggers.CanRestore(Keyword) && (KeywordTriggers.RequiresValue(Keyword) ? Value is >= 0 : Value is null),
        };

        internal override int Targets => Keyword == Soulshift.Keyword ? 1 : 0;
        internal override OptionalTriggerPrompt? Optional => Keyword == Soulshift.Keyword ? Soulshift.Prompt : null;
        internal override bool HasInterveningIf => Keyword is EvokeFactory.Keyword or PaidPriceAbilities.Blitz
            || KeywordTriggers.HasInterveningIf(Keyword);

        internal override TriggeredAbility Build(object bearer, Player builtFor, TriggerIdentity? identity)
        {
            var restored = identity ?? throw new ArgumentNullException(nameof(identity));
            return Keyword switch
            {
                StormHelper.Keyword => StormHelper.Build((ICard)bearer, builtFor, restored),
                Demonstrate.Keyword => Demonstrate.Build((ICard)bearer, builtFor, restored),
                CascadeHelper.Keyword => CascadeHelper.Build((ICard)bearer, builtFor, restored),
                EvokeFactory.Keyword => EvokeFactory.Build((Permanent)bearer, builtFor, restored),
                PaidPriceAbilities.Blitz => PaidPriceAbilities.BlitzDies((Permanent)bearer, builtFor, restored),
                _ when EquipmentEntry.PrintedToken(Keyword) is { } token =>
                    EquipmentEntry.Build((Permanent)bearer, builtFor, Keyword, token, restored),
                _ => KeywordTriggers.Build(Keyword, (Permanent)bearer, builtFor, Value, restored),
            };
        }
    }

    /// <summary>A definition's chapter ability (CR 715.2): the line is the whole of it, so the same chapter built over
    /// the fork's Saga has the same ability with its target requirements.</summary>
    internal sealed record ChapterProgram(Definitions.ChapterDef Chapter, int Number) : TriggerProgram
    {
        internal override bool CanBuild => true;
        internal override int Targets => Chapter.Targets.Count;

        internal override TriggeredAbility Build(object bearer, Player builtFor, TriggerIdentity? identity) =>
            Chapter.Build((Permanent)bearer, builtFor, Number,
                identity ?? throw new ArgumentNullException(nameof(identity)));
    }

    // The ordinary frame route also restores triggers whose source is a nonpermanent card.
    internal sealed record SuspendProgram(SuspendTrigger Kind) : FrameProgram(SuspendAbility.FrameOf(Kind));

    internal sealed record OffspringProgram(Costs.OffspringPayment Payment) : TriggerProgram
    {
        internal override bool CanBuild => true;
        internal override bool HasInterveningIf => true;
        internal override int Targets => 0;

        internal override TriggeredAbility Build(object bearer, Player builtFor, TriggerIdentity? identity) =>
            OffspringAbility.Build((Permanent)bearer, builtFor, Payment, identity);
    }

    internal sealed record SquadProgram(Costs.SquadInstance Instance) : TriggerProgram
    {
        internal override bool CanBuild => true;
        internal override bool HasInterveningIf => true;
        internal override int Targets => 0;

        internal override TriggeredAbility Build(object bearer, Player builtFor, TriggerIdentity? identity) =>
            SquadAbility.Build((Permanent)bearer, builtFor, Instance, identity);
    }

    internal sealed record WardProgram(WardTriggerWiring.WardTriggerKind Kind, WardTriggerWiring.WardPayment Payment,
        ValueObjects.ManaCost? Mana = null, int Amount = 0) : TriggerProgram
    {
        internal override bool CanBuild => Enum.IsDefined(Payment) && (Payment != WardTriggerWiring.WardPayment.Mana || Mana is not null);
        internal override int Targets => 0;
        internal override bool NamesTargetingEntry => true;

        internal override TriggeredAbility Build(object bearer, Player builtFor, TriggerIdentity? identity)
        {
            var permanent = (Permanent)bearer;
            Costs.ICost cost = Payment switch
            {
                WardTriggerWiring.WardPayment.Mana => new Costs.ManaCostCost(Mana!),
                WardTriggerWiring.WardPayment.Life => new Costs.PayLifeCost(Amount),
                WardTriggerWiring.WardPayment.Discard => new Costs.DiscardACardCost(),
                WardTriggerWiring.WardPayment.SacrificeNonland => Costs.SacrificeFilteredCost.Nonland(Amount, source: permanent),
                _ => throw new ArgumentOutOfRangeException(nameof(Payment)),
            };
            return WardTriggerWiring.Build(new WardEffect(permanent, cost), builtFor, Kind, stackFallback: null, identity);
        }
    }

    internal sealed record RuleProgram(RuleTrigger Kind, int RoomIndex, int TargetCount) : TriggerProgram
    {
        internal override bool CanBuild => true;
        internal override int Targets => TargetCount;
        internal override bool HasInterveningIf => Kind == RuleTrigger.IncreaseSpeed;

        internal override TriggeredAbility Build(object bearer, Player builtFor, TriggerIdentity? identity) => Kind switch
        {
            RuleTrigger.IncreaseSpeed => SpeedRules.Build(builtFor, identity),
            RuleTrigger.SiegeDefeat => Services.SiegeDefeat.Ability((Permanent)bearer, builtFor, identity),
            RuleTrigger.MonarchDraw => Game.MonarchTriggers.EndStepDraw(builtFor, identity),
            RuleTrigger.MonarchTransfer => Game.MonarchTriggers.CombatDamageTransfer(builtFor, identity),
            RuleTrigger.InitiativeUpkeep => Game.InitiativeTriggers.Upkeep(builtFor, identity),
            RuleTrigger.InitiativeTaken => Game.InitiativeTriggers.Taken(builtFor, identity),
            RuleTrigger.InitiativeTakeover => Game.InitiativeTriggers.Takeover(builtFor, identity),
            RuleTrigger.DungeonRoom => ((Dungeons.Dungeon)bearer).RoomAbility(RoomIndex, identity),
            RuleTrigger.Flanking => Combat.Flanking.Build((Permanent)bearer, builtFor, identity),
            RuleTrigger.RingAttack => RingState.AttackDrawDiscard(builtFor, identity),
            RuleTrigger.RingBlocked => RingState.BlockedSacrifice(builtFor, identity),
            RuleTrigger.RingCombatDamage => RingState.CombatDamageLifeLoss(builtFor, identity),
            _ => throw new ArgumentOutOfRangeException(nameof(Kind)),
        };
    }

    /// <summary>A definition's "When/Whenever/At [event], [effect]" (CR 603.1): the frame is the whole of
    /// the ability, so the same frame built over the copy's bearer is the same ability.</summary>
    /// <param name="Frame">The frame the card printed.</param>
    internal record FrameProgram(Definitions.TriggeredAbilityDef Frame) : TriggerProgram
    {
        /// <summary>The keyword whose meaning this frame defines, if the frame came from <see cref="KeywordTriggers"/>.</summary>
        internal string? Keyword { get; init; }

        /// <summary>The object that gave this ability, when its frame names it (CR 201.5a): the object as it was as it
        /// gave the ability, so a copy of the game finds the same one and a later object of the card does not.</summary>
        internal Cards.ObjectRef? Granter { get; init; }

        internal override bool CanBuild => true;

        internal override TriggeredAbilityDef FiringFrame => Frame;

        internal override int Targets => Frame.TargetRequestCount;

        internal override bool IsReflexive => Frame.When is Definitions.TriggerDef.Reflexive;

        internal override bool NamesTriggeringCast => Frame.NamesTriggeringCast;

        internal override bool NamesTargetingEntry => Frame.When is Definitions.TriggerDef.BecomesTarget { SpellOnly: true }
            || Frame.Effect.NamesTargetingEntry;

        // CR 603.4: a frame with a condition holds one, and a firing that waits carries it into a copy of the game.
        internal override bool HasInterveningIf => Frame.If is not null;

        internal override TriggeredAbility Build(object bearer, Player builtFor, TriggerIdentity? identity) =>
            Frame.Build((ICard)bearer, builtFor, identity ?? throw new ArgumentNullException(nameof(identity)), this);
    }

    // CR 603.3c, 700.2b: keys belong to the registered ability and each mode's printed position.
    // Firings, including ones rebuilt in a fork, keep the registration's keys.
    internal sealed record ModeHistoryFrameProgram : FrameProgram
    {
        internal ImmutableArray<AbilityUseKey> ModeKeys { get; }

        internal ModeHistoryFrameProgram(Definitions.TriggeredAbilityDef frame, Guid ability, int modes) : base(frame)
        {
            var keys = ImmutableArray.CreateBuilder<AbilityUseKey>(modes);
            for (var index = 0; index < modes; index++)
                keys.Add(new AbilityUseKey("Trigger mode " + index.ToString(CultureInfo.InvariantCulture), Ability: ability));
            ModeKeys = keys.MoveToImmutable();
        }
    }

    // CR 603.5: keep the original question in the program when this firing is restored.
    private sealed record OptionalFrameProgram(Definitions.TriggeredAbilityDef Frame, OptionalTriggerPrompt Prompt) : FrameProgram(Frame)
    {
        internal override OptionalTriggerPrompt? Optional => Prompt;
    }

    /// <summary>A line of a card's text, read as the one shape of "When/Whenever/At [event], [effect]" it is: the effect
    /// is built as the ability resolves from this text, for the player who controls it (CR 603.3a), so the same text
    /// built over the copy's bearer is the same ability. The binder builds it and the copy builds it again by the one
    /// method, <see cref="CardData.OracleTriggeredAbilityBinder.BuildText"/>.</summary>
    /// <param name="When">The event.</param>
    /// <param name="Effect">The effect text after the comma, as the binder read it.</param>
    /// <param name="TargetCount">How many targets the text names (CR 603.3d).</param>
    /// <param name="Prompt">The "you may" question, when the card's text asks one (CR 603.5).</param>
    internal sealed record TextProgram(TextWhen When, string Effect, int TargetCount, OptionalTriggerPrompt? Prompt) : TriggerProgram
    {
        internal override bool CanBuild => true;

        internal override int Targets => TargetCount;

        internal override OptionalTriggerPrompt? Optional => Prompt;

        internal override TriggeredAbility Build(object bearer, Player builtFor, TriggerIdentity? identity) =>
            CardData.OracleTriggeredAbilityBinder.BuildText(this, (Permanent)bearer, builtFor, allPlayers: null,
                identity ?? throw new ArgumentNullException(nameof(identity)))
            ?? throw new InvalidOperationException($"The text of {When} \"{Effect}\" built an ability once and builds none now.");
    }

    /// <summary>
    /// The one decision, for every route a firing goes into a copy by: whether it is carried, and how.
    /// A marker can carry a legacy ability. It cannot vouch for additions to a known program.
    /// </summary>
    internal static TriggerCarry Select(TriggeredAbility firing, TriggerSite site, Guid? entryId = null) =>
        Select(firing, site, entryId is { } id ? firing.ModeOfEntry(id) : null);

    internal static TriggerCarry Select(TriggeredAbility firing, TriggerSite site, TriggeredAbility.AnnouncedMode? mode)
    {
        if (firing.Program is { CanBuild: true })
        {
            if (!firing.CarriesOnlyItsProgram) return TriggerCarry.Unsupported;
            var waiting = site == TriggerSite.Waiting;
            IReadOnlyList<TargetRequest?> requests = firing.TargetRequests;
            if (firing.HasTypedMode)
            {
                if (waiting)
                    return firing.HeldTargetsForChange.Slots.Count == 0 ? TriggerCarry.Build : TriggerCarry.Unsupported;
                if (mode is not { } announced || !firing.ModeChoiceFits(announced.Choice))
                    return TriggerCarry.Unsupported;
                requests = firing.RequestsForMode(announced.Choice).Requests;
            }
            return firing.TargetCountsFit(requests, waiting) ? TriggerCarry.Build : TriggerCarry.Unsupported;
        }
        var rebinds = site switch
        {
            // CR 113.7a, 603.3 — a queued firing is independent of the grant that produced it.
            TriggerSite.Waiting => firing.GrantedByConditionalSelfGrant,
            TriggerSite.StackSupplied => firing.RebindStackEntry,
            _ => false,
        };
        return rebinds ? TriggerCarry.Rebind : TriggerCarry.Unsupported;
    }
}

/// <summary>
/// One firing of a triggered ability as a game copy reads it from the game it copies (#6048):
/// where it is (waiting, or stack entry <paramref name="EntryId"/>), the identity it was given, the
/// object and controller it triggered for (CR 603.3a, 603.10a), what its event named, and what its
/// copy effect and grant made of it. References are the copied game's; the binder maps them.
/// </summary>
internal readonly record struct TriggerOccurrence(
    TriggerIdentity Identity, Guid? EntryId,
    ObjectRef? SourceObject, Player? Controller, int? Transforms, Layers.DurationHistory? History,
    TriggerFiring Firing, Layers.Timestamp CopyEffect, int? CopiedFlipFace, bool GrantedByConditionalSelfGrant, bool IsGranted,
    HeldTargets? Targets, TargetCeilings? Ceilings, TriggeredAbility.AnnouncedMode? Mode,
    IReadOnlyList<Game.DamageAllocation>? Division, Guid? CopiedAbilityId);
