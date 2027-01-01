using System.Globalization;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 615.7: one finite prevention pool per recipient, by the words common to spells and abilities.</summary>
internal sealed class PreventDamageRow : TriggerInstructionRow
{
    private const string Prefix = "prevent the next ";
    private const string Damage = " damage that would be dealt to ";
    private const string CombatDamage = " combat" + Damage;
    private const string Duration = " this turn";
    private const string Group = "each ";
    private const string Radiance = " and each other creature that shares a color with it";

    internal override string Id => "prevent-damage";
    internal override InstructionExposure Exposure { get; } =
        new(typeof(EffectDef.PreventDamage), InstructionHost.Spell | InstructionHost.Trigger | InstructionHost.Activation, [Prefix]);

    internal override bool ReservesLegacyRecords => false;
    internal override bool Matches(EffectDef effect) => Records(effect);
    internal override bool Records(EffectDef effect) => effect is EffectDef.PreventDamage;
    internal override bool MatchesExposed(EffectDef effect) => Records(effect);
    internal override InstructionHost JoinedHosts => InstructionHost.Spell | InstructionHost.Trigger | InstructionHost.Activation;
    internal override IReadOnlyList<string> JoinedWords { get; } = [Prefix];
    internal override bool MatchesJoined(EffectDef effect) => Records(effect);
    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) => ReadEffect(phrase, grammar);
    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => ReadEffect(phrase, session);
    internal override int? TargetSlot(EffectDef effect) => effect.JoinedTargetSlot;

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.PreventDamage { Recipient: Affected.Target }
            ? targets is [{ Min: 1, Max: 1 } target] && SourceDamagePhrase.IsDamageable(target, upToOne: false)
            // Radiance spreads from a creature.
            : effect is EffectDef.PreventDamage { Recipient: Affected.SharingAColor }
                ? targets is [{ Min: 1, Max: 1 } creature] && creature == TargetSpec.CreaturePermanent
                : targets.Count == 0;

    internal override TriggerOffer Needs(EffectDef effect) =>
        effect is EffectDef.PreventDamage shield
            ? (shield.Recipient is Affected.ThisObject self ? Changes(self) : TriggerOffer.None) | shield.EventAmountNeeds
            : TriggerOffer.None;

    internal override bool UsesControllerAlone(EffectDef effect) =>
        effect is EffectDef.PreventDamage { Players: DamagedPlayers.You, Amount: QuantityDef.Fixed };

    internal override bool MayBeOptional(EffectDef effect) => effect is EffectDef.PreventDamage;

    private static EffectDef? ReadEffect(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text.TrimEnd('.');
        if (!text.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var counted = CountedSentence.ReadWhereX(phrase with { Text = text }, grammar);
        if (counted.HasValue) text = counted.Value.Head;
        if (!text.EndsWith(Duration, StringComparison.Ordinal)) return null;
        var endOfAmount = text.IndexOf(' ', Prefix.Length);
        if (endOfAmount < 0) return null;
        var printed = text[Prefix.Length..endOfAmount];
        var amount = printed == "X" ? counted?.Amount ?? QuantityDef.AnnouncedX
            : counted is null && int.TryParse(printed, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                && number > 0 && DefinitionLiterals.Number(number) == printed ? QuantityDef.Of(number) : null;
        if (amount is null) return null;
        var rest = text.AsSpan(endOfAmount);
        var combat = rest.StartsWith(CombatDamage, StringComparison.Ordinal);
        var verb = combat ? CombatDamage : Damage;
        if (!rest.StartsWith(verb, StringComparison.Ordinal)) return null;
        var subjectStart = endOfAmount + verb.Length;
        var subjectEnd = text.Length - Duration.Length;
        if (subjectStart >= subjectEnd) return null;
        var subject = text[subjectStart..subjectEnd];

        if (subject == "you") return new EffectDef.PreventDamage(null, amount, DamagedPlayers.You, combat);
        if (subject.StartsWith(Group, StringComparison.Ordinal))
            return GroupDamagePhrase.Read(subject) is var (group, players)
                ? new EffectDef.PreventDamage(group, amount, players, combat) : null;
        if (subject.EndsWith(Radiance, StringComparison.Ordinal))
            return subject[..^Radiance.Length] == TargetSpec.CreaturePermanent.Description
                ? new EffectDef.PreventDamage(new Affected.SharingAColor(grammar.DeclareTarget(TargetSpec.CreaturePermanent)),
                    amount, CombatOnly: combat) : null;
        var recipient = subject switch
        {
            "it" when phrase.Referent == Referent.Source => new Affected.ThisObject(subject),
            "this creature" => Affected.ThisObject.ThisCreature,
            "enchanted creature" => new Affected.AttachedHost(Attachment.Enchanted),
            _ when subject != WholeLineFamily.OwnName && SelfReference.IsWholeReference(subject, phrase.Card) =>
                new Affected.ThisObject(subject),
            _ => SourceDamagePhrase.TargetOf(subject, phrase.Card, grammar, upToOne: false) is { } target
                ? new Affected.Target(grammar.DeclareTarget(target)) : (Affected?)null,
        };
        return recipient is not null ? new EffectDef.PreventDamage(recipient, amount, CombatOnly: combat) : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer)
    {
        if (effect is not EffectDef.PreventDamage shield) return null;
        var recipient = shield.Recipient is Affected.Each group
            ? GroupDamagePhrase.Print(group, shield.Players, splitTypes: true)
            : shield.Recipient is Affected.Target target ? renderer.Target(target.Slot).Description
            : shield.Recipient is Affected.SharingAColor spread ? renderer.Target(spread.Slot).Description + Radiance
            : shield.Recipient is Affected.ThisObject { PrintedReference: { } self } && self != "This creature" ? self
            : shield.Recipient is { } who ? SliceInfo.Lower(who.InstructionWords(renderer))
            : shield.Players == DamagedPlayers.You ? "you" : null;
        if (recipient is null) return null;
        var number = shield.Amount is QuantityDef.Fixed fixedAmount ? DefinitionLiterals.Number(fixedAmount.Value) : "X";
        var instruction = Prefix + number + (shield.CombatOnly ? CombatDamage : Damage) + recipient + Duration;
        return shield.Amount is QuantityDef.Fixed or QuantityDef.X ? instruction
            : CountedSentence.Insert(instruction, shield.Amount, CountedSentence.Placement.DefinedX, renderer);
    }
}
