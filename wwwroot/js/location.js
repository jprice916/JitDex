function waitForPosition() {
    if (!navigator.geolocation) return Promise.resolve(null);
    return new Promise(resolve => navigator.geolocation.getCurrentPosition(
        position => resolve({ latitude: position.coords.latitude, longitude: position.coords.longitude }),
        () => resolve(null),
        { enableHighAccuracy: true, timeout: 10000, maximumAge: 60000 }
    ));
}

export function localTimestamp() {
    const date = new Date();
    const offset = -date.getTimezoneOffset();
    const sign = offset >= 0 ? "+" : "-";
    const hours = String(Math.floor(Math.abs(offset) / 60)).padStart(2, "0");
    const minutes = String(Math.abs(offset) % 60).padStart(2, "0");
    return `${date.toISOString().slice(0, -1)}${sign}${hours}:${minutes}`;
}

function areaLabel(address) {
    const municipality = address.city || address.town || address.village || address.municipality || address.county;
    const park = address.park || address.nature_reserve;
    const district = address.neighbourhood || address.quarter || address.city_district || address.suburb || address.borough;
    const place = park || district;
    if (place && municipality && place.toLocaleLowerCase() !== municipality.toLocaleLowerCase())
        return `${place}, ${municipality}`;
    return place || municipality || address.state || "Nearby area";
}

export async function captureLocation(reverseGeocodeUrl) {
    const point = await waitForPosition();
    if (!point) return null;

    let label = "Nearby area";
    try {
        const url = new URL(reverseGeocodeUrl);
        url.searchParams.set("format", "jsonv2");
        url.searchParams.set("lat", point.latitude.toString());
        url.searchParams.set("lon", point.longitude.toString());
        url.searchParams.set("zoom", "16");
        url.searchParams.set("addressdetails", "1");
        const response = await fetch(url, { headers: { Accept: "application/json" }, signal: AbortSignal.timeout(5000) });
        if (response.ok) {
            const data = await response.json();
            if (data.address) label = areaLabel(data.address);
        }
    } catch {
        // Keep the precise point for the map even when place-name lookup is unavailable.
    }
    return { ...point, label };
}
