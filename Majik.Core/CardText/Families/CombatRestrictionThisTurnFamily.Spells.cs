using System.Globalization;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

public sealed partial class CombatRestrictionThisTurnFamily
{
    internal const string SpellPartition = "spell";
    internal const string BesidePartition = "beside";
    private const string Together = " and ";

    private static bool IsSpell(CardEntity card) => LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery");

    private LineReading? ReadSpellOrBeside(CardEntity face, string text, string? faceName)
    {
        if (!IsSpell(face))
            return ReadBesideActivation(face, text) is not null
                ? new(Name, $"{BesidePartition};{ActivatedPartition};{text}", face.Name, faceName)
                : null;

        var frame = ReadSpell(face, text);
        if (frame is null || WriteSpell(frame, face.Name) is null) return null;
        var partition = frame.Effect is EffectDef.Sequence ? BesidePartition + ";" + SpellPartition : SpellPartition;
        return new(Name, $"{partition};{text}", frame.Effect is EffectDef.Sequence { Steps: [EffectDef.DealDamage, _] }
            ? face.Name : null, faceName);
    }

    public override SpellDef? DefineSpell(LineReading reading) =>
        reading.Family == FamilyName && SpellText(reading) is { } text
            ? ReadSpell(new CardEntity { Name = reading.Self ?? "", TypeLine = "Instant",
                ManaCost = text.StartsWith("X target ", StringComparison.Ordinal) ? "{X}" : null }, text)
            : null;

    private static string? SpellText(LineReading reading) => reading.Parameters.Split(';') switch
    {
        [SpellPartition, var text] => text,
        [BesidePartition, SpellPartition, var text] => text,
        _ => null,
    };

    private static ActivatedAbilityDef? BesideActivationOf(LineReading reading) =>
        reading.Family == FamilyName && reading.Parameters.Split(';') is [BesidePartition, ActivatedPartition, var text]
            ? ReadBesideActivation(new CardEntity { Name = reading.Self ?? "", TypeLine = "Creature" }, text)
            : null;

    private string? PrintSpellOrBeside(LineReading reading) =>
        DefineSpell(reading) is not null ? SpellText(reading)
        : BesideActivationOf(reading) is not null ? reading.Parameters.Split(';')[2] : null;

    // The legacy cast path may already supply flashback (CR 702.34). A second
    // instruction, or a rider the legacy path does not prove here, is refused (#5399).
    internal static SpellDefinition? BindCompleteSpell(CardEntity card, Player caster, Func<object, object> resolver, ICard? source)
    {
        if (card.OracleText is not { } oracle || !Candidate(oracle) || !LineText.HasOneFace(card)) return null;
        var lines = PrintedLines.Of(card).Where(line => line.Number > 0).ToArray();
        var body = lines.Length switch
        {
            1 => lines[0],
            2 when FlashbackOracleParser.TryParse(lines[1].Text) is { UnsupportedCost: null } => lines[0],
            _ => null,
        };
        return body is not null && LineText.IsUnconditional(body) && ReadSpell(card, body.Text) is { } spell
            ? BindSpell(spell, card, caster, resolver, source)
            : null;
    }

