namespace Alga.telegram.Models;
public class PhotoSize
{
    public string? file_id { get; set; }
    public string? file_unique_id { get; set; }
    public int width { get; set; }
    public int height { get; set; }
    public long file_size { get; set; }
}
