using FluentAssertions;
using Majik.Core.Definitions;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Zones;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    // CR 608.2h, 707.10: the source was the same spell the waiting trigger retains.
    private sealed class SelfCastCase : ForkCase
    {
        internal override Shape Shape => new(new TriggerDef.SelfCast(),
            new EffectDef.CopySpell(new SpellCopySubject.TriggeringCast(), SpellCopyTargetPolicy.Keep),
            async (game, bearer) =>
            {
                bearer.SetPrintedManaCost("{0}");
                game.Place(game.Alice, bearer, ZoneType.Hand);
                (await game.CastAsync(game.Alice, bearer)).Should().BeTrue();
                using var scope = game.Game.EnterScope();
                Fx.Counter(game.Services.Stack, (Spell)game.Services.Stack.Top!);
            }, Placed: false, FunctionsIn: ZoneType.Stack);
    }
}
