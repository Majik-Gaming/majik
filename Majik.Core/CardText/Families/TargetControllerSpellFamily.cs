using System.Text.RegularExpressions;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Zones;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "Destroy target permanent. Its controller creates a 3/3 green Beast creature token.", "Exile target creature. Its
/// controller gains life equal to its power.", "Destroy target artifact. Shatter deals 3 damage to that artifact's
/// controller.": a removal of one permanent and one instruction for its controller, as a spell paragraph of an instant or
/// sorcery (CR 113.3a), read by <see cref="SpellLineFamily"/>. The controller is the one the permanent had as it was removed
/// or, where it stayed, has; the second instruction happens whether or not it left, and neither does with the target illegal
/// (CR 608.2b, 608.2c, 608.2h). The definition is an <see cref="EffectDef.ThenForTargetController"/>. The removal is the
/// grammar's own "destroy" or "exile", and the second instruction is the one "you" would be given, said of that player.
/// Manifest is <see cref="ExileAndManifestFamily"/>'s.
/// </summary>
public sealed partial class TargetControllerSpellFamily : SpellLineFamily
{
    public const string FamilyName = "target-controller-spell";

    /// <summary>Creature tokens.</summary>
    public const string CreatureTokens = "creature-tokens";

    /// <summary>Predefined tokens (CR 111.10).</summary>
    public const string PredefinedTokens = "predefined-tokens";

    /// <summary>A number of life, or the target's power.</summary>
    public const string GainsLife = "gains-life";

    public const string LosesLife = "loses-life";

    /// <summary>The spell's damage to that player.</summary>
    public const string Damage = "damage";

    /// <summary>"May search their library for a basic land card".</summary>
    public const string Search = "search";

    public const string Discards = "discards";

    private const string Discard = "discards ";
    private const string Its = "Its controller ";
    private const string ThatPlayer = "That player ";
    private const string YouGain = "You gain life equal to ";
    private const string YouLose = "You lose life equal to ";
    private const string MaySearch = "may search their library for ";
    private const string Searches = "search your library for ";

