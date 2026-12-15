using Majik.Core.Definitions;

namespace Majik.Core.CardText;

/// <summary>Printed activation windows and use limits supported by the activated frame.</summary>
internal static class ActivationRestrictionText
{
    internal const string Prefix = "Activate only ";
    internal const string AsSorcery = "as a sorcery";
    internal const string OnceEachTurn = "once each turn";
    internal const string DuringYourTurn = "during your turn";
    internal const string AndOnly = " and only ";

    internal static TimingDef? Read(string rider) => rider switch
    {
        AsSorcery => TimingDef.Sorcery,
        OnceEachTurn => TimingDef.OncePerTurn,
        DuringYourTurn => TimingDef.Of(ActivationWindow.YourTurn, ActivationLimit.None),
        AsSorcery + AndOnly + OnceEachTurn => TimingDef.Of(ActivationWindow.Sorcery, ActivationLimit.OnceEachTurn),
        DuringYourTurn + AndOnly + OnceEachTurn => TimingDef.Of(ActivationWindow.YourTurn, ActivationLimit.OnceEachTurn),
        _ => null,
    };

    internal static string Print(TimingDef timing) => (timing.Window, timing.Limit) switch
    {
        (ActivationWindow.AnyTime, ActivationLimit.None) => "",
        (ActivationWindow.AnyTime, ActivationLimit.OnceEachTurn) => Prefix + OnceEachTurn + ".",
        (ActivationWindow.Sorcery, ActivationLimit.None) => Prefix + AsSorcery + ".",
        (ActivationWindow.Sorcery, ActivationLimit.OnceEachTurn) => Prefix + AsSorcery + AndOnly + OnceEachTurn + ".",
        (ActivationWindow.YourTurn, ActivationLimit.None) => Prefix + DuringYourTurn + ".",
        (ActivationWindow.YourTurn, ActivationLimit.OnceEachTurn) => Prefix + DuringYourTurn + AndOnly + OnceEachTurn + ".",
        _ => throw new ArgumentOutOfRangeException(nameof(timing)),
    };

    internal static bool IsRestricted(string line) => line.Contains(". " + Prefix, StringComparison.Ordinal);
}
