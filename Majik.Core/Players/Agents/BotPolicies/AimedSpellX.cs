namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class AimedSpellX() : XChoice(10, 10)
{
    internal override int? Choose(in XQuestion question)
        => question.Definition is { } spell && AimedByXPolicy.Applies(spell)
            ? AimedByXPolicy.ChooseX(question.Game, question.Source, spell, question.Alternative) ?? 0
            : null;
}
