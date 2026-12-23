using System.Text.Json.Serialization;

namespace Alga.telegram.Models;

/// <summary>Common fields of a Telegram Bot API response, including errors.</summary>
public abstract class ApiResponse
{
    [JsonRequired]
    public bool ok { get; set; }
    public int error_code { get; set; }
    public string? description { get; set; }
    public ResponseParameters? parameters { get; set; }
}
