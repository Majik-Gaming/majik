using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// The triggered frame, "When/Whenever/At [event], [effect]." (CR 603.1): the event is one trigger phrase family's
/// record, the effect one sentence the grammar reads, and the targets are those the sentence names, chosen as the ability
/// is put on the stack (CR 603.3d). The head ends at the one comma where both halves read whole; two readings of one line
/// are an error. An intervening "if" (CR 603.4) is the one slot <see cref="TriggeredAbilityDef.If"/>: the words after the head
/// that start with "if " are cut at each following comma into a condition one of the condition families reads and prints back,
/// and an effect the grammar reads. A condition about the source itself (<see cref="ConditionDef.AsksTheSource"/>) needs a
/// product row that can read the original object. A departure uses only condition rows whose subjects can be read
/// both as the objects leave and on resolution (CR 603.10a). An "if" anywhere else belongs to the
/// effect (CR 608.2c) and fills nothing here. "You may draw a card" fills the optional slot (CR 603.5).
/// A counted entry damage instruction, an attack partition or a counted exile can bind X to its printed resolution quantity
/// (CR 107.3m, 608.2h). A line with an unbound X or words no record carries stays unread.
/// An ability word or flavor word before a dash is kept to print the line back (CR 207.2c, 207.2d); a keyword
/// there is not read.
/// </summary>
public sealed partial class TriggeredFrameFamily : INodeFamily<TriggeredAbilityDef>
{
    // A final quote has its own full stop (CR 111.3). The instruction reader owns its contents and punctuation.
    [GeneratedRegex(@"^(?:(?<word>[A-Z][A-Za-z' -]+?(?: [0-9]+)?) — )?(?<body>(?:When|Whenever|At) [^\r\n—]+)(?:\.|(?<=[""']))$")]
    private static partial Regex Printed();

    // CR 107.3m and 608.2h: the effect must define X.
    [GeneratedRegex(@"\bX\b")]
    private static partial Regex VariableX();

    private const string Comma = ", ";
    private const string OnceEachTurn = " This ability triggers only once each turn.";

    private const string FamilyId = "frame.triggered";

    public string Id => FamilyId;

    public NodeKind Kind => NodeKind.Ability;

