using System.Text.Json.Serialization;

namespace MobaDesk.Models;

/// <summary>Authenticode information for the published installer.</summary>
public sealed class UpdateSignature
{
    /// <summary>SHA-256 hash of the signer certificate's raw data (hex).</summary>
    [JsonPropertyName("sha256Thumbprint")]
    public string Sha256Thumbprint { get; set; } = "";

    [JsonPropertyName("subject")]
    public string Subject { get; set; } = "";
}
