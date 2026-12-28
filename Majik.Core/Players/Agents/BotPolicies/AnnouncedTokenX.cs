namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class AnnouncedTokenX() : XChoice(20, 20)
{
    internal override int? Choose(in XQuestion question)
        => question.Activation is { } activation ? AnnouncedTokenPolicy.ChooseActivationX(question.Game, activation)
            : question.Definition is { } spell
                ? AnnouncedTokenPolicy.ChooseX(question.Game, question.Source, spell, question.Alternative)
                : null;
}
