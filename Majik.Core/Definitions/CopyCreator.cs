using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Players;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

/// <summary>Who creates the copies (CR 109.5, 111.2, 608.2h). The original's controller is read independently
/// of the controller of the resolving object.</summary>
internal sealed record CopyCreator(CopyCreatorKind Kind, int? Slot = null) : IDefinitionData
{
    internal string SourceIn(DefinitionSourceWriter writer) => writer.Using("Majik.Core.Definitions",
        $"new CopyCreator(CopyCreatorKind.{Kind}{(Slot is { } slot ? $", {DefinitionLiterals.Number(slot)}" : "")})");

    internal IEnumerable<Player> Resolve(EffectContext context, Player? originalController)
    {
        var resolution = context.Resolution;
        var you = context.Controller;
        return Kind switch
        {
            CopyCreatorKind.You => [you],
            CopyCreatorKind.EachPlayer => EachPlayer.Of(resolution, [you]),
            CopyCreatorKind.EachOpponent => EachPlayer.OpponentsOf(resolution, you),
            CopyCreatorKind.EachOtherPlayer or CopyCreatorKind.EachExceptOriginalController =>
                EachPlayer.Of(resolution).Where(player => Includes(player, you, originalController, target: null)),
            CopyCreatorKind.OriginalController or CopyCreatorKind.NamedOriginalController =>
                originalController is { } controller ? [controller] : [],
            CopyCreatorKind.Target or CopyCreatorKind.TargetOpponent =>
                Slot is { } slot && context.Target(slot) is Player target ? [target] : [],
            _ => throw new InvalidOperationException($"Unknown copy creator {Kind}."),
        };
    }

    internal bool Includes(Player player, Player you, Player? originalController, Player? target) => Kind switch
    {
        CopyCreatorKind.You => player == you,
        CopyCreatorKind.EachPlayer => true,
        CopyCreatorKind.EachOpponent => ContextOpponents.AreOpposed(you, player),
        CopyCreatorKind.EachOtherPlayer => player != you,
        CopyCreatorKind.EachExceptOriginalController => player != originalController,
        CopyCreatorKind.OriginalController or CopyCreatorKind.NamedOriginalController => player == originalController,
        CopyCreatorKind.Target or CopyCreatorKind.TargetOpponent => player == target,
        _ => throw new InvalidOperationException($"Unknown copy creator {Kind}."),
    };
}

internal enum CopyCreatorKind
{
    You,
    EachPlayer,
    EachOpponent,
    EachOtherPlayer,
    EachExceptOriginalController,
    OriginalController,
    NamedOriginalController,
    Target,
    TargetOpponent,
}
