using Majik.Core.Game;
using Majik.Core.Definitions.Metadata;
using Majik.Core.StateMachine;

namespace Majik.Core.Definitions;

public enum ActivationWindow { AnyTime, Sorcery, YourTurn, YourDrawStep, AnyUpkeepStep, YourUpkeepStep }

public enum ActivationLimit { None, OnceEachTurn }

/// <summary>The permission, window, use limit and condition of an activated ability (CR 602.1b, 602.5b, 602.5d, 307.1). The condition ("Activate only
/// if you control a creature with power 4 or greater") is asked for the player who would activate the ability, as it is offered,
/// activated or paid with, by <see cref="Abilities.ActivatedAbility.CanActivateNow(Players.Player, GameContext?)"/>. It is not
/// an intervening "if" (CR 603.4): once the ability is on the stack it is never asked again.</summary>
public sealed record TimingDef : IDefinitionData
{
    private TimingDef(ActivationWindow window, ActivationLimit limit, ConditionDef? condition = null,
        bool conditionFirst = false, bool anyPlayerMayActivate = false)
    {
        AnyPlayerMayActivate = anyPlayerMayActivate;
        Window = window;
        Limit = limit;
        If = condition;
        // The clause order is printed order, and a lone condition has no other clause to come before or after.
        ConditionFirst = condition is not null && (conditionFirst || (window == ActivationWindow.AnyTime && limit == ActivationLimit.None));
    }

    public bool AnyPlayerMayActivate { get; }
    public ActivationWindow Window { get; }
    public ActivationLimit Limit { get; }

    /// <summary>"Activate only if <i>condition</i>": what must hold for the activating player, or null when the line has none. "You"
    /// is the player activating (CR 109.5), and the object judged is the ability's source as it is now (CR 113.7a).</summary>
    public ConditionDef? If { get; }

    /// <summary>Whether the condition is printed before the window and the limit ("if X and only as a sorcery") and not after
    /// ("as a sorcery and only if X"): the words of the line, kept so they print back as they were read.</summary>
    public bool ConditionFirst { get; }
    public bool SorcerySpeed => Window == ActivationWindow.Sorcery;
    public bool OnceEachTurn => Limit == ActivationLimit.OnceEachTurn;

    internal Func<GameContext, bool>? Gate => Window switch
    {
        ActivationWindow.YourTurn => DuringYourTurn,
        ActivationWindow.YourDrawStep => DuringYourDrawStep,
        ActivationWindow.AnyUpkeepStep => DuringAnyUpkeepStep,
        ActivationWindow.YourUpkeepStep => DuringYourUpkeepStep,
        _ => null,
    };
    internal static Func<GameContext, bool> DuringYourTurn { get; } = static game => ReferenceEquals(game.ActivePlayer, game.Self);

    private static Func<GameContext, bool> DuringYourDrawStep { get; } =
        static game => game.CurrentPhase == StepStateType.Draw && DuringYourTurn(game);
    private static Func<GameContext, bool> DuringAnyUpkeepStep { get; } = static game => game.CurrentPhase == StepStateType.Upkeep;
    private static Func<GameContext, bool> DuringYourUpkeepStep { get; } =
        static game => game.CurrentPhase == StepStateType.Upkeep && DuringYourTurn(game);

    public static TimingDef AnyTime { get; } = new(ActivationWindow.AnyTime, ActivationLimit.None);
    public static TimingDef Sorcery { get; } = new(ActivationWindow.Sorcery, ActivationLimit.None);
    public static TimingDef OncePerTurn { get; } = new(ActivationWindow.AnyTime, ActivationLimit.OnceEachTurn);
    private static TimingDef SorceryOnce { get; } = new(ActivationWindow.Sorcery, ActivationLimit.OnceEachTurn);
    private static TimingDef YourTurn { get; } = new(ActivationWindow.YourTurn, ActivationLimit.None);
    private static TimingDef YourTurnOnce { get; } = new(ActivationWindow.YourTurn, ActivationLimit.OnceEachTurn);
    private static TimingDef YourUpkeep { get; } = new(ActivationWindow.YourUpkeepStep, ActivationLimit.None);

    /// <summary>The timing with a condition. Without one it is the shared instance of <see cref="Of(ActivationWindow, ActivationLimit)"/>.</summary>
    [DefinitionConstructor]
    public static TimingDef Of(ActivationWindow window, ActivationLimit limit, [DefinitionMember(nameof(If))] ConditionDef? condition = null,
        bool conditionFirst = false, bool anyPlayerMayActivate = false)
    {
        if (anyPlayerMayActivate)
        {
            if (!Enum.IsDefined(window)) throw new ArgumentOutOfRangeException(nameof(window));
            if (limit != ActivationLimit.None || condition is not null || conditionFirst)
                throw new ArgumentException("Shared activations have only a printed timing window.");
            return new TimingDef(window, limit, anyPlayerMayActivate: true);
        }
        if (condition is null) return Of(window, limit);
        if (!Enum.IsDefined(window) || window is ActivationWindow.YourDrawStep or ActivationWindow.AnyUpkeepStep)
            throw new ArgumentOutOfRangeException(nameof(window));
        if (!Enum.IsDefined(limit)) throw new ArgumentOutOfRangeException(nameof(limit));
        return new TimingDef(window, limit, condition, conditionFirst);
    }

    public static TimingDef Of(ActivationWindow window, ActivationLimit limit) => (window, limit) switch
    {
        (ActivationWindow.AnyTime, ActivationLimit.None) => AnyTime,
        (ActivationWindow.AnyTime, ActivationLimit.OnceEachTurn) => OncePerTurn,
        (ActivationWindow.Sorcery, ActivationLimit.None) => Sorcery,
        (ActivationWindow.Sorcery, ActivationLimit.OnceEachTurn) => SorceryOnce,
        (ActivationWindow.YourTurn, ActivationLimit.None) => YourTurn,
        (ActivationWindow.YourTurn, ActivationLimit.OnceEachTurn) => YourTurnOnce,
        (ActivationWindow.YourUpkeepStep, ActivationLimit.None) => YourUpkeep,
        _ when !Enum.IsDefined(window) || window is ActivationWindow.YourDrawStep or ActivationWindow.AnyUpkeepStep => throw new ArgumentOutOfRangeException(nameof(window)),
        _ => throw new ArgumentOutOfRangeException(nameof(limit)),
    };
}
