using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class NoRingBearerConditionGame : TriggerConditionGame
{
    internal const string Text = "you don't control a Ring-bearer";
    internal override string Id => "no-ring-bearer";
    internal override IReadOnlyList<string> Texts => [Text];

    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        if (met && you.Ring?.RingBearer is { } bearer) game.Leave(bearer, ZoneType.Exile);
        if (!met) you.TheRingTemptsYou(Put(game, you, Creature(1)));
    }
}

internal sealed class OtherRingBearerConditionGame : TriggerConditionGame
{
    internal override string Id => "chose-other-ring-bearer";
    internal override IReadOnlyList<string> Texts => ["you chose a creature other than Gandalf as your Ring-bearer"];
    internal override bool HasDedicatedGame => true;
    internal override bool CanBecomeFalse => false;

    internal override void Set(TestGame game, Player you, string text, bool met) =>
        throw new NotSupportedException("The condition compares the choice of this temptation in RingTemptationGames.");
}

internal sealed class OwnCreatureDiedConditionGame : TriggerConditionGame
{
    internal override string Id => "own-creature-died";
    internal override IReadOnlyList<string> Texts => ["a creature died under your control this turn"];
    internal override bool HasDedicatedGame => true;
    internal override bool CanBecomeFalse => false;

    internal override void Set(TestGame game, Player you, string text, bool met) =>
        throw new NotSupportedException("Sméagol's game plays a creature's death in a full turn.");
}
