"""Convert an Overpass JSON response (out geom) into a GeoJSON FeatureCollection of named LineStrings.

Usage: python osm2geojson.py overpass.json streets.geojson
No third-party packages needed.
"""
import json
import sys


def main(src: str, dst: str) -> None:
    with open(src, encoding="utf-8") as f:
        data = json.load(f)
    feats = []
    for el in data.get("elements", []):
        if el.get("type") != "way" or "geometry" not in el:
            continue
        tags = el.get("tags", {})
        name = tags.get("name") or tags.get("name:vi")
        if not name:
            continue
        coords = [[round(p["lon"], 7), round(p["lat"], 7)] for p in el["geometry"]]
        if len(coords) < 2:
            continue
        feats.append({
            "type": "Feature",
            "geometry": {"type": "LineString", "coordinates": coords},
            "properties": {"name": name, "@id": f"way/{el['id']}", "highway": tags.get("highway")},
        })
    with open(dst, "w", encoding="utf-8") as f:
        json.dump({"type": "FeatureCollection", "features": feats}, f, ensure_ascii=False)
    print(f"{len(feats)} named ways -> {dst}")


if __name__ == "__main__":
    if len(sys.argv) != 3:
        sys.exit("usage: osm2geojson.py <overpass.json> <out.geojson>")
    main(sys.argv[1], sys.argv[2])
