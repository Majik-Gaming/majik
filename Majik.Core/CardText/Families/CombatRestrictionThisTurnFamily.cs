using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"[costs]: [one object] can't be blocked / can't block / can't attack or block this turn." An activated ability
/// that restricts one object until cleanup (CR 602.2, 508.1c, 509.1b, 611.2a, 514.2).</summary>
/// <remarks>
/// The <c>activated</c> partition reads a whole unconditional paragraph of a permanent. The object is the card itself, one
/// target (chosen as the ability is put on the stack and checked again as it resolves, CR 602.2b, 608.2b) or the permanent
/// the card is attached to. The frame is the one <see cref="ActivatedFrameFamily"/> reads, so its costs, its flavor word
/// and its activation restriction are those of any activation.
/// <para>One line is left unread: "{M}: This creature can't be blocked this turn." with no other cost or word, a mana-only
/// activation on its own source, which is <c>Majik-Gaming/majik#6101</c>'s row.</para>
/// <para>Citation: <c>activated;frame;subject;verb</c>, with <c>;restriction sentence</c> where the line has one. The frame is
/// the printed costs after any flavor word; the subject is <c>this</c> for the card itself.</para>
/// </remarks>
public sealed partial class CombatRestrictionThisTurnFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "combat-restriction-this-turn";
    internal const string ActivatedPartition = "activated";
    private const string Self = "this";
    private const string Dash = " — ";
    private const string Cant = "can't ";
    private const string Duration = " this turn.";
    private const string SacrificeItself = "Sacrifice this ";

    public CombatRestrictionThisTurnFamily() : base(FamilyName,
        "CR 602.2", "CR 602.2b", "CR 508.1c", "CR 509.1b", "CR 509.1h", "CR 608.2b", "CR 611.2a", "CR 611.2c", "CR 400.7", "CR 514.2") =>
        Info = Info with { Item = "Majik-Gaming/majik#6234", Form = ProofForm.Scenarios,
            Partitions = [ActivatedPartition, AnimationPartition, LandAnimationPartition, SpellPartition, BesidePartition],
            Exclusions = [new(Scenario.Replacement, "CR 611.1, 614.1: the animation and combat rule change no event.", AnimationPartition),
                new(Scenario.Replacement, "CR 611.1, 614.1: the animation and combat rule change no event.", LandAnimationPartition)] };

    // Keep the common binder and catalog misses out of the grammar: a line without the verb costs one search.
    private static bool Candidate(string text) => text.Contains(Cant, StringComparison.Ordinal)
        && text.Contains(Duration, StringComparison.Ordinal);

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !Candidate(text)) return null;
        var bare = LineText.Bare(text);
        if (LineText.UnconditionalParagraph(card, bare) is not { } paragraph || LineText.FaceEntity(card, paragraph.Face) is not { } face)
            return null;

        if (ReadFrame(face, paragraph.Text, out var shape) is not null)
            return new LineReading(Name, shape.Parameters, shape.PrintedSelf, paragraph.Face);
        return ReadSpellOrBeside(face, paragraph.Text, paragraph.Face);
    }

    /// <summary>The ability a card prints, on a card that is not built from that line (a named-card factory, for its other
    /// lines): the reader's frame, bound to <paramref name="card"/>.</summary>
    internal static ActivatedAbility Printed(ICard card, Player owner, string line) =>
        (ReadFrame(new CardEntity { Name = card.Name, TypeLine = "Creature" }, line)
            ?? throw new ArgumentException($"{card.Name}: '{line}' is not a line this family reads.", nameof(line)))
        .Bind(card, owner);

    // The binder already has a single face and has checked its paragraph boundaries.
    internal static ActivatedAbilityDef? ReadFrame(CardEntity card, string line) =>
        ReadFrame(card, line, out _) ?? ReadBesideActivation(card, line);

    private static ActivatedAbilityDef? ReadFrame(CardEntity card, string line, out Shape shape)
    {
        shape = default;
        if (!Candidate(line) || !line.Contains(':') || IsSpell(card)) return null;
        var frame = ArtifactAnimationFamily.Candidate(line) || LandAnimationFamily.Candidate(line)
            ? ReadAnimationRider(card, line)
            : Grammar.Engine.ReadLine<ActivatedAbilityDef>(line, card, out _);
        if (frame is null || Match(frame) is not { } match || Render(frame) != line) return null;
        shape = match;
        return frame;
    }

    protected override string? PrintLine(LineReading reading)
    {
        var line = FrameOf(reading) is { } frame ? Render(frame) : PrintSpellOrBeside(reading);
        if (line is null) return null;
        return reading.Rest is { } face ? $"{face}: {line}" : line;
    }

    // Card records separate citations with commas. Spell and beside lines can contain
    // signed numbers, so their commas must have a different escape.
    public override string Cite(LineReading reading) =>
        HoldsSignedNumbers(reading.Parameters)
            ? base.Cite(reading).Replace(",", "%2C", StringComparison.Ordinal)
            : base.Cite(reading).Replace(',', '+');

    private static bool HoldsSignedNumbers(string parameters) =>
        parameters.StartsWith(SpellPartition + ";", StringComparison.Ordinal)
        || parameters.StartsWith(BesidePartition + ";", StringComparison.Ordinal);

    public override LineReading? Uncite(string citation, CardEntity? card = null)
    {
        if (card is null)
            return base.Uncite(HoldsSignedNumbers(citation[(citation.IndexOf('(') + 1)..])
                ? citation.Replace("%2C", ",", StringComparison.Ordinal)
                : citation.Replace('+', ','));
        var matches = ReadDistinctPrintedLines(card).Where(read => Cite(read) == citation).Distinct().Take(2).ToArray();
        return matches is [var only] ? only : null;
    }

    // The words a line uses for its own card are the name the writer can spell without a literal.
    public override Seq<AbilityDef>? Define(LineReading reading) =>
        (FrameOf(reading) ?? BesideActivationOf(reading)) is { } frame && Write(frame, reading.Self ?? "") is not null
            ? Seq.Of<AbilityDef>(frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is ActivatedAbilityDef frame && (Match(frame) is not null || IsBesideActivation(frame)) ? Write(frame, cardName) : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is ActivatedAbilityDef frame
            ? Match(frame) is not null ? Render(frame) : IsBesideActivation(frame) ? RenderBeside(frame) : null
            : null;

    private static string Render(ActivatedAbilityDef frame) => PlainAnimation(frame) is { } animation
        ? FixedAnimationFamily.Render(animation)[..^1] + (RetainsLand(animation) ? "." + LandAnimationRider : AnimationRider) + "."
        : Grammar.Engine.Start().Render(NodeKind.Ability, frame);

    /// <summary>The frame a reading stands for, or null when its parameters are not ones the family reads.</summary>
    private static ActivatedAbilityDef? FrameOf(LineReading reading)
    {
        if (reading.Family != FamilyName) return null;
        if (reading.Parameters.StartsWith(AnimationPartition + ";", StringComparison.Ordinal))
            return reading.Self is null
                ? ReadAnimationRider(null, reading.Parameters[(AnimationPartition.Length + 1)..] + AnimationRider + ".")
                : null;
        if (reading.Parameters.StartsWith(LandAnimationPartition + ";", StringComparison.Ordinal))
            return reading.Self is null
                ? ReadAnimationRider(null, reading.Parameters[(LandAnimationPartition.Length + 1)..] + "." + LandAnimationRider + ".")
                : null;
        var parts = reading.Parameters.Split(';');
        if (parts.Length is not (4 or 5) || parts[0] != ActivatedPartition) return null;

        var (word, costText) = parts[1].IndexOf(Dash, StringComparison.Ordinal) is var dash && dash > 0
            ? (parts[1][..dash], parts[1][(dash + Dash.Length)..])
            : (null, parts[1]);
        if (word is not null && ActivatedFrameFamily.IsRulesWord(word)) return null;

        var session = Grammar.Engine.Start();
        var costs = new List<CostDef>();
        foreach (var part in costText.Split(", "))
        {
            // "Sacrifice this X" names the source (CR 201.5): the grammar needs the card to know that, a citation has none.
            var cost = part.StartsWith(SacrificeItself, StringComparison.Ordinal)
                ? new CostDef.SacrificeSelf(part["Sacrifice ".Length..])
                : session.Read<CostDef>(NodeKind.Cost, new Phrase(part));
            if (cost is null) return null;
            costs.Add(cost);
        }

        var targets = new List<TargetSpec>();
        Affected who;
        if (parts[2] == Self)
        {
            if (!IsPrintedReference(reading.Self)) return null;
            who = new Affected.ThisObject(reading.Self);
        }
        else if (session.Read<Affected.AttachedHost>(NodeKind.Filter, new Phrase(parts[2])) is { } host)
        {
            who = host;
        }
        else if (session.Read<TargetSpec>(NodeKind.Filter, new Phrase(parts[2])) is { Max: 1 } target)
        {
            who = new Affected.Target(0);
            targets.Add(target);
        }
        else
        {
            return null;
        }

        var verb = RestrictCombatEffectFamily.Verbs.FirstOrDefault(v => v.Words == parts[3]);
        var timing = TimingDef.AnyTime;
        if (parts.Length == 5)
        {
            if (!parts[4].StartsWith(ActivationRestrictionText.Prefix, StringComparison.Ordinal) || !parts[4].EndsWith('.')
                || ActivationRestrictionText.Read(parts[4][ActivationRestrictionText.Prefix.Length..^1]) is not { } restriction)
                return null;
            timing = restriction;
        }

        if (verb.Words is null) return null;
        var frame = new ActivatedAbilityDef(new Seq<CostDef>(costs), new Seq<TargetSpec>(targets),
            new EffectDef.RestrictCombat(who, verb.Restrictions), timing, word);
        // The parameters are exactly the ones the frame is cited by: no second spelling stands for it.
        return Match(frame) is { } shape && shape.Parameters == reading.Parameters ? frame : null;
    }

    /// <summary>What a citation says of a frame the family reads, or null for any other frame.</summary>
    private static Shape? Match(ActivatedAbilityDef frame)
    {
        if (PlainAnimation(frame) is { } animation)
            return new Shape((RetainsLand(animation) ? LandAnimationPartition : AnimationPartition)
                + ";" + FixedAnimationFamily.Render(animation)[..^1], null);
        if (frame is not { Effect: EffectDef.RestrictCombat effect, Boast: false, MaxSpeed: false, ActivatedFrom: null })
            return null;

        var renderer = Grammar.Engine.Start();
        string subject;
        string? self = null;
        if (effect.Who is Affected.ThisObject { PrintedReference: { } reference } && IsPrintedReference(reference) && frame.Targets.Count == 0)
            (subject, self) = (Self, reference);
        else if (effect.Who is Affected.AttachedHost host && frame.Targets.Count == 0)
            subject = renderer.Render(NodeKind.Filter, host);
        else if (effect.Who is Affected.Target { Slot: 0, Distributive: false, JoinedSource: null } && frame.Targets is [{ Max: 1 } target])
            subject = renderer.Render(NodeKind.Filter, target);
        else
            return null;

        if (IsLeftToItsOwnItem(frame, effect)) return null;
        var costs = string.Join(", ", frame.Costs.Select(cost => renderer.Render(NodeKind.Cost, cost)));
        var head = frame.FlavorWord is { } word ? word + Dash + costs : costs;
        var rider = ActivationRestrictionText.Print(frame.Timing);
        var parameters = $"{ActivatedPartition};{head};{subject};{RestrictCombatEffectFamily.VerbOf(effect.Restrictions)}"
            + (rider.Length == 0 ? "" : ";" + rider);
        return new Shape(parameters, self);
    }

    // Majik-Gaming/majik#6101: "{M}: This creature can't be blocked this turn." and no other word.
    private static bool IsLeftToItsOwnItem(ActivatedAbilityDef frame, EffectDef.RestrictCombat effect) =>
        frame is { Costs: [CostDef.Mana], FlavorWord: null } && frame.Timing == TimingDef.AnyTime
        && effect.Who == Affected.ThisObject.ThisCreature
        && effect.Restrictions == RestrictCombatEffectFamily.Verbs[0].Restrictions;

    private static bool IsPrintedReference(string? text) => !string.IsNullOrWhiteSpace(text)
        && text == text.Trim() && !text.Contains(SelfReference.Mark, StringComparison.Ordinal)
        && text.AsSpan().IndexOfAny("\r\n:\"“”;") < 0;

    /// <summary>The builder call of a frame, or null when one of its terms has no spelling in a definition.</summary>
    private static AbilitySourceCall? Write(ActivatedAbilityDef frame, string cardName)
    {
        if (PlainAnimation(frame) is { } animation)
            return FixedAnimationFamily.Write(animation,
                "new EffectDef.RestrictCombat(new Affected.ThisObject(), Seq.Of(CombatRestriction.CannotBeBlocked))");
        var namespaces = new SortedSet<string>(StringComparer.Ordinal) { "Majik.Core.Effects" };

        var costs = new List<string>(frame.Costs.Count);
        foreach (var cost in frame.Costs)
        {
            if (WriteCost(cost, cardName, namespaces) is not { } source) return null;
            costs.Add(source);
        }

        var targets = "default";
        if (frame.Targets is [var target])
        {
            if (TargetSpecSource.TryWrite(target) is not { } source) return null;
            targets = $"Seq.Of({source})";
            namespaces.UnionWith(["Majik.Core.Targeting", "Majik.Core.Cards.Types", "Majik.Core.CardText.Families",
                .. TargetSpecSource.NamespacesOf(source)]);
        }

        if (WriteEffect(frame.Effect, cardName, namespaces) is not { } effect) return null;

        var timing = frame.Timing == TimingDef.AnyTime ? "TimingDef.AnyTime"
            : frame.Timing == TimingDef.Sorcery ? "TimingDef.Sorcery"
            : frame.Timing == TimingDef.OncePerTurn ? "TimingDef.OncePerTurn"
            : $"TimingDef.Of(ActivationWindow.{frame.Timing.Window}, ActivationLimit.{frame.Timing.Limit})";
        var word = frame.FlavorWord is { } flavor ? $", {DefinitionLiterals.Literal(flavor)}" : "";
        var call = $"WithAbility(new ActivatedAbilityDef(Seq.Of<CostDef>({string.Join(", ", costs)}),\n"
            + $"            {targets},\n"
            + $"            {effect}, {timing}{word}))";
        return AbilitySourceCall.Needing(call, [.. namespaces]);
    }

    /// <summary>The definition source of an effect's subject; null when a generated file would hold rules text.</summary>
    internal static string? WriteSubject(Affected who, string cardName)
    {
        if (who is Affected.Target { Slot: 0, JoinedSource: null } target)
            return target.Distributive ? "new Affected.Target(0, Distributive: true)" : "new Affected.Target(0)";
        if (who is Affected.AttachedHost host) return $"new Affected.AttachedHost(Attachment.{host.Attachment})";
        if (who is not Affected.ThisObject self) return null;
        if (self == Affected.ThisObject.ThisCreature) return "Affected.ThisObject.ThisCreature";
        // A generated file holds no rules text: besides "this creature", only the card's own name is written.
        return self.PrintedReference is { } reference && cardName.StartsWith(reference, StringComparison.Ordinal)
            ? $"new Affected.ThisObject({DefinitionLiterals.SelfReference(reference, cardName)})"
            : null;
    }

    private static string? WriteCost(CostDef cost, string cardName, SortedSet<string> namespaces)
    {
        if (cost is CostDef.Mana mana) return $"new CostDef.Mana({DefinitionLiterals.Literal(mana.Cost)})";
        if (cost is CostDef.TapSelf) return "new CostDef.TapSelf()";
        if (cost is CostDef.SacrificeSelf self) return WriteSacrificeSelf(self, cardName);
        if (cost is CostDef.Discard { Count: 1, Filter: null, Group: null }) return "new CostDef.Discard(1)";
        if (cost is not CostDef.Sacrifice { Count: 1, Group: null } other
            || TargetSpecSource.WriteFilter(other.Filter) is not { } filter) return null;
        namespaces.UnionWith(["Majik.Core.Targeting", "Majik.Core.Cards.Types", .. TargetSpecSource.NamespacesOf(filter)]);
        return $"new CostDef.Sacrifice({filter}, 1, {DefinitionLiterals.Literal(other.Noun)})";
    }

    private static string? WriteSacrificeSelf(CostDef.SacrificeSelf self, string cardName)
    {
        if (self == CostDef.SacrificeSelf.ThisArtifact) return "CostDef.SacrificeSelf.ThisArtifact";
        if (self == CostDef.SacrificeSelf.ThisCreature) return "CostDef.SacrificeSelf.ThisCreature";
        if (self == CostDef.SacrificeSelf.ThisLand) return "CostDef.SacrificeSelf.ThisLand";
        return self.PrintedReference is { } reference && cardName.StartsWith(reference, StringComparison.Ordinal)
            ? $"new CostDef.SacrificeSelf({DefinitionLiterals.SelfReference(reference, cardName)})"
            : null;
    }

    /// <summary>A frame the family reads: the citation's parameters and the words for the card itself, if it is the subject.</summary>
    private readonly record struct Shape(string Parameters, string? PrintedSelf);
}
