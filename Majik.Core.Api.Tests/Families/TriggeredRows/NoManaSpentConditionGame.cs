using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class NoManaSpentConditionGame : TriggerConditionGame
{
    internal static bool IsWording(string? text) => text is "no mana was spent to cast that spell" or "no mana was spent to cast it";

    internal override string Id => "no-mana-spent-on-cast";
    internal override IReadOnlyList<string> Texts =>
        [NoManaSpentConditionFamily.ThatSpell, NoManaSpentConditionFamily.It];
    internal override bool HasDedicatedGame => true;
    internal override bool CanBecomeFalse => false;

    internal override void Set(TestGame game, Player you, string text, bool met) =>
        throw new NotSupportedException("The cast's actual payment fixes this condition.");
}
