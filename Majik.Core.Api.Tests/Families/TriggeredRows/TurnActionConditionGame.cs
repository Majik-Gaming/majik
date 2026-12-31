using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class TurnActionConditionGame : TriggerConditionGame
{
    internal const string Cast = "you've cast a noncreature spell this turn";

    internal override string Id => "turn-action-condition";
    internal override IReadOnlyList<string> Texts => [Cast];
    internal override bool CanBecomeFalse => false;

    internal override void Set(TestGame game, Player you, string text, bool met) =>
        game.Services.TurnState.RecordSpellCast(you, new HashSet<Core.ValueObjects.ManaColor>(), isNoncreatureSpell: met);
}
