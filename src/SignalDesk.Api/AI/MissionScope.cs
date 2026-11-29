namespace SignalDesk.Api.AI;

public static class MissionScope
{
    public const string Description = "HawkEye 360 provides space-based RF geolocation and analytics for defense, intelligence, maritime and commercial customers. " +
        "Watch RF signal intelligence, electronic warfare, spectrum monitoring, GNSS interference, maritime detection, space domain awareness, " +
        "satellite sensing and communications, defense procurement, launches, partnerships, acquisitions and financing that change competitive capability or customer demand.";

    public static readonly IReadOnlyDictionary<string, string> Domains = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["RF Analytics"] = "Space-based radio-frequency detection, geolocation, SIGINT and electronic intelligence",
        ["Spectrum & GNSS"] = "Spectrum monitoring, RF interference, positioning/navigation/timing and GNSS jamming or spoofing",
        ["Earth Observation"] = "Satellite imagery, SAR, optical sensing and geospatial analytics",
        ["Maritime Analytics"] = "Vessel detection, AIS, dark shipping and maritime intelligence",
        ["Space Domain Awareness"] = "Space object tracking, orbital threats, space surveillance and satellite protection",
        ["Space Infrastructure"] = "Satellite technology, payloads, constellations, launches, ground systems and communications",
        ["Market & Policy"] = "Defense technology procurement, contracts, financing, acquisitions, partnerships and relevant regulation"
    };
}
