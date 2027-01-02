using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "[this source] deals N or X damage to [recipient]" (CR 120.1, 120.7): the source deals it, as it last existed if it has
/// left (CR 113.7a, 608.2h). The recipient is a chosen target (CR 115.4, 603.3d, 608.2b), "you" (CR 109.5), "that player"
/// after an event that names one, or "defending player" after an attack (CR 508.5). A creature's own attack can name the
/// player or planeswalker it is attacking (CR 508.7a, 608.2h). Optional target damage is chosen as the ability resolves
/// (CR 603.5). X is the one announced for the source's spell, and only its own entry hands it over (CR 107.3m).
/// Joined triggers can also read the source's current or last known power (CR 608.2h).
/// "That much" uses the damage actually dealt by the event (CR 120.4b, 510.2). "Each other opponent" excludes the player
/// the event names, even if that player has since left (CR 109.5, 800.4a). The source deals one noncombat batch.
/// </summary>
internal sealed partial class DamageRow : TriggerInstructionRow
{
    private const string DefendersCreature = "target creature defending player controls";
    private const string You = "you";
    private const string ThatPlayer = "that player";
    internal const string OtherOpponents = "each other opponent";
    private const string DefendingPlayer = "defending player";
    internal const string Attacked = "the player or planeswalker it's attacking";
    private const string ThatCreatureAttacks = "the player or planeswalker that creature is attacking";
    private const string Have = "have ";
    private const string Deals = SourceDamagePhrase.Deals;
    private const string Deal = SourceDamagePhrase.Deal;
    private const string XDamage = SourceDamagePhrase.AnnouncedX + SourceDamagePhrase.To;

