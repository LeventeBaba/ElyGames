namespace ElyGames.Backend.Exceptions;

public sealed class SessionStoreUnavailableException(Exception innerException)
    : Exception("The session store is temporarily unavailable.", innerException);
