using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// The steps of a spell paragraph: the ones <see cref="OrderedSteps.Independent"/> lists, read by the grammar, and any
/// instruction that a line family claims alone as a whole paragraph of the same card (CR 113.3a). The family's own reading
/// can declare its own slot in the paragraph (CR 601.2c). Supported references to an earlier target are read by
/// <see cref="OrderedSteps"/>.
/// </summary>
/// <param name="shieldsTurn">The paragraph prevents all of some damage this turn. Only then are a counted life gain
/// and "untap any number of target creatures" steps here: the joined games play them beside the prevention.</param>
/// <param name="joinsRole">The paragraph makes a Role. Only then are a creature card returned from a graveyard and an
/// opponent's discard steps here: without the Role other readers own those lines, and a line keeps its one reader.</param>
internal sealed partial class SpellStepReader(string face, IReadOnlyList<TargetSpec> targets, bool mayJoinTurnChanges = false,
    bool joinsRole = false, bool shieldsTurn = false, bool discardsBeforeSearch = false, bool readsPaidCreature = false) : IStepReader
{
    private const string UntapAnyNumber = "untap any number of target creatures";
    // Not in a mode that says no name (ModalSpellFamily): no proof plays a mode of this shape, and reading one costs the
    // pool scan more than a card may.
    public bool ReadsReturnedCreature => joinsRole;
    public bool ReadsEarlierControlTarget => true;
    public bool ReadsEarlierTargets => face != ModalSpellFamily.Fixture;
    public bool ReadsEarlierPlayers => ReadsEarlierTargets;

    // A turn change says how long it lasts; asking the row for other words would cost the pool scan for nothing.
    private static bool NamesADuration(string words) => words.Contains("until ", StringComparison.OrdinalIgnoreCase)
        || words.Contains(" this turn", StringComparison.Ordinal);

    public EffectDef? ReadChange(Phrase words, IGrammar grammar) =>
        (words.Text.Contains(" become", StringComparison.Ordinal)
            ? ChangeColorsRow.Read(words, grammar) : null)
        ?? SpellInstructionRow.All.OfType<TurnChangeSpellRow>().Single().Read(words, grammar);

    private static GrammarStepReader Listed => new(OrderedSteps.Independent);

    // "It", "its controller", "this way" and the like name what another instruction did or chose.
    [GeneratedRegex(@"\b(it|that|those|them|they|instead|if|unless|where|its controller|its owner(?!'s hand)|this way"
        + @"|for each|equal to|all other|each other creature|the other|the rest)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Leans();

    // "Each other creature you control" leaves out the creature an earlier step named (CR 608.2c). The group a line reads
    // leaves out only its source, which is the spell, so the target would be changed twice.
    internal static bool NamesOtherObjects(string words) => Others().IsMatch(words);

    [GeneratedRegex(@"\b(?:an)?other\b(?! (?:player|opponent))", RegexOptions.IgnoreCase)]
    private static partial Regex Others();

    public EffectDef? Read(Phrase words, IGrammar grammar)
    {
        // The ordered family controls which neighbors a search can have.
        if (LandSearchEffectFamily.ReadLibrary(words.Text, words.Card) is { } search) return search;
        if (ShuffleSelfWords.Read(words) is { } shuffled) return shuffled;
        if (discardsBeforeSearch && words.Text == "discard your hand")
            return new EffectDef.PlayersDiscard(new Drawers.You(), 1, Amount: DiscardAmount.Hand);
        // The grammar is tried apart, so that a step it reads and this one does not take declares no target. No listed
        // step has a claimed verb, so those words are not parsed twice (GeneratedSourceReviewGuardTests).
        if (!NamesAClaimedVerb(words.Text)
            && Listed.Read(words, Grammar.Engine.Start(words.Card)) is { } tried && OrderedSteps.Independent(tried))
            return Listed.Read(words, grammar);
        // "Return a creature you control to its owner's hand" (CR 608.2d): no card prints it alone, so no family claims it;
        // the joined games play it.
        if (words.Text.Contains(" you control", StringComparison.Ordinal)
            && ReturnYouControlWords.Read(words, grammar) is { Count: 1, UpTo: false } chosen) return chosen;
        if (words.Text.Contains(" become", StringComparison.Ordinal) && ChangeColorsRow.Read(words, grammar) is { } colors) return colors;
        if (shieldsTurn && ReadBesideShield(words, grammar) is { } beside) return beside;
        if (readsPaidCreature && words.Text.StartsWith("draw cards equal to ", StringComparison.Ordinal)
            && grammar.Read<EffectDef.Draw>(NodeKind.Effect, words with { ReadsPaidCreature = true })
                is { Count: QuantityDef.SacrificedPower } paidDraw) return paidDraw;
        if (CountedAmountRow.ReadCounted(words with { ReadsPaidCreature = readsPaidCreature }, grammar) is { } countedLife)
            return countedLife;
        if (EndCombatStepWords.Read(words.Text) is { } ending) return ending;
        if (joinsRole && words.Text.StartsWith("return target creature card ", StringComparison.Ordinal)
            && grammar.Read<EffectDef.ReturnFromGraveyard>(NodeKind.Effect, words) is
                { To: ReturnTo.Battlefield, Who: Affected.Target } returned) return returned;
        foreach (var row in SpellInstructionRow.All)
            if ((row.JoinsSteps || row is TurnChangeSpellRow && (mayJoinTurnChanges || NamesADuration(words.Text))
                    && (!NamesOtherObjects(words.Text) || JoinedTargets.StartsWithOtherTarget(words.Text)))
                && row.Read(words, grammar) is { } listed
                // A "where X is" bound at the end of a sentence would take the steps after it as its own words.
                && (row.JoinsSteps || mayJoinTurnChanges || listed is not EffectDef.WhereX)) return listed;
        if (joinsRole && words.Text.StartsWith("target opponent discards ", StringComparison.Ordinal)
            && InstructionRows.Read(words, grammar, InstructionHost.Spell, TriggerOffer.Source) is EffectDef.PlayersDiscard discard)
            return discard;
        if (TargetDrawsSpellRow.ReadJoinedX(words.Text, grammar) is { } draw) return draw;
        if (words.Text is "you gain X life" or "you lose X life"
            && BoundXSteps.Counted.Read(words, grammar) is { } life) return life;
        if (JoinedInstructionSteps.Spell.ReadJoined(words, grammar) is { } shared) return shared;
        // The standalone spell proof still assumes +1/+1 counters, including the replacement witness.
        // https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352461831
        if (words.Text == "put a -1/-1 counter on target creature")
            return grammar.Read<EffectDef.PutCounters>(NodeKind.Effect, words);
        if (Claim(words.Text, words.Card) is not { } spell) return null;
        if (spell.Targets.Count == 0) return spell.Effect;
        if (spell is { Targets: [{ Min: 2, Max: 2 } spec], Effect: EffectDef.Tap { Who: Affected.Target tap } })
            return new EffectDef.Tap(tap with { Slot = grammar.DeclareTarget(spec) });
        return JoinedTargets.Append(spell.Effect, spell.Targets[0], grammar);
    }

    // CR 608.2c, 608.2h: the life is counted as its step happens. The untapped creatures are "those creatures".
    private static EffectDef? ReadBesideShield(Phrase words, IGrammar grammar)
    {
        if (words.Text == UntapAnyNumber)
            return RemovalPhrase.Read(words, UntapAnyNumber["untap ".Length..], grammar) is { } who
                ? new EffectDef.Untap(who) : null;
        return SpellInstructionRow.All.OfType<CountedAmountSpellRow>().Single().Read(words, grammar)
            is EffectDef.GainLife gained ? gained : null;
    }

    public bool Joins(EffectDef step, IReadOnlyList<TargetSpec> declared) => step is not EffectDef.Instructions
        && (face != ModalSpellFamily.Fixture || declared.Count <= 1);

    public string? Render(EffectDef step, IRenderer renderer)
    {
        if ((step is EffectDef.ChangeColors || step is EffectDef.Sequence sequence && PumpAndGrantEffectFamily.ColorStep(sequence) is not null)
            && InstructionRows.Render(step, renderer) is { } colors) return colors;
        if (step is EffectDef.SearchForLands search) return LandSearchEffectFamily.Print(search);
        if (ShuffleSelfWords.Write(step) is { } shuffled) return shuffled;
        if (step is EffectDef.PlayersDiscard { Who: Drawers.You, Amount: DiscardAmount.Hand }) return "discard your hand";
        if (OrderedSteps.Independent(step)) return Listed.Render(step, renderer);
        if (step is EffectDef.GainLife { Amount: QuantityDef.X } or EffectDef.LoseLife { Amount: QuantityDef.X }) return BoundXSteps.Counted.Render(step, renderer);
        if (TokenBatchCount.IsVariableCreation(step)) return renderer.Render(NodeKind.Effect, step);
        if (EndCombatStepWords.Write(step) is { } ending) return ending;
        if (step is EffectDef.ReturnChosenToOwnersHand returned) return ReturnYouControlWords.Write(returned);
        if (step is EffectDef.PlayersDraw { Who: Drawers.Target target, CountedByDrawer: false, Additional: false } draw)
        {
            if (renderer.Target(target.Slot) == TargetSpec.Player()) return TargetDrawsSpellRow.Print(draw.Count);
            if (renderer.Target(target.Slot) == TargetSpec.Opponent()) return OpponentDrawsSpellRow.Print(draw.Count);
        }
        if (step is EffectDef.DivideDamage damage) return FixedDividedDamageSpellRow.RenderStep(damage, renderer, face);
        if (step is EffectDef.Tap { Who: Affected.Target { Slot: > 0 } })
            return renderer.Render(NodeKind.Effect, step);
        if (JoinedInstructionSteps.Spell.Row(step)?.Render(step, renderer) is { } shared) return shared;
        if (step is EffectDef.PlayersDiscard { Who: Drawers.Target opponent, Amount: DiscardAmount.Fixed, AtRandom: false }
            && renderer.Target(opponent.Slot)?.Description == "target opponent" && InstructionRows.Render(step, renderer) is { } discard)
            return discard;
        // The words a family writes the step as, then the grammar's.
        foreach (var family in Families.Value)
        {
            if (family is not SpellLineFamily spells) continue;
            if (spells.StepWords(new SpellDef(default, step), face) is { } plain) return Named(plain);
            var slot = JoinedTargets.Slot(step) ?? 0;
            if ((uint)slot < (uint)targets.Count
                && spells.StepWords(new SpellDef(Seq.Of(targets[slot]), JoinedTargets.Local(step)), face) is { } aimed)
                return Named(aimed);
        }

        try { return renderer.Render(NodeKind.Effect, step); }
        catch (InvalidOperationException) { return null; }
    }

    // Some families write the card's own name as the mark (CR 201.5).
    private string Named(string words) => words.Replace(WholeLineFamily.OwnName, face, StringComparison.Ordinal);

    private static readonly Lazy<IReadOnlyList<WholeLineFamily>> Families = new(() =>
        [.. DefinitionGenerator.Readers.Where(family => family is not OrderedStepsSpellFamily
            && family.GetType().GetMethod(nameof(WholeLineFamily.DefineSpell))!.DeclaringType != typeof(WholeLineFamily))]);

    /// <summary>The spell a line family makes of <paramref name="words"/> alone, a whole paragraph of a card like
    /// <paramref name="face"/>, or null. Two families that make different spells of them are a conflict.</summary>
    internal static SpellDef? Claim(string words, CardEntity? face)
    {
        if (face is null || !NamesAClaimedVerb(words)) return null;
        // The counter's payment and exile clauses refer only to this instruction's own target (CR 118.12a).
        if (CounterSpellRow.HasPaymentWords(words)
            ? words.Contains(". ", StringComparison.Ordinal) && !CounterSpellRow.HasExileClause(words)
            : words.Contains(". ", StringComparison.Ordinal) || Leans().IsMatch(words)) return null;
        if (LineReadingCache.Current is not { } cache) return ClaimOnce(words, face);
        if (cache.Claims.TryGetValue((face, words), out var held)) return held;
        return cache.Claims[(face, words)] = ClaimOnce(words, face);
    }

    // The verbs of the kinds below. Asked first: asking every family costs an allocation that most cards would pay
    // for nothing (GeneratedSourceReviewGuardTests).
    private static bool NamesAClaimedVerb(string words) =>
        ChangesACreature(words)
        || words.StartsWith("counter ", StringComparison.OrdinalIgnoreCase)
        || words.StartsWith("destroy ", StringComparison.OrdinalIgnoreCase)
        || words.StartsWith("exile ", StringComparison.OrdinalIgnoreCase)
        || words.StartsWith("return ", StringComparison.OrdinalIgnoreCase)
        || words.Contains(" deals ", StringComparison.Ordinal)
        || PhaseOutEffectFamily.HasWords(words);

    // Pumps, grants, counters and tapping a target. A token's grant belongs to its creation step (CR 608.2c).
    private static bool ChangesACreature(string words) =>
        !words.StartsWith("create ", StringComparison.OrdinalIgnoreCase)
            && words.Contains(" until end of turn", StringComparison.Ordinal) && (words.Contains(" get", StringComparison.Ordinal)
            || words.Contains(" gain", StringComparison.Ordinal))
        || words.StartsWith("put ", StringComparison.OrdinalIgnoreCase)
            && (words.Contains("+1/+1 counter", StringComparison.Ordinal) || words.Contains("shield counter", StringComparison.Ordinal))
        || words.StartsWith("tap ", StringComparison.OrdinalIgnoreCase) && words.Contains("target ", StringComparison.Ordinal);

    // The kinds of claimed instruction that the joined games play; another is refused until they play it.
    private static bool HasJoinedGames(EffectDef effect) => effect is
        EffectDef.DealDamage { Amount: QuantityDef.Fixed or QuantityDef.X } damage && !FixedOpponentDamage.HasShape(damage)
        || effect is EffectDef.Destroy
        or EffectDef.Exile
        or EffectDef.ReturnToOwnersHand
        or EffectDef.ReturnFromGraveyard { To: ReturnTo.Hand, Who: Affected.Target { Slot: 0 } }
        or EffectDef.ModifyPt { Power: QuantityDef.Fixed or QuantityDef.Negated, Toughness: QuantityDef.Fixed or QuantityDef.Negated }
        or EffectDef.GrantKeywords
        or EffectDef.PutCounters
        or EffectDef.Tap
        or EffectDef.RestrictCombat { Duration: null, Who: Affected.Target }
        or EffectDef.CounterSpell
        or EffectDef.MayPay { Then: null, Otherwise: EffectDef.CounterSpell }
        or EffectDef.PhaseOut
        // A pump and a grant of one sentence about one subject.
        || effect is EffectDef.Sequence { Steps: var steps } && steps.All(HasJoinedGames);

    private static SpellDef? ClaimOnce(string words, CardEntity face)
    {
        var paragraph = SliceInfo.Sentence(words) + ".";
        var alone = new CardEntity
        {
            Name = face.Name, TypeLine = face.TypeLine, ManaCost = face.ManaCost, OracleText = paragraph,
        };
        SpellDef? found = null;
        string? by = null;
        foreach (var family in Families.Value)
        {
            // Not even read where no other row could take it: a reading thrown away is paid for on every refused card.
            if (family is InstructionSpellFamily && InstructionSpellFamily.OnlyTurnChange(paragraph)) continue;
            if (family.Read(alone, paragraph) is not { } reading || family.DefineSpell(reading) is not { } spell) continue;
            // The turn-change row's groups and targets have no joined games: refused as a step until they do.
            if (family is InstructionSpellFamily && InstructionSpellFamily.PartitionOf(reading) == "turn-change") continue;
            if (spell.Kicked is not null || spell.Targets.Count > 1 || !HasJoinedGames(spell.Effect)) return null;
            if (found is not null && found != spell)
                throw new Grammar.ConflictException(words, [by!, family.Name]);
            (found, by) = (spell, family.Name);
        }

        return found;
    }
}