    public Type NodeType => typeof(TriggeredAbilityDef);

    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 603.1", "CR 603.2", "CR 603.3", "CR 603.3d", "CR 608.2b",
        "CR 207.2c", "CR 207.2d");

    public TriggeredAbilityDef? Read(Phrase phrase, IGrammar grammar)
    {
        var limited = phrase.Text.EndsWith(OnceEachTurn, StringComparison.Ordinal);
        if (limited)
            phrase = phrase with { Text = phrase.Text[..^OnceEachTurn.Length] };
        if (!limited && GroupedOpponentModalPartition.Read(phrase) is { } modal) return modal;
        if (Printed().Match(phrase.Text) is not { Success: true } m) return null;
        // CR 301, 302, 113.3: an instant or sorcery has no ability that triggers from the battlefield.
        if (phrase.Card is { } card && (LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery"))
            && !TriggerProduct.AllowsNonpermanentHost(m.Groups["body"].ValueSpan)) return null;
        var word = m.Groups["word"].Success ? m.Groups["word"].Value : null;
        if (word is not null && IsRestrictingWord(word)) return null;
        if (!limited && HandCastLibraryRevealPartition.Read(phrase.Text) is { } reveal) return reveal;
        if (!limited && LeavesDamageDrawPartition.Read(phrase.Text, phrase.Card) is { } leaving) return leaving;
        var body = m.Groups["body"].Value;
        var hasX = VariableX().IsMatch(body);
        if (hasX)
        {
            if (!limited && word is null && AttackSubtypeTokenDamagePartition.Read(phrase, body, grammar) is { } attack) return attack;
            if (!limited && word is null && SelfEntryOrAttackExileCountPartition.Read(phrase, body, grammar) is { } exiles) return exiles;
            if (!body.EndsWith(ArtifactManaValueAttackPartition.EffectText, StringComparison.Ordinal)
                && !TriggeredDamageEffectFamily.MayBindX(body) && !DamageRow.MayBindX(body) && !WhereXRow.MayBindX(body)
                && !body.Contains(", look at the top X cards of your library, where X is ", StringComparison.Ordinal)
                && !MayPayRow.MayBindX(body) && !PutIntoLibraryRow.MayBindX(body) && !GroupRemovalRow.MayBindX(body) && !CreatureTokenEffectFamily.MayBindSize(body)
                && !body.Contains(GraveyardTargetPhrase.AnnouncedWords, StringComparison.Ordinal)
                && !body.Contains(", create X ", StringComparison.Ordinal)) return null;
        }
        (TriggeredAbilityDef Node, IReadOnlyList<TargetSpec> Targets)? found = null;
        // The event and the effect are cut at a comma outside the quote.
        var quote = QuotedAbility.OpeningOf(body);
        if (quote < 0 && hasX) quote = body.IndexOf('"');
        for (var cut = body.IndexOf(Comma, StringComparison.Ordinal); cut > 0 && (quote < 0 || cut < quote);
             cut = body.IndexOf(Comma, cut + 1, StringComparison.Ordinal))
        {
            if (ReadCut(phrase, body[..cut], body[(cut + Comma.Length)..], word) is not { } read) continue;
            // Singular "When" and "Whenever" observe the same entry (CR 603.1, 603.6a).
            // A non-self entry spelled "When" must have the product's game for the complete frame.
            if (read.Node.When is TriggerDef.ObjectEnters { SaysWhen: true }
                && !WatchedEventPartition.Matches(read.Node)) continue;
            if (hasX && !ArtifactManaValueAttackPartition.Matches(read.Node) && read.Node.Effect is not EffectDef.DealDamage { Dealer: Affected.TriggeringPermanent,
                    Amount: QuantityDef.CountOf } && !DamageRow.ReadsAnnouncedX(read.Node) && !WhereXRow.Binds(read.Node)
                && !MayPayRow.Binds(read.Node) && !GroupRemovalRow.BindsAnnouncedX(read.Node)
                && !ReturnFromGraveyardRow.BindsX(read.Node) && !PutIntoLibraryRow.BindsX(read.Node.Effect)
                && !AttackHistoryExileRow.Matches(read.Node)
                && read.Node.Effect is not EffectDef.LookAssignments { Count: QuantityDef.InView or QuantityDef.Scaled { Inner: QuantityDef.InView } }
                && !CreatureTokensRow.BindsCount(read.Node) && !TokensTogetherRow.BindsCount(read.Node)
                && read.Node.Effect is not EffectDef.CreateCreatureTokens { BodySize: QuantityDef.TriggeringCastManaSpent }
                && !(read.Targets.Any(target => target.MaximumQuantity is not null) && WatchedEventPartition.Matches(read.Node)))
                continue;
            if (found is { } first && first.Node != read.Node)
                throw new Grammar.ConflictException(phrase.Text, [Id, Id]);
            found = read;
        }

        if (found is not { } result || limited && !result.Node.When.SupportsOnceEachTurn) return null;
        foreach (var target in result.Targets) grammar.DeclareTarget(target);
        return limited ? result.Node with { OnceEachTurn = true } : result.Node;
    }

    /// <summary>The word before a dash is a keyword that says when the ability works or is used, not an ability word or a
    /// flavor word (CR 207.2c, 207.2d): a line read without it would lose that.</summary>
    internal static bool IsRestrictingWord(string word) => word == SpeedRules.MaxSpeed || word == BoastAbility.Keyword
        || (!ActivatedFrameFamily.IsAbilityWord(word) && KeywordNames.TryCanonical(word, out _));

    private const string IfWord = "if ";
    private const string MayWords = "you may ";
    private const string OptionalDiscard = "you may discard a card. If you do, ";
    private const string HaveItFight = "have it fight " + QuotedAbility.GranterMark;
    private const string FightGranterWords = MayWords + HaveItFight;

    // Each cut is read in a session of its own, so a cut that does not read leaves no target behind.
    private static (TriggeredAbilityDef Node, IReadOnlyList<TargetSpec> Targets)? ReadCut(Phrase phrase, string head, string effect,
        string? word)
    {
        // "if it wasn't put onto the battlefield with this ability" is a qualification of the entry and no condition of the
        // board: the clause is read whole with what follows it.
        if (!effect.StartsWith(IfWord, StringComparison.Ordinal)
            || TriggerProduct.OwnEventRows.Any(row => row.ReadsItsOwnIf(effect)))
            return ReadEffect(phrase, head, effect, word, condition: null);

        // CR 603.4: "[head], if [condition], [effect]" cut at each comma after the "if"; each cut is a reading of its own.
        var rest = effect[IfWord.Length..];
        (TriggeredAbilityDef Node, IReadOnlyList<TargetSpec> Targets)? found = null;
        for (var cut = rest.IndexOf(Comma, StringComparison.Ordinal); cut > 0;
             cut = rest.IndexOf(Comma, cut + 1, StringComparison.Ordinal))
        {
            if (ConditionPhrases.Condition(rest[..cut], phrase.Card, onAttack: true, withEventObject: true, intervening: true) is not { } condition
                || ReadEffect(phrase, head, rest[(cut + Comma.Length)..], word, condition) is not { } read
                || !TriggerProduct.HasCompatibleAmount(read.Node)) continue;
            if (found is { } first && first.Node != read.Node)
                throw new Grammar.ConflictException(phrase.Text, [FamilyId, FamilyId]);
            found = read;
        }

        return found;
    }

    // CR 603.4, 603.10a. Use the same event/condition compatibility as the watched product.
    private static bool CanAsk(TriggerDef trigger, ConditionDef condition)
    {
        var on = TriggerProduct.EventOf(trigger);
        if (DepartingPermanentConditionRow.NamesDepartingObject(condition))
            return on is not null && TriggerProduct.Asks(on, trigger, condition);
        return on is not { LooksBack: true } || TriggerProduct.Asks(on, trigger, condition);
    }

    internal static TriggeredAbilityDef? ReadModal(Phrase phrase)
    {
        var choice = phrase.Text.IndexOf(", choose ", StringComparison.Ordinal);
        if (choice < 0 || !ModalAbilityInstructions.HasModes(phrase.Text.AsSpan(choice))) return null;
        if (Printed().Match(phrase.Text[..choice] + ".") is not { Success: true } match) return null;
        var word = match.Groups["word"].Success ? match.Groups["word"].Value : null;
        if (word is not null && IsRestrictingWord(word)) return null;
        var body = match.Groups["body"].Value;
        if (phrase.Card is { } card && (LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery"))
            && !TriggerProduct.AllowsNonpermanentHost(body)) return null;

        var effect = phrase.Text[(choice + Comma.Length)..];
        var session = Grammar.Engine.Start(phrase.Card);
        if (session.Read<TriggerDef>(NodeKind.Trigger, new Phrase(body, phrase.Card)) is { } trigger)
            return ModalAbilityInstructions.ReadTrigger(phrase, trigger, effect, word, null);

        var cut = body.IndexOf(", if ", StringComparison.Ordinal);
        if (cut < 0 || session.Read<TriggerDef>(NodeKind.Trigger, new Phrase(body[..cut], phrase.Card)) is not { } conditional
            || ConditionPhrases.Condition(body[(cut + ", if ".Length)..], phrase.Card,
                onAttack: true, withEventObject: true, intervening: true) is not { } condition
            || DepartingPermanentConditionRow.NamesDepartingObject(condition)
                && !CanAsk(conditional, condition)) return null;
        return ModalAbilityInstructions.ReadTrigger(phrase, conditional, effect, word, condition);
    }

    internal static string RenderModalHead(TriggeredAbilityDef frame)
    {
        var renderer = Grammar.Engine.Start();
        var word = frame.Word is null ? "" : frame.Word + " — ";
        var condition = frame.If is null ? "" : Comma + IfWord + ConditionPhrases.PrintIntervening(frame.If, renderer);
        return word + renderer.Render(NodeKind.Trigger, frame.When) + condition;
    }

    private static (TriggeredAbilityDef Node, IReadOnlyList<TargetSpec> Targets)? ReadEffect(Phrase phrase, string head, string effect,
        string? word, ConditionDef? condition)
    {
        var session = Grammar.Engine.Start(phrase.Card);
        if (session.Read<TriggerDef>(NodeKind.Trigger, new Phrase(head, phrase.Card)) is not { } trigger) return null;
        if (condition is not null && !CanAsk(WatchedDepartureRow.WithSourceZone(trigger, condition), condition)) return null;
        // Casts are a row of the product. Older owners retain their proof partitions.
        if (trigger is TriggerDef.SpellCast spellCast)
        {
            var cast = WatchedEventPartition.Read(phrase, Grammar.Engine.Start(phrase.Card), trigger, effect, word, condition);
            if (cast is not null || spellCast.Nth is not null
                || spellCast.TargetsAtCast is not TriggerDef.SpellCast.AnnouncedTargetTest.None
                || spellCast.ManaValue is not null) return cast;
        }
        // An unfiltered controller cast needs a whole-line partition with its own proof.
        if (trigger is TriggerDef.SpellCast { Who: TriggerPlayer.You, Spell: null, SaysWhen: false })
            return CastManaValueBouncePartition.Read(trigger, effect, word, condition);
        // The product checks that the event carries the object the condition needs (CR 603.4, 608.2h).
        if (condition is { AsksTheSource: true } or { AsksTheEventObject: true })
            return WatchedEventPartition.Read(phrase, session, trigger, effect, word, condition);
        // These events have no older owners. An entry has several, asked first.
        if (TriggerProduct.WatchedOnly(trigger) is not null
            || TriggerProduct.EventOf(trigger) is { RoutesThroughWatchedProduct: true }
            || trigger is TriggerDef.EachUpkeep or TriggerDef.ObjectLeaves or TriggerDef.ObjectAttacks { Host: not null }
                or TriggerDef.AttachedCreatureHitsAPlayer
            || WatchedCombatDamageRow.NeedsProduct(trigger))
            return WatchedEventPartition.Read(phrase, session, trigger, effect, word, condition);
        if (EntersTakeAndStopPartition.Read(new Phrase(effect, phrase.Card), session, trigger, word, condition) is { } taking)
            return taking;
        var after = new TriggeredWordsAfter(trigger, effect, word, condition, phrase);
        foreach (var row in TriggerProduct.OwnEventRows)
            if (row.Read(after) is { } own) return (own, own.Targets.ToArray());
        // CR 603.8: a state trigger has the instruction of its row and no other.
        if (trigger is TriggerDef.SelfCounterState) return null;
        // Pack tactics is proved with the attacking hand entry only.
        if (condition is { AsksTheAttack: true }) return null;
        if (effect == ArtifactManaValueAttackPartition.EffectText)
            return ArtifactManaValueAttackPartition.Read(trigger, word, condition);
        if (effect.StartsWith(DeathGainControlPartition.Prefix, StringComparison.Ordinal))
            return ExpendArtifactControlPartition.Read(new Phrase(effect, phrase.Card), session, trigger, word, condition)
                ?? DeathGainControlPartition.Read(trigger, effect, word, condition)
                ?? WatchedEventPartition.Read(phrase, session, trigger, effect, word, condition);
        // CR 603.3a, 608.2d. This instruction only needs the resolving controller, like any
        // sequence it is a step of. Give the product the pair before the older cast-only readers.
        if (effect.Contains(PutOwnedCommanderEffectFamily.CommandZone, StringComparison.Ordinal)
            && WatchedEventPartition.Read(phrase, session, trigger, effect, word, condition) is { } commanderMove)
            return commanderMove;
        if (trigger is TriggerDef.SpellCast { IsNoncreatureOrDragon: true })
        {
            if (word is not null || condition is not null
                || FixedOpponentDamage.Read(new Phrase(effect, phrase.Card)) is not { } opponentDamage)
                return null;

            var frame = new TriggeredAbilityDef(trigger, opponentDamage);
            return TriggeredLineFamily.IsFilteredCastOpponentDamage(frame) ? (frame, []) : null;
        }
        // A subtype group's hit uses the product after rows with their own complete wording have had a chance.
        if (trigger is TriggerDef.YourCreatureSubtypeGroupHitsAPlayer)
            return WatchedEventPartition.Read(phrase, Grammar.Engine.Start(phrase.Card), trigger, effect, word, condition);
        if (effect.EndsWith(PutOwnedCommanderEffectFamily.HasteAndReturn, StringComparison.Ordinal)
            && session.Read<EffectDef.PutOwnedCommander>(NodeKind.Effect, new Phrase(effect, phrase.Card)) is { HasteAndReturn: true } entry)
        {
            if (word is not null || condition is not null || phrase.Card is { } card && !LineText.IsA(card, "Creature")) return null;
            var frame = new TriggeredAbilityDef(trigger, entry);
            return OwnedCommanderEntryPartition.Matches(frame) ? (frame, []) : null;
        }
        if (effect.StartsWith(OptionalDiscard, StringComparison.Ordinal))
        {
            if (word is null && condition is null
                && session.Read<EffectDef.Draw>(NodeKind.Effect, new Phrase(effect[OptionalDiscard.Length..], phrase.Card))
                    is { Count: QuantityDef.Fixed { Value: 1 or 2 } } draw
                && new TriggeredAbilityDef(trigger, new EffectDef.OptionalDiscardDraw(draw)) is var pair
                && OptionalDiscardDrawPartition.Matches(pair))
                return (pair, []);
            // Every other pair is the product's (OptionalDiscardDrawRow).
            return WatchedEventPartition.Read(phrase, Grammar.Engine.Start(phrase.Card), trigger, effect, word, condition);
        }
        // CR 201.5a: the mark is the granting card's name in a quote, and "it" is the attacking creature that has the ability.
        if (word is null && condition is null && effect == FightGranterWords && trigger is TriggerDef.AttacksSelf { While: null })
            return (new TriggeredAbilityDef(trigger, new EffectDef.FightGranter()) { Optional = true }, []);
        if (word is null && condition is null && effect.StartsWith(MayWords, StringComparison.Ordinal)
            && EntryBecomeCopyPartition.Read(trigger, effect[MayWords.Length..], phrase.Card) is { } becomes)
            return (becomes, []);
        if (effect.StartsWith(MayWords, StringComparison.Ordinal))
        {
            // A condition the rows hold is theirs, whatever the instruction.
            if (condition is not null && WatchedEventPartition.Watches(trigger) && WatchedEventPartition.Read(
                    phrase, Grammar.Engine.Start(phrase.Card), trigger, effect, word, condition) is { } asked)
                return asked;
            // A paid instruction has no older reader of a noncreature cast: its row claims it below.
            if (trigger is TriggerDef.SpellCast { IsNoncreature: true }
                && !MayPayRow.StartsOffer(effect)) return null;
            var words = new Phrase(effect[MayWords.Length..], phrase.Card, trigger.Referent);
            EffectDef? may = trigger is TriggerDef.SpellCast { Spell: null }
                ? session.Read<EffectDef.PutCounters>(NodeKind.Effect, words)
                : session.Read<EffectDef.Draw>(NodeKind.Effect, words);
            // An entry that is no draw and no cast counter can be a row of the watched events.
            if (may is null && WatchedEventPartition.Watches(trigger) && condition is null)
                return WatchedEventPartition.Read(phrase, Grammar.Engine.Start(phrase.Card), trigger, effect, word);
            if (may is null || session.Targets.Count != 0) return null;
            var frame = new TriggeredAbilityDef(trigger, may) { Word = word, If = condition, Optional = true };
            return may is EffectDef.Draw { Count: QuantityDef.Fixed { Value: 1 } } || frame.OptionalCastCounters is not null
                ? (frame, []) : null;
        }
        if (CastSpellPowerSequence.CanRead(trigger) && CastSpellPowerSequence.MayRead(effect))
        {
            var sequence = word is null && condition is null
                ? CastSpellPowerSequence.Read(new Phrase(effect, phrase.Card), session) : null;
            return sequence is null ? null : (new TriggeredAbilityDef(trigger, sequence), []);
        }
        if (word is null && condition is null && EntryCounterHasteSequence.AppliesTo(trigger)
            && EntryCounterHasteSequence.Read(new Phrase(effect, phrase.Card, trigger.Referent)) is { } entrantSequence)
            return (new TriggeredAbilityDef(trigger, entrantSequence), []);
        if (trigger is TriggerDef.Expend && word is null && condition is null
            && FixedOpponentDamage.Read(new Phrase(effect, phrase.Card)) is { } damage)
            return (new TriggeredAbilityDef(trigger, damage), []);

        if (trigger is TriggerDef.AttacksSelf { While: null } && condition is ConditionDef.YouControlAtLeast
            && word is null && CreatureFormEffect.Read(new Phrase(effect, phrase.Card)) is { } form)
        {
            var frame = new TriggeredAbilityDef(trigger, form) { If = condition };
            return InterveningAttackFormPartition.MatchesForm(frame) ? (frame, []) : null;
        }

        // The effect is the rest of the sentence, printed in lower case after the comma. A family that reads a sentence
        // of its own ("Regenerate ...") takes it capitalised.
        // An entry the frame's other owners did not take can be a row of the watched events.
        var read = (WatchedEventPartition.Watches(trigger)
                ? TriggerProduct.ReadOwnWords(TriggerProduct.EffectWords(effect, phrase.Card, trigger), session) : null)
            ?? session.Read<EffectDef>(NodeKind.Effect, new Phrase(effect, phrase.Card, trigger.ReferentInInstruction(effect)))
            ?? session.Read<EffectDef>(NodeKind.Effect,
                new Phrase(SliceInfo.Sentence(effect), phrase.Card, trigger.ReferentInInstruction(effect)))
            ?? (WatchedEventPartition.Watches(trigger)
                ? TriggerProduct.ReadExposed(TriggerProduct.EffectWords(effect, phrase.Card, trigger), session, trigger) : null);
        if (read is null) return null;
        // CR 110.5b: a fixed tapped token stays unread after an event whose games play none.
        if (read is EffectDef.CreateCreatureTokens token && TappedTokenAfterTargetRow.IsTappedToken(token)
            && !TappedTokenAfterTargetRow.IsPlayedAfter(trigger)) return null;
        var targets = session.Targets.ToArray();
        var mandatory = new TriggeredAbilityDef(trigger, read, new Seq<TargetSpec>(targets)) { Word = word, If = condition };
        // What a row of the product holds has its games. The exclusions below are of what no row holds.
        // The form games for triggers cover the firing's own source (CR 611.2c).
        if (read is EffectDef.BecomeForm { Subject: not null }) return null;
        if (WatchedEventPartition.Matches(mandatory)) return (mandatory, targets);
        if (BorrowedQuotedTriggerRow.IsUnprovedVariant(read)) return null;
        if (read is EffectDef.Instructions && TriggerProduct.InstructionOf(read) is JoinedRow joined
            && !joined.AcceptsEvent(trigger, read, condition)) return null;
        // Putting a creature from a private look onto the battlefield is paired with the attack event only.
        if (read is EffectDef.LookForSubtypeCreatureToBattlefield) return null;
        // A return from the graveyard is played after the events of the product only.
        if (read is EffectDef.ReturnFromGraveyard || JoinedRow.IsCounterThenTokens(read)
            || JoinedRow.IsLifeThenOptionalReturn(read)) return null;
        if (read is EffectDef.ShareKeywords) return null;
        if (read is EffectDef.Goad { Who: Affected.Target { JoinedSource: not null } }) return null;
        if (read is EffectDef.PutCounters { Who: Affected.TriggeringPermanent }) return null;
        // The product checks which damage events actually supply the player receiving poison (CR 603.2, 608.2h).
        if (read is EffectDef.PutCounters { Who: Affected.TriggeringPlayer, Counter: var counter }
            && counter == CounterType.Poison) return null;
        // Counters on a group or an attached creature are read for spells, with games only there: no triggered line has one.
        if (read is EffectDef.PutCounters { Who: Affected.Each or Affected.AttachedHost }) return null;
        // Read for a Saga chapter (line.chapter), with games only there: no triggered line has one.
        if (read is EffectDef.DiscardThenDrawThatMany
            or EffectDef.DealDamage { Recipient: Affected.Each, PrintedSource: SelfReference.Mark }) return null;
        if (read is EffectDef.GainLife { Amount: QuantityDef.TriggeringCreatureToughness }
            && trigger is not TriggerDef.ObjectEnters
                { OneOrMore: false, What: ObjectFilter.HasCardType { Type: CardType.Creature } })
            return null;
        // The larger cohorts and the wider token shapes are proved for spells and for a trigger about the source itself.
        // Another triggered token keeps one colour, at most two subtypes and at most two tokens until its own games play more.
        if (read is EffectDef.CreateCreatureTokens made
            && !CreatureTokenEffectFamily.IsTriggeredToken(made)
            && !SelfTriggerCreatureTokenRow.Matches(mandatory)
            && made.Abilities is not [QuotedAbilityDef]) return null;
        if (read is EffectDef.BecomeMonarch && !EntryBecomeMonarchPartition.Matches(mandatory)) return null;
        if (read is EffectDef.DealDamage { Amount: QuantityDef.TriggeringCreaturePower }
            && !EntryPowerDamagePartition.Matches(mandatory)) return null;
        if (trigger is TriggerDef.SpellCast { IsNoncreature: true }
            && !CastTokenOrCountersLineFamily.IsNoncreatureCounters(mandatory)) return null;
        if (trigger is TriggerDef.YourCreatureSubtypeHitsAPlayer && !TriggeredLineFamily.IsSubtypeCombatHitDraw(mandatory))
            return null;
        return (mandatory, targets);
    }

    public string Render(TriggeredAbilityDef node, IRenderer renderer)
    {
        if (!TriggerProduct.HasCompatibleAmount(node))
            throw new InvalidOperationException("The trigger does not supply the instruction's event amount.");
        if (GroupedOpponentModalPartition.Render(node, renderer) is { } modal) return modal;
        if (HandCastLibraryRevealPartition.Render(node) is { } reveal) return reveal;
        if (LeavesDamageDrawPartition.Render(node) is { } leaving) return leaving;
        renderer.UseTargets([.. node.Targets]);
        var effect = (node.Effect is EffectDef.FightGranter ? HaveItFight : null)
            ?? AttackSubtypeTokenDamagePartition.RenderBody(node, renderer)
            ?? SelfEntryOrAttackExileCountPartition.RenderBody(node)
            ?? EntersTakeAndStopPartition.RenderBody(node, renderer)
            ?? (node.Effect is EffectDef.BecomeForm form ? CreatureFormEffect.Render(form) : null)
            ?? TriggerProduct.OwnEventRowOf(node)?.Render(node)
            ?? (OwnedCommanderEntryPartition.Matches(node) ? renderer.Render(NodeKind.Effect, node.Effect) : null)
            ?? EntryBecomeCopyPartition.Render(node)
            ?? (ArtifactManaValueAttackPartition.Matches(node) ? ArtifactManaValueAttackPartition.EffectText : null)
            ?? (CastManaValueBouncePartition.Matches(node) ? CastManaValueBouncePartition.Instruction : null)
            ?? (DeathGainControlPartition.Reserves(node) ? DeathGainControlPartition.Render(node, renderer) : null)
            ?? (ExpendArtifactControlPartition.Reserves(node) ? ExpendArtifactControlPartition.Render(node, renderer) : null)
            ?? (node.When is TriggerDef.Expend || TriggeredLineFamily.IsFilteredCastOpponentDamage(node)
                ? FixedOpponentDamage.Render(node.Effect) : null)
            ?? (WatchedEventPartition.Watches(node.When)
                ? TriggerProduct.RenderOwnWords(node.Effect, renderer, node.Optional) : null)
            ?? (node.Effect is EffectDef.OptionalDiscardDraw discard
                ? OptionalDiscard + renderer.Render(NodeKind.Effect, discard.Then) : null)
            ?? (CastSpellPowerSequence.CanRead(node.When) ? CastSpellPowerSequence.Render(node.Effect, renderer) : null)
            ?? (EntryCounterHasteSequence.AppliesTo(node.When) ? EntryCounterHasteSequence.Render(node.Effect, renderer) : null)
            ?? InstructionRows.Render(node.Effect, renderer)
            ?? renderer.Render(NodeKind.Effect, node.Effect);
        // In the middle of the sentence only a card's name stays capitalised.
        if (effect.StartsWith("Regenerate ", StringComparison.Ordinal)) effect = SliceInfo.Lower(effect);
        var word = node.Word is null ? "" : node.Word + " — ";
        var intervening = node.If is null ? "" : IfWord + ConditionPhrases.PrintIntervening(node.If, renderer) + Comma;
        var optional = node.Optional ? MayWords : "";
        var stop = effect.EndsWith('"') ? "" : ".";
        var limit = node.OnceEachTurn ? OnceEachTurn : "";
        return $"{word}{renderer.Render(NodeKind.Trigger, node.When)}{Comma}{intervening}{optional}{effect}{stop}{limit}";
    }
}
