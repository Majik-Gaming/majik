using System.Runtime.CompilerServices;

// Expose internals to the Api test project so tests can reach the
// live-stack and turn-state seams on GameFacade without promoting
// those surfaces to public API.
[assembly: InternalsVisibleTo("Majik.Core.Api.Tests")]
// The server tests read the agents a game registered, inside the game's scope.
[assembly: InternalsVisibleTo("Majik.Server.Tests")]
// Disposable PR for the shepherd architect route smoke test.