    internal override string Id => "damage";
    internal override InstructionHost JoinedHosts => InstructionHost.Trigger | InstructionHost.Activation | InstructionHost.Spell;
    // CR 120.4, 608.2c: a fixed group is a step of its own in every host.
    internal override bool MatchesJoined(EffectDef effect, InstructionHost host) => IsFixedGroup(effect)
        || host == InstructionHost.Spell && IsCountedGroup(effect)
        || MatchesJoined(effect)
        && (host != InstructionHost.Spell || effect is EffectDef.DealDamage { Players: DamagedPlayers.You });
    internal override IReadOnlyList<string> JoinedWords { get; } = [" deals "];
    internal override bool MatchesJoined(EffectDef effect) => Matches(effect)
        && effect is EffectDef.DealDamage { Amount: QuantityDef.Fixed } damage
        && (damage.Players == DamagedPlayers.You || damage.Recipient is Affected.Target);

    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) =>
        host == InstructionHost.Spell && grammar is Grammar.Session session
            ? phrase.Text.EndsWith(SourceDamagePhrase.To + You, StringComparison.Ordinal)
                ? ReadDamage(phrase with { Text = SliceInfo.Sentence(phrase.Text) }, session) is { } damage
                    && MatchesJoined(damage, host) ? damage : null
                : ReadJoinedGroup(phrase, session, host)
            : null;

    internal override InstructionExposure Exposure { get; } =
        new(typeof(EffectDef.WhereX), InstructionHost.Spell | InstructionHost.Activation, [],
            OtherRecords: [typeof(EffectDef.DealDamage), typeof(EffectDef.DealDamageTogether)]) { Candidate = IsExposedDamageText };

    internal override bool MatchesExposed(EffectDef effect) =>
        effect.CountedDamage() is not null || IsFixedGroup(effect) || IsAnnouncedGroup(effect) || IsSentence(effect)
        || IsPerAttached(effect);

    // "Destroy all artifacts, then ~ deals damage to each creature equal to ...": counted after the step before it.
    private static bool IsCountedGroup(EffectDef effect) =>
        effect.CountedDamage() is { Recipient: Affected.Each } && effect is EffectDef.WhereX { Then: EffectDef.DealDamage };

    private static bool IsSentence(EffectDef effect) => IsTargetedGroup(effect) || IsTwoAmounts(effect);

    internal override bool AcceptsHost(EffectDef effect, InstructionHost host, IReadOnlyList<TargetSpec> targets) =>
        IsFixedGroup(effect) || IsAnnouncedGroup(effect) ? host == InstructionHost.Activation
            : IsPerAttached(effect) ? host == InstructionHost.Spell
            : IsSentence(effect) ? host is InstructionHost.Spell or InstructionHost.Activation
            : host == InstructionHost.Spell
            ? effect.CountedDamage()?.PrintedSource is not ("it" or "he" or "she")
            : effect is EffectDef.WhereX { Domain: false, Then: EffectDef.DealDamage, Amount: not (QuantityDef.SacrificedPower or QuantityDef.ExiledCardPower) };

    internal override int? TargetSlot(EffectDef effect) =>
        effect.DamageSentenceSlot ?? (effect.CountedDamage()?.Recipient as Affected.Target)?.Slot;

    internal override EffectDef? ReadExposed(Phrase phrase, Grammar.Session session)
    {
        if (phrase.Text.StartsWith("This ", StringComparison.Ordinal) || phrase.Text.StartsWith("It ", StringComparison.Ordinal))
            phrase = phrase with { Text = SliceInfo.Lower(phrase.Text) };
        if (ReadPerAttached(phrase, session) is { } perAttached) return perAttached;
        if (IsCountedDamageText(phrase.Text)) return ReadCounted(phrase, session, readsObjectAmount: true);
        if (!IsGroupDamageText(phrase.Text)) return null;
        if (ReadTargetedGroup(phrase, session) is { } targeted) return targeted;
        if (ReadTwoAmounts(phrase, session) is { } both) return both;
        return ReadDamage(phrase, session) is { } damage
            && (IsFixedGroup(damage) || IsAnnouncedGroup(damage)) ? damage : null;
    }

    internal override TriggerOffer Needs(EffectDef effect)
    {
        if (effect is EffectDef.DealDamageTogether both) return Named(both.First.PrintedSource, TriggerOffer.Source);
        var damage = effect.CountedDamage() ?? (EffectDef.DealDamage)effect;
        var needs = effect.EventAmountNeeds
            | (damage.Dealer is Affected.TriggeringPermanent
                ? TriggerOffer.DamageDealer : Named(damage.PrintedSource, TriggerOffer.Source));
        if (damage.Dealer is not Affected.TriggeringPermanent && damage.Recipient is not Affected.TriggeringPermanentController
            && damage.Amount is QuantityDef.TriggeringCreaturePower or QuantityDef.TriggeringCreatureToughness)
            needs |= damage.Amount.ObjectAmountOffer;
        if (damage.PrintedSource is "he" or "she") needs |= TriggerOffer.It;
        if (damage.Recipient is Affected.TriggeringPlayer player) needs |= NamedPlayerWords.Needs(player.Wording);
        if (damage.Recipient is Affected.Each { Filter: TriggeringPlayerPermanentSelector }
            || damage.Players == DamagedPlayers.OpponentsExceptTriggeringPlayer) needs |= TriggerOffer.Player;
        if (damage.Recipient is Affected.TriggeringPermanentController) needs |= TriggerOffer.ObjectController;
        if (damage.Recipient is Affected.TriggeringPermanentController
            && damage.Amount is QuantityDef.TriggeringEventAmount) needs |= TriggerOffer.BattlefieldCreature;
        if (damage.Recipient is Affected.TriggeringPermanent)
            needs |= TriggerOffer.BattlefieldCreature | TriggerOffer.WatchedSubject;
        if (damage is { Dealer: Affected.TriggeringPermanent, Amount: QuantityDef.Fixed, Players: DamagedPlayers.None })
            needs |= TriggerOffer.WatchedSubject;
        if (damage.Recipient is Affected.AttackedByIt) needs |= TriggerOffer.Attack;
        if (damage.Players == DamagedPlayers.DefendingPlayer
            || damage.Recipient is Affected.Each { OfDefendingPlayer: true }) needs |= TriggerOffer.DefendingPlayer;
        if (effect is EffectDef.DealDamage && damage.Amount == QuantityDef.AnnouncedX) needs |= TriggerOffer.AnnouncedX;
        return needs;
    }

    internal override bool Records(EffectDef effect) =>
        effect is EffectDef.DealDamage || effect.CountedDamage() is not null || IsTwoAmounts(effect);

    internal override bool Matches(EffectDef effect) => IsFixedGroup(effect) || IsSentence(effect) || IsPerAttached(effect)
        || effect.CountedDamage() is not null
        || effect is EffectDef.DealDamage
    {
        Dealer: Affected.TriggeringPermanent,
        Amount: QuantityDef.TriggeringCreaturePower,
        Recipient: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null }, PrintedSource: null,
        Players: DamagedPlayers.None, TrampleExcessToController: false,
    } || effect is EffectDef.DealDamage
    {
        Dealer: Affected.TriggeringPermanent, Amount: QuantityDef.Fixed, Recipient: null, PrintedSource: null,
        Players: DamagedPlayers.Opponents, TrampleExcessToController: false,
    } || effect is EffectDef.DealDamage
    {
        Dealer: Affected.TriggeringPermanent, Amount: QuantityDef.Fixed,
        Recipient: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null }, PrintedSource: null or "it",
        Players: DamagedPlayers.None, TrampleExcessToController: false,
    } || effect is EffectDef.DealDamage
    {
        Dealer: Affected.TriggeringPermanent, Amount: QuantityDef.TriggeringCombatDamage, PrintedSource: "it",
        Recipient: Affected.Target { Slot: 0, JoinedSource: null, Distributive: false }
            or Affected.Each { Filter: TriggeringPlayerPermanentSelector },
        Players: DamagedPlayers.None, TrampleExcessToController: false,
    } || effect is EffectDef.DealDamage
    {
        Dealer: Affected.TriggeringPermanent, Amount: QuantityDef.TriggeringEventAmount, PrintedSource: "it",
        Recipient: Affected.TriggeringPermanentController or Affected.Target { Slot: 0, JoinedSource: null, Distributive: false },
        Players: DamagedPlayers.None, TrampleExcessToController: false,
    } || effect is EffectDef.DealDamage
    {
        Dealer: null, TrampleExcessToController: false, PrintedSource.Length: > 0,
    } damage
        && damage.Amount is not (QuantityDef.TargetPower or QuantityDef.SacrificedPower or QuantityDef.SacrificedManaValue
            or QuantityDef.TriggeringPermanentManaValue)
        && (damage.Amount is QuantityDef.TriggeringCastKickerCount
            || SourceDamagePhrase.IsRead(damage.Amount, sourcePower: true, eventDamage: true))
        && (damage is
            { Recipient: Affected.Target { Slot: 0, JoinedSource: null, Distributive: false }, Players: DamagedPlayers.None }
            or { Recipient: Affected.TriggeringPlayer, Players: DamagedPlayers.None }
            or { Recipient: Affected.TriggeringPermanentController { PrintedReference: not null }, Players: DamagedPlayers.None }
            or { Recipient: Affected.TriggeringPermanent,
                Players: DamagedPlayers.None, Amount: QuantityDef.TriggeringEventAmount }
            or { Recipient: Affected.Each { Filter: TriggeringPlayerPermanentSelector },
                Amount: QuantityDef.TriggeringCombatDamage or QuantityDef.Fixed }
            or { Recipient: null, Players: DamagedPlayers.Each,
                Amount: QuantityDef.TriggeringEventAmount { Kind: TriggerAmountKind.DamageReceived } }
            or { Recipient: Affected.AttackedByIt or Affected.TriggeringPermanent, Players: DamagedPlayers.None, Amount: QuantityDef.Fixed }
            or { Recipient: null, Players: DamagedPlayers.You or DamagedPlayers.DefendingPlayer, Amount: not QuantityDef.SourcePower }
            or { Recipient: null, Players: DamagedPlayers.Opponents, Amount: QuantityDef.SourcePower or QuantityDef.SourceCounters }
            or { Recipient: null, Players: DamagedPlayers.OpponentsExceptTriggeringPlayer, Amount: QuantityDef.Fixed }
            || damage is { Recipient: null, Players: DamagedPlayers.OpponentsExceptTriggeringPlayer } other
                && QuantityDef.TriggeringEventAmount.IsCombatDamage(other.Amount));

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        IsSentence(effect) ? TakesSentence(effect, targets) : (effect.CountedDamage() ?? (EffectDef.DealDamage)effect).Recipient is Affected.Target
            ? targets is [var target] && (SourceDamagePhrase.IsDamageable(target, upToOne: true)
                    || target == TargetSpec.CreatureDefendingPlayerControls
                    || effect is EffectDef.DealDamage { Amount: var amount }
                        && QuantityDef.TriggeringEventAmount.IsDamage(amount) && target.Filter is TriggeringPlayerPermanentSelector)
                && (effect is not EffectDef.WhereX || target is { CountIsX: false, MaximumQuantity: null, Filter.ReadsAnnouncedX: false })
            : targets.Count == 0;

    internal override bool Joins(EffectDef effect) => effect is EffectDef.DealDamage
        { Amount: QuantityDef.SourcePower or QuantityDef.SourceCounters or QuantityDef.TriggeringCombatDamage or QuantityDef.TriggeringEventAmount };

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        effect is not EffectDef.DealDamage { Amount: QuantityDef.SourceCounters }
        && (effect is not EffectDef.DealDamage { Recipient: Affected.TriggeringPlayer { SaysThem: true } }
            || trigger is TriggerDef.EachUpkeep { NamesEachPlayer: true })
        && (effect is not EffectDef.DealDamage { Recipient: Affected.TriggeringPermanentController { PrintedReference: { } reference } }
            || trigger is TriggerDef.WatchedDamage
                || trigger is TriggerDef.BlockChange && reference == "that creature's controller"
                && effect is EffectDef.DealDamage { Amount: QuantityDef.Fixed }
            || trigger is TriggerDef.BecomesTapped tap && tap.NamesControllerAs(reference)
                && effect is EffectDef.DealDamage { Amount: QuantityDef.Fixed }
            || trigger is TriggerDef.ObjectLeaves { OneOrMore: false } leaves && leaves.NamesControllerAs(reference)
                && (effect is not EffectDef.DealDamage { Amount: QuantityDef.TriggeringCreaturePower or QuantityDef.TriggeringCreatureToughness }
                    || TriggerDef.ObjectLeaves.OnlyType(leaves.What, Cards.Types.CardType.Creature)))
        && (effect is not EffectDef.DealDamage { Dealer: Affected.TriggeringPermanent } damage
            || trigger is TriggerDef.WatchedDamage && damage.Amount is QuantityDef.TriggeringEventAmount
            || TriggerProduct.OffersOf(trigger).HasFlag(TriggerOffer.CombatDamageAmount)
                == (damage.Amount is QuantityDef.TriggeringCombatDamage))
        && (effect is not EffectDef.DealDamage { Dealer: Affected.TriggeringPermanent, Players: DamagedPlayers.Opponents }
            || trigger is TriggerDef.BecomesTapped { Attached: "equipped creature" })
        && (effect is not EffectDef.DealDamage { Recipient: Affected.AttackedByIt { SaysThatCreature: false } }
            || trigger.Referent == Referent.Source || TriggerProduct.OffersOf(trigger).HasFlag(TriggerOffer.WatchedSubject))
        && (effect is not EffectDef.DealDamage { Amount: QuantityDef.SourcePower or QuantityDef.SourceToughness }
            || trigger is not (TriggerDef.SelfCast or TriggerDef.SelfCycles));

    // CR 603.5: the target was chosen as the ability was put on the stack.
    internal override bool MayBeOptional(EffectDef effect) =>
        effect is EffectDef.DealDamage { Recipient: Affected.Target, Amount: QuantityDef.Fixed or QuantityDef.TriggeringCombatDamage or QuantityDef.TriggeringCastKickerCount }
        || effect.CountedDamage() is { Recipient: Affected.Target } && effect is EffectDef.WhereX { Then: EffectDef.DealDamage }
        || effect is EffectDef.DealDamage
        { Recipient: Affected.Each, Amount: QuantityDef.Fixed, Dealer: null, TrampleExcessToController: false };

    internal override string OptionalWords(string words) => OptionalDamageWords(words);

    private static string OptionalDamageWords(string words)
    {
        var at = words.IndexOf(Deals, StringComparison.Ordinal);
        return Have + words[..at] + Deal + words[(at + Deals.Length)..];
    }

    /// <summary>Whether the words may bind X: the announced one, which no "where X is" defines (CR 107.3m).</summary>
    internal static bool MayBindX(string frame) =>
        !frame.Contains("where X is", StringComparison.Ordinal)
        && (frame.Contains(Deals + XDamage, StringComparison.Ordinal) || frame.Contains(Deal + XDamage, StringComparison.Ordinal));

    internal static bool ReadsAnnouncedX(TriggeredAbilityDef frame) =>
        frame.Effect is EffectDef.DealDamage { Amount: var amount } && amount == QuantityDef.AnnouncedX
        && WatchedEventPartition.Matches(frame);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        (IsCountedDamageText(phrase.Text) ? ReadCounted(phrase, session) : null) ?? ReadDamage(phrase, session);

    private const string KickedDamage = "damage to any target equal to the number of times that spell was kicked";
    private const string ThatAmount = " that amount of damage to ";
    private const string ThatMuch = " that much damage to ";

    private static EffectDef.DealDamage? ReadDamage(Phrase phrase, Grammar.Session session, bool counted = false)
    {
        var text = phrase.Text;
        if (text.EndsWith(KickedDamage, StringComparison.Ordinal))
        {
            var head = text[..^KickedDamage.Length];
            var haveSource = head.StartsWith(Have, StringComparison.Ordinal) && head.EndsWith(Deal, StringComparison.Ordinal);
            var dealer = haveSource ? head[Have.Length..^Deal.Length]
                : head.EndsWith(Deals, StringComparison.Ordinal) ? head[..^Deals.Length] : null;
            return dealer is not null && SelfReference.IsWholeReference(dealer, phrase.Card)
                ? new(new Affected.Target(session.DeclareTarget(TargetSpec.AnyTarget())), new QuantityDef.TriggeringCastKickerCount())
                    { PrintedSource = dealer }
                : null;
        }
        if (text.Contains(ThatAmount, StringComparison.Ordinal))
            return ReadDamage(phrase with { Text = text.Replace(ThatAmount, ThatMuch, StringComparison.Ordinal) }, session, counted)
                is { Amount: QuantityDef.TriggeringEventAmount } reflected ? reflected with { SaysThatAmount = true } : null;
        // "have it deal 2" after "you may", "it deals 2" otherwise: the frame prints back which.
        var have = text.StartsWith(Have, StringComparison.Ordinal);
        var entrantOrDepartedCreatureDealsItsPower = phrase.Referent is Referent.TriggeringPermanent or Referent.None
            && text.StartsWith("it" + Deals + SourceDamagePhrase.ObjectDamage + ObjectAmountWords.ItsPower + " to ", StringComparison.Ordinal);
        if (SourceDamagePhrase.Read(have ? text[Have.Length..] : text, have ? Deal : Deals,
                sourcePower: !have, card: phrase.Card, triggeringPossessive: entrantOrDepartedCreatureDealsItsPower,
                eventAmount: phrase.EventAmount) is not var (source, amount, recipient))
            return null;
        // "It" names the source only where the event or preceding instruction established it (CR 603.2, 608.2c).
        if (entrantOrDepartedCreatureDealsItsPower)
        {
            return SourceDamagePhrase.TargetOf(recipient, phrase.Card, session, upToOne: false) is { } damaged
                ? new EffectDef.DealDamage(new Affected.Target(session.DeclareTarget(damaged)),
                    amount, new Affected.TriggeringPermanent())
                : null;
        }

        if (!have && source == "it" && phrase.Referent == Referent.TriggeringPermanent
            && amount is QuantityDef.Fixed && recipient == "any target")
            return new EffectDef.DealDamage(new Affected.Target(session.DeclareTarget(TargetSpec.AnyTarget())),
                amount, new Affected.TriggeringPermanent());

        if (!have && source == "it" && phrase.Referent == Referent.TriggeringPermanent
            && amount is QuantityDef.Fixed && recipient == "each opponent")
            return new EffectDef.DealDamage(DamagedPlayers.Opponents, amount, new Affected.TriggeringPermanent());

        // "He" and "she" deal a counted amount or damage to a whole group.
        var pronoun = source == "it" || source is "he" or "she"
            && (counted || !have && amount is QuantityDef.Fixed && ReadGroup(source, amount, recipient) is not null);
        var named = pronoun ? phrase.Referent is Referent.Source or Referent.DepartedSource
            : SelfReference.IsWholeReference(source, phrase.Card);
        var namedDealer = source == "it" && phrase.Referent == Referent.TriggeringPermanent
            && (amount is QuantityDef.TriggeringEventAmount
                || amount is QuantityDef.TriggeringCombatDamage && recipient.EndsWith(" that player controls", StringComparison.Ordinal))
            ? new Affected.TriggeringPermanent() : null;
        if (!named && namedDealer is null) return null;

        if (!have && counted && recipient == "each opponent")
            return new EffectDef.DealDamage(DamagedPlayers.Opponents, amount) { PrintedSource = source };
        if ((counted ? !have : amount is QuantityDef.Fixed || amount == QuantityDef.AnnouncedX) && ReadGroup(source, amount, recipient) is { } groupDamage)
            return groupDamage;
        // CR 603.2: "that player" of a fixed number is the player the event named.
        if (!have && recipient == ThatPlayersCreatures && amount is QuantityDef.Fixed)
            return new EffectDef.DealDamage(ThatPlayers(), amount) { PrintedSource = source };
        if (recipient is Attacked or ThatCreatureAttacks) return !have && amount is QuantityDef.Fixed
            && (recipient == Attacked || phrase.Referent == Referent.TriggeringPermanent)
            ? new EffectDef.DealDamage(new Affected.AttackedByIt { SaysThatCreature = recipient == ThatCreatureAttacks },
                amount) { PrintedSource = source } : null;
        if (amount is QuantityDef.SourceCounters && (phrase.Referent != Referent.Source || recipient != "each opponent"))
            return null;
        if (recipient == "each opponent" && amount is QuantityDef.SourcePower or QuantityDef.SourceCounters)
            return new EffectDef.DealDamage(DamagedPlayers.Opponents, amount) { PrintedSource = source };
        if (amount is QuantityDef.TriggeringEventAmount { Kind: TriggerAmountKind.DamageReceived } && recipient == "each player")
            return new EffectDef.DealDamage(DamagedPlayers.Each, amount) { PrintedSource = source };
        if (QuantityDef.TriggeringEventAmount.IsDamage(amount))
        {
            if (amount is QuantityDef.TriggeringCombatDamage && recipient == "each creature that player controls")
                return new EffectDef.DealDamage(new Affected.Each(new TriggeringPlayerPermanentSelector(Cards.Types.CardType.Creature)),
                    amount, namedDealer) { PrintedSource = source };
            var controlled = recipient switch
            {
                "target creature that player controls" => TargetSpec.CreatureThatPlayerControls,
                "target planeswalker that player controls" => TargetSpec.PlaneswalkerThatPlayerControls,
                _ => null,
            };
            if (controlled is not null)
                return new EffectDef.DealDamage(new Affected.Target(session.DeclareTarget(controlled)), amount, namedDealer) { PrintedSource = source };
            if (namedDealer is not null && amount is QuantityDef.TriggeringCombatDamage) return null;
        }
        if (phrase.Referent == Referent.TriggeringPermanent && recipient is "it" or "that creature"
            && amount is QuantityDef.Fixed or QuantityDef.TriggeringEventAmount && namedDealer is null)
            return new EffectDef.DealDamage(new Affected.TriggeringPermanent(recipient), amount) { PrintedSource = source };
        if (recipient == DefendersCreature && amount is QuantityDef.Fixed)
            return new EffectDef.DealDamage(new Affected.Target(session.DeclareTarget(TargetSpec.CreatureDefendingPlayerControls)),
                amount) { PrintedSource = source == "it" && phrase.Referent == Referent.Source ? null : source };
        if (recipient == You) return new EffectDef.DealDamage(DamagedPlayers.You, amount) { PrintedSource = source };
        if (recipient == DefendingPlayer)
            return new EffectDef.DealDamage(DamagedPlayers.DefendingPlayer, amount) { PrintedSource = source };
        if (recipient == OtherOpponents)
            return !have && (amount is QuantityDef.Fixed || QuantityDef.TriggeringEventAmount.IsCombatDamage(amount))
                ? new EffectDef.DealDamage(DamagedPlayers.OpponentsExceptTriggeringPlayer, amount) { PrintedSource = source }
                : null;
        if (recipient is "that creature's controller" or "its controller" && !have
            && phrase.Referent == Referent.TriggeringPermanent && amount is QuantityDef.TriggeringEventAmount)
            return new EffectDef.DealDamage(new Affected.TriggeringPermanentController
            {
                PrintedReference = recipient == "its controller" && namedDealer is not null ? null : recipient,
            },
                amount, namedDealer) { PrintedSource = source };
        if (recipient is NamedPlayerWords.DamageSourceController or NamedPlayerWords.DamageSpellController
            && amount is QuantityDef.TriggeringEventAmount && namedDealer is null)
            return new EffectDef.DealDamage(new Affected.TriggeringPlayer(Wording: recipient == NamedPlayerWords.DamageSourceController
                ? EventPlayerWording.DamageSourceController : EventPlayerWording.DamageSpellController), amount) { PrintedSource = source };
        if (recipient == NamedPlayerWords.TargetingController)
            return !have && amount is QuantityDef.Fixed
                ? new EffectDef.DealDamage(new Affected.TriggeringPlayer(Wording: EventPlayerWording.TargetingController), amount)
                    { PrintedSource = source }
                : null;
        if (recipient is ThatPlayer or "them")
            return new EffectDef.DealDamage(new Affected.TriggeringPlayer(SaysThem: recipient == "them"), amount) { PrintedSource = source };
        if (!have && WatchedDepartureRow.ControllerReference(recipient))
            return new EffectDef.DealDamage(new Affected.TriggeringPermanentController { PrintedReference = recipient }, amount)
                { PrintedSource = source };
        return SourceDamagePhrase.TargetOf(recipient, phrase.Card, session, upToOne: true) is { } target
            ? new EffectDef.DealDamage(new Affected.Target(session.DeclareTarget(target)), amount, namedDealer) { PrintedSource = source }
            : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer)
    {
        if (effect is EffectDef.WhereX bound && bound.CountedDamage() is { } hit) return RenderCounted(bound, hit, renderer);
        if (effect is EffectDef.DealDamageTogether both) return IsTwoAmounts(both) ? RenderTwoAmounts(both, renderer) : null;
        if (effect is not EffectDef.DealDamage damage) return null;
        if (damage.Amount is QuantityDef.TriggeringCastKickerCount)
            return damage.Recipient is Affected.Target { Slot: var slot } && renderer.Target(slot) == TargetSpec.AnyTarget()
                ? damage.PrintedSource + Deals + KickedDamage : null;
        var words = RecipientWords(damage, renderer) is { } recipient
            ? SourceDamagePhrase.Print(damage.PrintedSource ?? "it", damage.Amount,
                damage.PerAttached is null ? recipient : recipient + ForEachAura, sourcePower: true,
                eventDamage: true,
                triggeringPossessive: damage.Dealer is Affected.TriggeringPermanent)
            : null;
        return damage.SaysThatAmount ? words?.Replace(ThatMuch, ThatAmount, StringComparison.Ordinal) : words;
    }

    // A counted sweep of two card types says "each" of both, as a fixed one does.
    private static string? RecipientWords(EffectDef.DealDamage damage, IRenderer renderer, bool counted = false) =>
        damage.Recipient is Affected.ControlledByTarget controlled ? ControlledWords(controlled, renderer, named: null)
            : damage.Recipient is Affected.Each { Filter: TriggeringPlayerPermanentSelector } ? ThatPlayersCreatures
            : damage.Recipient is Affected.Each group ? GroupWords(group, damage, splitTypes: counted || IsFixedGroup(damage))
            : damage.Players == DamagedPlayers.Each ? "each player"
            : damage.Players == DamagedPlayers.Opponents ? "each opponent"
            : damage.Players == DamagedPlayers.You ? You
            : damage.Players == DamagedPlayers.DefendingPlayer ? DefendingPlayer
            : damage.Players == DamagedPlayers.OpponentsExceptTriggeringPlayer ? OtherOpponents
            : damage.Recipient is Affected.TriggeringPlayer named ? named.Wording switch
            {
                EventPlayerWording.DamageSourceController => NamedPlayerWords.DamageSourceController,
                EventPlayerWording.DamageSpellController => NamedPlayerWords.DamageSpellController,
                EventPlayerWording.TargetingController => NamedPlayerWords.TargetingController,
                _ => named.SaysThem ? "them" : ThatPlayer,
            }
            : damage.Recipient is Affected.TriggeringPermanentController controller
                ? controller.PrintedReference ?? "its controller"
            : damage.Recipient is Affected.TriggeringPermanent namedObject ? namedObject.PrintedReference
            : damage.Recipient is Affected.AttackedByIt attacked ? attacked.SaysThatCreature ? ThatCreatureAttacks : Attacked
            : damage.Recipient is Affected.Target chosen ? renderer.Target(chosen.Slot).Description
            : null;
}
