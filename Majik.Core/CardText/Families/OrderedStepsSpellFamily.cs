using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"You draw two cards and lose 2 life.", "Target player loses 3 life and you gain 3 life.": two or more
/// instructions as one spell paragraph of an instant or sorcery (CR 113.3a), done in the order printed (CR 608.2c) with no
/// state-based action or priority between them (CR 704.3), read by <see cref="SpellLineFamily"/>. A spell whose every target
/// is illegal as it resolves does none of them (CR 608.2b). The reading is <see cref="OrderedSteps"/>'s. The parameters are
/// the paragraph in lower case without its period, each comma written as a semicolon.</summary>
public sealed partial class OrderedStepsSpellFamily : SpellLineFamily
{
    public const string FamilyName = "ordered-steps-spell";

    public OrderedStepsSpellFamily() : base(FamilyName, "CR 113.3a", "CR 119.3", "CR 121.1", "CR 608.2b", "CR 608.2c",
        "CR 704.3") => Info = Info with { Item = OrderedSteps.Item };

    private static readonly DrawDiscardSpellRow DrawDiscard = new();
    private static readonly BorrowCreatureSpellRow BorrowCreature = new();

    // Keep catalog misses out of the grammar: a line with no joiner is one instruction.
    private protected override bool Candidate(string paragraph) =>
        !paragraph.Contains(';') && Joined(paragraph)
        // A life count after a variable batch needs games that count the tokens just created (CR 608.2c, 608.2h).
        && !(TokenBatchCount.Starts(paragraph) && paragraph.Contains(" life ", StringComparison.Ordinal)
            && CountedAmountRow.SaysACount(paragraph));
    internal override bool ReadsOrdinarySplitSpells => true;
    private protected override bool ReadsPrintedFaces => true;

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        printed.Face is null || card.Layout == "adventure" && text.Contains(TurnProhibitionRow.DamagePrevention, StringComparison.OrdinalIgnoreCase)
        || SplitSpellPrinting.IsOrdinarySpellPair(card) || SplitSpellPrinting.IsFuseSpellPair(card)
            ? base.ReadPrintedLine(printed, card, text) : null;

    private static bool Joined(string paragraph) => paragraph.Contains(", ", StringComparison.Ordinal)
        || paragraph.Contains(". ", StringComparison.Ordinal) || paragraph.Contains(" and ", StringComparison.Ordinal);

    private protected override EffectDef? ReadInstruction(Phrase words, IGrammar grammar)
    {
        if (HandEntryRows.HasCountedEntryWords(words.Text)) return HandEntryRows.ReadDrawThenEntry(words, grammar);

        // A paragraph a family claims whole is that family's.
        if (SpellStepReader.Claim(words.Text, words.Card) is not null
            || words.Text.StartsWith(GainControlRow.Prefix, StringComparison.Ordinal)
            && BorrowCreature.Read(words, Grammar.Engine.Start(words.Card)) is not null) return null;
        var mayMakeBatch = TokenBatchCount.Starts(words.Text) || words.Text.Contains(". Create X ", StringComparison.Ordinal)
            || words.Text.Contains(" create X ", StringComparison.Ordinal);
        var instructions = OrderedSteps.Read(words, grammar,
            new SpellStepReader(words.Card?.Name ?? "", grammar.Targets, mayJoinTurnChanges: mayMakeBatch,
                joinsRole: words.Text.Contains(" Role token attached to ", StringComparison.Ordinal),
                shieldsTurn: words.Text.Contains("revent all ", StringComparison.Ordinal),
                discardsBeforeSearch: words.Text.StartsWith("discard your hand. Search your library for ", StringComparison.OrdinalIgnoreCase),
                readsPaidCreature: words.Text.Contains("the sacrificed creature's ", StringComparison.Ordinal)
                    && ObjectAmountCosts.SpellPaysOneCreature(words.Card)));
        // SpellDef rejects a second division. Unread printed paragraphs must not abort the pool scan.
        return instructions?.Steps.Count(step => step is EffectDef.DividedAmongTargets) > 1 ? null : instructions;
    }

