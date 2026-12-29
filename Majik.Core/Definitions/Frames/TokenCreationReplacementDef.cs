using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Tokens;

namespace Majik.Core.Definitions;

public enum TokenCreationWording
{
    EffectUnderYourControl,
    UnderYourControl,
    YouWouldCreate,
    AnyPlayer,
}

/// <summary>Multiply the eligible part of a creation or add a kind of token to it (CR 614.5, 614.16, 616.1).</summary>
public sealed record TokenCreationReplacementDef(
    TokenCreationWording Wording,
    int Multiplier = 1,
    CardType? Type = null,
    PredefinedToken? Kind = null,
    EffectDef? Extra = null,
    bool PerMatchingToken = false,
    bool AdditionalWord = false) : FrameDef
{
    internal override string? SourceIn(DefinitionSourceWriter writer)
    {
        var extra = Extra?.SourceIn(writer);
        if (Extra is not null && extra is null) return null;
        var source = $"new TokenCreationReplacementDef(TokenCreationWording.{Wording}";
        if (Multiplier != 1) source += $", Multiplier: {DefinitionLiterals.Number(Multiplier)}";
        if (Type is { } type) source += writer.Using("Majik.Core.Cards.Types", $", Type: CardType.{type}");
        if (Kind is { } kind) source += writer.Using("Majik.Core.Tokens", $", Kind: PredefinedToken.{kind.Name}");
        if (extra is not null) source += $", Extra: {extra}";
        if (PerMatchingToken) source += ", PerMatchingToken: true";
        if (AdditionalWord) source += ", AdditionalWord: true";
        return source + ")";
    }

    internal override void Materialize(FrameBuildContext context)
    {
        var ability = context.Add(new FrameBuildContext.StaticAbility());
        context.Replace(new ModifyTokenCreation((Permanent)context.Card, ability, this));
    }
}
