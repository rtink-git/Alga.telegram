namespace Alga.telegram.Models;

public class Document
{
    public string? file_id { get; set; }
    public string? file_unique_id { get; set; }
    public string? file_name { get; set; }
    public string? mime_type { get; set; }
    public long? file_size { get; set; }
}
