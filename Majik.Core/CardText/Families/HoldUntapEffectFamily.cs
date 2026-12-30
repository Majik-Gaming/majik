using System.Text.RegularExpressions;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "[Objects] don't untap during their controller's next untap step" (CR 502.3, 611.2b), alone or after "tap [them]" (CR
/// 701.26a), as one instruction. The objects are chosen targets, the source ("this land", "it"), or the permanent the trigger
/// is about ("that creature"). The noun of the second sentence has to agree with what it stands for in number, and "that land"
/// or "that creature" has to be what was tapped. "Your next untap step" is read of the source only. A group controlled
/// by the target player can be tapped and held through that player's step (CR 502.3, 701.26a).
/// </summary>
public sealed partial class HoldUntapEffectFamily : INodeFamily<EffectDef.DoesNotUntapNextStep>
{
    [GeneratedRegex(@"^(?:tap (?<tapped>[^.]+?)(?<join>\. | and ))?(?<subject>[^.]+?) (?<verb>doesn't|don't) untap during "
        + @"(?<whose>your|its controller's|their controller's|their controllers'|that player's) next untap step(?<plural>s?)$")]
    private static partial Regex Printed();

    private const string It = "it", They = "they", Those = "those ", That = "that ";

    public string Id => "effect.hold-untap";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.DoesNotUntapNextStep);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 115.1", "CR 400.7", "CR 502.3", "CR 608.2b", "CR 611.2b", "CR 701.26a"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352985884",
        // The enclosing whole-line family's games prove it.
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.DoesNotUntapNextStep? Read(Phrase phrase, IGrammar grammar)
    {
        if (!phrase.Text.Contains(" next untap step", StringComparison.Ordinal)
            || Printed().Match(SliceInfo.Lower(phrase.Text)) is not { Success: true } m) return null;
        var subject = m.Groups["subject"].Value;
        var tapped = m.Groups["tapped"];
        var and = m.Groups["join"].Value == " and ";
        // A new sentence starts with a capital, and the same sentence goes on without one.
        if (tapped.Success)
        {
            var written = phrase.Text.AsSpan(m.Groups["subject"].Index, 1);
            if (char.IsUpper(written[0]) == and) return null;
            subject = SliceInfo.Lower(subject);
        }

        var whose = m.Groups["whose"].Value;
        var steps = m.Groups["plural"].Value.Length > 0;
        var several = subject == They || subject.StartsWith(Those, StringComparison.Ordinal);
        if (whose == "that player's")
        {
            if (!tapped.Success || and || steps || m.Groups["verb"].Value != "don't"
                || GroupNoun(tapped.Value) is not { } noun || subject != Those + noun
                || TapEffectFamily.ReadGroup(phrase with { Text = "tap " + tapped.Value }, grammar)
                    is not { Who: Affected.ControlledByTarget group }) return null;
            return new EffectDef.DoesNotUntapNextStep(group) { TapFirst = true, Subject = subject };
        }

        if (m.Groups["verb"].Value != (several ? "don't" : "doesn't")
            || several != whose.StartsWith("their", StringComparison.Ordinal)
            || steps && whose != "their controllers'") return null;

        var yours = whose == "your";
        Affected? who;
        string? says = subject;
        if (tapped.Success)
        {
            if (yours) return null;
            who = Tapped(phrase, tapped.Value, grammar, subject, several);
        }
        else
        {
            if (several) return null;
            (who, says) = Alone(phrase, subject, grammar);
            if (yours && who is not Affected.ThisObject) return null;
        }

        return who is null ? null : new EffectDef.DoesNotUntapNextStep(who)
        {
            TapFirst = tapped.Success, Yours = yours, Subject = says, JoinedByAnd = and, PluralSteps = steps,
        };
    }

    // What "tap" names, when the noun of the sentence that holds it stands for the same objects.
    private static Affected? Tapped(Phrase phrase, string tapped, IGrammar grammar, string subject, bool several)
    {
        if (tapped is "that creature" or "that permanent" or "that land")
        {
            return phrase.Referent == Referent.TriggeringPermanent && !several && (subject == It || subject == tapped)
                ? new Affected.TriggeringPermanent(tapped) : null;
        }

        // Asked apart, so that words refused here declare no target.
        var apart = Grammar.Engine.Start(phrase.Card);
        if (TapWords.Read(phrase with { Text = "tap " + tapped }, "tap ", apart) is not { } found
            || apart.Targets is not [var spec] || (spec.Max > 1) != several) return null;
        if (subject is not (It or They))
        {
            var noun = subject.StartsWith(several ? Those : That, StringComparison.Ordinal)
                ? subject[(several ? Those : That).Length..] : null;
            if (noun is null || !Names(tapped, several ? noun.TrimEnd('s') : noun)) return null;
        }

        return TapWords.Read(phrase with { Text = "tap " + tapped }, "tap ", grammar);
    }

    // "That permanent" is any of them; "that creature" and "that land" only what was chosen as one.
    private static bool Names(string tapped, string noun) => noun == "permanent"
        || noun is "creature" or "land" && tapped.Contains("target " + noun, StringComparison.Ordinal);

    // The subject of the sentence alone, and the word it is printed with when it is not the target phrase itself.
    private static (Affected? Who, string? Says) Alone(Phrase phrase, string subject, IGrammar grammar)
    {
        if (subject is It && phrase.Referent == Referent.Source && grammar.Targets.Count == 0)
            return (new Affected.ThisObject(It), It);
        if (subject is "this creature" or "this land" or "this artifact" or "this permanent")
            return (new Affected.ThisObject(subject), subject);
        if (phrase.Referent == Referent.TriggeringPermanent && subject is It or "that creature" or "that land" or "that permanent")
            return (new Affected.TriggeringPermanent(subject == It ? null : subject), subject);
        return (TapWords.Read(phrase with { Text = "tap " + subject }, "tap ", grammar), null);
    }

    private static string? GroupNoun(string tapped)
    {
        const string all = "all ";
        const string player = " target player controls";
        if (!tapped.StartsWith(all, StringComparison.Ordinal) || !tapped.EndsWith(player, StringComparison.Ordinal))
            return null;
        return tapped[all.Length..^player.Length];
    }

    public string Render(EffectDef.DoesNotUntapNextStep node, IRenderer renderer)
    {
        var several = node.Subject is { } said && (said == They || said.StartsWith(Those, StringComparison.Ordinal));
        if (node is { TapFirst: true, Who: Affected.ControlledByTarget group, Subject: { } subject }
            && TapEffectFamily.GroupWords(group, renderer.Target) is { } tap)
            return $"{tap}. {SliceInfo.Sentence(subject)} don't untap during that player's next untap step";

        var whose = node.Yours ? "your" : !several ? "its controller's" : node.PluralSteps ? "their controllers'"
            : "their controller's";
        var held = $" {(several ? "don't" : "doesn't")} untap during {whose} next untap step{(node.PluralSteps ? "s" : "")}";
        var named = node.Who is Affected.Target ? RemovalPhrase.Write(node.Who, renderer).Text
            : (node.Who as Affected.TriggeringPermanent)?.PrintedReference;
        if (!node.TapFirst)
            return (node.Subject ?? named ?? throw new InvalidOperationException($"{Id} has no words for {node.Who}.")) + held;
        if (named is null || node.Subject is null) throw new InvalidOperationException($"{Id} has no words for {node.Who}.");
        return $"tap {named}{(node.JoinedByAnd ? " and " + node.Subject : ". " + SliceInfo.Sentence(node.Subject))}{held}";
    }
}
