using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Game;
using Majik.Core.Players.Agents.BotPolicies;

namespace Majik.Core.Definitions;

internal abstract partial record KeywordActionKind
{
    internal sealed record Venture : KeywordActionKind;
    internal sealed record TakeInitiative : KeywordActionKind;
}

/// <summary>CR 309 and 701.49. The controller of the resolving spell or ability moves their own marker.</summary>
internal sealed class VentureKeywordCase : KeywordActionCase<KeywordActionKind.Venture>
{
    internal const string Words = "venture into the dungeon";
    internal override string Id => "venture";
    internal override string Prefix => Words;
    internal override InstructionHost Hosts => InstructionHost.Trigger | InstructionHost.Activation | InstructionHost.Spell;
    internal override InstructionHost JoinedHosts => Hosts;
    internal override string JoinedPrefix => Words;
    internal override bool UsesControllerAlone => true;
    internal override EffectDef.KeywordAction? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text.Equals(Words, StringComparison.OrdinalIgnoreCase) ? new(new KeywordActionKind.Venture()) : null;
    internal override bool Matches(EffectDef.KeywordAction effect) => effect is { Subject: null, Amount: null };
    internal override string Render(EffectDef.KeywordAction effect, IRenderer renderer) => Words;
    internal override ValueTask Resolve(EffectDef.KeywordAction effect, EffectContext context) =>
        VentureEffect.ForController(VentureQuality.AnyDungeon).ExecuteAsync(context.Resolution);
    internal override int ActivationValue(EffectDef.KeywordAction effect, GameContext game, Cards.ICard source,
        Func<Cards.Permanent, bool>? givesUp) => DungeonChoices.VentureWorth(game, VentureQuality.AnyDungeon, givesUp);
}

/// <summary>CR 727.2–5. The controller takes the initiative, including if they already hold it.</summary>
internal sealed class TakeInitiativeKeywordCase : KeywordActionCase<KeywordActionKind.TakeInitiative>
{
    internal const string Words = "you take the initiative";
    internal override string Id => "take-initiative";
    internal override string Prefix => Words;
    internal override InstructionHost Hosts => InstructionHost.Trigger | InstructionHost.Activation | InstructionHost.Spell;
    internal override InstructionHost JoinedHosts => Hosts;
    internal override string JoinedPrefix => Words;
    internal override bool UsesControllerAlone => true;
    internal override EffectDef.KeywordAction? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text.Equals(Words, StringComparison.OrdinalIgnoreCase) ? new(new KeywordActionKind.TakeInitiative()) : null;
    internal override bool Matches(EffectDef.KeywordAction effect) => effect is { Subject: null, Amount: null };
    internal override string Render(EffectDef.KeywordAction effect, IRenderer renderer) => Words;
    internal override ValueTask Resolve(EffectDef.KeywordAction effect, EffectContext context) =>
        TakeInitiativeEffect.ForController.ExecuteAsync(context.Resolution);
    internal override int ActivationValue(EffectDef.KeywordAction effect, GameContext game, Cards.ICard source,
        Func<Cards.Permanent, bool>? givesUp) => DungeonChoices.VentureWorth(game, VentureQuality.Undercity, givesUp);
}
