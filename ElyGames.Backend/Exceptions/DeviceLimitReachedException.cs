namespace ElyGames.Backend.Exceptions;

public sealed class DeviceLimitReachedException() : Exception("The account has reached its active device limit.");