    public TargetControllerSpellFamily() : base(FamilyName, "CR 113.3a", "CR 608.2b", "CR 608.2c", "CR 608.2h",
        "CR 701.8", "CR 701.13a", "CR 701.19c", "CR 702.12b", "CR 111.2", "CR 119.3", "CR 120.7", "CR 701.23a") =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=361693121",
            Form = ProofForm.Scenarios,
            Partitions = [CreatureTokens, PredefinedTokens, GainsLife, LosesLife, Damage, Search, Discards],
        };

    /// <summary>The partition of a reading.</summary>
    public static string PartitionOf(LineReading reading) => Head(reading);

    private protected override bool Candidate(string paragraph) =>
        paragraph.Contains(". Create X ", StringComparison.Ordinal)
            && paragraph.Contains(" mana value", StringComparison.Ordinal)
        || (paragraph.StartsWith("Destroy target ", StringComparison.Ordinal)
            || paragraph.StartsWith("Exile target ", StringComparison.Ordinal))
        && (paragraph.Contains(". Its controller ", StringComparison.Ordinal)
            || paragraph.Contains("'s controller", StringComparison.Ordinal)
            || paragraph.Contains(". " + YouGain, StringComparison.Ordinal)
            || paragraph.Contains(". " + YouLose, StringComparison.Ordinal))
        || (paragraph.StartsWith("Counter target ", StringComparison.Ordinal)
                || paragraph.StartsWith("Return target ", StringComparison.Ordinal))
            && paragraph.Contains(" discards ", StringComparison.Ordinal);

    [GeneratedRegex(@"^(?:Its|That (?<noun>artifact|creature|enchantment|land|permanent|planeswalker)'s) controller (?<does>.+)$")]
    private static partial Regex PlayerDoes();

    [GeneratedRegex(@"^(?<self>.+?) deals (?<amount>\d+) damage to that (?<noun>artifact|creature|enchantment|land|permanent|planeswalker)'s controller$")]
    private static partial Regex SpellDeals();

    private protected override EffectDef? ReadInstruction(Phrase words, IGrammar grammar) => ReadJoined(words, grammar);

    internal static EffectDef.ThenForTargetController? ReadJoined(Phrase words, IGrammar grammar)
    {
        var text = words.Text;
        // "Then" introduces the return rider without changing who owns the target (CR 400.3, 608.2c).
        const string ownerRider = ". Then that player discards ";
        if (text.StartsWith("return target ", StringComparison.Ordinal)
            && text.IndexOf(ownerRider, StringComparison.Ordinal) is var ownerCut and >= 0
            && PlayersDiscardRow.ReadCards(text.AsSpan(ownerCut + ownerRider.Length), new Drawers.You(), fixedOwn: true)
                is { Amount: DiscardAmount.Fixed } ownDiscard
            && grammar.Read<EffectDef>(NodeKind.Effect, words with { Text = text[..ownerCut] }) is EffectDef.ReturnToOwnersHand
                { Who: Affected.Target { Slot: 0, Distributive: false } } returned)
            return new EffectDef.ThenForTargetController(0, returned, ownDiscard) { Noun = TargetNoun.ThatPlayer };
        // The last sentence is the second instruction: "It can't be regenerated" stays with the removal.
        var cut = text.LastIndexOf(". ", StringComparison.Ordinal);
        if (cut < 0) return null;
        var last = text[(cut + 2)..];
        if (TokenBatchCount.Starts(last)) return ReadTargetBatch(words, grammar, text[..cut], last);
        var forCaster = last.StartsWith(YouGain, StringComparison.Ordinal) || last.StartsWith(YouLose, StringComparison.Ordinal);
        if ((forCaster ? ReadLifeRider(last, words) : Second(last, words)) is not { } second) return null;
        var opening = words with { Text = text[..cut] };
        if (second.Rider is EffectDef.PlayersDiscard && SpellStepReader.Claim(opening.Text, words.Card) is
            { Targets: [var target], Effect: var counter } && CounterMatches(counter, second.Noun))
            return new EffectDef.ThenForTargetController(grammar.DeclareTarget(target), counter, second.Rider) { Noun = second.Noun };
        return grammar.Read<EffectDef>(NodeKind.Effect, opening) is { } first && Removes(first)
            ? new EffectDef.ThenForTargetController(0, first, second.Rider) { Noun = second.Noun, ForCaster = forCaster }
            : null;
    }

    // The two instructions share one target, and use its view before removal when it leaves (CR 608.2c, 608.2h).
    private static EffectDef.ThenForTargetController? ReadTargetBatch(Phrase words, IGrammar grammar, string head, string tail)
    {
        var first = head.StartsWith(CounterInstructionRow.TargetPrefix, StringComparison.Ordinal)
            && StackTargetPhrase.ReadSpell(head[CounterInstructionRow.Verb.Length..]) is { } stack
                ? new EffectDef.CounterSpell(grammar.DeclareTarget(stack))
                : grammar.Read<EffectDef>(NodeKind.Effect, words with { Text = head });
        if (first is null || !(Removes(first) || first is EffectDef.CounterSpell or EffectDef.ReturnToOwnersHand)) return null;

        var apart = Grammar.Engine.Start(words.Card);
        if (apart.Read<EffectDef>(NodeKind.Effect, words with
            {
                Text = tail, AsStep = true, ReadsTokenBatchAmount = true, ReferencedTarget = 0,
                ReferencesSpellTarget = first is EffectDef.CounterSpell,
            }) is not { } rider || apart.Targets.Count != 0) return null;
        var then = new EffectDef.ThenForTargetController(0, first, rider) { ForCaster = true };
        return then.TargetTokenCount() is QuantityDef.TargetSpellManaValue or QuantityDef.TargetPermanentManaValue ? then : null;
    }

    private static bool CounterMatches(EffectDef effect, TargetNoun noun) => noun == TargetNoun.Its
        ? effect is EffectDef.CounterSpell { Slot: 0 }
        : noun == TargetNoun.ThatPlayer && effect is EffectDef.MayPay
            { Who: Affected.StackTargetController { Slot: 0 }, Otherwise: EffectDef.CounterSpell { Slot: 0 }, Then: null };

    private static bool Removes(EffectDef first) => first is
        EffectDef.Destroy { Who: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null } }
        or EffectDef.Exile { Who: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null } };

    private static (EffectDef Rider, TargetNoun Noun)? ReadLifeRider(string sentence, Phrase words) =>
        CountedAmountRow.ReadCounted(words with { Text = sentence, ReferencedTarget = 0 },
            Grammar.Engine.Start(words.Card)) is { } rider && CountedAmountRow.AmountOf(rider)?.ReadsTargetSlot == true
            ? (rider, TargetNoun.Its) : null;

    private static (EffectDef Rider, TargetNoun Noun)? Second(string sentence, Phrase words)
    {
        if (SpellDeals().Match(sentence) is { Success: true } damage)
            return int.TryParse(damage.Groups["amount"].Value, System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out var amount) && amount > 0
                ? (new EffectDef.DealDamage(new Affected.ChosenPlayer(), QuantityDef.Of(amount))
                    { PrintedSource = damage.Groups["self"].Value }, NounOf(damage))
                : null;
        if (sentence.StartsWith(ThatPlayer + MaySearch, StringComparison.Ordinal))
            return LandSearchEffectFamily.ReadLibrary(Searches + sentence[(ThatPlayer.Length + MaySearch.Length)..])
                is { } matchedSearch ? (matchedSearch with { May = true }, TargetNoun.ThatPlayer) : null;
        if (sentence.StartsWith(ThatPlayer + Discard, StringComparison.Ordinal))
            return PlayersDiscardRow.ReadCards(sentence.AsSpan(ThatPlayer.Length + Discard.Length), new Drawers.You(), fixedOwn: true)
                is { Amount: DiscardAmount.Fixed } targetDiscard ? (targetDiscard, TargetNoun.ThatPlayer) : null;
        if (PlayerDoes().Match(sentence) is not { Success: true } does) return null;
        var noun = NounOf(does);
        var what = does.Groups["does"].Value;
        if (what.StartsWith(Discard, StringComparison.Ordinal))
            return PlayersDiscardRow.ReadCards(what.AsSpan(Discard.Length), new Drawers.You(), fixedOwn: true)
                is { Amount: DiscardAmount.Fixed } discard ? (discard, noun) : null;

        // The instruction "you" would be given (CR 608.2c). It is read apart, so it declares no target.
        var bare = what.StartsWith("creates ", StringComparison.Ordinal) ? "create " + what["creates ".Length..]
            : what.StartsWith("gains ", StringComparison.Ordinal) ? "you gain " + what["gains ".Length..]
            : what.StartsWith("loses ", StringComparison.Ordinal) ? "you lose " + what["loses ".Length..]
            : what.StartsWith(MaySearch, StringComparison.Ordinal) ? Searches + what[MaySearch.Length..]
            : null;
        if (bare is null) return null;
        var apart = Grammar.Engine.Start(words.Card);
        if (apart.Read<EffectDef>(NodeKind.Effect, words with { Text = bare, AsStep = true, ReferencedTarget = 0 }) is not { } rider || apart.Targets.Count != 0)
            return null;
        return (rider is EffectDef.SearchForLands search ? search with { May = true } : rider, noun);
    }

    private static TargetNoun NounOf(Match match) => match.Groups["noun"] is { Success: true } noun
        ? Enum.Parse<TargetNoun>(noun.Value, ignoreCase: true) : TargetNoun.Its;

    // Which second instructions have games; another is refused until they play it. A list of what is admitted: what each
    // does is its record's.
    private static string? PartitionOfRider(EffectDef rider) =>
        rider is EffectDef.CreateCreatureTokens { Count: QuantityDef.Fixed } ? CreatureTokens
        : rider is EffectDef.CreatePredefinedTokens { Count: QuantityDef.Fixed, Creator: null, Investigate: false, ExplicitYou: false }
            ? PredefinedTokens
        : rider is EffectDef.GainLife { Amount: QuantityDef.Fixed or QuantityDef.TargetPower { Slot: 0 } or QuantityDef.TargetPermanentManaValue { Slot: 0 }, Who: null } ? GainsLife
        : rider is EffectDef.LoseLife { Amount: QuantityDef.Fixed or QuantityDef.TargetPower { Slot: 0 } or QuantityDef.TargetPermanentManaValue { Slot: 0 }
            or QuantityDef.BodyArithmetic { Difference: false }, Who: LifeLosers.You } ? LosesLife
        : rider is EffectDef.PlayersDiscard { Who: Drawers.You, Amount: DiscardAmount.Fixed } ? Discards
        : rider is EffectDef.DealDamage
            { Recipient: Affected.ChosenPlayer, Amount: QuantityDef.Fixed, Players: DamagedPlayers.None, Dealer: null } ? Damage
        : rider is EffectDef.SearchForLands { May: true, Count: 1, UntapFoundIf: null, Zones: Zones.SearchZones.Library } ? Search
        : null;

    private protected override bool Accepts(SpellDef spell) =>
        spell is { Targets: [{ Min: 1, Max: 1 } and var target], Effect: EffectDef.ThenForTargetController { Slot: 0 } then }
        && (then.TargetTokenCount() is { } count
            ? AcceptsBatch(then, target, count)
            : (Removes(then.First) || then.Rider is EffectDef.PlayersDiscard
                    && (CounterMatches(then.First, then.Noun)
                        || then.First is EffectDef.ReturnToOwnersHand && then.Noun == TargetNoun.ThatPlayer))
                && PartitionOfRider(then.Rider) is not null
                && AcceptsAmount(CountedAmountRow.AmountOf(then.Rider), target));

    private static bool AcceptsBatch(EffectDef.ThenForTargetController then, TargetSpec target, QuantityDef count) =>
        then.ForCaster && then.Noun == TargetNoun.Its
        && then.Rider is (EffectDef.CreateCreatureTokens
            or EffectDef.CreatePredefinedTokens { Creator: null, Investigate: false, ExplicitYou: false })
        && (count switch
        {
            QuantityDef.TargetSpellManaValue { Slot: 0 } => target.Filter is SpellSelector
                && then.First is EffectDef.CounterSpell { Slot: 0, Destination: ZoneType.Graveyard },
            QuantityDef.TargetPermanentManaValue { Slot: 0 } permanent =>
                target.Filter is ZoneSelector { Zone: ZoneType.Battlefield, Filter: var filter }
                && (Removes(then.First) || then.First is EffectDef.ReturnToOwnersHand { Who: Affected.Target { Slot: 0 } })
                && (permanent.Noun switch
                {
                    TargetNoun.Its => true,
                    TargetNoun.Artifact => RequiresType(filter, CardType.Artifact),
                    TargetNoun.Creature => RequiresType(filter, CardType.Creature),
                    TargetNoun.Enchantment => RequiresType(filter, CardType.Enchantment),
                    _ => false,
                }),
            _ => false,
        });

    private static bool AcceptsAmount(QuantityDef? amount, TargetSpec target) =>
        amount?.RequiresCreatureTarget != true
        || target.Filter is ZoneSelector { Zone: ZoneType.Battlefield } zone && RequiresType(zone.Filter, CardType.Creature);

    private static bool RequiresType(ObjectFilter filter, CardType type) => filter switch
    {
        ObjectFilter.HasCardType found => found.Type == type,
        ObjectFilter.And(var left, var right) => RequiresType(left, type) || RequiresType(right, type),
        ObjectFilter.Or(var left, var right) => RequiresType(left, type) && RequiresType(right, type),
        _ => false,
    };

    private protected override string PartitionOfFrame(SpellDef spell)
    {
        var then = (EffectDef.ThenForTargetController)spell.Effect;
        return then.TargetTokenCount() is null ? PartitionOfRider(then.Rider)!
            : then.Rider is EffectDef.CreateCreatureTokens ? CreatureTokens : PredefinedTokens;
    }

    private protected override IEnumerable<string> Imports(string target) =>
        base.Imports(target).Append("Majik.Core.CardText.Families");

    private protected override string? SelfIn(SpellDef spell, string words) => spell.Effect.SelfWords;

    private protected override string? Render(SpellDef spell, string self)
    {
        if (spell.Effect is not EffectDef.ThenForTargetController then) return null;
        try
        {
            var session = Grammar.Engine.Start();
            session.UseTargets([.. spell.Targets]);
            if (CounterMatches(then.First, then.Noun) && Second(then, self) is { } rider)
            {
                var opening = new SpellStepReader(self, spell.Targets).Render(then.First, session);
                return opening is null ? null : opening + ". " + rider;
            }
            return RenderJoined(then, self, session);
        }
        catch (InvalidOperationException) { return null; }
    }

    internal static string? RenderJoined(EffectDef.ThenForTargetController then, string self, IRenderer renderer) =>
        Second(then, self) is { } second && (then.First is EffectDef.CounterSpell counter
            ? CounterInstructionRow.PrintTarget(renderer.Target(counter.Slot))
            : renderer.Render(NodeKind.Effect, then.First)) is { } first
            ? $"{first}. {second}" : null;

    private static string? Second(EffectDef.ThenForTargetController then, string self)
    {
        if (then.Rider is EffectDef.PlayersDiscard discard && new PlayersDiscardRow().Render(discard, Grammar.Engine.Start()) is { } words)
        {
            var subject = then.Noun switch
            {
                TargetNoun.Its => Its,
                TargetNoun.ThatPlayer => then.First is EffectDef.ReturnToOwnersHand ? "Then that player " : ThatPlayer,
                _ => $"That {then.Noun.ToString().ToLowerInvariant()}'s controller ",
            };
            return subject + Discard + words["discard ".Length..];
        }
        if (then.Noun == TargetNoun.ThatPlayer)
            return then.Rider is EffectDef.SearchForLands { May: true } searchRider
                && LandSearchEffectFamily.Print(searchRider) is { } searchWords
                && searchWords.StartsWith(Searches, StringComparison.Ordinal)
                ? ThatPlayer + MaySearch + searchWords[Searches.Length..] : null;
        var noun = then.Noun == TargetNoun.Its ? null : then.Noun.ToString().ToLowerInvariant();
        if (then.Rider is EffectDef.DealDamage { Amount: QuantityDef.Fixed amount } damage)
            return noun is null ? null
                : $"{damage.PrintedSource ?? self} deals {DefinitionLiterals.Number(amount.Value)} damage to that {noun}'s controller";
        var who = noun is null ? Its : $"That {noun}'s controller ";
        var rider = then.Rider is EffectDef.SearchForLands search ? search with { May = false } : then.Rider;
        var bare = Grammar.Engine.Start().Render(NodeKind.Effect, rider);
        if (then.ForCaster) return SliceInfo.Sentence(bare);
        if (bare.StartsWith("you ", StringComparison.Ordinal)) bare = bare["you ".Length..];
        return bare.StartsWith("create ", StringComparison.Ordinal) ? who + "creates " + bare["create ".Length..]
            : bare.StartsWith("gain ", StringComparison.Ordinal) ? who + "gains " + bare["gain ".Length..]
            : bare.StartsWith("lose ", StringComparison.Ordinal) ? who + "loses " + bare["lose ".Length..]
            : bare.StartsWith(Searches, StringComparison.Ordinal) ? who + MaySearch + bare[Searches.Length..]
            : null;
    }
}
