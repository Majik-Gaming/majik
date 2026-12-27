using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.CardData.SpellTemplates.Templates.Bespoke;

/// <summary>Partial binding for a remaining paragraph beyond the whole next-cast copy instruction.</summary>
public sealed class NextSpellCopyTemplate : ISpellTemplate
{
    private static readonly string FirstParagraph = SliceInfo.Sentence(CopyNextInstantOrSorceryRow.Print()) + ".";

    public int Priority => 75;
    public string Name => "NextSpellCopy";
    public BotIntent Intent => BotIntent.Buff;

    public bool CanBind(SpellBindContext ctx) => ctx.Triggers is not null && ctx.Stack is not null
        && NamedCardFactory.DeclaredDefinitionOf(ctx.Entity.Name) is null;

    public SpellDefinition? TryBind(SpellBindContext ctx) =>
        SpellTemplateBindHelper.DefaultTryBind(this, ctx);

    public IReadOnlyDictionary<string, string>? TryExtractParams(string oracleText) =>
        oracleText.StartsWith(FirstParagraph, StringComparison.Ordinal)
            && (oracleText.Length == FirstParagraph.Length || char.IsWhiteSpace(oracleText[FirstParagraph.Length]))
            ? EmptyParams.Instance : null;

    public SpellDefinition Rehydrate(IReadOnlyDictionary<string, string> @params, SpellBindContext ctx) =>
        new(Modes: [], HasVariableX: false, TargetRequests: [],
            EffectFactory: static _ => [new Effect("register next-spell copy trigger", EffectDef.CopyNextInstantOrSorcery.Register)])
        {
            Effect = new EffectDef.CopyNextInstantOrSorcery(),
        };
}
