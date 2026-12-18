using System.Text.Json.Serialization;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace LootDumpProcessor.Model.Input;

public class AirdropData
{
    [JsonPropertyName("container")]
    public required List<Item> Container { get; set; }
}
