using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Choose an opponent at random. [This creature] attacks that player this combat if able." (CR 608.2d, 508.1d),
/// plain, or narrowed to an opponent it didn't attack during your last combat with "tap [this creature]" when there is
/// none. The sentences are read together: "that player" and "this way" have no meaning without the choice before them.</summary>
public sealed class ChooseRandomOpponentEffectFamily : INodeFamily<EffectDef.ChooseRandomOpponent>
{
    private const string Choice = "choose an opponent at random";
    private const string Attack = " attacks that player this combat if able";
    private const string Filter = " that ";
    private const string NotLast = " didn't attack during your last combat. ";
    private const string Fallback = ". If you can't choose an opponent this way, tap ";

    public string Id => "effect.choose-random-opponent";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.ChooseRandomOpponent);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 201.5", "CR 508.1d", "CR 511.2", "CR 608.2d", "CR 701.26a", "CR 800.4a"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350776408",
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.ChooseRandomOpponent? Read(Phrase phrase, IGrammar grammar)
    {
        if (!phrase.Text.StartsWith(Choice, StringComparison.Ordinal)) return null;
        var rest = phrase.Text[Choice.Length..];
        return rest.StartsWith(". ", StringComparison.Ordinal) ? Plain(rest[2..], phrase)
            : rest.StartsWith(Filter, StringComparison.Ordinal) ? Narrowed(rest[Filter.Length..], phrase)
            : null;
    }

    private static EffectDef.ChooseRandomOpponent? Plain(string text, Phrase phrase) =>
        text.Length > Attack.Length && text.EndsWith(Attack, StringComparison.Ordinal)
        && text[..^Attack.Length] is var self && SelfReference.IsWholeReference(self, phrase.Card)
            ? new EffectDef.ChooseRandomOpponent(Attacks(self))
            : null;

    private static EffectDef.ChooseRandomOpponent? Narrowed(string text, Phrase phrase)
    {
        var filterEnd = text.IndexOf(NotLast, StringComparison.Ordinal);
        var attackStart = text.IndexOf(Attack + Fallback, StringComparison.Ordinal);
        if (filterEnd <= 0 || attackStart <= filterEnd + NotLast.Length) return null;
        var mention = text[..filterEnd];
        var self = text[(filterEnd + NotLast.Length)..attackStart];
        var tapped = text[(attackStart + Attack.Length + Fallback.Length)..];
        // One creature, named the same way each time (the subject opens its sentence with a capital).
        return tapped == mention && Mention(self) == mention && SelfReference.IsWholeReference(self, phrase.Card)
            && SelfReference.IsWholeReference(mention, phrase.Card)
                ? new EffectDef.ChooseRandomOpponent(Attacks(self))
                {
                    Among = new ThisCreatureDidNotAttackInYourLastCombat(),
                    Otherwise = new EffectDef.Tap(new Affected.ThisObject(mention)),
                }
                : null;
    }

    private static EffectDef Attacks(string self) =>
        new EffectDef.AttackChosenPlayerThisCombat(new Affected.ThisObject(self));

    /// <summary>A reference as it is spelled in the middle of a sentence.</summary>
    private static string Mention(string self) =>
        self.StartsWith("This ", StringComparison.Ordinal) ? "t" + self[1..] : self;

    public string Render(EffectDef.ChooseRandomOpponent node, IRenderer renderer)
    {
        if (node.Then is EffectDef.AttackChosenPlayerThisCombat { Who: Affected.ThisObject { PrintedReference: { } self } })
        {
            if (node is { Among: null, Otherwise: null }) return Choice + ". " + self + Attack;
            if (node.Among is ThisCreatureDidNotAttackInYourLastCombat
                && node.Otherwise is EffectDef.Tap { Who: Affected.ThisObject { PrintedReference: { } mention } }
                && Mention(self) == mention)
                return Choice + Filter + mention + NotLast + self + Attack + Fallback + mention;
        }

        throw new InvalidOperationException($"{Id} does not write {node}.");
    }
}
