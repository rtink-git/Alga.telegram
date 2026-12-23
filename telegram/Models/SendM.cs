namespace Alga.telegram.Models;

public class SendM
{
    public string? chat { get; set; }
    public string? text { get; set; }
    /// <summary>Public HTTP(S) URL or trusted local file path.</summary>
    public string? file_url { get; set; }
    /// <summary>Existing Telegram file_id; use together with file_type.</summary>
    public string? file_id { get; set; }
    /// <summary>photo, video, audio or document. Optional when inferred from a file extension.</summary>
    public string? file_type { get; set; }
    public int? reply_to_msg_id { get; set; }
    public ReplyMarkup? reply_markup { get; set; }
    /// <summary>Defaults to HTML. Set to null or empty for plain text.</summary>
    public string? parse_mode { get; set; } = "HTML";
}
