using System.Text.Json.Serialization;

namespace Alga.telegram.Models;

public class KeyboardButton
{
    [JsonPropertyName("text")]
    public string Text { get; set; } = "";
    public WebAppInfo? web_app { get; set; }
    public bool? request_contact { get; set; }
    public bool? request_location { get; set; }
}
