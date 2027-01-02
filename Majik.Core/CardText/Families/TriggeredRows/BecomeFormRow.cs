using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "It becomes a 5/5 Treefolk creature with ...", "this permanent becomes an enchantment": the source takes a new form
/// that lasts until it leaves (CR 205.1a, 611.2a). "It" is the source only where an "if" names it (CR 201.5, 603.4).
/// </summary>
internal sealed partial class BecomeFormRow : TriggerInstructionRow
{
    private const string Becomes = " becomes ";
    private const string Enchantment = "an enchantment";
    private const string Creature = " creature";
    private const string With = " with ";
    private const string And = " and ";
    private const string SpellSize = " with power and toughness each equal to that spell's mana value";
    private const string ProtectionFrom = "protection from ";
    private const string FromThatSpell = "protection from each of that spell's colors";

    internal const string Name = "become-form";
    internal override string Id => Name;

    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.BecomeForm),
        InstructionHost.Trigger | InstructionHost.Activation | InstructionHost.Spell,
        ["It" + Becomes, "This permanent" + Becomes, "This enchantment" + Becomes])
    {
        Candidate = HasSizeWords,
    };

    internal override bool Records(EffectDef effect) => effect is EffectDef.BecomeForm;
    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.BecomeForm form && (Modern(form) || form is { UntilEndOfTurn: false, Subject: null });

    internal override int? TargetSlot(EffectDef effect) => effect is EffectDef.BecomeForm form
        ? form.JoinedTargetSlot ?? form.SizeTargetSlot : null;

    internal override bool MayBeOptional(EffectDef effect) => effect is EffectDef.BecomeForm
        { SizeSyntax: EffectDef.BecomeForm.SizeWording.HavePossessive or EffectDef.BecomeForm.SizeWording.HaveTarget };

    internal override bool AcceptsHost(EffectDef effect, InstructionHost host, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.BecomeForm form && (host == InstructionHost.Trigger
            || !MayBeOptional(form) && (form.EventAmountNeeds & ~TriggerOffer.Source) == TriggerOffer.None
                && (host == InstructionHost.Activation && (Modern(form) || form.Type == CardType.Enchantment)
                    || host == InstructionHost.Spell && Modern(form) && form.Subject is not null));

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        TargetSlot(effect) is null ? targets.Count == 0
        : effect is EffectDef.BecomeForm { Subject: Affected.ControlledByTarget }
            ? targets is [var player] && (player == TargetSpec.Player() || player == TargetSpec.Opponent())
            : One(targets, ZoneType.Battlefield)
                || targets is [var defender] && defender == TargetSpec.CreatureDefendingPlayerControls;

    internal override InstructionHost JoinedHosts => InstructionHost.Spell;
    internal override bool MatchesJoined(EffectDef effect) =>
        effect is EffectDef.BecomeForm { Subject: Affected.Target } form && Modern(form);

    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) =>
        grammar is Grammar.Session session && ReadModern(phrase, session) is { } form && MatchesJoined(form) ? form : null;

    // CR 603.8: a state trigger fires again while its state holds, so its new form must be what ends the "if".
    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        effect is EffectDef.BecomeForm form
        && !(trigger is TriggerDef.AttacksSelf && condition is ConditionDef.YouControlAtLeast)
        && (form is not { AddsTypes: true, Subject: Affected.ControlledByTarget } || trigger is TriggerDef.EntersSelf)
        && (trigger is not TriggerDef.ControlState
            || condition is ConditionDef.SourceCardType { Type: CardType.Enchantment }
                && form is { Subject: null, Type: CardType.Creature, UntilEndOfTurn: false });

    internal override TriggerOffer Needs(EffectDef effect)
    {
        var form = (EffectDef.BecomeForm)effect;
        var subject = form.Subject is null ? TriggerOffer.SourcePermanent : TriggerOffer.None;
        return subject
            | (form.Subject is Affected.TriggeringPermanent ? TriggerOffer.BattlefieldCreature : TriggerOffer.None)
            | (form.PrintedReference == "it" ? TriggerOffer.It : TriggerOffer.None)
            | (form.ProtectionFromThatSpell ? TriggerOffer.ExactCast : TriggerOffer.None)
            | form.EventAmountNeeds
            | (form.ReadsAnnouncedX ? TriggerOffer.AnnouncedX : TriggerOffer.None);
    }

    internal override TriggerOffer Needs(EffectDef effect, InstructionHost host) =>
        host == InstructionHost.Trigger ? Needs(effect) : TriggerOffer.None;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        if (HasSizeWords(phrase.Text)) return ReadModern(phrase, session);
        var text = phrase.Text;
        var at = text.IndexOf(Becomes, StringComparison.Ordinal);
        if (at <= 0) return null;
        var self = text[..at];
        if (self.StartsWith("This ", StringComparison.Ordinal)) self = "t" + self[1..];
        if (self == "it" ? phrase.Referent != Referent.Source : !SelfReference.IsWholeReference(self, phrase.Card))
            return null;
        return ReadForm(new EffectDef.BecomeForm(self), text[(at + Becomes.Length)..], phrase.Card) is { } form
            && Words(form) is { } words && (words == text || SliceInfo.Sentence(words) == text) ? form : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is not EffectDef.BecomeForm form ? null
        : Modern(form) ? ModernWords(form, renderer)
        : !form.UntilEndOfTurn ? Words(form) : null;

    private static EffectDef.BecomeForm? ReadForm(EffectDef.BecomeForm form, string words, CardEntity? card)
    {
        if (words == Enchantment) return form with { Type = CardType.Enchantment };
        var quoted = QuotedAbility.TrySplit(words, out var before, out _, out var inside) ? inside : null;
        if (quoted is not null) words = before;
        if (words.EndsWith(SpellSize, StringComparison.Ordinal))
        {
            words = words[..^SpellSize.Length];
            form = form with
            {
                Power = new QuantityDef.TriggeringSpellManaValue(),
                Toughness = new QuantityDef.TriggeringSpellManaValue(),
            };
        }

        var keywords = new List<string>();
        var with = words.IndexOf(With, StringComparison.Ordinal);
        if (with >= 0)
        {
            foreach (var ability in words[(with + With.Length)..].Split(And))
            {
                if (ability == FromThatSpell) form = form with { ProtectionFromThatSpell = true };
                else if (ability.StartsWith(ProtectionFrom, StringComparison.Ordinal))
                {
                    if (form.Protection is not null || ProtectionGrantDef.Read(ability[ProtectionFrom.Length..]) is not { } from)
                        return null;
                    form = form with { Protection = from };
                }
                else if (GrantedKeywordFamily.IsPlain(ability)) keywords.Add(SliceInfo.Sentence(ability));
                else return null;
            }
            words = words[..with];
        }

        if (!words.EndsWith(Creature, StringComparison.Ordinal)) return null;
        // "a 3/2 Elk Beast": the article, the size where one is printed, then the creature types.
        var parts = words[..^Creature.Length].Split(' ');
        var types = 1;
        if (parts.Length > 1 && parts[1].IndexOf('/') is > 0 and var slash)
        {
            if (form.Power is not null
                || !int.TryParse(parts[1].AsSpan(0, slash), NumberStyles.None, CultureInfo.InvariantCulture, out var power)
                || !int.TryParse(parts[1].AsSpan(slash + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var toughness))
                return null;
            form = form with { Power = new QuantityDef.Fixed(power), Toughness = new QuantityDef.Fixed(toughness) };
            types = 2;
        }

        // A form with no size of its own is not one a noncreature can take (CR 208.1).
        if (form.Power is null || parts.Length <= types) return null;
        var subtypes = new List<CardSubtype>();
        foreach (var word in parts[types..])
        {
            if (CreatureTypes.ToSubtype(word) is not { } subtype || !CreatureTypes.IsCreatureType(subtype)) return null;
            subtypes.Add(subtype);
        }

        form = form with { Type = CardType.Creature, Subtypes = Seq.Of([.. subtypes]), Keywords = Seq.Of([.. keywords]) };
        if (quoted is null) return form;
        return ReadQuoted(quoted, form, card) is { } given ? form with { Quoted = given } : null;
    }

    // CR 201.5: "this creature" in the quote is the permanent in its new form.
    private static CardEntity Bearer(EffectDef.BecomeForm form, string name, string text) => new()
    {
        Name = name,
        TypeLine = $"Creature — {string.Join(' ', form.Subtypes.Select(SubtypeNames.Printed))}",
        OracleText = text,
    };

    private static AbilityDef? ReadQuoted(string quoted, EffectDef.BecomeForm form, CardEntity? card)
    {
        var bearer = Bearer(form, card?.Name ?? "", quoted);
        return QuotedAbility.ReadPermanentLine(bearer, quoted)?.Abilities is [RuleEffects.StaticAttackRule rule]
            ? rule : QuotedAbility.ReadGiven(quoted, bearer) as TriggeredAbilityDef;
    }

    internal static string? QuotedWords(EffectDef.BecomeForm form) => form.Quoted switch
    {
        RuleEffects.StaticAttackRule rule => ConditionalCombatRestrictionFamily.PrintGiven(rule),
        { } ability => QuotedAbility.PrintGiven(ability, Bearer(form, "", "")),
        _ => null,
    };

    private static string? Words(EffectDef.BecomeForm form)
    {
        if (form.PrintedReference is not { Length: > 0 }) return null;
        var head = form.PrintedReference + Becomes;
        if (form.Type == CardType.Enchantment)
            return form == new EffectDef.BecomeForm(form.PrintedReference) { Type = CardType.Enchantment }
                ? head + Enchantment : null;
        if (form.Type != CardType.Creature || form.Subtypes.Count == 0) return null;

        var noun = string.Join(' ', form.Subtypes.Select(SubtypeNames.Printed));
        var size = "";
        var tail = "";
        if (form is { Power: QuantityDef.Fixed power, Toughness: QuantityDef.Fixed toughness })
            size = $"{DefinitionLiterals.Number(power.Value)}/{DefinitionLiterals.Number(toughness.Value)} ";
        else if (form is { Power: QuantityDef.TriggeringSpellManaValue, Toughness: QuantityDef.TriggeringSpellManaValue })
            tail = SpellSize;
        else return null;
        var article = size.Length == 0 ? SliceInfo.Article(noun)
            : size.StartsWith('8') || size.StartsWith("11/", StringComparison.Ordinal) ? "an" : "a";

        List<string> abilities = [.. form.Keywords.Select(SliceInfo.Lower)];
        if (form.Protection is { } protection) abilities.Add(ProtectionFrom + protection.Text);
        if (form.ProtectionFromThatSpell) abilities.Add(FromThatSpell);
        if (form.Quoted is not null)
        {
            var words = QuotedWords(form);
            if (words is null) return null;
            abilities.Add($"\"{words}\"");
        }

        return head + article + " " + size + noun + Creature + tail
            + (abilities.Count == 0 ? "" : With + string.Join(And, abilities));
    }
}
