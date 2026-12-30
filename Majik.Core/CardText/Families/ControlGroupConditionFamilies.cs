using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 109.5. Control of two different descriptions, read with the ordinary permanent noun grammar.</summary>
public sealed class YouControlBothFamily : INodeFamily<ConditionDef.YouControlBoth>
{
    private const string You = "You control ";

    public string Id => "condition.you-control-both";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(ConditionDef.YouControlBoth);
    public FamilyInfo Info { get; } = new() { Item = ConditionPhrases.Item, Rules = ["CR 109.5"], Form = ProofForm.PerCardGames };

    public ConditionDef.YouControlBoth? Read(Phrase phrase, IGrammar grammar)
    {
        if (!phrase.Text.StartsWith(You, StringComparison.Ordinal)) return null;
        var split = phrase.Text.IndexOf(" and ", StringComparison.Ordinal);
        return split >= You.Length && grammar.Read<ConditionDef.YouControl>(Kind, phrase with { Text = phrase.Text[..split] }) is { } first
            && grammar.Read<ConditionDef.YouControl>(Kind, phrase with { Text = You + phrase.Text[(split + 5)..] }) is { } second
                ? new(first.Filter, second.Filter) : null;
    }

    public string Render(ConditionDef.YouControlBoth node, IRenderer renderer) =>
        $"{renderer.Render(Kind, new ConditionDef.YouControl(node.First))} and "
        + renderer.Render(Kind, new ConditionDef.YouControl(node.Second))[You.Length..];
}

/// <summary>CR 102.2, 109.5. The same control conditions can be asked of any opponent.</summary>
public sealed class OpponentControlsFamily : INodeFamily<ConditionDef.OpponentControls>
{
    private const string Opponent = "An opponent controls ";
    private const string NoOpponent = "No opponent controls ";
    private const string You = "You control ";

    public string Id => "condition.opponent-controls";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(ConditionDef.OpponentControls);
    public FamilyInfo Info { get; } = new() { Item = ConditionPhrases.Item, Rules = ["CR 102.2", "CR 109.5"], Form = ProofForm.PerCardGames };

    public ConditionDef.OpponentControls? Read(Phrase phrase, IGrammar grammar)
    {
        if (phrase.Text.StartsWith(NoOpponent, StringComparison.Ordinal))
            return grammar.Read<ConditionDef.YouControl>(Kind, phrase with { Text = You + phrase.Text[NoOpponent.Length..] })
                is { } singular ? new(singular, Negated: true) : null;
        return phrase.Text.StartsWith(Opponent, StringComparison.Ordinal)
            && grammar.Read<ConditionDef>(Kind, phrase with { Text = You + phrase.Text[Opponent.Length..] }) is
                (ConditionDef.YouControl or ConditionDef.YouControlAtLeast or ConditionDef.YouControlNone) and var inner ? new(inner) : null;
    }

    public string Render(ConditionDef.OpponentControls node, IRenderer renderer) =>
        (node.Negated ? NoOpponent : Opponent) + renderer.Render(Kind, node.Condition)[You.Length..];
}

/// <summary>CR 109.5 and 611.3a. Read the noun through the same grammar as "you control a …".</summary>
public sealed class YouControlExactlyOneFamily : INodeFamily<ConditionDef.YouControlExactlyOne>
{
    private const string You = "You control ";
    private const string Exactly = You + "exactly one ";
    public string Id => "condition.you-control-exactly-one";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(ConditionDef.YouControlExactlyOne);
    public FamilyInfo Info { get; } = new() { Item = ConditionPhrases.Item, Rules = ["CR 109.5", "CR 611.3a"], Form = ProofForm.PerCardGames };

    public ConditionDef.YouControlExactlyOne? Read(Phrase phrase, IGrammar grammar)
    {
        if (!phrase.Text.StartsWith(Exactly, StringComparison.Ordinal)) return null;
        var noun = phrase.Text[Exactly.Length..];
        return grammar.Read<ConditionDef.YouControl>(Kind, phrase with { Text = $"{You}{SliceInfo.Article(noun)} {noun}" })
            is { ArticleEach: false } one ? new(one.Filter) : null;
    }

    public string Render(ConditionDef.YouControlExactlyOne node, IRenderer renderer)
    {
        var singular = renderer.Render(Kind, new ConditionDef.YouControl(node.Filter))[You.Length..];
        return Exactly + singular[(singular.IndexOf(' ') + 1)..];
    }
}
