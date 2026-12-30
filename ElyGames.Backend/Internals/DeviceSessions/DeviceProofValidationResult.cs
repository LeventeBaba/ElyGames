namespace ElyGames.Backend.Internals.DeviceSessions;

public sealed record DeviceProofValidationResult(DeviceProof? Proof = null, string? Nonce = null);
