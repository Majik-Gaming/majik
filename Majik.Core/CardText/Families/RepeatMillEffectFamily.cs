using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Create tokens, mill, and repeat when the mill yielded a card of the stated subtype (CR 701.17c, 733.1b).</summary>
public sealed class RepeatMillEffectFamily : INodeFamily<EffectDef.RepeatWhile>
{
    private const string ThenMill = ", then mill ";
    private const string If = ". If ";
    private const string Milled = " card was milled this way, ";
    private const string Repeat = " and repeat this process";

    public string Id => "effect.repeat-while-milling";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.RepeatWhile);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 608.2c", "CR 701.17c", "CR 733.1b"],
        Form = ProofForm.PerCardGames,
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=353011262",
    };

    public EffectDef.RepeatWhile? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (!text.EndsWith(Repeat, StringComparison.Ordinal)) return null;
        var mill = text.IndexOf(ThenMill, StringComparison.Ordinal);
        var condition = text.IndexOf(If, StringComparison.Ordinal);
        var result = text.IndexOf(Milled, StringComparison.Ordinal);
        if (mill <= 0 || condition <= mill + ThenMill.Length || result <= condition + If.Length
            || result + Milled.Length >= text.Length - Repeat.Length
            || !TryKind(text[(condition + If.Length)..result], out var subtype)) return null;
        var followUp = Grammar.Engine.Start(phrase.Card);
        return grammar.Read<EffectDef.CreateCreatureTokens>(NodeKind.Effect, phrase with { Text = text[..mill] }) is { } tokens
            && CreatureTokenEffectFamily.IsFixedRepeatToken(tokens)
            && grammar.Read<EffectDef.Mill>(NodeKind.Effect,
                phrase with { Text = text[(mill + ", then ".Length)..condition], AsStep = true }) is { Who: Drawers.You, Count: QuantityDef.Fixed } action
            && followUp.Read<EffectDef.PutCounters>(NodeKind.Effect,
                phrase with { Text = text[(result + Milled.Length)..^Repeat.Length] })
                is { Who: Affected.ThisObject { PrintedReference: not null } } counters
            ? new(tokens, action, new ActionResultCondition(ObjectFilter.Is(subtype)), counters)
            : null;
    }

    public string Render(EffectDef.RepeatWhile node, IRenderer renderer)
    {
        var kind = (ObjectFilter.HasCardSubtype)node.Condition.CardKind!;
        return renderer.Render(NodeKind.Effect, node.Before) + ", then "
            + renderer.Render(NodeKind.Effect, node.Action) + If + KindWords(kind.Subtype) + Milled
            + renderer.Render(NodeKind.Effect, node.OnMatch) + Repeat;
    }

    private static string KindWords(CardSubtype subtype)
    {
        var kind = SubtypeNames.Printed(subtype);
        return CounterWords.Article(kind.ToLowerInvariant()) + " " + kind;
    }

    private static bool TryKind(string text, out CardSubtype subtype)
    {
        subtype = default;
        var space = text.IndexOf(' ');
        return space > 0 && GraveyardTargetPhrase.ReadCreatureSubtype(text[(space + 1)..]) is { } kind
            && text == KindWords(subtype = kind);
    }
}
