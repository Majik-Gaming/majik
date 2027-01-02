using System.Collections.Immutable;
using Majik.Core.Definitions;
using Majik.Core.Effects;

namespace Majik.Core.CardText.Families;

/// <summary>"[one object] can't be blocked / can't block / can't attack or block this turn" (CR 508.1c, 509.1b, 514.2). The
/// subject is the card itself, the entrant, a target or the attached permanent; a group and a filtered other side are other
/// shapes and are not read.</summary>
public sealed class RestrictCombatEffectFamily : INodeFamily<EffectDef.RestrictCombat>
{
    private const string Duration = " this turn";

    /// <summary>The printed verbs, each with the restrictions it stands for.</summary>
    internal static ImmutableArray<(string Words, Seq<CombatRestriction> Restrictions)> Verbs { get; } =
    [
        ("can't be blocked", Seq.Of(CombatRestriction.CannotBeBlocked)),
        ("can't block", Seq.Of(CombatRestriction.CannotBlock)),
        ("can't attack or block", Seq.Of(CombatRestriction.CannotAttack, CombatRestriction.CannotBlock)),
    ];

    public string Id => "effect.restrict-combat";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.RestrictCombat);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 508.1c", "CR 509.1b", "CR 514.2", "CR 400.7", "CR 608.2b"],
        Item = "Majik-Gaming/majik#6234",
        // Its lines are proved as whole lines, and each card in a game of its own (line.combat-restriction-this-turn).
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.RestrictCombat? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (text.EndsWith(" if able", StringComparison.Ordinal) || text.EndsWith(" do so", StringComparison.Ordinal))
            return DeclarationRequirementRow.ReadClause(phrase, grammar);
        if (!text.Contains("can't ", StringComparison.Ordinal) || !text.EndsWith(Duration, StringComparison.Ordinal)) return null;
        var body = text[..^Duration.Length];
        foreach (var (words, restrictions) in Verbs)
        {
            if (body.Length <= words.Length + 1 || !body.EndsWith(" " + words, StringComparison.Ordinal)) continue;
            return EffectPhrases.Subject(grammar, phrase with { ExactX = true }, body[..^(words.Length + 1)])
                is { } who and (Affected.ThisObject or Affected.Target or Affected.AttachedHost or Affected.TriggeringPermanent)
                    ? new EffectDef.RestrictCombat(who, restrictions)
                    : restrictions is [CombatRestriction.CannotBeBlocked]
                        && AffectedGroupFamily.ReadInstructionGroup("all " + body[..^(words.Length + 1)], phrase.Card)
                            is { Filter: Targeting.ZoneSelector { Filter: Targeting.ObjectFilter.And(
                                Targeting.ObjectFilter.HasCardType { Type: Cards.Types.CardType.Creature }, Targeting.ObjectFilter.ControlledByYou) } } group
                        ? new EffectDef.RestrictCombat(group, restrictions) : null;
        }

        return null;
    }

    /// <summary>The printed verb of <paramref name="restrictions"/>. "Can't attack" alone is no "this turn" wording this
    /// family reads, so it is not in <see cref="Verbs"/>: only a conditional duration has it.</summary>
    internal static string VerbOf(Seq<CombatRestriction> restrictions) =>
        restrictions is [CombatRestriction.CannotAttack] ? "can't attack" : Verbs.First(verb => verb.Restrictions == restrictions).Words;

    public string Render(EffectDef.RestrictCombat node, IRenderer renderer) =>
        node.Requirement is { } duty ? DeclarationRequirementRow.Print(node.Who, duty, renderer)
            ?? throw new InvalidOperationException("No printed declaration clause for this requirement.") :
        $"{(node.Who is Affected.Each group ? AffectedGroupFamily.PrintInstructionGroup(group)?[4..] : renderer.Render(NodeKind.Filter, node.Who))} {VerbOf(node.Restrictions)}"
        + (node.Duration is { } lasts ? " " + renderer.Render(NodeKind.Duration, lasts) : Duration);
}
