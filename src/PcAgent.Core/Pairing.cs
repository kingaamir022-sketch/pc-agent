namespace PcAgent.Core;

public enum PairingState { Unpaired, Claiming, AwaitingPayload, Paired, Failed }

/// <summary>
/// Pairing state machine (PROTOCOL.md section 1). The transport (relay WS or
/// loopback HTTP) drives transitions; this class owns code validation and
/// payload decryption so both transports behave identically.
/// </summary>
public sealed class PairingSession
{
    public const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public PairingState State { get; private set; } = PairingState.Unpaired;
    public string? PendingCode { get; private set; }
    public string? FailureReason { get; private set; }

    public static bool IsValidCode(string? code)
    {
        var normalized = PairingCrypto.NormalizeCode(code ?? "");
        return normalized.Length == 8 && normalized.All(c => Alphabet.Contains(c));
    }

    public static string FormatCode(string code)
    {
        var n = PairingCrypto.NormalizeCode(code);
        return n.Length == 8 ? n[..4] + "-" + n[4..] : n;
    }

    /// <summary>User typed a code in the app; agent is about to claim it.</summary>
    public bool BeginClaim(string code)
    {
        if (!IsValidCode(code)) { Fail("invalid_code"); return false; }
        PendingCode = PairingCrypto.NormalizeCode(code);
        FailureReason = null;
        State = PairingState.Claiming;
        return true;
    }

    /// <summary>Relay accepted the claim; waiting for the encrypted payload.</summary>
    public void MarkClaimed()
    {
        if (State == PairingState.Claiming) State = PairingState.AwaitingPayload;
    }

    /// <summary>
    /// Decrypts the controller's pairing payload with the pending code.
    /// Returns the payload data on success (caller stores the secret DPAPI-side).
    /// </summary>
    public PairingPayloadData? AcceptPayload(PairingPayloadWire wire)
    {
        if (PendingCode is null ||
            State is not (PairingState.Claiming or PairingState.AwaitingPayload))
        {
            Fail("no_pending_claim");
            return null;
        }
        try
        {
            var data = PairingCrypto.DecryptPayload(PendingCode, wire);
            PendingCode = null;
            State = PairingState.Paired;
            return data;
        }
        catch
        {
            Fail("payload_decrypt_failed");
            return null;
        }
    }

    public void MarkPairedFromStorage() => State = PairingState.Paired;

    public void Fail(string reason)
    {
        FailureReason = reason;
        PendingCode = null;
        State = PairingState.Failed;
    }

    /// <summary>Local unpair: forget pending state (caller deletes stored secret).</summary>
    public void Unpair()
    {
        PendingCode = null;
        FailureReason = null;
        State = PairingState.Unpaired;
    }
}
