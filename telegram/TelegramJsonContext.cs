using System.Text.Json.Serialization;
using Alga.telegram.Models;

namespace Alga.telegram;

/// <summary>Source-generated metadata for use both in this client and in Native AOT hosts.</summary>
[JsonSourceGenerationOptions(
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(UpdateRoot))]
[JsonSerializable(typeof(UpdateResult))]
[JsonSerializable(typeof(DeleteMessageRoot))]
[JsonSerializable(typeof(SendMessageResponseRoot))]
[JsonSerializable(typeof(ReplyMarkup))]
[JsonSerializable(typeof(ReplyParameters))]
public partial class TelegramJsonContext : JsonSerializerContext
{
}
