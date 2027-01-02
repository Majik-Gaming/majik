using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Targeting;
using Majik.Core.Definitions.Metadata;

namespace Majik.Core.Effects;

/// <summary>What an effect on the rules asks of the live game (CR 613.11).</summary>
/// <param name="Which">The permanents it reaches; null means the one it is
/// bound to, or every permanent when it is bound to none.</param>
/// <param name="OnEnd">Removes what another registry holds for as long as the effect lasts.</param>
/// <param name="UsesSelector">Read the affected set from the static effect's definition.</param>
internal sealed record RuleBinding(
    Func<Permanent, bool>? Which = null, Action? OnEnd = null, bool UsesSelector = false,
    PlayerRef? AttackerController = null);

/// <summary>
/// CR 613.11 — the effects that change the rules of the game instead of an
/// object's characteristics, as data (#5160). None is in a layer: the layers
/// skip them, and the code that asks the rules question reads them from the
/// <see cref="ContinuousEffectsService"/> that holds them and ends them.
/// </summary>
public static class RuleEffects
{
    private static readonly RuleChange CantAttack = new RuleChange.CantAttack();
    private static readonly RuleChange CantBlock = new RuleChange.CantBlock();
    private static readonly RuleChange CantBeBlocked = new RuleChange.CantBeBlocked();
    private static readonly RuleChange CantCrew = new RuleChange.CantCrew();
    private static readonly RuleChange ByToughness = new RuleChange.AssignsByToughness();
    private static readonly RuleChange NoDefender = new RuleChange.AttacksAsThoughNoDefender();
    private static readonly RuleBinding SelectorBinding = new(UsesSelector: true);

    /// <summary>CR 701.15, 611.3a — the selected creatures are goaded by the source's controller.</summary>
    internal static GoadDesignation StaticGoad(Selector affects, (int Power, int Toughness)? bonus = null)
    {
        ValidateStaticSelector(affects);
        return new GoadDesignation(Definition(affects, new RuleChange.Goad(), DurationDef.WhileAbilityExists), bonus);
    }

    internal static GoadDesignation StaticGoad(Selector affects, Seq<LayerPart> characteristics)
    {
        ValidateStaticSelector(affects);
        return new GoadDesignation(Definition(affects, new RuleChange.Goad(), DurationDef.WhileAbilityExists), null, characteristics);
    }

    internal sealed record GoadDesignation(ContinuousEffectDef Definition, (int Power, int Toughness)? Bonus,
        Seq<LayerPart> Characteristics = default) : FrameDef
    {
        private ContinuousEffectDef? Stats => Characteristics.Count > 0 ? ContinuousEffectDef.Of(Definition.Affects, [.. Characteristics])
            : Bonus is { } bonus
                ? ContinuousEffectDef.Of(Definition.Affects, new LayerPart.PtModify(PtFormula.Of(bonus.Power, bonus.Toughness)))
                : null;

        internal override IEnumerable<AbilityDef.Static> EntryStatics => Stats is { } stats ? [new(stats)] : [];

        internal override void Materialize(FrameBuildContext context)
        {
            // CR 613.4c, 613.11. One removable static ability owns the layer part and the independent rules effect.
            var stats = Stats;
            var layer = Characteristics.Count == 0 ? Layer.PT_Modify : context.LayerOf(new AbilityDef.Static(stats!));
            context.WhileOnBattlefield(this, source => stats is null
                ? [CreateSelectedRule(Definition, source)]
                : [CreateSelectedRule(Definition, source), new DefinedStaticEffect(stats, layer, source)],
                requireAbility: true);
        }
    }

    /// <summary>"Each opponent can't venture into the dungeon more than once each turn" (CR 101.2,
    /// 611.3a): a static ability of the source, asked by <see cref="Game.Game.VentureAsync"/>. It is
    /// lost with the source's abilities (CR 613.1f), and it is its current controller's.</summary>
    internal static FrameDef StaticVentureLimit() =>
        new VentureLimit(Definition(Selector.Source, new RuleChange.VentureOnceEachTurn(),
            DurationDef.WhileAbilityExists));

    private sealed record VentureLimit(ContinuousEffectDef Definition) : FrameDef
    {
        internal override void Materialize(FrameBuildContext context) =>
            context.WhileOnBattlefield(this, source =>
                [new DefinedStaticEffect(Definition, Layer.Rules, source, namesSource: false) { Rule = SelectorBinding }],
                requireAbility: true);
    }

