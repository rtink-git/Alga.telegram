namespace Alga.telegram.Models;

public class UpdateResult
{
    public long? update_id { get; set; }
    public Message? message { get; set; }
    public Message? edited_message { get; set; }
    public Message? channel_post { get; set; }
    public Message? edited_channel_post { get; set; }
    public CallbackQuery? callback_query { get; set; }
}
