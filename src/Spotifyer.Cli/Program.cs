using Spotifyer.Cli;

// Composition root: hand off to CommandFactory, which builds the command tree, runs it, and
// maps API connection failures to a friendly message. Keep this file startup-only.
return await CommandFactory.RunAsync(args);