    /// <summary>CR 603.2d, 611.3a — a static rule for instant or sorcery spells its controller casts or copies.</summary>
    internal static TriggerCountFrame StaticCastOrCopyTriggerCount(TriggerCountChange change = TriggerCountChange.AddOne) =>
        new(new TriggerCountCause.InstantOrSorceryCastOrCopy(), change);

    /// <summary>CR 603.2d, 603.6a, 603.10a — a static rule for qualifying battlefield moves.</summary>
    internal static TriggerCountFrame StaticBattlefieldTriggerCount(TriggerCountObjects objects,
        bool onlyYourMoves = false, bool includesDeparture = false) =>
        new(new TriggerCountCause.BattlefieldMove(objects, onlyYourMoves, includesDeparture), TriggerCountChange.AddOne);

    internal sealed record TriggerCountFrame(TriggerCountCause Cause, TriggerCountChange Change) : FrameDef
    {
        [DefinitionDerived("The initializer builds the trigger-count rule from Cause and Change.")]
        internal ContinuousEffectDef Definition { get; } = RuleEffects.Definition(Selector.Source,
            new RuleChange.TriggerCount(Cause, TriggerCountSource.PermanentYouControl, Change), DurationDef.WhileAbilityExists);

        internal override void Materialize(FrameBuildContext context) =>
            context.WhileOnBattlefield(this, source => [CreateSelectedRule(Definition, source)], requireAbility: true);
    }

    /// <summary>CR 611.3 — the selected creatures can each block additional attackers.</summary>
    public static FrameDef AdditionalBlocks(Selector affects, Quantity additional)
    {
        ArgumentNullException.ThrowIfNull(additional);
        return new BlockPermission(Definition(affects, new RuleChange.BlockCapacity(additional),
            DurationDef.WhileAbilityExists));
    }

    /// <summary>CR 611.3 — the selected creatures can each block any number of attackers.</summary>
    public static FrameDef UnlimitedBlocks(Selector affects) =>
        new BlockPermission(Definition(affects, new RuleChange.BlockCapacity(null), DurationDef.WhileAbilityExists));

    /// <summary>CR 400.7, 611.2 — this battlefield object can block additional attackers this turn.</summary>
    public static DefinedEffect AdditionalBlocksThisTurn(Permanent target, int additional) =>
        BlockPermissionThisTurn(target, Quantity.Of(additional));

    /// <summary>CR 400.7, 611.2 — this battlefield object can block any number of attackers this turn.</summary>
    public static DefinedEffect UnlimitedBlocksThisTurn(Permanent target) => BlockPermissionThisTurn(target, null);

    /// <summary>CR 509.1c — this creature blocks each attacker this turn if able.</summary>
    public static DefinedEffect BlockEachAttackerThisTurn(Permanent target) =>
        Created(new RuleChange.MustBlockEachAttacker(), target, untilEndOfTurn: true, new RuleBinding(),
            fromItself: true, whileOnBattlefield: true);

