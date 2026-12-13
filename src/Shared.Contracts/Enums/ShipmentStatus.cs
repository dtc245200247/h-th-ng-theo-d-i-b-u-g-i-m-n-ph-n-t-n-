using System.Text.Json.Serialization;

namespace Shared.Contracts.Enums;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ShipmentStatus
{
    Created = 0,
    InTransit = 1,
    AtHub = 2,
    Delivered = 3,
    Failed = 4
}