using System.Runtime.CompilerServices;

/// <summary>#4884: the games of this test project play cards that are not proved yet (<see cref="Majik.TestSupport.ProvingGames"/>).</summary>
internal static class ProvingGamesInitializer
{
#pragma warning disable CA2255 // a test assembly: the initializer is the point
    [ModuleInitializer]
    internal static void Initialize()
    {
        Majik.TestSupport.ProvingGames.ByDefault();
        // An assertion in a subscriber on a facade's bus fails its test in Release too.
        Majik.Core.Api.GameFacade.OnEventHandlerError = Majik.TestSupport.TestBus.Report;
    }
#pragma warning restore CA2255
}
