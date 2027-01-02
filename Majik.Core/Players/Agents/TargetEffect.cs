using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Dungeons;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>What a spell does to the thing it targets, as its controller of
/// that thing sees it.</summary>
public enum TargetPolarity
{
    /// <summary>Not read from the text, or the text does both.</summary>
    Unknown,
    Beneficial,
    Harmful,
}

/// <summary>
/// The bots' one reader of what a target slot does: the effect of one target slot of an instant or sorcery, or of an Aura
/// spell's target (what it will enchant). A card's definition is read first, its Oracle text only for what no definition
/// says (the request's <see cref="BotIntent"/> can't be used: hand-written
/// requests carry none, and "target creature" kinds carry Removal even for a
/// pump spell). <paramref name="Damage"/> is the printed number of damage dealt
/// to the target (0 when none or variable); <paramref name="Counters"/> is a
/// "counter target …" effect; <paramref name="UnreadDamage"/> is damage whose
/// amount is not printed (X, "equal to …"); <paramref name="Shrink"/> is how much toughness the target loses;
/// <paramref name="Returns"/> is the instruction when it exiles the target and returns it;
/// <paramref name="Destroys"/> is a defined "destroy", which an indestructible permanent survives;
/// <paramref name="Holds"/> is "doesn't untap during its controller's next untap step";
/// <paramref name="Borrowing"/> is the whole instruction when it takes the target until end of turn.
/// </summary>
public readonly record struct TargetEffect(
    TargetPolarity Polarity, int Damage = 0, bool Counters = false, bool UnreadDamage = false, int Shrink = 0,
    EffectDef.ExileThenReturn? Returns = null, bool? LeavesTapped = null, bool Destroys = false,
    bool Holds = false, EffectDef.CreateCreatureTokens? ExchangeToken = null, EffectDef? Borrowing = null,
    bool CantBePrevented = false, bool AddsShield = false, bool SwitchesPowerAndToughness = false)
{
    public static TargetEffect Unknown => default;

    /// <summary>
    /// The one answer to whom a target request's effect helps, for every prompt
    /// (CR 601.2c, 602.2b, 603.3d). A defined ability is read slot by slot from
    /// its instructions (#6388); a spell being cast from its card; any other
    /// request says it on its intent (#6290).
    /// </summary>
    public static TargetEffect OfRequest(GameContext ctx, Player self, TargetRequest request)
    {
        if (request is DungeonTargetRequest dungeon) return new TargetEffect(dungeon.Polarity);
        if (ConditionedDamage(ctx, self, request) is { } damage)
            return new TargetEffect(TargetPolarity.Harmful, Damage: damage);
        if (OfSlot(request.Effect, request.InstructionSlot ?? request.RequirementIndex) is { } effect)
            return effect.UnreadDamage && request.EstimatedDamage > 0
                ? effect with { Damage = request.EstimatedDamage } : effect;
        return request.SourceIsSpell != false && ctx.Stack.BeingCast.LastOrDefault(c => ReferenceEquals(c.Caster, self)) is { } cast
            ? OfSpell(cast.Card, request, request.RequirementIndex, request.RequirementCount)
            : request.Intent.HasAny(BotIntent.BenefitsTarget)
                ? new TargetEffect(TargetPolarity.Beneficial)
                : Unknown;
    }

    // Forecast from the announced caster's visible position. Resolution still checks the condition again (CR 608.2c).
    internal static int? ConditionedDamage(GameContext ctx, Player self, TargetRequest request)
    {
        if (request.SourceIsSpell == false || request.CopyRetarget is not null
            || ctx.Stack.LatestCastBy(self)?.Card is not Card card) return null;
        var (effect, slot) = InstructionOf(request.Effect ?? PrintedEffect(card), request, request.RequirementIndex);
        if (effect is not EffectDef.InsteadIf { If.AsksOnlyPlayers: true } choice) return null;
        if (choice is { Usually: EffectDef.DealDamageTogether, Instead: EffectDef.DealDamageTogether })
            return OfSlot(choice.If.HoldsFor(self, card, ctx.AllPlayers) ? choice.Instead : choice.Usually, slot)?.Damage;
        if (choice is not
            {
                Usually: EffectDef.DealDamage { Recipient: Affected.Target usual, Amount: QuantityDef.Fixed baseDamage },
                Instead: EffectDef.DealDamage { Recipient: Affected.Target other, Amount: QuantityDef.Fixed extraDamage },
            } || usual.Slot != slot || other != usual) return null;
        return choice.If.HoldsFor(self, card, ctx.AllPlayers) ? extraDamage.Value : baseDamage.Value;
    }

    /// <summary>The fixed damage the asking spell or ability deals to this one target, when its instructions do nothing else
    /// to it: such a target is worth nothing where the damage is prevented.</summary>
    internal static int? FixedDamage(GameContext ctx, Player self, TargetRequest request)
    {
        if (ConditionedDamage(ctx, self, request) is { } conditioned) return conditioned;
        var printed = request.Effect ?? (request.SourceIsSpell != false
            && ctx.Stack.BeingCast.LastOrDefault(cast => ReferenceEquals(cast.Caster, self)) is { } announced
                ? ctx.SpellDefinitions?.Invoke(announced.Card, self)?.Effect ?? PrintedEffect(announced.Card) : null);
        var (effect, slot) = InstructionOf(printed, request, request.RequirementIndex);
        return OfSlot(effect, slot) is { Polarity: TargetPolarity.Harmful, Damage: > 0 } read ? read.Damage : null;
    }

    // For this joined instruction the public body and the printed counters give the agent a damage estimate.
    // The source's future power and the counter or damage replacements are evaluated during resolution.
    internal static int JoinedSourceDamage(EffectDef? effect, TargetChooser chooser) =>
        effect is EffectDef.Instructions
        {
            Steps:
            [
                EffectDef.PutCounters { Who: Affected.ThisObject, Counter: var kind, Count: var counters },
                EffectDef.DealDamage { Amount: QuantityDef.SourcePower, Dealer: null },
            ],
        }
        && kind == CounterType.PlusOnePlusOne
        && chooser.Source is Permanent { IsPresentOnBattlefield: true } source
        && chooser.SourceObject == source.Ref && source.IsEffectivelyCreature()
            ? Math.Max(0, source.GetEffectivePower() + counters)
            : 0;

    /// <summary>A defined spell's slot from its effect's data, any other from its text.</summary>
    public static TargetEffect OfSpell(ICard card, TargetRequest request, int slot, int slotCount)
    {
        var (effect, own) = InstructionOf(
            request.Effect ?? PrintedEffect(card), request, slot);
        return OfSlot(effect, own) is { } typed
            && (typed.Polarity != TargetPolarity.Unknown || typed.SwitchesPowerAndToughness) ? typed : Of(card, request, slot, slotCount);
    }

    // A card of several faces says nothing until one of them is announced (CR 709.3a).
    internal static EffectDef? PrintedEffect(ICard card) => card is Card { Definition: { } printed } defined
        ? (printed.Faces is [var only] ? only : printed.AnnouncedFace(defined))?.Spell?.Effect : null;

    /// <summary>The instruction a target request belongs to and its slot there: a mode's targets are the mode's own (CR 700.2c),
    /// so nothing another mode does is read for them. The slot is -1, which no instruction names, in a mode of several
    /// targets: the request does not say which of them it is.</summary>
    public static (EffectDef? Effect, int Slot) InstructionOf(EffectDef? effect, TargetRequest request, int slot)
    {
        ArgumentNullException.ThrowIfNull(request);
        return effect is EffectDef.Modal modal && request.ModeIndex is { } mode && (uint)mode < (uint)modal.Modes.Count
            ? (modal.Modes[mode].Effect, modal.Modes[mode].Targets.Count == 1 ? 0 : -1)
            : (effect, request.InstructionSlot ?? slot);
    }

    internal static (EffectDef? Effect, int Slot) PlayerInstruction(GameContext game, TargetRequest request)
    {
        var casting = request.Effect is null ? game.Stack.LatestCastBy(game.Self) : null;
        return InstructionOf(
            request.Effect ?? (casting is null ? null : game.SpellDefinitions?.Invoke(casting.Card, game.Self)?.AsAnnounced(casting.Additional).Effect ?? PrintedEffect(casting.Card)),
            request, request.PrintedSlot ?? request.RequirementIndex);
    }

    public static TargetEffect Of(EffectDef.RecipientChange change) =>
        new(change.Helps ? TargetPolarity.Beneficial : TargetPolarity.Harmful,
            Damage: change.Damage ?? 0, UnreadDamage: change.Damage is null, Shrink: change.Shrink,
            LeavesTapped: change.LeavesTapped, Destroys: change.Destroys, Holds: change.Holds,
            CantBePrevented: change.CantBePrevented, AddsShield: change.AddsShield);

    /// <summary>What <paramref name="effect"/> does to the target in <paramref name="slot"/>: null
    /// when no instruction is known to touch it, Unknown when two disagree.</summary>
    public static TargetEffect? OfSlot(EffectDef? effect, int slot)
    {
        if (effect is EffectDef.SwitchPowerAndToughness { Who: Affected.Target target })
            return target.Slot == slot ? new TargetEffect(TargetPolarity.Unknown, SwitchesPowerAndToughness: true) : null;
        // CR 701.6a: countering is harm, and does nothing to a spell that can't be countered.
        if (effect is EffectDef.CounterSpell counter)
            return counter.Slot == slot ? new TargetEffect(TargetPolarity.Harmful, Counters: true) : null;
        if (effect is EffectDef.MayPay { Then: null, Otherwise: EffectDef.CounterSpell unpaid })
            return OfSlot(unpaid, slot);
        if (effect is EffectDef.CounterThenCast then) return OfSlot(then.Counter, slot);
        if (effect is EffectDef.DealDamageTogether batch)
            return OfSlot(batch.First, slot) ?? OfSlot(batch.Second, slot);
        if (effect is EffectDef.InsteadIf { Usually: EffectDef.DealDamageTogether basis, Instead: EffectDef.DealDamageTogether })
            return OfSlot(basis, slot);
        if (effect is EffectDef.PreventDividedDamage shielded)
            return shielded.TargetSlot == slot ? new TargetEffect(TargetPolarity.Beneficial) : null;
        if (effect is EffectDef.DivideDamage divided)
            return divided.TargetSlot == slot ? new TargetEffect(TargetPolarity.Harmful, UnreadDamage: true) : null;
        // CR 701.17a: the player named by the mill loses cards. A later draw for the caster does not change that slot.
        if (effect is EffectDef.Mill { Who: Drawers.Target mill })
            return mill.Slot == slot ? new TargetEffect(TargetPolarity.Harmful) : null;
        // CR 608.2c. An untap or grant on the same permanent doesn't change who gains from taking it.
        if (effect?.DescribeBorrowedTarget() == slot)
            return new TargetEffect(TargetPolarity.Harmful, Borrowing: effect);
        if (effect is EffectDef.FlipCoins flip) return OfFlip(flip, slot);
        if (BorrowedCreaturePolicy.ControlOf(effect)?.TargetSlot == slot)
            return new TargetEffect(TargetPolarity.Harmful);
        if (effect is EffectDef.Sequence sequence)
        {
            TargetEffect? result = null;
            foreach (var step in sequence.Steps)
            {
                if (OfSlot(step, slot) is not { } next) continue;
                if (result is { } previous && previous with { Destroys = next.Destroys } != next) return Unknown;
                result = result is { Destroys: false } ? next with { Destroys = false } : next;
            }
            return result is { Damage: > 0 } damage && sequence.Steps.Any(IsPreventionProhibition)
                ? damage with { CantBePrevented = true } : result;
        }
        if (effect?.DescribeRecipientChange() is { } read)
            return (read.Who is Affected.Target { Slot: var index } && index == slot
                || read.Who is Affected.TargetGroup group && group.Slots.Contains(slot))
                ? Of(read) with
                {
                    Returns = effect as EffectDef.ExileThenReturn,
                    ExchangeToken = (effect as EffectDef.TokensForExiledCreatures)?.Token,
                }
                : null;
        return null;
    }

    private static TargetEffect? OfFlip(EffectDef.FlipCoins flip, int slot)
    {
        TargetEffect? combined = null;
        foreach (var clause in flip.Clauses)
        {
            var arm = OfSlot(clause.Effect, slot);
            if (arm is null) continue;
            if (combined is { } prior && prior.Polarity != arm.Value.Polarity) return Unknown;
            // The slot is touched only on a matching result. Do not promise a fixed hit.
            combined = new(arm.Value.Polarity, UnreadDamage: arm.Value.UnreadDamage || arm.Value.Damage > 0
                || combined?.UnreadDamage == true, Destroys: arm.Value.Destroys || combined?.Destroys == true);
        }
        return combined;
    }

    internal static bool IsPreventionProhibition(EffectDef effect) =>
        effect is EffectDef.TurnProhibition { Action: ProhibitedAction.PreventDamage };

    /// <summary>The value of an exile that gives its target's controller a token, from the visible battlefield.</summary>
    public int? ExchangeWorth(object candidate, Player self)
    {
        if (ExchangeToken is not { } token || candidate is not Permanent { Controller: { } creator } creature)
            return null;
        var count = TokenTriggerValue.ForecastCount(token, creature, creator, 1);
        var tokenValue = (long)token.Power + token.Toughness + 2 * token.Keywords.Count;
        var opposed = !ReferenceEquals(creator, self) && self.Game?.AreOpponents(self.Id, creator.Id) != false;
        // The token stays where the creature was, so an opposing creature that is only its body is worth its body: what
        // it cost is spent, and a 2/2 exiled for a 2/2 takes nothing. A creature of one's own is still what giving it up costs.
        var creatureValue = creature.IsFaceDown || opposed && !DoesMoreThanFight(creature)
            ? Math.Max(0, creature.GetEffectivePower()) + Math.Max(0, creature.GetEffectiveToughness())
            : SacrificeTradePolicy.GiveUpValue(creature);
        var taken = creatureValue - count * tokenValue;
        return (int)Math.Clamp(opposed ? taken : -taken, int.MinValue, int.MaxValue);
    }

    // An enters ability of a creature that is already there is spent.
    private static bool DoesMoreThanFight(Permanent creature)
    {
        foreach (var ability in creature.EffectiveAbilities)
            if (ability is not Abilities.ITriggeredAbility { Condition.FiresOnlyOnOwnEntry: true }) return true;
        return false;
    }

    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static Regex Rx(string pattern) => new(pattern, Options);

    private static readonly Regex Reminder = Rx(@"\s*\([^)]*\)");
    private static readonly Regex SentenceBreak = Rx(@"(?<=\.)\s+");
    private static readonly Regex TargetWord = Rx(@"\btargets?\b(?! for the cop)");
    // A flicker whose return is its own sentence (Long Road Home).
    private static readonly Regex DelayedReturn = Rx(@"\.\s+(?=At the beginning of the next end step, return )");
    private static readonly Regex DealsDamage = Rx(@"\bdeals? [^.]*\bdamage\b");
    private static readonly Regex PrintedDamage = Rx(@"\b(\d+) damage\b");
    private static readonly Regex Counter = Rx(@"\bcounter (?:up to \w+ )?target\b");
    private static readonly Regex PowerToughness = Rx(@"\bgets? ([+\-−])(\d+|X)/([+\-−])(\d+|X)");

    private static readonly Regex[] Harm =
    [
        Counter,
        Rx(@"\bdestroys? [^.]*\btarget\b"),
        // Not an exile that gives the card back (a flicker).
        Rx(@"\bexiles? (?:up to \w+ )?(?:another )?target\b(?![^.]*\breturn (?:it|that card|them|those cards)\b)"),
        Rx(@"\bdeals? [^.]*\bdamage\b[^.]*\btargets?\b"),
        Rx(@"\btarget\b[^.]*\bdeals? damage\b"),
        // A bounce. A card leaving a graveyard for its owner's hand is not one.
        Rx(@"\breturn (?:up to \w+ )?(?:another )?target\b(?![^.]*\bgraveyard\b)[^.]*\bto (?:its|their) owners?['’]?s? hands?\b"),
        Rx(@"(?<!or )\btap (?:up to \w+ )?target\b"),
        Rx(@"-1/-1 counters? on [^.]*\btarget\b"),
        Rx(@"\bgain control of [^.]*\btarget\b"),
        Rx(@"\btarget (?:player|opponent)\b[^.]*\b(?:discards|mills|loses|sacrifices)\b"),
        Rx(@"\bcan['’]t (?:block|attack)\b"),
        Rx(@"\bfights?\b"),
        Rx(@"\btarget (?:player|opponent) reveals their hand\b"),
        // Not from a graveyard: that can be a rescue or a denial.
        Rx(@"\bput (?:up to \w+ )?target\b(?![^.]*\bgraveyard\b)[^.]*\b(?:of|into) (?:its|their) owners?['’]?s? library\b"),
    ];

    private static readonly Regex[] Help =
    [
        Rx(@"\+1/\+1 counters? on [^.]*\btarget\b"),
        Rx(@"\bgains? [^.]*\b(?:hexproof|indestructible|protection from|flying|first strike|double strike|trample|lifelink|vigilance|haste|deathtouch|menace|reach|shroud|ward|fear|intimidate)\b"),
        Rx(@"\bcan['’]t be blocked\b"),
        Rx(@"\bcan['’]t be the target of spells or abilities your opponents control\b"),
        Rx(@"\bregenerate target\b"),
        Rx(@"(?<!or )\buntap (?:up to \w+ )?target\b"),
        Rx(@"\bprevent\b[^.]*\bdamage\b[^.]*\bwould be dealt to [^.]*\btarget\b"),
        Rx(@"\btarget player\b[^.]*\b(?:draws|gains)\b"),
        Rx(@"\breturn (?:up to \w+ )?target\b[^.]*\bfrom your graveyard\b"),
        Rx(@"\breturn (?:up to \w+ )?target\b[^.]*\bfrom a graveyard to its owner['’]s hand\b"),
    ];

    /// <summary>The text of one card: its bulleted modes, and the sentences
    /// outside them that target something.</summary>
    private sealed record Text(IReadOnlyList<string> Modes, IReadOnlyList<string> Targeting);

    private static readonly ConcurrentDictionary<string, Text> Cache = new();

    /// <summary>
    /// The effect of slot <paramref name="slot"/> of <paramref name="slotCount"/>
    /// target requirements of <paramref name="card"/>. Unknown for a card that is
    /// not an instant, a sorcery or an Aura, or whose text does not say.
    /// </summary>
    public static TargetEffect Of(ICard card, TargetRequest request, int slot, int slotCount)
    {
        if (CurrentCharacteristics.HasType(card, CardType.Enchantment) && CurrentCharacteristics.HasSubtype(card, CardSubtype.Aura)) return OfAura(card, request);
        if (!CurrentCharacteristics.HasType(card, CardType.Instant) && !CurrentCharacteristics.HasType(card, CardType.Sorcery)) return Unknown;
        var text = Cache.GetOrAdd(card.Name, static name => Read(name));

        // A mode's request reads its own bullet; two requirements with a
        // sentence each read their own sentence; otherwise the whole text.
        var clauses = text.Modes.Count > 0 ? text.Modes : text.Targeting;
        if (text.Modes.Count > 0 && request.ModeIndex is { } mode && mode >= 0 && mode < clauses.Count)
            clauses = [clauses[mode]];
        else if (slotCount > 1 && clauses.Count == slotCount && slot >= 0 && slot < slotCount)
            clauses = [clauses[slot]];

        var help = false;
        var harm = false;
        var counters = false;
        var deals = false;
        var damage = new List<int>();
        foreach (var clause in clauses)
        {
            help |= Help.Any(r => r.IsMatch(clause));
            harm |= Harm.Any(r => r.IsMatch(clause));
            counters |= Counter.IsMatch(clause);
            deals |= DealsDamage.IsMatch(clause);
            foreach (Match m in PowerToughness.Matches(clause))
            {
                var power = Signed(m.Groups[1].Value, m.Groups[2].Value);
                var toughness = Signed(m.Groups[3].Value, m.Groups[4].Value);
                // +2/-2 is neither a help nor a harm.
                if (power >= 0 && toughness >= 0) help = true;
                else if (power <= 0 && toughness <= 0) harm = true;
                else return Unknown;
            }
            damage.AddRange(PrintedDamage.Matches(clause).Select(m => int.Parse(m.Groups[1].Value)));
        }

        if (help == harm) return Unknown;
        if (help) return new TargetEffect(TargetPolarity.Beneficial);
        // "2 damage to any target and 1 damage to any other target": one number
        // per slot. Otherwise the smallest, so a kill is never over-estimated.
        var dealt = damage.Count == 0 ? 0
            : slotCount > 1 && damage.Count == slotCount && slot >= 0 && slot < slotCount ? damage[slot]
            : damage.Min();
        return new TargetEffect(TargetPolarity.Harmful, dealt, counters, deals && damage.Count == 0);
    }

    private static readonly ConcurrentDictionary<(string Name, bool PlayerHost), TargetPolarity> AuraCache = new();

    // Read the enchanted player's role. Rewarding an attack against them makes them a worse choice for the caster.
    private static readonly Regex PlayerAuraHarm = Rx(
        @"\b(?:enchanted (?:player|opponent)|that player|they) (?:loses?|discards?|mills?|sacrifices?|can't)\b"
        + @"|\benchanted (?:player|opponent) (?:is attacked|is dealt damage)\b"
        + @"|\battack(?:s|ing)? enchanted (?:player|opponent)\b"
        + @"|\bdamage to (?:enchanted (?:player|opponent)|that player|them)\b"
        + @"|\b(?:creatures?|permanents?) enchanted (?:player|opponent) controls [^.]*\b(?:enter tapped|lose all abilities)\b");

    private static readonly Regex PlayerAuraHelp = Rx(
        @"\b(?:enchanted (?:player|opponent)|that player|they) (?:draws?|gains?|gets?)\b"
        + @"|\bthere is an additional (?:beginning phase|upkeep step)\b");

    internal static TargetPolarity PlayerAuraPolarity(ICard card) =>
        AuraCache.GetOrAdd((SplitCards.PrintedName(card), true), static key =>
        {
            var oracle = Reminder.Replace(EmbeddedCardRepository.Shared.GetByName(key.Name)?.OracleText ?? "", "");
            if (PlayerAuraHarm.IsMatch(oracle)) return TargetPolarity.Harmful;
            return PlayerAuraHelp.IsMatch(oracle) ? TargetPolarity.Beneficial : TargetPolarity.Unknown;
        });

    private static readonly Regex EnchantedSentence = Rx(@"\benchanted (?:creature|permanent|land|artifact|planeswalker|enchantment|\w+)\b");

    private static readonly Regex[] AuraHarm =
    [
        Rx(@"\bcan['’]t (?:block|attack)\b"),
        Rx(@"\bdoesn['’]t untap\b"),
        Rx(@"\bloses all abilities\b"),
        Rx(@"\bdestroy (?:it|enchanted)\b"),
        Rx(@"\bsacrifices? (?:it|enchanted)\b"),
        Rx(@"\bits controller (?:loses|sacrifices|discards)\b"),
        Rx(@"\bdeals \w+ damage to (?:that|enchanted)\b"),
        Rx(@"\bactivated abilities can['’]t be activated\b"),
        Rx(@"\bhas defender\b"),
        // CR 305.7: the land loses what it was. Not "in addition to its other types".
        Rx($@"\benchanted land is an? (?:{BasicLandWords.Pattern})\.?$"),
    ];

    /// <summary>
    /// CR 303.4a — the target of an Aura spell is what it will enchant. The
    /// Aura's controller keeps the Aura, so it helps the enchanted permanent
    /// unless what it does to the enchanted permanent harms it (it can't
    /// attack or block, it gets -N/-N). Static effects take precedence over activated instructions on the host.
    /// Printed words supply the fallback. One that enchants a card
    /// in a graveyard returns it, whoever's it is, so it has no side.
    /// </summary>
    private static TargetEffect OfAura(ICard card, TargetRequest request) =>
        request.Description is "target player" or "target opponent" ? new(PlayerAuraPolarity(card))
        : request.Description.Contains("graveyard", StringComparison.OrdinalIgnoreCase) ? Unknown
        : new(PermanentAuraPolarity(card));

    // CR 701.15b: with one opponent left, a goaded creature of theirs can only attack the Aura's controller.
    internal static TargetPolarity PermanentAuraPolarity(ICard aura) =>
        GoadsItsHost(aura) && (aura.Controller ?? aura.Owner) is { Game: { } game } you
            ? game.Players.Count(player => !player.HasLost && game.AreOpponents(you.Id, player.Id)) > 1
                ? TargetPolarity.Harmful : TargetPolarity.Beneficial
            : ReadPermanentAuraPolarity(aura);

    private static bool GoadsItsHost(ICard aura) => aura is Card { Definition.Faces: [var face, ..] }
        && face.Abilities.Any(static ability => ability is RuleEffects.GoadDesignation { Definition.Affects: AttachedToSelector });

    private static TargetPolarity ReadPermanentAuraPolarity(ICard aura) =>
        AuraCache.GetOrAdd((aura.Name, false), static (key, card) =>
        {
            if (AttackProtectionPolicy.AttachedRule(card) is not null || WatchedDamageTargets.HarmsHost(card)) return TargetPolarity.Harmful;
            if (card is Card { Definition.Faces: [var face, ..] })
            {
                if (ReturnAuraTargets.Of(face) is not null) return TargetPolarity.Harmful;
                if ((DepartureAuraTargets.Of(face) ?? StateChangeTargets.AuraPolarity(face) ?? OfStatics(face) ?? OfHostActivations(face) ?? BlockWatchTargets.Of(face)) is { } defined) return defined;
                if (face.Abilities.Any(ability => ability is TriggeredAbilityDef
                    { When: TriggerDef.AttachedCreatureHitsAPlayer { Attachment: Attachment.Enchanted } }))
                    return TargetPolarity.Beneficial;
            }
            var oracle = Reminder.Replace(EmbeddedCardRepository.Shared.GetByName(key.Name)?.OracleText ?? "", "");
            var harm = false;
            foreach (var sentence in oracle.Split('\n').SelectMany(l => SentenceBreak.Split(l)).Where(s => EnchantedSentence.IsMatch(s)))
            {
                harm |= AuraHarm.Any(r => r.IsMatch(sentence));
                foreach (Match m in PowerToughness.Matches(sentence))
                    harm |= Weakens(Signed(m.Groups[1].Value, m.Groups[2].Value), Signed(m.Groups[3].Value, m.Groups[4].Value));
            }
            return harm ? TargetPolarity.Harmful : TargetPolarity.Beneficial;
        }, aura);

    internal static bool IsCombatWardCast(GameContext game, TargetRequest request) =>
        request.SourceIsSpell != false && game.Stack.LatestCastBy(game.Self)?.Card is Card
        {
            Definition.Faces: [var face, ..],
        }
        && face.Abilities.Any(static ability => ability is StaticDamagePreventionDef
        {
            Prevent: StandingPrevention.All,
            Which: { Kind: DamageKind.Combat, EitherEnd: true,
                From.Kind: DamageEndpointKind.Attached, To.Kind: DamageEndpointKind.Attached },
        });

    // CR 303.4, 615.1. Trade the least useful possible attack for a blocker the opposing combat damage cannot kill.
    internal static double CombatWardValue(object candidate, Player self)
    {
        if (candidate is not Permanent { Controller: { } controller } creature) return 0;
        var canAttack = BlockLegality.CanAttackAfterUntap(creature, creature.ActiveEffects, withHaste: true);
        if (!ReferenceEquals(controller, self))
            return ContextOpponents.AreOpposed(self, controller) && canAttack && creature.CombatDamagePower() > 0
                ? 20 + creature.CombatDamagePower() * 10 + (CombatAbilities.HasFlying(creature) ? 5 : 0) : 0;
        return !canAttack && !CombatAbilities.HasCantBlock(creature)
            && creature.ActiveEffects?.HasRestriction(creature, CombatRestriction.CannotBlock) != true ? 10 : -100;
    }

    private static TargetPolarity? OfHostActivations(FaceDef face)
    {
        var harmful = false;
        foreach (var ability in face.Abilities)
        {
            if (ability is not ActivatedAbilityDef activation) continue;
            var polarity = OfHostInstruction(activation.Effect);
            if (polarity == TargetPolarity.Beneficial) return polarity;
            harmful |= polarity == TargetPolarity.Harmful;
        }
        return harmful ? TargetPolarity.Harmful : null;
    }

    private static TargetPolarity? OfHostInstruction(EffectDef effect)
    {
        var harmful = false;
        if (effect.DescribeRecipientChange() is { } change
            && (change.Who is Affected.AttachedHost { Attachment: Attachment.Enchanted }
                || ReturnHostRow.IncludesAura(change.Who) || AffectedGroupFamily.IsAuraGroup(change.Who)))
        {
            if (change.Helps) return TargetPolarity.Beneficial;
            harmful = true;
        }
        foreach (var step in effect.InnerEffects)
        {
            var polarity = OfHostInstruction(step);
            if (polarity == TargetPolarity.Beneficial) return polarity;
            harmful |= polarity == TargetPolarity.Harmful;
        }
        return harmful ? TargetPolarity.Harmful : null;
    }

    // -N/-N, or toughness given up for no more power than that (+2/-2 is a removal).
    private static bool Weakens(int power, int toughness) =>
        (power <= 0 && toughness <= 0) || (toughness < 0 && -toughness >= power);

    // What the static abilities of a defined Aura do to what it is attached to; null when none says.
    private static TargetPolarity? OfStatics(FaceDef face)
    {
        TargetPolarity? said = null;
        foreach (var ability in face.Abilities)
        {
            if (ability is AbilityDef.Static { Effect: { Affects: AttachedToSelector } effect })
            {
                foreach (var part in effect.Parts)
                    if (OfPart(part) is { } does) said = said is TargetPolarity.Harmful ? said : does;
            }
            else if (ability is RuleEffects.StaticCombatRule { Affects: AttachedToSelector } rule)
            {
                foreach (var change in rule.Changes)
                    if (OfRule(change) is { } does) said = said is TargetPolarity.Harmful ? said : does;
            }
            else if (ability is StaticDamagePreventionDef { Which.From.Kind: DamageEndpointKind.Attached }
                or StaticDamageRedirectionDef { Destination.Kind: DamageDestinationKind.Attached or DamageDestinationKind.RecipientController })
                said = TargetPolarity.Harmful;
        }
        return said;
    }

    private static TargetPolarity? OfPart(LayerPart part) => part switch
    {
        LayerPart.PtModify { Delta: { Power: Quantity.Constant power, Toughness: Quantity.Constant toughness } } =>
            Weakens(power.Value, toughness.Value) ? TargetPolarity.Harmful : TargetPolarity.Beneficial,
        // CR 305.6-7: one land type takes the land's own types and abilities. Several give it as many colors of mana,
        // and added basic types take nothing away.
        LayerPart.Type { Change: TypeChange.SetLandSubtypes { LandTypes.Length: 1 } } => TargetPolarity.Harmful,
        LayerPart.Type { Change: TypeChange.SetLandSubtypes } => TargetPolarity.Beneficial,
        LayerPart.Abilities { Change: AbilityChange.RemoveAllAbilities } => TargetPolarity.Harmful,
        LayerPart.Abilities { Change: AbilityChange.AddAbilities { Added: var added } } =>
            added.Any(static ability => ability is AbilityDef.Keyword { Name: "Defender" }
                || StandingGrantPolicy.HarmsBearer(ability)) ? TargetPolarity.Harmful : TargetPolarity.Beneficial,
        LayerPart.Rule { Change: var change } => OfRule(change),
        _ => null,
    };

    private static TargetPolarity? OfRule(RuleChange change) => change switch
    {
        RuleChange.CantAttack or RuleChange.CantBlock or RuleChange.CantActivate or RuleChange.CantUntapDuringStep
            or RuleChange.CantCrew or RuleChange.Goad => TargetPolarity.Harmful,
        RuleChange.CantBeBlocked or RuleChange.MaxBlockers or RuleChange.BlockCapacity => TargetPolarity.Beneficial,
        _ => null,
    };

    private static int Signed(string sign, string amount)
    {
        var value = int.TryParse(amount, out var n) ? n : 1;
        return sign == "+" ? value : -value;
    }

    private static Text Read(string name)
    {
        var oracle = EmbeddedCardRepository.Shared.GetByName(name)?.OracleText ?? "";
        var lines = DelayedReturn.Replace(Reminder.Replace(oracle, ""), ", ").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var modes = lines.Where(l => l.StartsWith('•')).ToList();
        var targeting = lines.Where(l => !l.StartsWith('•'))
            .SelectMany(l => SentenceBreak.Split(l))
            .Where(s => TargetWord.IsMatch(s))
            .ToList();
        return new Text(modes, targeting);
    }
}