    private protected override bool Accepts(SpellDef spell)
    {
        if (spell.Effect is not EffectDef.Instructions steps || SpellParagraphs.IsComposed(spell) || IsDrawThenDiscard(spell, steps))
            return false;
        // The joined discard games observe changes to players and their zones. Role spells have their own games.
        if (steps.HasNamedDiscard && steps.Steps.Any(step => step is not
            (EffectDef.PlayersDiscard or EffectDef.Discard or EffectDef.PlayersDraw or EffectDef.Draw or EffectDef.Mill
            or EffectDef.GainLife or EffectDef.LoseLife or EffectDef.DealDamage or EffectDef.LibraryLook
            or EffectDef.CreatePredefinedTokens or EffectDef.CreateRole))) return false;
        // A targeted mill beside a cantrip already has its own spell paragraphs (CR 113.3a).
        if (!steps.HasNamedDiscard && steps.Steps.Any(step => step is EffectDef.Mill { Who: Drawers.Target }))
            return false;
        if (steps.Steps.Count > 3 && steps.Steps.Any(step => step is EffectDef.ReturnFromGraveyard
            or EffectDef.RestrictCombat)) return false;
        // CR 701.23, 701.24, 701.16a: finish the basic land search, including its shuffle, before investigating.
        if (spell.Targets.Count == 0 && steps is { Joins: [EffectDef.StepJoin.Sentence], Steps:
            [EffectDef.SearchForLands { To: FoundLandsGo.OntoTheBattlefieldTapped, Searchers: LibrarySearchers.You,
                Count: 1, May: false }, EffectDef.CreatePredefinedTokens { Investigate: true, Count: QuantityDef.Fixed { Value: 1 } }] })
            return true;
        // CR 608.2c, 701.23: resolve the discard before the search, or finish the search before drawing or losing life.
        if (spell.Targets.Count == 0 && steps.Joins is [EffectDef.StepJoin.Sentence] && steps.Steps is
            [EffectDef.PlayersDiscard { Who: Drawers.You, Amount: DiscardAmount.Hand },
             EffectDef.SearchForLands { To: FoundLandsGo.IntoYourHand, Reveal: false }]
            or [EffectDef.SearchForLands { To: FoundLandsGo.IntoYourHand, Reveal: false },
                EffectDef.LoseLife { Who: LifeLosers.You, Amount: QuantityDef.Fixed }]
            or [EffectDef.SearchForLands { To: FoundLandsGo.IntoExile }, EffectDef.Draw { Count: QuantityDef.Fixed }])
            return true;
        // A search, or the spell into its owner's library, is a step only where its games play it: a card put on top, or
        // one search and then the spell shuffled away (CR 701.24c).
        if (steps.Steps.Any(step => step is EffectDef.SearchForLands { To: not FoundLandsGo.TopAfterShuffle }
                || ShuffleSelfWords.Is(step)))
            return spell.Targets.Count == 0 && steps.Joins is [EffectDef.StepJoin.Sentence]
                && steps.Steps is [EffectDef.SearchForLands { Searchers: LibrarySearchers.You }, var last]
                && (ShuffleSelfWords.Is(last) || last is EffectDef.KeywordAction { Action: KeywordActionKind.Bolster });
        // These joined X spells have their own games. The damage and draw announce distinct slots (CR 601.2c).
        if (steps.ReadsAnnouncedX && !steps.Steps.Any(TokenBatchCount.IsVariableCreation))
            return steps.Joins is [EffectDef.StepJoin.Sentence] && (spell.Targets is [_] && steps.Steps is
                [EffectDef.DealDamage { Amount: QuantityDef.X }, EffectDef.CastFromHandForFree { Maximum: QuantityDef.X }]
                || spell.Targets is [_] && steps.Steps is
                [EffectDef.MayPay { Price: CostDef.CountedMana { Amount: QuantityDef.X }, Otherwise: EffectDef.CounterSpell },
                    EffectDef.LibraryLook or EffectDef.GainLife]
                || spell.Targets.Count == 0 && steps.Steps is
                    [EffectDef.LookAssignments { Count: QuantityDef.Scaled { Inner: QuantityDef.X, Multiplier: 2 }, Keep: QuantityDef.X },
                        EffectDef.LoseLife { Amount: QuantityDef.X, Who: LifeLosers.You }]
                || spell.Targets is [var damage, var player] && damage == TargetSpec.AnyTarget() && player == TargetSpec.Player()
                && steps.Steps is
                [EffectDef.DealDamage { Recipient: Affected.Target { Slot: 0 }, Amount: QuantityDef.X },
                 EffectDef.PlayersDraw { Who: Drawers.Target { Slot: 1 }, Count: QuantityDef.X, CountedByDrawer: false }]);
        // The division and exact pair of tap targets are separate groups (CR 115.3, 601.2c–d).
        if (EffectDef.DividedAmongTargets.In(steps) is { } division)
            return spell.Targets.Count == 2 && steps.Steps.Count(step => step is EffectDef.Tap) == 1
                && steps.Steps.All(step => step == division || OrderedSteps.Independent(step)
                    || step is EffectDef.Tap { Who: Affected.Target { Slot: var slot, Distributive: true } }
                    && slot != division.TargetSlot && (uint)slot < (uint)spell.Targets.Count
                    && spell.Targets[slot] is { Min: 2, Max: 2, Rules.NotItsSource: false });
        // Each independent step owns its own request (CR 115.3, 601.2c).
        if (HandEntryRows.IsDrawThenCountedEntry(steps)) return spell.Targets.Count == 0;
        if (steps.Steps.All(OrderedSteps.Independent)) return true;
        return spell.Targets.Count <= 1 || JoinedTargets.Independent(steps, spell.Targets);
    }