    private static DefinedEffect BlockPermissionThisTurn(Permanent target, Quantity? additional)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new DefinedEffect(
            Definition(Selector.Source, new RuleChange.BlockCapacity(additional), DurationDef.UntilEndOfTurn),
            Layer.Rules, target, whileOnBattlefield: true);
    }

    /// <summary>CR 611.3a. All clauses of the printed attachment ability share its lifetime.</summary>
    internal static FrameDef AttachedBlocks(Selector host, int? additional, int power, int toughness, string? keyword) =>
        new BlockPermission(Definition(host, new RuleChange.BlockCapacity(
            additional is { } count ? Quantity.Of(count) : null), DurationDef.WhileAbilityExists))
        {
            AttachedBonus = power != 0 || toughness != 0 || keyword is not null
                ? new AttachmentBonus(power, toughness, keyword)
                : null,
        };

    internal sealed record AttachmentBonus(int Power, int Toughness, string? Keyword);

    internal sealed record BlockPermission(ContinuousEffectDef Definition) : FrameDef
    {
        internal AttachmentBonus? AttachedBonus { get; init; }

        internal override void Materialize(FrameBuildContext context) =>
            context.WhileOnBattlefield(this, BuildEffects, requireAbility: true);

        private IReadOnlyList<ContinuousEffect> BuildEffects(Permanent source)
        {
            var permission = new DefinedStaticEffect(Definition, Layer.Rules, source, namesSource: false);
            return AttachedBonus is { } bonus
                ? [permission, PtEffects.AttachedBoostIf(source, ObjectFilter.Any, bonus.Power, bonus.Toughness,
                    bonus.Keyword is { } keyword ? [keyword] : null)]
                : [permission];
        }
    }

    /// <summary>"[Target] can't attack/block/be blocked", of a resolving spell or
    /// ability or of the creature's own ability; a null target means every
    /// creature. "This turn" applies to that object only (CR 611.2, 400.7).</summary>
    public static DefinedEffect Cant(
        CombatRestriction restriction, Permanent? target, bool untilEndOfTurn = true) =>
        Created(ChangeFor(restriction), target, untilEndOfTurn, new RuleBinding(),
            untilEndOfTurn ? ObjectTracking.ThisObject : ObjectTracking.None);

    /// <summary>"[Target] can't attack/block/be blocked until <paramref name="controller"/>'s next
    /// turn" (CR 611.2): that object only (CR 400.7).</summary>
    public static DefinedEffect CantUntilNextTurnOf(
        CombatRestriction restriction, Permanent target, Player controller)
    {
        ArgumentNullException.ThrowIfNull(target);
        var effect = new DefinedEffect(
            Definition(Selector.Source, ChangeFor(restriction), DurationDef.UntilYourNextTurn),
            Layer.Rules, target)
        {
            Rule = new RuleBinding(),
        };
        effect.UntilNextTurnOf(controller);
        return effect;
    }

    internal static DefinedEffect PermanentBan(Permanent target, RuleChange rule, DurationDef duration, Player controller)
    {
        var effect = new DefinedEffect(Definition(Selector.Source, rule, duration), Layer.Rules, target, controller,
            whileOnBattlefield: true) { Rule = new RuleBinding() };
        if (duration == DurationDef.UntilYourNextTurn) effect.UntilNextTurnOf(controller);
        return effect;
    }

    /// <summary>"Creatures [that match] can't ...", re-asked at each check.</summary>
    public static DefinedEffect Cant(
        CombatRestriction restriction, Func<Permanent, bool> which, bool untilEndOfTurn = false)
    {
        ArgumentNullException.ThrowIfNull(which);
        return Created(ChangeFor(restriction), null, untilEndOfTurn, new RuleBinding(which));
    }

    /// <summary>A rule imposed on a live selector by a resolving effect (CR 611.2c).</summary>
    internal static DefinedEffect CantForTurn(CombatRestriction restriction, Selector which, Player controller) =>
        new(Definition(which, ChangeFor(restriction), DurationDef.UntilEndOfTurn), Layer.Rules, null, controller)
        {
            Rule = SelectorBinding,
        };

    /// <summary>CR 611.3 — the same restriction as a static ability of
    /// <paramref name="source"/>, while it is on the battlefield.</summary>
    public static DefinedStaticEffect StaticCant(
        Permanent source, CombatRestriction restriction, Func<Permanent, bool> which)
    {
        ArgumentNullException.ThrowIfNull(which);
        return Static(source, ChangeFor(restriction), new RuleBinding(which));
    }

    /// <summary>CR 611.3 — a static combat restriction on the objects picked from the
    /// source's current attachment, controller or conditions.</summary>
    public static DefinedStaticEffect StaticCant(Permanent source, CombatRestriction restriction, Selector which)
    {
        ValidateStaticSelector(which);
        return Static(source, ChangeFor(restriction), SelectorBinding, which);
    }

    /// <summary>CR 611.3, 702.122a — "[selected permanents] can't crew Vehicles", a static ability of
    /// <paramref name="source"/>, asked by the crew cost.</summary>
    public static DefinedStaticEffect StaticCantCrew(Permanent source, Selector which)
    {
        ValidateStaticSelector(which);
        return Static(source, CantCrew, SelectorBinding, which);
    }

    internal static void ValidateStaticSelector(Selector which)
    {
        ArgumentNullException.ThrowIfNull(which);
        var filter = which switch
        {
            SourceSelector source => source.Filter,
            AttachedToSelector attached => attached.Filter,
            ZoneSelector { Zone: Zones.ZoneType.Battlefield } battlefield => battlefield.Filter,
            _ => null,
        };
        if (filter is null || !LiveDefinition.SupportsStatic(filter))
            throw new ArgumentException("A static rule requires a supported battlefield selector.", nameof(which));
    }

    /// <summary>Rule 303.4c. A static prohibition can expressly preserve existing Auras.</summary>
    public static DefinedStaticEffect CantBeEnchanted(Permanent source, Func<Permanent, bool> which, bool keepsExisting = false) =>
        Static(source, new RuleChange.CantBeEnchanted(keepsExisting), new RuleBinding(which));

    /// <summary>CR 101.2, 701.21a — the selected permanents cannot be sacrificed.</summary>
    internal static DefinedStaticEffect CantBeSacrificed(Permanent source, Selector which)
    {
        ValidateStaticSelector(which);
        return Static(source, new RuleChange.CantBeSacrificed(), SelectorBinding, which);
    }

    /// <summary>
    /// CR 509.1b — "[the selected creatures] can't be blocked by <paramref name="blockers"/>", a static ability
    /// of the source. One rule as data (<see cref="RuleChange.ForbidsBlock"/>): the block legality check reads it once
    /// for each attacker and blocker pair. It is lost with the source's abilities (CR 613.1f), turned off while the source
    /// is face down (CR 708.2a), and it follows a copy (CR 707.2). The filter reads the blocker as it is now (CR 613.4).
    /// </summary>
    public static FrameDef CantBeBlockedBy(Selector affects, ObjectFilter blockers) =>
        PairRule(affects, BlockSide.Attacker, blockers);

    /// <summary>CR 509.1b — "[the selected creatures] can't be blocked except by <paramref name="blockers"/>": the
    /// same rule with the complement of the filter.</summary>
    public static FrameDef CantBeBlockedExceptBy(Selector affects, ObjectFilter blockers)
    {
        ArgumentNullException.ThrowIfNull(blockers);
        return PairRule(affects, BlockSide.Attacker, !blockers);
    }

    /// <summary>CR 509.1b — "[the selected creatures] can't block <paramref name="attackers"/>", a static ability of the
    /// source. "Can't block or be blocked by" is this and <see cref="CantBeBlockedBy"/> in one frame.</summary>
    public static FrameDef CantBlockCreatures(Selector affects, ObjectFilter attackers) =>
        PairRule(affects, BlockSide.Blocker, attackers);

    private static FrameDef PairRule(Selector affects, BlockSide side, ObjectFilter other)
    {
        ValidateStaticSelector(affects);
        ArgumentNullException.ThrowIfNull(other);
        if (!LiveDefinition.Supports(other, inAttackRule: true))
            throw new ArgumentException("A block restriction requires a filter the live game can read.", nameof(other));
        return new BlockPairRule(Definition(affects, new RuleChange.ForbidsBlock(side, other), DurationDef.WhileAbilityExists));
    }

    internal sealed record BlockPairRule(ContinuousEffectDef Definition) : FrameDef
    {
        internal override void Materialize(FrameBuildContext context) =>
            context.WhileOnBattlefield(this, source => [CreateSelectedRule(Definition, source)],
                requireAbility: true);
    }

    /// <summary>CR 508.1c, 508.5 — a static restriction on whom the selected creature can attack.</summary>
    internal static FrameDef StaticForbidsAttack(Selector affects, AttackedKinds attacked, ObjectFilter when,
        AttackProtection protects = AttackProtection.Any, (int Power, int Toughness)? bonus = null, AbilityDef.Keyword? keyword = null)
    {
        ValidateStaticSelector(affects);
        return new StaticAttackRule(Definition(affects,
            AttackProhibition(attacked, when) with { Protects = protects }, DurationDef.WhileAbilityExists), bonus, keyword?.Name);
    }

    /// <summary>CR 611.2b–c — a live group or one exact object, with the protected player fixed on resolution.</summary>
    internal static DefinedEffect ForbidsAttackFor(Selector affects, Permanent? target, Player caster,
        AttackedKinds attacked, DurationDef duration, Player? attackerController = null)
    {
        var rule = AttackProhibition(attacked, ObjectFilter.Any) with { Protects = AttackProtection.You };
        var effect = new DefinedEffect(Definition(affects, rule, duration), Layer.Rules, target, caster,
            whileOnBattlefield: target is not null)
        {
            Rule = attackerController is null ? null : new RuleBinding(AttackerController: attackerController.Ref),
            Summary = $"attack restriction protecting {caster.Name}",
        };
        if (duration == DurationDef.UntilYourNextTurn) effect.UntilNextTurnOf(caster);
        if (duration == DurationDef.DuringTheirNextTurn)
            effect.UntilNextTurnOf(attackerController ?? throw new ArgumentNullException(nameof(attackerController)));
        return effect;
    }

    /// <summary>CR 508.1c, 611.2 — this object can't attack a matching defender this turn.</summary>
    internal static DefinedEffect ForbidsAttackThisTurn(Permanent target, AttackedKinds attacked, ObjectFilter when) =>
        CombatRuleThisTurn(target, AttackProhibition(attacked, when));

    /// <summary>CR 702.3b, 611.3 — the selected creature may attack as though it didn't have defender.</summary>
    internal static FrameDef StaticAttacksAsThoughNoDefender(Selector affects)
    {
        ValidateStaticSelector(affects);
        return new StaticAttackRule(Definition(affects, NoDefender, DurationDef.WhileAbilityExists));
    }

    /// <summary>CR 702.3b, 611.2 — this object may attack as though it didn't have defender this turn.</summary>
    public static DefinedEffect AttacksAsThoughNoDefenderThisTurn(Permanent target) =>
        CombatRuleThisTurn(target, NoDefender);

    /// <summary>CR 510.1a, 611.2 — this object assigns combat damage equal to its toughness this turn.</summary>
    public static DefinedEffect AssignsByToughnessThisTurn(Permanent target) =>
        CombatRuleThisTurn(target, ByToughness);

    /// <summary>CR 508.1d, 511.2, 400.7 — "<paramref name="creature"/> attacks <paramref name="player"/> this combat
    /// if able". One requirement for each registration; it ends with the combat phase and applies to this object only.</summary>
    internal static DefinedEffect MustAttackPlayerThisCombat(Permanent creature, Player player)
    {
        ArgumentNullException.ThrowIfNull(creature);
        ArgumentNullException.ThrowIfNull(player);
        return new DefinedEffect(
            Definition(Selector.Source, new RuleChange.MustAttackPlayer(player.Ref), DurationDef.UntilEndOfCombat),
            Layer.Rules, creature, whileOnBattlefield: true)
        {
            Rule = new RuleBinding(),
            Summary = $"attacks {player.Name} this combat if able",
        };
    }

    internal static DefinedEffect RequireDeclaration(RuleChange rule, DurationDef lasts, Permanent creature) =>
        new(Definition(Selector.Source, rule, lasts), Layer.Rules, creature, whileOnBattlefield: true)
        {
            Rule = new RuleBinding(),
        };

    internal static DefinedEffect RequireDeclaration(RuleChange rule, DurationDef lasts, ZoneSelector group, Player you) =>
        new(Definition(group, rule, lasts), Layer.Rules, anchor: null, you)
        {
            Rule = SelectorBinding,
        };

    private static DefinedEffect CombatRuleThisTurn(Permanent target, RuleChange change)
    {
        ArgumentNullException.ThrowIfNull(target);
        return Created(change, target, untilEndOfTurn: true, new RuleBinding(), fromItself: true, whileOnBattlefield: true);
    }

    private static RuleChange.ForbidsAttack AttackProhibition(AttackedKinds attacked, ObjectFilter when)
    {
        ArgumentNullException.ThrowIfNull(when);
        if (attacked == 0 || (attacked & ~AttackedKinds.Any) != 0)
            throw new ArgumentOutOfRangeException(nameof(attacked));
        if (!LiveDefinition.Supports(when, inAttackRule: true))
            throw new ArgumentException("An attack restriction requires a filter the live game can read.", nameof(when));
        return new(attacked, when);
    }

    internal sealed record StaticAttackRule(ContinuousEffectDef Definition,
        (int Power, int Toughness)? Bonus = null, string? GrantedKeywordName = null) : FrameDef
    {
        private ContinuousEffectDef? Characteristics
        {
            get
            {
                if (Bonus is null && GrantedKeywordName is null) return null;
                List<LayerPart> parts = [];
                if (Bonus is { } bonus) parts.Add(new LayerPart.PtModify(PtFormula.Of(bonus.Power, bonus.Toughness)));
                if (GrantedKeywordName is { } keyword) parts.Add(new LayerPart.Abilities(AbilityChange.AddKeywords(keyword)));
                return ContinuousEffectDef.Of(Definition.Affects, [.. parts]);
            }
        }

        internal override IEnumerable<AbilityDef.Static> EntryStatics => Characteristics is { } stats ? [new(stats)] : [];

        internal override void Materialize(FrameBuildContext context)
        {
            // CR 613.1f, 613.4c, 613.11. One ability owns both contributions, with independent affected sets by layer.
            var stats = Characteristics;
            context.WhileOnBattlefield(this, source => stats is null
                ? [CreateSelectedRule(Definition, source)]
                : [CreateSelectedRule(Definition, source), new DefinedStaticEffect(stats,
                    Bonus.HasValue ? Layer.PT_Modify : Layer.Abilities, source)], requireAbility: true);
        }
    }

    /// <summary>CR 611.2c, 613.1f, 613.11. The same restriction given to <paramref name="bearer"/> by a resolving effect:
    /// a rule there for as long as it has the ability that effect gave it, which <paramref name="marker"/> stands for.</summary>
    internal static DefinedEffect Granted(StaticAttackRule rule, Permanent bearer, Abilities.IAbility marker) =>
        new(new ContinuousEffectDef(rule.Definition.Affects, rule.Definition.Parts, DurationDef.Indefinite), Layer.Rules, bearer,
            whileOnBattlefield: true)
        {
            Rule = SelectorBinding,
            RequiredAbility = (bearer, marker),
        };

    /// <summary>
    /// CR 508.1c, 509.1b, 604.1, 611.3a, 613.11 — "[the selected creatures] can't attack, can't block, can't be blocked",
    /// one static ability of the source with one rule for each clause, sharing a marker and a live selector. A condition is
    /// part of the selector: "can't block unless C" is <c>Selector.SourceMatching(!C)</c>, "can't be blocked as long as C"
    /// is <c>Selector.SourceMatching(C)</c>, asked as the game is when the declaration is checked. It is lost with the
    /// source's abilities (CR 613.1f), turned off while the source is face down (CR 708.2a) and follows a copy (CR 707.2).
    /// </summary>
    internal static FrameDef StaticCombatRestrictions(Selector affects, params CombatRestriction[] restrictions)
    {
        return SelectedCombatRules(affects, restrictions.Select(ChangeFor).ToArray());
    }

    /// <summary>CR 508.1d, 613.11 — a requirement for each creature the static ability selects at declaration.</summary>
    internal static StaticCombatRule StaticMustAttack(Selector affects) =>
        SelectedCombatRules(affects, new RuleChange.MustAttack());

    /// <summary>CR 502.3, 604.1, 611.3a. A live prohibition on the controller's normal untap.
    /// The exception refers to the player taking the step, even on an opponent's Aura.</summary>
    internal static StaticCombatRule StaticDoesNotUntap(Selector affects, ObjectFilter? unless = null)
    {
        if (unless is not null && !LiveDefinition.Supports(unless))
            throw new ArgumentException("The untap exception needs a supported condition.", nameof(unless));
        return SelectedCombatRules(affects, new RuleChange.CantUntapDuringStep(unless is null ? null : !unless));
    }

    /// <summary>CR 510.1a, 611.3 — the selected creatures assign combat damage equal to their toughness.</summary>
    internal static StaticCombatRule StaticAssignsByToughness(Selector affects) =>
        SelectedCombatRules(affects, ByToughness);

    /// <summary>CR 509.1b, 613.11 — a live limit on how many creatures can block each selected attacker.</summary>
    internal static StaticCombatRule StaticMaxBlockers(Selector affects, int maximum)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);
        return SelectedCombatRules(affects, new RuleChange.MaxBlockers(maximum));
    }

    private static StaticCombatRule SelectedCombatRules(Selector affects, params RuleChange[] changes)
    {
        ValidateStaticSelector(affects);
        return new StaticCombatRule(affects, Seq.Of(changes));
    }

    internal sealed record StaticCombatRule(Selector Affects, Seq<RuleChange> Changes,
        Seq<LayerPart> Characteristics = default) : FrameDef
    {
        private ContinuousEffectDef? Stats => Characteristics.Count == 0
            ? null : ContinuousEffectDef.Of(Affects, [.. Characteristics]);

        internal override IEnumerable<AbilityDef.Static> EntryStatics => Stats is { } stats ? [new(stats)] : [];

        internal override void Materialize(FrameBuildContext context)
        {
            var stats = Stats;
            var layer = stats is null ? Layer.Abilities : context.LayerOf(new AbilityDef.Static(stats));
            context.WhileOnBattlefield(this, source => Effects(source, stats, layer), requireAbility: true);
        }

        private IReadOnlyList<ContinuousEffect> Effects(Permanent source, ContinuousEffectDef? stats, Layer layer)
        {
            // CR 613.1f, 613.4c, 613.11: one ability supplies characteristics and rules in their respective layers.
            var rules = Changes.Select(change =>
                CreateSelectedRule(Definition(Affects, change, DurationDef.WhileAbilityExists), source));
            return stats is null ? rules.ToArray() : [.. rules, new DefinedStaticEffect(stats, layer, source)];
        }
    }

    private static DefinedStaticEffect CreateSelectedRule(ContinuousEffectDef definition, Permanent source) =>
        new(definition, Layer.Rules, source, namesSource: false) { Rule = SelectorBinding };

    /// <summary>
    /// CR 509.1b, 611.2, 400.7 — "<paramref name="attacker"/> can't be blocked by <paramref name="blockers"/> this turn"
    /// (or, with <paramref name="untilEndOfTurn"/> false, until the effect is unregistered: the Ring-bearer, CR 701.54c).
    /// It applies to that object only, as it is now, and is not an ability of it: the object losing its abilities does
    /// not end it (CR 611.2c). The same rule as the static frames.
    /// </summary>
    public static DefinedEffect CantBeBlockedByThisTurn(
        Permanent attacker, ObjectFilter blockers, bool untilEndOfTurn = true) =>
        PairRuleOf(attacker, BlockSide.Attacker, blockers, untilEndOfTurn);

    /// <summary>CR 509.1b, 611.2, 400.7 — "<paramref name="attacker"/> can't be blocked except by
    /// <paramref name="blockers"/> this turn".</summary>
    public static DefinedEffect CantBeBlockedExceptByThisTurn(
        Permanent attacker, ObjectFilter blockers, bool untilEndOfTurn = true)
    {
        ArgumentNullException.ThrowIfNull(blockers);
        return PairRuleOf(attacker, BlockSide.Attacker, !blockers, untilEndOfTurn);
    }

    private static DefinedEffect PairRuleOf(Permanent target, BlockSide side, ObjectFilter other, bool untilEndOfTurn)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(other);
        if (!LiveDefinition.Supports(other, inAttackRule: true))
            throw new ArgumentException("A block restriction requires a filter the live game can read.", nameof(other));
        return Created(new RuleChange.ForbidsBlock(side, other), target, untilEndOfTurn, new RuleBinding(),
            ObjectTracking.ThisObject, fromItself: true);
    }

    /// <summary>CR 602.5 — "[target]'s activated abilities can't be activated";
    /// a null target means every permanent's.</summary>
    public static DefinedEffect CantActivate(
        Permanent? target, bool excludesManaAbilities = true, bool untilEndOfTurn = false) =>
        Created(new RuleChange.CantActivate(excludesManaAbilities), target, untilEndOfTurn, new RuleBinding());

    /// <summary>CR 702.171b — <paramref name="mount"/> becomes saddled until end of turn.</summary>
    public static DefinedEffect Saddle(Permanent mount)
    {
        ArgumentNullException.ThrowIfNull(mount);
        return Created(new RuleChange.Saddled(), mount, untilEndOfTurn: true, new RuleBinding(),
            fromItself: true, whileOnBattlefield: true);
    }

    /// <summary>CR 701.19 — "players can't search libraries" unless they pay, a
    /// static ability of <paramref name="source"/>. Nothing asks it yet (#586).</summary>
    public static DefinedStaticEffect SearchNeedsPayment(Permanent source) =>
        Static(source, new RuleChange.SearchNeedsPayment(), new RuleBinding(static _ => false));

    /// <summary>CR 101.2, 701.23f. Zero prevents a library search. A positive number limits it to the top cards.</summary>
    public static DefinedStaticEffect LimitLibrarySearch(Permanent source, int topCards, bool opponentsOnly = true)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(topCards);
        return Static(source, new RuleChange.LimitLibrarySearch(topCards, opponentsOnly), new RuleBinding(static _ => false));
    }

    internal static DefinedStaticEffect AdditionalLandPlay(Permanent source) =>
        Static(source, new RuleChange.AdditionalLandPlay(), new RuleBinding(static _ => false));

    internal static DefinedStaticEffect RetainMana(Permanent source, ValueObjects.ManaColor color) =>
        Static(source, new RuleChange.RetainMana(color), new RuleBinding(static _ => false));

    /// <summary>CR 702.11, 514.2 — "<paramref name="players"/> gain hexproof until end
    /// of turn": the grant is the player registry's, the duration this effect's.</summary>
    public static DefinedEffect PlayersHaveHexproofThisTurn(IEnumerable<Player> players)
    {
        ArgumentNullException.ThrowIfNull(players);
        var token = new object();
        foreach (var player in players)
        {
            if (player != null) PlayerStaticAbilities.AddHexproof(token, player);
        }
        return Lasting(() => PlayerStaticAbilities.RemoveHexproof(token), DurationDef.UntilEndOfTurn);
    }

    /// <summary>CR 702.11d, 514.2 — "<paramref name="players"/> gain hexproof from
    /// <paramref name="qualities"/> until end of turn" (Veil of Summer).</summary>
    public static DefinedEffect PlayersHaveHexproofFromThisTurn(IEnumerable<Player> players, IEnumerable<ProtectionQuality> qualities)
    {
        ArgumentNullException.ThrowIfNull(players);
        ArgumentNullException.ThrowIfNull(qualities);
        var token = new object();
        var each = qualities.ToList();
        foreach (var player in players)
        {
            if (player is null) continue;
            foreach (var quality in each) PlayerStaticAbilities.AddHexproofFrom(token, player, quality);
        }
        return Lasting(() => PlayerStaticAbilities.RemoveHexproofFrom(token), DurationDef.UntilEndOfTurn);
    }

    /// <summary>The duration of something another registry holds:
    /// <paramref name="remove"/> runs as it ends. Give it its duration with
    /// <see cref="ContinuousEffect.UntilNextTurnOf"/>.</summary>
    public static DefinedEffect WhenItEnds(Action remove)
    {
        ArgumentNullException.ThrowIfNull(remove);
        return Lasting(remove, DurationDef.Indefinite);
    }

    internal static RuleChange ChangeFor(CombatRestriction restriction) => restriction switch
    {
        CombatRestriction.CannotAttack => CantAttack,
        CombatRestriction.CannotBlock => CantBlock,
        CombatRestriction.CannotBeBlocked => CantBeBlocked,
        _ => throw new ArgumentOutOfRangeException(nameof(restriction), restriction, null),
    };

    /// <summary>CR 502.3: the permanent does not untap during its controller's untap step.</summary>
    public static DefinedEffect PreventUntapWhile(Permanent target, ICard? source, Player you,
        DurationDef.Conditional condition) =>
        new(Definition(Selector.Source, new RuleChange.CantUntapDuringStep(), condition), Layer.Rules,
            target, you, durationSource: source) { Rule = new RuleBinding() };

    /// <summary>CR 508.1c, 509.1b, 611.2b, 400.7 — "<paramref name="target"/> can't attack" or "can't block" for as long as the
    /// condition holds on <paramref name="source"/> as it is now and <paramref name="you"/>. It is bound to this object, and
    /// it is one effect for one restriction: a rule reads an effect's first part only.</summary>
    internal static DefinedEffect CantWhile(CombatRestriction restriction, Permanent target, ICard? source, Player you,
        DurationDef.Conditional condition) =>
        new(Definition(Selector.Source, ChangeFor(restriction), condition), Layer.Rules,
            target ?? throw new ArgumentNullException(nameof(target)), you, durationSource: source)
        {
            Rule = new RuleBinding(),
        };

    private static DefinedEffect Lasting(Action remove, DurationDef duration) =>
        new(Definition(Selector.Permanents(), new RuleChange.Lasting(), duration), Layer.Rules, anchor: null)
        {
            Rule = new RuleBinding(static _ => false, OnEnd: remove),
        };

    private static DefinedEffect Created(
        RuleChange change, Permanent? anchor, bool untilEndOfTurn, RuleBinding binding,
        ObjectTracking tracking = ObjectTracking.ThisObject, bool fromItself = false, bool whileOnBattlefield = false) =>
        new(Definition(anchor is null ? Selector.Permanents() : Selector.Source, change,
                untilEndOfTurn ? DurationDef.UntilEndOfTurn : DurationDef.Indefinite),
            Layer.Rules, anchor, fromItself: fromItself, whileOnBattlefield: whileOnBattlefield, tracking: tracking)
        {
            Rule = binding,
        };

    private static DefinedStaticEffect Static(Permanent source, RuleChange change, RuleBinding binding, Selector? selector = null) =>
        new(Definition(selector ?? Selector.Source, change, DurationDef.WhileAbilityExists), Layer.Rules, source, namesSource: false)
        {
            Rule = binding,
        };

    private static ContinuousEffectDef Definition(Selector affects, RuleChange change, DurationDef duration) =>
        new(affects, [new LayerPart.Rule(change)], duration);
}
