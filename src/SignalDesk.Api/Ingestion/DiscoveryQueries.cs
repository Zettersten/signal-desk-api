using System.Globalization;
using SignalDesk.Api.Data;

namespace SignalDesk.Api.Ingestion;

public static class DiscoveryQueries
{
    private static readonly string[] Missions =
    [
        "RF geolocation SIGINT GNSS interference",
        "space domain awareness satellite surveillance",
        "defense satellite contracts launches partnerships"
    ];

    public static string[] Build(string publisher, string[] topics, DateTime now)
    {
        // Domain filtering is applied by the search API. Broad topic queries need no exact company spelling.
        var index = (now.DayOfYear * 4 + now.Hour / 6) % Missions.Length;
        var topic = topics.Length > 0 ? topics[(now.DayOfYear + now.Hour / 6) % topics.Length] : "satellite intelligence";
        return [$"{publisher} {topic}"[..Math.Min(450, publisher.Length + topic.Length + 1)], Missions[index]];
    }
}