    // Existing factories retain their independent lines. They run the same
    // typed spell body as generated definitions and the oracle binder.
    internal static SpellDefinition BindFactorySpell(string name, Player? caster, Func<object, object> resolver, bool draws = false)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var spell = PrintedLines.Of(card).Where(line => line.Number > 0 && LineText.IsUnconditional(line))
            .Select(line => ReadSpell(card, line.Text)).OfType<SpellDef>().Single();
        if (draws)
            spell = new SpellDef(spell.Targets, new EffectDef.Sequence(Seq.Of(spell.Effect,
                new EffectDef.Draw(new QuantityDef.Fixed(1)))));
        return BindSpell(spell, card, caster, resolver, null);
    }

    private static SpellDefinition BindSpell(SpellDef spell, CardEntity card, Player? caster,
        Func<object, object> resolver, ICard? source)
    {
        var bound = spell.ToSpellDefinition(source, card.Name, card.ManaCost, caster);
        return bound with
        {
            EffectFactory = chosen => bound.EffectFactory(chosen with
            {
                Targets = [.. chosen.Targets.Select(slot => (IReadOnlyList<object>)[.. slot.Select(resolver)])],
            }),
        };
    }

    internal static SpellDef? ReadSpell(CardEntity face, string line)
    {
        if (!Candidate(line) || !IsSpell(face) || !line.EndsWith('.')) return null;

        var session = Grammar.Engine.Start(face);
        var body = line[..^1];
        if (ReadBeside(new Phrase(body, face), session) is { } sequence)
            return new(new Seq<TargetSpec>(session.Targets), sequence);

        if (ReadRestriction(body) is not { } plain) return null;
        session = Grammar.Engine.Start(face);
        var subject = plain.Subject.StartsWith("X target ", StringComparison.Ordinal) ? plain.Subject : SliceInfo.Lower(plain.Subject);
        if (session.Read<TargetSpec>(NodeKind.Filter, new Phrase(subject, face) { ExactX = true }) is not { } target
            || SliceInfo.Sentence(TargetPhraseFamily.Print(target)) != plain.Subject) return null;

        // CR 601.2c, 608.2b: zero picks and partially legal slots both reach the same
        // ordered list of surviving targets. The rule follows each chosen object (CR 611.2c).
        return new(Seq.Of(target), new EffectDef.RestrictCombat(new Affected.Target(0, target.Max > 1), plain.Restrictions));
    }

    private static ActivatedAbilityDef? ReadBesideActivation(CardEntity card, string line)
    {
        if (!Candidate(line) || !line.Contains(':') || IsSpell(card)) return null;
        var frame = ActivatedFrameFamily.Read(new Phrase(line, card), Grammar.Engine.Start(card), ReadBeside);
        return frame is not null && IsBesideActivation(frame) && RenderBeside(frame) == line && Write(frame, card.Name) is not null
            ? frame : null;
    }

    private static bool IsBesideActivation(ActivatedAbilityDef frame) =>
        // A condition ("Activate only if ...") is no part of this shape either: the writer would leave it out (#6545).
        frame is { Boast: false, MaxSpeed: false, ActivatedFrom: null, CostsLess: null, Timing.If: null, Effect: EffectDef.Sequence sequence }
        && !frame.Costs.Any(cost => cost is CostDef.PutCounters)
        && frame.Targets.Count <= 1 && BesideParts(sequence) is not null;

    private static (string Subject, Seq<Effects.CombatRestriction> Restrictions)? ReadRestriction(string body)
    {
        const string end = " this turn";
        if (!body.EndsWith(end, StringComparison.Ordinal)) return null;
        foreach (var (words, restrictions) in RestrictCombatEffectFamily.Verbs)
        {
            var suffix = " " + words + end;
            if (body.EndsWith(suffix, StringComparison.Ordinal)) return (body[..^suffix.Length], restrictions);
        }

        return null;
    }

    internal static EffectDef.Sequence? ReadTogether(Phrase phrase, IGrammar grammar)
    {
        var body = phrase.Text;
        if (!body.EndsWith(" this turn", StringComparison.Ordinal)) return null;
        var words = RestrictCombatEffectFamily.Verbs[0];
        var joint = Together + words.Words + " this turn";
        if (body.EndsWith(joint, StringComparison.Ordinal))
        {
            var first = phrase with { Text = body[..^joint.Length] };
            EffectDef? effect = grammar.Read<EffectDef.ModifyPt>(NodeKind.Effect, first);
            effect ??= grammar.Read<EffectDef.GrantKeywords>(NodeKind.Effect, first);
            var who = SubjectOf(effect);
            if (who is not (Affected.Target { Slot: 0, JoinedSource: null } or Affected.ThisObject)
                || grammar is not IRenderer renderer
                || renderer.Render(NodeKind.Effect, effect!) is not { } printed
                || printed != first.Text && SliceInfo.Sentence(printed) != first.Text) return null;
            return new(Seq.Of<EffectDef>(effect!, new EffectDef.RestrictCombat(who, words.Restrictions)));
        }

        return null;
    }

    internal static string RenderTogether(EffectDef change, EffectDef.RestrictCombat restriction, IRenderer renderer) =>
        renderer.Render(NodeKind.Effect, change) + Together + RestrictCombatEffectFamily.VerbOf(restriction.Restrictions) + " this turn";

    private static EffectDef.Sequence? ReadBeside(Phrase phrase, IGrammar grammar)
    {
        var body = phrase.Text;
        if (!body.EndsWith(" this turn", StringComparison.Ordinal)) return null;
        if (ReadTogether(phrase, grammar) is { } together) return together;
        var sentence = body.IndexOf(". ", StringComparison.Ordinal);
        if (sentence <= 0 || ReadRestriction(body[(sentence + 2)..]) is not { } anaphora
            || anaphora.Subject is not ("It" or "That creature")) return null;
        var instruction = body[..sentence];
        var counter = grammar.Read<EffectDef.PutCounters>(NodeKind.Effect,
            phrase with { Text = char.ToLowerInvariant(instruction[0]) + instruction[1..] });
        if (counter is { Who: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null } subject }
            && grammar is IRenderer counterRenderer
            && SliceInfo.Sentence(counterRenderer.Render(NodeKind.Effect, counter)) == instruction)
            return new(Seq.Of<EffectDef>(counter, new EffectDef.RestrictCombat(subject, anaphora.Restrictions)));

        const string targetText = "target creature";
        if (FixedDamagePhrase.Read(instruction + ".", targetText) is not { } damage || phrase.Card is not { } card
            || !SelfReference.IsWholeReference(damage.Source, card)
            || !int.TryParse(damage.Amount, NumberStyles.None, CultureInfo.InvariantCulture, out var amount) || amount <= 0
            || DefinitionLiterals.Number(amount) != damage.Amount) return null;

        // CR 608.2b–c: both instructions use the one chosen target. Prevention and
        // replacement can change the first instruction's outcome without gating the second.
        var recipient = new Affected.Target(grammar.DeclareTarget(TargetSpec.CreaturePermanent));
        return new(Seq.Of<EffectDef>(new EffectDef.DealDamage(recipient, new QuantityDef.Fixed(amount)),
            new EffectDef.RestrictCombat(recipient, anaphora.Restrictions)));
    }

    private static Affected? SubjectOf(EffectDef? effect)
    {
        if (effect is EffectDef.ModifyPt pump && pump.Duration == DurationDef.UntilEndOfTurn
            && WriteQuantity(pump.Power) is not null && WriteQuantity(pump.Toughness) is not null) return pump.Who;
        if (effect is EffectDef.GrantKeywords grant && grant.Duration == DurationDef.UntilEndOfTurn) return grant.Who;
        if (effect is EffectDef.PutCounters counters) return counters.Who;
        return effect is EffectDef.DealDamage { Recipient: Affected.Target, Amount: QuantityDef.Fixed { Value: > 0 } } damage ? damage.Recipient : null;
    }

    private static (EffectDef First, EffectDef.RestrictCombat Restriction)? BesideParts(EffectDef.Sequence sequence) =>
        sequence.Steps is [var first, EffectDef.RestrictCombat { Duration: null, Requirement: null } restriction]
        && SubjectOf(first) == restriction.Who
        && restriction.Who is (Affected.ThisObject or Affected.Target { Slot: 0, JoinedSource: null })
            ? (first, restriction) : null;

    private static string RenderBeside(ActivatedAbilityDef frame)
    {
        // The activation rows use "It" on the sorcery-speed counter grant and
        // "That creature" on the other second sentences. Both reuse slot zero.
        return ActivatedFrameFamily.Render(frame, Grammar.Engine.Start(), (node, renderer) =>
        {
            var (first, restriction) = BesideParts((EffectDef.Sequence)node)!.Value;
            var verb = RestrictCombatEffectFamily.VerbOf(restriction.Restrictions) + " this turn";
            if (first is EffectDef.DealDamage { Amount: QuantityDef.Fixed amount })
                return $"This creature deals {DefinitionLiterals.Number(amount.Value)} damage to target creature. That creature {verb}";
            var text = renderer.Render(NodeKind.Effect, first);
            if (first is EffectDef.PutCounters)
                return $"{text}. {(frame.Timing == TimingDef.Sorcery ? "It" : "That creature")} {verb}";
            return RenderTogether(first, restriction, renderer);
        });
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName) => WriteSpell(spell, cardName);

    private static AbilitySourceCall? WriteSpell(SpellDef spell, string cardName)
    {
        if (spell.Targets is not [var target] || TargetSpecSource.TryWrite(target) is not { } targetSource
            || spell.Effect is not (EffectDef.RestrictCombat or EffectDef.Sequence)) return null;
        if (spell.Effect is EffectDef.RestrictCombat { Requirement: not null }) return null;
        var restriction = spell.Effect as EffectDef.RestrictCombat
            ?? BesideParts((EffectDef.Sequence)spell.Effect)?.Restriction;
        if (restriction is not { Duration: null } || restriction.Who != new Affected.Target(0, target.Max > 1)) return null;
        var namespaces = new SortedSet<string>(StringComparer.Ordinal)
        {
            "Majik.Core.CardText.Families", "Majik.Core.Cards.Types", "Majik.Core.Targeting", "Majik.Core.Effects",
        };
        return WriteEffect(spell.Effect, cardName, namespaces) is { } effect
            ? AbilitySourceCall.Needing($"Spell(static targets => targets.Target({targetSource}),\n            {effect})", [.. namespaces])
            : null;
    }

    private static string? WriteEffect(EffectDef effect, string cardName, SortedSet<string> namespaces)
    {
        if (effect is EffectDef.RestrictCombat { Duration: null, Requirement: null } restriction && WriteSubject(restriction.Who, cardName) is { } subject)
        {
            var verbs = string.Join(", ", restriction.Restrictions.Select(r => $"CombatRestriction.{r}"));
            return $"new EffectDef.RestrictCombat({subject}, Seq.Of({verbs}))";
        }

        if (effect is not EffectDef.Sequence sequence || BesideParts(sequence) is not { } parts
            || WriteSubject(parts.Restriction.Who, cardName) is not { } who) return null;
        var first = WriteBesideFirst(parts.First, who, namespaces);
        if (first is null) return null;
        if (parts.First is EffectDef.ModifyPt) namespaces.Add("Majik.Core.Layers");
        return $"new EffectDef.Sequence(Seq.Of<EffectDef>({first},\n                {WriteEffect(parts.Restriction, cardName, namespaces)}))";
    }

    private static string? WriteBesideFirst(EffectDef effect, string who, SortedSet<string> namespaces)
    {
        if (effect is EffectDef.ModifyPt pump && WriteQuantity(pump.Power) is { } p && WriteQuantity(pump.Toughness) is { } t)
            return $"new EffectDef.ModifyPt({who}, {p}, {t}, DurationDef.UntilEndOfTurn)";
        if (effect is EffectDef.GrantKeywords grant) return WriteGrant(grant, who);
        if (effect is EffectDef.PutCounters counters) return WriteCounters(counters, who, namespaces);
        return effect is EffectDef.DealDamage { Amount: QuantityDef.Fixed damage }
            ? $"new EffectDef.DealDamage({who}, new QuantityDef.Fixed({DefinitionLiterals.Number(damage.Value)}))"
            : null;
    }

    internal static string? WriteQuantity(QuantityDef quantity)
    {
        if (quantity is QuantityDef.Fixed fixedValue) return $"new QuantityDef.Fixed({DefinitionLiterals.Number(fixedValue.Value)})";
        // The signed quantity reader keeps negative zero so the line renders exactly.
        return quantity is QuantityDef.Negated { Inner: QuantityDef.Fixed { Value: 0 } }
            ? "new QuantityDef.Negated(new QuantityDef.Fixed(0))" : null;
    }

    private static string? WriteGrant(EffectDef.GrantKeywords grant, string who)
    {
        if (grant.Keywords is not [var keyword] || keyword.Value is not null
            || !KeywordNames.TryCanonical(keyword.Name, out _)) return null;
        var name = DefinitionLiterals.Literal(keyword.Name);
        return $"EffectDef.Grant({who}, {name})";
    }

    private static string? WriteCounters(EffectDef.PutCounters counters, string who, SortedSet<string> namespaces)
    {
        var kind = counters.Counter == Counters.CounterType.PlusOnePlusOne ? "PlusOnePlusOne"
            : counters.Counter == Counters.CounterType.MinusOneMinusOne ? "MinusOneMinusOne" : null;
        if (kind is null) return null;
        namespaces.Add("Majik.Core.Counters");
        return $"new EffectDef.PutCounters({who}, CounterType.{kind}, {DefinitionLiterals.Number(counters.Count)})";
    }
}
