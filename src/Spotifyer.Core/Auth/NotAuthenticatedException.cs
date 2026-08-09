namespace Spotifyer.Core.Auth;

/// <summary>Thrown when Spotify access is needed but no token has been stored yet.</summary>
public sealed class NotAuthenticatedException(string message) : Exception(message);