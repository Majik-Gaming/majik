using Majik.Core.Game;

namespace Majik.Core.Definitions;

public enum ActivationWindow { AnyTime, Sorcery, YourTurn }

public enum ActivationLimit { None, OnceEachTurn }

/// <summary>The window and use limit of an activated ability (CR 602.5b, 602.5d, 307.1).</summary>
public sealed record TimingDef : IDefinitionData
{
    private TimingDef(ActivationWindow window, ActivationLimit limit)
    {
        Window = window;
        Limit = limit;
    }

    public ActivationWindow Window { get; }
    public ActivationLimit Limit { get; }
    public bool SorcerySpeed => Window == ActivationWindow.Sorcery;
    public bool OnceEachTurn => Limit == ActivationLimit.OnceEachTurn;

    internal Func<GameContext, bool>? Gate => Window == ActivationWindow.YourTurn ? DuringYourTurn : null;
    internal static Func<GameContext, bool> DuringYourTurn { get; } = static game => ReferenceEquals(game.ActivePlayer, game.Self);

    public static TimingDef AnyTime { get; } = new(ActivationWindow.AnyTime, ActivationLimit.None);
    public static TimingDef Sorcery { get; } = new(ActivationWindow.Sorcery, ActivationLimit.None);
    public static TimingDef OncePerTurn { get; } = new(ActivationWindow.AnyTime, ActivationLimit.OnceEachTurn);
    private static TimingDef SorceryOnce { get; } = new(ActivationWindow.Sorcery, ActivationLimit.OnceEachTurn);
    private static TimingDef YourTurn { get; } = new(ActivationWindow.YourTurn, ActivationLimit.None);
    private static TimingDef YourTurnOnce { get; } = new(ActivationWindow.YourTurn, ActivationLimit.OnceEachTurn);

    public static TimingDef Of(ActivationWindow window, ActivationLimit limit) => (window, limit) switch
    {
        (ActivationWindow.AnyTime, ActivationLimit.None) => AnyTime,
        (ActivationWindow.AnyTime, ActivationLimit.OnceEachTurn) => OncePerTurn,
        (ActivationWindow.Sorcery, ActivationLimit.None) => Sorcery,
        (ActivationWindow.Sorcery, ActivationLimit.OnceEachTurn) => SorceryOnce,
        (ActivationWindow.YourTurn, ActivationLimit.None) => YourTurn,
        (ActivationWindow.YourTurn, ActivationLimit.OnceEachTurn) => YourTurnOnce,
        _ when !Enum.IsDefined(window) => throw new ArgumentOutOfRangeException(nameof(window)),
        _ => throw new ArgumentOutOfRangeException(nameof(limit)),
    };
}
