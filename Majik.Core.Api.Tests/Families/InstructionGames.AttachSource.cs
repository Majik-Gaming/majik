using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial record InstructionGame
{
    private const string AttachToTarget = " to target ";

    internal string? AttachmentTarget => AttachDestination(Words);

    private static string? AttachDestination(string words)
    {
        var split = words.IndexOf(AttachToTarget, StringComparison.Ordinal);
        return split >= 0 && words.StartsWith("Attach ", StringComparison.OrdinalIgnoreCase)
            ? words[(split + AttachToTarget.Length)..] : null;
    }

    internal Permanent PutAttachmentTarget(TestGame game, Player you, Permanent source)
    {
        if (source.AttachedTo is null) source.AttachTo((Permanent)game.Place(you, "Hill Giant"));
        var ally = (Permanent)game.Place(you, "Grizzly Bears");
        var enemy = (Permanent)game.Place(Opponent(game, you), "Grizzly Bears");
        return AttachmentTarget!.Contains(" you control", StringComparison.Ordinal) ? ally : enemy;
    }

    internal void QueueAttachmentTarget(TestGame game, Player you, Permanent source, object chosen)
    {
        var controlled = AttachmentTarget!.Contains(" you control", StringComparison.Ordinal);
        var opposing = AttachmentTarget!.Contains(" an opponent controls", StringComparison.Ordinal);
        var excludesHost = AttachmentTarget!.Contains("other than enchanted creature", StringComparison.Ordinal);
        game.Script(you).QueueTargetChoice(request =>
        {
            var expected = game.Players.Where(seat => (!controlled || seat == you) && (!opposing || seat != you))
                .SelectMany(seat => seat.Zones.Battlefield.GetCards().OfType<Permanent>())
                .Where(permanent => permanent.IsEffectivelyCreature() && !CombatAbilities.HasKeyword(permanent, "Shroud")
                    && (!excludesHost || permanent != source.AttachedTo));
            Assert.True(request.LegalCandidates.ToHashSet().SetEquals(expected));
            return [chosen];
        });
    }
}