    private protected override string? SelfIn(SpellDef spell, string words) =>
        spell.Effect.SelfWords ?? (DamageSource().Match(words) is { Success: true } source ? source.Groups["self"].Value : null);

    // The card's own name, where a step says what deals damage (CR 201.5): the damage record keeps no word for it.
    [GeneratedRegex(@"(?:^|\. |, then |, and |, | and )(?<self>[A-Z~][^.,]*?) deals ")]
    private static partial Regex DamageSource();

    private protected override string? Render(SpellDef spell, string self)
    {
        if (spell.Effect is not EffectDef.Instructions steps) return null;
        var session = Grammar.Engine.Start();
        session.UseTargets([.. spell.Targets]);
        try
        {
            return HandEntryRows.IsDrawThenCountedEntry(steps) ? HandEntryRows.RenderDrawThenEntry(steps, session)
                : OrderedSteps.Render(steps, session, new SpellStepReader(self, spell.Targets));
        }
        catch (InvalidOperationException) { return null; }
    }

    // The draw-discard row owns the complete instruction when both verbs are about the same player.
    private static bool IsDrawThenDiscard(SpellDef spell, EffectDef.Instructions steps) =>
        steps is { Steps: [EffectDef.Draw, EffectDef.Discard], Joins: [EffectDef.StepJoin.CommaThen], Subjects.Count: 0 }
        || steps is { Steps: [EffectDef.Draw or EffectDef.PlayersDraw, EffectDef.PlayersDiscard],
            Joins: [EffectDef.StepJoin.CommaThen] }
        && DrawDiscard.Accepts(new SpellDef(spell.Targets, new EffectDef.Sequence(steps.Steps)));

    private protected override string PartitionOfFrame(SpellDef spell) => "";

    private protected override string Parameters(string partition, SpellDef spell, string words) => words.Replace(',', ';');

    private protected override string? Instruction(LineReading reading) =>
        reading.Parameters.Contains(',') ? null : reading.Parameters.Replace(';', ',');
}
