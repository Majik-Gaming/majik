namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>"Discards X cards": X is announced before the target (CR 601.2b, 601.2c), so it is sized to the fullest hand.</summary>
internal sealed class AnnouncedDiscardX() : XChoice(15, 15)
{
    internal override int? Choose(in XQuestion question) => question.Definition is { } spell
        ? DiscardWorth.ChooseX(question.Game, question.Source, spell, question.Alternative) : null;
}
